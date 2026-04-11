using System.Data;
using System.Globalization;
using System.Text.Json;
using AnimalTreatmentManager.Core;
using Npgsql;
using NpgsqlTypes;

namespace AnimalTreatmentManager.Storage;

public sealed class ShelterPostgresStore : IShelterDataStore
{
    public const int RetentionDays = ShelterStoreConstants.RetentionDays;

    private readonly NpgsqlConnection _connection;

    public ShelterPostgresStore(string connectionString)
    {
        var normalized = PostgresConnectionStringHelper.Normalize(connectionString);
        _connection = new NpgsqlConnection(normalized);
        _connection.Open();
    }

    public void Dispose() => _connection.Dispose();

    public static string TableName(ShelterDataset dataset) => ShelterStoreConstants.TableName(dataset);

    public void EnsureSchema()
    {
        // One statement per round-trip — avoids fragile batching with Supabase transaction pooler / PgBouncer.
        var statements = new[]
        {
            """
            CREATE TABLE IF NOT EXISTS animals (
              id BIGSERIAL PRIMARY KEY,
              imported_at_utc TIMESTAMPTZ NOT NULL,
              source_file TEXT,
              report_date DATE,
              row_hash TEXT NOT NULL,
              row_json TEXT NOT NULL,
              shelterluv_internal_id TEXT,
              CONSTRAINT uq_animals_row_hash UNIQUE (row_hash)
            )
            """,
            "ALTER TABLE animals ADD COLUMN IF NOT EXISTS report_date DATE",
            "CREATE INDEX IF NOT EXISTS idx_animals_imported ON animals(imported_at_utc)",
            "CREATE INDEX IF NOT EXISTS idx_animals_report_date ON animals(report_date)",
            """
            CREATE TABLE IF NOT EXISTS procedures (
              id BIGSERIAL PRIMARY KEY,
              imported_at_utc TIMESTAMPTZ NOT NULL,
              source_file TEXT,
              report_date DATE NOT NULL,
              row_hash TEXT NOT NULL,
              row_json TEXT NOT NULL,
              CONSTRAINT uq_procedures_row_hash UNIQUE (row_hash)
            )
            """,
            "CREATE INDEX IF NOT EXISTS idx_procedures_report_date ON procedures(report_date)",
            """
            CREATE TABLE IF NOT EXISTS treatments (
              id BIGSERIAL PRIMARY KEY,
              imported_at_utc TIMESTAMPTZ NOT NULL,
              source_file TEXT,
              report_date DATE NOT NULL,
              row_hash TEXT NOT NULL,
              row_json TEXT NOT NULL,
              CONSTRAINT uq_treatments_row_hash UNIQUE (row_hash)
            )
            """,
            "CREATE INDEX IF NOT EXISTS idx_treatments_report_date ON treatments(report_date)",
            """
            CREATE TABLE IF NOT EXISTS vaccines (
              id BIGSERIAL PRIMARY KEY,
              imported_at_utc TIMESTAMPTZ NOT NULL,
              source_file TEXT,
              report_date DATE NOT NULL,
              row_hash TEXT NOT NULL,
              row_json TEXT NOT NULL,
              CONSTRAINT uq_vaccines_row_hash UNIQUE (row_hash)
            )
            """,
            "CREATE INDEX IF NOT EXISTS idx_vaccines_report_date ON vaccines(report_date)",
            """
            CREATE TABLE IF NOT EXISTS app_metadata (
              key TEXT PRIMARY KEY,
              value TEXT NOT NULL
            )
            """,
            """
            CREATE TABLE IF NOT EXISTS treatment_conditions (
              id BIGSERIAL PRIMARY KEY,
              treatment_name TEXT NOT NULL,
              conditions JSONB NOT NULL DEFAULT '[]',
              updated_at TIMESTAMPTZ NOT NULL DEFAULT now(),
              CONSTRAINT uq_treatment_conditions_name UNIQUE (treatment_name)
            )
            """,
            """
            CREATE TABLE IF NOT EXISTS condition_schedule (
              id BIGSERIAL PRIMARY KEY,
              condition_name TEXT NOT NULL,
              weeks_until_next INT NOT NULL DEFAULT 12,
              updated_at TIMESTAMPTZ NOT NULL DEFAULT now(),
              CONSTRAINT uq_condition_schedule_name UNIQUE (condition_name)
            )
            """
        };

        foreach (var sql in statements)
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = sql;
            cmd.CommandTimeout = 120;
            cmd.ExecuteNonQuery();
        }
    }

    public void ReplaceAnimalsFromShelterluvApi(string apiKey, string? animalUrlPrefix = null)
    {
        var animals = ShelterluvAnimalsApiClient.FetchAllPublishable(apiKey);
        var utc = DateTime.UtcNow;
        var reportDate = DateOnly.FromDateTime(utc);
        const string source = "Shelterluv API publishable";

        using var tx = _connection.BeginTransaction();
        using (var del = _connection.CreateCommand())
        {
            del.Transaction = tx;
            del.CommandText = "DELETE FROM animals";
            del.ExecuteNonQuery();
        }

        foreach (var dto in animals)
        {
            var map = ShelterluvAnimalsApiClient.ToPopulationDictionary(dto, animalUrlPrefix);
            if (!map.TryGetValue(ShelterluvPopulationFields.AnimalId, out var aid) || string.IsNullOrWhiteSpace(aid))
                continue;

            map.TryGetValue(ShelterluvPopulationFields.ProfileId, out var profileSlug);
            profileSlug = (profileSlug ?? "").Trim();
            var hash = TreatmentRowHasher.ComputeRowHashFromStringMap(map);
            var json = TreatmentRowHasher.StringMapToJson(map);
            using var ins = _connection.CreateCommand();
            ins.Transaction = tx;
            ins.CommandText =
                "INSERT INTO animals (imported_at_utc, source_file, report_date, row_hash, row_json, shelterluv_internal_id) VALUES (@i,@s,@rd,@h,@j,@p)";
            ins.Parameters.AddWithValue("i", utc);
            ins.Parameters.AddWithValue("s", source);
            ins.Parameters.AddWithValue("rd", reportDate);
            ins.Parameters.AddWithValue("h", hash);
            ins.Parameters.AddWithValue("j", json);
            ins.Parameters.AddWithValue("p", string.IsNullOrEmpty(profileSlug) ? DBNull.Value : profileSlug);
            ins.ExecuteNonQuery();
        }

        tx.Commit();

        SetAppMetadata(AppMetadataKeys.LastAnimalsReportDate, reportDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
    }

    public int PruneOlderThan(ShelterDataset dataset, DateOnly endDate)
    {
        if (dataset == ShelterDataset.Animals)
            return 0;

        var cutoff = endDate.AddDays(-RetentionDays);
        var table = TableName(dataset);
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = $"DELETE FROM {table} WHERE report_date < @cutoff";
        cmd.Parameters.AddWithValue("cutoff", cutoff);
        return (int)cmd.ExecuteNonQuery();
    }

    public DateOnly? GetMaxReportDate(ShelterDataset dataset)
    {
        var table = TableName(dataset);
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = $"SELECT MAX(report_date) FROM {table}";
        var r = cmd.ExecuteScalar();
        if (r == null || r is DBNull)
            return null;
        if (r is DateOnly d)
            return d;
        if (r is DateTime dt)
            return DateOnly.FromDateTime(dt);
        var s = Convert.ToString(r);
        if (string.IsNullOrWhiteSpace(s))
            return null;
        return DateOnly.Parse(s, CultureInfo.InvariantCulture);
    }

    public DateOnly GetSuggestedStartDate(ShelterDataset dataset, DateOnly endDate) =>
        GetMaxReportDate(dataset) ?? endDate.AddDays(-RetentionDays);

    public DateOnly GetIncrementalStartDate(ShelterDataset dataset, DateOnly endDate, int overlapDays)
    {
        var baseStart = GetSuggestedStartDate(dataset, endDate);
        var withOverlap = baseStart.AddDays(-overlapDays);
        var floor = endDate.AddDays(-RetentionDays);
        return withOverlap < floor ? floor : withOverlap;
    }

    public void ReplaceAnimalsFromExcel(string xlsxPath)
    {
        var data = ExcelFirstSheetReader.ReadToDataTable(xlsxPath);
        var label = Path.GetFileName(xlsxPath);
        var utc = DateTime.UtcNow;
        var reportDate = AnimalsReportDateResolver.ResolveFromSheet(data, xlsxPath);

        // Detect the Animal ID column — the Shelterluv population report uses "Animal ID"
        // with the full formatted slug (e.g. "TXHH-A-561"), which is the profile URL segment.
        var colNames = data.Columns.Cast<DataColumn>().Select(c => c.ColumnName).ToList();
        var animalIdCol = colNames.FirstOrDefault(c =>
            string.Equals(c, "Animal ID", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(c, "Animal Id", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(c, "AnimalID", StringComparison.OrdinalIgnoreCase));

        using var tx = _connection.BeginTransaction();
        using (var del = _connection.CreateCommand())
        {
            del.Transaction = tx;
            del.CommandText = "DELETE FROM animals";
            del.ExecuteNonQuery();
        }

        foreach (DataRow row in data.Rows)
        {
            var hash = TreatmentRowHasher.ComputeRowHash(row);
            var json = TreatmentRowHasher.RowToJson(row);
            var profileSlug = animalIdCol != null ? (row[animalIdCol]?.ToString()?.Trim() ?? "") : "";
            using var ins = _connection.CreateCommand();
            ins.Transaction = tx;
            ins.CommandText =
                "INSERT INTO animals (imported_at_utc, source_file, report_date, row_hash, row_json, shelterluv_internal_id) VALUES (@i,@s,@rd,@h,@j,@p)";
            ins.Parameters.AddWithValue("i", utc);
            ins.Parameters.AddWithValue("s", label);
            ins.Parameters.AddWithValue("rd", reportDate);
            ins.Parameters.AddWithValue("h", hash);
            ins.Parameters.AddWithValue("j", json);
            ins.Parameters.AddWithValue("p", string.IsNullOrEmpty(profileSlug) ? DBNull.Value : profileSlug);
            ins.ExecuteNonQuery();
        }

        tx.Commit();

        SetAppMetadata(AppMetadataKeys.LastAnimalsReportDate, reportDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
    }

    public (int Inserted, int SkippedNoDate) MergeReportFromExcel(ShelterDataset dataset, string xlsxPath)
    {
        if (dataset == ShelterDataset.Animals)
            throw new ArgumentException("Use ReplaceAnimalsFromExcel for animals.", nameof(dataset));

        var data = ExcelFirstSheetReader.ReadToDataTable(xlsxPath);
        var colNames = data.Columns.Cast<DataColumn>().Select(c => c.ColumnName).ToList();
        var dateCol = TreatmentSchemaHints.FindDateColumn(colNames)
            ?? throw new InvalidOperationException($"Could not detect a date column in {Path.GetFileName(xlsxPath)}. Columns: {string.Join(", ", colNames)}");

        var label = Path.GetFileName(xlsxPath);
        var utc = DateTime.UtcNow;
        var table = TableName(dataset);
        var inserted = 0;
        var skipped = 0;

        using var tx = _connection.BeginTransaction();
        foreach (DataRow row in data.Rows)
        {
            var rd = TreatmentDateParsing.ParseReportDateOnly(row[dateCol]?.ToString());
            if (!rd.HasValue)
            {
                skipped++;
                continue;
            }

            var hash = TreatmentRowHasher.ComputeRowHash(row);
            var json = TreatmentRowHasher.RowToJson(row);

            using var ins = _connection.CreateCommand();
            ins.Transaction = tx;
            ins.CommandText = $"""
                INSERT INTO {table} (imported_at_utc, source_file, report_date, row_hash, row_json)
                VALUES (@i,@s,@r,@h,@j)
                ON CONFLICT (row_hash) DO NOTHING
                """;
            ins.Parameters.AddWithValue("i", utc);
            ins.Parameters.AddWithValue("s", label);
            ins.Parameters.AddWithValue("r", rd.Value);
            ins.Parameters.AddWithValue("h", hash);
            ins.Parameters.AddWithValue("j", json);
            inserted += ins.ExecuteNonQuery();
        }

        tx.Commit();
        return (inserted, skipped);
    }

    public DataTable LoadRowJsonTable(ShelterDataset dataset)
    {
        if (dataset == ShelterDataset.Animals)
            return LoadAnimalsTableWithProfileId();
        var sql = dataset switch
        {
            ShelterDataset.Procedures => "SELECT row_json FROM procedures ORDER BY id",
            ShelterDataset.Treatments => "SELECT row_json FROM treatments ORDER BY id",
            ShelterDataset.Vaccines => "SELECT row_json FROM vaccines ORDER BY id",
            _ => throw new ArgumentOutOfRangeException(nameof(dataset))
        };
        return LoadDataTableFromRowJson(sql);
    }

    private DataTable LoadAnimalsTableWithProfileId()
    {
        var rows = new List<Dictionary<string, string>>();
        using (var cmd = _connection.CreateCommand())
        {
            cmd.CommandText = "SELECT row_json, shelterluv_internal_id FROM animals ORDER BY id";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                if (reader.IsDBNull(0)) continue;
                var json = reader.GetString(0);
                var dict = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
                if (dict == null || dict.Count == 0) continue;
                if (!reader.IsDBNull(1))
                {
                    var profileCol = reader.GetString(1);
                    if (!string.IsNullOrWhiteSpace(profileCol))
                        dict[ShelterluvPopulationFields.ProfileId] = profileCol.Trim();
                }
                rows.Add(dict);
            }
        }

        var colOrder = new List<string>();
        var colSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var dict in rows)
        {
            foreach (var k in dict.Keys)
            {
                if (colSet.Add(k))
                    colOrder.Add(k);
            }
        }

        var table = new DataTable();
        foreach (var c in colOrder)
            table.Columns.Add(c, typeof(string));

        foreach (var dict in rows)
        {
            var row = table.NewRow();
            foreach (var c in colOrder)
                row[c] = dict.TryGetValue(c, out var v) ? v : "";
            table.Rows.Add(row);
        }

        return table;
    }

    public DateTime? GetLatestImportedAtUtc(ShelterDataset dataset)
    {
        var table = TableName(dataset);
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = $"SELECT MAX(imported_at_utc) FROM {table}";
        var r = cmd.ExecuteScalar();
        if (r == null || r is DBNull) return null;
        if (r is DateTime dt)
            return DateTime.SpecifyKind(dt, DateTimeKind.Utc);
        return null;
    }

    private DataTable LoadDataTableFromRowJson(string sql)
    {
        var rows = new List<Dictionary<string, string>>();
        using (var cmd = _connection.CreateCommand())
        {
            cmd.CommandText = sql;
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                if (reader.IsDBNull(0)) continue;
                var json = reader.GetString(0);
                var dict = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
                if (dict == null || dict.Count == 0) continue;
                rows.Add(dict);
            }
        }

        var colOrder = new List<string>();
        var colSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var dict in rows)
        {
            foreach (var k in dict.Keys)
            {
                if (colSet.Add(k))
                    colOrder.Add(k);
            }
        }

        var table = new DataTable();
        foreach (var c in colOrder)
            table.Columns.Add(c, typeof(string));

        foreach (var dict in rows)
        {
            var row = table.NewRow();
            foreach (var c in colOrder)
                row[c] = dict.TryGetValue(c, out var v) ? v : "";
            table.Rows.Add(row);
        }

        return table;
    }

    public string? GetAppMetadata(string key)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT value FROM app_metadata WHERE key = @k";
        cmd.Parameters.AddWithValue("k", key);
        var r = cmd.ExecuteScalar();
        return r == null || r is DBNull ? null : Convert.ToString(r);
    }

    public void SetAppMetadata(string key, string value)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO app_metadata (key, value) VALUES (@k, @v)
            ON CONFLICT (key) DO UPDATE SET value = EXCLUDED.value
            """;
        cmd.Parameters.AddWithValue("k", key);
        cmd.Parameters.AddWithValue("v", value);
        cmd.ExecuteNonQuery();
    }

    public void ExportBackup(string filePath, string? kind = null)
    {
        var doc = ShelterBackupSerializer.ReadFromPostgres(_connection);
        doc.CreatedUtc = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
        doc.Kind = kind;
        ShelterBackupSerializer.WriteToFile(filePath, doc);
    }

    public void ImportBackup(string filePath)
    {
        EnsureSchema();
        var doc = ShelterBackupSerializer.ReadFromFile(filePath);
        ShelterBackupSerializer.WriteToPostgres(_connection, doc);
    }

    // ── Treatment conditions ─────────────────────────────────────────────────

    public Dictionary<string, List<string>> LoadTreatmentConditions()
    {
        var result = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT treatment_name, conditions FROM treatment_conditions ORDER BY treatment_name";
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            var name = reader.GetString(0);
            var condJson = reader.GetString(1);
            var conds = JsonSerializer.Deserialize<List<string>>(condJson) ?? new List<string>();
            result[name] = conds;
        }
        return result;
    }

    public Dictionary<string, int> LoadConditionScheduleWeeks()
    {
        var result = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT condition_name, weeks_until_next FROM condition_schedule ORDER BY condition_name";
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
            result[reader.GetString(0)] = reader.GetInt32(1);
        return result;
    }

    public void SaveTreatmentConditions(Dictionary<string, List<string>> conditions)
    {
        using var tx = _connection.BeginTransaction();
        using (var del = _connection.CreateCommand())
        {
            del.Transaction = tx;
            del.CommandText = "DELETE FROM treatment_conditions";
            del.ExecuteNonQuery();
        }
        foreach (var kv in conditions)
        {
            using var ins = _connection.CreateCommand();
            ins.Transaction = tx;
            ins.CommandText =
                "INSERT INTO treatment_conditions (treatment_name, conditions, updated_at) VALUES (@n, @c, now())";
            ins.Parameters.AddWithValue("@n", kv.Key);
            ins.Parameters.Add(new NpgsqlParameter("@c", NpgsqlDbType.Jsonb)
            {
                Value = JsonSerializer.Serialize(kv.Value)
            });
            ins.ExecuteNonQuery();
        }
        tx.Commit();
    }

    public void SaveConditionScheduleWeeks(Dictionary<string, int> weeks)
    {
        using var tx = _connection.BeginTransaction();
        using (var del = _connection.CreateCommand())
        {
            del.Transaction = tx;
            del.CommandText = "DELETE FROM condition_schedule";
            del.ExecuteNonQuery();
        }
        foreach (var kv in weeks)
        {
            using var ins = _connection.CreateCommand();
            ins.Transaction = tx;
            ins.CommandText =
                "INSERT INTO condition_schedule (condition_name, weeks_until_next, updated_at) VALUES (@n, @w, now())";
            ins.Parameters.AddWithValue("@n", kv.Key);
            ins.Parameters.AddWithValue("@w", kv.Value);
            ins.ExecuteNonQuery();
        }
        tx.Commit();
    }

    public void SeedTreatmentConditionsIfEmpty(
        Dictionary<string, List<string>> conditions,
        Dictionary<string, int> weeks)
    {
        // Check both tables; seed only if both are empty.
        using var checkCmd = _connection.CreateCommand();
        checkCmd.CommandText =
            "SELECT (SELECT COUNT(*) FROM treatment_conditions) + (SELECT COUNT(*) FROM condition_schedule)";
        var total = Convert.ToInt64(checkCmd.ExecuteScalar() ?? 0L);
        if (total > 0) return;

        SaveTreatmentConditions(conditions);
        SaveConditionScheduleWeeks(weeks);
    }
}
