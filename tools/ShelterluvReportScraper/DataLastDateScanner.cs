using System.Text.RegularExpressions;

namespace ShelterluvReportScraper;

/// <summary>
/// Latest YYYY-MM-DD or YYYYMMDD found in any top-level <c>*.xlsx</c> filename (same pattern as the WPF app uses for animal-population files).
/// </summary>
public static class DataLastDateScanner
{
    /// <summary>Infer the most recent data date from Excel filenames in <paramref name="directoryPath"/> (top-level only).</summary>
    /// <exception cref="DirectoryNotFoundException"></exception>
    /// <exception cref="InvalidOperationException">No .xlsx files or no parseable dates and empty folder.</exception>
    public static DateOnly InferLastDataDate(string directoryPath)
    {
        var full = Path.GetFullPath(directoryPath);
        if (!Directory.Exists(full))
            throw new DirectoryNotFoundException($"Data directory not found: {full}");

        var files = Directory.GetFiles(full, "*.xlsx", SearchOption.TopDirectoryOnly);
        if (files.Length == 0)
            throw new InvalidOperationException($"No .xlsx files found in data directory: {full}");

        DateOnly? maxFromName = null;
        foreach (var file in files)
        {
            var d = TryParseDateFromFilename(Path.GetFileName(file));
            if (d.HasValue && (!maxFromName.HasValue || d.Value > maxFromName.Value))
                maxFromName = d.Value;
        }

        if (maxFromName.HasValue)
        {
            Console.WriteLine($"Inferred --from {maxFromName:yyyy-MM-dd} from .xlsx filenames in {full}");
            return maxFromName.Value;
        }

        var latestWrite = files.Select(f => new FileInfo(f).LastWriteTimeUtc.Date).Max();
        var fallback = DateOnly.FromDateTime(latestWrite);
        Console.WriteLine($"No YYYY-MM-DD in filenames; using latest file date (UTC): {fallback:yyyy-MM-dd}");
        return fallback;
    }

    private static DateOnly? TryParseDateFromFilename(string filename)
    {
        if (string.IsNullOrEmpty(filename))
            return null;
        var m = Regex.Match(filename, @"(\d{4})-(\d{2})-(\d{2})");
        if (m.Success && TryMakeDate(m, out var d))
            return d;
        m = Regex.Match(filename, @"(\d{4})(\d{2})(\d{2})");
        if (m.Success && TryMakeDate(m, out d))
            return d;
        return null;
    }

    private static bool TryMakeDate(Match m, out DateOnly date)
    {
        date = default;
        if (!int.TryParse(m.Groups[1].Value, out var y) ||
            !int.TryParse(m.Groups[2].Value, out var mo) ||
            !int.TryParse(m.Groups[3].Value, out var day))
            return false;
        if (y is < 2000 or > 2100 || mo is < 1 or > 12 || day is < 1 or > 31)
            return false;
        try
        {
            date = new DateOnly(y, mo, day);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
