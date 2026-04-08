using System.Text.Json.Serialization;

namespace ShelterluvReportScraper;

public sealed class ScraperConfig
{
    [JsonPropertyName("browser")]
    public string Browser { get; set; } = "chrome";

    [JsonPropertyName("headless")]
    public bool Headless { get; set; }

    /// <summary>Absolute path where Chrome should save downloads (must exist).</summary>
    [JsonPropertyName("downloadDirectory")]
    public string? DownloadDirectory { get; set; }

    [JsonPropertyName("implicitWaitSeconds")]
    public int ImplicitWaitSeconds { get; set; } = 15;

    /// <summary>Small delay after each action to avoid hammering the site.</summary>
    [JsonPropertyName("actionDelayMs")]
    public int ActionDelayMs { get; set; } = 400;

    [JsonPropertyName("windowWidth")]
    public int WindowWidth { get; set; } = 1400;

    [JsonPropertyName("windowHeight")]
    public int WindowHeight { get; set; } = 900;

    /// <summary>Offset appended to local start/end times for Shelterluv-style ISO query params (e.g. -06:00 or -05:00 for DST).</summary>
    [JsonPropertyName("timeZoneOffset")]
    public string TimeZoneOffset { get; set; } = "-06:00";

    [JsonPropertyName("actions")]
    public List<ScrapeAction> Actions { get; set; } = new();
}

public sealed class ScrapeAction
{
    /// <summary>goto | fill | selectOption | click | pause | waitVisible | waitUrl | waitDownload | clearDownloadsMarker | setChecked | setSwitch | switchWindow | saveDebug</summary>
    [JsonPropertyName("type")]
    public string Type { get; set; } = "";

    [JsonPropertyName("url")]
    public string? Url { get; set; }

    [JsonPropertyName("selector")]
    public string? Selector { get; set; }

    /// <summary>Literal value; supports placeholders {dateFrom}, {dateTo}, {env:VARNAME}.</summary>
    [JsonPropertyName("value")]
    public string? Value { get; set; }

    /// <summary>Use environment / .env value for this key instead of Value.</summary>
    [JsonPropertyName("envKey")]
    public string? EnvKey { get; set; }

    [JsonPropertyName("seconds")]
    public int? Seconds { get; set; }

    [JsonPropertyName("fileGlob")]
    public string? FileGlob { get; set; }

    /// <summary>If true, after click wait for a new window/tab and switch to it (handles Shelterluv &quot;Run report&quot; opening a new window).</summary>
    [JsonPropertyName("opensNewWindow")]
    public bool OpensNewWindow { get; set; }

    /// <summary>For setChecked: desired checkbox state.</summary>
    [JsonPropertyName("checked")]
    public bool? Checked { get; set; }

    /// <summary>For setSwitch: desired <c>aria-checked</c> on a <c>role="switch"</c> control (clicks until it matches).</summary>
    [JsonPropertyName("ariaChecked")]
    public bool? AriaChecked { get; set; }

    /// <summary>For switchWindow: "last" (default), "first", or 0-based index.</summary>
    [JsonPropertyName("window")]
    public string? Window { get; set; }

    /// <summary>For waitUrl: current URL must contain this substring (after placeholder substitution).</summary>
    [JsonPropertyName("urlContains")]
    public string? UrlContains { get; set; }

    /// <summary>For waitUrl: current URL must not contain this substring (e.g. /login).</summary>
    [JsonPropertyName("urlNotContains")]
    public string? UrlNotContains { get; set; }

    /// <summary>For selectOption: <c>text</c> (default), <c>value</c>, or <c>index</c> (0-based).</summary>
    [JsonPropertyName("selectBy")]
    public string? SelectBy { get; set; }

    /// <summary>For waitDownload: rename the downloaded file to this name in <c>downloadDirectory</c> (supports <c>{dateFrom}</c>, <c>{dateTo}</c>).</summary>
    [JsonPropertyName("renameTo")]
    public string? RenameTo { get; set; }
}
