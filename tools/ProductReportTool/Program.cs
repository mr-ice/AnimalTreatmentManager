using System.Data;
using AnimalTreatmentManager.Services;

// Report conditions = app KnownConditions + "Ignore" (so Ignore doesn't count as uncategorized).
var ReportConditions = TreatmentConditionMap.KnownConditions.Concat(new[] { "Ignore" }).ToList();

var argsList = args?.ToList() ?? new List<string>();
var applyMappingsPath = argsList.FirstOrDefault(a => a.StartsWith("--apply-mappings=", StringComparison.OrdinalIgnoreCase));
if (applyMappingsPath != null)
{
    argsList.Remove(applyMappingsPath);
    var path = applyMappingsPath.Substring("--apply-mappings=".Length).Trim();
    ApplyMappings(path);
    return 0;
}

if (argsList.Count == 0)
{
    Console.WriteLine("Usage:");
    Console.WriteLine("  ProductReportTool <dataSourcePath> [productsOutputPath]");
    Console.WriteLine("    dataSourcePath: folder, .zip file, or .xlsx file (same as app Load).");
    Console.WriteLine("    productsOutputPath: optional; default is products-extracted.txt in current directory.");
    Console.WriteLine("  ProductReportTool --apply-mappings=<file>");
    Console.WriteLine("    file: each line = ProductString\\tCondition1[,Condition2...] (tab-separated). Adds to treatment-conditions.json in AppData.");
    return 1;
}

var sourcePath = argsList[0].Trim();
var productsOutPath = argsList.Count > 1 ? argsList[1].Trim() : Path.Combine(Environment.CurrentDirectory, "products-extracted.txt");

if (!DataSourceResolver.TryGetTreatmentPaths(sourcePath, out var reportPaths) || reportPaths.Count == 0)
{
    Console.WriteLine("No treatment .xlsx files found at: " + sourcePath);
    return 1;
}

var allProducts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
var streams = AnimalPopulationLoader.OpenStreams(sourcePath, reportPaths).ToList();
for (var i = 0; i < streams.Count; i++)
{
    using var stream = streams[i];
    var table = AnimalPopulationLoader.ReadSheetToTable(stream);
    var productCol = TreatmentsLoader.GetTreatmentColumnName(table);
    if (productCol == null)
    {
        Console.WriteLine("Warning: No Product/Treatment column in " + (i < reportPaths.Count ? reportPaths[i] : "file"));
        continue;
    }
    foreach (DataRow row in table.Rows)
    {
        var v = (row[productCol]?.ToString() ?? "").Trim();
        if (!string.IsNullOrEmpty(v))
            allProducts.Add(v);
    }
}

Directory.CreateDirectory(Path.GetDirectoryName(productsOutPath) ?? ".");
File.WriteAllLines(productsOutPath, allProducts.OrderBy(s => s, StringComparer.OrdinalIgnoreCase));
Console.WriteLine("Extracted " + allProducts.Count + " unique product strings to " + productsOutPath);

var mappings = TreatmentConditionMap.LoadMappings();
var countByCondition = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
foreach (var c in ReportConditions)
    countByCondition[c] = 0;
var uncategorized = new List<string>();

foreach (var product in allProducts)
{
    var conditions = TreatmentConditionMap.GetConditionsForTreatment(product, mappings);
    if (conditions.Count == 0)
    {
        uncategorized.Add(product);
        continue;
    }
    foreach (var c in conditions)
    {
        var key = (c ?? "").Trim();
        if (string.IsNullOrEmpty(key)) continue;
        if (countByCondition.TryGetValue(key, out var n))
            countByCondition[key] = n + 1;
        else
            countByCondition[key] = 1;
    }
}

Console.WriteLine();
Console.WriteLine("Condition counts (including Ignore):");
foreach (var c in ReportConditions)
    Console.WriteLine("  " + c + ": " + countByCondition.GetValueOrDefault(c, 0));
Console.WriteLine();
Console.WriteLine("Uncategorized (" + uncategorized.Count + "):");
foreach (var u in uncategorized.OrderBy(s => s, StringComparer.OrdinalIgnoreCase))
    Console.WriteLine("  " + u);

var uncategorizedPath = Path.Combine(Path.GetDirectoryName(productsOutPath) ?? ".", "uncategorized.txt");
File.WriteAllLines(uncategorizedPath, uncategorized.OrderBy(s => s, StringComparer.OrdinalIgnoreCase));
Console.WriteLine();
Console.WriteLine("Uncategorized list written to: " + uncategorizedPath);
return 0;

static void ApplyMappings(string mappingFilePath)
{
    if (!File.Exists(mappingFilePath))
    {
        Console.WriteLine("File not found: " + mappingFilePath);
        return;
    }
    var lines = File.ReadAllLines(mappingFilePath);
    var toAdd = new List<(string Product, List<string> Conditions)>();
    foreach (var line in lines)
    {
        var s = line.Trim();
        if (string.IsNullOrEmpty(s) || s.StartsWith("#")) continue;
        var tab = s.IndexOf('\t');
        if (tab < 0) continue;
        var product = s.Substring(0, tab).Trim();
        var condStr = s.Substring(tab + 1).Trim();
        if (string.IsNullOrEmpty(product) || string.IsNullOrEmpty(condStr)) continue;
        var conditions = condStr.Split(',').Select(c => c.Trim()).Where(c => c.Length > 0).ToList();
        if (conditions.Count == 0) continue;
        toAdd.Add((product, conditions));
    }
    if (toAdd.Count == 0)
    {
        Console.WriteLine("No valid lines (format: ProductString\\tCondition1[,Condition2...])");
        return;
    }
    var mappings = TreatmentConditionMap.LoadMappings();
    var dict = mappings.ToDictionary(kv => kv.Key, kv => kv.Value.ToList(), StringComparer.OrdinalIgnoreCase);
    foreach (var (product, conditions) in toAdd)
    {
        dict[product] = conditions;
        Console.WriteLine("Added: \"" + product + "\" -> [" + string.Join(", ", conditions) + "]");
    }
    TreatmentConditionMap.SaveMappings(dict);
    Console.WriteLine("Saved " + toAdd.Count + " mappings to treatment-conditions.json (AppData).");
}
