using System.IO;
using System.Text.Json;
using AnimalTreatmentManager.Storage;
using Npgsql;

namespace AnimalTreatmentManager.DataLoader;

internal static class DataLoaderConnection
{
    /// <summary>
    /// Returns the explicit connection string from DataLoader preferences (priority) or the main
    /// viewer's preferences.json (fallback). Returns <see langword="null"/> when neither is set,
    /// in which case <see cref="PostgresConnectionResolver.Resolve"/> falls through to env vars.
    /// </summary>
    public static string? TryGetSavedPreferencesConnectionString()
    {
        var dlPrefs = DataLoaderPreferencesStorage.Load();
        if (!string.IsNullOrWhiteSpace(dlPrefs.PostgresConnectionString))
            return dlPrefs.PostgresConnectionString;
        return PostgresConnectionResolver.TryLoadSavedApplicationPreferencesPostgres();
    }

    public static PostgresResolutionResult GetResolution() =>
        PostgresConnectionDiagnostics.ResolveWithDetails(TryGetSavedPreferencesConnectionString());

    /// <summary>Database name from the resolved connection string (no network I/O).</summary>
    public static string? TryGetResolvedDatabaseName()
    {
        try
        {
            var cs = PostgresConnectionResolver.Resolve(TryGetSavedPreferencesConnectionString());
            if (string.IsNullOrEmpty(cs)) return null;
            var b = new NpgsqlConnectionStringBuilder(cs);
            var d = b.Database?.Trim();
            return string.IsNullOrEmpty(d) ? null : d;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Opens hosted PostgreSQL (env, preferences, or explicit).</summary>
    public static ShelterPostgresStore OpenPostgres()
    {
        var cs = PostgresConnectionResolver.Resolve(TryGetSavedPreferencesConnectionString());
        if (string.IsNullOrEmpty(cs))
        {
            throw new InvalidOperationException(
                "No PostgreSQL connection string. Use File → Preferences in this window to save one, or set SUPABASE_DIRECT_URL / POSTGRES_CONNECTION_STRING / DATABASE_URL in .env.");
        }
        var store = new ShelterPostgresStore(cs);
        store.EnsureSchema();
        SeedTreatmentConditionsIfEmpty(store);
        return store;
    }

    /// <summary>Seeds treatment_conditions and condition_schedule from the bundled seed file if both tables are empty.</summary>
    private static void SeedTreatmentConditionsIfEmpty(ShelterPostgresStore store)
    {
        var seedPath = Path.Combine(AppContext.BaseDirectory, "Data", "treatment-conditions-seed.json");
        if (!File.Exists(seedPath))
            return;

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(seedPath));
            var root = doc.RootElement;

            var conditions = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            if (root.TryGetProperty("TreatmentToConditions", out var ttc))
                foreach (var prop in ttc.EnumerateObject())
                {
                    var list = prop.Value.EnumerateArray()
                        .Select(e => e.GetString() ?? "")
                        .Where(s => !string.IsNullOrWhiteSpace(s))
                        .ToList();
                    conditions[prop.Name] = list;
                }

            var weeks = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (root.TryGetProperty("ConditionWeeksUntilNext", out var wun))
                foreach (var prop in wun.EnumerateObject())
                    if (prop.Value.TryGetInt32(out var w))
                        weeks[prop.Name] = w;

            store.SeedTreatmentConditionsIfEmpty(conditions, weeks);
        }
        catch
        {
            /* Seeding is best-effort — a missing or malformed seed file is non-fatal. */
        }
    }
}
