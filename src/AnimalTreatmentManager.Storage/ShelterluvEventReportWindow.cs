namespace AnimalTreatmentManager.Storage;

/// <summary>
/// Chooses the custom report start date. When the store already has event rows, the window start is at least
/// <c>dateTo - overlapDays</c> so incremental pulls always re-cover recent days (otherwise <c>MAX(report_date)</c>
/// in late February can pin the scraper to February even when <paramref name="dateTo"/> is April).
/// </summary>
public static class ShelterluvEventReportWindow
{
    public static DateOnly ResolveStart(IShelterDataStore store, ShelterDataset dataset, DateOnly dateTo, int overlapDays)
    {
        var inc = store.GetIncrementalStartDate(dataset, dateTo, overlapDays);
        if (inc > dateTo)
            return dateTo.AddDays(-overlapDays);

        // No rows yet (or only pruned history): keep full retention-based incremental window.
        if (store.GetMaxReportDate(dataset) is null)
            return inc;

        var recent = dateTo.AddDays(-overlapDays);
        return inc > recent ? inc : recent;
    }
}
