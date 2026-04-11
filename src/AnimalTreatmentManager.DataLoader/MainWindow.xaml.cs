using System.Globalization;
using System.Windows;
using System.Windows.Input;
using AnimalTreatmentManager.Storage;
using Microsoft.Win32;

namespace AnimalTreatmentManager.DataLoader;

public partial class MainWindow : Window
{
    private readonly string _backupRoot;
    private readonly string _downloadDir;
    private readonly string _configsDir;
    private bool _databaseReady;

    public MainWindow()
    {
        InitializeComponent();
        _backupRoot = ShelterBackupDirectory.DefaultRoot();
        _downloadDir = global::System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AnimalTreatmentManager",
            "shelterluv-downloads");
        _configsDir = AppContext.BaseDirectory.TrimEnd(global::System.IO.Path.DirectorySeparatorChar);
        SetDataActionsEnabled(false);
        TestConnectionButton.IsEnabled = false;
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        await RefreshAllAsync();
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshAllAsync();

    private async void TestConnection_Click(object sender, RoutedEventArgs e) => await RefreshAllAsync();

    private void SetDataActionsEnabled(bool enabled)
    {
        _databaseReady = enabled;
        ShelterluvUpdateButton.IsEnabled = enabled;
        RestoreButton.IsEnabled = enabled;
        LoadFromExcelMenuItem.IsEnabled = enabled;
        EditTreatmentConditionsMenuItem.IsEnabled = enabled;
    }

    private async Task RefreshAllAsync()
    {
        TestConnectionButton.IsEnabled = false;
        SetDataActionsEnabled(false);
        ConnectionStatusTitle.Text = "Checking…";
        ConnectionStatusDetail.Text = "";

        List<string>? envLines = null;
        try
        {
            DotEnvLoader.LoadIntoEnvironment(DotEnvLoader.FindDefaultEnvFile(), overrideExisting: true);

            var envPath = DotEnvLoader.FindDefaultEnvFile();
            envLines = new List<string>();
            if (envPath != null)
                envLines.Add(".env: " + envPath);
            else
                envLines.Add("No .env found when walking up folders from: " + AppContext.BaseDirectory);

            envLines.Add("Env resolution order (first non-empty after Preferences): " +
                         string.Join(" → ", PostgresConnectionResolver.ResolutionEnvKeys));

            PostgresResolutionResult resolution;
            try
            {
                resolution = DataLoaderConnection.GetResolution();
            }
            catch (Exception ex)
            {
                ConnectionStatusTitle.Text = "Connection string could not be built";
                ConnectionStatusDetail.Text = string.Join("\n", envLines) + "\n\n" + FormatExceptionChain(ex);
                LastPullText.Text =
                    "If you use SUPABASE_CONNECTION_STRING with [YOUR-PASSWORD], set SUPABASE_PASSWORD in .env. Otherwise fix the URI or Npgsql key=value string.";
                BackupsList.ItemsSource = Array.Empty<BackupDisplayItem>();
                return;
            }

            if (!resolution.HasConnectionString)
            {
                ConnectionStatusTitle.Text = "Not configured";
                ConnectionStatusDetail.Text = string.Join("\n", envLines) +
                    "\n\nUse File → Preferences to save a connection string, or set SUPABASE_DIRECT_URL / POSTGRES_CONNECTION_STRING / SUPABASE_CONNECTION_STRING / DATABASE_URL in .env.";
                LastPullText.Text = "Connect to PostgreSQL to see Shelterluv sync status.";
                BackupsList.ItemsSource = Array.Empty<BackupDisplayItem>();
                return;
            }

            envLines.Add("Source: " + resolution.SourceDescription);
            ConnectionStatusDetail.Text = string.Join("\n", envLines);

            var probe = await PostgresConnectionDiagnostics.ProbeAsync(resolution.ConnectionString!).ConfigureAwait(true);

            if (probe.Ok)
            {
                ConnectionStatusTitle.Text = "Connected — " + resolution.SourceDescription;
                var lines = new List<string>(envLines) { "", probe.FormatMultiline() };
                var db = probe.Endpoint?.Database?.Trim();
                if (!string.IsNullOrEmpty(db))
                {
                    lines.Add("");
                    lines.Add(
                        $"Excel and Shelterluv loads write into database \"{db}\" (schema public). " +
                        "They only create or update tables in this hosted Postgres instance — no separate local database file.");
                }
                ConnectionStatusDetail.Text = string.Join("\n", lines);
                SetDataActionsEnabled(true);
                await LoadShelterluvAndBackupsAsync(resolution.ConnectionString!);
            }
            else
            {
                ConnectionStatusTitle.Text = "Cannot reach database — " + probe.Title;
                var lines = new List<string>(envLines) { "", probe.FormatMultiline() };
                ConnectionStatusDetail.Text = string.Join("\n", lines);
                LastPullText.Text = "Fix the connection above before running Shelterluv or Excel loads.";
                BackupsList.ItemsSource = Array.Empty<BackupDisplayItem>();
            }
        }
        catch (Exception ex)
        {
            ConnectionStatusTitle.Text = "Unexpected error while checking connection";
            ConnectionStatusDetail.Text = (envLines != null ? string.Join("\n", envLines) + "\n\n" : "") +
                FormatExceptionChain(ex);
            LastPullText.Text = "See the Hosted PostgreSQL panel above.";
            BackupsList.ItemsSource = Array.Empty<BackupDisplayItem>();
        }
        finally
        {
            TestConnectionButton.IsEnabled = true;
        }
    }

    private static string FormatExceptionChain(Exception ex)
    {
        var sb = new System.Text.StringBuilder();
        var depth = 0;
        for (var cur = ex; cur != null && depth < 8; cur = cur.InnerException, depth++)
        {
            if (depth > 0)
                sb.AppendLine();
            sb.Append(cur.GetType().Name).Append(": ").Append(cur.Message);
        }
        return sb.ToString();
    }

    private async Task LoadShelterluvAndBackupsAsync(string connectionString)
    {
        try
        {
            var (pullText, items) = await Task.Run(() =>
            {
                using var store = new ShelterPostgresStore(connectionString);
                store.EnsureSchema();
                var endDate = store.GetAppMetadata(AppMetadataKeys.LastShelterluvSyncEndDate);
                var utc = store.GetAppMetadata(AppMetadataKeys.LastShelterluvSyncUtc);
                string text;
                if (DateTime.TryParse(utc, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var u))
                {
                    text =
                        $"Last completed Shelterluv window end: {endDate ?? "—"}\nLast successful run finished (UTC): {u:yyyy-MM-dd HH:mm}Z";
                }
                else
                {
                    text = $"Last completed Shelterluv window end: {endDate ?? "—"}\nLast successful run finished: —";
                    if (string.IsNullOrEmpty(endDate))
                        text +=
                            "\n\nDashes mean no full sync has finished on this database yet (animals + procedures + treatments + vaccines). " +
                            "Event report date ranges still use each table’s MAX(report_date); if that is months old, the app now widens the pull to about the last week through today.";
                    else
                        text +=
                            "\n\nSync finished timestamp is missing (older DB or interrupted run). Window end above is from the last metadata write.";
                }

                var list = ShelterBackupDirectory.ListBackups(_backupRoot)
                    .Select(b => new BackupDisplayItem(b))
                    .ToList();
                return (text, list);
            }).ConfigureAwait(true);

            LastPullText.Text = pullText;
            BackupsList.ItemsSource = items;
        }
        catch (Exception ex)
        {
            LastPullText.Text = "Connected but failed to read metadata.\n" + FormatExceptionChain(ex)
                + PostgresConnectionDiagnostics.ConnectionHintsForException(ex);
            BackupsList.ItemsSource = Array.Empty<BackupDisplayItem>();
        }
    }

    private void MaybeShutdownAfterAction()
    {
        if (Application.Current is App app && app.ExitAfterAction)
            Application.Current.Shutdown();
    }

    private void EnsureDatabaseReadyOrNotify()
    {
        if (_databaseReady) return;
        MessageBox.Show(
            "PostgreSQL is not connected. Fix the connection status above (check .env hostname, network, and special characters in passwords for URI strings), then use Test connection.",
            Title,
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    private async void ShelterluvUpdate_Click(object sender, RoutedEventArgs e)
    {
        EnsureDatabaseReadyOrNotify();
        if (!_databaseReady) return;

        ShelterluvUpdateButton.IsEnabled = false;
        RestoreButton.IsEnabled = false;
        try
        {
            await Task.Run(() =>
            {
                using var store = DataLoaderConnection.OpenPostgres();
                ShelterluvIngest.RunFullShelterluvSync(store, _configsDir, _downloadDir);
                var path = ShelterBackupDirectory.NewBackupFilePath(_backupRoot, "shelterluv");
                store.ExportBackup(path, "shelterluv");
            }).ConfigureAwait(true);
            await RefreshAllAsync();
            MessageBox.Show("Shelterluv update finished and a new backup was created.", Title, MessageBoxButton.OK, MessageBoxImage.Information);
            MaybeShutdownAfterAction();
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, Title, MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            ShelterluvUpdateButton.IsEnabled = _databaseReady;
            RestoreButton.IsEnabled = _databaseReady;
        }
    }

    private async void Restore_Click(object sender, RoutedEventArgs e)
    {
        EnsureDatabaseReadyOrNotify();
        if (!_databaseReady) return;

        if (BackupsList.SelectedItem is not BackupDisplayItem item)
        {
            MessageBox.Show("Select a backup first.", Title, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (MessageBox.Show(
                $"Replace all data in PostgreSQL with:\n{item.Backing.FilePath}\n\nThis cannot be undone.",
                Title,
                MessageBoxButton.OKCancel,
                MessageBoxImage.Warning) != MessageBoxResult.OK)
            return;

        RestoreButton.IsEnabled = false;
        ShelterluvUpdateButton.IsEnabled = false;
        try
        {
            using var store = DataLoaderConnection.OpenPostgres();
            store.ImportBackup(item.Backing.FilePath);
            await RefreshAllAsync();
            MessageBox.Show("Restore completed.", Title, MessageBoxButton.OK, MessageBoxImage.Information);
            MaybeShutdownAfterAction();
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, Title, MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            RestoreButton.IsEnabled = _databaseReady;
            ShelterluvUpdateButton.IsEnabled = _databaseReady;
        }
    }

    private async void LoadFromExcel_Click(object sender, RoutedEventArgs e)
    {
        EnsureDatabaseReadyOrNotify();
        if (!_databaseReady) return;

        var dlg = new OpenFileDialog
        {
            Title = "Select any .xlsx in your export folder — all workbooks in that folder are loaded",
            Filter = "Excel (*.xlsx)|*.xlsx|All files (*.*)|*.*",
            Multiselect = true,
            CheckFileExists = true
        };
        if (dlg.ShowDialog() != true || dlg.FileNames.Length == 0)
            return;

        var paths = ExcelManualIngest.ExpandToDirectoryWorkbooks(dlg.FileNames);
        var previousPullText = LastPullText.Text;
        LoadFromExcelMenuItem.IsEnabled = false;
        ShelterluvUpdateButton.IsEnabled = false;
        RestoreButton.IsEnabled = false;
        Mouse.OverrideCursor = Cursors.Wait;
        LastPullText.Text =
            $"Loading {paths.Count} Excel file(s) (all .xlsx in the folder(s) of your selection)… this can take a while. Please wait.";
        try
        {
            await Task.Run(() =>
            {
                using var store = DataLoaderConnection.OpenPostgres();
                ExcelManualIngest.IngestFiles(store, paths);
                var path = ShelterBackupDirectory.NewBackupFilePath(_backupRoot, "excel");
                store.ExportBackup(path, "excel");
            }).ConfigureAwait(true);

            await RefreshAllAsync();
            var dbNote = DataLoaderConnection.TryGetResolvedDatabaseName();
            var msg = string.IsNullOrEmpty(dbNote)
                ? "Excel files loaded and a new backup was created.\n\nData was written to the PostgreSQL database from your connection string (schema public)."
                : $"Excel files loaded and a new backup was created.\n\nData was written to database \"{dbNote}\" (schema public).";
            MessageBox.Show(msg, Title, MessageBoxButton.OK, MessageBoxImage.Information);
            MaybeShutdownAfterAction();
        }
        catch (Exception ex)
        {
            LastPullText.Text = previousPullText;
            MessageBox.Show(FormatExceptionChain(ex), Title, MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            Mouse.OverrideCursor = null;
            LoadFromExcelMenuItem.IsEnabled = _databaseReady;
            ShelterluvUpdateButton.IsEnabled = _databaseReady;
            RestoreButton.IsEnabled = _databaseReady;
        }
    }

    private void EditTreatmentConditions_Click(object sender, RoutedEventArgs e)
    {
        EnsureDatabaseReadyOrNotify();
        if (!_databaseReady) return;

        try
        {
            using var store = DataLoaderConnection.OpenPostgres();
            var editor = new TreatmentConditionsEditorWindow(store) { Owner = this };
            editor.ShowDialog();
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, Title, MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void Preferences_Click(object sender, RoutedEventArgs e)
    {
        var prefs = DataLoaderPreferencesStorage.Load();
        var win = new DataLoaderPreferencesWindow(prefs) { Owner = this };
        if (win.ShowDialog() == true)
            await RefreshAllAsync();
    }

    private void Exit_Click(object sender, RoutedEventArgs e) => Close();

    private sealed class BackupDisplayItem
    {
        public BackupDisplayItem(ShelterBackupListItem backing)
        {
            Backing = backing;
            var name = global::System.IO.Path.GetFileName(backing.FilePath);
            Display = $"{backing.LastWriteUtc:yyyy-MM-dd HH:mm} UTC  —  {name}";
        }

        public ShelterBackupListItem Backing { get; }
        public string Display { get; }
    }
}
