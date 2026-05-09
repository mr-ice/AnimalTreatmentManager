using System.Text.Json;
using AnimalTreatmentManager.Storage;
using ClosedXML.Excel;

// Load config from .env
DotEnvLoader.LoadDefault();
var supabaseUrl = Environment.GetEnvironmentVariable("SUPABASE_URL") ?? "";
var apiKey = Environment.GetEnvironmentVariable("SUPABASE_PUBLISHABLE_DEFAULT_KEY") ?? "";

if (string.IsNullOrEmpty(supabaseUrl) || string.IsNullOrEmpty(apiKey))
{
    Console.WriteLine("Error: Missing SUPABASE_URL or SUPABASE_PUBLISHABLE_DEFAULT_KEY in .env");
    return 1;
}

// Prompt for save location
var outputPath = PromptForSaveLocation();
if (string.IsNullOrEmpty(outputPath))
{
    Console.WriteLine("Save cancelled.");
    return 1;
}

Console.WriteLine($"Querying animals needing alteration via REST API...");
var animalsNeedingAlteration = await QueryAnimalsNeedingAlterationAsync(supabaseUrl, apiKey);
Console.WriteLine($"Found {animalsNeedingAlteration.Count} animals needing alteration");

Console.WriteLine($"Generating report...");
GenerateExcelReport(animalsNeedingAlteration, outputPath);
Console.WriteLine($"Report saved to: {outputPath}");

// Open the folder
OpenFolder(Path.GetDirectoryName(outputPath) ?? Environment.CurrentDirectory);
return 0;

// ============================================================================
// Helpers
// ============================================================================

static string PromptForSaveLocation()
{
    var defaultFilename = $"{DateTime.Now:yyyy-MM-dd} Needs Altered.xlsx";
    var defaultPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), defaultFilename);
    var initialDir = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile).Replace("'", "''");

    try
    {
        var process = new System.Diagnostics.Process
        {
            StartInfo = new System.Diagnostics.ProcessStartInfo
            {
                FileName = "pwsh",
                Arguments = $"-NoProfile -Command \"[System.Reflection.Assembly]::LoadWithPartialName('System.windows.forms') | Out-Null; $d = New-Object System.Windows.Forms.SaveFileDialog; $d.Title = 'Save Needs Altered Report'; $d.Filter = 'Excel Files (*.xlsx)|*.xlsx|All Files (*.*)|*.*'; $d.FileName = '{defaultFilename}'; $d.InitialDirectory = '{initialDir}'; if ($d.ShowDialog() -eq 'OK') {{ $d.FileName }} else {{ 'CANCELLED' }}\"",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                CreateNoWindow = true
            }
        };

        process.Start();
        var output = process.StandardOutput.ReadToEnd().Trim();
        process.WaitForExit();

        return output == "CANCELLED" || string.IsNullOrEmpty(output) ? "" : output;
    }
    catch
    {
        // Fallback: use default path
        Console.WriteLine($"Using default location: {defaultPath}");
        return defaultPath;
    }
}

static async Task<List<AnimalRecord>> QueryAnimalsNeedingAlterationAsync(string supabaseUrl, string apiKey)
{
    var animals = new List<AnimalRecord>();

    using var httpClient = new HttpClient();
    httpClient.DefaultRequestHeaders.Add("Authorization", $"Bearer {apiKey}");
    httpClient.DefaultRequestHeaders.Add("apikey", apiKey);

    try
    {
        var url = $"{supabaseUrl.TrimEnd('/')}/rest/v1/animals?select=row_json&order=id.desc&limit=500";
        var response = await httpClient.GetAsync(url);

        if (!response.IsSuccessStatusCode)
        {
            Console.WriteLine($"Error: API returned {response.StatusCode}");
            return animals;
        }

        var content = await response.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(content);
        var items = doc.RootElement;

        if (items.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in items.EnumerateArray())
            {
                if (item.TryGetProperty("row_json", out var jsonProp) && jsonProp.ValueKind == JsonValueKind.String)
                {
                    var jsonStr = jsonProp.GetString();
                    if (string.IsNullOrEmpty(jsonStr))
                        continue;

                    try
                    {
                        using var animalDoc = JsonDocument.Parse(jsonStr);
                        var root = animalDoc.RootElement;

                        var alteredInCare = GetJsonString(root, "Altered In Care").ToLowerInvariant().Trim();
                        var alteredBeforeArrival = GetJsonString(root, "Altered Before Arrival").ToLowerInvariant().Trim();

                        // Animal is considered altered if either is "yes"
                        if (alteredInCare == "yes" || alteredBeforeArrival == "yes")
                            continue;

                        var record = new AnimalRecord
                        {
                            AnimalId = GetJsonString(root, "Animal ID"),
                            Name = GetJsonString(root, "Name"),
                            Sex = GetJsonString(root, "Sex"),
                            Species = GetJsonString(root, "Species"),
                            Color = GetJsonString(root, "Primary Color"),
                            Weight = GetJsonString(root, "Current Weight"),
                            Age = GetJsonString(root, "Age (Y/M/D)"),
                        };

                        if (!string.IsNullOrEmpty(record.AnimalId))
                            animals.Add(record);
                    }
                    catch (JsonException)
                    {
                        // Skip malformed JSON
                    }
                }
            }
        }
    }
    catch (HttpRequestException ex)
    {
        Console.WriteLine($"Error querying API: {ex.Message}");
    }

    return animals;
}

static string GetJsonString(JsonElement root, string propertyName)
{
    if (root.TryGetProperty(propertyName, out var element) && element.ValueKind == JsonValueKind.String)
        return element.GetString() ?? "";
    return "";
}

static void GenerateExcelReport(List<AnimalRecord> animals, string outputPath)
{
    var folder = Path.GetDirectoryName(outputPath);
    if (!string.IsNullOrEmpty(folder))
        Directory.CreateDirectory(folder);

    using var workbook = new XLWorkbook();
    var worksheet = workbook.Worksheets.Add("Needs Altered");

    // Headers
    var headers = new[] { "Animal ID", "Animal Name", "Sex", "Species", "Color", "Weight", "Age" };
    for (var i = 0; i < headers.Length; i++)
    {
        var cell = worksheet.Cell(1, i + 1);
        cell.Value = headers[i];
        cell.Style.Font.Bold = true;
    }

    // Freeze first row
    worksheet.SheetView.FreezeRows(1);

    // Data
    for (var i = 0; i < animals.Count; i++)
    {
        var animal = animals[i];
        var row = i + 2;
        worksheet.Cell(row, 1).Value = animal.AnimalId;
        worksheet.Cell(row, 2).Value = animal.Name;
        worksheet.Cell(row, 3).Value = animal.Sex;
        worksheet.Cell(row, 4).Value = animal.Species;
        worksheet.Cell(row, 5).Value = animal.Color;
        worksheet.Cell(row, 6).Value = animal.Weight;
        worksheet.Cell(row, 7).Value = animal.Age;
    }

    // Auto-fit columns
    worksheet.Columns().AdjustToContents();

    workbook.SaveAs(outputPath);
}

static void OpenFolder(string folderPath)
{
    try
    {
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
        {
            FileName = "explorer.exe",
            Arguments = folderPath,
            UseShellExecute = true
        });
    }
    catch
    {
        // If explorer fails, just continue silently
    }
}

// ============================================================================
// Data model
// ============================================================================

class AnimalRecord
{
    public string AnimalId { get; set; } = "";
    public string Name { get; set; } = "";
    public string Sex { get; set; } = "";
    public string Species { get; set; } = "";
    public string Color { get; set; } = "";
    public string Weight { get; set; } = "";
    public string Age { get; set; } = "";
}
