using System.IO;
using System.IO.Compression;

namespace AnimalTreatmentManager.Services;

/// <summary>Resolves a data source path (folder, .zip, or file) to full paths of relevant .xlsx files.</summary>
public static class DataSourceResolver
{
    private const string AnimalPopulationPattern = "animal-population";

    /// <summary>Gets paths of all non-animal-population .xlsx files from the given source path.</summary>
    public static bool TryGetTreatmentPaths(string sourcePath, out IReadOnlyList<string> paths) =>
        TryGetXlsxPaths(sourcePath, AnimalPopulationPattern, includeAnimalPopulation: false, out paths);

    /// <summary>Gets paths of all animal-population*.xlsx from the given source path.</summary>
    /// <param name="sourcePath">Path to a directory, a .zip file, or a single file (directory of file is used).</param>
    /// <param name="paths">Full paths of matching .xlsx files (or entry names for zip).</param>
    /// <returns>True if source exists and is valid.</returns>
    public static bool TryGetAnimalPopulationPaths(string sourcePath, out IReadOnlyList<string> paths) =>
        TryGetXlsxPaths(sourcePath, AnimalPopulationPattern, includeAnimalPopulation: true, out paths);

    private static bool TryGetXlsxPaths(string sourcePath, string animalPopulationPrefix, bool includeAnimalPopulation, out IReadOnlyList<string> paths)
    {
        paths = Array.Empty<string>();
        if (string.IsNullOrWhiteSpace(sourcePath))
            return false;

        sourcePath = sourcePath.Trim();
        if (!Path.Exists(sourcePath))
            return false;

        if (Directory.Exists(sourcePath))
        {
            paths = Directory
                .GetFiles(sourcePath, "*.xlsx", SearchOption.TopDirectoryOnly)
                .Where(p => IsIncludedXlsx(Path.GetFileName(p), animalPopulationPrefix, includeAnimalPopulation))
                .ToArray();
            return true;
        }

        if (File.Exists(sourcePath))
        {
            var ext = Path.GetExtension(sourcePath);
            if (string.Equals(ext, ".zip", StringComparison.OrdinalIgnoreCase))
            {
                var list = new List<string>();
                try
                {
                    using var zip = ZipFile.OpenRead(sourcePath);
                    foreach (var entry in zip.Entries)
                    {
                        if (entry.FullName.Contains('\\') || entry.FullName.Contains('/'))
                            continue;
                        var name = Path.GetFileName(entry.Name);
                        if (IsIncludedXlsx(name, animalPopulationPrefix, includeAnimalPopulation))
                            list.Add(entry.FullName);
                    }
                    paths = list;
                }
                catch
                {
                    return false;
                }
                return true;
            }

            var dir = Path.GetDirectoryName(sourcePath);
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
                return false;
            // For a single file selection, always resolve from the containing directory
            // so load behavior matches selecting that directory directly.
            paths = Directory
                .GetFiles(dir, "*.xlsx", SearchOption.TopDirectoryOnly)
                .Where(p => IsIncludedXlsx(Path.GetFileName(p), animalPopulationPrefix, includeAnimalPopulation))
                .ToArray();
            return true;
        }

        return false;
    }

    private static bool IsIncludedXlsx(string? fileName, string animalPopulationPrefix, bool includeAnimalPopulation)
    {
        if (string.IsNullOrWhiteSpace(fileName))
            return false;
        if (!string.Equals(Path.GetExtension(fileName), ".xlsx", StringComparison.OrdinalIgnoreCase))
            return false;
        var isAnimalPopulation = fileName.StartsWith(animalPopulationPrefix, StringComparison.OrdinalIgnoreCase);
        return includeAnimalPopulation ? isAnimalPopulation : !isAnimalPopulation;
    }
}
