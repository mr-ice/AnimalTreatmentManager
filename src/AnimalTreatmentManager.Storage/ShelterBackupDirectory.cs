namespace AnimalTreatmentManager.Storage;

public static class ShelterBackupDirectory
{
    public static string DefaultRoot() =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AnimalTreatmentManager",
            "backups");

    /// <summary>Builds a new backup file path under <paramref name="root"/>.</summary>
    public static string NewBackupFilePath(string root, string kind)
    {
        Directory.CreateDirectory(root);
        var safeKind = new string(kind.Where(char.IsAsciiLetterOrDigit).Take(24).ToArray());
        if (safeKind.Length == 0) safeKind = "backup";
        var stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);
        return Path.Combine(root, $"backup-{stamp}-{safeKind}{ShelterBackupSerializer.FileExtension}");
    }

    public static IReadOnlyList<ShelterBackupListItem> ListBackups(string root)
    {
        if (!Directory.Exists(root))
            return Array.Empty<ShelterBackupListItem>();

        var pattern = "*" + ShelterBackupSerializer.FileExtension;
        return Directory.GetFiles(root, pattern, SearchOption.TopDirectoryOnly)
            .Select(p => new ShelterBackupListItem(p, File.GetLastWriteTimeUtc(p)))
            .OrderByDescending(x => x.LastWriteUtc)
            .ToList();
    }
}

public sealed record ShelterBackupListItem(string FilePath, DateTime LastWriteUtc);
