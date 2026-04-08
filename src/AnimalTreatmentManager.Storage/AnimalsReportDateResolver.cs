using System.Data;
using AnimalTreatmentManager.Core;

namespace AnimalTreatmentManager.Storage;

/// <summary>Infers the roster/report-as-of date for Shelterluv animal population Excel (one value per import).</summary>
internal static class AnimalsReportDateResolver
{
    /// <summary>
    /// Uses a detected date column (max of parsed row values) when present; otherwise the workbook file's last write time (export proxy).
    /// </summary>
    internal static DateOnly ResolveFromSheet(DataTable data, string xlsxPath)
    {
        var colNames = data.Columns.Cast<DataColumn>().Select(c => c.ColumnName).ToList();
        var dateCol = TreatmentSchemaHints.FindAnimalsSnapshotDateColumn(colNames);
        if (dateCol != null)
        {
            DateOnly? max = null;
            foreach (DataRow row in data.Rows)
            {
                var d = TreatmentDateParsing.ParseReportDateOnly(row[dateCol]?.ToString());
                if (d.HasValue && (!max.HasValue || d.Value > max.Value))
                    max = d;
            }

            if (max.HasValue)
                return max.Value;
        }

        return DateOnly.FromDateTime(File.GetLastWriteTime(xlsxPath));
    }
}
