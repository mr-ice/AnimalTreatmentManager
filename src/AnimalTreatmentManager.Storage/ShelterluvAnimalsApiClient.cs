using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AnimalTreatmentManager.Storage;

/// <summary>Fetches publishable animals from Shelterluv HTTP API (replaces roster xlsx when writing to the store).</summary>
public static class ShelterluvAnimalsApiClient
{
    private const string AnimalsPath = "/api/v1/animals";
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString
    };

    /// <summary>Default page size for animals list.</summary>
    public const int DefaultPageSize = 100;

    /// <param name="animalUrlPrefix">e.g. <c>TXHH-A</c> — with API <c>ID</c> becomes <c>TXHH-A-8713</c> for Shelterluv URLs. Empty falls back to <c>Internal-ID</c>.</param>
    public static Dictionary<string, string> ToPopulationDictionary(ShelterluvAnimalDto a, string? animalUrlPrefix = null)
    {
        var profile = ShelterluvProfileSlug.ForStoredProfile(animalUrlPrefix, a);
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [ShelterluvPopulationFields.AnimalId] = (a.Id ?? "").Trim(),
            ["Name"] = (a.Name ?? "").Trim(),
            ["Species"] = (a.Type ?? "").Trim(),
            [ShelterluvPopulationFields.CurrentStatus] = (a.Status ?? "").Trim(),
            ["Breed"] = (a.Breed ?? "").Trim(),
            ["Location"] = FormatLocation(a.CurrentLocation),
            ["Sex"] = (a.Sex ?? "").Trim(),
            ["Altered"] = (a.Altered ?? "").Trim(),
            ["Color"] = (a.Color ?? "").Trim(),
            ["Weight"] = (a.CurrentWeightPounds ?? "").Trim(),
            ["Size"] = (a.Size ?? "").Trim(),
            ["In Foster"] = a.InFoster ? "Yes" : "No",
            ["Age"] = a.Age.HasValue ? a.Age.Value.ToString() : "",
            [ShelterluvPopulationFields.ProfileId] = profile
        };
        return d;
    }

    private static string FormatLocation(ShelterluvLocationDto? loc)
    {
        if (loc == null) return "";
        var t1 = (loc.Tier1 ?? "").Trim();
        var t2 = (loc.Tier2 ?? "").Trim();
        if (t1.Length == 0 && t2.Length == 0) return "";
        if (t1.Length == 0) return t2;
        if (t2.Length == 0) return t1;
        return $"{t1} / {t2}";
    }

    public static async Task<IReadOnlyList<ShelterluvAnimalDto>> FetchAllPublishableAsync(string apiKey, int pageSize = DefaultPageSize, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
            throw new ArgumentException("API key is required.", nameof(apiKey));

        using var http = new HttpClient { BaseAddress = new Uri("https://new.shelterluv.com") };
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiKey.Trim());

        var all = new List<ShelterluvAnimalDto>();
        var offset = 0;
        while (true)
        {
            var url = $"{AnimalsPath}?status_type=publishable&limit={pageSize}&offset={offset}";
            using var resp = await http.GetAsync(url, cancellationToken).ConfigureAwait(false);
            resp.EnsureSuccessStatusCode();
            var body = await resp.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            var page = JsonSerializer.Deserialize<ShelterluvAnimalsListResponse>(body, JsonOptions);
            if (page?.Animals is not { Count: > 0 })
                break;
            all.AddRange(page.Animals);
            if (!page.HasMore)
                break;
            offset += pageSize;
        }

        return all;
    }

    /// <summary>Synchronous wrapper for console apps.</summary>
    public static IReadOnlyList<ShelterluvAnimalDto> FetchAllPublishable(string apiKey, int pageSize = DefaultPageSize)
    {
        return FetchAllPublishableAsync(apiKey, pageSize, default).GetAwaiter().GetResult();
    }
}

/// <summary>Special column/keys for Shelterluv roster + deep link.</summary>
public static class ShelterluvPopulationFields
{
    /// <summary>Join key; matches treatment report &quot;Animal ID&quot; (API <c>ID</c>).</summary>
    public const string AnimalId = "Animal ID";

    public const string CurrentStatus = "Current Status";

    /// <summary>Slug for <c>https://new.shelterluv.com/animal/{slug}</c> — prefixed <c>TXHH-A-{ID}</c> when prefix is configured, else API <c>Internal-ID</c>.</summary>
    public const string ProfileId = "Shelterluv Profile ID";
}
