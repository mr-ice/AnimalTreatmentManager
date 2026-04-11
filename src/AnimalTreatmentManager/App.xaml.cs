using System.Windows;
using AnimalTreatmentManager.Models;
using AnimalTreatmentManager.Services;

namespace AnimalTreatmentManager;

/// <summary>
/// Interaction logic for App.xaml
/// </summary>
public partial class App : System.Windows.Application
{
    /// <summary>True when the app was started with --debug or log level is Debug (messages saved to log file).</summary>
    public static bool IsDebug { get; private set; }

    protected override void OnStartup(System.Windows.StartupEventArgs e)
    {
        // Do NOT call DotEnvLoader here. AnimalTreatmentManager reads connection settings
        // from saved Preferences only. SUPABASE_API_KEY / SUPABASE_PASSWORD are exclusive
        // to AnimalTreatmentManager.DataLoader, which loads .env on its own startup.
        var args = e?.Args ?? Environment.GetCommandLineArgs();
        var prefs = PreferencesStorage.Load();

        var logLevel = prefs.LogLevel?.Trim() ?? FileLogger.Info;
        var logPath = prefs.LogFilePath?.Trim() ?? "";

        for (var i = 0; i < args.Length; i++)
        {
            var a = args[i]?.Trim() ?? "";
            if (string.Equals(a, "--debug", StringComparison.OrdinalIgnoreCase) || string.Equals(a, "/debug", StringComparison.OrdinalIgnoreCase))
                logLevel = FileLogger.Debug;
            else if ((a.StartsWith("--log-level=", StringComparison.OrdinalIgnoreCase) || a.StartsWith("/log-level=", StringComparison.OrdinalIgnoreCase))
                && a.Length > 11)
                logLevel = a.Substring(a.IndexOf('=') + 1).Trim();
            else if ((a.StartsWith("--log-file=", StringComparison.OrdinalIgnoreCase) || a.StartsWith("/log-file=", StringComparison.OrdinalIgnoreCase))
                && a.Length > 10)
                logPath = a.Substring(a.IndexOf('=') + 1).Trim();
            else if (string.Equals(a, "--log-level", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                logLevel = args[++i]?.Trim() ?? logLevel;
            else if (string.Equals(a, "--log-file", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                logPath = args[++i]?.Trim() ?? logPath;
        }

        if (string.IsNullOrWhiteSpace(logLevel) || string.Equals(logLevel, FileLogger.Off, StringComparison.OrdinalIgnoreCase))
            logLevel = FileLogger.Info;
        IsDebug = string.Equals(logLevel, FileLogger.Debug, StringComparison.OrdinalIgnoreCase);
        FileLogger.Configure(logLevel, logPath);
        FileLogger.LogInfo($"Application startup. Log level={logLevel}.");
        base.OnStartup(e);
    }
}

