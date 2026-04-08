using System.Data;
using ClosedXML.Excel;

namespace AnimalTreatmentManager.Storage;

/// <summary>Reads the first worksheet of an .xlsx into a string-keyed <see cref="DataTable"/> (first row = headers).</summary>
public static class ExcelFirstSheetReader
{
    public static DataTable ReadToDataTable(string xlsxPath)
    {
        using var stream = File.OpenRead(xlsxPath);
        return ReadToDataTable(stream);
    }

    public static DataTable ReadToDataTable(Stream xlsxStream)
    {
        var table = new DataTable();
        using var book = new XLWorkbook(xlsxStream);
        var sheet = book.Worksheet(1);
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
                dataRow[i] = row.Cell(i + 1).GetString().Trim();
            table.Rows.Add(dataRow);
        }

        return table;
    }

    private static string EnsureUniqueColumnName(DataTable table, string baseName)
    {
        var name = baseName;
        var n = 2;
        while (table.Columns.Contains(name))
            name = $"{baseName}_{n++}";
        return name;
    }
}
