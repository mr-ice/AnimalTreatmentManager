namespace AnimalTreatmentManager.Storage;

/// <summary>Loads KEY=VALUE lines from a <c>.env</c> file into process environment variables.</summary>
public static class DotEnvLoader
{
    /// <summary>Loads KEY=VALUE lines. Does not override existing environment variables unless <paramref name="overrideExisting"/>.</summary>
    public static void LoadIntoEnvironment(string? path, bool overrideExisting = false)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return;

        foreach (var line in File.ReadAllLines(path))
        {
            var trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith('#'))
                continue;
            var eq = trimmed.IndexOf('=');
            if (eq <= 0) continue;
            var key = trimmed[..eq].Trim();
            var value = trimmed[(eq + 1)..].Trim();
            if (value.StartsWith('"') && value.EndsWith('"') && value.Length >= 2)
                value = value[1..^1].Replace("\\\"", "\"", StringComparison.Ordinal);
            if (string.IsNullOrEmpty(key)) continue;
            if (!overrideExisting && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(key)))
                continue;
            Environment.SetEnvironmentVariable(key, value);
        }
    }

    /// <summary>Walks up from <see cref="AppContext.BaseDirectory"/> to find the first <c>.env</c> file.</summary>
    public static string? FindDefaultEnvFile()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            var candidate = Path.Combine(dir.FullName, ".env");
            if (File.Exists(candidate))
                return candidate;
            dir = dir.Parent;
        }
        return null;
    }

    public static void LoadDefault(bool overrideExisting = false) =>
        LoadIntoEnvironment(FindDefaultEnvFile(), overrideExisting);
}
