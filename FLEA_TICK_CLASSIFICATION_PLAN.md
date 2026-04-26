# Treatment Classification Audit & Fix Plan

Entry point: animals like **Tessa** show no Flea/Tick on the Schedule tab even
though they may actually have received a flea/tick treatment. The fix isn't
just flea/tick though — it's making the classification config exhaustive,
so every product that lands in `treatments` is *intentionally* either
scheduled (one of seven adoption-relevant conditions) or *intentionally*
ignored (antibiotics, analgesics, supplements, diagnostics, etc.).

After this plan: no product comes through unclassified. An empty result from
`TreatmentConditionMatcher.GetConditionsForTreatment` becomes an alarm — a
new product the shelter has started using that we haven't triaged yet.

This plan is read-only first (find what's missing, decide what to do), then a
single config edit + commit. We do **not** modify the database — classification
lives in `data/treatment-conditions-export.json` and is applied at view time.
A backup is taken before *and* after the work as a safety rail.

---

## Hypotheses for why an animal shows no Flea/Tick

1. **Product name not in the matcher config.** The treatment row has a product
   name no pattern in `TreatmentToConditions` covers as a substring or asterisk
   pattern. Most likely root cause.
2. **Product name has unusual characters that break normalization** (e.g. an
   unusual unicode dash, smart quotes, an unbreakable space). The matcher
   normalizes ®, ™, em/en dash, fullwidth ampersand, and multiple spaces — but
   only those.
3. **Treatment row genuinely missing.** The animal really never got flea/tick;
   the "no flea/tick" display is correct and the action item is clinical, not
   classification.
4. **Animal ID mismatch.** The treatment row's Animal ID doesn't match the
   population roster's Animal ID, so the row is dropped at merge time.

The audit below distinguishes (1)/(2) from (3) and (4).

---

## Step 0 — Backup (safety rail)

```bash
dotnet build tools/AnimalTreatmentManagerBackup
dotnet run --project tools/AnimalTreatmentManagerBackup -- backup --kind preflea-tick
```

Confirm the file landed under
`~/.local/share/AnimalTreatmentManager/backups/`. Note the path; we'll restore
from it if anything goes sideways.

## Step 1 — Find candidate animals (no Flea/Tick at all)

Run the candidate query against the live database:

```sql
-- Animals with zero treatment rows whose product currently maps to Flea/Tick.
-- Adjust the IN (...) list to the keys in TreatmentToConditions that resolve
-- to "Flea/Tick" (or expand the LIKE list as the matcher does).
WITH flea_tick_keys AS (
  SELECT unnest(ARRAY[
    'advantage','advantage multi','capstar','fipronil','flea prevention',
    'flea*tick','imidacloprid','merial','nitenpyram','selamectin',
    'simparica trio'
  ]) AS k
),
animals_with_flea_tick AS (
  SELECT DISTINCT (t.row_json::jsonb)->>'Animal ID' AS animal_id
  FROM treatments t, flea_tick_keys k
  WHERE lower((t.row_json::jsonb)->>'Product') LIKE '%' || k.k || '%'
)
SELECT (a.row_json::jsonb)->>'Animal ID'  AS animal_id,
       (a.row_json::jsonb)->>'Name'       AS name,
       (a.row_json::jsonb)->>'Species'    AS species,
       (a.row_json::jsonb)->>'Status'     AS status
FROM animals a
LEFT JOIN animals_with_flea_tick aft
  ON aft.animal_id = (a.row_json::jsonb)->>'Animal ID'
WHERE aft.animal_id IS NULL
ORDER BY name;
```

This is intentionally a coarse SQL filter — the C# matcher is the source of
truth. We treat anything this query returns as a *candidate* and verify with
the matcher in Step 3.

Save the result to `data/no-flea-tick-candidates.csv` so we have a reproducible
baseline.

## Step 2 — Pull each candidate's actual treatment rows

For each candidate (start with **Tessa**):

```sql
SELECT (t.row_json::jsonb)->>'Animal ID'  AS animal_id,
       (t.row_json::jsonb)->>'Date Given' AS date_given,
       (t.row_json::jsonb)->>'Product'    AS product,
       (t.row_json::jsonb)->>'Type'       AS type
FROM treatments t
WHERE (t.row_json::jsonb)->>'Animal ID' = '<the-id>'
ORDER BY (t.row_json::jsonb)->>'Date Given' DESC;
```

What we're looking for in the result:

- A **product name** that is plausibly flea/tick (topical, oral parasiticide,
  brand name we recognize) but isn't matched by the current config.
- A **type** column that says e.g. "Flea/Tick prevention" — easy structural
  signal even if the product name is off.
- Or **nothing flea/tick at all** — confirming the gap is clinical.

## Step 3 — Triage every distinct product via the matcher

### Tracked vs. ignored conditions

Only seven conditions affect adoptability and get a Schedule column —
`KnownConditions` in `TreatmentConditionMap.cs:10`:

> `Flea/Tick`, `Heartworm`, `Rabies`, `Bordetella`, `DAPP`, `FVRCP`, `Altered`

A large fraction of the products that show up in `treatments` are **not**
adoption-relevant — antibiotics, analgesics, anti-emetics, vitamins, fluids,
diagnostic procedures ("Take temperature", "Monitor URI"), suture removal,
microchip implants, etc. We don't want them on the schedule, but we *do* want
them to be **explicitly classified** so an empty `[]` from the matcher
unambiguously means "we've never seen this product before — investigate".

The codebase already has the sentinel for this: anything mapped to
`["Ignore"]` is silently dropped by `ScheduleBuilder.cs:82`
(`if (string.Equals(key, "Ignore", ...)) continue;`). `Ignore` is *not* in
`KnownConditions`, so no Ignore column is ever rendered. `suggested-mappings.txt`
already drafts a bunch of these.

### The triage rule

For each distinct product name from the live `treatments` table, run it
through `TreatmentConditionMatcher.GetConditionsForTreatment` against the
current config and put it in exactly one of these buckets:

| Bucket | Mapping | Examples |
| --- | --- | --- |
| **Tracked: known brand** | `["<TrackedCondition>"]` (or two for combo products) | "Bravecto" → `["Flea/Tick"]`; "Trifexis" → `["Flea/Tick","Heartworm"]` |
| **Tracked: active ingredient** (new spelling / variant) | Add the spelling, or broaden the existing key | "Fipronyl" → `["Flea/Tick"]` |
| **Adoption-irrelevant** (antibiotic, analgesic, antiemetic, supplement, diagnostic, intake task) | `["Ignore"]` | "Amoxicillin" → `["Ignore"]`; "Microchip implant" → `["Ignore"]`; "Take temperature" → `["Ignore"]` |
| **Genuinely unknown** | Look it up; route to one of the above. Note the source in the commit. | one-off compounded products, vendor-specific names |

### Audit deliverable

A small xUnit test under `tests/AnimalTreatmentManager.Tests` that loads
`data/treatment-conditions-export.json` and asserts: **every distinct product
name extracted from `treatments.row_json` returns a non-empty condition list
through the matcher** — empty *is* the bug, regardless of which bucket the
product belongs to. This is the regression test that will catch a new vendor
product that lands in next month's data.

The test fixture is the unique-products list from Step 2; commit it as
`tests/AnimalTreatmentManager.Tests/TestData/treatments-products-snapshot.txt`
so reviewers can see exactly what's covered. As new products show up, the
audit re-snapshots and the diff is the work to triage.

> **Future refinement (not in scope here).** The Ignore bucket can be
> sub-categorized later — `Antibiotic`, `Analgesic`, `AntiEmetic`,
> `Supplement`, `Diagnostic` — for richer reporting. They'd all behave like
> `Ignore` for the scheduler (none in `KnownConditions`) but would let us
> answer questions like "how many animals have an open antibiotic course".
> The user has flagged this as an anticipated need once we have direct access
> to the source records.

## Step 4 — Update `data/treatment-conditions-export.json`

Add new keys with their condition list. Preserve the existing alphabetical-ish
ordering. Combination products (flea/tick + heartworm) get both conditions in
the array, mirroring `Selamectin` and `Simparica Trio`.

Run the full test suite:

```bash
dotnet test
```

Make sure `ScheduleFleaTickTests` still passes and add at least one new test
case per *bucket* of fix (one per family of product, not one per row) to lock
in the behavior.

## Step 5 — Verify and reclassify the remaining gap

Two assertions, in order:

1. **Coverage.** The Step 3 audit test passes — every distinct product currently
   in `treatments` returns a non-empty condition list, even if that list is
   `["Ignore"]`. Empty means a new product slipped in; that's the alarm.

2. **Classification accuracy.** Re-run the Step 1 candidate query. Animals like
   Tessa whose flea/tick gap was a classification miss should drop off. Spot-
   check 3–5 of them by running the Step 2 query and confirming the Flea/Tick
   product is now matched.

The animals that *remain* on the candidate list after both checks are now in
one of two buckets:

- **Clinical gap.** The animal has never received a flea/tick treatment. This
  is a data signal for the shelter, not a classification bug. Hand the list
  back for review.
- **Data-source gap.** The treatment exists somewhere upstream (paper record,
  vet portal not yet integrated) but isn't in `custom-report*.xlsx`. Track
  separately — the planned future direct-access integration will close this.

Distinguishing the two is judgment-call; not blocking.

## Step 6 — Backup again, commit

```bash
dotnet run --project tools/AnimalTreatmentManagerBackup -- backup --kind postflea-tick
```

Commit `data/treatment-conditions-export.json` and the new tests with a
message that lists the products added and the candidate-count delta. The
DataLoader's Treatment Conditions Editor will pick up the new config on next
open.

---

## Open questions for Michael (not blocking the plan)

- **What does the live treatments row look like?** Once we run Step 2 against
  Tessa, we'll know whether the missing field is `Product` or something else
  (e.g. `Type`, `Description`). If it's not `Product`, the matcher input may
  need to concatenate or fall back to additional fields.
- **How tight should the matcher be?** Today substring matching is permissive
  (e.g. an animal note that mentions "Capstar in passing" would match). If
  precision becomes an issue we'd switch to anchored / asterisk-only matching
  for the keys most likely to false-positive.

---

## Suggested cadence

This audit runs cleanly as a periodic chore. Once the initial fix is in,
re-running Steps 1 + 5 monthly will surface new products as the shelter
adopts them, before they become a backlog.
