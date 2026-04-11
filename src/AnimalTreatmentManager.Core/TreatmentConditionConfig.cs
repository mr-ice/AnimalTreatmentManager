namespace AnimalTreatmentManager.Core;

/// <summary>User-editable mapping of treatment names to the conditions they treat. Stored in AppData or PostgreSQL.</summary>
public sealed class TreatmentConditionConfig
{
    /// <summary>Maps treatment name (trimmed, case-insensitive key) to list of condition names, e.g. "Flea/Tick", "Heartworm".</summary>
    public Dictionary<string, List<string>> TreatmentToConditions { get; set; } = new();

    /// <summary>Maps condition name to weeks until next treatment is due (e.g. "Flea/Tick" -> 12).</summary>
    public Dictionary<string, int> ConditionWeeksUntilNext { get; set; } = new();
}
