using System.Text.Json;
using AnimalTreatmentManager.Core;

namespace AnimalTreatmentManager.Tests;

/// <summary>
/// Coverage audit: every distinct product currently in the live database
/// (snapshotted via atmbackup) must return a non-empty condition list from
/// <see cref="TreatmentConditionMatcher"/> when looked up against
/// <c>data/treatment-conditions-export.json</c>.
///
/// "Non-empty" includes <c>["Ignore"]</c> — that's the explicit "we know about this
/// and it doesn't go on the schedule" sentinel that <c>ScheduleBuilder</c> drops.
///
/// An empty result means a new product the shelter started using has slipped in
/// without triage. To resolve: refresh
/// <c>tests/AnimalTreatmentManager.Tests/TestData/treatments-products-snapshot.txt</c>
/// from the latest atmbackup, then add the missing entry to
/// <c>data/treatment-conditions-export.json</c>.
/// </summary>
public class ProductCoverageAuditTests
{
    [Fact]
    public void EveryProductInSnapshot_ResolvesToANonEmptyConditionList()
    {
        var (config, products) = LoadFixtures();
        var unmapped = new List<string>();
        foreach (var product in products)
        {
            var conditions = TreatmentConditionMatcher.GetConditionsForTreatment(
                product, config.TreatmentToConditions);
            if (conditions.Count == 0)
                unmapped.Add(product);
        }

        Assert.True(
            unmapped.Count == 0,
            BuildUnmappedFailureMessage(unmapped, products.Count));
    }

    [Fact]
    public void EverySnapshotProduct_HasAtLeastOneTrackedConditionOrIsIgnored()
    {
        // Stricter consistency check: every condition returned must be either one of
        // the seven adoption-relevant ones or the explicit "Ignore" sentinel. Any
        // other value is a typo or stale config.
        var trackedOrIgnore = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Flea/Tick", "Heartworm", "Rabies", "Bordetella", "DAPP", "FVRCP", "Altered", "Ignore"
        };
        var (config, products) = LoadFixtures();
        var unknown = new List<string>();
        foreach (var product in products)
        {
            var conditions = TreatmentConditionMatcher.GetConditionsForTreatment(
                product, config.TreatmentToConditions);
            foreach (var c in conditions)
            {
                if (!trackedOrIgnore.Contains(c?.Trim() ?? ""))
                    unknown.Add($"{product} -> {c}");
            }
        }
        Assert.True(unknown.Count == 0,
            "These (product, condition) pairs reference an unknown condition. Either fix the typo or extend KnownConditions:\n  "
            + string.Join("\n  ", unknown));
    }

    private static (TreatmentConditionConfig Config, IReadOnlyList<string> Products) LoadFixtures()
    {
        var configPath = ResolveRepoFile("data/treatment-conditions-export.json");
        var snapshotPath = ResolveTestDataFile("treatments-products-snapshot.txt");

        var config = JsonSerializer.Deserialize<TreatmentConditionConfig>(
            File.ReadAllText(configPath),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new InvalidOperationException($"Failed to deserialize {configPath}");

        var products = File.ReadAllLines(snapshotPath)
            .Where(line => !string.IsNullOrWhiteSpace(line) && !line.TrimStart().StartsWith('#'))
            .Select(ParseSnapshotLine)
            .Where(name => !string.IsNullOrEmpty(name))
            .ToList();

        Assert.True(products.Count > 0, $"No products parsed from {snapshotPath}");
        return (config, products!);
    }

    /// <summary>Snapshot lines are "&lt;sources&gt;\t&lt;product-name&gt;" — return the product name.</summary>
    private static string? ParseSnapshotLine(string line)
    {
        var tab = line.IndexOf('\t');
        return tab < 0 ? line.Trim() : line[(tab + 1)..].Trim();
    }

    private static string ResolveTestDataFile(string fileName)
    {
        // First look beside the test binary (csproj copies TestData/* to output).
        var beside = Path.Combine(AppContext.BaseDirectory, "TestData", fileName);
        if (File.Exists(beside)) return beside;

        // Fallback: walk up to the repo root so the test still works when run from sources.
        var repoRoot = WalkUpForRepoRoot();
        var fromSources = Path.Combine(repoRoot, "tests", "AnimalTreatmentManager.Tests", "TestData", fileName);
        if (File.Exists(fromSources)) return fromSources;

        throw new FileNotFoundException($"Test data file not found: {fileName}", beside);
    }

    private static string ResolveRepoFile(string relativePath)
    {
        // First try beside the test binary (csproj copies it as a Linked file).
        var beside = Path.Combine(AppContext.BaseDirectory, Path.GetFileName(relativePath));
        if (File.Exists(beside)) return beside;

        var repoRoot = WalkUpForRepoRoot();
        var path = Path.Combine(repoRoot, relativePath);
        if (File.Exists(path)) return path;

        throw new FileNotFoundException($"Repo file not found: {relativePath}", path);
    }

    private static string WalkUpForRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "AnimalTreatmentManager.slnx")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new InvalidOperationException("Could not locate AnimalTreatmentManager.slnx walking up from " + AppContext.BaseDirectory);
    }

    private static string BuildUnmappedFailureMessage(List<string> unmapped, int total)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"{unmapped.Count} of {total} snapshot products returned an empty condition list.");
        sb.AppendLine("Each one needs to be added to data/treatment-conditions-export.json — either to a tracked");
        sb.AppendLine("condition (Flea/Tick, Heartworm, Rabies, Bordetella, DAPP, FVRCP, Altered) or to the");
        sb.AppendLine("[\"Ignore\"] sentinel for adoption-irrelevant treatments (antibiotics, analgesics, etc).");
        sb.AppendLine();
        foreach (var p in unmapped)
            sb.AppendLine($"  {p}");
        return sb.ToString();
    }
}
