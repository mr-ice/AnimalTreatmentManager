using System.Data;
using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using AnimalTreatmentManager.Storage;

namespace AnimalTreatmentManager.Services;

/// <summary>
/// Reads shelter data from the Supabase REST API using the embedded publishable (anon) key.
/// No database password is required — all access is read-only via PostgREST.
/// </summary>
internal static class SupabaseDataService
{
    private const int PageSize = 5000;

    private static readonly HttpClient Http = new(new SocketsHttpHandler
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(5)
    })
    {
        Timeout = TimeSpan.FromSeconds(60)
    };

    private static HttpRequestMessage NewGet(string relativePath)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, SupabaseConfig.RestBase + relativePath);
        req.Headers.TryAddWithoutValidation("apikey", SupabaseConfig.PublishableKey);
        req.Headers.TryAddWithoutValidation("Authorization", $"Bearer {SupabaseConfig.PublishableKey}");
        return req;
    }

    // ── Public surface ───────────────────────────────────────────────────────

    /// <summary>Loads all rows from the given dataset table, returning a DataTable built from stored <c>row_json</c> values.</summary>
    public static DataTable LoadRowJsonTable(ShelterDataset dataset)
    {
        return dataset == ShelterDataset.Animals
            ? LoadAnimalsTable()
            : LoadGenericTable(ShelterStoreConstants.TableName(dataset));
    }

    /// <summary>Returns the MAX(imported_at_utc) for the given dataset table (UTC).</summary>
    public static DateTime? GetLatestImportedAtUtc(ShelterDataset dataset)
    {
        var table = ShelterStoreConstants.TableName(dataset);
        using var req = NewGet($"/{table}?select=imported_at_utc&order=imported_at_utc.desc&limit=1");
        using var resp = Http.Send(req);
        resp.EnsureSuccessStatusCode();
        var json = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
        using var doc = JsonDocument.Parse(json);
        var arr = doc.RootElement;
        if (arr.ValueKind != JsonValueKind.Array || arr.GetArrayLength() == 0)
            return null;
        var ts = arr[0].TryGetProperty("imported_at_utc", out var prop) ? prop.GetString() : null;
        if (string.IsNullOrEmpty(ts)) return null;
        if (DateTime.TryParse(ts, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dt))
            return dt.Kind == DateTimeKind.Utc ? dt : dt.ToUniversalTime();
        return null;
    }

    /// <summary>
    /// Reads all rows from <c>treatment_conditions</c> and returns a treatment→conditions map.
    /// Returns <c>null</c> if the table is empty or any network/parse error occurs.
    /// </summary>
    public static Dictionary<string, List<string>>? TryLoadTreatmentConditions()
    {
        try
        {
            using var req = NewGet("/treatment_conditions?select=treatment_name,conditions&order=treatment_name");
            using var resp = Http.Send(req);
            resp.EnsureSuccessStatusCode();
            var json = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            using var doc = JsonDocument.Parse(json);
            var arr = doc.RootElement;
            if (arr.ValueKind != JsonValueKind.Array) return null;
            var result = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var elem in arr.EnumerateArray())
            {
                if (!elem.TryGetProperty("treatment_name", out var nameProp)) continue;
                var name = nameProp.GetString();
                if (string.IsNullOrWhiteSpace(name)) continue;
                var conds = elem.TryGetProperty("conditions", out var condsProp)
                    ? JsonSerializer.Deserialize<List<string>>(condsProp.GetRawText()) ?? new List<string>()
                    : new List<string>();
                result[name] = conds;
            }
            return result.Count > 0 ? result : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Reads all rows from <c>condition_schedule</c> and returns a condition→weeks map.
    /// Returns <c>null</c> if the table is empty or any network/parse error occurs.
    /// </summary>
    public static Dictionary<string, int>? TryLoadConditionScheduleWeeks()
    {
        try
        {
            using var req = NewGet("/condition_schedule?select=condition_name,weeks_until_next&order=condition_name");
            using var resp = Http.Send(req);
            resp.EnsureSuccessStatusCode();
            var json = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            using var doc = JsonDocument.Parse(json);
            var arr = doc.RootElement;
            if (arr.ValueKind != JsonValueKind.Array) return null;
            var result = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var elem in arr.EnumerateArray())
            {
                if (!elem.TryGetProperty("condition_name", out var nameProp)) continue;
                var name = nameProp.GetString();
                if (string.IsNullOrWhiteSpace(name)) continue;
                if (!elem.TryGetProperty("weeks_until_next", out var weeksProp)) continue;
                result[name] = weeksProp.GetInt32();
            }
            return result.Count > 0 ? result : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Returns the value for the given key in the <c>app_metadata</c> table, or <c>null</c> if not found.</summary>
    public static string? GetAppMetadata(string key)
    {
        using var req = NewGet($"/app_metadata?key=eq.{Uri.EscapeDataString(key)}&select=value&limit=1");
        using var resp = Http.Send(req);
        resp.EnsureSuccessStatusCode();
        var json = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
        using var doc = JsonDocument.Parse(json);
        var arr = doc.RootElement;
        if (arr.ValueKind != JsonValueKind.Array || arr.GetArrayLength() == 0)
            return null;
        return arr[0].TryGetProperty("value", out var val) ? val.GetString() : null;
    }

    // ── Private helpers ──────────────────────────────────────────────────────

    /// <summary>
    /// Loads the animals table, merging <c>shelterluv_internal_id</c> into each row's dictionary
    /// (mirrors the behaviour of <c>ShelterPostgresStore.LoadAnimalsTableWithProfileId</c>).
    /// </summary>
    private static DataTable LoadAnimalsTable()
    {
        var rows = new List<Dictionary<string, string>>();
        int offset = 0;
        while (true)
        {
            using var req = NewGet($"/animals?select=row_json,shelterluv_internal_id&order=id&limit={PageSize}&offset={offset}");
            using var resp = Http.Send(req);
            resp.EnsureSuccessStatusCode();
            var json = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            using var doc = JsonDocument.Parse(json);
            var batch = doc.RootElement;
            if (batch.ValueKind != JsonValueKind.Array) break;

            int count = 0;
            foreach (var elem in batch.EnumerateArray())
            {
                count++;
                if (!elem.TryGetProperty("row_json", out var rj)) continue;
                var rowJsonStr = rj.GetString();
                if (string.IsNullOrWhiteSpace(rowJsonStr)) continue;
                var dict = JsonSerializer.Deserialize<Dictionary<string, string>>(rowJsonStr);
                if (dict == null || dict.Count == 0) continue;
                if (elem.TryGetProperty("shelterluv_internal_id", out var profile))
                {
                    var slug = profile.GetString();
                    if (!string.IsNullOrWhiteSpace(slug))
                        dict[ShelterluvPopulationFields.ProfileId] = slug.Trim();
                }
                rows.Add(dict);
            }
            if (count < PageSize) break;
            offset += PageSize;
        }
        return BuildDataTable(rows);
    }

    private static DataTable LoadGenericTable(string tableName)
    {
        var rows = new List<Dictionary<string, string>>();
        int offset = 0;
        while (true)
        {
            using var req = NewGet($"/{tableName}?select=row_json&order=id&limit={PageSize}&offset={offset}");
            using var resp = Http.Send(req);
            resp.EnsureSuccessStatusCode();
            var json = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            using var doc = JsonDocument.Parse(json);
            var batch = doc.RootElement;
            if (batch.ValueKind != JsonValueKind.Array) break;

            int count = 0;
            foreach (var elem in batch.EnumerateArray())
            {
                count++;
                if (!elem.TryGetProperty("row_json", out var rj)) continue;
                var rowJsonStr = rj.GetString();
                if (string.IsNullOrWhiteSpace(rowJsonStr)) continue;
                var dict = JsonSerializer.Deserialize<Dictionary<string, string>>(rowJsonStr);
                if (dict != null && dict.Count > 0)
                    rows.Add(dict);
            }
            if (count < PageSize) break;
            offset += PageSize;
        }
        return BuildDataTable(rows);
    }

    private static DataTable BuildDataTable(List<Dictionary<string, string>> rows)
    {
        var colOrder = new List<string>();
        var colSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var dict in rows)
            foreach (var k in dict.Keys)
                if (colSet.Add(k)) colOrder.Add(k);

        var table = new DataTable();
        foreach (var c in colOrder)
            table.Columns.Add(c, typeof(string));

        foreach (var dict in rows)
        {
            var row = table.NewRow();
            foreach (var c in colOrder)
                row[c] = dict.TryGetValue(c, out var v) ? v : string.Empty;
            table.Rows.Add(row);
        }
        return table;
    }
}
