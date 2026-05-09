using System.Data;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using AnimalTreatmentManager.Models;
using AnimalTreatmentManager.Services;
using AnimalTreatmentManager.Storage;
using ClosedXML.Excel;

namespace AnimalTreatmentManager;

public partial class MainWindow : Window
{
    private Preferences _prefs = null!;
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

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        _prefs = PreferencesStorage.Load();
        RefreshLogTab();
        await LoadFromSupabaseAsync();
    }

    /// <summary>Loads all data tables from the Supabase REST API using the embedded publishable key. Runs HTTP calls on a background thread so the UI stays responsive.</summary>
    private async Task LoadFromSupabaseAsync()
    {
        SummaryText.Text = "Connecting to Supabase…";
        try
        {
            FileLogger.LogInfo("Loading from Supabase.");

            // All blocking HTTP calls run off the UI thread.
            // Pre-warming LoadMappings/LoadScheduleWeeks here so BindTreatmentGridsAndSchedule
            // uses the session cache and never blocks the UI thread.
            var (animalsTable, treatmentsTable, proceduresTable, vaccinesTable, importedAt, syncRaw) =
                await Task.Run(() =>
                {
                    TreatmentConditionMap.LoadMappings();
                    TreatmentConditionMap.LoadScheduleWeeks();
                    var at = SupabaseDataService.LoadRowJsonTable(ShelterDataset.Animals);
                    var tr = SupabaseDataService.LoadRowJsonTable(ShelterDataset.Treatments);
                    var pr = SupabaseDataService.LoadRowJsonTable(ShelterDataset.Procedures);
                    var va = SupabaseDataService.LoadRowJsonTable(ShelterDataset.Vaccines);
                    var ia = SupabaseDataService.GetLatestImportedAtUtc(ShelterDataset.Animals);
                    var sr = SupabaseDataService.GetAppMetadata(AppMetadataKeys.LastShelterluvSyncUtc);
                    return (at, tr, pr, va, ia, sr);
                });

            FileLogger.LogInfo($"Loaded — animals:{animalsTable.Rows.Count} treatments:{treatmentsTable.Rows.Count} procedures:{proceduresTable.Rows.Count} vaccines:{vaccinesTable.Rows.Count}");

            BindPopulationGrid(animalsTable);
            _populationLookup = TreatmentsLoader.BuildPopulationLookup(animalsTable);
            var populationIds = new HashSet<string>(_populationLookup.Keys, StringComparer.OrdinalIgnoreCase);

            _treatmentsTable = PrepareTreatmentTableFromRaw(treatmentsTable, populationIds, "Treatments");
            _proceduresTable = PrepareTreatmentTableFromRaw(proceduresTable, populationIds, "Procedures");
            _vaccinesTable   = PrepareTreatmentTableFromRaw(vaccinesTable,   populationIds, "Vaccines");

            if ((_treatmentsTable?.Rows.Count ?? 0) + (_proceduresTable?.Rows.Count ?? 0) + (_vaccinesTable?.Rows.Count ?? 0) == 0)
                ClearTreatmentGridsAndSchedule(animalsTable);
            else
                BindTreatmentGridsAndSchedule(animalsTable);

            RefreshLogTab();

            _dataAsOfDate = importedAt?.ToLocalTime().Date;

            if (DateTime.TryParse(syncRaw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var sync))
                _lastShelterluvSyncUtc = sync.Kind == DateTimeKind.Utc ? sync : sync.ToUniversalTime();
            else
                _lastShelterluvSyncUtc = null;

            var stats = AnimalStats.FromTable(animalsTable);
            var totalTreatments = (_treatmentsTable?.Rows.Count ?? 0) + (_proceduresTable?.Rows.Count ?? 0) + (_vaccinesTable?.Rows.Count ?? 0);
            UpdateSummaryAndStats(stats, totalTreatments, animalsTable.Rows.Count == 0, connected: true);
        }
        catch (Exception ex)
        {
            FileLogger.LogError($"Supabase load failed: {ex}");
            UpdateSummaryAndStats(new AnimalStats(), 0, true, connected: false);
            RefreshLogTab();
        }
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

    private async void UpdateData_Click(object sender, RoutedEventArgs e)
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
            using var proc = Process.Start(new ProcessStartInfo
            {
                FileName = launch.Value.ExePath,
                Arguments = "--exit-after-action",
                UseShellExecute = true,
                WorkingDirectory = launch.Value.WorkingDirectory
            });

            if (proc != null)
            {
                await proc.WaitForExitAsync();
                await LoadFromSupabaseAsync();
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Update data", MessageBoxButton.OK, MessageBoxImage.Error);
        }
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

    private void UpdateSummaryAndStats(AnimalStats stats, int totalTreatments, bool noData, bool connected = true)
    {
        if (noData)
        {
            SummaryText.Text = connected
                ? "Connected to Supabase — no data loaded yet. Run a Shelterluv sync in DataLoader."
                : "Working offline — connect DataLoader to sync data.";
            StatsAvailableInShelterText.Text = "No data loaded.";
            StatsCurrentStatusText.Text = "No data loaded.";
            StatsByConditionText.Text = "No treatment data loaded.";
            return;
        }
        var summaryParts = new List<string> { "Connected to Supabase" };
        summaryParts.Add($"Total Animals: {stats.TotalAnimals}");
        summaryParts.Add($"Total Treatments: {totalTreatments}");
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
        var win = new PreferencesWindow(_prefs) { Owner = this };
        win.ShowDialog();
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

    private async void GenerateNeedsAlteredReport_Click(object sender, RoutedEventArgs e)
    {
        SummaryText.Text = "Generating Needs Altered Report…";
        try
        {
            var animals = await Task.Run(() => QueryAnimalsNeedingAlterationAsync());
            SummaryText.Text = $"Found {animals.Count} animals needing alteration. Prompting for save location…";

            var outputPath = PromptForSaveLocation();
            if (string.IsNullOrEmpty(outputPath))
            {
                SummaryText.Text = "Report generation cancelled.";
                return;
            }

            GenerateExcelReport(animals, outputPath);
            SummaryText.Text = $"Report saved to: {outputPath}";
        }
        catch (Exception ex)
        {
            SummaryText.Text = $"Error generating report: {ex.Message}";
            FileLogger.LogError($"Error generating needs altered report: {ex}");
        }
    }

    private void About_Click(object sender, RoutedEventArgs e)
    {
        var version = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "Unknown";
        var aboutText = "Animal Treatment Manager\n" +
                        $"Version {version}\n\n" +
                        "Texas Humane Heroes\n\n" +
                        "Manage animal treatments, procedures, and vaccines\n" +
                        "sourced from Shelterluv and stored in Supabase.";
        MessageBox.Show(aboutText, "About Animal Treatment Manager", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private static List<AnimalRecord> QueryAnimalsNeedingAlterationAsync()
    {
        var animals = new List<AnimalRecord>();
        using var httpClient = new System.Net.Http.HttpClient();
        httpClient.DefaultRequestHeaders.Add("Authorization", $"Bearer {SupabaseConfig.PublishableKey}");
        httpClient.DefaultRequestHeaders.Add("apikey", SupabaseConfig.PublishableKey);

        try
        {
            var url = $"{SupabaseConfig.RestBase}/animals?select=row_json&order=id.desc&limit=500";
            var response = httpClient.GetAsync(url).Result;

            if (!response.IsSuccessStatusCode)
            {
                FileLogger.LogError($"API error: {response.StatusCode}");
                return animals;
            }

            var content = response.Content.ReadAsStringAsync().Result;
            using var doc = System.Text.Json.JsonDocument.Parse(content);
            var items = doc.RootElement;

            if (items.ValueKind == System.Text.Json.JsonValueKind.Array)
            {
                foreach (var item in items.EnumerateArray())
                {
                    if (item.TryGetProperty("row_json", out var jsonProp) && jsonProp.ValueKind == System.Text.Json.JsonValueKind.String)
                    {
                        var jsonStr = jsonProp.GetString();
                        if (string.IsNullOrEmpty(jsonStr))
                            continue;

                        try
                        {
                            using var animalDoc = System.Text.Json.JsonDocument.Parse(jsonStr);
                            var root = animalDoc.RootElement;

                            var alteredInCare = GetJsonString(root, "Altered In Care").ToLowerInvariant().Trim();
                            var alteredBeforeArrival = GetJsonString(root, "Altered Before Arrival").ToLowerInvariant().Trim();

                            if (alteredInCare == "yes" || alteredBeforeArrival == "yes")
                                continue;

                            var record = new AnimalRecord
                            {
                                AnimalId = GetJsonString(root, "Animal ID"),
                                Name = GetJsonString(root, "Name"),
                                Sex = GetJsonString(root, "Sex"),
                                Species = GetJsonString(root, "Species"),
                                Color = GetJsonString(root, "Primary Color"),
                                Weight = GetJsonString(root, "Current Weight"),
                                Age = GetJsonString(root, "Age (Y/M/D)"),
                            };

                            if (!string.IsNullOrEmpty(record.AnimalId))
                                animals.Add(record);
                        }
                        catch (System.Text.Json.JsonException)
                        {
                            // Skip malformed JSON
                        }
                    }
                }
            }
        }
        catch (System.Net.Http.HttpRequestException ex)
        {
            FileLogger.LogError($"Error querying API: {ex.Message}");
        }

        return animals;
    }

    private static string GetJsonString(System.Text.Json.JsonElement root, string propertyName)
    {
        if (root.TryGetProperty(propertyName, out var element) && element.ValueKind == System.Text.Json.JsonValueKind.String)
            return element.GetString() ?? "";
        return "";
    }

    private static string PromptForSaveLocation()
    {
        var defaultFilename = $"{DateTime.Now:yyyy-MM-dd} Needs Altered.xlsx";
        var defaultPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), defaultFilename);
        var initialDir = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile).Replace("'", "''");

        try
        {
            var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = "pwsh",
                    Arguments = $"-NoProfile -Command \"[System.Reflection.Assembly]::LoadWithPartialName('System.windows.forms') | Out-Null; $d = New-Object System.Windows.Forms.SaveFileDialog; $d.Title = 'Save Needs Altered Report'; $d.Filter = 'Excel Files (*.xlsx)|*.xlsx|All Files (*.*)|*.*'; $d.FileName = '{defaultFilename}'; $d.InitialDirectory = '{initialDir}'; if ($d.ShowDialog() -eq 'OK') {{ $d.FileName }} else {{ 'CANCELLED' }}\"",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    CreateNoWindow = true
                }
            };

            process.Start();
            var output = process.StandardOutput.ReadToEnd().Trim();
            process.WaitForExit();

            return output == "CANCELLED" || string.IsNullOrEmpty(output) ? "" : output;
        }
        catch
        {
            return "";
        }
    }

    private static void GenerateExcelReport(List<AnimalRecord> animals, string outputPath)
    {
        var folder = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(folder))
            Directory.CreateDirectory(folder);

        using var workbook = new ClosedXML.Excel.XLWorkbook();
        var worksheet = workbook.Worksheets.Add("Needs Altered");

        var headers = new[] { "Animal ID", "Animal Name", "Sex", "Species", "Color", "Weight", "Age" };
        for (var i = 0; i < headers.Length; i++)
        {
            var cell = worksheet.Cell(1, i + 1);
            cell.Value = headers[i];
            cell.Style.Font.Bold = true;
        }

        worksheet.SheetView.FreezeRows(1);

        for (var i = 0; i < animals.Count; i++)
        {
            var animal = animals[i];
            var row = i + 2;
            worksheet.Cell(row, 1).Value = animal.AnimalId;
            worksheet.Cell(row, 2).Value = animal.Name;
            worksheet.Cell(row, 3).Value = animal.Sex;
            worksheet.Cell(row, 4).Value = animal.Species;
            worksheet.Cell(row, 5).Value = animal.Color;
            worksheet.Cell(row, 6).Value = animal.Weight;
            worksheet.Cell(row, 7).Value = animal.Age;
        }

        worksheet.Columns().AdjustToContents();
        workbook.SaveAs(outputPath);
    }

    private class AnimalRecord
    {
        public string AnimalId { get; set; } = "";
        public string Name { get; set; } = "";
        public string Sex { get; set; } = "";
        public string Species { get; set; } = "";
        public string Color { get; set; } = "";
        public string Weight { get; set; } = "";
        public string Age { get; set; } = "";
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
