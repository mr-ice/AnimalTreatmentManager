using System.Data;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using AnimalTreatmentManager.Services;

namespace AnimalTreatmentManager;

/// <summary>Converts a Schedule grid cell to a background brush (Green/Yellow/Red) from row data and column. Multi-binding includes DataContext so recycled cells refresh color correctly.</summary>
public sealed class ScheduleCellColorConverter : IMultiValueConverter
{
    public object? Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        if (values == null || values.Length == 0 || values[0] is not DataGridCell cell || parameter is not ScheduleColorContext ctx)
            return null;

        var colName = GetColumnNameFromCell(cell);
        if (string.IsNullOrEmpty(colName)) return null;

        var conditionName = ScheduleBuilder.ToConditionName(colName, ctx.ConditionOrder) ?? colName;
        var dataRow = GetDataRowFromCell(cell);
        if (dataRow == null) return null;

        var dateStr = dataRow[colName]?.ToString()?.Trim();
        if (string.IsNullOrEmpty(dateStr)) return null;
        if (string.Equals(dateStr, "n/a", StringComparison.OrdinalIgnoreCase))
            return new SolidColorBrush(Color.FromRgb(200, 255, 200));

        if (string.Equals(conditionName, "Altered", StringComparison.OrdinalIgnoreCase))
        {
            var lowered = dateStr.ToLowerInvariant();
            if (lowered.Contains("done"))
                return new SolidColorBrush(Color.FromRgb(200, 255, 200));
            if (lowered.Contains("not"))
                return new SolidColorBrush(Color.FromRgb(255, 200, 200));
            return new SolidColorBrush(Color.FromRgb(255, 255, 200));
        }

        if (!ctx.ScheduleWeeks.TryGetValue(conditionName, out var allowedWeeks)) return null;

        var date = ScheduleBuilder.ParseTreatmentDate(dateStr);
        if (!date.HasValue) return null;

        double weeksSince = (DateTime.Today - date.Value.Date).TotalDays / 7.0;
        var category = ScheduleBuilder.GetScheduleColorCategory(weeksSince, allowedWeeks);

        return category switch
        {
            ScheduleColorCategory.OnTrack => new SolidColorBrush(Color.FromRgb(200, 255, 200)),
            ScheduleColorCategory.NearDue => new SolidColorBrush(Color.FromRgb(255, 255, 200)),
            _ => new SolidColorBrush(Color.FromRgb(255, 200, 200))
        };
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
        => throw new NotImplementedException();

    private static string? GetColumnNameFromCell(DataGridCell cell)
    {
        if (cell.Column is not DataGridBoundColumn boundCol)
            return null;
        var path = (boundCol.Binding as Binding)?.Path?.Path;
        return path;
    }

    private static DataRow? GetDataRowFromCell(DataGridCell cell)
    {
        var row = FindVisualParent<DataGridRow>(cell);
        if (row?.Item is not DataRowView rowView) return null;
        return rowView.Row;
    }

    private static T? FindVisualParent<T>(DependencyObject child) where T : DependencyObject
    {
        for (var parent = VisualTreeHelper.GetParent(child); parent != null; parent = VisualTreeHelper.GetParent(parent))
        {
            if (parent is T t) return t;
        }
        return null;
    }
}

/// <summary>Held in ScheduleGrid.Tag and passed to ScheduleCellColorConverter so it can compute cell color.</summary>
public sealed class ScheduleColorContext
{
    public IReadOnlyDictionary<string, int> ScheduleWeeks { get; set; } = new Dictionary<string, int>();
    public IReadOnlyList<string> ConditionOrder { get; set; } = Array.Empty<string>();
}
