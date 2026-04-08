using System.Text.Json;
using System.Text.Json.Serialization;
using Npgsql;

namespace AnimalTreatmentManager.Storage;

/// <summary>Single-file JSON backup and PostgreSQL round-trip for shelter tables.</summary>
public static class ShelterBackupSerializer
{
    public const string FileExtension = ".atmbackup.json";

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true
    };

    public sealed class Document
    {
        public int Version { get; set; } = 1;
        public string CreatedUtc { get; set; } = "";
        public string? Kind { get; set; }
        public Dictionary<string, string> Metadata { get; set; } = new(StringComparer.Ordinal);
        public List<AnimalRow> Animals { get; set; } = new();
        public List<ReportRow> Procedures { get; set; } = new();
        public List<ReportRow> Treatments { get; set; } = new();
        public List<ReportRow> Vaccines { get; set; } = new();
    }

    public class AnimalRow
    {
        public string ImportedAtUtc { get; set; } = "";
        public string? SourceFile { get; set; }
        /// <summary>Animal roster snapshot as-of date (yyyy-MM-dd); optional for legacy backups.</summary>
        public string? ReportDate { get; set; }
        public string RowHash { get; set; } = "";
        public string RowJson { get; set; } = "";
        public string? ShelterluvInternalId { get; set; }
    }

    public class ReportRow : AnimalRow
    {
    }

    public static Document ReadFromFile(string path)
    {
        var json = File.ReadAllText(path);
        var doc = JsonSerializer.Deserialize<Document>(json, JsonOpts)
            ?? throw new InvalidOperationException("Backup file deserialized to null.");
        if (doc.Version != 1)
            throw new InvalidOperationException($"Unsupported backup version: {doc.Version}.");
        return doc;
    }

    public static void WriteToFile(string path, Document doc)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);
        File.WriteAllText(path, JsonSerializer.Serialize(doc, JsonOpts));
    }

    public static Document ReadFromPostgres(NpgsqlConnection connection)
    {
        var doc = new Document();
        using (var cmd = connection.CreateCommand())
        {
            cmd.CommandText = "SELECT key, value FROM app_metadata";
            using var r = cmd.ExecuteReader();
            while (r.Read())
                doc.Metadata[r.GetString(0)] = r.GetString(1);
        }

        doc.Animals = ReadAnimalRowsPostgres(connection);
        doc.Procedures = ReadReportRowsPostgres(connection, "procedures");
        doc.Treatments = ReadReportRowsPostgres(connection, "treatments");
        doc.Vaccines = ReadReportRowsPostgres(connection, "vaccines");
        return doc;
    }

    public static void WriteToPostgres(NpgsqlConnection connection, Document doc)
    {
        using var tx = connection.BeginTransaction();
        Exec(connection, tx, "TRUNCATE TABLE vaccines, treatments, procedures, animals, app_metadata RESTART IDENTITY CASCADE");
        InsertAnimalsPostgres(connection, tx, doc.Animals);
        InsertReportsPostgres(connection, tx, "procedures", doc.Procedures);
        InsertReportsPostgres(connection, tx, "treatments", doc.Treatments);
        InsertReportsPostgres(connection, tx, "vaccines", doc.Vaccines);
        InsertMetadataPostgres(connection, tx, doc.Metadata);
        tx.Commit();
    }

    private static List<AnimalRow> ReadAnimalRowsPostgres(NpgsqlConnection connection)
    {
        var list = new List<AnimalRow>();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            SELECT imported_at_utc, source_file, report_date::text, row_hash, row_json,
                   COALESCE(shelterluv_internal_id, '')
            FROM animals ORDER BY id
            """;
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new AnimalRow
            {
                ImportedAtUtc = r.GetFieldValue<DateTime>(0).ToUniversalTime().ToString("O"),
                SourceFile = r.IsDBNull(1) ? null : r.GetString(1),
                ReportDate = r.IsDBNull(2) ? null : r.GetString(2),
                RowHash = r.GetString(3),
                RowJson = r.GetString(4),
                ShelterluvInternalId = r.GetString(5) is { Length: > 0 } s ? s : null
            });
        }

        return list;
    }

    private static List<ReportRow> ReadReportRowsPostgres(NpgsqlConnection connection, string table)
    {
        var list = new List<ReportRow>();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = $@"
            SELECT imported_at_utc, source_file, row_hash, row_json, report_date::text
            FROM {table} ORDER BY id";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new ReportRow
            {
                ImportedAtUtc = r.GetFieldValue<DateTime>(0).ToUniversalTime().ToString("O"),
                SourceFile = r.IsDBNull(1) ? null : r.GetString(1),
                RowHash = r.GetString(2),
                RowJson = r.GetString(3),
                ReportDate = r.GetString(4)
            });
        }

        return list;
    }

    private static void Exec(NpgsqlConnection c, NpgsqlTransaction tx, string sql)
    {
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private static void InsertAnimalsPostgres(NpgsqlConnection c, NpgsqlTransaction tx, List<AnimalRow> rows)
    {
        foreach (var row in rows)
        {
            using var ins = c.CreateCommand();
            ins.Transaction = tx;
            ins.CommandText = """
                INSERT INTO animals (imported_at_utc, source_file, report_date, row_hash, row_json, shelterluv_internal_id)
                VALUES (@i, @s, @rd, @h, @j, @p)
                """;
            ins.Parameters.AddWithValue("i", DateTime.Parse(row.ImportedAtUtc, null, System.Globalization.DateTimeStyles.RoundtripKind));
            ins.Parameters.AddWithValue("s", (object?)row.SourceFile ?? DBNull.Value);
            ins.Parameters.AddWithValue("rd", string.IsNullOrEmpty(row.ReportDate)
                ? DBNull.Value
                : DateOnly.Parse(row.ReportDate, System.Globalization.CultureInfo.InvariantCulture));
            ins.Parameters.AddWithValue("h", row.RowHash);
            ins.Parameters.AddWithValue("j", row.RowJson);
            ins.Parameters.AddWithValue("p", (object?)row.ShelterluvInternalId ?? DBNull.Value);
            ins.ExecuteNonQuery();
        }
    }

    private static void InsertReportsPostgres(NpgsqlConnection c, NpgsqlTransaction tx, string table, List<ReportRow> rows)
    {
        foreach (var row in rows)
        {
            using var ins = c.CreateCommand();
            ins.Transaction = tx;
            ins.CommandText = $"""
                INSERT INTO {table} (imported_at_utc, source_file, report_date, row_hash, row_json)
                VALUES (@i, @s, @r, @h, @j)
                """;
            ins.Parameters.AddWithValue("i", DateTime.Parse(row.ImportedAtUtc, null, System.Globalization.DateTimeStyles.RoundtripKind));
            ins.Parameters.AddWithValue("s", (object?)row.SourceFile ?? DBNull.Value);
            ins.Parameters.AddWithValue("r", DateOnly.Parse(row.ReportDate ?? throw new InvalidOperationException("Backup report row missing reportDate."), System.Globalization.CultureInfo.InvariantCulture));
            ins.Parameters.AddWithValue("h", row.RowHash);
            ins.Parameters.AddWithValue("j", row.RowJson);
            ins.ExecuteNonQuery();
        }
    }

    private static void InsertMetadataPostgres(NpgsqlConnection c, NpgsqlTransaction tx, IReadOnlyDictionary<string, string> metadata)
    {
        foreach (var kv in metadata)
        {
            using var ins = c.CreateCommand();
            ins.Transaction = tx;
            ins.CommandText = "INSERT INTO app_metadata (key, value) VALUES (@k, @v)";
            ins.Parameters.AddWithValue("k", kv.Key);
            ins.Parameters.AddWithValue("v", kv.Value);
            ins.ExecuteNonQuery();
        }
    }
}
