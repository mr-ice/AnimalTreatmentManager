using System.Collections;
using System.Globalization;
using System.Text.Json;
using AnimalTreatmentManager.Storage;
using ShelterluvReportScraper;

namespace AnimalTreatmentManager.DataLoader;

internal static class ShelterluvIngest
{
    private const int OverlapDays = 7;

    private static Dictionary<string, string> BuildEnvDictionary()
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (DictionaryEntry e in Environment.GetEnvironmentVariables())
        {
            if (e.Key is string k)
                d[k] = e.Value?.ToString() ?? "";
        }

        // Fill in Shelterluv credentials from saved preferences when absent from the process environment
        // (.env always takes priority — it is loaded with overrideExisting:true on each refresh).
        var prefs = DataLoaderPreferencesStorage.Load();
        if (!d.ContainsKey("SHELTERLUV_USERNAME") && !string.IsNullOrEmpty(prefs.ShelterluvUsername))
            d["SHELTERLUV_USERNAME"] = prefs.ShelterluvUsername;
        if (!d.ContainsKey("SHELTERLUV_PASSWORD") && !string.IsNullOrEmpty(prefs.ShelterluvPassword))
            d["SHELTERLUV_PASSWORD"] = prefs.ShelterluvPassword;

        return d;
    }

    private static ScraperConfig LoadConfig(string path)
    {
        var json = global::System.IO.File.ReadAllText(path);
        return JsonSerializer.Deserialize<ScraperConfig>(json, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true
        }) ?? throw new InvalidOperationException($"Config invalid or empty: {path}");
    }

    private static void RunScrape(string configPath, DateOnly dateFrom, DateOnly dateTo, string downloadDir)
    {
        configPath = global::System.IO.Path.GetFullPath(configPath);
        var configDir = global::System.IO.Path.GetDirectoryName(configPath) ?? Environment.CurrentDirectory;
        var config = LoadConfig(configPath);
        var dl = global::System.IO.Path.GetFullPath(downloadDir);
        global::System.IO.Directory.CreateDirectory(dl);
        var env = BuildEnvDictionary();
        using var runner = new ScrapeRunner(config, dateFrom, dateTo, dl, env, configDir);
        runner.Run();
    }

    private static DateOnly AnimalsDateFrom(IShelterDataStore store, DateOnly endDate)
    {
        var last = store.GetAppMetadata(AppMetadataKeys.LastShelterluvSyncEndDate);
        if (DateOnly.TryParse(last, CultureInfo.InvariantCulture, DateTimeStyles.None, out var le))
        {
            var withOverlap = le.AddDays(-OverlapDays);
            var floor = endDate.AddDays(-ShelterStoreConstants.RetentionDays);
            return withOverlap < floor ? floor : withOverlap;
        }
        return endDate.AddDays(-ShelterStoreConstants.RetentionDays);
    }

    /// <summary>Downloads reports and merges into <paramref name="store"/>.</summary>
    public static void RunFullShelterluvSync(IShelterDataStore store, string configsDirectory, string downloadDirectory)
    {
        var dateTo = DateOnly.FromDateTime(DateTime.Today);
        global::System.IO.Directory.CreateDirectory(downloadDirectory);

        var animalsFrom = AnimalsDateFrom(store, dateTo);
        var animalsConfig = global::System.IO.Path.Combine(configsDirectory, "scraper-config-animals-custom.json");
        if (!global::System.IO.File.Exists(animalsConfig))
            throw new global::System.IO.FileNotFoundException("Missing scraper-config-animals-custom.json next to the data loader.", animalsConfig);
        RunScrape(animalsConfig, animalsFrom, dateTo, downloadDirectory);
        var animalsFile = ShelterDownloadResolver.FindNewestMatching(downloadDirectory, ShelterDataset.Animals)
            ?? throw new InvalidOperationException("Animals Excel download not found in " + downloadDirectory);
        store.ReplaceAnimalsFromExcel(animalsFile);

        var datasets = new[]
        {
            (ShelterDataset.Procedures, "scraper-config-procedures.json"),
            (ShelterDataset.Treatments, "scraper-config-treatments.json"),
            (ShelterDataset.Vaccines, "scraper-config-vaccines.json")
        };

        foreach (var (dataset, fileName) in datasets)
        {
            store.PruneOlderThan(dataset, dateTo);
            var from = ShelterluvEventReportWindow.ResolveStart(store, dataset, dateTo, OverlapDays);
            System.Diagnostics.Trace.WriteLine(
                $"Shelterluv {dataset}: scrape window {from:yyyy-MM-dd} .. {dateTo:yyyy-MM-dd} (local machine date for end).");
            var cfg = global::System.IO.Path.Combine(configsDirectory, fileName);
            if (!global::System.IO.File.Exists(cfg))
                throw new global::System.IO.FileNotFoundException($"Missing {fileName}.", cfg);
            RunScrape(cfg, from, dateTo, downloadDirectory);
            var xlsx = ShelterDownloadResolver.FindNewestMatching(downloadDirectory, dataset)
                ?? throw new InvalidOperationException($"No Excel for {dataset} in {downloadDirectory}.");
            store.MergeReportFromExcel(dataset, xlsx);
        }

        store.SetAppMetadata(AppMetadataKeys.LastShelterluvSyncEndDate,
            dateTo.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        store.SetAppMetadata(AppMetadataKeys.LastShelterluvSyncUtc,
            DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
    }
}
