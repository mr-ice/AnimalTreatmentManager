using System.IO;
using System.Text.Json;

namespace AnimalTreatmentManager.DataLoader;

/// <summary>Loads and saves DataLoader preferences to a JSON file in AppData.</summary>
internal static class DataLoaderPreferencesStorage
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private static string GetPreferencesPath()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var dir = Path.Combine(appData, "TexasHumaneHeroes", "AnimalTreatmentDataLoader");
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, "preferences.json");
    }

    public static DataLoaderPreferences Load()
    {
        var path = GetPreferencesPath();
        if (!File.Exists(path))
            return new DataLoaderPreferences();
        try
        {
            var json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<DataLoaderPreferences>(json) ?? new DataLoaderPreferences();
        }
        catch
        {
            return new DataLoaderPreferences();
        }
    }

    public static void Save(DataLoaderPreferences prefs)
    {
        var path = GetPreferencesPath();
        var json = JsonSerializer.Serialize(prefs, JsonOptions);
        File.WriteAllText(path, json);
    }
}
