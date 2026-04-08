using System.IO;
using System.Text;

namespace AnimalTreatmentManager.Services;

/// <summary>Writes timestamped, level-filtered messages to a log file.</summary>
public static class FileLogger
{
    public const string Off = "Off";
    public const string Error = "Error";
    public const string Warn = "Warn";
    public const string Info = "Info";
    public const string Debug = "Debug";

    private static readonly object Lock = new();
    private static int _levelRank = -1; // Off
    private static string _currentPath = "";

    private static readonly Dictionary<string, int> LevelRanks = new(StringComparer.OrdinalIgnoreCase)
    {
        [Off] = 0,
        [Error] = 1,
        [Warn] = 2,
        [Info] = 3,
        [Debug] = 4
    };

    /// <summary>Configure logging. Call once at startup. path can be empty to use default (AppData/.../app.log).</summary>
    public static void Configure(string level, string path)
    {
        lock (Lock)
        {
            _levelRank = LevelRanks.TryGetValue(level?.Trim() ?? "", out var r) ? r : 0;
            if (string.IsNullOrWhiteSpace(path))
            {
                var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                var dir = Path.Combine(appData, "TexasHumaneHeroes", "AnimalTreatmentManager");
                Directory.CreateDirectory(dir);
                _currentPath = Path.Combine(dir, "app.log");
            }
            else
            {
                _currentPath = path.Trim();
                var dir = Path.GetDirectoryName(_currentPath);
                if (!string.IsNullOrEmpty(dir))
                    Directory.CreateDirectory(dir);
            }
        }
    }

    /// <summary>True when level is Info or Debug (caller can log info-level messages).</summary>
    public static bool IsInfoOrHigher
    {
        get { lock (Lock) return _levelRank >= 3; }
    }

    /// <summary>True when level is Debug.</summary>
    public static bool IsDebug
    {
        get { lock (Lock) return _levelRank >= 4; }
    }

    /// <summary>Gets the configured log file path.</summary>
    public static string CurrentPath
    {
        get { lock (Lock) return _currentPath; }
    }

    public static void LogError(string message) => Log(Error, message);
    public static void LogWarn(string message) => Log(Warn, message);
    public static void LogInfo(string message) => Log(Info, message);
    public static void LogDebug(string message) => Log(Debug, message);

    public static void Log(string level, string message)
    {
        if (string.IsNullOrEmpty(message)) return;
        if (!LevelRanks.TryGetValue(level?.Trim() ?? "", out var messageRank))
            return;
        lock (Lock)
        {
            if (_levelRank <= 0 || messageRank > _levelRank || string.IsNullOrEmpty(_currentPath))
                return;
            try
            {
                var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{level}] {message}{Environment.NewLine}";
                File.AppendAllText(_currentPath, line, Encoding.UTF8);
            }
            catch
            {
                // ignore write errors
            }
        }
    }
}
