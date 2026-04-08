using System.Data;

namespace AnimalTreatmentManager.Services;

/// <summary>Loads treatment/procedure/vaccine rows and filters/highlights against animal population.</summary>
public static class TreatmentsLoader
{
    private static readonly string[] AnimalIdCandidates = { "Animal ID", "Animal Id", "AnimalID" };
    private static readonly string[] NameCandidates = { "Name", "Animal Name" };
    private static readonly string[] SpeciesCandidates = { "Species", "Animal Type" };
    private static readonly string[] BreedCandidates = { "Breed" };
    private static readonly string[] LocationCandidates = { "Location", "Current Status" };
    private static readonly string[] TreatmentCandidates =
    {
        "Product", "Treatment", "Procedure", "Service", "Vaccine",
        "Treatment Name", "Procedure Name", "Service Name", "Vaccine Name",
        "Item", "Medication", "Description", "Name"
    };
    private static readonly string[] DateCandidates =
    {
        "Date Given", "Date", "Treatment Date", "Procedure Date", "Vaccination Date",
        "Date of Service", "Service Date", "When", "Completed Date", "Administered Date"
    };

    /// <summary>Builds a lookup of Animal ID -> (Name, Species, Breed, Location) from the population table.</summary>
    public static IReadOnlyDictionary<string, (string Name, string Species, string Breed, string Location)> BuildPopulationLookup(DataTable population)
    {
        var dict = new Dictionary<string, (string, string, string, string)>(StringComparer.OrdinalIgnoreCase);
        if (population == null || population.Rows.Count == 0) return dict;

        var colNames = population.Columns.Cast<DataColumn>().Select(c => c.ColumnName).ToList();
        var idCol = FindColumn(colNames, AnimalIdCandidates);
        var nameCol = FindColumn(colNames, NameCandidates);
        var speciesCol = FindColumn(colNames, SpeciesCandidates);
        var breedCol = FindColumn(colNames, BreedCandidates);
        var locationCol = FindColumn(colNames, LocationCandidates);

        if (idCol == null) return dict;

        foreach (DataRow row in population.Rows)
        {
            var id = (row[idCol]?.ToString() ?? "").Trim();
            if (string.IsNullOrEmpty(id)) continue;
            var name = nameCol != null ? (row[nameCol]?.ToString() ?? "").Trim() : "";
            var species = speciesCol != null ? (row[speciesCol]?.ToString() ?? "").Trim() : "";
            var breed = breedCol != null ? (row[breedCol]?.ToString() ?? "").Trim() : "";
            var location = locationCol != null ? (row[locationCol]?.ToString() ?? "").Trim() : "";
            dict[id] = (name, species, breed, location);
        }
        return dict;
    }

    /// <summary>Filters treatments to rows whose Animal ID is in the population set; returns the filtered table.</summary>
    public static DataTable FilterToKnownAnimals(DataTable treatments, IReadOnlySet<string> populationAnimalIds)
    {
        if (treatments == null || populationAnimalIds == null || populationAnimalIds.Count == 0)
            return treatments?.Clone() ?? new DataTable();

        var colNames = treatments.Columns.Cast<DataColumn>().Select(c => c.ColumnName).ToList();
        var idCol = FindColumn(colNames, AnimalIdCandidates);
        if (idCol == null) return treatments.Clone();

        var result = treatments.Clone();
        foreach (DataRow row in treatments.Rows)
        {
            var id = (row[idCol]?.ToString() ?? "").Trim();
            if (populationAnimalIds.Contains(id))
                result.Rows.Add(row.ItemArray);
        }
        return result;
    }

    /// <summary>Column names in the treatments table that correspond to Name, Species, Breed, Location (for mismatch highlighting). Returns (TableColumnName, PopulationFieldKey).</summary>
    public static IReadOnlyList<(string ColumnName, string FieldKey)> GetMismatchColumns(DataTable table)
    {
        if (table == null) return Array.Empty<(string, string)>();
        var colNames = table.Columns.Cast<DataColumn>().Select(c => c.ColumnName).ToList();
        var list = new List<(string?, string)>();
        list.Add((FindColumn(colNames, NameCandidates), "Name"));
        list.Add((FindColumn(colNames, SpeciesCandidates), "Species"));
        list.Add((FindColumn(colNames, BreedCandidates), "Breed"));
        list.Add((FindColumn(colNames, LocationCandidates), "Location"));
        return list.Where(x => x.Item1 != null).Select(x => (x.Item1!, x.Item2)).ToList();
    }

    /// <summary>Returns the population value for the given field key (Name, Species, Breed, Location).</summary>
    public static string GetPopulationValue((string Name, string Species, string Breed, string Location) pop, string fieldKey)
    {
        return fieldKey.Equals("Name", StringComparison.OrdinalIgnoreCase) ? pop.Name
            : fieldKey.Equals("Species", StringComparison.OrdinalIgnoreCase) ? pop.Species
            : fieldKey.Equals("Breed", StringComparison.OrdinalIgnoreCase) ? pop.Breed
            : fieldKey.Equals("Location", StringComparison.OrdinalIgnoreCase) ? pop.Location
            : "";
    }

    /// <summary>Returns true if the treatment cell value does not match the population record for that field.</summary>
    public static bool IsMismatch(string animalId, string treatmentValue, string fieldKey,
        IReadOnlyDictionary<string, (string Name, string Species, string Breed, string Location)> populationLookup)
    {
        if (!populationLookup.TryGetValue(animalId, out var pop)) return false;
        var popValue = GetPopulationValue(pop, fieldKey);
        return !string.Equals((treatmentValue ?? "").Trim(), popValue.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Gets the Animal ID column name in the table, or null.</summary>
    public static string? GetAnimalIdColumnName(DataTable table)
    {
        if (table == null) return null;
        return FindColumn(table.Columns.Cast<DataColumn>().Select(c => c.ColumnName).ToList(), AnimalIdCandidates);
    }

    /// <summary>Gets the treatment/procedure column name in the table, or null.</summary>
    public static string? GetTreatmentColumnName(DataTable table)
    {
        if (table == null) return null;
        return FindColumn(table.Columns.Cast<DataColumn>().Select(c => c.ColumnName).ToList(), TreatmentCandidates);
    }

    /// <summary>Gets the treatment date column name in the table, or null.</summary>
    public static string? GetTreatmentDateColumnName(DataTable table)
    {
        if (table == null) return null;
        return FindColumn(table.Columns.Cast<DataColumn>().Select(c => c.ColumnName).ToList(), DateCandidates);
    }

    /// <summary>Adds a "Conditions" column immediately after the treatment-name column, filled with detected condition(s); blank if unmatched. Excludes Ignore.</summary>
    public static void AddTreatmentColumnAfterProduct(DataTable treatments, IReadOnlyDictionary<string, List<string>> treatmentToConditions)
    {
        if (treatments == null || treatmentToConditions == null) return;
        var productCol = GetTreatmentColumnName(treatments);
        if (productCol == null) return;

        if (treatments.Columns.Contains("Conditions"))
            treatments.Columns.Remove("Conditions");
        var newCol = treatments.Columns.Add("Conditions", typeof(string));
        var productIndex = treatments.Columns.IndexOf(productCol);
        newCol.SetOrdinal(Math.Min(productIndex + 1, treatments.Columns.Count - 1));

        foreach (DataRow row in treatments.Rows)
        {
            var productName = (row[productCol]?.ToString() ?? "").Trim();
            var conditions = TreatmentConditionMap.GetConditionsForTreatment(productName, treatmentToConditions);
            var displayConditions = conditions.Where(c => !string.Equals(c?.Trim(), "Ignore", StringComparison.OrdinalIgnoreCase)).ToList();
            row["Conditions"] = displayConditions.Count == 0 ? "" : string.Join(", ", displayConditions);
        }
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
}
