namespace AnimalTreatmentManager.Storage;

/// <summary>Builds the animal identifier used in <c>https://new.shelterluv.com/animal/{slug}</c> from API fields.</summary>
public static class ShelterluvProfileSlug
{
    /// <summary>
    /// Composes <c>{prefix}-{apiId}</c> after normalizing the prefix (trims; strips trailing hyphens; one hyphen before id).
    /// Example: prefix <c>TXHH-A</c>, api id <c>8713</c> → <c>TXHH-A-8713</c>.
    /// </summary>
    /// <returns>Null if <paramref name="apiAnimalId"/> is empty.</returns>
    public static string? FromPrefixAndAnimalId(string? prefix, string? apiAnimalId)
    {
        var id = (apiAnimalId ?? "").Trim();
        if (string.IsNullOrEmpty(id))
            return null;
        var p = (prefix ?? "").Trim().TrimEnd('-', ' ');
        if (string.IsNullOrEmpty(p))
            return null;
        return $"{p}-{id}";
    }

    /// <summary>Value for <see cref="ShelterluvPopulationFields.ProfileId"/>: prefixed slug if prefix is set, otherwise API <c>Internal-ID</c>.</summary>
    public static string ForStoredProfile(string? urlPrefix, ShelterluvAnimalDto dto)
    {
        var prefixed = FromPrefixAndAnimalId(urlPrefix, dto.Id);
        if (!string.IsNullOrEmpty(prefixed))
            return prefixed;
        return (dto.InternalId ?? "").Trim();
    }
}
