using System.Data;
using AnimalTreatmentManager.Core;

namespace AnimalTreatmentManager.Services;

/// <summary>Builds the Schedule tab: one row per animal, columns per condition with last treatment date.</summary>
public static class ScheduleBuilder
{
    public const string AlteredDone = "Done";
    public const string AlteredNotDone = "Not done";
    public const string AlteredUnknown = "Unknown";

    /// <summary>Parses a date string from the treatments table. Handles text dates and Excel serial numbers (OLE automation date). Returns null if unparseable.</summary>
    public static DateTime? ParseTreatmentDate(string? value) => TreatmentDateParsing.ParseTreatmentDate(value);

    /// <summary>Column name safe for WPF DataGrid binding (slash breaks binding). Use this for Schedule table column names.</summary>
    public static string ToScheduleColumnName(string conditionName)
    {
        if (string.IsNullOrEmpty(conditionName)) return conditionName;
        return conditionName.Replace("/", "-", StringComparison.Ordinal);
    }

    /// <summary>Maps a schedule table column name back to the condition name (e.g. Flea-Tick -> Flea/Tick) using the condition list.</summary>
    public static string? ToConditionName(string scheduleColumnName, IReadOnlyList<string> conditionOrder)
    {
        if (string.IsNullOrEmpty(scheduleColumnName) || conditionOrder == null) return null;
        foreach (var cond in conditionOrder)
        {
            if (string.Equals(ToScheduleColumnName(cond), scheduleColumnName, StringComparison.OrdinalIgnoreCase))
                return cond;
        }
        return null;
    }

    /// <summary>Builds a DataTable: Animal ID, Name, then one column per condition (binding-safe names) with last treatment date (yyyy-MM-dd) or empty.</summary>
    public static DataTable BuildSchedule(
        DataTable population,
        DataTable treatments,
        IReadOnlyDictionary<string, List<string>> treatmentToConditions,
        IReadOnlyList<string> conditionOrder)
    {
        var table = new DataTable();
        table.Columns.Add("Animal ID", typeof(string));
        table.Columns.Add("Name", typeof(string));
        table.Columns.Add("Animal Type", typeof(string));
        foreach (var cond in conditionOrder)
            table.Columns.Add(ToScheduleColumnName(cond), typeof(string));

        var idColPop = TreatmentsLoader.GetAnimalIdColumnName(population);
        var popColNames = population.Columns.Cast<DataColumn>().Select(c => c.ColumnName).ToList();
        var nameColPopResolved = FindColumn(popColNames, new[] { "Name", "Animal Name" });
        var animalTypeColResolved = FindColumn(popColNames, new[] { "Species", "Animal Type", "Type" });
        if (idColPop == null) return table;

        var idColTr = TreatmentsLoader.GetAnimalIdColumnName(treatments);
        var treatmentCol = TreatmentsLoader.GetTreatmentColumnName(treatments);
        var dateCol = TreatmentsLoader.GetTreatmentDateColumnName(treatments);

        // For each animal and condition, get max treatment date from treatments table (optional if no date column)
        var lastByAnimalAndCondition = new Dictionary<string, Dictionary<string, DateTime>>(StringComparer.OrdinalIgnoreCase);
        if (idColTr != null && treatmentCol != null && dateCol != null)
        {
            foreach (DataRow row in treatments.Rows)
        {
            var animalId = (row[idColTr]?.ToString() ?? "").Trim();
            if (string.IsNullOrEmpty(animalId)) continue;
            var treatmentName = (row[treatmentCol]?.ToString() ?? "").Trim();
            var conditions = TreatmentConditionMatcher.GetConditionsForTreatment(treatmentName, treatmentToConditions);
            if (conditions.Count == 0) continue;
            var dateVal = ScheduleBuilder.ParseTreatmentDate(row[dateCol]?.ToString());
            if (!dateVal.HasValue) continue;

            if (!lastByAnimalAndCondition.TryGetValue(animalId, out var byCond))
            {
                byCond = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
                lastByAnimalAndCondition[animalId] = byCond;
            }
            foreach (var c in conditions)
            {
                if (string.IsNullOrWhiteSpace(c)) continue;
                var key = c.Trim();
                if (string.Equals(key, "Ignore", StringComparison.OrdinalIgnoreCase)) continue;
                if (!byCond.TryGetValue(key, out var existing) || dateVal.Value > existing)
                    byCond[key] = dateVal.Value;
            }
        }
        }

        foreach (DataRow popRow in population.Rows)
        {
            var animalId = (popRow[idColPop]?.ToString() ?? "").Trim();
            if (string.IsNullOrEmpty(animalId)) continue;
            var name = nameColPopResolved != null ? (popRow[nameColPopResolved]?.ToString() ?? "").Trim() : "";
            var animalType = animalTypeColResolved != null ? (popRow[animalTypeColResolved]?.ToString() ?? "").Trim() : "";
            var newRow = table.NewRow();
            newRow["Animal ID"] = animalId;
            newRow["Name"] = name;
            newRow["Animal Type"] = animalType;
            if (lastByAnimalAndCondition.TryGetValue(animalId, out var byCond))
            {
                foreach (var cond in conditionOrder)
                {
                    if (string.Equals(cond, "Altered", StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (byCond.TryGetValue(cond, out var dt))
                        newRow[ToScheduleColumnName(cond)] = dt.ToString("yyyy-MM-dd");
                }
            }
            var alteredCol = ToScheduleColumnName("Altered");
            if (table.Columns.Contains(alteredCol))
            {
                newRow[alteredCol] = DetermineAlteredStatus(popRow, lastByAnimalAndCondition, animalId);
            }
            ApplyNotApplicableScheduleCells(newRow, conditionOrder, animalType);
            table.Rows.Add(newRow);
        }

        return table;
    }

    /// <summary>Schedule cell color per spec: Green = on track, Yellow = near due (1 or 0 weeks until due), Red = past due.</summary>
    public static ScheduleColorCategory GetScheduleColorCategory(double weeksSinceTreatment, int allowedWeeks)
    {
        if (allowedWeeks < 1) return ScheduleColorCategory.OnTrack;
        double weeksUntilDue = allowedWeeks - weeksSinceTreatment;
        if (weeksUntilDue > 1) return ScheduleColorCategory.OnTrack;
        if (weeksUntilDue >= 0) return ScheduleColorCategory.NearDue;
        return ScheduleColorCategory.PastDue;
    }

    private static string? FindColumn(IReadOnlyList<string> colNames, string[] candidates)
    {
        foreach (var c in candidates)
        {
            var match = colNames.FirstOrDefault(n => n.Trim().Equals(c, StringComparison.OrdinalIgnoreCase) || n.Contains(c, StringComparison.OrdinalIgnoreCase));
            if (match != null) return match;
        }
        return null;
    }

    private static string DetermineAlteredStatus(
        DataRow popRow,
        Dictionary<string, Dictionary<string, DateTime>> lastByAnimalAndCondition,
        string animalId)
    {
        if (lastByAnimalAndCondition.TryGetValue(animalId, out var byCond)
            && byCond.Keys.Any(k => string.Equals(k, "Altered", StringComparison.OrdinalIgnoreCase)))
            return AlteredDone;

        var cols = popRow.Table.Columns.Cast<DataColumn>().Select(c => c.ColumnName).ToList();
        var alteredCol = cols.FirstOrDefault(c =>
            c.Contains("altered", StringComparison.OrdinalIgnoreCase)
            || c.Contains("spay", StringComparison.OrdinalIgnoreCase)
            || c.Contains("neuter", StringComparison.OrdinalIgnoreCase)
            || c.Contains("steril", StringComparison.OrdinalIgnoreCase)
            || c.Contains("fixed", StringComparison.OrdinalIgnoreCase));
        if (string.IsNullOrEmpty(alteredCol))
            return AlteredUnknown;

        var raw = (popRow[alteredCol]?.ToString() ?? "").Trim();
        if (string.IsNullOrEmpty(raw))
            return AlteredUnknown;

        var normalized = raw.ToLowerInvariant();
        if (normalized is "yes" or "y" or "true" or "1" || normalized.Contains("altered") || normalized.Contains("spay") || normalized.Contains("neuter") || normalized.Contains("fixed"))
            return AlteredDone;
        if (normalized is "no" or "n" or "false" or "0" || normalized.Contains("intact") || normalized.Contains("not"))
            return AlteredNotDone;
        return AlteredUnknown;
    }

    private static void ApplyNotApplicableScheduleCells(DataRow row, IReadOnlyList<string> conditionOrder, string animalTypeRaw)
    {
        if (row?.Table == null || conditionOrder == null || string.IsNullOrWhiteSpace(animalTypeRaw)) return;
        var t = animalTypeRaw.Trim().ToLowerInvariant();
        var isDog = t.Contains("dog") || t.Contains("canine");
        var isCat = t.Contains("cat") || t.Contains("feline");

        if (isDog)
        {
            var fvr = ToScheduleColumnName("FVRCP");
            if (conditionOrder.Contains("FVRCP", StringComparer.OrdinalIgnoreCase) && row.Table.Columns.Contains(fvr))
                row[fvr] = "n/a";
        }
        if (isCat)
        {
            var bord = ToScheduleColumnName("Bordetella");
            if (conditionOrder.Contains("Bordetella", StringComparer.OrdinalIgnoreCase) && row.Table.Columns.Contains(bord))
                row[bord] = "n/a";
        }
    }
}

/// <summary>Schedule cell color for Red/Yellow/Green display.</summary>
public enum ScheduleColorCategory
{
    OnTrack,  // Green
    NearDue,  // Yellow: 1 or 0 weeks until due
    PastDue   // Red
}
