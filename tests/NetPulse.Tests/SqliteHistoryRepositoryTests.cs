using System.Globalization;
using NetPulse.Core.Data;
using NetPulse.Core.Models;
using NetPulse.Core.Utilities;

namespace NetPulse.Tests;

public sealed class SqliteHistoryRepositoryTests : IDisposable
{
    private sealed class NullLogger : IAppLogger
    {
        public bool Enabled { get; set; } = true;
        public string LogDirectory => Path.GetTempPath();
        public void Info(string message) { }
        public void Warn(string message) { }
        public void Error(string message, Exception? ex = null) { }
    }

    private readonly string _tempDir;
    private readonly string _dbPath;
    private readonly SqliteHistoryRepository _repo;

    public SqliteHistoryRepositoryTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"NetPulseTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _dbPath = Path.Combine(_tempDir, "history.db");
        _repo = new SqliteHistoryRepository(_dbPath, new NullLogger());
        _repo.Initialize();
    }

    public void Dispose()
    {
        _repo.Dispose();
        try
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }
        catch
        {
            // Ignore transient SQLite file lock on cleanup
        }
    }

    private static SpeedMeasurement MakeMeasurement(
        DateTimeOffset timestamp,
        double dlBps,
        double ulBps,
        long deltaRx = 0,
        long deltaTx = 0,
        string adapterKey = "eth0") =>
        new(
            timestamp,
            dlBps,
            ulBps,
            deltaRx,
            deltaTx,
            adapterKey,
            "Ethernet",
            AdapterKind.Ethernet,
            false,
            ConnectionStatus.Connected);

    [Fact]
    public void Initialize_CreatesDatabaseFile()
    {
        Assert.True(File.Exists(_dbPath));
    }

    [Fact]
    public void RecordSample_And_QueryHistory_FiltersByPeriodAndComputesPeakAndAverage()
    {
        var now = DateTimeOffset.UtcNow;

        // 3 samples within the last hour, spaced apart so they fall into separate buckets even for LastHour (bucket=15s)
        _repo.RecordSample(MakeMeasurement(now.AddMinutes(-30), 1000, 200), recordHistory: true);
        _repo.RecordSample(MakeMeasurement(now.AddMinutes(-20), 3000, 600), recordHistory: true);
        _repo.RecordSample(MakeMeasurement(now.AddMinutes(-10), 2000, 400), recordHistory: true);

        // Older samples for wider windows
        _repo.RecordSample(MakeMeasurement(now.AddHours(-5), 5000, 1000), recordHistory: true);
        _repo.RecordSample(MakeMeasurement(now.AddDays(-3), 8000, 1600), recordHistory: true);
        _repo.RecordSample(MakeMeasurement(now.AddDays(-15), 12000, 2400), recordHistory: true);
        // Outside 30 days
        _repo.RecordSample(MakeMeasurement(now.AddDays(-40), 99999, 99999), recordHistory: true);
        // "none" adapter should be ignored
        _repo.RecordSample(MakeMeasurement(now.AddMinutes(-1), 50000, 50000, adapterKey: "none"), recordHistory: true);

        var lastHour = _repo.QueryHistory(HistoryPeriod.LastHour, "eth0");
        Assert.Equal(HistoryPeriod.LastHour, lastHour.Period);
        Assert.Equal(3, lastHour.Samples.Count);
        Assert.Equal(3000, lastHour.PeakDownloadBytesPerSec, precision: 2);
        Assert.Equal(600, lastHour.PeakUploadBytesPerSec, precision: 2);
        Assert.Equal(2000, lastHour.AverageDownloadBytesPerSec, precision: 2);
        Assert.Equal(400, lastHour.AverageUploadBytesPerSec, precision: 2);

        var last24h = _repo.QueryHistory(HistoryPeriod.Last24Hours, "eth0");
        Assert.Equal(4, last24h.Samples.Count);
        Assert.Equal(5000, last24h.PeakDownloadBytesPerSec, precision: 2);

        var last7d = _repo.QueryHistory(HistoryPeriod.Last7Days, "eth0");
        Assert.True(last7d.Samples.Count >= 3);
        Assert.Equal(8000, last7d.PeakDownloadBytesPerSec, precision: 2);

        var last30d = _repo.QueryHistory(HistoryPeriod.Last30Days, "eth0");
        Assert.True(last30d.Samples.Count >= 4);
        Assert.Equal(12000, last30d.PeakDownloadBytesPerSec, precision: 2);
    }

    [Fact]
    public void GetUsageSummary_And_ResetTodayUsage_WorkCorrectly()
    {
        var now = DateTimeOffset.Now;
        _repo.RecordSample(MakeMeasurement(now, 100, 50, deltaRx: 1024, deltaTx: 512, adapterKey: "eth0"), recordHistory: false);
        _repo.RecordSample(MakeMeasurement(now, 200, 100, deltaRx: 2048, deltaTx: 256, adapterKey: "eth0"), recordHistory: false);
        _repo.RecordSample(MakeMeasurement(now, 50, 25, deltaRx: 500, deltaTx: 100, adapterKey: "wifi0"), recordHistory: false);

        var ethSummary = _repo.GetUsageSummary("eth0", isCombined: false, sessionRx: 3072, sessionTx: 768);
        Assert.Equal(3072, ethSummary.TodayDownloadBytes);
        Assert.Equal(768, ethSummary.TodayUploadBytes);
        Assert.True(ethSummary.MonthDownloadBytes >= 3072);
        Assert.True(ethSummary.MonthUploadBytes >= 768);
        Assert.Equal(3072, ethSummary.SessionDownloadBytes);
        Assert.Equal(768, ethSummary.SessionUploadBytes);
        Assert.Equal("Selected Adapter", ethSummary.ScopeLabel);

        var allSummary = _repo.GetUsageSummary(null, isCombined: true, sessionRx: 3572, sessionTx: 868);
        Assert.Equal(3572, allSummary.TodayDownloadBytes);
        Assert.Equal(868, allSummary.TodayUploadBytes);
        Assert.Equal("Combined (All Monitored Adapters)", allSummary.ScopeLabel);

        // Reset only eth0 today
        _repo.ResetTodayUsage("eth0");
        var ethAfterReset = _repo.GetUsageSummary("eth0", isCombined: false, sessionRx: 0, sessionTx: 0);
        Assert.Equal(0, ethAfterReset.TodayDownloadBytes);
        Assert.Equal(0, ethAfterReset.TodayUploadBytes);

        // wifi0 should remain intact
        var wifiAfterReset = _repo.GetUsageSummary("wifi0", isCombined: false, sessionRx: 0, sessionTx: 0);
        Assert.Equal(500, wifiAfterReset.TodayDownloadBytes);
        Assert.Equal(100, wifiAfterReset.TodayUploadBytes);
    }

    [Fact]
    public void ClearHistory_RemovesAllSamplesAndUsage()
    {
        var now = DateTimeOffset.Now;
        _repo.RecordSample(MakeMeasurement(now, 1500, 500, deltaRx: 4096, deltaTx: 1024), recordHistory: true);

        _repo.ClearHistory();

        var history = _repo.QueryHistory(HistoryPeriod.LastHour, null);
        var usage = _repo.GetUsageSummary(null, isCombined: false, sessionRx: 0, sessionTx: 0);

        Assert.Empty(history.Samples);
        Assert.Equal(0, usage.TodayDownloadBytes);
        Assert.Equal(0, usage.MonthDownloadBytes);
    }

    [Fact]
    public void ExportHistoryCsv_And_ExportUsageCsv_WriteValidCsvFiles()
    {
        var now = DateTimeOffset.Now;
        _repo.RecordSample(MakeMeasurement(now.AddMinutes(-2), 1234.5, 567.25, deltaRx: 2048, deltaTx: 1024, adapterKey: "eth0"), recordHistory: true);

        var historyCsvPath = Path.Combine(_tempDir, "history.csv");
        var usageCsvPath = Path.Combine(_tempDir, "usage.csv");

        _repo.ExportHistoryCsv(historyCsvPath, HistoryPeriod.LastHour, "eth0");
        _repo.ExportUsageCsv(usageCsvPath, "eth0");

        var historyLines = File.ReadAllLines(historyCsvPath);
        Assert.True(historyLines.Length >= 2);
        Assert.Equal("Timestamp,DownloadBytesPerSec,UploadBytesPerSec", historyLines[0]);
        Assert.Contains("1234.50,567.25", historyLines[1], StringComparison.Ordinal);

        var usageLines = File.ReadAllLines(usageCsvPath);
        Assert.True(usageLines.Length >= 2);
        Assert.Equal("Date,AdapterScope,DownloadedBytes,UploadedBytes", usageLines[0]);
        var todayStr = now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        Assert.Equal($"{todayStr},eth0,2048,1024", usageLines[1]);
    }

    [Fact]
    public void CompactAndCleanup_PreservesPeaksAndMonthlyUsage_AndRespectsUnlimited()
    {
        var now = DateTimeOffset.UtcNow;
        // Recent sample, 2-day-old sample (rolls to hourly), 10-day-old sample (rolls to daily), 45-day-old sample
        _repo.RecordSample(MakeMeasurement(now.AddMinutes(-5), 1000, 200, deltaRx: 1000, deltaTx: 200, adapterKey: "eth0"), recordHistory: true);
        _repo.RecordSample(MakeMeasurement(now.AddDays(-2), 50000, 10000, deltaRx: 500, deltaTx: 100, adapterKey: "eth0"), recordHistory: true);
        _repo.RecordSample(MakeMeasurement(now.AddDays(-10), 2000, 400, adapterKey: "eth0"), recordHistory: true);
        _repo.RecordSample(MakeMeasurement(now.AddDays(-45), 99000, 19000, adapterKey: "eth0"), recordHistory: true);

        // Unlimited (0) keeps all samples
        _repo.CompactAndCleanup(retentionDays: 0);
        var peaksUnlimited = _repo.GetAllTimePeaks("eth0");
        Assert.Equal(99000, peaksUnlimited.PeakDownloadBps, precision: 2);
        Assert.Equal(19000, peaksUnlimited.PeakUploadBps, precision: 2);

        // 30-day retention prunes 45-day sample but preserves all-time peak records and current monthly summary
        _repo.CompactAndCleanup(retentionDays: 30);
        var peaksAfterPrune = _repo.GetAllTimePeaks("eth0");
        Assert.Equal(99000, peaksAfterPrune.PeakDownloadBps, precision: 2);

        var usage = _repo.GetUsageSummary("eth0", isCombined: false, sessionRx: 0, sessionTx: 0);
        Assert.True(usage.MonthDownloadBytes >= 1500);
    }
}
