using System.Windows;
using System.Windows.Controls;

namespace AnimalTreatmentManager;

public partial class FilterDialog : Window
{
    public string? SelectedValue { get; private set; }
    public bool ClearFilterRequested { get; private set; }

    public FilterDialog(string columnName, System.Collections.Generic.IEnumerable<string> values, string currentFilter)
    {
        InitializeComponent();
        CaptionText.Text = $"Filter by: {columnName}";
        foreach (var v in values)
            ValueList.Items.Add(v);
        if (ValueList.Items.Count > 0)
            ValueList.SelectedIndex = 0;
    }

    private void OkButton_Click(object sender, RoutedEventArgs e)
    {
        SelectedValue = ValueList.SelectedItem?.ToString();
        DialogResult = true;
        Close();
    }

    private void ClearFilter_Click(object sender, RoutedEventArgs e)
    {
        ClearFilterRequested = true;
        SelectedValue = null;
        DialogResult = true;
        Close();
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
