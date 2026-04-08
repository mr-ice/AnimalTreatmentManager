using System.Collections;
using System.Text.Json;
using AnimalTreatmentManager.Storage;

namespace ShelterluvReportScraper;

internal static class Program
{
    private static int Main(string[] args)
    {
        try
        {
            return Run(args);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.Message);
            Console.Error.WriteLine(ex);
            return 1;
        }
    }

    private static int Run(string[] args)
    {
        var opts = ParseArgs(args);
        if (opts.Help)
        {
            PrintHelp();
            return 0;
        }

        var envFile = opts.EnvFile ?? FindDefaultEnvFile();
        DotEnvLoader.LoadIntoEnvironment(envFile, overrideExisting: opts.EnvOverride);

        if (opts.AnimalsApiOnly)
        {
            var apiKey = Environment.GetEnvironmentVariable("SHELTERLUV_API_KEY")?.Trim();
            if (string.IsNullOrEmpty(apiKey))
                throw new InvalidOperationException("Set SHELTERLUV_API_KEY (e.g. in .env next to the repo or pass via environment).");
            var urlPrefix = Environment.GetEnvironmentVariable("SHELTERLUV_ANIMAL_URL_PREFIX")?.Trim();
            using var store = OpenShelterStore();
            store.ReplaceAnimalsFromShelterluvApi(apiKey, urlPrefix);
            Console.WriteLine("Animals table replaced from Shelterluv API (status_type=publishable).");
            return 0;
        }

        if (string.IsNullOrWhiteSpace(opts.ConfigPath))
        {
            Console.Error.WriteLine("Missing --config <path>.");
            PrintHelp();
            return 2;
        }

        if (!File.Exists(opts.ConfigPath))
        {
            Console.Error.WriteLine($"Config not found: {opts.ConfigPath}");
            return 2;
        }

        IShelterDataStore? syncStore = null;
        try
        {
            if (opts.SyncDataset != null)
                syncStore = OpenShelterStore();

            var configPath = Path.GetFullPath(opts.ConfigPath);
            var configDirectory = Path.GetDirectoryName(configPath) ?? Environment.CurrentDirectory;

            var json = File.ReadAllText(configPath);
            var config = JsonSerializer.Deserialize<ScraperConfig>(json, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true,
                ReadCommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true
            }) ?? throw new InvalidOperationException("Config deserialized to null.");

            var dateTo = opts.DateTo ?? DateOnly.FromDateTime(DateTime.Today);

            if (opts.SyncDataset is { } syncDs && syncDs != ShelterDataset.Animals)
            {
                if (opts.DateFrom.HasValue)
                    throw new InvalidOperationException("For --sync procedures|treatments|vaccines, omit --from; the database supplies the incremental start date.");
                if (!string.IsNullOrWhiteSpace(opts.DataDirectory))
                    throw new InvalidOperationException("For --sync procedures|treatments|vaccines, omit --data-dir (start date comes from PostgreSQL).");
            }

            var dateFrom = ResolveDateFrom(opts, syncDataset: opts.SyncDataset, dateTo, syncStore);

            Console.WriteLine($"Date range for placeholders: {dateFrom:yyyy-MM-dd} .. {dateTo:yyyy-MM-dd}");

            var downloadDir = opts.OutputDirectory
                ?? config.DownloadDirectory
                ?? throw new InvalidOperationException("Set downloadDirectory in JSON or pass --output <dir>.");

            if (!Path.IsPathRooted(downloadDir))
            {
                downloadDir = opts.OutputDirectory != null
                    ? Path.GetFullPath(Path.Combine(Environment.CurrentDirectory, downloadDir))
                    : Path.GetFullPath(Path.Combine(configDirectory, downloadDir));
            }
            else
                downloadDir = Path.GetFullPath(downloadDir);

            var env = BuildEnvDictionary();

            Console.WriteLine($"Using config: {configPath}");
            Console.WriteLine($"Resolved downloadDirectory: {downloadDir}");

            using var runner = new ScrapeRunner(config, dateFrom, dateTo, downloadDir, env, configDirectory);
            runner.Run();

            if (opts.SyncDataset != null && syncStore != null)
                PostImportFromDownloads(syncStore, downloadDir, opts.SyncDataset.Value);

            return 0;
        }
        finally
        {
            syncStore?.Dispose();
        }
    }

    private static ShelterPostgresStore OpenShelterStore()
    {
        var cs = PostgresConnectionResolver.ResolveFromSavedPreferencesAndEnvironment();
        if (string.IsNullOrWhiteSpace(cs))
            throw new InvalidOperationException(
                "PostgreSQL connection string required: set PostgresConnectionString in %AppData%\\TexasHumaneHeroes\\AnimalTreatmentManager\\preferences.json or set POSTGRES_CONNECTION_STRING / DATABASE_URL in the environment (e.g. .env).");
        var store = new ShelterPostgresStore(cs);
        store.EnsureSchema();
        return store;
    }

    private static void PostImportFromDownloads(IShelterDataStore repo, string downloadDir, ShelterDataset dataset)
    {
        var file = ShelterDownloadResolver.FindNewestMatching(downloadDir, dataset);
        if (file == null)
            throw new InvalidOperationException(
                $"No downloaded .xlsx matching {dataset} in {downloadDir}. Expected names like animals*, Procedures*, Treatments*, or *vaccine*.");

        Console.WriteLine($"Importing into PostgreSQL: {file}");
        if (dataset == ShelterDataset.Animals)
        {
            repo.ReplaceAnimalsFromExcel(file);
            Console.WriteLine("Animals table replaced.");
            return;
        }

        var (inserted, skipped) = repo.MergeReportFromExcel(dataset, file);
        Console.WriteLine($"Inserted {inserted} new row(s); skipped {skipped} row(s) without a parseable event date.");
    }

    private static DateOnly ResolveDateFrom(CliOptions opts, ShelterDataset? syncDataset, DateOnly dateTo, IShelterDataStore? store)
    {
        if (syncDataset is { } ds && ds != ShelterDataset.Animals)
        {
            if (store == null)
                throw new InvalidOperationException("Internal error: sync store not opened.");
            store.EnsureSchema();
            var pruned = store.PruneOlderThan(ds, dateTo);
            Console.WriteLine(
                $"Retention ({ShelterPostgresStore.RetentionDays} d): deleted {pruned} row(s) from {ShelterPostgresStore.TableName(ds)} with report_date before {dateTo.AddDays(-ShelterPostgresStore.RetentionDays):yyyy-MM-dd}.");
            var start = ShelterluvEventReportWindow.ResolveStart(store, ds, dateTo, overlapDays: 7);
            Console.WriteLine($"Report start date (incremental + minimum {7}-day lookback when data exists): {start:yyyy-MM-dd}");
            return start;
        }

        if (opts.DateFrom.HasValue)
            return opts.DateFrom.Value;
        if (!string.IsNullOrWhiteSpace(opts.DataDirectory))
        {
            var dir = Path.GetFullPath(opts.DataDirectory.Trim());
            return DataLastDateScanner.InferLastDataDate(dir);
        }
        throw new InvalidOperationException("Provide --from yyyy-MM-dd, or --data-dir, or --sync procedures|treatments|vaccines (with PostgreSQL configured).");
    }

    private static Dictionary<string, string> BuildEnvDictionary()
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (DictionaryEntry e in Environment.GetEnvironmentVariables())
        {
            if (e.Key is string k)
                d[k] = e.Value?.ToString() ?? "";
        }
        return d;
    }

    private static string? FindDefaultEnvFile() => DotEnvLoader.FindDefaultEnvFile();

    private sealed class CliOptions
    {
        public bool Help { get; set; }
        public string? ConfigPath { get; set; }
        public DateOnly? DateFrom { get; set; }
        public DateOnly? DateTo { get; set; }
        public string? OutputDirectory { get; set; }
        public string? DataDirectory { get; set; }
        public ShelterDataset? SyncDataset { get; set; }
        public string? EnvFile { get; set; }
        public bool EnvOverride { get; set; }
        /// <summary>Skip browser scrape; replace animals from Shelterluv HTTP API only.</summary>
        public bool AnimalsApiOnly { get; set; }
    }

    private static CliOptions ParseArgs(string[] args)
    {
        var o = new CliOptions();
        for (var i = 0; i < args.Length; i++)
        {
            var a = args[i];
            switch (a)
            {
                case "-h":
                case "--help":
                    o.Help = true;
                    break;
                case "--config":
                    o.ConfigPath = RequireValue(args, ref i);
                    break;
                case "--from":
                    o.DateFrom = DateOnly.Parse(RequireValue(args, ref i), System.Globalization.CultureInfo.InvariantCulture);
                    break;
                case "--to":
                    o.DateTo = DateOnly.Parse(RequireValue(args, ref i), System.Globalization.CultureInfo.InvariantCulture);
                    break;
                case "--data-dir":
                    o.DataDirectory = RequireValue(args, ref i);
                    break;
                case "--sync":
                    o.SyncDataset = ParseDataset(RequireValue(args, ref i));
                    break;
                case "--output":
                    o.OutputDirectory = RequireValue(args, ref i);
                    break;
                case "--env-file":
                    o.EnvFile = RequireValue(args, ref i);
                    break;
                case "--env-override":
                    o.EnvOverride = true;
                    break;
                case "--animals-api":
                    o.AnimalsApiOnly = true;
                    break;
                default:
                    throw new InvalidOperationException($"Unknown argument: {a}");
            }
        }
        return o;
    }

    private static ShelterDataset ParseDataset(string raw)
    {
        return raw.Trim().ToLowerInvariant() switch
        {
            "animals" => ShelterDataset.Animals,
            "procedures" => ShelterDataset.Procedures,
            "treatments" => ShelterDataset.Treatments,
            "vaccines" => ShelterDataset.Vaccines,
            _ => throw new InvalidOperationException($"--sync must be animals, procedures, treatments, or vaccines (got '{raw}').")
        };
    }

    private static string RequireValue(string[] args, ref int i)
    {
        if (i + 1 >= args.Length)
            throw new InvalidOperationException($"Missing value after {args[i]}");
        return args[++i];
    }

    private static void PrintHelp()
    {
        Console.WriteLine("""
            ShelterluvReportScraper — config-driven Chrome automation for report downloads.

            Usage:
              ShelterluvReportScraper --config scraper.json --from yyyy-MM-dd [--to yyyy-MM-dd] [--output dir]
              ShelterluvReportScraper --config scraper-procedures.json --sync procedures [--to yyyy-MM-dd]
              ShelterluvReportScraper --config scraper.json --sync animals --data-dir "C:\data" [--to today]
              ShelterluvReportScraper --animals-api   (SHELTERLUV_API_KEY; PostgreSQL from preferences or env; no --config)

            PostgreSQL: set PostgresConnectionString in %AppData%\TexasHumaneHeroes\AnimalTreatmentManager\preferences.json
            and/or POSTGRES_CONNECTION_STRING, DATABASE_URL, etc. (see AnimalTreatmentManager.Storage).

            Options:
              --config <path>     JSON action list (not used with --animals-api).
              --from              Start date (with --data-dir or standalone). Not used with --sync procedures|treatments|vaccines.
              --data-dir <path>   Infer --from from .xlsx filenames (animals / non-incremental flows).
              --to                End date (default: today). Used as report end and retention anchor for --sync.
              --sync <kind>       animals | procedures | treatments | vaccines. Prunes & sets start from PostgreSQL (except animals); imports after run.
              --output <dir>      Download folder (overrides JSON downloadDirectory).
              --env-file, --env-override
              --animals-api       Replace animals from API (needs SHELTERLUV_API_KEY + PostgreSQL). Optional: SHELTERLUV_ANIMAL_URL_PREFIX=TXHH-A.
              -h, --help

            Credentials: .env / OS env; API sync: SHELTERLUV_API_KEY, optional SHELTERLUV_ANIMAL_URL_PREFIX.
            """);
    }
}
