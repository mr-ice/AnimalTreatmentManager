using System.Data;
using AnimalTreatmentManager.Core;
using AnimalTreatmentManager.Services;

namespace AnimalTreatmentManager.IntegrationTests;

/// <summary>Tests that Schedule shows Flea/Tick when treatments have Flea/Tick-mapped products and valid dates.</summary>
public class ScheduleFleaTickTests
{
    [Fact]
    public void BuildSchedule_WithFleaTickTreatmentAndDate_ShowsFleaTickColumn()
    {
        var population = new DataTable();
        population.Columns.Add("Animal ID", typeof(string));
        population.Columns.Add("Name", typeof(string));
        population.Rows.Add("A1", "TestAnimal");

        var treatments = new DataTable();
        treatments.Columns.Add("Animal ID", typeof(string));
        treatments.Columns.Add("Product", typeof(string));
        treatments.Columns.Add("Date Given", typeof(string));
        treatments.Rows.Add("A1", "Flea & tick treatment", "2024-01-15");

        var treatmentToConditions = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["Flea & tick treatment"] = new List<string> { "Flea/Tick" }
        };
        var conditionOrder = TreatmentConditionMap.KnownConditions.ToList();

        var schedule = ScheduleBuilder.BuildSchedule(population, treatments, treatmentToConditions, conditionOrder);

        Assert.NotNull(schedule);
        Assert.Equal(1, schedule.Rows.Count);
        var scheduleCol = ScheduleBuilder.ToScheduleColumnName("Flea/Tick");
        Assert.True(schedule.Columns.Contains(scheduleCol), "Schedule must have binding-safe column so WPF DataGrid can display it");
        var fleaTickVal = schedule.Rows[0][scheduleCol]?.ToString();
        Assert.Equal("2024-01-15", fleaTickVal);
    }

    [Fact]
    public void BuildSchedule_WithExcelSerialDate_ParsesAndShowsFleaTick()
    {
        var population = new DataTable();
        population.Columns.Add("Animal ID", typeof(string));
        population.Columns.Add("Name", typeof(string));
        population.Rows.Add("A1", "TestAnimal");

        // Excel stores dates as serial numbers. 45310 = 2024-01-19 (OLE automation date).
        const double excelSerial = 45310;
        var treatments = new DataTable();
        treatments.Columns.Add("Animal ID", typeof(string));
        treatments.Columns.Add("Product", typeof(string));
        treatments.Columns.Add("Date Given", typeof(string));
        treatments.Rows.Add("A1", "Flea & tick treatment", excelSerial.ToString());

        var treatmentToConditions = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["Flea & tick treatment"] = new List<string> { "Flea/Tick" }
        };
        var conditionOrder = TreatmentConditionMap.KnownConditions.ToList();

        var schedule = ScheduleBuilder.BuildSchedule(population, treatments, treatmentToConditions, conditionOrder);

        Assert.Equal(1, schedule.Rows.Count);
        var scheduleCol = ScheduleBuilder.ToScheduleColumnName("Flea/Tick");
        var fleaTickVal = schedule.Rows[0][scheduleCol]?.ToString();
        Assert.Equal("2024-01-19", fleaTickVal);
    }

    [Fact]
    public void Mapping_FleaAndTickProduct_ReturnsFleaTickFromMatcher()
    {
        var treatmentToConditions = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["Flea & tick treatment"] = new List<string> { "Flea/Tick" },
            ["*Flea*tick*"] = new List<string> { "Flea/Tick" }
        };
        var conditions = TreatmentConditionMatcher.GetConditionsForTreatment("Flea & tick treatment", treatmentToConditions);
        Assert.NotEmpty(conditions);
        Assert.Contains("Flea/Tick", conditions);
    }

    [Fact]
    public void CreateExcel_LoadAndBuildSchedule_ShowsFleaTickDate()
    {
        var testDataDir = ExcelScheduleTestData.GetScheduleTestDataDirectory();
        ExcelScheduleTestData.CreateScheduleTestExcelFiles(testDataDir);

        var treatmentToConditions = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["Flea & tick treatment"] = new List<string> { "Flea/Tick" }
        };

        var schedule = ExcelScheduleTestData.LoadAndBuildSchedule(testDataDir, treatmentToConditions);

        Assert.NotNull(schedule);
        Assert.True(schedule.Rows.Count >= 1, "Schedule should have at least one row");
        var scheduleCol = ScheduleBuilder.ToScheduleColumnName("Flea/Tick");
        Assert.True(schedule.Columns.Contains(scheduleCol), "Schedule must have binding-safe column for Flea/Tick so Schedule tab shows dates");
        var fleaTickVal = schedule.Rows[0][scheduleCol]?.ToString();
        Assert.NotNull(fleaTickVal);
        Assert.Equal("2024-01-15", fleaTickVal);
    }

    [Fact]
    public void Schedule_UsesBindingSafeColumnNames_SoFleaTickVisibleInWpfGrid()
    {
        Assert.Equal("Flea-Tick", ScheduleBuilder.ToScheduleColumnName("Flea/Tick"));
        var order = TreatmentConditionMap.KnownConditions.ToList();
        Assert.Equal("Flea/Tick", ScheduleBuilder.ToConditionName("Flea-Tick", order));
        Assert.Null(ScheduleBuilder.ToConditionName("Animal ID", order));
    }

    [Fact]
    public void ScheduleColor_GreenYellowRed_PerSpec()
    {
        const int heartwormWeeks = 4;
        const int fleaTickWeeks = 12;
        Assert.Equal(ScheduleColorCategory.OnTrack, ScheduleBuilder.GetScheduleColorCategory(0, heartwormWeeks));
        Assert.Equal(ScheduleColorCategory.OnTrack, ScheduleBuilder.GetScheduleColorCategory(2, heartwormWeeks));
        Assert.Equal(ScheduleColorCategory.NearDue, ScheduleBuilder.GetScheduleColorCategory(3, heartwormWeeks));
        Assert.Equal(ScheduleColorCategory.NearDue, ScheduleBuilder.GetScheduleColorCategory(4, heartwormWeeks));
        Assert.Equal(ScheduleColorCategory.PastDue, ScheduleBuilder.GetScheduleColorCategory(5, heartwormWeeks));
        Assert.Equal(ScheduleColorCategory.OnTrack, ScheduleBuilder.GetScheduleColorCategory(10, fleaTickWeeks));
        Assert.Equal(ScheduleColorCategory.NearDue, ScheduleBuilder.GetScheduleColorCategory(11, fleaTickWeeks));
        Assert.Equal(ScheduleColorCategory.NearDue, ScheduleBuilder.GetScheduleColorCategory(12, fleaTickWeeks));
        Assert.Equal(ScheduleColorCategory.PastDue, ScheduleBuilder.GetScheduleColorCategory(13, fleaTickWeeks));
    }
}
