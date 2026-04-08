# Product Report Tool

Extracts the **Product** column from all `custom-report*.xlsx` files and runs a categorization report using the same config as the app (`treatment-conditions.json` in AppData).

## Usage

```bash
# From repo root
dotnet run --project tools/ProductReportTool/ProductReportTool.csproj -- <dataSourcePath> [productsOutputPath]
```

- **dataSourcePath**: Folder, `.zip` file, or an `.xlsx` file path (same as File → Load in the app).
- **productsOutputPath**: Optional. Default is `products-extracted.txt` in the current directory.

Output:

1. **products-extracted.txt** – All unique product strings from the custom-report files (one per line).
2. **Console** – Counts per condition (Flea/Tick, Heartworm, Rabies, Bordatella, DAPP, FVRCP, Ignore) and a list of **uncategorized** product strings.
3. **uncategorized.txt** – Same uncategorized list (one per line).

Conditions include **Ignore**: mappings to `Ignore` are counted as categorized and do not appear in the app Schedule or Conditions column.

## Apply mappings

To add patterns from a file (e.g. after categorizing uncategorized products):

```bash
dotnet run --project tools/ProductReportTool/ProductReportTool.csproj -- --apply-mappings=<file>
```

**File format**: One line per mapping, tab-separated:

```
Product string from export	Flea/Tick
Another product	Heartworm,Rabies
Something to hide	Ignore
```

Patterns use the app’s substring matching: if the product name **contains** the pattern, it matches (longer patterns are tried first).

## Example

```bash
dotnet run --project tools/ProductReportTool/ProductReportTool.csproj -- "C:\Data\ShelterExport"
```

Then open `uncategorized.txt` and add entries to `treatment-conditions.json` (or use `--apply-mappings=suggested-mappings.txt` with a tab-separated file).
