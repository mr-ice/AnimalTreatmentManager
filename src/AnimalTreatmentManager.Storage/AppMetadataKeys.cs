namespace AnimalTreatmentManager.Storage;

public static class AppMetadataKeys
{
    public const string LastShelterluvSyncEndDate = "last_shelterluv_sync_end_date";
    public const string LastShelterluvSyncUtc = "last_shelterluv_sync_utc";

    /// <summary>yyyy-MM-dd for the current animals snapshot (Excel or API import).</summary>
    public const string LastAnimalsReportDate = "last_animals_report_date";
}
