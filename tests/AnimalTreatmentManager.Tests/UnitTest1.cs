using AnimalTreatmentManager.Core;

namespace AnimalTreatmentManager.Tests;

public class AnimalTreatmentCoreTests
{
    [Fact]
    public void GetPlaceholderAnimalCount_ReturnsZero()
    {
        var count = AnimalTreatmentCore.GetPlaceholderAnimalCount();
        Assert.Equal(0, count);
    }
}

public class TreatmentConditionMatcherTests
{
    [Fact]
    public void GetConditionsForTreatment_ExactMatch_ReturnsConditions()
    {
        var map = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["Simparica Trio"] = new List<string> { "Flea/Tick", "Heartworm" }
        };
        var result = TreatmentConditionMatcher.GetConditionsForTreatment("Simparica Trio", map);
        Assert.Equal(2, result.Count);
        Assert.Contains("Flea/Tick", result);
        Assert.Contains("Heartworm", result);
    }

    [Fact]
    public void GetConditionsForTreatment_UnanchoredSubstringMatch_ReturnsConditions()
    {
        var map = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["Advantage Multi"] = new List<string> { "Flea/Tick", "Heartworm" }
        };
        var productName = "Advantage Multi for cats 9.1-18 lbs (Advantage Multi for cats 9.1-18 lbs (10% Imidacloprid topical)";
        var result = TreatmentConditionMatcher.GetConditionsForTreatment(productName, map);
        Assert.Equal(2, result.Count);
        Assert.Contains("Flea/Tick", result);
        Assert.Contains("Heartworm", result);
    }

    [Fact]
    public void GetConditionsForTreatment_PatternWithAsterisks_MatchesViaRegex()
    {
        var map = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["*Advantage Multi*"] = new List<string> { "Flea/Tick", "Heartworm" }
        };
        var productName = "Advantage Multi for cats 9.1-18 lbs (10% Imidacloprid topical)";
        var result = TreatmentConditionMatcher.GetConditionsForTreatment(productName, map);
        Assert.Equal(2, result.Count);
    }

    [Fact]
    public void GetConditionsForTreatment_PatternWithAsterisksInMiddle_MatchesFleaAnythingTick()
    {
        var map = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["*Flea*tick*"] = new List<string> { "Flea/Tick" }
        };
        Assert.Single(TreatmentConditionMatcher.GetConditionsForTreatment("Flea & tick treatment", map));
        Assert.Single(TreatmentConditionMatcher.GetConditionsForTreatment("Flea and tick prevention", map));
        Assert.Single(TreatmentConditionMatcher.GetConditionsForTreatment("Some Flea stuff and tick product", map));
        Assert.Empty(TreatmentConditionMatcher.GetConditionsForTreatment("Flea only", map));
        Assert.Empty(TreatmentConditionMatcher.GetConditionsForTreatment("tick only", map));
    }

    [Fact]
    public void PatternWithAsterisksToRegex_ConvertsAsterisksToDotStar()
    {
        var r = TreatmentConditionMatcher.PatternWithAsterisksToRegex("*Flea*tick*");
        Assert.NotNull(r);
        Assert.Contains(".*", r);
        Assert.Contains("Flea", r);
        Assert.Contains("tick", r);
    }

    [Fact]
    public void GetConditionsForTreatment_NoMatch_ReturnsEmpty()
    {
        var map = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["Advantage Multi"] = new List<string> { "Flea/Tick", "Heartworm" }
        };
        var result = TreatmentConditionMatcher.GetConditionsForTreatment("Bath", map);
        Assert.Empty(result);
    }

    [Fact]
    public void GetConditionsForTreatment_LongerPatternWins()
    {
        var map = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["Advantage"] = new List<string> { "Flea/Tick" },
            ["Advantage Multi"] = new List<string> { "Flea/Tick", "Heartworm" }
        };
        var result = TreatmentConditionMatcher.GetConditionsForTreatment("Advantage Multi for cats 9.1-18 lbs", map);
        Assert.Equal(2, result.Count);
        Assert.Contains("Heartworm", result);
    }

    [Fact]
    public void NormalizePatternForSubstring_StripsAsterisksAndTrims()
    {
        Assert.Equal("Advantage Multi", TreatmentConditionMatcher.NormalizePatternForSubstring("*Advantage Multi*"));
        Assert.Equal("Advantage Multi", TreatmentConditionMatcher.NormalizePatternForSubstring("Advantage Multi"));
        Assert.Equal("Pyrantel", TreatmentConditionMatcher.NormalizePatternForSubstring("  *Pyrantel*  "));
    }

    [Fact]
    public void GetConditionsForTreatment_ProductNameWithRegisteredTrademark_MatchesPattern()
    {
        var map = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["Advantage Multi"] = new List<string> { "Flea/Tick", "Heartworm" }
        };
        var productName = "Advantage\u00AE Multi for cats 9.1-18 lbs";
        var result = TreatmentConditionMatcher.GetConditionsForTreatment(productName, map);
        Assert.Equal(2, result.Count);
        Assert.Contains("Flea/Tick", result);
        Assert.Contains("Heartworm", result);
    }

    [Fact]
    public void GetConditionsForTreatment_FleaAndTickTreatment_ExactAndNormalizedMatch()
    {
        var map = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["Flea & tick treatment"] = new List<string> { "Flea/Tick" }
        };
        Assert.Single(TreatmentConditionMatcher.GetConditionsForTreatment("Flea & tick treatment", map));
        Assert.Contains("Flea/Tick", TreatmentConditionMatcher.GetConditionsForTreatment("Flea & tick treatment", map));
        var fullwidthAmp = "Flea \uFF06 tick treatment";
        var result = TreatmentConditionMatcher.GetConditionsForTreatment(fullwidthAmp, map);
        Assert.Single(result);
        Assert.Contains("Flea/Tick", result);
    }
}
