using System.Data;

namespace AnimalTreatmentManager.Storage;

public interface IShelterDataStore : IDisposable
{
    void EnsureSchema();

    void ReplaceAnimalsFromShelterluvApi(string apiKey, string? animalUrlPrefix = null);

    int PruneOlderThan(ShelterDataset dataset, DateOnly endDate);

    DateOnly? GetMaxReportDate(ShelterDataset dataset);

    /// <summary>Start date for the next pull: max stored event date, or a full retention window back from <paramref name="endDate"/> if empty.</summary>
    DateOnly GetSuggestedStartDate(ShelterDataset dataset, DateOnly endDate);

    /// <summary>Start date with overlap days before <see cref="GetSuggestedStartDate"/> (clamped to retention window).</summary>
    DateOnly GetIncrementalStartDate(ShelterDataset dataset, DateOnly endDate, int overlapDays);

    void ReplaceAnimalsFromExcel(string xlsxPath);

    (int Inserted, int SkippedNoDate) MergeReportFromExcel(ShelterDataset dataset, string xlsxPath);

    DataTable LoadRowJsonTable(ShelterDataset dataset);

    DateTime? GetLatestImportedAtUtc(ShelterDataset dataset);

    string? GetAppMetadata(string key);

    void SetAppMetadata(string key, string value);

    /// <summary>Returns all treatment→conditions mappings from the <c>treatment_conditions</c> table.</summary>
    Dictionary<string, List<string>> LoadTreatmentConditions();

    /// <summary>Returns all condition→weeks mappings from the <c>condition_schedule</c> table.</summary>
    Dictionary<string, int> LoadConditionScheduleWeeks();

    /// <summary>
    /// Replaces the full <c>treatment_conditions</c> table with the supplied map (transactional delete + re-insert).
    /// </summary>
    void SaveTreatmentConditions(Dictionary<string, List<string>> conditions);

    /// <summary>
    /// Replaces the full <c>condition_schedule</c> table with the supplied map (transactional delete + re-insert).
    /// </summary>
    void SaveConditionScheduleWeeks(Dictionary<string, int> weeks);

    /// <summary>
    /// Seeds <c>treatment_conditions</c> and <c>condition_schedule</c> from the supplied defaults
    /// if both tables are currently empty.  No-op if either table already has rows.
    /// </summary>
    void SeedTreatmentConditionsIfEmpty(Dictionary<string, List<string>> conditions, Dictionary<string, int> weeks);

    /// <summary>Serializes all animal and report tables plus metadata to a single JSON file.</summary>
    void ExportBackup(string filePath, string? kind = null);

    /// <summary>Replaces all table contents from a file written by <see cref="ExportBackup"/>.</summary>
    void ImportBackup(string filePath);
}
