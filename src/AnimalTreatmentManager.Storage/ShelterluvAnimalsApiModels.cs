using System.Text.Json.Serialization;

namespace AnimalTreatmentManager.Storage;

/// <summary>GET /api/v1/animals response envelope (e.g. status_type=publishable).</summary>
public sealed class ShelterluvAnimalsListResponse
{
    public int Success { get; set; }
    public List<ShelterluvAnimalDto>? Animals { get; set; }
    [JsonPropertyName("has_more")]
    public bool HasMore { get; set; }
    [JsonPropertyName("total_count")]
    public int TotalCount { get; set; }
}

/// <summary>One animal from the Shelterluv API list (field names match JSON).</summary>
public sealed class ShelterluvAnimalDto
{
    [JsonPropertyName("ID")]
    public string? Id { get; set; }

    [JsonPropertyName("Internal-ID")]
    public string? InternalId { get; set; }

    [JsonPropertyName("Name")]
    public string? Name { get; set; }

    [JsonPropertyName("Type")]
    public string? Type { get; set; }

    [JsonPropertyName("Status")]
    public string? Status { get; set; }

    [JsonPropertyName("Breed")]
    public string? Breed { get; set; }

    [JsonPropertyName("Sex")]
    public string? Sex { get; set; }

    [JsonPropertyName("Altered")]
    public string? Altered { get; set; }

    [JsonPropertyName("Color")]
    public string? Color { get; set; }

    [JsonPropertyName("CurrentWeightPounds")]
    public string? CurrentWeightPounds { get; set; }

    [JsonPropertyName("Size")]
    public string? Size { get; set; }

    [JsonPropertyName("InFoster")]
    public bool InFoster { get; set; }

    [JsonPropertyName("CurrentLocation")]
    public ShelterluvLocationDto? CurrentLocation { get; set; }

    [JsonPropertyName("Age")]
    public int? Age { get; set; }

    [JsonPropertyName("DOBUnixTime")]
    public long? DobUnixTime { get; set; }
}

public sealed class ShelterluvLocationDto
{
    public string? Tier1 { get; set; }
    public string? Tier2 { get; set; }
}
