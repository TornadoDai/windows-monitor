using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using WinMon.Contracts.Config;
using WinMon.Contracts.Ipc;

namespace WinMon.Workers.Telemetry;

public sealed class TelemetryDatabase : IDisposable
{
    private readonly SqliteConnection _conn;
    private readonly object _dbLock = new();

    public TelemetryDatabase(string? dbPath = null)
    {
        var path = dbPath ?? Path.Combine(ConfigStore.GetConfigDirectory(), "telemetry.db");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        _conn = new SqliteConnection($"Data Source={path};Cache=Shared");
        _conn.Open();
        InitializeSchema();
    }

    private void InitializeSchema()
    {
        lock (_dbLock)
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = """
                PRAGMA journal_mode = WAL;
                PRAGMA synchronous = NORMAL;

                CREATE TABLE IF NOT EXISTS metrics_raw_1s (
                    ts_utc INTEGER NOT NULL,
                    metric_key TEXT NOT NULL,
                    target_id TEXT NOT NULL DEFAULT '',
                    val REAL NOT NULL,
                    PRIMARY KEY (ts_utc, metric_key, target_id)
                ) WITHOUT ROWID;

                CREATE TABLE IF NOT EXISTS metrics_rollup_1m (
                    ts_bucket_utc INTEGER NOT NULL,
                    metric_key TEXT NOT NULL,
                    target_id TEXT NOT NULL DEFAULT '',
                    val_avg REAL NOT NULL,
                    val_min REAL NOT NULL,
                    val_max REAL NOT NULL,
                    sample_count INTEGER NOT NULL,
                    PRIMARY KEY (ts_bucket_utc, metric_key, target_id)
                ) WITHOUT ROWID;

                CREATE TABLE IF NOT EXISTS metrics_rollup_1h (
                    ts_bucket_utc INTEGER NOT NULL,
                    metric_key TEXT NOT NULL,
                    target_id TEXT NOT NULL DEFAULT '',
                    val_avg REAL NOT NULL,
                    val_min REAL NOT NULL,
                    val_max REAL NOT NULL,
                    sample_count INTEGER NOT NULL,
                    PRIMARY KEY (ts_bucket_utc, metric_key, target_id)
                ) WITHOUT ROWID;

                CREATE TABLE IF NOT EXISTS app_usage_sessions (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    process_name TEXT NOT NULL,
                    exe_path TEXT NOT NULL,
                    window_title TEXT,
                    start_utc INTEGER NOT NULL,
                    end_utc INTEGER NOT NULL,
                    active_seconds INTEGER NOT NULL,
                    is_idle_split INTEGER NOT NULL DEFAULT 0
                );
                CREATE INDEX IF NOT EXISTS idx_app_usage_time ON app_usage_sessions(start_utc, process_name);

                CREATE TABLE IF NOT EXISTS alert_events (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    ts_utc INTEGER NOT NULL,
                    rule_id TEXT NOT NULL,
                    rule_name TEXT NOT NULL,
                    severity TEXT NOT NULL,
                    metric_key TEXT NOT NULL,
                    observed_val REAL NOT NULL,
                    threshold_val REAL NOT NULL,
                    actions_taken TEXT,
                    resolved_utc INTEGER
                );
                CREATE INDEX IF NOT EXISTS idx_alert_events_ts ON alert_events(ts_utc DESC);

                CREATE TABLE IF NOT EXISTS audit_logs (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    ts_utc INTEGER NOT NULL,
                    actor TEXT NOT NULL,
                    action_type TEXT NOT NULL,
                    target TEXT NOT NULL,
                    detail TEXT,
                    result TEXT NOT NULL
                );
                CREATE INDEX IF NOT EXISTS idx_audit_logs_ts ON audit_logs(ts_utc DESC);

                CREATE TABLE IF NOT EXISTS module_config (
                    module_id TEXT PRIMARY KEY,
                    enabled INTEGER NOT NULL,
                    sample_ms INTEGER NOT NULL,
                    config_json TEXT NOT NULL,
                    updated_utc INTEGER NOT NULL
                );
                """;
            cmd.ExecuteNonQuery();
        }
    }

    public List<string> GetTableNames()
    {
        lock (_dbLock)
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "SELECT name FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%' ORDER BY name;";
            using var reader = cmd.ExecuteReader();
            var list = new List<string>();
            while (reader.Read())
            {
                list.Add(reader.GetString(0));
            }
            return list;
        }
    }

    public void FlushBatch(IReadOnlyList<(long TsUtc, string Key, string Target, double Val)> batch)
    {
        if (batch.Count == 0) return;

        lock (_dbLock)
        {
            using var tx = _conn.BeginTransaction();
            using var cmd = _conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT OR REPLACE INTO metrics_raw_1s (ts_utc, metric_key, target_id, val)
                VALUES ($ts, $key, $target, $val);
                """;

            var pTs = cmd.Parameters.Add("$ts", SqliteType.Integer);
            var pKey = cmd.Parameters.Add("$key", SqliteType.Text);
            var pTarget = cmd.Parameters.Add("$target", SqliteType.Text);
            var pVal = cmd.Parameters.Add("$val", SqliteType.Real);

            foreach (var item in batch)
            {
                pTs.Value = item.TsUtc;
                pKey.Value = item.Key;
                pTarget.Value = item.Target;
                pVal.Value = item.Val;
                cmd.ExecuteNonQuery();
            }

            tx.Commit();
        }
    }

    public void RunRollupAndRetention(int rawHours, int rollup1mDays, long? referenceNowUtcSec = null)
    {
        var nowSec = referenceNowUtcSec ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var rawCutoff = nowSec - Math.Max(1, rawHours) * 3600L;
        var rollup1mCutoff = nowSec - Math.Max(1, rollup1mDays) * 86400L;

        lock (_dbLock)
        {
            using var tx = _conn.BeginTransaction();

            using (var cmd = _conn.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = """
                    INSERT OR REPLACE INTO metrics_rollup_1m (ts_bucket_utc, metric_key, target_id, val_avg, val_min, val_max, sample_count)
                    SELECT (ts_utc / 60) * 60 AS bucket, metric_key, target_id, AVG(val), MIN(val), MAX(val), COUNT(*)
                    FROM metrics_raw_1s
                    GROUP BY bucket, metric_key, target_id;

                    INSERT OR REPLACE INTO metrics_rollup_1h (ts_bucket_utc, metric_key, target_id, val_avg, val_min, val_max, sample_count)
                    SELECT (ts_bucket_utc / 3600) * 3600 AS hbucket,
                           metric_key,
                           target_id,
                           SUM(val_avg * sample_count) / SUM(sample_count),
                           MIN(val_min),
                           MAX(val_max),
                           SUM(sample_count)
                    FROM metrics_rollup_1m
                    GROUP BY hbucket, metric_key, target_id;

                    DELETE FROM metrics_raw_1s WHERE ts_utc < $rawCutoff;
                    DELETE FROM metrics_rollup_1m WHERE ts_bucket_utc < $m1Cutoff;
                    """;
                cmd.Parameters.AddWithValue("$rawCutoff", rawCutoff);
                cmd.Parameters.AddWithValue("$m1Cutoff", rollup1mCutoff);
                cmd.ExecuteNonQuery();
            }

            tx.Commit();

            using var ckpt = _conn.CreateCommand();
            ckpt.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
            ckpt.ExecuteNonQuery();
        }
    }

    public List<TelemetryPointDto> QueryHistory(string metricKey, string granularity, long fromUtcSec, long toUtcSec)
    {
        lock (_dbLock)
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = granularity switch
            {
                "1m" => """
                    SELECT ts_bucket_utc, val_avg, val_min, val_max
                    FROM metrics_rollup_1m
                    WHERE metric_key = $key AND ts_bucket_utc BETWEEN $from AND $to
                    ORDER BY ts_bucket_utc ASC;
                    """,
                "1h" => """
                    SELECT ts_bucket_utc, val_avg, val_min, val_max
                    FROM metrics_rollup_1h
                    WHERE metric_key = $key AND ts_bucket_utc BETWEEN $from AND $to
                    ORDER BY ts_bucket_utc ASC;
                    """,
                _ => """
                    SELECT ts_utc, val, val, val
                    FROM metrics_raw_1s
                    WHERE metric_key = $key AND ts_utc BETWEEN $from AND $to
                    ORDER BY ts_utc ASC;
                    """
            };

            cmd.Parameters.AddWithValue("$key", metricKey);
            cmd.Parameters.AddWithValue("$from", fromUtcSec);
            cmd.Parameters.AddWithValue("$to", toUtcSec);

            var list = new List<TelemetryPointDto>();
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                list.Add(new TelemetryPointDto(
                    reader.GetInt64(0),
                    reader.GetDouble(1),
                    reader.GetDouble(2),
                    reader.GetDouble(3)));
            }
            return list;
        }
    }

    public int Export(string format, string outputPath, long fromUtcSec, long toUtcSec)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
        var rows = new List<(long Ts, string Key, string Target, double Val)>();

        lock (_dbLock)
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = """
                SELECT ts_utc, metric_key, target_id, val
                FROM metrics_raw_1s
                WHERE ts_utc BETWEEN $from AND $to
                ORDER BY ts_utc ASC, metric_key ASC;
                """;
            cmd.Parameters.AddWithValue("$from", fromUtcSec);
            cmd.Parameters.AddWithValue("$to", toUtcSec);

            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                rows.Add((reader.GetInt64(0), reader.GetString(1), reader.GetString(2), reader.GetDouble(3)));
            }
        }

        if (string.Equals(format, "JSON", StringComparison.OrdinalIgnoreCase))
        {
            using var stream = File.Create(outputPath);
            using var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true });
            writer.WriteStartArray();
            foreach (var r in rows)
            {
                writer.WriteStartObject();
                writer.WriteNumber("tsUtc", r.Ts);
                writer.WriteString("metricKey", r.Key);
                writer.WriteString("targetId", r.Target);
                writer.WriteNumber("value", r.Val);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
        }
        else
        {
            var sb = new StringBuilder();
            sb.AppendLine("ts_utc,metric_key,target_id,value");
            foreach (var r in rows)
            {
                sb.Append(r.Ts.ToString(CultureInfo.InvariantCulture)).Append(',')
                  .Append(r.Key).Append(',')
                  .Append(r.Target).Append(',')
                  .AppendLine(r.Val.ToString("G", CultureInfo.InvariantCulture));
            }
            File.WriteAllText(outputPath, sb.ToString(), Encoding.UTF8);
        }

        return rows.Count;
    }

    public void Dispose() => _conn.Dispose();
}
