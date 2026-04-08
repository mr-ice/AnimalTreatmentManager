using System.Globalization;

namespace AnimalTreatmentManager.Core;

/// <summary>Parses date strings from Shelterluv Excel exports (shared by WPF schedule and database ingest).</summary>
public static class TreatmentDateParsing
{
    private static readonly string[] DateFormats =
    {
        "yyyy-MM-dd", "yyyy/MM/dd", "MM/dd/yyyy", "M/d/yyyy", "MM-dd-yyyy", "M-d-yyyy",
        "dd-MMM-yyyy", "dd MMM yyyy", "MMM dd, yyyy"
    };

    /// <summary>Handles text dates and Excel serial strings from exports.</summary>
    public static DateTime? ParseTreatmentDate(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        value = value.Trim();
        if (DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
            return d;
        foreach (var fmt in DateFormats)
        {
            if (DateTime.TryParseExact(value, fmt, CultureInfo.InvariantCulture, DateTimeStyles.None, out d))
                return d;
        }
        if (double.TryParse(value, NumberStyles.Any, CultureInfo.InvariantCulture, out var serial)
            && serial >= 1 && serial < 2958466)
        {
            try
            {
                return DateTime.FromOADate(serial);
            }
            catch (ArgumentException)
            {
                /* invalid OADate */
            }
        }
        return null;
    }

    /// <summary>Returns calendar date in local time, or null if unparseable.</summary>
    public static DateOnly? ParseReportDateOnly(string? value)
    {
        var dt = ParseTreatmentDate(value);
        return dt.HasValue ? DateOnly.FromDateTime(dt.Value.Date) : null;
    }
}
