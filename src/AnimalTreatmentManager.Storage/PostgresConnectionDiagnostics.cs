using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Npgsql;

namespace AnimalTreatmentManager.Storage;

/// <summary>Non-secret view of a PostgreSQL connection for UI and logs.</summary>
public sealed class PostgresEndpointSummary
{
    public string? Host { get; init; }
    public int Port { get; init; }
    public string? Database { get; init; }
    public string? Username { get; init; }
    public SslMode SslMode { get; init; }
    public string? RootCertificate { get; init; }

    public override string ToString()
    {
        var h = string.IsNullOrEmpty(Host) ? "(no host)" : Host;
        var u = string.IsNullOrEmpty(Username) ? "?" : Username;
        var d = string.IsNullOrEmpty(Database) ? "?" : Database;
        var root = string.IsNullOrEmpty(RootCertificate) ? "" : $", root PEM={RootCertificate}";
        return $"{u} @ {h}:{Port} / {d} (SSL={SslMode}{root})";
    }
}

public sealed class PostgresResolutionResult
{
    public PostgresResolutionResult(string? connectionString, string sourceDescription, IReadOnlyList<string> envKeysChecked)
    {
        ConnectionString = connectionString;
        SourceDescription = sourceDescription;
        EnvKeysChecked = envKeysChecked;
    }

    public string? ConnectionString { get; }
    public string SourceDescription { get; }
    public IReadOnlyList<string> EnvKeysChecked { get; }

    public bool HasConnectionString => !string.IsNullOrEmpty(ConnectionString);
}

public sealed class PostgresProbeResult
{
    public bool Ok { get; init; }
    public string Title { get; init; } = "";
    public string Detail { get; init; } = "";
    public TimeSpan? ConnectDuration { get; init; }
    public string[]? ResolvedAddresses { get; init; }
    public PostgresEndpointSummary? Endpoint { get; init; }

    public string FormatMultiline()
    {
        var sb = new StringBuilder();
        sb.Append(Title);
        if (Endpoint != null)
        {
            sb.Append("\nTarget: ");
            sb.Append(Endpoint.ToString());
        }

        if (ResolvedAddresses is { Length: > 0 })
            sb.Append("\nResolved: ").Append(string.Join(", ", ResolvedAddresses));
        if (ConnectDuration.HasValue)
            sb.Append("\nConnect time: ").Append(ConnectDuration.Value.TotalMilliseconds.ToString("0")).Append(" ms");
        if (!string.IsNullOrEmpty(Detail))
            sb.Append("\n\n").Append(Detail);
        return sb.ToString();
    }
}

public static class PostgresConnectionDiagnostics
{
    public static PostgresResolutionResult ResolveWithDetails(string? preferenceValue)
    {
        var checkedKeys = new List<string>();
        var p = preferenceValue?.Trim();
        if (!string.IsNullOrEmpty(p))
            return new PostgresResolutionResult(PostgresConnectionStringHelper.Normalize(p), "Preferences (preferences.json)", []);

        foreach (var key in PostgresConnectionResolver.ResolutionEnvKeys)
        {
            checkedKeys.Add(key);
            var v = Environment.GetEnvironmentVariable(key)?.Trim();
            if (!string.IsNullOrEmpty(v))
                return new PostgresResolutionResult(PostgresConnectionStringHelper.Normalize(v), $"Environment: {key}", checkedKeys);
        }

        return new PostgresResolutionResult(null, "", checkedKeys);
    }

    public static PostgresEndpointSummary GetEndpointSummary(string connectionString)
    {
        var b = new NpgsqlConnectionStringBuilder(connectionString);
        return new PostgresEndpointSummary
        {
            Host = b.Host,
            Port = b.Port == 0 ? 5432 : b.Port,
            Database = b.Database,
            Username = b.Username,
            SslMode = b.SslMode,
            RootCertificate = string.IsNullOrEmpty(b.RootCertificate) ? null : b.RootCertificate
        };
    }

    /// <summary>DNS lookup + short TCP connect + optional simple query.</summary>
    public static async Task<PostgresProbeResult> ProbeAsync(string connectionString, CancellationToken cancellationToken = default)
    {
        PostgresEndpointSummary ep;
        try
        {
            ep = GetEndpointSummary(connectionString);
        }
        catch (Exception ex)
        {
            return new PostgresProbeResult
            {
                Ok = false,
                Title = "Invalid connection string",
                Detail = FullMessage(ex) + "\n\nIf you use postgresql:// and your password contains @, : or /, use Npgsql key=value form or percent-encode special characters in the URI."
            };
        }

        if (string.IsNullOrWhiteSpace(ep.Host))
        {
            return new PostgresProbeResult
            {
                Ok = false,
                Title = "Missing host",
                Endpoint = ep,
                Detail = "The connection string parsed to an empty Host. Check for typos, line breaks inside your .env value, or a malformed postgresql:// URI."
            };
        }

        IPAddress[] addrs;
        try
        {
            addrs = await Dns.GetHostAddressesAsync(ep.Host, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is SocketException or ArgumentException)
        {
            return new PostgresProbeResult
            {
                Ok = false,
                Title = "DNS lookup failed (" + ex.GetType().Name + ")",
                Endpoint = ep,
                Detail = FullMessage(ex) + DnsHints(ep.Host)
            };
        }

        if (addrs.Length == 0)
        {
            return new PostgresProbeResult
            {
                Ok = false,
                Title = "DNS returned no addresses",
                Endpoint = ep,
                Detail = "Your system could not resolve the database hostname to an IP address." + DnsHints(ep.Host)
            };
        }

        var addrStr = addrs.Select(a => a.ToString()).Distinct().ToArray();

        try
        {
            await using var conn = new NpgsqlConnection(connectionString);
            var sw = Stopwatch.StartNew();
            await conn.OpenAsync(cancellationToken).ConfigureAwait(false);
            sw.Stop();

            string? version = null;
            await using (var cmd = new NpgsqlCommand("SELECT version();", conn))
            {
                version = (await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))?.ToString();
            }

            var detail = string.IsNullOrEmpty(version) ? "" : version.Split('\n')[0].Trim();
            return new PostgresProbeResult
            {
                Ok = true,
                Title = "Connected",
                Endpoint = ep,
                ResolvedAddresses = addrStr,
                ConnectDuration = sw.Elapsed,
                Detail = detail
            };
        }
        catch (Exception ex)
        {
            return new PostgresProbeResult
            {
                Ok = false,
                Title = "Could not open database session",
                Endpoint = ep,
                ResolvedAddresses = addrStr,
                Detail = FullMessage(ex) + ConnectionHints(ex)
            };
        }
    }

    private static string FullMessage(Exception ex)
    {
        var sb = new StringBuilder();
        var cur = ex;
        var depth = 0;
        while (cur != null && depth < 8)
        {
            if (depth > 0)
                sb.Append("\n← ");
            sb.Append(cur.GetType().Name).Append(": ").Append(cur.Message);
            cur = cur.InnerException;
            depth++;
        }
        return sb.ToString();
    }

    private static string DnsHints(string host)
    {
        return """

        Things to check:
        • Copy/paste the host from your hoster (e.g. Supabase Dashboard → Database settings). Typos and extra spaces break DNS.
        • If the machine is offline or DNS is blocked, try another network or VPN.
        • Corporate firewalls sometimes block non-standard DNS; try ipconfig /flushdns or another resolver.
        • Prefer the exact hostname your provider shows (often db.PROJECTREF.supabase.co), not a generic URL.
        """;
    }

    private static string ConnectionHints(Exception ex)
    {
        var msg = ex.Message + (ex.InnerException?.Message ?? "");
        if (msg.Contains("certificate", StringComparison.OrdinalIgnoreCase)
            || msg.Contains("SSL", StringComparison.OrdinalIgnoreCase))
        {
            return """

            SSL hint: For Supabase/Neon, try adding to your connection string: SSL Mode=Require; Trust Server Certificate=true
            (only if you trust the network path — typical for managed cloud DBs).
            """;
        }
        if (msg.Contains("password", StringComparison.OrdinalIgnoreCase)
            || msg.Contains("authentication", StringComparison.OrdinalIgnoreCase))
        {
            return """

            Authentication hint: confirm user/password in the dashboard. For URI format, special characters in the password must be URL-encoded.
            """;
        }
        if (msg.Contains("stream", StringComparison.OrdinalIgnoreCase)
            || msg.Contains("broken pipe", StringComparison.OrdinalIgnoreCase)
            || msg.Contains("unexpected eof", StringComparison.OrdinalIgnoreCase)
            || msg.Contains("connection reset", StringComparison.OrdinalIgnoreCase))
        {
            return """

            Supabase / pooler hint: "reading from the stream" often happens with the transaction pooler (port 6543, *pooler*.supabase.com) or flaky pooled sessions.
            • Set SUPABASE_DIRECT_URL in .env to the direct Postgres connection string (session mode, port 5432, host db.<project-ref>.supabase.co). The app prefers this variable over SUPABASE_CONNECTION_STRING when both are set — useful when the pooled URL resolves to IPv6 your network does not support.
            • Retry after a moment; the app disables Npgsql multiplexing on pooler hosts. Schema DDL runs one statement at a time.
            • In the dashboard, confirm tables under the public schema — SQL Editor: SELECT tablename FROM pg_tables WHERE schemaname='public';
            """;
        }
        return "";
    }

    /// <summary>Public wrapper for UI error panels (e.g. metadata load failures).</summary>
    public static string ConnectionHintsForException(Exception ex) => ConnectionHints(ex);
}
