# Shelterluv REST API — animals vs. our XLSX / PostgreSQL

This note ties the **Shelterluv HTTP API** to the **animal population** data shape our app already consumes from the `animal-population-in-shelter` style Excel export (and the `animals` table built from that export in PostgreSQL).

**Authoritative API reference (interactive OpenAPI-style docs, usually after Shelterluv login):**

[https://new.shelterluv.com/api/docs/full?signature=ee70f94b21312dc941ac8cd9133df92be89cf324880985b58c467c10465d29a2#description/introduction](https://new.shelterluv.com/api/docs/full?signature=ee70f94b21312dc941ac8cd9133df92be89cf324880985b58c467c10465d29a2#description/introduction)

If that link expires, open **Shelterluv → Configuration → API** (or your org’s API section) and use the **API documentation** link from there; it should land on the same docs host (`new.shelterluv.com/api/docs/...`).

---

## Calling the API

**Base pattern (animals collection):**

```bash
curl "https://new.shelterluv.com/api/v1/animals" \
  --header "Authorization: Bearer YOUR_SECRET_TOKEN"
```

Replace `YOUR_SECRET_TOKEN` with the API key from Shelterluv (**Configuration → Uploads and Integrations / API → generate key**). The same key style is described in Shelter Animals Count’s [Shelterluv API setup PDF](https://www.shelteranimalscount.org/wp-content/uploads/2024/04/ShelterLuv-API-Instructions.pdf) (organizational opt-in for SAC, but key generation is the same idea).

**Publishable roster (in shelter + foster, website-visible / “publishable” population):**

Append the query parameter from the official docs:

```text
status_type=publishable
```

Example:

```bash
curl "https://new.shelterluv.com/api/v1/animals?status_type=publishable" \
  --header "Authorization: Bearer YOUR_SECRET_TOKEN"
```

**Pagination (observed):** `limit` and `offset` query parameters (e.g. `limit=100&offset=0`). Response includes `has_more` and `total_count`.

### Observed JSON shape (`GET /api/v1/animals?status_type=publishable`)

Top-level:

| Field | Meaning |
|--------|---------|
| `success` | `1` when OK |
| `animals` | Array of animal objects |
| `has_more` | More pages after this `limit`/`offset` |
| `total_count` | Total animals matching the query |

Each element of `animals` (names match JSON **exactly**; hyphens matter for deserialization):

| JSON property | Example | Used in this repo |
|---------------|---------|-------------------|
| `ID` | `"8713"` | **`Animal ID`** column — join key to treatment/procedure/vaccine exports |
| `Internal-ID` | `"212537684"` | Fallback profile slug if no URL prefix is configured |
| *(derived)* | `TXHH-A-8713` | With **`SHELTERLUV_ANIMAL_URL_PREFIX=TXHH-A`** (or app Preferences), **`Shelterluv Profile ID`** = `{prefix}-{API ID}` for `https://new.shelterluv.com/animal/...`. **`Animal ID`** stays `8713` for XLSX joins. |
| `Name` | | `Name` |
| `Type` | `Dog` / `Cat` | `Species` |
| `Status` | `Available In-Shelter`, foster variants | `Current Status` |
| `Breed`, `Sex`, `Altered`, `Color`, `Size`, `CurrentWeightPounds` | | Flattened to string columns |
| `InFoster` | `true`/`false` | `In Foster` → `Yes`/`No` |
| `CurrentLocation` | `{ "Tier1": "...", "Tier2": "..." }` or `{}` | `Location` → `Tier1 / Tier2` |
| `Age`, `DOBUnixTime` | | `Age` (and optional future DOB parsing) |
| `CoverPhoto`, `Photos`, `Microchips`, `Attributes`, … | | Not mapped to population row today |

A **redacted** one-row sample lives at [`data/shelterluv-animals-sample.json`](data/shelterluv-animals-sample.json).

**Import in repo:** `ShelterluvReportScraper --animals-api` (loads `SHELTERLUV_API_KEY` from `.env`; PostgreSQL from app preferences or env) calls `ShelterPostgresStore.ReplaceAnimalsFromShelterluvApi`. Excel-based animal import still fills `shelterluv_internal_id` with `NULL` unless you add a merge step later.

---

## Why we care: Shelterluv ID for deep links

The **animal population XLSX** from custom/quick reports often exposes the same **display Animal ID** you use for joins (e.g. `A-12345` or org-prefixed forms). It may **not** include a separate column for the **internal Shelter/system id** used in URLs.

Public/share embed pages commonly look like:

- `https://new.shelterluv.com/animal/TXHH-A-1342` (org prefix + animal id), or  
- `https://new.shelterluv.com/embed/animal/210338710` (numeric id)

See live examples such as [Griffin (by Id)](https://new.shelterluv.com/animal/TXHH-A-1342) and [Griffin (by SLID)](https://new.shelterluv.com/animal/212495466) or [Griffin - Kennel Card](https://new.shelterluv.com/animals/documents/kennel-card?animals=212495466). 

**Product direction:** store that id on each animal row (database + in-memory table) and use it from the **animal card** to “Open in Shelterluv” in the browser.

---

## Field comparison: API ↔ XLSX ↔ what our app uses

### What the app expects today (from `AnimalPopulationLoader` / grid + `TreatmentsLoader` / `AnimalStats`)

Population **column detection** is flexible; main concepts:

| Role | Typical Excel column names (report-dependent) | Used in code for |
|------|-----------------------------------------------|------------------|
| Join key with treatments | `Animal ID`, `Animal Id`, `AnimalID` | `TreatmentsLoader.BuildPopulationLookup`, filtering procedures/treatments/vaccines |
| Name | `Name`, `Animal Name` | Lookup, mismatch columns, animal card |
| Species | `Species`, `Animal Type` | Lookup, stats (`AnimalStats`) |
| Breed | `Breed` | Lookup, mismatch highlight |
| Location / status text | `Location`, `Current Status` | Lookup, mismatch highlight |
| Stats bucket | `Current Status` value e.g. `Available In-Shelter` | `AnimalStats` cats/dogs “in shelter” counts |

See `TreatmentsLoader` (`AnimalIdCandidates`, `NameCandidates`, `SpeciesCandidates`, …) and `AnimalStats.FromTable` for the exact header matching.

### Shelterluv-side field list (SAC / integration summary)

The [Shelterluv → SAC API instructions PDF](https://www.shelteranimalscount.org/wp-content/uploads/2024/04/ShelterLuv-API-Instructions.pdf) lists fields that flow from Shelterluv integrations, which **overlap heavily** with what you see on exports:   (TXHH does not use SAC)

`animal_id`, `name`, `species`, `breed`, `age`, `altered`, `attributes`, `color`, `date of birth`, `description`, **in foster**, `intake type`, `intake subtype`, `outcome type`, `outcome subtype`, `pattern`, `sex`, `size`, `status`, `weight`.

Those names are **semantic**, not necessarily identical JSON keys in `GET /api/v1/animals`—**map JSON properties from your real curl response** to the table above.

### Coverage summary

| Need | Usually on population XLSX? | Usually on Animals API? |
|------|------------------------------|-------------------------|
| Stable id for hyperlinks (internal / embed) | **Sometimes missing** | **Yes** (confirm property name in docs) |
| Name, species, breed | Yes | Yes |
| Status / location / foster-aware grouping | Yes (report-specific wording) | Yes (confirm `status`, foster, kennel fields) |
| Join key matching **treatment** exports | Same as `Animal ID` on reports | Must match report’s id or map via second field |

**Conclusion:** For **roster + Shelterluv link id**, the API is likely **sufficient or better** than XLSX once you map JSON → our columns (and add a column such as `ShelterluvApiId` for the URL).

**Not replaced by animals list alone:** **Medical history**—completed procedures, treatments, vaccines with dates—still comes from **custom reports** (your scraper + PostgreSQL).  Other endpoints are not available from ShelterLuv at this time.

---

## Done in this repo

1. Sample envelope under [`data/shelterluv-animals-sample.json`](data/shelterluv-animals-sample.json).
2. **`Animal ID`** = API `ID` for joins with existing XLSX medical exports.
3. **`Internal-ID`** stored as **`shelterluv_internal_id`** in PostgreSQL and exposed as **`Shelterluv Profile ID`** in the grid/card.
4. **Animal card** — **Open in Shelterluv** → `https://new.shelterluv.com/animal/{Internal-ID}` (adjust if your org requires the prefixed `TXHH-A-####` form instead).

---

## References

- [Shelterluv API docs (full)](https://new.shelterluv.com/api/docs/full?signature=ee70f94b21312dc941ac8cd9133df92be89cf324880985b58c467c10465d29a2#description/introduction) — primary technical reference; session may be required.
- [Shelter Animals Count — Shelterluv API instructions PDF](https://www.shelteranimalscount.org/wp-content/uploads/2024/04/ShelterLuv-API-Instructions.pdf) — field inventory and API key setup context.
- Embed URL examples: [LHOH-A-11998](https://new.shelterluv.com/embed/animal/LHOH-A-11998), [numeric id](https://new.shelterluv.com/embed/animal/210338710).
