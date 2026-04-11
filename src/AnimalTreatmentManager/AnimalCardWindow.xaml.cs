using System.Data;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using AnimalTreatmentManager.Storage;

namespace AnimalTreatmentManager;

public partial class AnimalCardWindow : Window
{
    private string _shelterluvProfileId = "";

    public AnimalCardWindow()
    {
        InitializeComponent();
    }

    /// <summary>Shows population row as label/value pairs and treatment summary (per condition: last date + last 3).</summary>
    public void SetData(string animalId, DataRow? populationRow, IReadOnlyList<ConditionSummaryItem> treatmentSummary)
    {
        TitleText.Text = string.IsNullOrEmpty(animalId) ? "Animal" : $"Animal — {animalId}";
        _shelterluvProfileId = populationRow != null
            && populationRow.Table.Columns.Contains(ShelterluvPopulationFields.ProfileId)
            ? (populationRow[ShelterluvPopulationFields.ProfileId]?.ToString()?.Trim() ?? "")
            : "";
        var hasProfile = !string.IsNullOrEmpty(_shelterluvProfileId);
        OpenShelterluvButton.IsEnabled = hasProfile;
        OpenShelterluvButton.ToolTip = hasProfile
            ? null
            : "No Shelterluv Profile ID — run a Shelterluv sync in DataLoader to populate links";
        DetailsPanel.Children.Clear();
        DetailsPanel.RowDefinitions.Clear();
        if (populationRow != null)
        {
            var table = populationRow.Table;
            for (var i = 0; i < table.Columns.Count; i++)
            {
                DetailsPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var col = table.Columns[i];
                var label = new TextBlock
                {
                    Text = col.ColumnName + ":",
                    FontWeight = FontWeights.SemiBold,
                    Foreground = System.Windows.Media.Brushes.Gray,
                    Margin = new Thickness(0, 4, 12, 4),
                    VerticalAlignment = VerticalAlignment.Top
                };
                var value = new TextBlock
                {
                    Text = populationRow[col]?.ToString()?.Trim() ?? "",
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 4, 0, 4)
                };
                Grid.SetRow(label, i);
                Grid.SetColumn(label, 0);
                Grid.SetRow(value, i);
                Grid.SetColumn(value, 1);
                DetailsPanel.Children.Add(label);
                DetailsPanel.Children.Add(value);
            }
        }
        else
        {
            DetailsPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var noRecord = new TextBlock { Text = "No population record.", Foreground = System.Windows.Media.Brushes.Gray, Margin = new Thickness(0, 4, 0, 4) };
            Grid.SetRow(noRecord, 0);
            Grid.SetColumn(noRecord, 0);
            Grid.SetColumnSpan(noRecord, 2);
            DetailsPanel.Children.Add(noRecord);
        }

        TreatmentSummaryPanel.Children.Clear();
        TreatmentSummaryPanel.Children.Add(new TextBlock
        {
            Text = "Treatment summary",
            FontWeight = FontWeights.SemiBold,
            FontSize = 13,
            Foreground = System.Windows.Media.Brushes.Gray,
            Margin = new Thickness(0, 0, 0, 8)
        });
        if (treatmentSummary.Count == 0)
        {
            TreatmentSummaryPanel.Children.Add(new TextBlock { Text = "No treatment data.", Foreground = System.Windows.Media.Brushes.Gray, Margin = new Thickness(0, 0, 0, 12) });
        }
        else
        {
            foreach (var item in treatmentSummary)
            {
                var border = new Border
                {
                    Background = System.Windows.Media.Brushes.AliceBlue,
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(10, 8, 10, 8),
                    Margin = new Thickness(0, 0, 0, 10)
                };
                var stack = new StackPanel();
                stack.Children.Add(new TextBlock
                {
                    Text = item.Condition,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = System.Windows.Media.Brushes.DarkSlateBlue
                });
                stack.Children.Add(new TextBlock
                {
                    Text = "Last: " + (item.LastDate ?? "—"),
                    Margin = new Thickness(0, 4, 0, 0)
                });
                if (item.LastThree.Count > 0)
                {
                    stack.Children.Add(new TextBlock { Text = "Recent:", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 6, 0, 2) });
                    foreach (var (date, product) in item.LastThree)
                        stack.Children.Add(new TextBlock { Text = $"  {date} — {product}", Margin = new Thickness(0, 0, 0, 2), TextWrapping = TextWrapping.Wrap });
                }
                border.Child = stack;
                TreatmentSummaryPanel.Children.Add(border);
            }
        }
    }

    private void OpenShelterluv_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(_shelterluvProfileId))
            return;
        var url = "https://new.shelterluv.com/animal/" + Uri.EscapeDataString(_shelterluvProfileId);
        try
        {
            var browserExe = FindBrowserExe();
            if (browserExe != null)
                Process.Start(new ProcessStartInfo { FileName = browserExe, Arguments = url, UseShellExecute = false });
            else
                Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Could not open browser:\n{ex.Message}", "Shelterluv", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private static string? FindBrowserExe()
    {
        var chromePaths = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Google\Chrome\Application\chrome.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"Google\Chrome\Application\chrome.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Google\Chrome\Application\chrome.exe"),
        };
        foreach (var p in chromePaths)
            if (File.Exists(p)) return p;

        var edgePaths = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Microsoft\Edge\Application\msedge.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"Microsoft\Edge\Application\msedge.exe"),
        };
        foreach (var p in edgePaths)
            if (File.Exists(p)) return p;

        return null;
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}

/// <summary>Per-condition summary: last treatment date and last three (date, product).</summary>
public sealed class ConditionSummaryItem
{
    public string Condition { get; set; } = "";
    public string? LastDate { get; set; }
    public List<(string Date, string Product)> LastThree { get; set; } = new();
}
