namespace AnimalTreatmentManager.Storage;

/// <summary>Column name guessing aligned with <c>TreatmentsLoader</c> for Shelterluv exports.</summary>
internal static class TreatmentSchemaHints
{
    internal static readonly string[] DateCandidates =
    {
        "Date Given", "Date", "Treatment Date", "Procedure Date", "Vaccination Date",
        "Date of Service", "Service Date", "When", "Completed Date", "Administered Date"
    };

    /// <summary>Columns that indicate report / export as-of for population roster (not per-row clinical dates).</summary>
    internal static readonly string[] AnimalsSnapshotDateCandidates =
    {
        "Report Date", "As of Date", "As Of", "Snapshot Date", "Export Date", "Generated Date"
    };

    internal static string? FindDateColumn(IReadOnlyList<string> colNames) => FindColumn(colNames, DateCandidates);

    internal static string? FindAnimalsSnapshotDateColumn(IReadOnlyList<string> colNames) =>
        FindColumn(colNames, AnimalsSnapshotDateCandidates);

    private static string? FindColumn(IReadOnlyList<string> colNames, string[] candidates)
    {
        foreach (var c in candidates)
        {
            var match = colNames.FirstOrDefault(n =>
                n.Trim().Equals(c, StringComparison.OrdinalIgnoreCase) ||
                n.Contains(c, StringComparison.OrdinalIgnoreCase));
            if (match != null) return match;
        }
        return null;
    }
}
