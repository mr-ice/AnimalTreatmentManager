using System.Globalization;
using AnimalTreatmentManager.Storage;
using Npgsql;

namespace AnimalTreatmentManager.Backup;

/// <summary>
/// Cross-platform CLI for backing up and restoring the shelter PostgreSQL database to/from
/// the existing single-file <c>.atmbackup.json</c> format. Mirrors the Windows DataLoader's
/// Backup/Restore behavior so files are interchangeable.
/// </summary>
internal static class Program
{
    private const string ToolName = "atmbackup";

    private static int Main(string[] args)
    {
        try
        {
            // Load .env from the working directory (or any parent) before reading env-based config.
            DotEnvLoader.LoadDefault();
            var envFromCwd = Path.Combine(Environment.CurrentDirectory, ".env");
            if (File.Exists(envFromCwd))
                DotEnvLoader.LoadIntoEnvironment(envFromCwd);

            if (args.Length == 0 || IsHelp(args[0]))
            {
                PrintHelp();
                return args.Length == 0 ? 1 : 0;
            }

            return args[0].ToLowerInvariant() switch
            {
                "backup" => RunBackup(args[1..]),
                "restore" => RunRestore(args[1..]),
                "list" => RunList(args[1..]),
                "info" => RunInfo(args[1..]),
                "verify" => RunVerify(args[1..]),
                _ => Fail($"Unknown command: {args[0]}. Run '{ToolName} --help'.")
            };
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"error: {ex.Message}");
            return 2;
        }
    }

    // ---------------------------------------------------------------- backup

    private static int RunBackup(string[] args)
    {
        var opts = ParseFlags(args);
        var connectionString = ResolveConnectionOrThrow(opts.Connection, opts.PreferPooled);
        var kind = opts.Kind ?? "manual";
        var output = opts.Out ?? ShelterBackupDirectory.NewBackupFilePath(
            opts.BackupRoot ?? ShelterBackupDirectory.DefaultRoot(), kind);

        Console.WriteLine($"Connecting to database...");
        using var conn = new NpgsqlConnection(connectionString);
        conn.Open();
        Console.WriteLine($"Reading shelter data...");
        var doc = ShelterBackupSerializer.ReadFromPostgres(conn);
        doc.CreatedUtc = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
        doc.Kind = kind;

        ShelterBackupSerializer.WriteToFile(output, doc);

        var fi = new FileInfo(output);
        Console.WriteLine($"Wrote {output}");
        Console.WriteLine(
            $"  size: {fi.Length:N0} bytes  animals: {doc.Animals.Count}  procedures: {doc.Procedures.Count}  treatments: {doc.Treatments.Count}  vaccines: {doc.Vaccines.Count}");
        return 0;
    }

    // ---------------------------------------------------------------- restore

    private static int RunRestore(string[] args)
    {
        if (args.Length == 0 || args[0].StartsWith("-", StringComparison.Ordinal))
            return Fail($"usage: {ToolName} restore <backup-file> [--yes] [--connection <conn>]");

        var inputPath = Path.GetFullPath(args[0]);
        var opts = ParseFlags(args[1..]);

        if (!File.Exists(inputPath))
            return Fail($"backup file not found: {inputPath}");

        Console.WriteLine($"Reading backup: {inputPath}");
        var doc = ShelterBackupSerializer.ReadFromFile(inputPath);
        Console.WriteLine(
            $"  created: {doc.CreatedUtc}  kind: {doc.Kind ?? "(unknown)"}  animals: {doc.Animals.Count}  procedures: {doc.Procedures.Count}  treatments: {doc.Treatments.Count}  vaccines: {doc.Vaccines.Count}");

        var connectionString = ResolveConnectionOrThrow(opts.Connection, opts.PreferPooled);
        var summary = SafeConnectionSummary(connectionString);

        if (!opts.Yes)
        {
            Console.WriteLine();
            Console.WriteLine($"This will TRUNCATE all shelter tables on {summary} and restore the file's contents.");
            Console.Write("Type 'restore' to proceed: ");
            var confirm = Console.ReadLine();
            if (!string.Equals(confirm?.Trim(), "restore", StringComparison.Ordinal))
            {
                Console.WriteLine("Aborted.");
                return 1;
            }
        }
        else
        {
            Console.WriteLine($"Restoring to {summary}...");
        }

        using var conn = new NpgsqlConnection(connectionString);
        conn.Open();
        ShelterBackupSerializer.WriteToPostgres(conn, doc);
        Console.WriteLine("Restore completed.");
        return 0;
    }

    // ---------------------------------------------------------------- list / info / verify

    private static int RunList(string[] args)
    {
        var opts = ParseFlags(args);
        var root = opts.BackupRoot ?? ShelterBackupDirectory.DefaultRoot();
        Console.WriteLine($"Backups in {root}:");
        var items = ShelterBackupDirectory.ListBackups(root);
        if (items.Count == 0)
        {
            Console.WriteLine("  (none)");
            return 0;
        }
        foreach (var item in items)
        {
            var fi = new FileInfo(item.FilePath);
            Console.WriteLine($"  {item.LastWriteUtc:yyyy-MM-dd HH:mm:ss} UTC  {fi.Length,12:N0} B  {Path.GetFileName(item.FilePath)}");
        }
        return 0;
    }

    private static int RunInfo(string[] args)
    {
        if (args.Length == 0)
            return Fail($"usage: {ToolName} info <backup-file>");
        var path = Path.GetFullPath(args[0]);
        var doc = ShelterBackupSerializer.ReadFromFile(path);
        Console.WriteLine($"file:       {path}");
        Console.WriteLine($"version:    {doc.Version}");
        Console.WriteLine($"createdUtc: {doc.CreatedUtc}");
        Console.WriteLine($"kind:       {doc.Kind ?? "(unset)"}");
        Console.WriteLine($"counts:     animals={doc.Animals.Count} procedures={doc.Procedures.Count} treatments={doc.Treatments.Count} vaccines={doc.Vaccines.Count}");
        if (doc.Metadata.Count > 0)
        {
            Console.WriteLine("metadata:");
            foreach (var kv in doc.Metadata.OrderBy(k => k.Key, StringComparer.Ordinal))
                Console.WriteLine($"  {kv.Key} = {kv.Value}");
        }
        return 0;
    }

    private static int RunVerify(string[] args)
    {
        var opts = ParseFlags(args);
        var connectionString = ResolveConnectionOrThrow(opts.Connection, opts.PreferPooled);
        Console.WriteLine($"Connecting to {SafeConnectionSummary(connectionString)}...");
        using var conn = new NpgsqlConnection(connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT current_database(), current_user, version()";
        using var r = cmd.ExecuteReader();
        if (r.Read())
        {
            Console.WriteLine($"  database: {r.GetString(0)}");
            Console.WriteLine($"  user:     {r.GetString(1)}");
            Console.WriteLine($"  version:  {r.GetString(2)}");
        }
        return 0;
    }

    // ---------------------------------------------------------------- helpers

    private static string ResolveConnectionOrThrow(string? overrideValue, bool? preferPooled = null)
    {
        // --connection wins outright.
        if (!string.IsNullOrWhiteSpace(overrideValue))
            return PostgresConnectionStringHelper.Normalize(overrideValue.Trim());

        var pooled = preferPooled ?? IsPooledPreferenceFromEnv();
        var keys = pooled
            ? new[] { "SUPABASE_CONNECTION_STRING", "POSTGRES_CONNECTION_STRING", "DATABASE_URL", "SUPABASE_DB_URL", "SUPABASE_DIRECT_URL" }
            : PostgresConnectionResolver.ResolutionEnvKeys;

        foreach (var key in keys)
        {
            var v = Environment.GetEnvironmentVariable(key)?.Trim();
            if (!string.IsNullOrEmpty(v))
                return PostgresConnectionStringHelper.Normalize(v);
        }

        throw new InvalidOperationException(
            "No PostgreSQL connection string. Set SUPABASE_DIRECT_URL (or SUPABASE_CONNECTION_STRING / POSTGRES_CONNECTION_STRING / DATABASE_URL) in .env, or pass --connection. " +
            "On macOS / IPv4-only networks where the direct URL fails, pass --pooled or set ATM_PREFER_POOLED=1 to prefer the pooled (IPv4) URL.");
    }

    /// <summary>Truthy values: 1, true, yes, on (case-insensitive). Anything else is false.</summary>
    private static bool IsPooledPreferenceFromEnv()
    {
        var v = Environment.GetEnvironmentVariable("ATM_PREFER_POOLED")?.Trim();
        if (string.IsNullOrEmpty(v)) return false;
        return v.Equals("1", StringComparison.Ordinal)
            || v.Equals("true", StringComparison.OrdinalIgnoreCase)
            || v.Equals("yes", StringComparison.OrdinalIgnoreCase)
            || v.Equals("on", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Strips password and returns "host:port/db" for log-safe display.</summary>
    private static string SafeConnectionSummary(string connectionString)
    {
        try
        {
            var b = new NpgsqlConnectionStringBuilder(connectionString);
            return $"{b.Host}:{b.Port}/{b.Database}";
        }
        catch
        {
            return "(connection)";
        }
    }

    private sealed record Flags(string? Connection, string? Out, string? Kind, string? BackupRoot, bool Yes, bool? PreferPooled);

    private static Flags ParseFlags(string[] args)
    {
        string? connection = null, output = null, kind = null, backupRoot = null;
        bool yes = false;
        bool? preferPooled = null;
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--connection":
                case "-c":
                    connection = RequireValue(args, ref i);
                    break;
                case "--out":
                case "-o":
                    output = RequireValue(args, ref i);
                    break;
                case "--kind":
                case "-k":
                    kind = RequireValue(args, ref i);
                    break;
                case "--root":
                    backupRoot = RequireValue(args, ref i);
                    break;
                case "--yes":
                case "-y":
                    yes = true;
                    break;
                case "--pooled":
                    preferPooled = true;
                    break;
                case "--direct":
                    preferPooled = false;
                    break;
                default:
                    if (args[i].StartsWith("--connection=", StringComparison.Ordinal))
                        connection = args[i]["--connection=".Length..];
                    else if (args[i].StartsWith("--out=", StringComparison.Ordinal))
                        output = args[i]["--out=".Length..];
                    else if (args[i].StartsWith("--kind=", StringComparison.Ordinal))
                        kind = args[i]["--kind=".Length..];
                    else if (args[i].StartsWith("--root=", StringComparison.Ordinal))
                        backupRoot = args[i]["--root=".Length..];
                    else
                        throw new ArgumentException($"Unknown option: {args[i]}");
                    break;
            }
        }
        return new Flags(connection, output, kind, backupRoot, yes, preferPooled);
    }

    private static string RequireValue(string[] args, ref int i)
    {
        if (i + 1 >= args.Length)
            throw new ArgumentException($"Option {args[i]} requires a value.");
        return args[++i];
    }

    private static bool IsHelp(string a) =>
        a == "-h" || a == "--help" || a == "help";

    private static int Fail(string message)
    {
        Console.Error.WriteLine(message);
        return 1;
    }

    private static void PrintHelp()
    {
        Console.WriteLine($"""
            {ToolName} — cross-platform PostgreSQL backup/restore for AnimalTreatmentManager.

            Reads .env from the current directory (or a parent) and resolves the connection in
            this order: --connection > SUPABASE_DIRECT_URL > SUPABASE_CONNECTION_STRING >
            POSTGRES_CONNECTION_STRING > DATABASE_URL > SUPABASE_DB_URL.

            On macOS / IPv4-only networks the Supabase direct URL (db.*.supabase.co) is
            IPv6-only and won't connect. Pass --pooled (or set ATM_PREFER_POOLED=1 in .env)
            to prefer the pooled URL (pooler.supabase.com) which resolves to IPv4.
            --direct forces the original direct-first order even when ATM_PREFER_POOLED is set.

            Files use the same `.atmbackup.json` format the Windows DataLoader writes.

            Usage:
              {ToolName} backup  [--out PATH] [--kind LABEL] [--connection CONN] [--root DIR] [--pooled|--direct]
              {ToolName} restore <backup-file> [--yes] [--connection CONN] [--pooled|--direct]
              {ToolName} list    [--root DIR]
              {ToolName} info    <backup-file>
              {ToolName} verify  [--connection CONN] [--pooled|--direct]

            Examples:
              {ToolName} backup
              {ToolName} backup --kind premigration --out ./pre.atmbackup.json
              {ToolName} restore ./pre.atmbackup.json
              {ToolName} restore ./pre.atmbackup.json --yes      # skip confirmation prompt

            Default backup directory (resolved on this machine):
              {ShelterBackupDirectory.DefaultRoot()}
            """);
    }
}
