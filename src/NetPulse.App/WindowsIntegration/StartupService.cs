using System.Diagnostics;
using Microsoft.Win32;
using NetPulse.Core.Utilities;

namespace NetPulse.App.WindowsIntegration;

public sealed class StartupService
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AppValueName = "NetPulse";

    private readonly IAppLogger _logger;

    public StartupService(IAppLogger logger)
    {
        _logger = logger;
    }

    public bool IsEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            return key?.GetValue(AppValueName) is string val && !string.IsNullOrWhiteSpace(val);
        }
        catch (Exception ex)
        {
            _logger.Warn($"Could not read startup registry key: {ex.Message}");
            return false;
        }
    }

    public void SetEnabled(bool enabled, bool launchMinimized)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true)
                            ?? Registry.CurrentUser.CreateSubKey(RunKeyPath);

            if (enabled)
            {
                var exePath = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName;
                if (string.IsNullOrEmpty(exePath)) return;

                var command = launchMinimized ? $"\"{exePath}\" --minimized" : $"\"{exePath}\"";
                key.SetValue(AppValueName, command);
                _logger.Info($"Windows startup enabled: {command}");
            }
            else
            {
                key.DeleteValue(AppValueName, throwOnMissingValue: false);
                _logger.Info("Windows startup disabled.");
            }
        }
        catch (Exception ex)
        {
            _logger.Error("Failed to update Windows startup registry key.", ex);
        }
    }
}
