# ShelterluvReportScraper

Config-driven Chrome automation to download Shelterluv (or similar) Excel reports when the data is not available via API. This is a **sidecar** console app: it saves files to a folder you choose; point your main workflow at that folder.

## Requirements

- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- [Google Chrome](https://www.google.com/chrome/) installed (ChromeDriver is resolved by Selenium Manager)

## PostgreSQL pipeline (`--sync`)

Configure PostgreSQL the same way as the WPF app: `PostgresConnectionString` in `%AppData%\TexasHumaneHeroes\AnimalTreatmentManager\preferences.json` and/or `POSTGRES_CONNECTION_STRING`, `DATABASE_URL`, etc. in `.env` or the environment.

Incremental exports (**procedures**, **treatments**, **vaccines**) use **stored event dates** in Postgres, not filenames:

1. **`--sync procedures|treatments|vaccines`** (before Chrome runs): delete rows with `report_date` older than **397 days** before `--to` (default today), then set `{dateFrom}` from **`MAX(report_date)`** in that table (or a full 397-day lookback if the table is empty). Omit **`--from`** and **`--data-dir`** for these modes.
2. After the config finishes and an `.xlsx` lands in `downloadDirectory`, the newest file whose name **matches** that dataset (`*procedure*`, `*vaccine*`, or **Treatments\*** / `*treatment*` without procedure/vaccine) is merged with **hash-based deduplication** (overlapping pulls dedupe).
3. **`--sync animals`**: use **`--from`** or **`--data-dir`** as before for URL placeholders; after download, the newest **`animals*`** or **`animal-population*`** file **replaces** the `animals` table.

Tables: `animals`, `procedures`, `treatments`, `vaccines` (row JSON + `report_date` + `row_hash`), managed by **`AnimalTreatmentManager.Storage`** (`ShelterPostgresStore`).

Example:

```bash
dotnet run --project tools/ShelterluvReportScraper -- ^
  --config tools/ShelterluvReportScraper/scraper-config-procedures.json ^
  --sync procedures
```

**`--animals-api`** (no `--config`) replaces animals from the Shelterluv HTTP API; it requires `SHELTERLUV_API_KEY` and the same PostgreSQL configuration.

## Legal / terms of use

Automating a vendor website may violate their terms of service or create liability. Use only if you are authorized, and prefer official exports or APIs when they exist. This tool is provided as-is for legitimate operational use.

## Configuration

1. Copy `scraper-config.sample.json` to e.g. `scraper-config.json`.
2. Replace URLs and **CSS selectors** (or XPath strings starting with `//`) using your browser’s developer tools. Shelterluv’s DOM changes; nothing here is guaranteed stable.
3. Set credentials and secrets in a `.env` file (repo root is fine) or in the OS environment. Reference them with `envKey` on `fill` actions, or `{env:VARNAME}` inside `value`.

Placeholders in `value` and `url`:

- `{dateFrom}` / `{dateTo}` — `yyyy-MM-dd` from CLI `--from` (or inferred from `--data-dir`) and `--to` (defaults to today if omitted).
- `{dateFromIso}` / `{dateToIso}` — `yyyy-MM-ddT00:00:00` / `T23:59:59` plus `timeZoneOffset` from JSON (for form fields).
- `{dateFromEncoded}` / `{dateToEncoded}` — URL-encoded versions of the ISO strings (for query strings).

Set `timeZoneOffset` in JSON (e.g. `-06:00` or `-05:00` during CDT) so encoded URL dates match the app.

Actions (case-insensitive `type`):

| type | Notes |
|------|--------|
| `goto` | `url` (supports placeholders) |
| `fill` | `selector`, `value` and/or `envKey` |
| `selectOption` | Native `<select>`: `selector`, `selectBy`: `text` (default), `value`, or `index`, plus `value` / `envKey` for the option |
| `click` | `selector`; set `opensNewWindow`: true to wait for a new tab/window and switch to it; optional `seconds` timeout for that wait |
| `pause` | `seconds` |
| `waitVisible` | `selector` (CSS or XPath if it starts with `//`), optional `seconds` |
| `waitUrl` | After login or navigation: `urlContains` and/or `urlNotContains` (substring match on current URL); optional `seconds` |
| `setChecked` | `selector`, `checked`: true \| false — native checkboxes (see above) |
| `setSwitch` | `role="switch"` / Alpine + Livewire: `selector`, `ariaChecked`: true \| false — tries `Alpine.$data(el).toggleIfNotDisabled()`, Shelterluv’s `toggle-enabled` window event (by element `id`), then synthetic pointer/mouse/`Actions` clicks until state matches; optional `seconds` |
| `switchWindow` | `window`: `last` (default), `first`, or numeric index |
| `saveDebug` | Optional `value`: output folder (relative to the **config JSON’s directory**, or absolute). Writes `{timestamp}_page.html`, `_meta.txt` (URL, title), `_page.png`. Default: `scraper-debug` under resolved `downloadDirectory` (see below) |
| `clearDownloadsMarker` | Snapshot current download dir (use before an export) |
| `waitDownload` | Wait for a new file; `fileGlob` default `*.xlsx`, `seconds` timeout; ignores `.crdownload`. Optional `renameTo`: final file name in `downloadDirectory` (supports `{dateFrom}`, `{dateTo}`) |

`actionDelayMs` in JSON adds a short pause after each step to avoid hammering the site.

If “Run report” does **not** open a new window, set `opensNewWindow` to false on that click. If Shelterluv exports `.xls`, set `fileGlob` to `*.xls` or `*.xls*`.

## Paths (`downloadDirectory` and `saveDebug`)

Relative `downloadDirectory` in JSON is resolved from the **folder that contains your config file** (not from `bin\Debug\net10.0`). So `./downloads` next to `scraper-config.json` creates `tools\ShelterluvReportScraper\downloads` when that is where the config lives.

`--output` on the command line, if relative, is resolved from the **current working directory**.

On startup the tool prints `Resolved downloadDirectory:`, then **`Ensured directory exists: …\downloads\scraper-debug`** (the folder is created immediately, even before Chrome runs). Each step logs `Step N/M: <type> → normalized='…'` so you can see the last step that started; if you never see `saveDebug: writing to …`, the run **stopped or threw** before that action (often `opensNewWindow` timing out when no new tab appears).

## CLI dates

- **`--from`** — start date for `{dateFrom}` (required unless you use **`--data-dir`**).
- **`--data-dir`** — folder containing your existing `*.xlsx` exports. The tool picks the **latest** date found in filenames (`YYYY-MM-DD` or `YYYYMMDD`, same idea as `animal-population-2026-04-01.xlsx`). If none match, it uses the latest file **last write** date (UTC). **`--from` overrides** `--data-dir` when both are set.
- **`--to`** — end date for `{dateTo}`. **Default: today** (local) if omitted. For fixed historical windows, pass `--to` explicitly.

## Custom report: procedures (`scraper-config-procedures.json`)

Example: **Events** report, topic **Medical: Completed Procedures/Surgeries**, start = last data day on disk, end = today, rename download to `Procedures-{dateFrom} to {dateTo}.xlsx`.

```bash
dotnet run --project tools/ShelterluvReportScraper -- ^
  --config tools/ShelterluvReportScraper/scraper-config-procedures.json ^
  --data-dir "C:\path\to\your\data\folder"
```

After choosing **Type** (e.g. Events), Shelterluv often **injects** the **Topic** `<select>` asynchronously — `//main//select[2]` may never exist. The sample config waits and then targets `//select[.//option[contains(., 'Medical: Completed Procedures')]]` instead. If Topic is not a native `<select>`, use DevTools and replace those steps with `click` + `waitVisible` on the custom list.

## Run

```bash
dotnet run --project tools/ShelterluvReportScraper -- --config path/to/scraper-config.json --from 2025-01-01 --to 2025-01-31 --output C:\exports\shelterluv
```

Optional: `--env-file C:\path\.env`, `--env-override` so `.env` wins over existing variables.

Published build:

```bash
dotnet publish tools/ShelterluvReportScraper -c Release -o publish/scraper
publish\scraper\ShelterluvReportScraper.exe --config scraper-config.json --from 2025-01-01 --to 2025-01-31
```
