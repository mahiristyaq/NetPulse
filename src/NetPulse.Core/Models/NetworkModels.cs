namespace NetPulse.Core.Models;

public enum AdapterKind
{
    Unknown = 0,
    Ethernet = 1,
    WiFi = 2,
    Vpn = 3,
    Other = 4
}

public enum ConnectionStatus
{
    Disconnected = 0,
    Connected = 1,
    Limited = 2
}

public enum HistoryPeriod
{
    LastHour = 0,
    Last24Hours = 1,
    Last7Days = 2,
    Last30Days = 3
}

public sealed record NetworkAdapterInfo(
    string Id,
    string Name,
    string Description,
    AdapterKind Kind,
    bool IsUp,
    bool HasGateway,
    long SpeedBitsPerSecond);

public sealed record SpeedMeasurement(
    DateTimeOffset Timestamp,
    double DownloadBytesPerSec,
    double UploadBytesPerSec,
    long DeltaBytesReceived,
    long DeltaBytesSent,
    string AdapterKey,
    string AdapterDisplayName,
    AdapterKind AdapterKind,
    bool IsCombined,
    ConnectionStatus Status);

public sealed record SpeedSamplePoint(
    DateTimeOffset Timestamp,
    double DownloadBytesPerSec,
    double UploadBytesPerSec);

public sealed record HistoryQueryResult(
    HistoryPeriod Period,
    IReadOnlyList<SpeedSamplePoint> Samples,
    double PeakDownloadBytesPerSec,
    double PeakUploadBytesPerSec,
    double AverageDownloadBytesPerSec,
    double AverageUploadBytesPerSec);

public sealed record DailyUsageRecord(
    DateOnly Date,
    string AdapterKey,
    long BytesReceived,
    long BytesSent);

public sealed record UsageSummary(
    long TodayDownloadBytes,
    long TodayUploadBytes,
    long MonthDownloadBytes,
    long MonthUploadBytes,
    long SessionDownloadBytes,
    long SessionUploadBytes,
    string ScopeLabel);
