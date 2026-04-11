using System.Windows;
using AnimalTreatmentManager.Models;
using AnimalTreatmentManager.Services;

namespace AnimalTreatmentManager;

public partial class PreferencesWindow : Window
{
    private readonly Preferences _prefs;

    public PreferencesWindow(Preferences prefs)
    {
        _prefs = prefs;
        InitializeComponent();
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

    private void SaveButton_Click(object sender, RoutedEventArgs e)
    {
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

}
