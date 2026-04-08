namespace AnimalTreatmentManager.Models;

/// <summary>User preferences.</summary>
public sealed class Preferences
{
    /// <summary>Path to load data from: a directory, a .zip file, or a single file (directory of file is used when loading).</summary>
    public string DataSourcePath { get; set; } = string.Empty;

    /// <summary>When set (or when POSTGRES_* env vars are set after loading .env), the app loads from hosted PostgreSQL; otherwise Excel/zip from <see cref="DataSourcePath"/>.</summary>
    public string PostgresConnectionString { get; set; } = string.Empty;

    /// <summary>
    /// Prefix for Shelterluv profile URLs when ingesting animals from the API, e.g. <c>TXHH-A</c> + API id <c>8713</c> → <c>TXHH-A-8713</c>.
    /// Mirrors <c>SHELTERLUV_ANIMAL_URL_PREFIX</c> in <c>.env</c> for CLI sync. Empty: fall back to API Internal-ID in the app until you set this.
    /// </summary>
    public string ShelterluvAnimalUrlPrefix { get; set; } = string.Empty;

    /// <summary>Log level: Off, Error, Warn, Info, Debug. Saved and applied on next run.</summary>
    public string LogLevel { get; set; } = "Off";

    /// <summary>Log file path. If empty, default location is used. Saved in preferences.</summary>
    public string LogFilePath { get; set; } = string.Empty;
}
