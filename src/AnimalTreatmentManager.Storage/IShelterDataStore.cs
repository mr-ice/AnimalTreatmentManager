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

    /// <summary>Serializes all animal and report tables plus metadata to a single JSON file.</summary>
    void ExportBackup(string filePath, string? kind = null);

    /// <summary>Replaces all table contents from a file written by <see cref="ExportBackup"/>.</summary>
    void ImportBackup(string filePath);
}
