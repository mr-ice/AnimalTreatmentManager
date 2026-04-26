# Proposed changes to `data/treatment-conditions-export.json`

Generated from `data/preaudit.atmbackup.json` (365 animals, 2270 treatments,
198 procedures, 363 vaccines as of 2026-04-26).

Audit script: `outputs/audit.py` (Python port of
`AnimalTreatmentManager.Core/TreatmentConditionMatcher.cs`).

Coverage today: **39 mapped, 89 unmapped** distinct products across all three
tables. After this diff: every distinct product currently in the data returns
a non-empty condition list.

Key principle: **`Ignore` is the explicit "we know about this and it doesn't
go on the schedule" sentinel.** `ScheduleBuilder.cs:82` already drops `Ignore`
entries. Empty `[]` from the matcher remains the unambiguous alarm signal for
"new product, triage me".

---

## Section 1 — Bug fixes (existing wrong mappings)

### 1a. Remove the over-broad `Merial` pattern

```diff
-    "Merial": ["Flea/Tick", "Heartworm"],
```

Rationale: Merial is a vaccine manufacturer; the "(Merial)" suffix on vaccine
products like `PUREVAX`, `IMRAB`, and `RECOMBITEK` is sweeping vaccines into
flea/tick + heartworm. The actual Merial flea/tick products (Frontline) are
already matched via `Fipronil`, and the actual heartworm products via their
own ingredient keys.

### 1b. Add specific entries for the vaccines that were getting wrong-matched

```diff
+    "PUREVAX": ["FVRCP"],
+    "IMRAB": ["Rabies"],
+    "RECOMBITEK C4": ["DAPP"],
+    "RECOMBITEK KC2": ["Bordetella"],
```

(`RECOMBITEK KC2` was unmapped before and is the kennel-cough/bordetella+
parainfluenza vaccine. `RECOMBITEK C4` is the canine DAPP combo.)

---

## Section 2 — New tracked-condition mapping

```diff
+    "Bravecto": ["Flea/Tick"],
+    "Fluralaner": ["Flea/Tick"],
```

Catches `Bravecto topical for dogs (Fluralaner topical)`. Both keys included
so the substring match works whether the product cites the brand or the
active ingredient.

---

## Section 3 — Adoption-irrelevant treatments → `Ignore`

These add up to **~1,800 of the 2,270 treatment rows**, all clearly outside
the seven tracked conditions. Keys are active-ingredient or short-brand so
each one catches every dosage/formulation variant (the matcher's substring
rule does the rest):

```diff
+    "Albon": ["Ignore"],
+    "Amoxicillin": ["Ignore"],
+    "Animax": ["Ignore"],
+    "Azithromycin": ["Ignore"],
+    "Bacitracin": ["Ignore"],
+    "Benadryl": ["Ignore"],
+    "Buprenorphine": ["Ignore"],
+    "Carprofen": ["Ignore"],
+    "Cephalexin": ["Ignore"],
+    "Cerenia": ["Ignore"],
+    "Clavacillin": ["Ignore"],
+    "Clavamox": ["Ignore"],
+    "Clavulanate": ["Ignore"],
+    "Clinacin": ["Ignore"],
+    "Clindamycin": ["Ignore"],
+    "Conzol": ["Ignore"],
+    "Convenia": ["Ignore"],
+    "Cough tablets": ["Ignore"],
+    "Cyclosporine": ["Ignore"],
+    "Diphenhydramine": ["Ignore"],
+    "Doxycycline": ["Ignore"],
+    "EasOtic": ["Ignore"],
+    "Erythromycin": ["Ignore"],
+    "Famciclovir": ["Ignore"],
+    "Fluoxetine": ["Ignore"],
+    "Folic Acid": ["Ignore"],
+    "Gabapentin": ["Ignore"],
+    "Guaifenesin": ["Ignore"],
+    "Hydrocortisone": ["Ignore"],
+    "Itraconazole": ["Ignore"],
+    "Itrafungol": ["Ignore"],
+    "Maropitant": ["Ignore"],
+    "Meloxicam": ["Ignore"],
+    "Meloxidyl": ["Ignore"],
+    "Metacam": ["Ignore"],
+    "Metronidazole": ["Ignore"],
+    "Miconazole": ["Ignore"],
+    "Mirataz": ["Ignore"],
+    "Mirtazapine": ["Ignore"],
+    "MiraLAX": ["Ignore"],
+    "Neo-Poly-Bac": ["Ignore"],
+    "Nystatin": ["Ignore"],
+    "Ofloxacin": ["Ignore"],
+    "Onsior": ["Ignore"],
+    "Optimmune": ["Ignore"],
+    "Phenobarbital": ["Ignore"],
+    "Polyethylene glycol": ["Ignore"],
+    "Ponazuril": ["Ignore"],
+    "Praziquantel": ["Ignore"],
+    "Prednisone": ["Ignore"],
+    "Rimadyl": ["Ignore"],
+    "Robenacoxib": ["Ignore"],
+    "Sucralfate": ["Ignore"],
+    "Sulfadimethoxine": ["Ignore"],
+    "Trazodone": ["Ignore"],
+    "Tums": ["Ignore"],
+    "Vitamin B12": ["Ignore"],
+    "Cyanocobalamin": ["Ignore"],
```

Procedures that aren't spay/neuter (kept as Ignore — they're medical events
but don't drive an adoptability schedule):

```diff
+    "Amputation": ["Ignore"],
+    "Enucleation": ["Ignore"],
+    "Exploratory Surgery": ["Ignore"],
+    "Force feed": ["Ignore"],
+    "Nebulizer": ["Ignore"],
```

---

## Section 4 — Flagged for your judgment (NOT in the proposed diff)

I'm holding these back because they're judgment calls about how the shelter
thinks about dewormers. Two existing entries:

### 4a. `Fenbendazole` (Panacur) — currently Heartworm, 186 records

Fenbendazole is a broad-spectrum anthelmintic for roundworms, hookworms,
whipworms, and giardia. It is **not** standard heartworm prevention.

- If we leave it as Heartworm: 186 records will continue to satisfy the
  "had heartworm prevention in the last 4 weeks" check whether or not the
  animal actually got a heartworm-specific product.
- If we move it to Ignore: animals receiving Panacur for intestinal parasites
  but no Heartgard/Interceptor will surface as missing heartworm prevention.

### 4b. `Pyrantel` (Virbantel, Strongid, Pyrantel pamoate) — currently Heartworm, 62 records

Same reasoning: pyrantel pamoate is a roundworm/hookworm dewormer. It's an
*ingredient* in some heartworm prevention combos (Heartgard Plus has
ivermectin + pyrantel), but standalone pyrantel pamoate isn't heartworm
prevention.

Recommendation either way: keep them paired. If shelter staff give pyrantel
and panacur as "intake deworming" alongside actual heartworm prevention, both
should be Heartworm or both Ignore — they shouldn't disagree.

**Pick one**:
1. Leave both as Heartworm (no change to existing behavior)
2. Move both to Ignore (more accurate; will surface real heartworm coverage gaps)
3. Other: tell me what you want

---

## Section 5 — Conflict and risk check

I traced every new pattern against every product in the data to make sure the
new shorter keys don't accidentally substring-match into something already
correctly classified. Findings: **no conflicts**.

A few of the new keys deserve mention:

- `Tums` (4 chars) — only product containing the substring "tums" is "Tums"
  itself. Safe.
- `Doxycycline`, `Gabapentin`, `Trazodone` — high-volume but purely
  Ignore-category. No flea/tick/heartworm/vaccine product anywhere in the
  data contains these as substrings.
- `Cephalexin`, `Carprofen`, `Meloxicam` — same.
- `Praziquantel` — does **not** match the existing `Pyrantel` pattern (they
  share no contiguous substring). Distinct drugs, distinct classification.
- `Convenia` — antibiotic. Note "Cefovecin" is the active ingredient; the
  brand `Convenia` covers all variants in the data.

The matcher's longer-pattern-first ordering means existing precise patterns
like `Heartworm Prevention` (20 chars) and `Simparica Trio` (14 chars) still
win over any of the new shorter keys when both could match.

---

## Section 6 — Animal-level findings

`data/no-flea-tick-candidates.csv` has the full list. Distribution:

| Current Status | Count |
| --- | --- |
| Available In-Shelter | 62 |
| Unavailable - Nursing | 47 |
| Unavailable - Awaiting Spay/Neuter | 21 |
| Unavailable In-Foster (Underage) | 20 |
| Foster until Surgery | 11 |
| Foster - Need to coordinate return | 8 |
| Foster to Adopt - HW + | 7 |
| Other (smaller buckets) | 14 |

**These are not classification bugs after the diff lands.** Spot-checks:

- `Tessa* (TXHH-A-1387)` — has Flea Prevention 04/15/2026, correctly mapped.
  Drops off the list.
- `Grey (TXHH-A-561, intake 2023-12-05)`, `Winston (TXHH-A-1970, intake
  2022-11-22)`, `Minnie (TXHH-A-8711, intake 2021-11-15)` — zero rows in
  treatments, procedures, or vaccines. Long-term residents with no recorded
  preventative care in the source data. **This is the data-source gap** the
  user flagged: "in the future we hope to have more direct access to where
  treatments are recorded."

The 62 Available-In-Shelter animals are the actionable subset to hand back to
the shelter for review.

---

## Section 7 — What lands in the next commit if approved

1. `data/treatment-conditions-export.json` — Sections 1–3 above, plus your
   decision on Section 4.
2. `tests/AnimalTreatmentManager.Tests/TestData/treatments-products-snapshot.txt`
   — frozen list of every distinct product currently in `treatments`,
   `procedures`, `vaccines` from the preaudit backup (128 entries).
3. `tests/AnimalTreatmentManager.Tests/ProductCoverageAuditTests.cs` — new
   xUnit test that loads the config and the snapshot and asserts every
   product returns a non-empty condition list. Empty = a new product slipped
   in; refresh the snapshot during a triage pass.
4. `data/no-flea-tick-candidates.csv` — the spot-check artifact.
5. The post-fix backup: `atmbackup backup --kind postaudit`.
