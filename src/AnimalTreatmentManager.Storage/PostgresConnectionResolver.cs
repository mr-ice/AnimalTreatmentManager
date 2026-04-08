using System.Text.Json;

namespace AnimalTreatmentManager.Storage;

public static class PostgresConnectionResolver
{
    /// <summary>Order used when resolving from environment (first non-empty wins). Direct session URI before pooled/IPv6-prone URLs.</summary>
    public static readonly string[] ResolutionEnvKeys =
    [
        "SUPABASE_DIRECT_URL",
        "SUPABASE_CONNECTION_STRING",
        "POSTGRES_CONNECTION_STRING",
        "DATABASE_URL",
        "SUPABASE_DB_URL"
    ];

    /// <param name="preferenceValue">Optional explicit connection string from app preferences.</param>
    public static string? Resolve(string? preferenceValue)
    {
        var p = preferenceValue?.Trim();
        if (!string.IsNullOrEmpty(p))
            return PostgresConnectionStringHelper.Normalize(p);

        foreach (var key in ResolutionEnvKeys)
        {
            var v = Environment.GetEnvironmentVariable(key)?.Trim();
            if (!string.IsNullOrEmpty(v))
                return PostgresConnectionStringHelper.Normalize(v);
        }

        return null;
    }

    /// <summary>Reads <c>PostgresConnectionString</c> from the main WPF app preferences JSON (if present).</summary>
    public static string? TryLoadSavedApplicationPreferencesPostgres()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var path = Path.Combine(appData, "TexasHumaneHeroes", "AnimalTreatmentManager", "preferences.json");
        if (!File.Exists(path))
            return null;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            if (doc.RootElement.TryGetProperty("PostgresConnectionString", out var el))
                return el.GetString();
        }
        catch
        {
            /* ignore */
        }

        return null;
    }

    /// <summary>Same resolution order as the WPF / Data Loader: saved preferences first, then environment variables.</summary>
    public static string? ResolveFromSavedPreferencesAndEnvironment() =>
        Resolve(TryLoadSavedApplicationPreferencesPostgres());
}
