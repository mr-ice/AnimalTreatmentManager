namespace AnimalTreatmentManager.Storage;

/// <summary>Picks the newest downloaded .xlsx that matches naming conventions for each dataset.</summary>
public static class ShelterDownloadResolver
{
    public static string? FindNewestMatching(string directory, ShelterDataset kind)
    {
        if (!Directory.Exists(directory))
            return null;
        return Directory.GetFiles(directory, "*.xlsx", SearchOption.TopDirectoryOnly)
            .Where(path => MatchesKind(Path.GetFileName(path), kind))
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .FirstOrDefault();
    }

    public static bool MatchesKind(string fileName, ShelterDataset kind)
    {
        var n = fileName.ToLowerInvariant();
        return kind switch
        {
            ShelterDataset.Animals => n.StartsWith("animals", StringComparison.OrdinalIgnoreCase)
                                      || n.Contains("animal-population", StringComparison.OrdinalIgnoreCase),
            ShelterDataset.Procedures => n.Contains("procedure", StringComparison.OrdinalIgnoreCase),
            ShelterDataset.Vaccines => n.Contains("vaccine", StringComparison.OrdinalIgnoreCase),
            ShelterDataset.Treatments => n.Contains("vaccine", StringComparison.OrdinalIgnoreCase) == false
                                        && n.Contains("procedure", StringComparison.OrdinalIgnoreCase) == false
                                        && (n.StartsWith("treatments", StringComparison.OrdinalIgnoreCase)
                                            || n.Contains("treatment", StringComparison.OrdinalIgnoreCase)),
            _ => false
        };
    }
}
