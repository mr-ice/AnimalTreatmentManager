namespace AnimalTreatmentManager.Models;

/// <summary>User preferences.</summary>
public sealed class Preferences
{
    /// <summary>
    /// Prefix for Shelterluv profile URLs when ingesting animals from the API, e.g. <c>TXHH-A</c> + API id <c>8713</c> → <c>TXHH-A-8713</c>.
    /// Empty: fall back to API Internal-ID until you set this.
    /// </summary>
    public string ShelterluvAnimalUrlPrefix { get; set; } = string.Empty;

    /// <summary>Log level: Off, Error, Warn, Info, Debug. Saved and applied on next run.</summary>
    public string LogLevel { get; set; } = "Off";

    /// <summary>Log file path. If empty, default location is used.</summary>
    public string LogFilePath { get; set; } = string.Empty;
}
