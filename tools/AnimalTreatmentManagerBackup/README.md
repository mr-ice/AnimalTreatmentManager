# atmbackup

Cross-platform PostgreSQL backup/restore CLI for AnimalTreatmentManager. Runs on
macOS, Linux, and Windows. Reads/writes the same `.atmbackup.json` format the
Windows DataLoader uses, so files are interchangeable.

## Build

From the repo root:

```bash
dotnet build tools/AnimalTreatmentManagerBackup/AnimalTreatmentManagerBackup.csproj
```

## Run

It looks for `.env` in the current directory (or any parent) and resolves the
connection in this order: `--connection` flag → `SUPABASE_DIRECT_URL` →
`SUPABASE_CONNECTION_STRING` → `POSTGRES_CONNECTION_STRING` → `DATABASE_URL` →
`SUPABASE_DB_URL`. `[YOUR-PASSWORD]` placeholders are substituted from
`SUPABASE_PASSWORD`.

### IPv4-only networks (macOS / most home ISPs)

The Supabase **direct** URL (`db.<project>.supabase.co`) is **IPv6-only**, so on
hosts without IPv6 routability — most macOS workstations and home ISPs — it
won't connect. Two ways to use the pooled URL (`pooler.supabase.com`, IPv4)
instead:

```bash
# Per-run flag
dotnet run --project tools/AnimalTreatmentManagerBackup -- verify --pooled

# Or sticky in .env (already set in this repo on macOS)
ATM_PREFER_POOLED=1
```

`--direct` overrides the env var if you're ever on an IPv6-routable network.

```bash
# Verify connectivity (no writes)
dotnet run --project tools/AnimalTreatmentManagerBackup -- verify

# Back up the live database to the default per-user backup directory.
# Run `atmbackup --help` to see the resolved path on your machine
# (macOS/Linux: under ~/.local/share or ~/.config; Windows: %LocalAppData%).
dotnet run --project tools/AnimalTreatmentManagerBackup -- backup

# Back up to a specific file with a label
dotnet run --project tools/AnimalTreatmentManagerBackup -- backup --kind premigration --out ./pre.atmbackup.json

# List existing backups in the default directory
dotnet run --project tools/AnimalTreatmentManagerBackup -- list

# Inspect a backup file's metadata and counts
dotnet run --project tools/AnimalTreatmentManagerBackup -- info ./pre.atmbackup.json

# Restore — destructive: TRUNCATEs all shelter tables, then reloads from file.
# Prompts for confirmation unless --yes is passed.
dotnet run --project tools/AnimalTreatmentManagerBackup -- restore ./pre.atmbackup.json
```

## Install as a global-ish command

Once you've built it once, you can run the binary directly without `dotnet run`:

```bash
dotnet build tools/AnimalTreatmentManagerBackup -c Release
alias atmbackup="$(pwd)/tools/AnimalTreatmentManagerBackup/bin/Release/net10.0/atmbackup"
atmbackup verify
```

## What's in a backup

A `.atmbackup.json` file is a single JSON document with: `version`, `createdUtc`,
optional `kind` label, `metadata` (the `app_metadata` table), and the four
shelter tables (`animals`, `procedures`, `treatments`, `vaccines`). Each row is
stored as `{ rowJson, rowHash, importedAtUtc, sourceFile, reportDate }` —
the same shape the DataLoader writes.

Restore is a TRUNCATE-and-reload of those tables only; it does not touch any
schema, indexes, RLS policies, or unrelated tables.
