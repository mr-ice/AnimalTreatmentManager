using System.Data;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using ClosedXML.Excel;

namespace AnimalTreatmentManager.Services;

/// <summary>Loads and merges animal-population*.xlsx into a DataTable.</summary>
public static class AnimalPopulationLoader
{
    /// <summary>Opens a read-only stream for the first xlsx at the given source path.</summary>
    /// <param name="sourcePath">Directory path, or path to a .zip file, or path to a single .xlsx file.</param>
    /// <param name="entryPaths">For a directory: full file paths. For a zip: entry names. For a single file: one full path.</param>
    public static IEnumerable<Stream> OpenStreams(string sourcePath, IReadOnlyList<string> entryPaths)
    {
        if (entryPaths.Count == 0)
            yield break;

        sourcePath = sourcePath.Trim();
        if (Directory.Exists(sourcePath))
        {
            foreach (var p in entryPaths)
            {
                if (!File.Exists(p)) continue;
                yield return File.OpenRead(p);
            }
            yield break;
        }

        if (File.Exists(sourcePath) && string.Equals(Path.GetExtension(sourcePath), ".zip", StringComparison.OrdinalIgnoreCase))
        {
            using var zip = ZipFile.OpenRead(sourcePath);
            foreach (var name in entryPaths)
            {
                var entry = zip.GetEntry(name)
                    ?? zip.Entries.FirstOrDefault(e => string.Equals(e.FullName, name, StringComparison.OrdinalIgnoreCase))
                    ?? zip.Entries.FirstOrDefault(e => string.Equals(Path.GetFileName(e.Name), Path.GetFileName(name), StringComparison.OrdinalIgnoreCase));
                if (entry == null) continue;
                var ms = new MemoryStream();
                using (var es = entry.Open())
                    es.CopyTo(ms);
                ms.Position = 0;
                yield return ms;
            }
            yield break;
        }

        // Source is a single file path: entryPaths are full paths to other files in same dir (e.g. custom-report*.xlsx). Open each.
        foreach (var p in entryPaths)
        {
            if (!File.Exists(p)) continue;
            yield return File.OpenRead(p);
        }
    }

    /// <summary>Reads the first worksheet of an xlsx stream into a DataTable (first row = headers).</summary>
    public static DataTable ReadSheetToTable(Stream xlsxStream)
    {
        var table = new DataTable();
        using var book = new XLWorkbook(xlsxStream);
        var sheet = book.Worksheet(1);
        if (sheet == null)
            return table;

        var range = sheet.RangeUsed();
        if (range == null)
            return table;

        var firstRow = range.FirstRow();
        var colCount = range.ColumnCount();
        if (colCount <= 0)
            return table;

        for (var c = 1; c <= colCount; c++)
        {
            var colName = firstRow.Cell(c).GetString().Trim();
            if (string.IsNullOrEmpty(colName))
                colName = $"Column{c}";
            table.Columns.Add(EnsureUniqueColumnName(table, colName), typeof(string));
        }

        foreach (var row in range.Rows().Skip(1))
        {
            var dataRow = table.NewRow();
            for (var i = 0; i < table.Columns.Count; i++)
            {
                var cell = row.Cell(i + 1);
                dataRow[i] = cell.GetString().Trim();
            }
            table.Rows.Add(dataRow);
        }

        return table;
    }

    /// <summary>Loads and merges all streams into one DataTable.</summary>
    /// <param name="perFileRowCounts">When non-null, populated with (path, rowCount) for each file loaded (for debug logging).</param>
    public static DataTable LoadAndMerge(string sourcePath, IReadOnlyList<string> entryPaths, List<(string Path, int Rows)>? perFileRowCounts = null)
    {
        DataTable? merged = null;
        var streams = OpenStreams(sourcePath, entryPaths).ToList();

        for (var i = 0; i < streams.Count; i++)
        {
            var path = i < entryPaths.Count ? entryPaths[i] : "";
            var stream = streams[i];
            try
            {
                using (stream)
                {
                    var table = ReadSheetToTable(stream);
                    var rowCount = table.Rows.Count;
                    if (perFileRowCounts != null)
                        perFileRowCounts.Add((path, rowCount));
                    if (table.Rows.Count == 0 && table.Columns.Count == 0)
                        continue;
                    if (merged == null)
                        merged = table;
                    else
                        MergeInto(merged, table);
                }
            }
            catch
            {
                if (perFileRowCounts != null)
                    perFileRowCounts.Add((path, -1)); // -1 or 0 to indicate error
                // skip bad file
            }
        }

        var result = merged ?? new DataTable();
        InferNumericColumns(result);
        return result;
    }

    /// <summary>Converts string columns to double where all non-empty values parse as numbers, so sorting is numeric.</summary>
    private static void InferNumericColumns(DataTable table)
    {
        if (table.Rows.Count == 0) return;

        foreach (DataColumn col in table.Columns.Cast<DataColumn>().ToList())
        {
            var allNumeric = true;
            foreach (DataRow row in table.Rows)
            {
                var s = row[col]?.ToString()?.Trim();
                if (string.IsNullOrEmpty(s)) continue;
                if (!double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out _))
                {
                    allNumeric = false;
                    break;
                }
            }
            if (!allNumeric) continue;

            var values = new List<double?>();
            foreach (DataRow row in table.Rows)
            {
                var s = row[col]?.ToString()?.Trim();
                if (string.IsNullOrEmpty(s))
                    values.Add(null);
                else if (double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var n))
                    values.Add(n);
                else
                    values.Add(null);
            }

            var colIndex = table.Columns.IndexOf(col);
            table.Columns.Remove(col);
            var newCol = new DataColumn(col.ColumnName, typeof(double));
            table.Columns.Add(newCol);
            newCol.SetOrdinal(colIndex);

            for (var i = 0; i < table.Rows.Count; i++)
                table.Rows[i][newCol] = values[i] is { } v ? (object)v : DBNull.Value;
        }
    }

    private static void MergeInto(DataTable target, DataTable source)
    {
        foreach (DataColumn col in source.Columns)
        {
            if (!target.Columns.Contains(col.ColumnName))
                target.Columns.Add(EnsureUniqueColumnName(target, col.ColumnName), typeof(string));
        }
        foreach (DataRow srcRow in source.Rows)
        {
            var newRow = target.NewRow();
            foreach (DataColumn col in source.Columns)
            {
                var name = col.ColumnName;
                if (target.Columns.Contains(name))
                    newRow[name] = srcRow[col];
            }
            target.Rows.Add(newRow);
        }
    }

    private static string EnsureUniqueColumnName(DataTable table, string baseName)
    {
        var name = baseName;
        var n = 0;
        while (table.Columns.Contains(name))
            name = $"{baseName}_{++n}";
        return name;
    }
}
