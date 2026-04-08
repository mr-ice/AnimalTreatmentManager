using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AnimalTreatmentManager.Storage;

internal static class TreatmentRowHasher
{
    internal static string ComputeRowHash(DataRow row)
    {
        var ordered = row.Table.Columns.Cast<DataColumn>()
            .Select(c => c.ColumnName)
            .OrderBy(c => c, StringComparer.OrdinalIgnoreCase);
        var sb = new StringBuilder();
        foreach (var col in ordered)
        {
            sb.Append(col).Append('\u001f');
            sb.Append((row[col]?.ToString() ?? "").Trim());
            sb.Append('\u001e');
        }
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    internal static string RowToJson(DataRow row)
    {
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (DataColumn col in row.Table.Columns)
            dict[col.ColumnName] = row[col]?.ToString() ?? "";
        return JsonSerializer.Serialize(dict);
    }

    internal static string ComputeRowHashFromStringMap(IReadOnlyDictionary<string, string> map)
    {
        var ordered = map.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase);
        var sb = new StringBuilder();
        foreach (var col in ordered)
        {
            sb.Append(col).Append('\u001f');
            sb.Append((map.TryGetValue(col, out var v) ? v : "").Trim());
            sb.Append('\u001e');
        }
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    internal static string StringMapToJson(IReadOnlyDictionary<string, string> map) =>
        JsonSerializer.Serialize(new Dictionary<string, string>(map, StringComparer.OrdinalIgnoreCase));
}
