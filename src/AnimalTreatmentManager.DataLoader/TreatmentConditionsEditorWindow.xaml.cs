using System.Collections.ObjectModel;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using AnimalTreatmentManager.Core;
using AnimalTreatmentManager.Storage;
using Microsoft.Win32;

namespace AnimalTreatmentManager.DataLoader;

public partial class TreatmentConditionsEditorWindow : Window
{
    private readonly IShelterDataStore _store;
    private readonly ObservableCollection<TreatmentMappingItem> _items = new();

    private static readonly JsonSerializerOptions JsonWriteOptions = new() { WriteIndented = true };
    private static readonly JsonSerializerOptions JsonReadOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    public TreatmentConditionsEditorWindow(IShelterDataStore store)
    {
        _store = store;
        InitializeComponent();
        MappingsGrid.DataContext = _items;
        LoadMappings();
        LoadScheduleWeeks();
    }

    private void LoadMappings()
    {
        _items.Clear();
        var map = _store.LoadTreatmentConditions();
        foreach (var kv in map.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
        {
            var item = new TreatmentMappingItem { TreatmentName = kv.Key };
            item.SetConditions(kv.Value);
            _items.Add(item);
        }
    }

    private void LoadScheduleWeeks()
    {
        var weeks = _store.LoadConditionScheduleWeeks();
        SetWeeks(WeeksFleaTick, "Flea/Tick", 12);
        SetWeeks(WeeksHeartworm, "Heartworm", 4);
        SetWeeks(WeeksRabies, "Rabies", 52);
        SetWeeks(WeeksBordatella, "Bordetella", 26);
        SetWeeks(WeeksDAPP, "DAPP", 52);
        SetWeeks(WeeksFVRCP, "FVRCP", 52);

        void SetWeeks(TextBox box, string condition, int defaultVal)
        {
            box.Text = weeks.TryGetValue(condition, out var w) ? w.ToString() : defaultVal.ToString();
        }
    }

    private static int GetWeeksFromBox(TextBox box, int defaultVal = 12)
    {
        if (int.TryParse(box.Text?.Trim(), out var w) && w >= 1 && w <= 999)
            return w;
        return defaultVal;
    }

    private void AddButton_Click(object sender, RoutedEventArgs e)
    {
        _items.Add(new TreatmentMappingItem());
    }

    private void RemoveButton_Click(object sender, RoutedEventArgs e)
    {
        if (MappingsGrid.SelectedItem is TreatmentMappingItem item)
            _items.Remove(item);
    }

    private void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        var map = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in _items)
        {
            var name = (item.TreatmentName ?? "").Trim();
            if (string.IsNullOrEmpty(name)) continue;
            map[name] = item.GetConditions();
        }
        _store.SaveTreatmentConditions(map);

        var weeks = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["Flea/Tick"] = GetWeeksFromBox(WeeksFleaTick, 12),
            ["Heartworm"] = GetWeeksFromBox(WeeksHeartworm, 4),
            ["Rabies"] = GetWeeksFromBox(WeeksRabies, 52),
            ["Bordetella"] = GetWeeksFromBox(WeeksBordatella, 26),
            ["DAPP"] = GetWeeksFromBox(WeeksDAPP, 52),
            ["FVRCP"] = GetWeeksFromBox(WeeksFVRCP, 52)
        };
        _store.SaveConditionScheduleWeeks(weeks);

        DialogResult = true;
        Close();
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void ExportButton_Click(object sender, RoutedEventArgs e)
    {
        var includeUnassigned = MessageBox.Show(
            "Include treatments that have no conditions assigned?\n\n" +
            "Yes — export every row (teammates can see product names still to be mapped).\n" +
            "No — only rows with at least one condition checked.",
            "Export treatment conditions",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question) == MessageBoxResult.Yes;

        var dlg = new SaveFileDialog
        {
            Title = "Export treatment conditions",
            Filter = "JSON (*.json)|*.json|All files (*.*)|*.*",
            DefaultExt = ".json",
            FileName = "treatment-conditions-export.json"
        };
        if (dlg.ShowDialog() != true)
            return;

        var map = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in _items)
        {
            var name = (item.TreatmentName ?? "").Trim();
            if (string.IsNullOrEmpty(name)) continue;
            var conditions = item.GetConditions();
            if (conditions.Count > 0)
                map[name] = conditions.ToList();
            else if (includeUnassigned)
                map[name] = new List<string>();
        }

        var weeks = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["Flea/Tick"] = GetWeeksFromBox(WeeksFleaTick, 12),
            ["Heartworm"] = GetWeeksFromBox(WeeksHeartworm, 4),
            ["Rabies"] = GetWeeksFromBox(WeeksRabies, 52),
            ["Bordetella"] = GetWeeksFromBox(WeeksBordatella, 26),
            ["DAPP"] = GetWeeksFromBox(WeeksDAPP, 52),
            ["FVRCP"] = GetWeeksFromBox(WeeksFVRCP, 52)
        };
        // Carry through the Altered schedule week from the DB (not shown in the editor UI).
        var dbWeeks = _store.LoadConditionScheduleWeeks();
        if (dbWeeks.TryGetValue("Altered", out var alteredWeeks))
            weeks["Altered"] = alteredWeeks;

        var config = new TreatmentConditionConfig
        {
            TreatmentToConditions = map,
            ConditionWeeksUntilNext = weeks
        };

        try
        {
            File.WriteAllText(dlg.FileName, JsonSerializer.Serialize(config, JsonWriteOptions));
            MessageBox.Show($"Saved:\n{dlg.FileName}", "Export", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Export failed:\n{ex.Message}", "Export", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ImportButton_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Import treatment conditions",
            Filter = "JSON (*.json)|*.json|All files (*.*)|*.*",
            CheckFileExists = true
        };
        if (dlg.ShowDialog() != true)
            return;

        string json;
        try
        {
            json = File.ReadAllText(dlg.FileName);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Could not read file:\n{ex.Message}", "Import", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        TreatmentConditionConfig? loaded;
        try
        {
            loaded = JsonSerializer.Deserialize<TreatmentConditionConfig>(json, JsonReadOptions);
        }
        catch
        {
            loaded = null;
        }

        if (loaded == null)
        {
            MessageBox.Show("The file could not be read as treatment conditions JSON.", "Import", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        loaded.TreatmentToConditions ??= new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        if (loaded.TreatmentToConditions.Count == 0 &&
            (loaded.ConditionWeeksUntilNext == null || loaded.ConditionWeeksUntilNext.Count == 0))
        {
            MessageBox.Show("The file contains no treatment mappings and no schedule weeks.", "Import", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var mode = MessageBox.Show(
            "Yes — Merge: add or update rows for each treatment in the file; other rows stay as they are.\n\n" +
            "No — Replace: remove all rows and load only what is in the file.\n\n" +
            "Cancel — Do not import.",
            "Import treatment conditions",
            MessageBoxButton.YesNoCancel,
            MessageBoxImage.Question);
        if (mode == MessageBoxResult.Cancel)
            return;

        if (mode == MessageBoxResult.No)
        {
            var confirm = MessageBox.Show(
                "Replace will remove every treatment row in the editor and load only the file. Continue?",
                "Import treatment conditions",
                MessageBoxButton.OKCancel,
                MessageBoxImage.Warning);
            if (confirm != MessageBoxResult.OK)
                return;
            _items.Clear();
        }

        var byName = new Dictionary<string, TreatmentMappingItem>(StringComparer.OrdinalIgnoreCase);
        foreach (var i in _items)
        {
            var k = (i.TreatmentName ?? "").Trim();
            if (string.IsNullOrEmpty(k)) continue;
            byName[k] = i;
        }

        foreach (var kv in loaded.TreatmentToConditions.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
        {
            var name = (kv.Key ?? "").Trim();
            if (string.IsNullOrEmpty(name)) continue;
            var list = kv.Value?
                .Where(c => !string.IsNullOrWhiteSpace(c))
                .Select(c => c!.Trim())
                .ToList() ?? new List<string>();
            TreatmentMappingItem item;
            if (byName.TryGetValue(name, out var existing))
                item = existing;
            else
            {
                item = new TreatmentMappingItem { TreatmentName = name };
                _items.Add(item);
                byName[name] = item;
            }
            item.SetConditions(list);
        }

        if (loaded.ConditionWeeksUntilNext != null && loaded.ConditionWeeksUntilNext.Count > 0)
        {
            void ApplyWeeks(TextBox box, params string[] conditionKeys)
            {
                foreach (var key in conditionKeys)
                {
                    if (loaded.ConditionWeeksUntilNext!.TryGetValue(key, out var w) && w >= 1 && w <= 999)
                    {
                        box.Text = w.ToString();
                        return;
                    }
                }
            }
            ApplyWeeks(WeeksFleaTick, "Flea/Tick");
            ApplyWeeks(WeeksHeartworm, "Heartworm");
            ApplyWeeks(WeeksRabies, "Rabies");
            ApplyWeeks(WeeksBordatella, "Bordetella", "Bordatella");
            ApplyWeeks(WeeksDAPP, "DAPP");
            ApplyWeeks(WeeksFVRCP, "FVRCP");
        }

        MessageBox.Show(
            mode == MessageBoxResult.Yes
                ? "Merged imported mappings into the list. Click Save to write them to the database."
                : "Replaced the list from the file. Click Save to write them to the database.",
            "Import",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }
}
