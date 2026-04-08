using System.Data;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using AnimalTreatmentManager.Models;
using AnimalTreatmentManager.Services;
using AnimalTreatmentManager.Storage;

namespace AnimalTreatmentManager;

public partial class MainWindow : Window
{
    private Preferences _prefs = null!;
    private string _currentSourcePath = string.Empty;
    private IReadOnlyList<string> _loadedAnimalPopulationPaths = Array.Empty<string>();
    private DataTable? _dataTable;
    private DataView? _dataView;
    private DataTable? _treatmentsTable;
    private DataView? _treatmentsView;
    private DataTable? _proceduresTable;
    private DataView? _proceduresView;
    private DataTable? _vaccinesTable;
    private DataView? _vaccinesView;
    private DateTime? _dataAsOfDate;
    private DateTime? _lastShelterluvSyncUtc;
    private IReadOnlyDictionary<string, (string Name, string Species, string Breed, string Location)> _populationLookup = new Dictionary<string, (string, string, string, string)>();
    private IReadOnlyList<(string ColumnName, string FieldKey)> _treatmentMismatchColumns = Array.Empty<(string, string)>();
    private string? _treatmentAnimalIdColumn;
    private DataView? _currentFilterView;
    private DataTable? _currentFilterTable;
    private DataTable? _scheduleTable;
    private DataView? _scheduleView;
    private IReadOnlyDictionary<string, int> _scheduleWeeks = new Dictionary<string, int>();

    public MainWindow()
    {
        InitializeComponent();
    }

    private void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        _prefs = PreferencesStorage.Load();
        RefreshLogTab();
        var pgCs = PostgresConnectionResolver.Resolve(_prefs.PostgresConnectionString);
        if (!string.IsNullOrEmpty(pgCs))
        {
            try
            {
                FileLogger.LogInfo("Loading from PostgreSQL (hosted).");
                using var pg = new ShelterPostgresStore(pgCs);
                _currentSourcePath = "PostgreSQL";
                _loadedAnimalPopulationPaths = Array.Empty<string>();
                LoadFromStore(pg);
                return;
            }
            catch (Exception ex)
            {
                FileLogger.LogError($"PostgreSQL load failed: {ex}");
                MessageBox.Show(
                    $"Could not load from PostgreSQL.\n\n{ex.Message}\n\nFalling back to Excel if configured.",
                    "Load data",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                RefreshLogTab();
            }
        }

        if (!string.IsNullOrWhiteSpace(_prefs.DataSourcePath) &&
            DataSourceResolver.TryGetAnimalPopulationPaths(_prefs.DataSourcePath, out var paths))
        {
            LoadFromPaths(_prefs.DataSourcePath, paths);
        }
    }

    private void Load_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Select file or folder",
            Filter = "Excel and Zip (*.xlsx;*.zip)|*.xlsx;*.zip|All files (*.*)|*.*",
            CheckFileExists = false,
            ValidateNames = false
        };
        if (dlg.ShowDialog() != true)
            return;
        var path = (dlg.FileName ?? string.Empty).Trim();
        if (path.Length == 0)
            return;
        TryLoadAndSaveSource(path);
    }

    private void TryLoadAndSaveSource(string sourcePath)
    {
        FileLogger.LogInfo($"Load requested for source: {sourcePath}");
        if (!DataSourceResolver.TryGetAnimalPopulationPaths(sourcePath, out var paths))
        {
            MessageBox.Show(
                "The selected path does not exist or contains no animal-population*.xlsx files.",
                "Load data",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            FileLogger.LogWarn($"No animal-population files found for source: {sourcePath}");
            RefreshLogTab();
            return;
        }
        LoadFromPaths(sourcePath, paths);
        _prefs.DataSourcePath = sourcePath;
        PreferencesStorage.Save(_prefs);
    }

    /// <summary>Loads grids from an open PostgreSQL store.</summary>
    private void LoadFromStore(IShelterDataStore repo)
    {
        repo.EnsureSchema();
        var table = repo.LoadRowJsonTable(ShelterDataset.Animals);
        FileLogger.LogInfo($"Population rows from database: {table.Rows.Count}");

        BindPopulationGrid(table);

        _populationLookup = TreatmentsLoader.BuildPopulationLookup(table);
        var populationIds = new HashSet<string>(_populationLookup.Keys, StringComparer.OrdinalIgnoreCase);

        _treatmentsTable = PrepareTreatmentTableFromRaw(repo.LoadRowJsonTable(ShelterDataset.Treatments), populationIds, "Treatments");
        _proceduresTable = PrepareTreatmentTableFromRaw(repo.LoadRowJsonTable(ShelterDataset.Procedures), populationIds, "Procedures");
        _vaccinesTable = PrepareTreatmentTableFromRaw(repo.LoadRowJsonTable(ShelterDataset.Vaccines), populationIds, "Vaccines");

        if ((_treatmentsTable?.Rows.Count ?? 0) + (_proceduresTable?.Rows.Count ?? 0) + (_vaccinesTable?.Rows.Count ?? 0) == 0)
            ClearTreatmentGridsAndSchedule(table);
        else
            BindTreatmentGridsAndSchedule(table);

        RefreshLogTab();

        var importedAt = repo.GetLatestImportedAtUtc(ShelterDataset.Animals);
        _dataAsOfDate = importedAt?.ToLocalTime().Date;

        var syncRaw = repo.GetAppMetadata(AppMetadataKeys.LastShelterluvSyncUtc);
        if (DateTime.TryParse(syncRaw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var sync))
            _lastShelterluvSyncUtc = sync.Kind == DateTimeKind.Utc ? sync : sync.ToUniversalTime();
        else
            _lastShelterluvSyncUtc = null;

        var stats = AnimalStats.FromTable(table);
        var totalTreatments = (_treatmentsTable?.Rows.Count ?? 0) + (_proceduresTable?.Rows.Count ?? 0) + (_vaccinesTable?.Rows.Count ?? 0);
        UpdateSummaryAndStats(stats, totalTreatments, table.Rows.Count == 0);
    }

    private static bool DataLoaderDepsPresent(string exeDir) =>
        File.Exists(Path.Combine(exeDir, "ShelterluvReportScraper.dll"))
        && File.Exists(Path.Combine(exeDir, "WebDriver.dll"));

    /// <summary>Resolves the data loader exe and a working directory that includes Selenium/scraper assemblies.</summary>
    private static (string ExePath, string WorkingDirectory)? FindDataLoaderLaunchInfo()
    {
        var mainDir = Path.GetDirectoryName(System.Reflection.Assembly.GetExecutingAssembly().Location);
        if (string.IsNullOrEmpty(mainDir))
            return null;

        try
        {
            var coLocated = Path.Combine(mainDir, "AnimalTreatmentManager.DataLoader.exe");
            if (File.Exists(coLocated) && DataLoaderDepsPresent(mainDir))
                return (coLocated, mainDir);
        }
        catch
        {
            /* ignore */
        }

        foreach (var cfg in new[] { "Debug", "Release" })
        {
            try
            {
                var sibling = Path.GetFullPath(Path.Combine(mainDir, "..", "..", "..", "..", "AnimalTreatmentManager.DataLoader", "bin", cfg, "net10.0-windows", "AnimalTreatmentManager.DataLoader.exe"));
                if (File.Exists(sibling))
                    return (sibling, Path.GetDirectoryName(sibling)!);
            }
            catch
            {
                /* ignore */
            }
        }

        return null;
    }

    private void UpdateData_Click(object sender, RoutedEventArgs e)
    {
        var launch = FindDataLoaderLaunchInfo();
        if (launch == null)
        {
            MessageBox.Show(
                "AnimalTreatmentManager.DataLoader.exe was not found (or its Selenium dependencies are missing beside the main app). Build the DataLoader project, then publish or copy the entire DataLoader output folder next to this application.",
                "Update data",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = launch.Value.ExePath,
                Arguments = "--exit-after-action",
                UseShellExecute = true,
                WorkingDirectory = launch.Value.WorkingDirectory
            });
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Update data", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void LoadFromPaths(string sourcePath, IReadOnlyList<string> paths)
    {
        FileLogger.LogInfo($"Loading population from source '{sourcePath}'. Files found: {paths.Count}");
        foreach (var p in paths)
            FileLogger.LogInfo($"Population file: {System.IO.Path.GetFileName(p)}");
        if (paths.Count > 1)
        {
            MessageBox.Show(
                $"Multiple animal-population*.xlsx files were found ({paths.Count}). They will be merged.",
                "Multiple files",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
        _currentSourcePath = sourcePath;
        _loadedAnimalPopulationPaths = paths;

        var table = AnimalPopulationLoader.LoadAndMerge(sourcePath, paths);
        FileLogger.LogInfo($"Merged population rows: {table.Rows.Count}");
        BindPopulationGrid(table);

        _populationLookup = TreatmentsLoader.BuildPopulationLookup(table);
        var populationIds = new HashSet<string>(_populationLookup.Keys, StringComparer.OrdinalIgnoreCase);

        if (DataSourceResolver.TryGetTreatmentPaths(sourcePath, out var reportPaths) && reportPaths.Count > 0)
        {
            FileLogger.LogInfo($"Treatment/procedure/vaccine files found: {reportPaths.Count}");
            foreach (var p in reportPaths)
                FileLogger.LogInfo($"Treatment candidate file: {System.IO.Path.GetFileName(p)}");
            LoadAndBindSeparatedTreatmentTables(sourcePath, reportPaths, populationIds, table);
        }
        else
        {
            FileLogger.LogWarn("No treatment .xlsx files found for current source.");
            ClearTreatmentGridsAndSchedule(table);
        }
        RefreshLogTab();

        _dataAsOfDate = ParseDateFromAnimalPopulationPaths(paths);
        _lastShelterluvSyncUtc = null;

        var stats = AnimalStats.FromTable(table);
        var totalTreatments = (_treatmentsTable?.Rows.Count ?? 0) + (_proceduresTable?.Rows.Count ?? 0) + (_vaccinesTable?.Rows.Count ?? 0);
        UpdateSummaryAndStats(stats, totalTreatments, table.Rows.Count == 0);
    }

    private void BindPopulationGrid(DataTable table)
    {
        _dataTable = table;
        _dataView = table.DefaultView;
        _dataView.RowFilter = "";

        AnimalsGrid.ItemsSource = _dataView;
        _currentFilterView = _dataView;
        _currentFilterTable = _dataTable;
        ClearFilterMenuItem.IsEnabled = false;
    }

    private void LoadAndBindSeparatedTreatmentTables(string sourcePath, IReadOnlyList<string> reportPaths, IReadOnlySet<string> populationIds, DataTable populationTable)
    {
        var treatmentsPaths = reportPaths.Where(p => ClassifyTreatmentFile(p) == "Treatments").ToList();
        var proceduresPaths = reportPaths.Where(p => ClassifyTreatmentFile(p) == "Procedures").ToList();
        var vaccinesPaths = reportPaths.Where(p => ClassifyTreatmentFile(p) == "Vaccines").ToList();

        _treatmentsTable = LoadAndPrepareSourceGroup(sourcePath, treatmentsPaths, populationIds, "Treatments");
        _proceduresTable = LoadAndPrepareSourceGroup(sourcePath, proceduresPaths, populationIds, "Procedures");
        _vaccinesTable = LoadAndPrepareSourceGroup(sourcePath, vaccinesPaths, populationIds, "Vaccines");

        if ((_treatmentsTable?.Rows.Count ?? 0) + (_proceduresTable?.Rows.Count ?? 0) + (_vaccinesTable?.Rows.Count ?? 0) == 0)
            ClearTreatmentGridsAndSchedule(populationTable);
        else
            BindTreatmentGridsAndSchedule(populationTable);
    }

    private void BindTreatmentGridsAndSchedule(DataTable populationTable)
    {
        _treatmentsView = _treatmentsTable?.DefaultView;
        if (_treatmentsView != null) _treatmentsView.RowFilter = "";
        _proceduresView = _proceduresTable?.DefaultView;
        if (_proceduresView != null) _proceduresView.RowFilter = "";
        _vaccinesView = _vaccinesTable?.DefaultView;
        if (_vaccinesView != null) _vaccinesView.RowFilter = "";

        TreatmentsGrid.ItemsSource = _treatmentsView;
        ProceduresGrid.ItemsSource = _proceduresView;
        VaccinesGrid.ItemsSource = _vaccinesView;

        _treatmentMismatchColumns = _treatmentsTable != null ? TreatmentsLoader.GetMismatchColumns(_treatmentsTable) : Array.Empty<(string, string)>();
        _treatmentAnimalIdColumn = _treatmentsTable != null ? TreatmentsLoader.GetAnimalIdColumnName(_treatmentsTable) : null;

        var conditionMap = TreatmentConditionMap.LoadMappings();
        var combined = BuildCombinedScheduleEvents(_treatmentsTable, _proceduresTable, _vaccinesTable);
        FileLogger.LogInfo($"Combined schedule event rows: {combined.Rows.Count}");
        LogCombinedScheduleConditionCounts(combined, conditionMap);
        _scheduleWeeks = TreatmentConditionMap.LoadScheduleWeeks();
        _scheduleTable = ScheduleBuilder.BuildSchedule(populationTable, combined, conditionMap, TreatmentConditionMap.KnownConditions.ToList());
        _scheduleView = _scheduleTable.DefaultView;
        _scheduleView.RowFilter = "";
        ScheduleGrid.ItemsSource = _scheduleView;
        ApplyScheduleCellStyle();
    }

    private void ClearTreatmentGridsAndSchedule(DataTable populationTable)
    {
        _treatmentsTable = null;
        _treatmentsView = null;
        _proceduresTable = null;
        _proceduresView = null;
        _vaccinesTable = null;
        _vaccinesView = null;
        _treatmentMismatchColumns = Array.Empty<(string, string)>();
        _treatmentAnimalIdColumn = null;
        TreatmentsGrid.ItemsSource = null;
        ProceduresGrid.ItemsSource = null;
        VaccinesGrid.ItemsSource = null;

        _scheduleWeeks = TreatmentConditionMap.LoadScheduleWeeks();
        _scheduleTable = ScheduleBuilder.BuildSchedule(populationTable, new DataTable(), new Dictionary<string, List<string>>(), TreatmentConditionMap.KnownConditions.ToList());
        _scheduleView = _scheduleTable.DefaultView;
        _scheduleView.RowFilter = "";
        ScheduleGrid.ItemsSource = _scheduleView;
        ApplyScheduleCellStyle();
    }

    private DataTable? LoadAndPrepareSourceGroup(string sourcePath, IReadOnlyList<string> paths, IReadOnlySet<string> populationIds, string groupName)
    {
        if (paths.Count == 0) return null;
        var perFile = FileLogger.IsInfoOrHigher ? new List<(string Path, int Rows)>() : null;
        var raw = AnimalPopulationLoader.LoadAndMerge(sourcePath, paths, perFile);
        if (perFile != null)
        {
            foreach (var x in perFile)
            {
                var name = System.IO.Path.GetFileName(x.Path);
                if (string.IsNullOrEmpty(name)) name = x.Path;
                if (x.Rows < 0) FileLogger.LogInfo($"{groupName} file '{name}': load error.");
                else FileLogger.LogInfo($"{groupName} file '{name}': {x.Rows} records loaded.");
            }
        }
        return PrepareTreatmentTableFromRaw(raw, populationIds, groupName);
    }

    private static DataTable? PrepareTreatmentTableFromRaw(DataTable raw, IReadOnlySet<string> populationIds, string groupName)
    {
        if (raw.Rows.Count == 0)
        {
            FileLogger.LogInfo($"{groupName}: no rows to load.");
            return null;
        }
        FileLogger.LogInfo($"{groupName}: merged rows before filtering: {raw.Rows.Count}");
        LogTreatmentSchemaDiagnostics(raw, groupName);
        var filtered = TreatmentsLoader.FilterToKnownAnimals(raw, populationIds);
        FileLogger.LogInfo($"{groupName}: rows after filtering by population IDs: {filtered.Rows.Count}");
        var conditionMap = TreatmentConditionMap.LoadMappings();
        LogFallbackInferenceCounts(filtered, conditionMap);
        TreatmentsLoader.AddTreatmentColumnAfterProduct(filtered, conditionMap);
        return filtered;
    }

    private static DataTable BuildCombinedScheduleEvents(params DataTable?[] sources)
    {
        var table = new DataTable();
        table.Columns.Add("Animal ID", typeof(string));
        table.Columns.Add("Product", typeof(string));
        table.Columns.Add("Date Given", typeof(string));

        foreach (var src in sources)
        {
            if (src == null || src.Rows.Count == 0) continue;
            var idCol = TreatmentsLoader.GetAnimalIdColumnName(src);
            var treatmentCol = TreatmentsLoader.GetTreatmentColumnName(src);
            var dateCol = TreatmentsLoader.GetTreatmentDateColumnName(src);
            if (idCol == null || treatmentCol == null || dateCol == null) continue;

            foreach (DataRow row in src.Rows)
            {
                var id = (row[idCol]?.ToString() ?? "").Trim();
                var product = (row[treatmentCol]?.ToString() ?? "").Trim();
                var date = (row[dateCol]?.ToString() ?? "").Trim();
                if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(product) || string.IsNullOrEmpty(date)) continue;
                var r = table.NewRow();
                r["Animal ID"] = id;
                r["Product"] = product;
                r["Date Given"] = date;
                table.Rows.Add(r);
            }
        }
        return table;
    }

    private static string ClassifyTreatmentFile(string path)
    {
        var name = (System.IO.Path.GetFileName(path) ?? path).ToLowerInvariant();
        if (name.Contains("vaccine")) return "Vaccines";
        if (name.Contains("procedure")) return "Procedures";
        return "Treatments";
    }

    private static void LogCombinedScheduleConditionCounts(DataTable combined, IReadOnlyDictionary<string, List<string>> conditionMap)
    {
        var counts = TreatmentConditionMap.KnownConditions.ToDictionary(c => c, _ => 0, StringComparer.OrdinalIgnoreCase);
        var unmapped = 0;

        foreach (DataRow row in combined.Rows)
        {
            var product = (row["Product"]?.ToString() ?? "").Trim();
            if (string.IsNullOrEmpty(product)) continue;
            var conditions = TreatmentConditionMap.GetConditionsForTreatment(product, conditionMap)
                .Where(c => !string.Equals(c, "Ignore", StringComparison.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (conditions.Count == 0)
            {
                unmapped++;
                continue;
            }
            foreach (var c in conditions)
            {
                if (!counts.ContainsKey(c)) counts[c] = 0;
                counts[c] = counts[c] + 1;
            }
        }

        var known = string.Join(", ", TreatmentConditionMap.KnownConditions.Select(c => $"{c}={counts.GetValueOrDefault(c, 0)}"));
        var extra = counts.Keys
            .Where(k => !TreatmentConditionMap.KnownConditions.Contains(k, StringComparer.OrdinalIgnoreCase))
            .OrderBy(k => k, StringComparer.OrdinalIgnoreCase)
            .Select(k => $"{k}={counts[k]}")
            .ToList();
        var extraText = extra.Count == 0 ? "" : $"; Other: {string.Join(", ", extra)}";
        FileLogger.LogInfo($"Combined schedule condition counts: {known}; Unmapped={unmapped}{extraText}");
    }

    private void UpdateSummaryAndStats(AnimalStats stats, int totalTreatments, bool noData)
    {
        if (noData)
        {
            SummaryText.Text = "Load a data source to see summary.";
            StatsAvailableInShelterText.Text = "No data loaded.";
            StatsCurrentStatusText.Text = "No data loaded.";
            StatsByConditionText.Text = "No treatment data loaded.";
            return;
        }
        var summaryParts = new List<string>
        {
            $"Total Animals: {stats.TotalAnimals}",
            $"Total Treatments: {totalTreatments}"
        };
        if (_dataAsOfDate.HasValue)
            summaryParts.Add($"Population import as of {_dataAsOfDate.Value:yyyy-MM-dd} (local)");
        if (_lastShelterluvSyncUtc.HasValue)
            summaryParts.Add($"Last Shelterluv pipeline (UTC): {_lastShelterluvSyncUtc.Value:yyyy-MM-dd HH:mm}Z");
        SummaryText.Text = string.Join("   ·   ", summaryParts);

        StatsAvailableInShelterText.Text = $"Cats: {stats.CatsInShelter} / {stats.TotalCats}     Dogs: {stats.DogsInShelter} / {stats.TotalDogs}";

        if (stats.CurrentStatusBreakdown.Count == 0)
            StatsCurrentStatusText.Text = "No status data.";
        else
            StatsCurrentStatusText.Text = string.Join(Environment.NewLine,
                stats.CurrentStatusBreakdown.Select(x => $"{x.Label}: {x.Count}"));

        UpdateStatsByCondition();
    }

    private void UpdateStatsByCondition()
    {
        var sources = new[] { _treatmentsTable, _proceduresTable, _vaccinesTable }.Where(t => t != null).Cast<DataTable>().ToList();
        if (sources.Count == 0 || sources.All(t => t.Rows.Count == 0))
        {
            StatsByConditionText.Text = "No treatment data loaded.";
            return;
        }
        if (sources.All(t => !t.Columns.Contains("Conditions")))
        {
            StatsByConditionText.Text = "Conditions column not available (no treatment name column in source).";
            return;
        }
        var conditionCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var unmappedTreatmentNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var unmappedRecordCount = 0;
        foreach (var source in sources)
        {
            if (!source.Columns.Contains("Conditions")) continue;
            var treatmentCol = TreatmentsLoader.GetTreatmentColumnName(source);
            foreach (DataRow row in source.Rows)
            {
                var conditionsStr = (row["Conditions"]?.ToString() ?? "").Trim();
                if (string.IsNullOrEmpty(conditionsStr))
                {
                    unmappedRecordCount++;
                    if (treatmentCol != null)
                    {
                        var t = (row[treatmentCol]?.ToString() ?? "").Trim();
                        if (!string.IsNullOrEmpty(t)) unmappedTreatmentNames.Add(t);
                    }
                    continue;
                }
                foreach (var c in conditionsStr.Split(',', StringSplitOptions.TrimEntries))
                {
                    if (string.IsNullOrEmpty(c)) continue;
                    var key = c.Trim();
                    conditionCounts.TryGetValue(key, out var count);
                    conditionCounts[key] = count + 1;
                }
            }
        }
        var orderedConditions = TreatmentConditionMap.KnownConditions.Where(c => conditionCounts.ContainsKey(c)).ToList();
        var otherConditions = conditionCounts.Keys.Where(k => !TreatmentConditionMap.KnownConditions.Contains(k, StringComparer.OrdinalIgnoreCase)).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
        var lines = new List<string>();
        foreach (var cond in orderedConditions)
            lines.Add($"{cond}: {conditionCounts[cond]}");
        foreach (var cond in otherConditions)
            lines.Add($"{cond}: {conditionCounts[cond]}");
        if (unmappedRecordCount > 0)
        {
            var msg = unmappedRecordCount == 1
                ? "1 treatment record"
                : $"{unmappedRecordCount} treatment records";
            if (unmappedTreatmentNames.Count > 0)
                msg += $" from {unmappedTreatmentNames.Count} distinct type(s)";
            msg += " not in any condition group (e.g. Bath, antibiotics). These are not listed in Edit treatment conditions unless you add them.";
            lines.Add($"({msg})");
        }
        StatsByConditionText.Text = lines.Count == 0 ? "No conditions assigned." : string.Join(Environment.NewLine, lines);
    }

    /// <summary>Tries to parse a date from animal-population filenames (e.g. animal-population-2024-03-15.xlsx). Returns the latest date found.</summary>
    private static DateTime? ParseDateFromAnimalPopulationPaths(IReadOnlyList<string> paths)
    {
        var dateOnly = (DateTime?)null;
        foreach (var p in paths)
        {
            var name = System.IO.Path.GetFileName(p);
            if (string.IsNullOrEmpty(name)) name = p;
            var d = ParseDateFromFilename(name);
            if (d != null && (dateOnly == null || d > dateOnly))
                dateOnly = d;
        }
        return dateOnly;
    }

    private static DateTime? ParseDateFromFilename(string filename)
    {
        if (string.IsNullOrEmpty(filename)) return null;
        var m = Regex.Match(filename, @"(\d{4})-(\d{2})-(\d{2})");
        if (m.Success && int.TryParse(m.Groups[1].Value, out var y) && int.TryParse(m.Groups[2].Value, out var mo) && int.TryParse(m.Groups[3].Value, out var day))
        {
            if (y >= 2000 && y <= 2100 && mo >= 1 && mo <= 12 && day >= 1 && day <= 31)
                return new DateTime(y, mo, day);
        }
        m = Regex.Match(filename, @"(\d{4})(\d{2})(\d{2})");
        if (m.Success && int.TryParse(m.Groups[1].Value, out y) && int.TryParse(m.Groups[2].Value, out mo) && int.TryParse(m.Groups[3].Value, out day))
        {
            if (y >= 2000 && y <= 2100 && mo >= 1 && mo <= 12 && day >= 1 && day <= 31)
                return new DateTime(y, mo, day);
        }
        return null;
    }

    private void Grid_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        var grid = sender as DataGrid;
        DataTable? table = grid == AnimalsGrid ? _dataTable
            : grid == ScheduleGrid ? _scheduleTable
            : grid == TreatmentsGrid ? _treatmentsTable
            : grid == ProceduresGrid ? _proceduresTable
            : _vaccinesTable;
        if (table == null) return;

        var dep = e.OriginalSource as DependencyObject;
        var cell = FindParent<DataGridCell>(dep);
        if (cell == null || cell.Column == null) return;

        var colIndex = cell.Column.DisplayIndex;
        if (colIndex < 0 || colIndex >= table.Columns.Count) return;
        var colName = table.Columns[colIndex].ColumnName;
        if (!IsNameOrAnimalIdColumn(colName)) return;

        var row = (cell.DataContext as DataRowView)?.Row;
        if (row == null) return;

        string? animalIdCol = grid == AnimalsGrid ? TreatmentsLoader.GetAnimalIdColumnName(table)?.Trim()
            : grid == ScheduleGrid ? "Animal ID"
            : grid == TreatmentsGrid ? _treatmentAnimalIdColumn
            : TreatmentsLoader.GetAnimalIdColumnName(table);
        if (string.IsNullOrEmpty(animalIdCol) || !row.Table.Columns.Contains(animalIdCol)) return;

        var animalId = (row[animalIdCol]?.ToString() ?? "").Trim();
        if (string.IsNullOrEmpty(animalId)) return;

        e.Handled = true;
        ShowAnimalCard(animalId);
    }

    private static bool IsNameOrAnimalIdColumn(string columnName)
    {
        var c = (columnName ?? "").Trim();
        return string.Equals(c, "Animal ID", StringComparison.OrdinalIgnoreCase)
            || string.Equals(c, "Animal Id", StringComparison.OrdinalIgnoreCase)
            || string.Equals(c, "AnimalID", StringComparison.OrdinalIgnoreCase)
            || string.Equals(c, "Name", StringComparison.OrdinalIgnoreCase)
            || string.Equals(c, "Animal Name", StringComparison.OrdinalIgnoreCase);
    }

    private void ShowAnimalCard(string animalId)
    {
        DataRow? populationRow = null;
        if (_dataTable != null)
        {
            var idCol = TreatmentsLoader.GetAnimalIdColumnName(_dataTable);
            if (idCol != null)
            {
                foreach (DataRow row in _dataTable.Rows)
                {
                    if (string.Equals((row[idCol]?.ToString() ?? "").Trim(), animalId, StringComparison.OrdinalIgnoreCase))
                    {
                        populationRow = row;
                        break;
                    }
                }
            }
        }

        var summary = BuildTreatmentSummaryForAnimal(animalId);
        var card = new AnimalCardWindow { Owner = this };
        card.SetData(animalId, populationRow, summary);
        card.ShowDialog();
    }

    private List<ConditionSummaryItem> BuildTreatmentSummaryForAnimal(string animalId)
    {
        var result = new List<ConditionSummaryItem>();
        var conditionMap = TreatmentConditionMap.LoadMappings();
        var conditionOrder = TreatmentConditionMap.KnownConditions.ToList();
        var byCondition = new Dictionary<string, List<(DateTime Date, string DateStr, string Product)>>(StringComparer.OrdinalIgnoreCase);
        foreach (var source in new[] { _treatmentsTable, _proceduresTable, _vaccinesTable })
        {
            if (source == null) continue;
            var idCol = TreatmentsLoader.GetAnimalIdColumnName(source);
            var productCol = TreatmentsLoader.GetTreatmentColumnName(source);
            var dateCol = TreatmentsLoader.GetTreatmentDateColumnName(source);
            if (string.IsNullOrEmpty(idCol) || productCol == null || dateCol == null) continue;
            foreach (DataRow row in source.Rows)
            {
                if (!string.Equals((row[idCol]?.ToString() ?? "").Trim(), animalId, StringComparison.OrdinalIgnoreCase)) continue;
                var product = (row[productCol]?.ToString() ?? "").Trim();
                var dateVal = ScheduleBuilder.ParseTreatmentDate(row[dateCol]?.ToString());
                if (!dateVal.HasValue) continue;
                var conditions = TreatmentConditionMap.GetConditionsForTreatment(product, conditionMap);
                foreach (var cond in conditions)
                {
                    var key = (cond ?? "").Trim();
                    if (string.IsNullOrEmpty(key) || string.Equals(key, "Ignore", StringComparison.OrdinalIgnoreCase)) continue;
                    if (!byCondition.TryGetValue(key, out var list))
                    {
                        list = new List<(DateTime, string, string)>();
                        byCondition[key] = list;
                    }
                    list.Add((dateVal.Value, dateVal.Value.ToString("yyyy-MM-dd"), product));
                }
            }
        }

        foreach (var cond in conditionOrder)
        {
            if (!byCondition.TryGetValue(cond, out var list) || list.Count == 0) continue;
            var ordered = list.OrderByDescending(x => x.Date).ToList();
            var item = new ConditionSummaryItem
            {
                Condition = cond,
                LastDate = ordered[0].DateStr,
                LastThree = ordered.Take(3).Select(x => (x.DateStr, x.Product)).ToList()
            };
            result.Add(item);
        }
        return result;
    }

    private void Grid_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        var grid = sender as DataGrid;
        DataView? view = grid == AnimalsGrid ? _dataView
            : grid == ScheduleGrid ? _scheduleView
            : grid == TreatmentsGrid ? _treatmentsView
            : grid == ProceduresGrid ? _proceduresView
            : _vaccinesView;
        DataTable? table = grid == AnimalsGrid ? _dataTable
            : grid == ScheduleGrid ? _scheduleTable
            : grid == TreatmentsGrid ? _treatmentsTable
            : grid == ProceduresGrid ? _proceduresTable
            : _vaccinesTable;
        if (view == null || table == null) return;

        _currentFilterView = view;
        _currentFilterTable = table;

        var dep = e.OriginalSource as DependencyObject;
        var cell = FindParent<DataGridCell>(dep);
        var header = FindParent<DataGridColumnHeader>(dep);

        if (cell != null && cell.Column != null)
        {
            e.Handled = true;
            var colIndex = cell.Column.DisplayIndex;
            if (colIndex >= 0 && colIndex < table.Columns.Count)
            {
                var colName = table.Columns[colIndex].ColumnName;
                var row = (cell.DataContext as DataRowView)?.Row;
                if (row != null)
                {
                    var value = row[colName]?.ToString() ?? "";
                    ApplyFilter(colName, value);
                }
            }
            return;
        }

        if (header != null && header.Column != null)
        {
            e.Handled = true;
            var colIndex = header.Column.DisplayIndex;
            if (colIndex >= 0 && colIndex < table.Columns.Count)
            {
                var colName = table.Columns[colIndex].ColumnName;
                ShowFilterDialog(colName);
            }
        }
    }

    private void TreatmentsGrid_LoadingRow(object sender, DataGridRowEventArgs e)
    {
        if (_treatmentsTable == null || _populationLookup.Count == 0 || string.IsNullOrEmpty(_treatmentAnimalIdColumn)) return;
        if (e.Row?.Item is not DataRowView rowView) return;
        var dataRow = rowView.Row;
        if (!dataRow.Table.Columns.Contains(_treatmentAnimalIdColumn)) return;
        var animalId = (dataRow[_treatmentAnimalIdColumn]?.ToString() ?? "").Trim();
        e.Row.Loaded += (_, _) => ApplyTreatmentsRowHighlight(e.Row, dataRow, animalId);
    }

    private void ScheduleGrid_AutoGeneratingColumn(object sender, DataGridAutoGeneratingColumnEventArgs e)
    {
        if (_scheduleTable == null || e.PropertyName == null) return;
        var conditionOrder = TreatmentConditionMap.KnownConditions.ToList();
        var displayName = ScheduleBuilder.ToConditionName(e.PropertyName, conditionOrder);
        if (displayName != null)
            e.Column.Header = displayName;
    }

    /// <summary>Applies CellStyle so each Schedule cell's Background is set by ScheduleCellColorConverter when the cell is rendered (no timing/visual-tree issues).</summary>
    private void ApplyScheduleCellStyle()
    {
        if (ScheduleGrid == null) return;
        var conditionOrder = TreatmentConditionMap.KnownConditions.ToList();
        var context = new ScheduleColorContext
        {
            ScheduleWeeks = _scheduleWeeks,
            ConditionOrder = conditionOrder
        };
        ScheduleGrid.Tag = context;
        var style = new Style(typeof(DataGridCell));
        var mb = new MultiBinding
        {
            Converter = new ScheduleCellColorConverter(),
            ConverterParameter = context
        };
        mb.Bindings.Add(new Binding { RelativeSource = new RelativeSource(RelativeSourceMode.Self) });
        // Include DataContext so recycled DataGrid cells re-evaluate with new row data.
        mb.Bindings.Add(new Binding("DataContext") { RelativeSource = new RelativeSource(RelativeSourceMode.Self) });
        style.Setters.Add(new Setter(DataGridCell.BackgroundProperty, mb));
        ScheduleGrid.CellStyle = style;
    }

    private void ApplyTreatmentsRowHighlight(DataGridRow row, DataRow dataRow, string animalId)
    {
        if (TreatmentsGrid?.Columns == null || _treatmentsTable == null) return;
        foreach (var col in TreatmentsGrid.Columns)
        {
            if (col.DisplayIndex < 0 || col.DisplayIndex >= _treatmentsTable.Columns.Count) continue;
            var colName = _treatmentsTable.Columns[col.DisplayIndex].ColumnName;
            var mismatch = _treatmentMismatchColumns.FirstOrDefault(m => m.ColumnName.Equals(colName, StringComparison.OrdinalIgnoreCase));
            if (mismatch.ColumnName == null) continue;
            var cellValue = dataRow[colName]?.ToString() ?? "";
            if (!TreatmentsLoader.IsMismatch(animalId, cellValue, mismatch.FieldKey, _populationLookup)) continue;
            var cell = FindCellInRow(row, col);
            if (cell != null)
                cell.Background = new SolidColorBrush(Color.FromRgb(255, 255, 200));
        }
    }

    private static DataGridCell? FindCellInRow(DataGridRow row, DataGridColumn column)
    {
        if (row == null || column == null) return null;
        var presenter = FindVisualChild<DataGridCellsPresenter>(row);
        if (presenter == null) return null;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(presenter); i++)
        {
            var child = VisualTreeHelper.GetChild(presenter, i);
            if (child is DataGridCell cell && cell.Column == column)
                return cell;
        }
        return null;
    }

    private static T? FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T t) return t;
            var found = FindVisualChild<T>(child);
            if (found != null) return found;
        }
        return null;
    }

    private void ApplyFilter(string columnName, string value)
    {
        if (_currentFilterView == null || _currentFilterTable == null || !_currentFilterTable.Columns.Contains(columnName)) return;
        var escapedCol = columnName.Replace("]", "]]");
        var col = _currentFilterTable.Columns[columnName]!;
        var isNumeric = col.DataType == typeof(double) || col.DataType == typeof(int) || col.DataType == typeof(decimal) || col.DataType == typeof(long);
        string filterExpr = isNumeric && double.TryParse(value, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var num)
            ? $"[{escapedCol}] = {num.ToString(System.Globalization.CultureInfo.InvariantCulture)}"
            : $"[{escapedCol}] = '{value.Replace("'", "''")}'";
        _currentFilterView.RowFilter = filterExpr;
        ClearFilterMenuItem.IsEnabled = true;
    }

    private void ClearFilter()
    {
        if (_dataView != null) _dataView.RowFilter = "";
        if (_treatmentsView != null) _treatmentsView.RowFilter = "";
        if (_proceduresView != null) _proceduresView.RowFilter = "";
        if (_vaccinesView != null) _vaccinesView.RowFilter = "";
        if (_scheduleView != null) _scheduleView.RowFilter = "";
        ClearFilterMenuItem.IsEnabled = false;
    }

    private void ClearFilterMenu_Click(object sender, RoutedEventArgs e) => ClearFilter();

    private void ShowFilterDialog(string columnName)
    {
        if (_currentFilterTable == null || !_currentFilterTable.Columns.Contains(columnName)) return;

        var distinct = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (DataRow row in _currentFilterTable.Rows)
            distinct.Add((row[columnName]?.ToString() ?? "").Trim());

        var list = distinct.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
        var win = new FilterDialog(columnName, list, currentFilter: _currentFilterView?.RowFilter ?? "");
        if (win.ShowDialog() != true) return;
        if (win.ClearFilterRequested)
            ClearFilter();
        else if (win.SelectedValue is { } v)
            ApplyFilter(columnName, v);
    }

    private static T? FindParent<T>(DependencyObject? child) where T : DependencyObject
    {
        while (child != null)
        {
            if (child is T t) return t;
            child = VisualTreeHelper.GetParent(child);
        }
        return null;
    }

    private void Preferences_Click(object sender, RoutedEventArgs e)
    {
        var unmapped = GetUnmappedProductNames();
        var win = new PreferencesWindow(_prefs, unmapped) { Owner = this };
        win.ShowDialog();
    }

    /// <summary>Gets distinct product/treatment names from loaded treatments data that have no condition mapping.</summary>
    private IReadOnlyList<string> GetUnmappedProductNames()
    {
        var conditionMap = TreatmentConditionMap.LoadMappings();
        var distinct = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var source in new[] { _treatmentsTable, _proceduresTable, _vaccinesTable })
        {
            if (source == null) continue;
            var treatmentCol = TreatmentsLoader.GetTreatmentColumnName(source);
            if (treatmentCol == null) continue;
            foreach (DataRow row in source.Rows)
            {
                var name = (row[treatmentCol]?.ToString() ?? "").Trim();
                if (string.IsNullOrEmpty(name)) continue;
                if (TreatmentConditionMap.GetConditionsForTreatment(name, conditionMap).Count == 0)
                    distinct.Add(name);
            }
        }
        return distinct.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private void Exit_Click(object sender, RoutedEventArgs e)
    {
        Application.Current.Shutdown();
    }

    private void RefreshLog_Click(object sender, RoutedEventArgs e) => RefreshLogTab();

    private void MainTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (MainTabs.SelectedItem is TabItem tab && string.Equals(tab.Header?.ToString(), "Log", StringComparison.OrdinalIgnoreCase))
            RefreshLogTab();
    }

    private void RefreshLogTab()
    {
        var path = FileLogger.CurrentPath;
        LogPathText.Text = string.IsNullOrWhiteSpace(path) ? "Log file: (not configured)" : $"Log file: {path}";
        if (string.IsNullOrWhiteSpace(path))
        {
            LogTextBox.Text = "";
            return;
        }
        try
        {
            LogTextBox.Text = File.Exists(path) ? File.ReadAllText(path) : "(log file does not exist yet)";
            LogTextBox.ScrollToEnd();
        }
        catch (Exception ex)
        {
            LogTextBox.Text = "Failed to read log file: " + ex.Message;
        }
    }

    private static void LogTreatmentSchemaDiagnostics(DataTable treatmentsRaw, string sourceLabel = "Merged")
    {
        var idCol = TreatmentsLoader.GetAnimalIdColumnName(treatmentsRaw);
        var treatmentCol = TreatmentsLoader.GetTreatmentColumnName(treatmentsRaw);
        var dateCol = TreatmentsLoader.GetTreatmentDateColumnName(treatmentsRaw);
        var colNames = treatmentsRaw.Columns.Cast<DataColumn>().Select(c => c.ColumnName).ToList();
        var preview = colNames.Take(30).ToList();
        var previewText = preview.Count == 0 ? "(none)" : string.Join(", ", preview);
        if (colNames.Count > preview.Count)
            previewText += $" ... (+{colNames.Count - preview.Count} more)";

        FileLogger.LogInfo($"----- Treatment Schema Diagnostics ({sourceLabel}) -----");
        FileLogger.LogInfo($"Detected Animal ID column: {(idCol ?? "(not found)")}");
        FileLogger.LogInfo($"Detected treatment-name column: {(treatmentCol ?? "(not found)")}");
        FileLogger.LogInfo($"Detected treatment-date column: {(dateCol ?? "(not found)")}");
        FileLogger.LogInfo($"Merged treatment table columns ({colNames.Count}): {previewText}");
        if (idCol == null || treatmentCol == null || dateCol == null)
            FileLogger.LogWarn("Schema warning: one or more required columns were not detected. This can hide records from Treatments/Schedule and Edit treatment conditions.");
        FileLogger.LogInfo("----------------------------------------");
    }

    private static void LogFallbackInferenceCounts(DataTable treatmentsFiltered, IReadOnlyDictionary<string, List<string>> conditionMap)
    {
        var treatmentCol = TreatmentsLoader.GetTreatmentColumnName(treatmentsFiltered);
        if (string.IsNullOrEmpty(treatmentCol) || !treatmentsFiltered.Columns.Contains(treatmentCol))
            return;

        var inferredCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["Rabies"] = 0,
            ["Bordetella"] = 0,
            ["DAPP"] = 0,
            ["FVRCP"] = 0,
            ["Altered"] = 0
        };

        foreach (DataRow row in treatmentsFiltered.Rows)
        {
            var name = (row[treatmentCol]?.ToString() ?? "").Trim();
            if (string.IsNullOrEmpty(name)) continue;

            var explicitMatch = TreatmentConditionMap.GetExplicitConditionsForTreatment(name, conditionMap);
            if (explicitMatch.Count > 0) continue;

            var inferred = TreatmentConditionMap.GetInferredConditions(name);
            foreach (var c in inferred)
            {
                if (inferredCounts.ContainsKey(c))
                    inferredCounts[c] = inferredCounts[c] + 1;
            }
        }

        var total = inferredCounts.Values.Sum();
        FileLogger.LogInfo($"Fallback inference count (no explicit mapping matched): total={total}; Rabies={inferredCounts["Rabies"]}, Bordetella={inferredCounts["Bordetella"]}, DAPP={inferredCounts["DAPP"]}, FVRCP={inferredCounts["FVRCP"]}, Altered={inferredCounts["Altered"]}");
    }
}
