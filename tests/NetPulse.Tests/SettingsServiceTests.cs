using NetPulse.Core.Models;
using NetPulse.Core.Services;
using NetPulse.Core.Utilities;

namespace NetPulse.Tests;

public sealed class SettingsServiceTests : IDisposable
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
    private readonly SettingsService _service;

    public SettingsServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"NetPulseSettingsTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _service = new SettingsService(_tempDir, isPortableMode: true, new NullLogger());
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }
        catch
        {
            // Ignore cleanup errors
        }
    }

    [Fact]
    public void Load_WhenNoFileExists_ReturnsDefaultsAndCreatesSettingsFile()
    {
        var loaded = _service.Load();

        Assert.True(File.Exists(_service.SettingsFilePath));
        Assert.Equal(ThemePreference.System, loaded.Theme);
        Assert.Equal(UnitSystem.Binary, loaded.UnitSystem);
        Assert.Equal(1000, loaded.RefreshIntervalMs);
        Assert.Equal(90, loaded.RetentionDays);
        Assert.Equal(WidgetMode.TaskbarAdjacent, loaded.WidgetMode);
        Assert.True(_service.IsPortableMode);
    }

    [Fact]
    public void SaveAndReload_RoundtripsAllSettingsAndRaisesEvent()
    {
        AppSettings? eventPayload = null;
        _service.SettingsChanged += (_, s) => eventPayload = s;

        var custom = new AppSettings
        {
            StartWithWindows = true,
            Theme = ThemePreference.Dark,
            UnitSystem = UnitSystem.Decimal,
            RefreshIntervalMs = 2000,
            RetentionDays = 90,
            FontFamily = "Consolas",
            FontSize = 14.0,
            MeterOpacity = 0.85,
            AdapterMode = AdapterSelectionMode.WifiOnly,
            LayoutMode = MeterLayoutMode.SingleLine,
            WidgetMode = WidgetMode.FloatingMini,
            FloatingLeft = 250,
            FloatingTop = 120,
            NotifyOnDisconnect = true,
            NotificationCooldownSeconds = 45
        };

        _service.Save(custom);

        Assert.NotNull(eventPayload);
        Assert.Equal(ThemePreference.Dark, eventPayload!.Theme);

        // Reload in a fresh service instance pointing to the same directory
        var reloadedService = new SettingsService(_tempDir, isPortableMode: true, new NullLogger());
        var reloaded = reloadedService.Load();

        Assert.True(reloaded.StartWithWindows);
        Assert.Equal(ThemePreference.Dark, reloaded.Theme);
        Assert.Equal(UnitSystem.Decimal, reloaded.UnitSystem);
        Assert.Equal(2000, reloaded.RefreshIntervalMs);
        Assert.Equal(90, reloaded.RetentionDays);
        Assert.Equal("Consolas", reloaded.FontFamily);
        Assert.Equal(14.0, reloaded.FontSize);
        Assert.Equal(0.85, reloaded.MeterOpacity);
        Assert.Equal(AdapterSelectionMode.WifiOnly, reloaded.AdapterMode);
        Assert.Equal(MeterLayoutMode.SingleLine, reloaded.LayoutMode);
        Assert.Equal(WidgetMode.FloatingMini, reloaded.WidgetMode);
        Assert.Equal(250, reloaded.FloatingLeft);
        Assert.Equal(120, reloaded.FloatingTop);
        Assert.True(reloaded.NotifyOnDisconnect);
        Assert.Equal(45, reloaded.NotificationCooldownSeconds);
    }

    [Fact]
    public void Save_SanitizesOutOfRangeAndInvalidValues()
    {
        var invalid = new AppSettings
        {
            FontSize = 99.0,                  // Clamped to [9.0, 22.0]
            MeterOpacity = 0.1,               // Clamped to [0.35, 1.0]
            NotificationCooldownSeconds = 999,// Clamped to [0, 300]
            RefreshIntervalMs = 1234,         // Invalid -> 1000
            RetentionDays = 45,               // Invalid -> 90
            FontFamily = "   "                // Blank -> "Segoe UI Variable"
        };

        _service.Save(invalid);

        Assert.Equal(22.0, _service.Current.FontSize);
        Assert.Equal(0.35, _service.Current.MeterOpacity);
        Assert.Equal(300, _service.Current.NotificationCooldownSeconds);
        Assert.Equal(1000, _service.Current.RefreshIntervalMs);
        Assert.Equal(90, _service.Current.RetentionDays);
        Assert.Equal("Segoe UI Variable", _service.Current.FontFamily);
    }

    [Fact]
    public void Load_WhenJsonIsCorrupt_FallsBackToDefaults()
    {
        File.WriteAllText(_service.SettingsFilePath, "{ not valid json !!!");

        var loaded = _service.Load();

        Assert.Equal(1000, loaded.RefreshIntervalMs);
        Assert.Equal("Segoe UI Variable", loaded.FontFamily);
    }

    [Fact]
    public void ResetToDefaults_RestoresDefaultsAndPersists()
    {
        var modified = AppSettings.CreateDefaults();
        modified.Theme = ThemePreference.Light;
        modified.RefreshIntervalMs = 500;
        modified.FontSize = 18.0;
        _service.Save(modified);

        var reset = _service.ResetToDefaults();

        Assert.Equal(ThemePreference.System, reset.Theme);
        Assert.Equal(1000, reset.RefreshIntervalMs);
        Assert.Equal(12.0, reset.FontSize);

        var reloaded = new SettingsService(_tempDir, isPortableMode: true, new NullLogger()).Load();
        Assert.Equal(ThemePreference.System, reloaded.Theme);
        Assert.Equal(1000, reloaded.RefreshIntervalMs);
    }
}
