using AnimalTreatmentManager.Storage;
using Npgsql;

namespace AnimalTreatmentManager.DataLoader;

internal static class DataLoaderConnection
{
    public static PostgresResolutionResult GetResolution() =>
        PostgresConnectionDiagnostics.ResolveWithDetails(PostgresConnectionResolver.TryLoadSavedApplicationPreferencesPostgres());

    /// <summary>Database name from the resolved connection string (no network I/O).</summary>
    public static string? TryGetResolvedDatabaseName()
    {
        try
        {
            var cs = PostgresConnectionResolver.ResolveFromSavedPreferencesAndEnvironment();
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
        var cs = PostgresConnectionResolver.ResolveFromSavedPreferencesAndEnvironment();
        if (string.IsNullOrEmpty(cs))
        {
            throw new InvalidOperationException(
                "No PostgreSQL connection string. Set SUPABASE_DIRECT_URL (recommended on hosts without IPv6) or POSTGRES_CONNECTION_STRING / SUPABASE_CONNECTION_STRING / DATABASE_URL in .env, or save one in the main app Preferences.");
        }
        var store = new ShelterPostgresStore(cs);
        store.EnsureSchema();
        return store;
    }
}
