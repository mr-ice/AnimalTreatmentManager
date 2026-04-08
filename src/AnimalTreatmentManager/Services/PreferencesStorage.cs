using System.IO;
using System.Text.Json;
using AnimalTreatmentManager.Models;

namespace AnimalTreatmentManager.Services;

/// <summary>Loads and saves preferences to a JSON file in AppData.</summary>
public static class PreferencesStorage
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private static string GetPreferencesPath()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var dir = Path.Combine(appData, "TexasHumaneHeroes", "AnimalTreatmentManager");
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, "preferences.json");
    }

    public static Preferences Load()
    {
        var path = GetPreferencesPath();
        if (!File.Exists(path))
            return new Preferences();

        try
        {
            var json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<Preferences>(json) ?? new Preferences();
        }
        catch
        {
            return new Preferences();
        }
    }

    public static void Save(Preferences prefs)
    {
        var path = GetPreferencesPath();
        var json = JsonSerializer.Serialize(prefs, JsonOptions);
        File.WriteAllText(path, json);
    }
}
