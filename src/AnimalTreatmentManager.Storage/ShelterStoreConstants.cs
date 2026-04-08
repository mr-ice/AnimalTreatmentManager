namespace AnimalTreatmentManager.Storage;

/// <summary>Shared retention and table naming for hosted PostgreSQL storage.</summary>
public static class ShelterStoreConstants
{
    public const int RetentionDays = 397;

    public static string TableName(ShelterDataset dataset) => dataset switch
    {
        ShelterDataset.Animals => "animals",
        ShelterDataset.Procedures => "procedures",
        ShelterDataset.Treatments => "treatments",
        ShelterDataset.Vaccines => "vaccines",
        _ => throw new ArgumentOutOfRangeException(nameof(dataset))
    };
}
