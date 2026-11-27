using System.Globalization;
using System.Text;
using Microsoft.Data.Sqlite;
using NetPulse.Core.Models;
using NetPulse.Core.Utilities;

namespace NetPulse.Core.Data;

public interface IHistoryRepository : IDisposable
{
    string DatabasePath { get; }
    void Initialize();
    void RecordSample(SpeedMeasurement measurement, bool recordHistory);
    void CompactAndCleanup(int retentionDays);
    HistoryQueryResult QueryHistory(HistoryPeriod period, string? adapterKey, int maxPoints = 240);
    UsageSummary GetUsageSummary(string? adapterKey, bool isCombined, long sessionRx, long sessionTx);
    IReadOnlyList<DailyUsageRecord> GetDailyUsage(int days, string? adapterKey);
    (double PeakDownloadBps, double PeakUploadBps) GetAllTimePeaks(string? adapterKey);
    void ResetTodayUsage(string? adapterKey);
    void ClearHistory();
    void ExportHistoryCsv(string filePath, HistoryPeriod period, string? adapterKey);
    void ExportUsageCsv(string filePath, string? adapterKey);
}

public sealed class SqliteHistoryRepository : IHistoryRepository
{
    private readonly string _connectionString;
    private readonly IAppLogger _logger;
    private readonly object _gate = new();
    private int _samplesSinceMaintenance;

    public string DatabasePath { get; }

    public SqliteHistoryRepository(string databasePath, IAppLogger logger)
    {
        DatabasePath = databasePath;
        _logger = logger;
        var dir = Path.GetDirectoryName(databasePath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared
        }.ToString();
    }

    public void Initialize()
    {
        lock (_gate)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                PRAGMA journal_mode=WAL;
                PRAGMA synchronous=NORMAL;

                CREATE TABLE IF NOT EXISTS speed_samples (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    ts INTEGER NOT NULL,
                    adapter_key TEXT NOT NULL,
                    dl_bps REAL NOT NULL,
                    ul_bps REAL NOT NULL,
                    granularity INTEGER NOT NULL DEFAULT 0
                );

                CREATE INDEX IF NOT EXISTS idx_speed_samples_ts_adapter
                    ON speed_samples(ts, adapter_key, granularity);

                CREATE INDEX IF NOT EXISTS idx_speed_samples_granularity_ts
                    ON speed_samples(granularity, ts);

                CREATE TABLE IF NOT EXISTS daily_usage (
                    date_key TEXT NOT NULL,
                    adapter_key TEXT NOT NULL,
                    rx_bytes INTEGER NOT NULL DEFAULT 0,
                    tx_bytes INTEGER NOT NULL DEFAULT 0,
                    PRIMARY KEY (date_key, adapter_key)
                );

                CREATE TABLE IF NOT EXISTS monthly_usage (
                    month_key TEXT NOT NULL,
                    adapter_key TEXT NOT NULL,
                    rx_bytes INTEGER NOT NULL DEFAULT 0,
                    tx_bytes INTEGER NOT NULL DEFAULT 0,
                    PRIMARY KEY (month_key, adapter_key)
                );

                CREATE TABLE IF NOT EXISTS peak_records (
                    adapter_key TEXT PRIMARY KEY,
                    peak_dl_bps REAL NOT NULL DEFAULT 0,
                    peak_ul_bps REAL NOT NULL DEFAULT 0
                );
                """;
            cmd.ExecuteNonQuery();
        }
        _logger.Info($"SQLite history database initialized at {DatabasePath}.");
    }

    public void RecordSample(SpeedMeasurement m, bool recordHistory)
    {
        if (m.AdapterKey == "none") return;

        lock (_gate)
        {
            try
            {
                using var conn = OpenConnection();
                using var tx = conn.BeginTransaction();

                if (recordHistory)
                {
                    using var insertSample = conn.CreateCommand();
                    insertSample.Transaction = tx;
                    insertSample.CommandText = """
                        INSERT INTO speed_samples (ts, adapter_key, dl_bps, ul_bps, granularity)
                        VALUES ($ts, $adapter, $dl, $ul, 0);
                        """;
                    insertSample.Parameters.AddWithValue("$ts", m.Timestamp.ToUnixTimeSeconds());
                    insertSample.Parameters.AddWithValue("$adapter", m.AdapterKey);
                    insertSample.Parameters.AddWithValue("$dl", m.DownloadBytesPerSec);
                    insertSample.Parameters.AddWithValue("$ul", m.UploadBytesPerSec);
                    insertSample.ExecuteNonQuery();

                    // Preserve all-time peak speeds until manually reset
                    using var upsertPeak = conn.CreateCommand();
                    upsertPeak.Transaction = tx;
                    upsertPeak.CommandText = """
                        INSERT INTO peak_records (adapter_key, peak_dl_bps, peak_ul_bps)
                        VALUES ($adapter, $dl, $ul)
                        ON CONFLICT(adapter_key) DO UPDATE SET
                            peak_dl_bps = MAX(peak_dl_bps, excluded.peak_dl_bps),
                            peak_ul_bps = MAX(peak_ul_bps, excluded.peak_ul_bps);
                        """;
                    upsertPeak.Parameters.AddWithValue("$adapter", m.AdapterKey);
                    upsertPeak.Parameters.AddWithValue("$dl", m.DownloadBytesPerSec);
                    upsertPeak.Parameters.AddWithValue("$ul", m.UploadBytesPerSec);
                    upsertPeak.ExecuteNonQuery();
                }

                if (m.DeltaBytesReceived > 0 || m.DeltaBytesSent > 0)
                {
                    var localDt = m.Timestamp.LocalDateTime;
                    var dateKey = localDt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                    var monthKey = localDt.ToString("yyyy-MM", CultureInfo.InvariantCulture);

                    using var upsertDaily = conn.CreateCommand();
                    upsertDaily.Transaction = tx;
                    upsertDaily.CommandText = """
                        INSERT INTO daily_usage (date_key, adapter_key, rx_bytes, tx_bytes)
                        VALUES ($date, $adapter, $rx, $tx)
                        ON CONFLICT(date_key, adapter_key) DO UPDATE SET
                            rx_bytes = rx_bytes + excluded.rx_bytes,
                            tx_bytes = tx_bytes + excluded.tx_bytes;
                        """;
                    upsertDaily.Parameters.AddWithValue("$date", dateKey);
                    upsertDaily.Parameters.AddWithValue("$adapter", m.AdapterKey);
                    upsertDaily.Parameters.AddWithValue("$rx", m.DeltaBytesReceived);
                    upsertDaily.Parameters.AddWithValue("$tx", m.DeltaBytesSent);
                    upsertDaily.ExecuteNonQuery();

                    using var upsertMonthly = conn.CreateCommand();
                    upsertMonthly.Transaction = tx;
                    upsertMonthly.CommandText = """
                        INSERT INTO monthly_usage (month_key, adapter_key, rx_bytes, tx_bytes)
                        VALUES ($month, $adapter, $rx, $tx)
                        ON CONFLICT(month_key, adapter_key) DO UPDATE SET
                            rx_bytes = rx_bytes + excluded.rx_bytes,
                            tx_bytes = tx_bytes + excluded.tx_bytes;
                        """;
                    upsertMonthly.Parameters.AddWithValue("$month", monthKey);
                    upsertMonthly.Parameters.AddWithValue("$adapter", m.AdapterKey);
                    upsertMonthly.Parameters.AddWithValue("$rx", m.DeltaBytesReceived);
                    upsertMonthly.Parameters.AddWithValue("$tx", m.DeltaBytesSent);
                    upsertMonthly.ExecuteNonQuery();
                }

                tx.Commit();
                _samplesSinceMaintenance++;
            }
            catch (Exception ex)
            {
                _logger.Error("Failed to record speed sample to SQLite.", ex);
            }
        }
    }

    public bool ShouldRunMaintenance() => _samplesSinceMaintenance >= 300;

    /// <summary>
    /// Smart retention &amp; rollup:
    /// - Keep detailed samples (granularity=0) for 24 hours.
    /// - Roll up older samples into hourly records (granularity=1) for 7 days.
    /// - Roll up older hourly records into daily records (granularity=2) up to retentionDays (0 = Unlimited).
    /// - Preserve monthly_usage for 12 months (or longer if Unlimited).
    /// - Preserve peak_records until manual reset.
    /// </summary>
    public void CompactAndCleanup(int retentionDays)
    {
        lock (_gate)
        {
            _samplesSinceMaintenance = 0;
            try
            {
                var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                var rawCutoff = now - 24 * 3600;             // 24 hours detailed
                var hourlyCutoff = now - 7L * 86400;         // 7 days hourly

                using var conn = OpenConnection();
                using var tx = conn.BeginTransaction();

                // 1. Roll up raw (0) older than 24h into hourly buckets (1)
                ExecuteNonQuery(conn, tx, """
                    INSERT INTO speed_samples (ts, adapter_key, dl_bps, ul_bps, granularity)
                    SELECT (ts / 3600) * 3600, adapter_key, AVG(dl_bps), AVG(ul_bps), 1
                    FROM speed_samples
                    WHERE granularity = 0 AND ts < $cutoff
                    GROUP BY (ts / 3600), adapter_key;
                    DELETE FROM speed_samples WHERE granularity = 0 AND ts < $cutoff;
                    """, ("$cutoff", rawCutoff));

                // 2. Roll up hourly (1) older than 7 days into daily buckets (2)
                ExecuteNonQuery(conn, tx, """
                    INSERT INTO speed_samples (ts, adapter_key, dl_bps, ul_bps, granularity)
                    SELECT (ts / 86400) * 86400, adapter_key, AVG(dl_bps), AVG(ul_bps), 2
                    FROM speed_samples
                    WHERE granularity = 1 AND ts < $cutoff
                    GROUP BY (ts / 86400), adapter_key;
                    DELETE FROM speed_samples WHERE granularity = 1 AND ts < $cutoff;
                    """, ("$cutoff", hourlyCutoff));

                // 3. Clean expired records only when retentionDays > 0 (0 = Unlimited)
                if (retentionDays > 0)
                {
                    var retentionCutoff = now - (long)retentionDays * 86400;
                    ExecuteNonQuery(conn, tx, """
                        DELETE FROM speed_samples WHERE ts < $cutoff;
                        """, ("$cutoff", retentionCutoff));

                    var minDateKey = DateTime.Now.AddDays(-retentionDays).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                    ExecuteNonQuery(conn, tx, """
                        DELETE FROM daily_usage WHERE date_key < $minDate;
                        """, ("$minDate", minDateKey));

                    // Preserve monthly usage summaries for at least 12 months
                    var minMonthKey = DateTime.Now.AddMonths(-12).ToString("yyyy-MM", CultureInfo.InvariantCulture);
                    ExecuteNonQuery(conn, tx, """
                        DELETE FROM monthly_usage WHERE month_key < $minMonth;
                        """, ("$minMonth", minMonthKey));
                }

                tx.Commit();
            }
            catch (Exception ex)
            {
                _logger.Error("Failed to compact/cleanup SQLite history.", ex);
            }
        }
    }

    public HistoryQueryResult QueryHistory(HistoryPeriod period, string? adapterKey, int maxPoints = 240)
    {
        var now = DateTimeOffset.UtcNow;
        var span = period switch
        {
            HistoryPeriod.LastHour => TimeSpan.FromHours(1),
            HistoryPeriod.Last24Hours => TimeSpan.FromHours(24),
            HistoryPeriod.Last7Days => TimeSpan.FromDays(7),
            HistoryPeriod.Last30Days => TimeSpan.FromDays(30),
            _ => TimeSpan.FromHours(1)
        };

        long startTs = (now - span).ToUnixTimeSeconds();
        long bucketSeconds = Math.Max(1, (long)span.TotalSeconds / Math.Max(20, maxPoints));

        var points = new List<SpeedSamplePoint>();
        double peakDl = 0, peakUl = 0, sumDl = 0, sumUl = 0;

        lock (_gate)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            var filter = string.IsNullOrWhiteSpace(adapterKey) ? "" : "AND adapter_key = $adapter";
            cmd.CommandText = $"""
                SELECT (ts / $bucket) * $bucket AS bucket_ts,
                       AVG(dl_bps) AS avg_dl,
                       AVG(ul_bps) AS avg_ul,
                       MAX(dl_bps) AS max_dl,
                       MAX(ul_bps) AS max_ul
                FROM speed_samples
                WHERE ts >= $start {filter}
                GROUP BY (ts / $bucket)
                ORDER BY bucket_ts ASC;
                """;
            cmd.Parameters.AddWithValue("$bucket", bucketSeconds);
            cmd.Parameters.AddWithValue("$start", startTs);
            if (!string.IsNullOrWhiteSpace(adapterKey))
            {
                cmd.Parameters.AddWithValue("$adapter", adapterKey);
            }

            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                long ts = reader.GetInt64(0);
                double avgDl = reader.GetDouble(1);
                double avgUl = reader.GetDouble(2);
                double maxDl = reader.GetDouble(3);
                double maxUl = reader.GetDouble(4);

                points.Add(new SpeedSamplePoint(
                    DateTimeOffset.FromUnixTimeSeconds(ts).ToLocalTime(),
                    avgDl,
                    avgUl));

                if (maxDl > peakDl) peakDl = maxDl;
                if (maxUl > peakUl) peakUl = maxUl;
                sumDl += avgDl;
                sumUl += avgUl;
            }
        }

        double totalAvgDl = points.Count > 0 ? sumDl / points.Count : 0;
        double totalAvgUl = points.Count > 0 ? sumUl / points.Count : 0;

        return new HistoryQueryResult(period, points, peakDl, peakUl, totalAvgDl, totalAvgUl);
    }

    public UsageSummary GetUsageSummary(string? adapterKey, bool isCombined, long sessionRx, long sessionTx)
    {
        var todayKey = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var monthKey = DateTime.Now.ToString("yyyy-MM", CultureInfo.InvariantCulture);

        long todayRx = 0, todayTx = 0, monthRx = 0, monthTx = 0;

        lock (_gate)
        {
            using var conn = OpenConnection();
            var filter = string.IsNullOrWhiteSpace(adapterKey) ? "" : "AND adapter_key = $adapter";

            using (var todayCmd = conn.CreateCommand())
            {
                todayCmd.CommandText = $"""
                    SELECT COALESCE(SUM(rx_bytes), 0), COALESCE(SUM(tx_bytes), 0)
                    FROM daily_usage
                    WHERE date_key = $date {filter};
                    """;
                todayCmd.Parameters.AddWithValue("$date", todayKey);
                if (!string.IsNullOrWhiteSpace(adapterKey))
                    todayCmd.Parameters.AddWithValue("$adapter", adapterKey);

                using var r = todayCmd.ExecuteReader();
                if (r.Read())
                {
                    todayRx = r.GetInt64(0);
                    todayTx = r.GetInt64(1);
                }
            }

            using (var monthCmd = conn.CreateCommand())
            {
                monthCmd.CommandText = $"""
                    SELECT COALESCE(SUM(rx_bytes), 0), COALESCE(SUM(tx_bytes), 0)
                    FROM monthly_usage
                    WHERE month_key = $month {filter};
                    """;
                monthCmd.Parameters.AddWithValue("$month", monthKey);
                if (!string.IsNullOrWhiteSpace(adapterKey))
                    monthCmd.Parameters.AddWithValue("$adapter", adapterKey);

                using var r = monthCmd.ExecuteReader();
                if (r.Read())
                {
                    monthRx = r.GetInt64(0);
                    monthTx = r.GetInt64(1);
                }
            }
        }

        var scope = isCombined
            ? "Combined (All Monitored Adapters)"
            : string.IsNullOrWhiteSpace(adapterKey) ? "All Recorded Adapters" : "Selected Adapter";

        return new UsageSummary(todayRx, todayTx, monthRx, monthTx, sessionRx, sessionTx, scope);
    }

    public (double PeakDownloadBps, double PeakUploadBps) GetAllTimePeaks(string? adapterKey)
    {
        lock (_gate)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            if (string.IsNullOrWhiteSpace(adapterKey))
            {
                cmd.CommandText = "SELECT COALESCE(MAX(peak_dl_bps), 0), COALESCE(MAX(peak_ul_bps), 0) FROM peak_records;";
            }
            else
            {
                cmd.CommandText = "SELECT COALESCE(peak_dl_bps, 0), COALESCE(peak_ul_bps, 0) FROM peak_records WHERE adapter_key = $adapter;";
                cmd.Parameters.AddWithValue("$adapter", adapterKey);
            }

            using var r = cmd.ExecuteReader();
            if (r.Read())
            {
                return (r.GetDouble(0), r.GetDouble(1));
            }
        }
        return (0, 0);
    }

    public IReadOnlyList<DailyUsageRecord> GetDailyUsage(int days, string? adapterKey)
    {
        var minDate = DateTime.Now.AddDays(-Math.Max(1, days)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var list = new List<DailyUsageRecord>();

        lock (_gate)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            var filter = string.IsNullOrWhiteSpace(adapterKey) ? "" : "AND adapter_key = $adapter";
            cmd.CommandText = $"""
                SELECT date_key,
                       {(string.IsNullOrWhiteSpace(adapterKey) ? "'all'" : "adapter_key")},
                       SUM(rx_bytes),
                       SUM(tx_bytes)
                FROM daily_usage
                WHERE date_key >= $minDate {filter}
                GROUP BY date_key
                ORDER BY date_key DESC;
                """;
            cmd.Parameters.AddWithValue("$minDate", minDate);
            if (!string.IsNullOrWhiteSpace(adapterKey))
                cmd.Parameters.AddWithValue("$adapter", adapterKey);

            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                if (DateOnly.TryParseExact(r.GetString(0), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
                {
                    list.Add(new DailyUsageRecord(d, r.GetString(1), r.GetInt64(2), r.GetInt64(3)));
                }
            }
        }

        return list;
    }

    public void ResetTodayUsage(string? adapterKey)
    {
        var todayKey = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        lock (_gate)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            if (string.IsNullOrWhiteSpace(adapterKey))
            {
                cmd.CommandText = "DELETE FROM daily_usage WHERE date_key = $date;";
            }
            else
            {
                cmd.CommandText = "DELETE FROM daily_usage WHERE date_key = $date AND adapter_key = $adapter;";
                cmd.Parameters.AddWithValue("$adapter", adapterKey);
            }
            cmd.Parameters.AddWithValue("$date", todayKey);
            cmd.ExecuteNonQuery();
        }
        _logger.Info($"Today's usage reset (adapter: {adapterKey ?? "all"}).");
    }

    public void ClearHistory()
    {
        lock (_gate)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                DELETE FROM speed_samples;
                DELETE FROM daily_usage;
                DELETE FROM monthly_usage;
                DELETE FROM peak_records;
                VACUUM;
                """;
            cmd.ExecuteNonQuery();
        }
        _logger.Info("All speed history, usage data, and peak records cleared.");
    }

    public void ExportHistoryCsv(string filePath, HistoryPeriod period, string? adapterKey)
    {
        var result = QueryHistory(period, adapterKey, maxPoints: 5000);
        var sb = new StringBuilder();
        sb.AppendLine("Timestamp,DownloadBytesPerSec,UploadBytesPerSec");
        foreach (var p in result.Samples)
        {
            sb.AppendLine(string.Format(
                CultureInfo.InvariantCulture,
                "{0:O},{1:F2},{2:F2}",
                p.Timestamp,
                p.DownloadBytesPerSec,
                p.UploadBytesPerSec));
        }
        File.WriteAllText(filePath, sb.ToString(), Encoding.UTF8);
    }

    public void ExportUsageCsv(string filePath, string? adapterKey)
    {
        var records = GetDailyUsage(365, adapterKey);
        var sb = new StringBuilder();
        sb.AppendLine("Date,AdapterScope,DownloadedBytes,UploadedBytes");
        foreach (var rec in records)
        {
            sb.AppendLine(string.Format(
                CultureInfo.InvariantCulture,
                "{0:yyyy-MM-dd},{1},{2},{3}",
                rec.Date,
                rec.AdapterKey,
                rec.BytesReceived,
                rec.BytesSent));
        }
        File.WriteAllText(filePath, sb.ToString(), Encoding.UTF8);
    }

    private SqliteConnection OpenConnection()
    {
        var conn = new SqliteConnection(_connectionString);
        conn.Open();
        return conn;
    }

    private static void ExecuteNonQuery(SqliteConnection conn, SqliteTransaction tx, string sql, (string Name, object Value) param)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue(param.Name, param.Value);
        cmd.ExecuteNonQuery();
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
    }
}
