using System.Data;

namespace AnimalTreatmentManager.Services;

/// <summary>Basic stats derived from animal population data.</summary>
public sealed class AnimalStats
{
    public int TotalAnimals { get; init; }
    public int CatsInShelter { get; init; }
    public int TotalCats { get; init; }
    public int DogsInShelter { get; init; }
    public int TotalDogs { get; init; }
    /// <summary>Current Status breakdown; Foster lumped as "Foster" except underage foster (kept separate).</summary>
    public IReadOnlyList<(string Label, int Count)> CurrentStatusBreakdown { get; init; } = Array.Empty<(string, int)>();

    public static AnimalStats FromTable(DataTable table)
    {
        if (table == null || table.Rows.Count == 0)
            return new AnimalStats();

        var total = table.Rows.Count;
        var colNames = table.Columns.Cast<DataColumn>().Select(c => c.ColumnName).ToList();

        const string CurrentStatusCol = "Current Status";
        const string InShelterValue = "Available In-Shelter";
        var statusCol = colNames.FirstOrDefault(c => c.Trim().Equals(CurrentStatusCol, StringComparison.OrdinalIgnoreCase));
        var speciesCol = FindColumn(colNames, "species", "animal type", "type", "animal", "kind");

        int catsInShelter = 0, totalCats = 0, dogsInShelter = 0, totalDogs = 0;
        var statusCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (DataRow row in table.Rows)
        {
            var status = statusCol != null ? (row[statusCol]?.ToString() ?? "").Trim() : "";
            var species = speciesCol != null ? (row[speciesCol]?.ToString() ?? "").Trim().ToLowerInvariant() : "";

            var isCat = species.Contains("cat");
            var isDog = species.Contains("dog");
            var inShelter = status.Equals(InShelterValue, StringComparison.OrdinalIgnoreCase);

            if (isCat) totalCats++;
            if (isDog) totalDogs++;
            if (inShelter && isCat) catsInShelter++;
            if (inShelter && isDog) dogsInShelter++;

            var label = NormalizeStatusLabel(status);
            statusCounts.TryGetValue(label, out var c);
            statusCounts[label] = c + 1;
        }

        var currentStatusBreakdown = statusCounts
            .OrderByDescending(x => x.Value)
            .Select(kv => (kv.Key, kv.Value))
            .ToArray();

        return new AnimalStats
        {
            TotalAnimals = total,
            CatsInShelter = catsInShelter,
            TotalCats = totalCats,
            DogsInShelter = dogsInShelter,
            TotalDogs = totalDogs,
            CurrentStatusBreakdown = currentStatusBreakdown
        };
    }

    /// <summary>Lump all Foster together as "Foster" except underage foster (kept as-is).</summary>
    private static string NormalizeStatusLabel(string status)
    {
        if (string.IsNullOrWhiteSpace(status)) return "(blank)";
        var lower = status.Trim().ToLowerInvariant();
        if (!lower.Contains("foster")) return status.Trim();
        if (lower.Contains("underage")) return status.Trim();
        return "Foster";
    }

    private static string? FindColumn(IEnumerable<string> colNames, params string[] candidates)
    {
        var names = colNames.Select(c => c.Trim()).ToList();
        foreach (var c in candidates)
        {
            var match = names.FirstOrDefault(n => n.Contains(c, StringComparison.OrdinalIgnoreCase) || c.Contains(n, StringComparison.OrdinalIgnoreCase));
            if (match != null) return match;
        }
        return null;
    }
}
