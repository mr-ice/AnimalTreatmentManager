using System.Text.RegularExpressions;

namespace AnimalTreatmentManager.Core;

/// <summary>Pure matching logic: product name to condition groups. Patterns with * use regex (.*); others use normalized substring.</summary>
public static class TreatmentConditionMatcher
{
    private static readonly TimeSpan RegexMatchTimeout = TimeSpan.FromMilliseconds(100);

    /// <summary>Strips leading/trailing * and trims; used for substring matching when pattern has no *.</summary>
    public static string NormalizePatternForSubstring(string pattern)
    {
        if (string.IsNullOrEmpty(pattern)) return "";
        return pattern.Trim().Trim('*').Trim();
    }

    /// <summary>Converts a pattern with * to a regex: * becomes .* (other chars escaped). Returns null if pattern is empty or invalid.</summary>
    public static string? PatternWithAsterisksToRegex(string pattern)
    {
        if (string.IsNullOrEmpty(pattern)) return null;
        var escaped = Regex.Escape(pattern);
        var regex = escaped.Replace("\\*", ".*", StringComparison.Ordinal);
        return regex.Length > 0 ? regex : null;
    }

    /// <summary>Normalizes product name for matching: remove ® ™; normalize ampersand variants and " and " to " & "; collapse spaces.</summary>
    public static string NormalizeProductNameForMatching(string productName)
    {
        if (string.IsNullOrEmpty(productName)) return "";
        var s = productName.Trim();
        s = s.Replace("\u00AE", "")   // ®
             .Replace("\u2122", "")   // ™
             .Replace("\u2120", "")   // ℠
             .Replace("\u00A9", "")   // ©
             .Replace(" and ", " & ")
             .Replace('\uFF06', '&')  // fullwidth ampersand ＆
             .Replace("\u2014", "-")  // em dash
             .Replace("\u2013", "-"); // en dash
        while (s.Contains("  ")) s = s.Replace("  ", " ");
        return s.Trim();
    }

    /// <summary>Gets conditions for a product name. Exact match first, then normalized exact match (so "Flea ＆ tick" matches config "Flea & tick"), then unanchored substring. Longer patterns tried first. Case-insensitive.</summary>
    public static IReadOnlyList<string> GetConditionsForTreatment(string productName, IReadOnlyDictionary<string, List<string>> mappings)
    {
        if (mappings == null || mappings.Count == 0) return Array.Empty<string>();
        var key = (productName ?? "").Trim();
        if (string.IsNullOrEmpty(key)) return Array.Empty<string>();

        if (mappings.TryGetValue(key, out var list)) return list;

        var normalizedProduct = NormalizeProductNameForMatching(key);
        foreach (var k in mappings.Keys)
        {
            if (NormalizeProductNameForMatching(k).Equals(normalizedProduct, StringComparison.OrdinalIgnoreCase))
            {
                if (mappings.TryGetValue(k, out list)) return list;
            }
        }

        var orderedKeys = mappings.Keys
            .Select(k =>
            {
                var normalizedForSubstring = NormalizeProductNameForMatching(NormalizePatternForSubstring(k));
                var normalizedWithAsterisks = NormalizeProductNameForMatching(k);
                return (Key: k, NormalizedSubstring: normalizedForSubstring, NormalizedWithAsterisks: normalizedWithAsterisks, HasAsterisk: k.IndexOf('*') >= 0);
            })
            .Where(x => (x.HasAsterisk && x.NormalizedWithAsterisks.Length > 0) || x.NormalizedSubstring.Length > 0)
            .OrderByDescending(x => x.NormalizedSubstring.Length)
            .ToList();

        foreach (var (patternKey, normalizedSubstring, normalizedWithAsterisks, hasAsterisk) in orderedKeys)
        {
            bool matched;
            if (hasAsterisk)
            {
                var regexPattern = PatternWithAsterisksToRegex(normalizedWithAsterisks);
                if (regexPattern == null) continue;
                try
                {
                    matched = Regex.IsMatch(normalizedProduct, regexPattern, RegexOptions.IgnoreCase, RegexMatchTimeout);
                }
                catch (RegexMatchTimeoutException)
                {
                    continue;
                }
            }
            else
            {
                matched = normalizedProduct.Contains(normalizedSubstring, StringComparison.OrdinalIgnoreCase);
            }

            if (matched && mappings.TryGetValue(patternKey, out list))
                return list;
        }
        return Array.Empty<string>();
    }
}
