using AnimalTreatmentManager.Storage;

namespace AnimalTreatmentManager.DataLoader;

internal static class ExcelManualIngest
{
    /// <summary>
    /// Includes every <c>*.xlsx</c> in the same directory as any selected file (original app behavior: load the whole export folder).
    /// </summary>
    public static IReadOnlyList<string> ExpandToDirectoryWorkbooks(IReadOnlyList<string> selectedPaths)
    {
        if (selectedPaths.Count == 0)
            return Array.Empty<string>();

        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in selectedPaths)
        {
            var full = global::System.IO.Path.GetFullPath(p);
            set.Add(full);
            var dir = global::System.IO.Path.GetDirectoryName(full);
            if (string.IsNullOrEmpty(dir) || !global::System.IO.Directory.Exists(dir))
                continue;
            foreach (var x in global::System.IO.Directory.GetFiles(dir, "*.xlsx"))
                set.Add(global::System.IO.Path.GetFullPath(x));
        }

        return set.OrderBy(KindPriority).ThenBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static int KindPriority(string path)
    {
        return Classify(path) switch
        {
            ShelterDataset.Animals => 0,
            ShelterDataset.Procedures => 1,
            ShelterDataset.Treatments => 2,
            ShelterDataset.Vaccines => 3,
            _ => 99
        };
    }

    /// <summary>Classifies manual export files the same way as the main WPF app.</summary>
    public static ShelterDataset Classify(string path)
    {
        var name = (global::System.IO.Path.GetFileName(path) ?? path).ToLowerInvariant();
        if (name.Contains("vaccine", StringComparison.OrdinalIgnoreCase))
            return ShelterDataset.Vaccines;
        if (name.Contains("procedure", StringComparison.OrdinalIgnoreCase))
            return ShelterDataset.Procedures;
        if (ShelterDownloadResolver.MatchesKind(global::System.IO.Path.GetFileName(path), ShelterDataset.Animals))
            return ShelterDataset.Animals;
        return ShelterDataset.Treatments;
    }

    public static void IngestFiles(IShelterDataStore store, IReadOnlyList<string> paths)
    {
        var ordered = paths.OrderBy(KindPriority).ToList();
        foreach (var p in ordered)
        {
            var kind = Classify(p);
            switch (kind)
            {
                case ShelterDataset.Animals:
                    store.ReplaceAnimalsFromExcel(p);
                    break;
                case ShelterDataset.Procedures:
                    store.MergeReportFromExcel(ShelterDataset.Procedures, p);
                    break;
                case ShelterDataset.Treatments:
                    store.MergeReportFromExcel(ShelterDataset.Treatments, p);
                    break;
                case ShelterDataset.Vaccines:
                    store.MergeReportFromExcel(ShelterDataset.Vaccines, p);
                    break;
            }
        }
    }
}
