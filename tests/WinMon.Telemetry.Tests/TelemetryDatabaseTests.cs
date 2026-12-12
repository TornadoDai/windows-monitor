using WinMon.Workers.Telemetry;
using Xunit;

namespace WinMon.Telemetry.Tests;

public sealed class TelemetryDatabaseTests
{
    [Fact]
    public void Schema_Rollup_Retention_And_Export_WorkEndToEnd()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"WinMonTelemetryTest_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var dbPath = Path.Combine(tempDir, "telemetry.db");

        try
        {
            using var db = new TelemetryDatabase(dbPath);
            var tables = db.GetTableNames();
            Assert.Contains("metrics_raw_1s", tables);
            Assert.Contains("metrics_rollup_1m", tables);
            Assert.Contains("metrics_rollup_1h", tables);
            Assert.Contains("app_usage_sessions", tables);
            Assert.Contains("alert_events", tables);
            Assert.Contains("audit_logs", tables);
            Assert.Contains("module_config", tables);

            // Insert 3 raw samples inside the same minute bucket, plus 1 expired sample (30h ago)
            var nowSec = 1_800_000_000L; // aligned multiple of 3600
            var expiredTs = nowSec - (30 * 3600L);
            db.FlushBatch(
            [
                (expiredTs, "cpu.total", "total", 10.0),
                (nowSec + 1, "cpu.total", "total", 20.0),
                (nowSec + 2, "cpu.total", "total", 40.0),
                (nowSec + 3, "cpu.total", "total", 60.0)
            ]);

            db.RunRollupAndRetention(rawHours: 24, rollup1mDays: 30, referenceNowUtcSec: nowSec + 10);

            var rawPts = db.QueryHistory("cpu.total", "1s", 0, nowSec + 10);
            Assert.Equal(3, rawPts.Count); // Expired sample pruned!

            var m1Pts = db.QueryHistory("cpu.total", "1m", nowSec, nowSec + 60);
            Assert.Single(m1Pts);
            Assert.Equal(40.0, m1Pts[0].AvgValue, 1);
            Assert.Equal(20.0, m1Pts[0].MinValue, 1);
            Assert.Equal(60.0, m1Pts[0].MaxValue, 1);

            var h1Pts = db.QueryHistory("cpu.total", "1h", nowSec, nowSec + 3600);
            Assert.Single(h1Pts);
            Assert.Equal(40.0, h1Pts[0].AvgValue, 1);

            var csvPath = Path.Combine(tempDir, "export.csv");
            var jsonPath = Path.Combine(tempDir, "export.json");
            Assert.Equal(3, db.Export("CSV", csvPath, 0, nowSec + 10));
            Assert.Equal(3, db.Export("JSON", jsonPath, 0, nowSec + 10));
            Assert.Contains("cpu.total", File.ReadAllText(csvPath));
            Assert.Contains("cpu.total", File.ReadAllText(jsonPath));
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            Directory.Delete(tempDir, recursive: true);
        }
    }
}
