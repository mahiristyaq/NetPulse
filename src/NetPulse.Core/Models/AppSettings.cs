namespace NetPulse.Core.Models;

public enum WidgetMode
{
    TaskbarAdjacent = 0,
    TrayWithPopup = 1,
    FloatingMini = 2,
    HiddenTrayOnly = 3
}

public enum MeterLayoutMode
{
    StackedWithUnits = 0,   // Mode A: ↓ 2.84 MB/s / ↑ 124 KB/s
    CompactUnits = 1,       // Mode B: ↓ 2.84 / ↑ 124 (compact unit badge)
    SingleLine = 2,         // Mode C: ↓ 2.84 MB/s | ↑ 124 KB/s
    NumbersOnly = 3         // Mode D: ↓ 2.84 MB/s (no labels) / minimal
}

public enum ThemePreference
{
    System = 0,
    Dark = 1,
    Light = 2
}

public enum UnitSystem
{
    Binary = 0,   // 1024-based (KB/s, MB/s, GB/s)
    Decimal = 1   // 1000-based (KB/s, MB/s, GB/s)
}

public enum AdapterSelectionMode
{
    CurrentActive = 0,
    WifiOnly = 1,
    EthernetOnly = 2,
    VpnOnly = 3,
    SpecificAdapter = 4,
    CombinedAll = 5
}

public enum TaskbarHorizontalAnchor
{
    NearTrayLeft = 0,
    FarLeft = 1,
    Center = 2
}

public sealed class AppSettings
{
    // General
    public bool StartWithWindows { get; set; } = false;
    public bool LaunchMinimized { get; set; } = false;
    public bool MinimizeToTray { get; set; } = true;
    public bool ShowMeterOnStartup { get; set; } = true;
    public bool BackgroundMonitoringEnabled { get; set; } = true;
    public bool AlwaysOnTop { get; set; } = true;
    public bool ShowLabels { get; set; } = true;
    public bool ShowDownload { get; set; } = true;
    public bool ShowUpload { get; set; } = true;
    public bool ShowConnectionIndicator { get; set; } = true;

    // Appearance
    public ThemePreference Theme { get; set; } = ThemePreference.System;
    public string FontFamily { get; set; } = "Segoe UI Variable";
    public double FontSize { get; set; } = 12.0;
    public string DownloadColorHex { get; set; } = "#38BDF8";
    public string UploadColorHex { get; set; } = "#A78BFA";
    public bool CompactMode { get; set; } = false;
    public MeterLayoutMode LayoutMode { get; set; } = MeterLayoutMode.StackedWithUnits;
    public double MeterOpacity { get; set; } = 0.96;

    // Network
    public AdapterSelectionMode AdapterMode { get; set; } = AdapterSelectionMode.CurrentActive;
    public string? SelectedAdapterId { get; set; }
    public int RefreshIntervalMs { get; set; } = 1000; // 500, 1000, 2000, 5000
    public UnitSystem UnitSystem { get; set; } = UnitSystem.Binary;

    // History & Statistics
    public bool RecordHistory { get; set; } = true;
    public int RetentionDays { get; set; } = 90; // 30, 90, 180, 365, or 0 (Unlimited)
    public bool AutoResetDailyAtMidnight { get; set; } = true;

    // Position & Display
    public WidgetMode WidgetMode { get; set; } = WidgetMode.TaskbarAdjacent;
    public string? TargetScreenDeviceName { get; set; }
    public TaskbarHorizontalAnchor TaskbarAnchor { get; set; } = TaskbarHorizontalAnchor.NearTrayLeft;
    public int TaskbarOffsetX { get; set; } = 8;
    public int TaskbarOffsetY { get; set; } = 0;
    public double FloatingLeft { get; set; } = double.NaN;
    public double FloatingTop { get; set; } = double.NaN;

    // Notifications
    public bool NotifyOnDisconnect { get; set; } = false;
    public bool NotifyOnReconnect { get; set; } = false;
    public bool NotifyOnAdapterChange { get; set; } = false;
    public int NotificationCooldownSeconds { get; set; } = 15;

    // Privacy & Data
    public bool EnableDiagnosticLogging { get; set; } = true;

    // Updates
    public bool AutoCheckForUpdates { get; set; } = true;
    public string UpdateManifestUrl { get; set; } = "https://raw.githubusercontent.com/mahiristyaq/NetPulse/main/version.json";
    public string? DismissedUpdateVersion { get; set; }
    public DateTimeOffset? DismissedUpdateUntilUtc { get; set; }

    public AppSettings Clone() => (AppSettings)MemberwiseClone();

    public static AppSettings CreateDefaults() => new();
}
