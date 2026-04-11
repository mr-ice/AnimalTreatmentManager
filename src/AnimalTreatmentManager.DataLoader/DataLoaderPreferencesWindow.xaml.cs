using System.Windows;

namespace AnimalTreatmentManager.DataLoader;

public partial class DataLoaderPreferencesWindow : Window
{
    private readonly DataLoaderPreferences _prefs;

    public DataLoaderPreferencesWindow(DataLoaderPreferences prefs)
    {
        _prefs = prefs;
        InitializeComponent();
        PostgresConnectionStringBox.Text = prefs.PostgresConnectionString ?? string.Empty;
        ShelterluvUsernameBox.Text = prefs.ShelterluvUsername ?? string.Empty;
        ShelterluvPasswordBox.Text = prefs.ShelterluvPassword ?? string.Empty;
    }

    private void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        _prefs.PostgresConnectionString = PostgresConnectionStringBox.Text?.Trim() ?? string.Empty;
        _prefs.ShelterluvUsername = ShelterluvUsernameBox.Text?.Trim() ?? string.Empty;
        _prefs.ShelterluvPassword = ShelterluvPasswordBox.Text ?? string.Empty;
        DataLoaderPreferencesStorage.Save(_prefs);
        DialogResult = true;
        Close();
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
