# Schedule test data (Flea/Tick)

This folder is populated when you run the integration tests:

```bash
dotnet test tests/AnimalTreatmentManager.IntegrationTests/AnimalTreatmentManager.IntegrationTests.csproj
```

The test **CreateExcel_LoadAndBuildSchedule_ShowsFleaTickDate** creates:

- **animal-population.xlsx** – one animal (A1, TestAnimal)
- **custom-report.xlsx** – one treatment: Product = "Flea & tick treatment", Date Given = 2024-01-15

After running the tests, you can open the app, use **File → Load**, and select this folder to confirm the Schedule tab shows a date under **Flea/Tick** for that animal. Ensure **treatment-conditions.json** in AppData includes a mapping for "Flea & tick treatment" → Flea/Tick (or use the seed config).
