using System.Data;
using System.Reflection;
using ClosedXML.Excel;
using AnimalTreatmentManager.Services;

namespace AnimalTreatmentManager.IntegrationTests;

/// <summary>Creates Excel test data (animal-population + custom-report) from products-extracted style data and loads it to assert Schedule shows Flea/Tick.</summary>
public static class ExcelScheduleTestData
{
    /// <summary>Gets a directory path for TestData/schedule-test (inside the integration test project).</summary>
    public static string GetScheduleTestDataDirectory()
    {
        var assemblyDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location)
            ?? AppContext.BaseDirectory;
        // From bin/Debug/net10.0-windows go up to project dir (..\..\..)
        var projectDir = Path.GetFullPath(Path.Combine(assemblyDir, "..", "..", ".."));
        var testDataDir = Path.Combine(projectDir, "TestData", "schedule-test");
        Directory.CreateDirectory(testDataDir);
        return testDataDir;
    }

    /// <summary>Creates animal-population.xlsx and custom-report.xlsx in the given directory. Products include "Flea & tick treatment" with a date.</summary>
    public static void CreateScheduleTestExcelFiles(string directory)
    {
        var popPath = Path.Combine(directory, "animal-population.xlsx");
        using (var wb = new XLWorkbook())
        {
            var ws = wb.AddWorksheet("Sheet1");
            ws.Cell(1, 1).Value = "Animal ID";
            ws.Cell(1, 2).Value = "Name";
            ws.Cell(1, 3).Value = "Species";
            ws.Cell(2, 1).Value = "A1";
            ws.Cell(2, 2).Value = "TestAnimal";
            ws.Cell(2, 3).Value = "Dog";
            wb.SaveAs(popPath);
        }

        var reportPath = Path.Combine(directory, "custom-report.xlsx");
        using (var wb = new XLWorkbook())
        {
            var ws = wb.AddWorksheet("Sheet1");
            ws.Cell(1, 1).Value = "Animal ID";
            ws.Cell(1, 2).Value = "Product";
            ws.Cell(1, 3).Value = "Date Given";
            ws.Cell(2, 1).Value = "A1";
            ws.Cell(2, 2).Value = "Flea & tick treatment";
            ws.Cell(2, 3).Value = new DateTime(2024, 1, 15);
            wb.SaveAs(reportPath);
        }
    }

    /// <summary>Loads population and treatments from the schedule-test directory and builds schedule with the given mapping. Returns the schedule table.</summary>
    public static DataTable LoadAndBuildSchedule(string directory, IReadOnlyDictionary<string, List<string>> treatmentToConditions)
    {
        if (!DataSourceResolver.TryGetAnimalPopulationPaths(directory, out var popPaths) || popPaths.Count == 0)
            throw new InvalidOperationException("No animal-population*.xlsx in " + directory);
        if (!DataSourceResolver.TryGetTreatmentPaths(directory, out var reportPaths) || reportPaths.Count == 0)
            throw new InvalidOperationException("No treatment .xlsx files in " + directory);

        var population = AnimalPopulationLoader.LoadAndMerge(directory, popPaths);
        var treatmentsRaw = AnimalPopulationLoader.LoadAndMerge(directory, reportPaths);
        var populationIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (DataRow r in population.Rows)
        {
            var id = r["Animal ID"]?.ToString()?.Trim();
            if (!string.IsNullOrEmpty(id)) populationIds.Add(id);
        }
        var treatments = TreatmentsLoader.FilterToKnownAnimals(treatmentsRaw, populationIds);

        return ScheduleBuilder.BuildSchedule(
            population,
            treatments,
            treatmentToConditions,
            TreatmentConditionMap.KnownConditions.ToList());
    }
}
