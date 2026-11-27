using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using Microsoft.Win32;
using NetPulse.App.WindowsIntegration;
using NetPulse.Core.Data;
using NetPulse.Core.Models;
using NetPulse.Core.NetworkMonitoring;
using NetPulse.Core.Services;
using NetPulse.Core.Utilities;
using Screen = System.Windows.Forms.Screen;

namespace NetPulse.App.ViewModels;

public sealed class SettingsViewModel : ObservableObject
{
    private readonly ISettingsService _settingsService;
    private readonly INetworkMonitorService _monitor;
    private readonly IHistoryRepository _history;
    private readonly StartupService _startup;
    private readonly IUpdateService _updateService;
    private readonly IAppLogger _logger;
    private readonly Action _repositionAction;

    private AppSettings _draft;
    private int _selectedSectionIndex;
    private string _statusMessage = string.Empty;
    private string _updateStatusText = "Click 'Check for Updates' to check GitHub Releases.";
    private bool _isUpdateAvailable;
    private bool _isCheckingUpdates;
    private string _latestVersionText = string.Empty;
    private string _releaseSummaryText = string.Empty;
    private string? _pendingDownloadUrl;

    public ObservableCollection<NetworkAdapterInfo> Adapters { get; } = [];
    public ObservableCollection<ScreenOption> Screens { get; } = [];
    public ObservableCollection<string> ReleaseHighlights { get; } = [];
    public ObservableCollection<string> ReleaseHistoryItems { get; } = [];

    public IReadOnlyList<string> AvailableFonts { get; } =
    [
        "Segoe UI Variable",
        "Segoe UI",
        "Aptos",
        "Consolas",
        "Cascadia Mono",
        "Calibri"
    ];

    public IReadOnlyList<ColorPreset> ColorPresets { get; } =
    [
        new("Sky Blue", "#38BDF8"),
        new("Emerald", "#34D399"),
        new("Violet", "#A78BFA"),
        new("Coral", "#FB7185"),
        new("Amber", "#FBBF24"),
        new("Windows Accent", "#0078D4"),
        new("Slate", "#94A3B8")
    ];

    public IReadOnlyList<OptionItem<ThemePreference>> ThemeOptions { get; } =
    [
        new("System (Automatic)", ThemePreference.System),
        new("Dark", ThemePreference.Dark),
        new("Light", ThemePreference.Light)
    ];

    public IReadOnlyList<OptionItem<MeterLayoutMode>> LayoutModeOptions { get; } =
    [
        new("Mode A: Stacked with units", MeterLayoutMode.StackedWithUnits),
        new("Mode B: Compact units", MeterLayoutMode.CompactUnits),
        new("Mode C: Single line", MeterLayoutMode.SingleLine),
        new("Mode D: Numbers only", MeterLayoutMode.NumbersOnly)
    ];

    public IReadOnlyList<OptionItem<AdapterSelectionMode>> AdapterModeOptions { get; } =
    [
        new("Current Active Adapter (Auto)", AdapterSelectionMode.CurrentActive),
        new("Wi-Fi Only", AdapterSelectionMode.WifiOnly),
        new("Ethernet Only", AdapterSelectionMode.EthernetOnly),
        new("VPN Adapter Only", AdapterSelectionMode.VpnOnly),
        new("Specific Adapter", AdapterSelectionMode.SpecificAdapter),
        new("Combined (All Active)", AdapterSelectionMode.CombinedAll)
    ];

    public IReadOnlyList<OptionItem<UnitSystem>> UnitSystemOptions { get; } =
    [
        new("Binary (1024 B = 1 KB)", UnitSystem.Binary),
        new("Decimal (1000 B = 1 KB)", UnitSystem.Decimal)
    ];

    public IReadOnlyList<OptionItem<int>> RefreshIntervalOptions { get; } =
    [
        new("500 ms", 500),
        new("1 second", 1000),
        new("2 seconds", 2000),
        new("5 seconds", 5000)
    ];

    public IReadOnlyList<OptionItem<int>> RetentionOptionItems { get; } =
    [
        new("30 days", 30),
        new("90 days (Default)", 90),
        new("180 days", 180),
        new("365 days", 365),
        new("Unlimited", 0)
    ];

    public IReadOnlyList<OptionItem<WidgetMode>> WidgetModeOptions { get; } =
    [
        new("Taskbar-Adjacent Compact Widget", WidgetMode.TaskbarAdjacent),
        new("System Tray Icon with Popup", WidgetMode.TrayWithPopup),
        new("Floating Mini-Widget", WidgetMode.FloatingMini),
        new("Hidden (Tray-Only Operation)", WidgetMode.HiddenTrayOnly)
    ];

    public IReadOnlyList<OptionItem<TaskbarHorizontalAnchor>> TaskbarAnchorOptions { get; } =
    [
        new("Near Tray (Left of icons)", TaskbarHorizontalAnchor.NearTrayLeft),
        new("Taskbar Left", TaskbarHorizontalAnchor.FarLeft),
        new("Taskbar Center", TaskbarHorizontalAnchor.Center)
    ];

    public SettingsViewModel(
        ISettingsService settingsService,
        INetworkMonitorService monitor,
        IHistoryRepository history,
        StartupService startup,
        IUpdateService updateService,
        IAppLogger logger,
        Action repositionAction)
    {
        _settingsService = settingsService;
        _monitor = monitor;
        _history = history;
        _startup = startup;
        _updateService = updateService;
        _logger = logger;
        _repositionAction = repositionAction;
        _draft = settingsService.Current.Clone();

        RefreshAdapters();
        RefreshScreens();
        SyncFromUpdateResult(_updateService.LastResult);
    }

    public int SelectedSectionIndex
    {
        get => _selectedSectionIndex;
        set => SetProperty(ref _selectedSectionIndex, value);
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    // General
    public bool StartWithWindows { get => _draft.StartWithWindows; set { _draft.StartWithWindows = value; OnPropertyChanged(); ApplyAndSave(); } }
    public bool LaunchMinimized { get => _draft.LaunchMinimized; set { _draft.LaunchMinimized = value; OnPropertyChanged(); ApplyAndSave(); } }
    public bool MinimizeToTray { get => _draft.MinimizeToTray; set { _draft.MinimizeToTray = value; OnPropertyChanged(); ApplyAndSave(); } }
    public bool ShowMeterOnStartup { get => _draft.ShowMeterOnStartup; set { _draft.ShowMeterOnStartup = value; OnPropertyChanged(); ApplyAndSave(); } }
    public bool BackgroundMonitoringEnabled { get => _draft.BackgroundMonitoringEnabled; set { _draft.BackgroundMonitoringEnabled = value; OnPropertyChanged(); ApplyAndSave(); } }
    public bool AlwaysOnTop { get => _draft.AlwaysOnTop; set { _draft.AlwaysOnTop = value; OnPropertyChanged(); ApplyAndSave(); } }
    public bool ShowLabels { get => _draft.ShowLabels; set { _draft.ShowLabels = value; OnPropertyChanged(); ApplyAndSave(); } }
    public bool ShowDownload { get => _draft.ShowDownload; set { _draft.ShowDownload = value; OnPropertyChanged(); ApplyAndSave(); } }
    public bool ShowUpload { get => _draft.ShowUpload; set { _draft.ShowUpload = value; OnPropertyChanged(); ApplyAndSave(); } }
    public bool ShowConnectionIndicator { get => _draft.ShowConnectionIndicator; set { _draft.ShowConnectionIndicator = value; OnPropertyChanged(); ApplyAndSave(); } }

    // Appearance
    public ThemePreference Theme { get => _draft.Theme; set { _draft.Theme = value; OnPropertyChanged(); ApplyAndSave(); } }
    public string FontFamily { get => _draft.FontFamily; set { _draft.FontFamily = value; OnPropertyChanged(); ApplyAndSave(); } }
    public double FontSize { get => _draft.FontSize; set { _draft.FontSize = value; OnPropertyChanged(); ApplyAndSave(); } }
    public string DownloadColorHex { get => _draft.DownloadColorHex; set { _draft.DownloadColorHex = value; OnPropertyChanged(); ApplyAndSave(); } }
    public string UploadColorHex { get => _draft.UploadColorHex; set { _draft.UploadColorHex = value; OnPropertyChanged(); ApplyAndSave(); } }
    public bool CompactMode { get => _draft.CompactMode; set { _draft.CompactMode = value; OnPropertyChanged(); ApplyAndSave(); } }
    public MeterLayoutMode LayoutMode { get => _draft.LayoutMode; set { _draft.LayoutMode = value; OnPropertyChanged(); ApplyAndSave(); } }
    public double MeterOpacity { get => _draft.MeterOpacity; set { _draft.MeterOpacity = value; OnPropertyChanged(); ApplyAndSave(); } }

    // Network
    public AdapterSelectionMode AdapterMode
    {
        get => _draft.AdapterMode;
        set
        {
            _draft.AdapterMode = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsSpecificAdapterMode));
            ApplyAndSave();
        }
    }
    public bool IsSpecificAdapterMode => _draft.AdapterMode == AdapterSelectionMode.SpecificAdapter;
    public string? SelectedAdapterId { get => _draft.SelectedAdapterId; set { _draft.SelectedAdapterId = value; OnPropertyChanged(); ApplyAndSave(); } }
    public int RefreshIntervalMs { get => _draft.RefreshIntervalMs; set { _draft.RefreshIntervalMs = value; OnPropertyChanged(); ApplyAndSave(); } }
    public UnitSystem UnitSystem { get => _draft.UnitSystem; set { _draft.UnitSystem = value; OnPropertyChanged(); ApplyAndSave(); } }

    // History & Statistics
    public bool RecordHistory { get => _draft.RecordHistory; set { _draft.RecordHistory = value; OnPropertyChanged(); ApplyAndSave(); } }
    public int RetentionDays { get => _draft.RetentionDays; set { _draft.RetentionDays = value; OnPropertyChanged(); ApplyAndSave(); } }
    public bool AutoResetDailyAtMidnight { get => _draft.AutoResetDailyAtMidnight; set { _draft.AutoResetDailyAtMidnight = value; OnPropertyChanged(); ApplyAndSave(); } }

    // Position & Display
    public WidgetMode WidgetMode
    {
        get => _draft.WidgetMode;
        set
        {
            _draft.WidgetMode = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsTaskbarMode));
            ApplyAndSave();
        }
    }
    public bool IsTaskbarMode => _draft.WidgetMode == WidgetMode.TaskbarAdjacent;
    public string TargetScreenDeviceName
    {
        get => _draft.TargetScreenDeviceName ?? string.Empty;
        set
        {
            _draft.TargetScreenDeviceName = string.IsNullOrEmpty(value) ? null : value;
            OnPropertyChanged();
            ApplyAndSave();
        }
    }
    public TaskbarHorizontalAnchor TaskbarAnchor { get => _draft.TaskbarAnchor; set { _draft.TaskbarAnchor = value; OnPropertyChanged(); ApplyAndSave(); } }
    public int TaskbarOffsetX { get => _draft.TaskbarOffsetX; set { _draft.TaskbarOffsetX = value; OnPropertyChanged(); ApplyAndSave(); } }
    public int TaskbarOffsetY { get => _draft.TaskbarOffsetY; set { _draft.TaskbarOffsetY = value; OnPropertyChanged(); ApplyAndSave(); } }

    // Notifications
    public bool NotifyOnDisconnect { get => _draft.NotifyOnDisconnect; set { _draft.NotifyOnDisconnect = value; OnPropertyChanged(); ApplyAndSave(); } }
    public bool NotifyOnReconnect { get => _draft.NotifyOnReconnect; set { _draft.NotifyOnReconnect = value; OnPropertyChanged(); ApplyAndSave(); } }
    public bool NotifyOnAdapterChange { get => _draft.NotifyOnAdapterChange; set { _draft.NotifyOnAdapterChange = value; OnPropertyChanged(); ApplyAndSave(); } }
    public int NotificationCooldownSeconds { get => _draft.NotificationCooldownSeconds; set { _draft.NotificationCooldownSeconds = value; OnPropertyChanged(); ApplyAndSave(); } }

    // Privacy & Data
    public bool EnableDiagnosticLogging { get => _draft.EnableDiagnosticLogging; set { _draft.EnableDiagnosticLogging = value; OnPropertyChanged(); ApplyAndSave(); } }
    public string DataDirectoryPath => _settingsService.DataDirectory;
    public string DatabasePath => _history.DatabasePath;
    public string LogDirectoryPath => _logger.LogDirectory;
    public string ModeLabel => _settingsService.IsPortableMode ? "Portable Mode" : "Installed / LocalAppData Mode";

    // Updates (Settings -> About)
    public string InstalledVersionText => _updateService.InstalledVersion;
    public bool AutoCheckForUpdates { get => _draft.AutoCheckForUpdates; set { _draft.AutoCheckForUpdates = value; OnPropertyChanged(); ApplyAndSave(); } }
    public string UpdateStatusText { get => _updateStatusText; private set => SetProperty(ref _updateStatusText, value); }
    public bool IsUpdateAvailable { get => _isUpdateAvailable; private set => SetProperty(ref _isUpdateAvailable, value); }
    public bool IsCheckingUpdates { get => _isCheckingUpdates; private set => SetProperty(ref _isCheckingUpdates, value); }
    public string LatestVersionText { get => _latestVersionText; private set => SetProperty(ref _latestVersionText, value); }
    public string ReleaseSummaryText { get => _releaseSummaryText; private set => SetProperty(ref _releaseSummaryText, value); }
    public bool HasReleaseHighlights => ReleaseHighlights.Count > 0;
    public bool HasReleaseHistory => ReleaseHistoryItems.Count > 0;

    public async Task CheckForUpdatesAsync()
    {
        if (IsCheckingUpdates) return;
        IsCheckingUpdates = true;
        UpdateStatusText = "Checking GitHub for updates...";
        try
        {
            var result = await _updateService.CheckForUpdatesAsync(force: true);
            SyncFromUpdateResult(result);
        }
        finally
        {
            IsCheckingUpdates = false;
        }
    }

    public void OpenUpdateDownloadUrl()
    {
        if (_updateService.IsValidDownloadUrl(_pendingDownloadUrl))
        {
            try
            {
                Process.Start(new ProcessStartInfo(_pendingDownloadUrl!) { UseShellExecute = true });
            }
            catch { }
        }
    }

    public void RemindLaterForUpdate()
    {
        if (!string.IsNullOrWhiteSpace(LatestVersionText))
        {
            _draft.DismissedUpdateVersion = LatestVersionText;
            _draft.DismissedUpdateUntilUtc = DateTimeOffset.UtcNow.AddHours(24);
            ApplyAndSave();
            IsUpdateAvailable = false;
            UpdateStatusText = $"Reminder snoozed for 24 hours (v{LatestVersionText}).";
        }
    }

    private void SyncFromUpdateResult(UpdateCheckResult? result)
    {
        if (result is null) return;

        UpdateStatusText = result.Message;
        IsUpdateAvailable = result.Status == UpdateCheckStatus.UpdateAvailable;
        _pendingDownloadUrl = result.Manifest?.DownloadUrl;
        LatestVersionText = result.Manifest?.LatestVersion ?? string.Empty;
        ReleaseSummaryText = result.Manifest?.ReleaseNotes?.Summary ?? string.Empty;

        ReleaseHighlights.Clear();
        if (result.Manifest?.ReleaseNotes is { } notes)
        {
            foreach (var f in notes.NewFeatures) ReleaseHighlights.Add($"+ {f}");
            foreach (var imp in notes.Improvements) ReleaseHighlights.Add($"• {imp}");
            foreach (var fix in notes.BugFixes) ReleaseHighlights.Add($"✓ {fix}");
        }

        ReleaseHistoryItems.Clear();
        if (result.Manifest?.ReleaseHistory is { } hist)
        {
            foreach (var h in hist)
            {
                ReleaseHistoryItems.Add($"v{h.Version} ({h.ReleaseDate}) — {h.Summary}");
            }
        }
        OnPropertyChanged(nameof(HasReleaseHighlights));
        OnPropertyChanged(nameof(HasReleaseHistory));
    }

    public void RefreshAdapters()
    {
        Adapters.Clear();
        foreach (var a in _monitor.AvailableAdapters)
        {
            Adapters.Add(a);
        }
    }

    public void RefreshScreens()
    {
        Screens.Clear();
        Screens.Add(new ScreenOption(string.Empty, "Primary Display (Auto)"));
        int i = 1;
        foreach (var s in Screen.AllScreens)
        {
            var tag = s.Primary ? "Primary" : $"Display {i}";
            Screens.Add(new ScreenOption(s.DeviceName, $"{tag} ({s.Bounds.Width}×{s.Bounds.Height})"));
            i++;
        }
    }

    public void ResetPosition()
    {
        _draft.TaskbarAnchor = TaskbarHorizontalAnchor.NearTrayLeft;
        _draft.TaskbarOffsetX = 8;
        _draft.TaskbarOffsetY = 0;
        _draft.FloatingLeft = double.NaN;
        _draft.FloatingTop = double.NaN;
        _draft.TargetScreenDeviceName = null;
        OnPropertyChanged(string.Empty);
        ApplyAndSave();
        _repositionAction();
        StatusMessage = "Position reset to default.";
    }

    public void ResetAllSettings()
    {
        _draft = _settingsService.ResetToDefaults();
        _startup.SetEnabled(_draft.StartWithWindows, _draft.LaunchMinimized);
        OnPropertyChanged(string.Empty);
        _repositionAction();
        StatusMessage = "All settings restored to defaults.";
    }

    public void ClearHistory()
    {
        _history.ClearHistory();
        StatusMessage = "Speed history and usage data cleared.";
    }

    public void ResetTodayUsage()
    {
        _history.ResetTodayUsage(null);
        StatusMessage = "Today's usage statistics reset.";
    }

    public void ExportHistoryCsv()
    {
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Filter = "CSV files (*.csv)|*.csv",
            FileName = $"NetPulse-History-{DateTime.Now:yyyyMMdd}.csv"
        };
        if (dlg.ShowDialog() == true)
        {
            _history.ExportHistoryCsv(dlg.FileName, HistoryPeriod.Last30Days, null);
            StatusMessage = $"History exported to {Path.GetFileName(dlg.FileName)}.";
        }
    }

    public void ExportUsageCsv()
    {
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Filter = "CSV files (*.csv)|*.csv",
            FileName = $"NetPulse-Usage-{DateTime.Now:yyyyMMdd}.csv"
        };
        if (dlg.ShowDialog() == true)
        {
            _history.ExportUsageCsv(dlg.FileName, null);
            StatusMessage = $"Usage exported to {Path.GetFileName(dlg.FileName)}.";
        }
    }

    public void OpenDataFolder()
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = _settingsService.DataDirectory,
                UseShellExecute = true
            });
        }
        catch { }
    }

    private void ApplyAndSave()
    {
        _startup.SetEnabled(_draft.StartWithWindows, _draft.LaunchMinimized);
        _settingsService.Save(_draft);
        StatusMessage = "Saved";
    }

    public sealed record ScreenOption(string DeviceName, string DisplayName);
    public sealed record ColorPreset(string Name, string Hex);
    public sealed record OptionItem<T>(string Label, T Value);
}
