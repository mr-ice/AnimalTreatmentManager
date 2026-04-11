namespace AnimalTreatmentManager.DataLoader;

/// <summary>Operator-facing credentials and settings saved by the DataLoader Preferences window.</summary>
public sealed class DataLoaderPreferences
{
    /// <summary>
    /// PostgreSQL connection string (Npgsql key=value or URI). If set, takes priority over the main
    /// viewer's preferences.json and .env environment variables.
    /// </summary>
    public string PostgresConnectionString { get; set; } = string.Empty;

    /// <summary>Shelterluv web login username (SHELTERLUV_USERNAME). Used when the key is absent from .env.</summary>
    public string ShelterluvUsername { get; set; } = string.Empty;

    /// <summary>Shelterluv web login password (SHELTERLUV_PASSWORD). Used when the key is absent from .env.</summary>
    public string ShelterluvPassword { get; set; } = string.Empty;
}
