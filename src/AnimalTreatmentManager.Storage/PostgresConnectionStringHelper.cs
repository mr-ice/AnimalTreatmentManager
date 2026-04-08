using System.Net.Http;
using Npgsql;

namespace AnimalTreatmentManager.Storage;

public static class PostgresConnectionStringHelper
{
    /// <summary>Supabase dashboard / CLI template placeholder for the database password.</summary>
    public const string SupabasePasswordPlaceholder = "[YOUR-PASSWORD]";

    private static readonly HttpClient SupabaseCaHttp = new(new SocketsHttpHandler
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(2)
    })
    {
        Timeout = TimeSpan.FromSeconds(25)
    };

    /// <summary>Default PEM path for the Supabase (PostgreSQL) root CA, e.g. <c>%AppData%\postgresql\root.crt</c>.</summary>
    public static string DefaultSupabaseRootCertPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "postgresql", "root.crt");

    /// <summary>Accepts a Npgsql-style connection string or a <c>postgresql://</c> URI.</summary>
    /// <remarks>
    /// Replaces <see cref="SupabasePasswordPlaceholder"/> with <c>SUPABASE_PASSWORD</c> when set.
    /// For Supabase hosts, uses <c>SUPABASE_SSL_ROOT_CERT</c> or <see cref="DefaultSupabaseRootCertPath"/> as the root PEM
    /// and <c>SslMode=VerifyFull</c> when that file exists; can download the PEM from <c>SUPABASE_ROOT_CA_URL</c> first.
    /// </remarks>
    public static string Normalize(string raw) => Normalize(raw, tryDownloadSupabaseRootCa: true);

    public static string Normalize(string raw, bool tryDownloadSupabaseRootCa)
    {
        raw = raw.Replace("\r", "", StringComparison.Ordinal).Replace("\n", "", StringComparison.Ordinal).Trim();
        raw = ApplySupabasePasswordSubstitution(raw);

        if (!raw.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase)
            && !raw.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase))
        {
            var simple = new NpgsqlConnectionStringBuilder(raw);
            ApplySslDefaults(simple);
            ApplySupabaseRootCertificate(simple, tryDownloadSupabaseRootCa);
            ApplyConnectionResilience(simple);
            return simple.ConnectionString;
        }

        var uri = new Uri(raw, UriKind.Absolute);
        var userInfo = uri.UserInfo.Split(':', 2);
        var user = Uri.UnescapeDataString(userInfo[0]);
        var password = userInfo.Length > 1 ? Uri.UnescapeDataString(userInfo[1]) : "";
        var database = uri.AbsolutePath.TrimStart('/');
        if (string.IsNullOrEmpty(database))
            database = "postgres";

        var host = uri.Host.Trim();
        if (host.Contains(' ') || host.Contains('/') || host.Contains('\\'))
            throw new FormatException("Invalid database host in URI (spaces or path segments). Use only the hostname, without https://.");

        var builder = new NpgsqlConnectionStringBuilder
        {
            Host = host,
            Port = uri.Port > 0 ? uri.Port : 5432,
            Username = user,
            Password = password,
            Database = database
        };
        ApplySslDefaults(builder);
        ApplySupabaseRootCertificate(builder, tryDownloadSupabaseRootCa);
        ApplyConnectionResilience(builder);
        return builder.ConnectionString;
    }

    /// <summary>
    /// Supabase <b>transaction pooler</b> (often port 6543) confuses Npgsql multiplexing and can cause
    /// <c>Exception while reading from stream</c>. Prefer <b>direct</b> connections (port 5432) for heavy DDL if problems persist.
    /// </summary>
    private static void ApplyConnectionResilience(NpgsqlConnectionStringBuilder builder)
    {
        if (builder.Timeout < 30)
            builder.Timeout = 30;

        var host = builder.Host ?? "";
        var transactionPooler = builder.Port == 6543
            || host.Contains("pooler.supabase", StringComparison.OrdinalIgnoreCase);

        if (transactionPooler)
            builder.Multiplexing = false;
    }

    private static string ApplySupabasePasswordSubstitution(string raw)
    {
        if (!raw.Contains(SupabasePasswordPlaceholder, StringComparison.Ordinal))
            return raw;

        var pw = Environment.GetEnvironmentVariable("SUPABASE_PASSWORD")?.Trim();
        if (string.IsNullOrEmpty(pw))
        {
            throw new InvalidOperationException(
                $"The connection string contains {SupabasePasswordPlaceholder} but SUPABASE_PASSWORD is not set. Add it to .env (do not commit secrets).");
        }

        var isUri = raw.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase)
                    || raw.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase);
        var value = isUri ? Uri.EscapeDataString(pw) : pw;
        return raw.Replace(SupabasePasswordPlaceholder, value, StringComparison.Ordinal);
    }

    private static void ApplySupabaseRootCertificate(NpgsqlConnectionStringBuilder builder, bool tryDownload)
    {
        var host = builder.Host ?? "";
        if (!host.Contains("supabase", StringComparison.OrdinalIgnoreCase))
            return;

        var path = Environment.GetEnvironmentVariable("SUPABASE_SSL_ROOT_CERT")?.Trim();
        if (string.IsNullOrEmpty(path))
            path = DefaultSupabaseRootCertPath;

        if (tryDownload && !File.Exists(path))
            TryDownloadSupabaseRootCaTo(path);

        if (!File.Exists(path))
            return;

        builder.RootCertificate = path;
        builder.SslMode = SslMode.VerifyFull;
    }

    private static void TryDownloadSupabaseRootCaTo(string destinationPath)
    {
        var url = Environment.GetEnvironmentVariable("SUPABASE_ROOT_CA_URL")?.Trim();
        if (string.IsNullOrEmpty(url))
            return;

        try
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(destinationPath));
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            var pem = SupabaseCaHttp.GetStringAsync(url).GetAwaiter().GetResult();
            if (pem.Contains("BEGIN CERTIFICATE", StringComparison.Ordinal))
                File.WriteAllText(destinationPath, pem);
        }
        catch
        {
            /* Caller falls back to SSL without local CA if file still missing. */
        }
    }

    private static void ApplySslDefaults(NpgsqlConnectionStringBuilder builder)
    {
        var host = builder.Host ?? "";
        if (host.Contains("supabase", StringComparison.OrdinalIgnoreCase)
            || host.Contains("neon.tech", StringComparison.OrdinalIgnoreCase))
        {
            if (builder.SslMode == SslMode.Disable || builder.SslMode == SslMode.Prefer)
                builder.SslMode = SslMode.Require;
        }
    }
}
