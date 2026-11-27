using System.Collections.ObjectModel;
using System.Windows.Media;
using NetPulse.Core.Data;
using NetPulse.Core.Models;
using NetPulse.Core.NetworkMonitoring;
using NetPulse.Core.Services;
using NetPulse.Core.Utilities;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;
using FontFamily = System.Windows.Media.FontFamily;

namespace NetPulse.App.ViewModels;

public sealed class AppStateViewModel : ObservableObject
{
    private readonly INetworkMonitorService _monitor;
    private readonly IHistoryRepository _history;
    private readonly ISettingsService _settingsService;

    private long _sessionRxBytes;
    private long _sessionTxBytes;
    private double _sessionPeakDl;
    private double _sessionPeakUl;
    private DateOnly _currentLocalDate = DateOnly.FromDateTime(DateTime.Now);

    // Compact Meter display properties
    private string _downloadText = "0 B/s";
    private string _uploadText = "0 B/s";
    private string _downloadNumber = "0";
    private string _downloadUnit = "B/s";
    private string _uploadNumber = "0";
    private string _uploadUnit = "B/s";
    private string _singleLineText = "↓ 0 B/s | ↑ 0 B/s";
    private string _adapterName = "Detecting...";
    private string _adapterTypeText = "Unknown";
    private string _connectionStatusText = "Connected";
    private ConnectionStatus _connectionStatus = ConnectionStatus.Connected;
    private bool _isPaused;

    // Dashboard Usage properties
    private string _todayDownloadText = "0 B";
    private string _todayUploadText = "0 B";
    private string _monthDownloadText = "0 B";
    private string _monthUploadText = "0 B";
    private string _sessionDownloadText = "0 B";
    private string _sessionUploadText = "0 B";
    private string _peakDownloadText = "0 B/s";
    private string _peakUploadText = "0 B/s";
    private string _usageScopeLabel = "Selected Adapter";

    // Styling properties bound to Meter
    private Brush _downloadBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#38BDF8"));
    private Brush _uploadBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#A78BFA"));
    private FontFamily _meterFontFamily = new("Segoe UI Variable");
    private double _meterFontSize = 12.0;
    private double _meterOpacity = 0.96;
    private bool _showDownload = true;
    private bool _showUpload = true;
    private bool _showLabels = true;
    private bool _showConnectionIndicator = true;
    private bool _compactMode;
    private MeterLayoutMode _layoutMode = MeterLayoutMode.StackedWithUnits;

    public ObservableCollection<SpeedSamplePoint> LiveSamples { get; } = [];
    public event EventHandler? LiveSamplesUpdated;

    public AppStateViewModel(
        INetworkMonitorService monitor,
        IHistoryRepository history,
        ISettingsService settingsService)
    {
        _monitor = monitor;
        _history = history;
        _settingsService = settingsService;
        ApplySettings(_settingsService.Current);
    }

    public string DownloadText { get => _downloadText; private set => SetProperty(ref _downloadText, value); }
    public string UploadText { get => _uploadText; private set => SetProperty(ref _uploadText, value); }
    public string DownloadNumber { get => _downloadNumber; private set => SetProperty(ref _downloadNumber, value); }
    public string DownloadUnit { get => _downloadUnit; private set => SetProperty(ref _downloadUnit, value); }
    public string UploadNumber { get => _uploadNumber; private set => SetProperty(ref _uploadNumber, value); }
    public string UploadUnit { get => _uploadUnit; private set => SetProperty(ref _uploadUnit, value); }
    public string SingleLineText { get => _singleLineText; private set => SetProperty(ref _singleLineText, value); }
    public string AdapterName { get => _adapterName; private set => SetProperty(ref _adapterName, value); }
    public string AdapterTypeText { get => _adapterTypeText; private set => SetProperty(ref _adapterTypeText, value); }
    public string ConnectionStatusText { get => _connectionStatusText; private set => SetProperty(ref _connectionStatusText, value); }
    public ConnectionStatus ConnectionStatus { get => _connectionStatus; private set => SetProperty(ref _connectionStatus, value); }
    public bool IsPaused { get => _isPaused; set => SetProperty(ref _isPaused, value); }

    public string TodayDownloadText { get => _todayDownloadText; private set => SetProperty(ref _todayDownloadText, value); }
    public string TodayUploadText { get => _todayUploadText; private set => SetProperty(ref _todayUploadText, value); }
    public string MonthDownloadText { get => _monthDownloadText; private set => SetProperty(ref _monthDownloadText, value); }
    public string MonthUploadText { get => _monthUploadText; private set => SetProperty(ref _monthUploadText, value); }
    public string SessionDownloadText { get => _sessionDownloadText; private set => SetProperty(ref _sessionDownloadText, value); }
    public string SessionUploadText { get => _sessionUploadText; private set => SetProperty(ref _sessionUploadText, value); }
    public string PeakDownloadText { get => _peakDownloadText; private set => SetProperty(ref _peakDownloadText, value); }
    public string PeakUploadText { get => _peakUploadText; private set => SetProperty(ref _peakUploadText, value); }
    public string UsageScopeLabel { get => _usageScopeLabel; private set => SetProperty(ref _usageScopeLabel, value); }

    public Brush DownloadBrush { get => _downloadBrush; private set => SetProperty(ref _downloadBrush, value); }
    public Brush UploadBrush { get => _uploadBrush; private set => SetProperty(ref _uploadBrush, value); }
    public FontFamily MeterFontFamily { get => _meterFontFamily; private set => SetProperty(ref _meterFontFamily, value); }
    public double MeterFontSize { get => _meterFontSize; private set => SetProperty(ref _meterFontSize, value); }
    public double MeterOpacity { get => _meterOpacity; private set => SetProperty(ref _meterOpacity, value); }
    public bool ShowDownload { get => _showDownload; private set => SetProperty(ref _showDownload, value); }
    public bool ShowUpload { get => _showUpload; private set => SetProperty(ref _showUpload, value); }
    public bool ShowLabels { get => _showLabels; private set => SetProperty(ref _showLabels, value); }
    public bool ShowConnectionIndicator { get => _showConnectionIndicator; private set => SetProperty(ref _showConnectionIndicator, value); }
    public bool CompactMode { get => _compactMode; private set => SetProperty(ref _compactMode, value); }
    public MeterLayoutMode LayoutMode { get => _layoutMode; private set => SetProperty(ref _layoutMode, value); }

    public bool IsStackedMode => LayoutMode is MeterLayoutMode.StackedWithUnits or MeterLayoutMode.CompactUnits or MeterLayoutMode.NumbersOnly;
    public bool IsSingleLineMode => LayoutMode == MeterLayoutMode.SingleLine;
    public bool ShowUnits => LayoutMode is MeterLayoutMode.StackedWithUnits or MeterLayoutMode.CompactUnits or MeterLayoutMode.SingleLine;

    public void ApplySettings(AppSettings s)
    {
        try
        {
            var dlColor = (Color)ColorConverter.ConvertFromString(s.DownloadColorHex);
            var b = new SolidColorBrush(dlColor);
            b.Freeze();
            DownloadBrush = b;
        }
        catch { }

        try
        {
            var ulColor = (Color)ColorConverter.ConvertFromString(s.UploadColorHex);
            var b = new SolidColorBrush(ulColor);
            b.Freeze();
            UploadBrush = b;
        }
        catch { }

        MeterFontFamily = new FontFamily(s.FontFamily);
        MeterFontSize = s.CompactMode ? Math.Max(10.0, s.FontSize - 1.0) : s.FontSize;
        MeterOpacity = s.MeterOpacity;
        ShowDownload = s.ShowDownload;
        ShowUpload = s.ShowUpload;
        ShowLabels = s.ShowLabels && s.LayoutMode != MeterLayoutMode.NumbersOnly;
        ShowConnectionIndicator = s.ShowConnectionIndicator;
        CompactMode = s.CompactMode;
        LayoutMode = s.LayoutMode;

        OnPropertyChanged(nameof(IsStackedMode));
        OnPropertyChanged(nameof(IsSingleLineMode));
        OnPropertyChanged(nameof(ShowUnits));

        if (_monitor.LatestMeasurement is not null)
        {
            UpdateFromMeasurement(_monitor.LatestMeasurement, recordStats: false);
        }
    }

    public void UpdateFromMeasurement(SpeedMeasurement m, bool recordStats = true)
    {
        var settings = _settingsService.Current;
        var today = DateOnly.FromDateTime(m.Timestamp.LocalDateTime);
        if (today != _currentLocalDate)
        {
            _currentLocalDate = today;
        }

        if (recordStats)
        {
            _sessionRxBytes += m.DeltaBytesReceived;
            _sessionTxBytes += m.DeltaBytesSent;
            if (m.DownloadBytesPerSec > _sessionPeakDl) _sessionPeakDl = m.DownloadBytesPerSec;
            if (m.UploadBytesPerSec > _sessionPeakUl) _sessionPeakUl = m.UploadBytesPerSec;

            LiveSamples.Add(new SpeedSamplePoint(m.Timestamp, m.DownloadBytesPerSec, m.UploadBytesPerSec));
            while (LiveSamples.Count > 60)
            {
                LiveSamples.RemoveAt(0);
            }
            LiveSamplesUpdated?.Invoke(this, EventArgs.Empty);
        }

        bool compactUnits = settings.LayoutMode == MeterLayoutMode.CompactUnits;
        var dlFmt = SpeedFormatter.FormatSpeed(m.DownloadBytesPerSec, settings.UnitSystem, compactUnits);
        var ulFmt = SpeedFormatter.FormatSpeed(m.UploadBytesPerSec, settings.UnitSystem, compactUnits);

        DownloadNumber = dlFmt.NumberText;
        DownloadUnit = dlFmt.UnitText;
        UploadNumber = ulFmt.NumberText;
        UploadUnit = ulFmt.UnitText;

        DownloadText = ShowUnits ? dlFmt.FullText : dlFmt.NumberText;
        UploadText = ShowUnits ? ulFmt.FullText : ulFmt.NumberText;

        var dlPrefix = ShowLabels ? "↓ " : "";
        var ulPrefix = ShowLabels ? "↑ " : "";
        if (ShowDownload && ShowUpload)
            SingleLineText = $"{dlPrefix}{DownloadText}  |  {ulPrefix}{UploadText}";
        else if (ShowDownload)
            SingleLineText = $"{dlPrefix}{DownloadText}";
        else if (ShowUpload)
            SingleLineText = $"{ulPrefix}{UploadText}";
        else
            SingleLineText = "NetPulse";

        AdapterName = m.AdapterDisplayName;
        AdapterTypeText = m.IsCombined ? "Combined" : m.AdapterKind.ToString();
        ConnectionStatus = m.Status;
        ConnectionStatusText = m.Status switch
        {
            ConnectionStatus.Connected => "Connected",
            ConnectionStatus.Limited => "Limited / No Gateway",
            _ => "Disconnected"
        };

        PeakDownloadText = SpeedFormatter.FormatSpeed(_sessionPeakDl, settings.UnitSystem).FullText;
        PeakUploadText = SpeedFormatter.FormatSpeed(_sessionPeakUl, settings.UnitSystem).FullText;

        RefreshUsageSummary(m.AdapterKey, m.IsCombined);
    }

    public void RefreshUsageSummary(string? adapterKey = null, bool isCombined = false)
    {
        var settings = _settingsService.Current;
        var key = adapterKey ?? _monitor.LatestMeasurement?.AdapterKey;
        if (key == "none") key = null;
        bool combined = isCombined || settings.AdapterMode == AdapterSelectionMode.CombinedAll;

        var summary = _history.GetUsageSummary(key, combined, _sessionRxBytes, _sessionTxBytes);
        TodayDownloadText = SpeedFormatter.FormatBytes(summary.TodayDownloadBytes, settings.UnitSystem);
        TodayUploadText = SpeedFormatter.FormatBytes(summary.TodayUploadBytes, settings.UnitSystem);
        MonthDownloadText = SpeedFormatter.FormatBytes(summary.MonthDownloadBytes, settings.UnitSystem);
        MonthUploadText = SpeedFormatter.FormatBytes(summary.MonthUploadBytes, settings.UnitSystem);
        SessionDownloadText = SpeedFormatter.FormatBytes(summary.SessionDownloadBytes, settings.UnitSystem);
        SessionUploadText = SpeedFormatter.FormatBytes(summary.SessionUploadBytes, settings.UnitSystem);
        UsageScopeLabel = summary.ScopeLabel;
    }

    public void ResetSession()
    {
        _sessionRxBytes = 0;
        _sessionTxBytes = 0;
        _sessionPeakDl = 0;
        _sessionPeakUl = 0;
        RefreshUsageSummary();
    }
}
