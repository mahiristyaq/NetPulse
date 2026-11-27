using System.Text.Json;
using System.Text.Json.Serialization;
using NetPulse.Core.Models;
using NetPulse.Core.Utilities;

namespace NetPulse.Core.Services;

public interface ISettingsService
{
    AppSettings Current { get; }
    string SettingsFilePath { get; }
    string DataDirectory { get; }
    bool IsPortableMode { get; }

    event EventHandler<AppSettings>? SettingsChanged;

    AppSettings Load();
    void Save(AppSettings settings);
    AppSettings ResetToDefaults();
}

public sealed class SettingsService : ISettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals
    };

    private readonly IAppLogger _logger;

    public AppSettings Current { get; private set; } = AppSettings.CreateDefaults();
    public string DataDirectory { get; }
    public string SettingsFilePath { get; }
    public bool IsPortableMode { get; }

    public event EventHandler<AppSettings>? SettingsChanged;

    public SettingsService(string dataDirectory, bool isPortableMode, IAppLogger logger)
    {
        DataDirectory = dataDirectory;
        IsPortableMode = isPortableMode;
        SettingsFilePath = Path.Combine(dataDirectory, "settings.json");
        _logger = logger;
        Directory.CreateDirectory(dataDirectory);
    }

    public AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsFilePath))
            {
                var json = File.ReadAllText(SettingsFilePath);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                if (loaded is not null)
                {
                    Current = Sanitize(loaded);
                    return Current;
                }
            }
        }
        catch (Exception ex)
        {
            _logger.Error("Failed to load settings.json; using defaults.", ex);
        }

        Current = AppSettings.CreateDefaults();
        Save(Current);
        return Current;
    }

    public void Save(AppSettings settings)
    {
        Current = Sanitize(settings.Clone());
        try
        {
            Directory.CreateDirectory(DataDirectory);
            var json = JsonSerializer.Serialize(Current, JsonOptions);
            var tempPath = SettingsFilePath + ".tmp";
            File.WriteAllText(tempPath, json);
            File.Move(tempPath, SettingsFilePath, overwrite: true);
            SettingsChanged?.Invoke(this, Current);
        }
        catch (Exception ex)
        {
            _logger.Error("Failed to save settings.json.", ex);
        }
    }

    public AppSettings ResetToDefaults()
    {
        var defaults = AppSettings.CreateDefaults();
        Save(defaults);
        return defaults;
    }

    private static AppSettings Sanitize(AppSettings s)
    {
        s.FontSize = Math.Clamp(s.FontSize, 9.0, 22.0);
        s.MeterOpacity = Math.Clamp(s.MeterOpacity, 0.35, 1.0);
        s.NotificationCooldownSeconds = Math.Clamp(s.NotificationCooldownSeconds, 0, 300);
        if (s.RefreshIntervalMs is not (500 or 1000 or 2000 or 5000))
        {
            s.RefreshIntervalMs = 1000;
        }
        if (s.RetentionDays is not (0 or 30 or 90 or 180 or 365))
        {
            s.RetentionDays = 90;
        }
        if (string.IsNullOrWhiteSpace(s.FontFamily))
        {
            s.FontFamily = "Segoe UI Variable";
        }
        if (string.IsNullOrWhiteSpace(s.UpdateManifestUrl) ||
            s.UpdateManifestUrl.Contains("mahir-istyaq-raihan/NetPulse", StringComparison.OrdinalIgnoreCase))
        {
            s.UpdateManifestUrl = "https://raw.githubusercontent.com/mahiristyaq/NetPulse/main/version.json";
        }
        return s;
    }
}
