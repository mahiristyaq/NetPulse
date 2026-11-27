using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;
using NetPulse.Core.Models;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;

namespace NetPulse.App.WindowsIntegration;

public sealed class ThemeService : IDisposable
{
    private const string PersonalizeKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    public bool IsDarkMode { get; private set; }
    public event EventHandler<bool>? ThemeChanged;

    private ThemePreference _preference = ThemePreference.System;
    private bool _listening;

    public void Initialize(ThemePreference preference)
    {
        _preference = preference;
        if (!_listening)
        {
            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
            _listening = true;
        }
        ApplyTheme(preference);
    }

    public void ApplyTheme(ThemePreference preference)
    {
        _preference = preference;
        bool dark = preference switch
        {
            ThemePreference.Dark => true,
            ThemePreference.Light => false,
            _ => IsWindowsDarkMode()
        };

        bool taskbarDark = preference switch
        {
            ThemePreference.Dark => true,
            ThemePreference.Light => false,
            _ => IsTaskbarDarkMode()
        };

        IsDarkMode = dark;
        UpdateApplicationResources(dark, taskbarDark);
        ApplyDwmToAllWindows(dark);
        ThemeChanged?.Invoke(this, dark);
    }

    public static bool IsWindowsDarkMode()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(PersonalizeKeyPath);
            var val = key?.GetValue("AppsUseLightTheme");
            if (val is int intVal)
                return intVal == 0;
        }
        catch
        {
            // Default to dark if registry unavailable
        }
        return true;
    }

    public static bool IsTaskbarDarkMode()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(PersonalizeKeyPath);
            var val = key?.GetValue("SystemUsesLightTheme");
            if (val is int intVal)
                return intVal == 0;
        }
        catch
        {
        }
        return true;
    }

    public static void ApplyDwmDarkMode(Window window, bool dark)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;
        int value = dark ? 1 : 0;
        NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE, ref value, sizeof(int));
    }

    private static void ApplyDwmToAllWindows(bool dark)
    {
        if (System.Windows.Application.Current is null) return;
        foreach (Window w in System.Windows.Application.Current.Windows)
        {
            ApplyDwmDarkMode(w, dark);
        }
    }

    private static void UpdateApplicationResources(bool dark, bool taskbarDark)
    {
        var res = System.Windows.Application.Current?.Resources;
        if (res is null) return;

        if (taskbarDark)
        {
            SetBrush(res, "TaskbarTextPrimaryBrush", "#F4F6F8");
            SetBrush(res, "TaskbarTextSecondaryBrush", "#B8C0CC");
        }
        else
        {
            SetBrush(res, "TaskbarTextPrimaryBrush", "#141619");
            SetBrush(res, "TaskbarTextSecondaryBrush", "#4B525E");
        }

        if (dark)
        {
            SetBrush(res, "SurfacePrimaryBrush", "#1E1F22");
            SetBrush(res, "SurfaceSecondaryBrush", "#27282D");
            SetBrush(res, "SurfaceCardBrush", "#2B2D33");
            SetBrush(res, "SurfaceHoverBrush", "#34373F");
            SetBrush(res, "BorderSubtleBrush", "#3A3D45");
            SetBrush(res, "TextPrimaryBrush", "#F3F4F6");
            SetBrush(res, "TextSecondaryBrush", "#A1A7B3");
            SetBrush(res, "TextMutedBrush", "#757C8A");
            SetBrush(res, "AccentBrush", "#38BDF8");
            SetBrush(res, "MeterBackgroundBrush", "#E61D1E22");
            SetBrush(res, "MeterBorderBrush", "#40FFFFFF");
            SetBrush(res, "ChartGridBrush", "#26FFFFFF");
            SetBrush(res, "SuccessBrush", "#34D399");
            SetBrush(res, "WarningBrush", "#FBBF24");
            SetBrush(res, "DangerBrush", "#F87171");
        }
        else
        {
            SetBrush(res, "SurfacePrimaryBrush", "#F5F6F8");
            SetBrush(res, "SurfaceSecondaryBrush", "#FFFFFF");
            SetBrush(res, "SurfaceCardBrush", "#FFFFFF");
            SetBrush(res, "SurfaceHoverBrush", "#ECEEF2");
            SetBrush(res, "BorderSubtleBrush", "#E0E3E8");
            SetBrush(res, "TextPrimaryBrush", "#18191B");
            SetBrush(res, "TextSecondaryBrush", "#5B616E");
            SetBrush(res, "TextMutedBrush", "#8C93A0");
            SetBrush(res, "AccentBrush", "#0284C7");
            SetBrush(res, "MeterBackgroundBrush", "#EBFFFFFF");
            SetBrush(res, "MeterBorderBrush", "#30000000");
            SetBrush(res, "ChartGridBrush", "#1A000000");
            SetBrush(res, "SuccessBrush", "#059669");
            SetBrush(res, "WarningBrush", "#D97706");
            SetBrush(res, "DangerBrush", "#DC2626");
        }
    }

    private static void SetBrush(ResourceDictionary res, string key, string hex)
    {
        var color = (Color)ColorConverter.ConvertFromString(hex);
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        res[key] = brush;
    }

    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category == UserPreferenceCategory.General && _preference == ThemePreference.System)
        {
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => ApplyTheme(ThemePreference.System));
        }
    }

    public void Dispose()
    {
        if (_listening)
        {
            SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
            _listening = false;
        }
    }
}
