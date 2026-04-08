using System.IO;
using System.Windows;
using AnimalTreatmentManager.Models;
using AnimalTreatmentManager.Services;
using Microsoft.Win32;

namespace AnimalTreatmentManager;

public partial class PreferencesWindow : Window
{
    private readonly Preferences _prefs;
    private readonly IReadOnlyList<string> _unmappedProductNames;

    public PreferencesWindow(Preferences prefs, IReadOnlyList<string>? unmappedProductNames = null)
    {
        _prefs = prefs;
        _unmappedProductNames = unmappedProductNames ?? Array.Empty<string>();
        InitializeComponent();
        PostgresConnectionStringBox.Text = prefs.PostgresConnectionString ?? string.Empty;
        DataSourcePathBox.Text = prefs.DataSourcePath ?? string.Empty;
        ShelterluvUrlPrefixBox.Text = prefs.ShelterluvAnimalUrlPrefix ?? string.Empty;
        LogFilePathBox.Text = prefs.LogFilePath ?? string.Empty;
        var level = prefs.LogLevel?.Trim() ?? "Off";
        for (var i = 0; i < LogLevelCombo.Items.Count; i++)
        {
            if (LogLevelCombo.Items[i] is System.Windows.Controls.ComboBoxItem item
                && item.Content?.ToString()?.Equals(level, StringComparison.OrdinalIgnoreCase) == true)
            {
                LogLevelCombo.SelectedIndex = i;
                break;
            }
        }
        if (LogLevelCombo.SelectedIndex < 0)
            LogLevelCombo.SelectedIndex = 0;
    }

    private void BrowseDataSource_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Select folder, .zip, or .xlsx",
            Filter = "Excel and Zip (*.xlsx;*.zip)|*.xlsx;*.zip|All files (*.*)|*.*",
            CheckFileExists = false,
            ValidateNames = false,
        };
        var current = DataSourcePathBox.Text?.Trim();
        try
        {
            if (!string.IsNullOrEmpty(current))
            {
                var full = Path.GetFullPath(current);
                if (Directory.Exists(full))
                {
                    dlg.InitialDirectory = full;
                    dlg.FileName = "";
                }
                else if (File.Exists(full))
                {
                    var dir = Path.GetDirectoryName(full);
                    if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                        dlg.InitialDirectory = dir;
                    dlg.FileName = Path.GetFileName(full);
                }
                else if (Path.GetDirectoryName(full) is { } d && Directory.Exists(d))
                {
                    dlg.InitialDirectory = d;
                }
            }
        }
        catch
        {
            /* ignore */
        }
        if (dlg.ShowDialog() != true)
            return;
        var picked = (dlg.FileName ?? "").Trim();
        if (string.IsNullOrEmpty(picked))
            return;
        string resolved;
        try
        {
            resolved = Path.GetFullPath(picked);
        }
        catch
        {
            return;
        }
        if (File.Exists(resolved))
            DataSourcePathBox.Text = resolved;
        else if (Directory.Exists(resolved))
            DataSourcePathBox.Text = resolved;
        else
        {
            var parent = Path.GetDirectoryName(resolved);
            if (!string.IsNullOrEmpty(parent) && Directory.Exists(parent))
                DataSourcePathBox.Text = parent;
            else
                DataSourcePathBox.Text = resolved;
        }
    }

    private void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        _prefs.PostgresConnectionString = PostgresConnectionStringBox.Text?.Trim() ?? string.Empty;
        _prefs.DataSourcePath = DataSourcePathBox.Text?.Trim() ?? string.Empty;
        _prefs.ShelterluvAnimalUrlPrefix = ShelterluvUrlPrefixBox.Text?.Trim() ?? string.Empty;
        _prefs.LogLevel = (LogLevelCombo.SelectedItem as System.Windows.Controls.ComboBoxItem)?.Content?.ToString() ?? "Off";
        _prefs.LogFilePath = LogFilePathBox.Text?.Trim() ?? string.Empty;
        PreferencesStorage.Save(_prefs);
        DialogResult = true;
        Close();
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void EditTreatmentConditionsButton_Click(object sender, RoutedEventArgs e)
    {
        var editor = new TreatmentConditionsEditorWindow(_unmappedProductNames) { Owner = this };
        editor.ShowDialog();
    }
}
