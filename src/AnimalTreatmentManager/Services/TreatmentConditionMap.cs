using System.IO;
using System.Text.Json;
using AnimalTreatmentManager.Core;

namespace AnimalTreatmentManager.Services;

/// <summary>Loads and saves treatment-to-condition mappings; provides lookup with built-in defaults.</summary>
public static class TreatmentConditionMap
{
    public static readonly IReadOnlyList<string> KnownConditions = new[]
    {
        "Flea/Tick", "Heartworm", "Rabies", "Bordetella", "DAPP", "FVRCP", "Altered"
    };

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private static readonly JsonSerializerOptions JsonReadOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    // Session caches — populated on first call; saves update in-place so Supabase is not re-fetched mid-session.
    private static Dictionary<string, List<string>>? _sessionMappings;
    private static Dictionary<string, int>? _sessionScheduleWeeks;

    /// <summary>Serializes a config for export (same shape as AppData <c>treatment-conditions.json</c>).</summary>
    public static string SerializeConfigForExport(TreatmentConditionConfig config) =>
        JsonSerializer.Serialize(config, JsonOptions);

    /// <summary>Parses JSON from a shared export file.</summary>
    public static TreatmentConditionConfig? DeserializeConfigFromJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            return JsonSerializer.Deserialize<TreatmentConditionConfig>(json, JsonReadOptions);
        }
        catch
        {
            return null;
        }
    }

    private static string GetConfigPath()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var dir = Path.Combine(appData, "TexasHumaneHeroes", "AnimalTreatmentManager");
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, "treatment-conditions.json");
    }

    /// <summary>Returns built-in default mappings for common products (combo products map to multiple conditions).</summary>
    private static Dictionary<string, List<string>> GetDefaultMappings()
    {
        var m = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        void Add(string treatment, params string[] conditions)
        {
            m[treatment.Trim()] = conditions.ToList();
        }

        Add("Pyrantel", "Flea/Tick");

        return m;
    }

    /// <summary>
    /// Loads treatment→conditions mappings. Tries Supabase first (read-only, publishable key);
    /// falls back to the local AppData file (or seed JSON) if offline. Result is cached for the session.
    /// </summary>
    public static Dictionary<string, List<string>> LoadMappings()
    {
        if (_sessionMappings != null)
            return _sessionMappings;

        _sessionMappings = LoadMappingsCore();
        return _sessionMappings;
    }

    private static Dictionary<string, List<string>> LoadMappingsCore()
    {
        var defaults = GetDefaultMappings();

        // Try Supabase first (read-only publishable key).
        var supabase = SupabaseDataService.TryLoadTreatmentConditions();
        if (supabase != null)
        {
            var result = new Dictionary<string, List<string>>(defaults, StringComparer.OrdinalIgnoreCase);
            foreach (var kv in supabase)
            {
                var key = (kv.Key ?? "").Trim();
                if (string.IsNullOrEmpty(key)) continue;
                var list = (kv.Value ?? new List<string>())
                    .Where(c => !string.IsNullOrWhiteSpace(c))
                    .Select(c => NormalizeConditionName(c.Trim()))
                    .Where(c => !string.IsNullOrWhiteSpace(c))
                    .ToList();
                result[key] = list;
            }
            return result;
        }

        // Fall back to local AppData file (or seed JSON).
        var config = LoadConfig();
        if (config?.TreatmentToConditions == null || config.TreatmentToConditions.Count == 0)
            return new Dictionary<string, List<string>>(defaults, StringComparer.OrdinalIgnoreCase);

        var fallback = new Dictionary<string, List<string>>(defaults, StringComparer.OrdinalIgnoreCase);
        foreach (var kv in config.TreatmentToConditions)
        {
            var key = (kv.Key ?? "").Trim();
            if (string.IsNullOrEmpty(key)) continue;
            var list = kv.Value?
                .Where(c => !string.IsNullOrWhiteSpace(c))
                .Select(c => NormalizeConditionName(c!.Trim()))
                .Where(c => !string.IsNullOrWhiteSpace(c))
                .ToList() ?? new List<string>();
            fallback[key] = list;
        }
        return fallback;
    }


    /// <summary>Gets conditions for a treatment name (trimmed, case-insensitive). Tries exact match first, then unanchored substring match (product name contains pattern). Patterns are normalized by stripping leading/trailing *. Returns empty list if unknown.</summary>
    public static IReadOnlyList<string> GetConditionsForTreatment(string treatmentName, IReadOnlyDictionary<string, List<string>>? mappings = null)
    {
        var map = mappings ?? LoadMappings();
        var matched = GetExplicitConditionsForTreatment(treatmentName, map);
        if (matched.Count > 0) return matched;

        return GetInferredConditions(treatmentName);
    }

    /// <summary>Returns only explicit configured mapping matches (no fallback inference).</summary>
    public static IReadOnlyList<string> GetExplicitConditionsForTreatment(string treatmentName, IReadOnlyDictionary<string, List<string>>? mappings = null)
    {
        var map = mappings ?? LoadMappings();
        return TreatmentConditionMatcher.GetConditionsForTreatment(treatmentName, map);
    }

    /// <summary>Returns fallback inferred conditions from treatment text when explicit mappings do not match.</summary>
    public static IReadOnlyList<string> GetInferredConditions(string treatmentName)
    {
        var name = (treatmentName ?? "").Trim();
        if (name.Length == 0) return Array.Empty<string>();
        var lower = name.ToLowerInvariant();
        var inferred = new List<string>();

        if (lower.Contains("rabies"))
            inferred.Add("Rabies");
        if (lower.Contains("bordetella") || lower.Contains("bordatella"))
            inferred.Add("Bordetella");
        if (lower.Contains("fvrcp"))
            inferred.Add("FVRCP");
        if (lower.Contains("dapp") || lower.Contains("dhpp"))
            inferred.Add("DAPP");
        if (lower.Contains("spay") || lower.Contains("neuter") || lower.Contains("castrat") || lower.Contains("ovariohysterectomy"))
            inferred.Add("Altered");

        return inferred.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Strips leading/trailing * and trims; used for unanchored substring matching. Delegates to Core.</summary>
    public static string NormalizePatternForSubstring(string pattern) => TreatmentConditionMatcher.NormalizePatternForSubstring(pattern);

    /// <summary>Default weeks until next treatment per condition (schedule interval).</summary>
    private static Dictionary<string, int> GetDefaultWeeksUntilNext()
    {
        var d = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in KnownConditions)
            d[c] = c.Equals("Flea/Tick", StringComparison.OrdinalIgnoreCase) ? 12
                : c.Equals("Heartworm", StringComparison.OrdinalIgnoreCase) ? 4
                : c.Equals("Rabies", StringComparison.OrdinalIgnoreCase) ? 52
                : c.Equals("Bordetella", StringComparison.OrdinalIgnoreCase) ? 26
                : c.Equals("DAPP", StringComparison.OrdinalIgnoreCase) ? 52
                : c.Equals("FVRCP", StringComparison.OrdinalIgnoreCase) ? 52
                : c.Equals("Altered", StringComparison.OrdinalIgnoreCase) ? 520
                : 12;
        return d;
    }

    /// <summary>Path to the seed file (Data/treatment-conditions-seed.json next to the app).</summary>
    public static string GetSeedPath()
    {
        var baseDir = AppDomain.CurrentDomain.BaseDirectory;
        return Path.Combine(baseDir, "Data", "treatment-conditions-seed.json");
    }

    /// <summary>Loads TreatmentToConditions from the seed file if it exists. Used to merge pattern mappings into the editor.</summary>
    public static Dictionary<string, List<string>>? LoadSeedMappings()
    {
        var path = GetSeedPath();
        if (!File.Exists(path)) return null;
        try
        {
            var json = File.ReadAllText(path);
            var config = JsonSerializer.Deserialize<TreatmentConditionConfig>(json);
            if (config?.TreatmentToConditions == null || config.TreatmentToConditions.Count == 0) return null;
            return config.TreatmentToConditions.ToDictionary(kv => kv.Key, kv => kv.Value.ToList(), StringComparer.OrdinalIgnoreCase);
        }
        catch { return null; }
    }

    /// <summary>Loads the full config from disk. If config does not exist, copies seed file from Data/ if present, then loads.</summary>
    private static TreatmentConditionConfig? LoadConfig()
    {
        var path = GetConfigPath();
        if (!File.Exists(path))
        {
            var seedPath = GetSeedPath();
            if (File.Exists(seedPath))
            {
                try
                {
                    File.Copy(seedPath, path);
                }
                catch { /* ignore */ }
            }
        }
        if (!File.Exists(path)) return null;
        try
        {
            var json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<TreatmentConditionConfig>(json);
        }
        catch { return null; }
    }

    /// <summary>
    /// Loads condition→weeks mappings. Tries Supabase first (read-only, publishable key);
    /// falls back to the local AppData file (or defaults) if offline. Result is cached for the session.
    /// </summary>
    public static Dictionary<string, int> LoadScheduleWeeks()
    {
        if (_sessionScheduleWeeks != null)
            return _sessionScheduleWeeks;

        _sessionScheduleWeeks = LoadScheduleWeeksCore();
        return _sessionScheduleWeeks;
    }

    private static Dictionary<string, int> LoadScheduleWeeksCore()
    {
        var defaults = GetDefaultWeeksUntilNext();

        // Try Supabase first.
        var supabase = SupabaseDataService.TryLoadConditionScheduleWeeks();
        if (supabase != null)
        {
            var result = new Dictionary<string, int>(defaults, StringComparer.OrdinalIgnoreCase);
            foreach (var kv in supabase)
            {
                var key = NormalizeConditionName((kv.Key ?? "").Trim());
                if (string.IsNullOrEmpty(key) || kv.Value < 1) continue;
                result[key] = kv.Value;
            }
            return result;
        }

        // Fall back to local AppData file.
        var config = LoadConfig();
        if (config?.ConditionWeeksUntilNext == null || config.ConditionWeeksUntilNext.Count == 0)
            return new Dictionary<string, int>(defaults, StringComparer.OrdinalIgnoreCase);
        var fallback = new Dictionary<string, int>(defaults, StringComparer.OrdinalIgnoreCase);
        foreach (var kv in config.ConditionWeeksUntilNext)
        {
            var key = NormalizeConditionName((kv.Key ?? "").Trim());
            if (string.IsNullOrEmpty(key) || kv.Value < 1) continue;
            fallback[key] = kv.Value;
        }
        return fallback;
    }

    /// <summary>Saves weeks until next treatment per condition. Preserves treatment-to-conditions mapping.</summary>
    public static void SaveScheduleWeeks(Dictionary<string, int> weeks)
    {
        var config = LoadConfig() ?? new TreatmentConditionConfig();
        config.ConditionWeeksUntilNext = weeks.ToDictionary(kv => NormalizeConditionName(kv.Key), kv => kv.Value, StringComparer.OrdinalIgnoreCase);
        if (config.TreatmentToConditions == null || config.TreatmentToConditions.Count == 0)
        {
            var defaults = GetDefaultMappings();
            config.TreatmentToConditions = defaults.ToDictionary(kv => kv.Key, kv => kv.Value.ToList(), StringComparer.OrdinalIgnoreCase);
        }
        var path = GetConfigPath();
        var json = JsonSerializer.Serialize(config, JsonOptions);
        File.WriteAllText(path, json);
        _sessionScheduleWeeks = new Dictionary<string, int>(weeks, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>SaveMappings preserves ConditionWeeksUntilNext when saving and updates the session cache.</summary>
    public static void SaveMappings(Dictionary<string, List<string>> mappings)
    {
        var config = LoadConfig() ?? new TreatmentConditionConfig();
        config.TreatmentToConditions = mappings.ToDictionary(
            kv => kv.Key,
            kv => kv.Value.Select(NormalizeConditionName).Where(c => !string.IsNullOrWhiteSpace(c)).ToList(),
            StringComparer.OrdinalIgnoreCase);
        if (config.ConditionWeeksUntilNext == null || config.ConditionWeeksUntilNext.Count == 0)
            config.ConditionWeeksUntilNext = GetDefaultWeeksUntilNext().ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase);
        var path = GetConfigPath();
        var json = JsonSerializer.Serialize(config, JsonOptions);
        File.WriteAllText(path, json);
        _sessionMappings = new Dictionary<string, List<string>>(mappings, StringComparer.OrdinalIgnoreCase);
    }

    private static string NormalizeConditionName(string value)
    {
        if (string.Equals(value, "Bordatella", StringComparison.OrdinalIgnoreCase))
            return "Bordetella";
        return value;
    }
}
