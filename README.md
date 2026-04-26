# Animal Treatment Manager

A C#/.NET 10 app to manage animal treatment records, scheduling, and treatments.

## Repository layout

- **src/** — main source: `AnimalTreatmentManager` (WPF), `AnimalTreatmentManager.Core` (shared logic), `AnimalTreatmentManager.Storage` (PostgreSQL + Excel ingest)
- **tests/** — test project: `AnimalTreatmentManager.Tests`
- **data/** — project data and fixtures (e.g. `animal-population*.xlsx`)
- **AnimalTreatmentManager.slnx** — solution file (.NET 10 SLNX format)

## Requirements

- .NET 10 SDK

## Setup (Windows)

```powershell
dotnet restore
dotnet build
```

## Setup (macOS / Linux)

The two WPF apps (`AnimalTreatmentManager` and `AnimalTreatmentManager.DataLoader`)
are Windows-only. The shared libraries and the cross-platform tools build and
run anywhere .NET 10 is available.

```bash
dotnet restore src/AnimalTreatmentManager.Core src/AnimalTreatmentManager.Storage
dotnet build   tools/AnimalTreatmentManagerBackup
```

`tools/AnimalTreatmentManagerBackup` (binary name: `atmbackup`) provides
`backup`, `restore`, `list`, `info`, and `verify` against the live PostgreSQL
database, using the same `.atmbackup.json` format the Windows DataLoader writes.
See [tools/AnimalTreatmentManagerBackup/README.md](tools/AnimalTreatmentManagerBackup/README.md).

## Run

```powershell
dotnet run --project src/AnimalTreatmentManager
```

**Data source:** On startup, if **File → Preferences** (or environment variables such as `POSTGRES_CONNECTION_STRING` / `DATABASE_URL`) resolves a PostgreSQL connection, the app loads animals/procedures/treatments/vaccines from the hosted database. Otherwise it uses the Excel/zip path in Preferences (if set). **File → Load** accepts a folder, `.zip`, or `.xlsx` as before.

**Logging (step 4):** Log level and log file path are in **File → Preferences** and are saved for the next run. Standard logging goes to the configured log file (default: `%AppData%\TexasHumanHeroes\AnimalTreatmentManager\app.log`). Info-level lines include how many records were loaded per custom-report file.

Command-line overrides (apply for this run only):

- `--debug` or `/debug` — set log level to Debug (messages saved to log file).
- `--log-level=Off|Error|Warn|Info|Debug` — set log level.
- `--log-file=path` — set log file path.

Example:

```powershell
dotnet run --project src/AnimalTreatmentManager -- --debug
dotnet run --project src/AnimalTreatmentManager -- --log-level=Info --log-file=C:\Logs\app.log
```

## Test

```powershell
dotnet test
```

## Windows installer (for non-developers)

See **[installer/README.md](installer/README.md)** for building a self-contained **Setup.exe** (with uninstall) using Inno Setup.

## Secrets

Do not store secrets in the repository. Use environment variables or a secret manager for credentials.
