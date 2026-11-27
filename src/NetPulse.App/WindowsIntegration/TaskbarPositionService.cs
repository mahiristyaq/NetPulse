using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using NetPulse.Core.Models;
using Point = System.Windows.Point;
using Screen = System.Windows.Forms.Screen;

namespace NetPulse.App.WindowsIntegration;

public sealed class TaskbarPositionService
{
    public static void ApplyToolWindowStyles(Window window, bool alwaysOnTop)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;

        int exStyle = NativeMethods.GetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE);
        exStyle |= NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE;
        if (alwaysOnTop)
            exStyle |= NativeMethods.WS_EX_TOPMOST;
        else
            exStyle &= ~NativeMethods.WS_EX_TOPMOST;

        NativeMethods.SetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE, exStyle);

        NativeMethods.SetWindowPos(
            hwnd,
            alwaysOnTop ? NativeMethods.HWND_TOPMOST : NativeMethods.HWND_NOTOPMOST,
            0, 0, 0, 0,
            NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
    }

    public static void EnsureTopMostNoActivate(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;

        NativeMethods.SetWindowPos(
            hwnd,
            NativeMethods.HWND_TOPMOST,
            0, 0, 0, 0,
            NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
    }

    public static bool IsTaskbarAutoHide()
    {
        var data = new NativeMethods.APPBARDATA
        {
            cbSize = (uint)Marshal.SizeOf<NativeMethods.APPBARDATA>()
        };
        uint state = (uint)NativeMethods.SHAppBarMessage(NativeMethods.ABM_GETSTATE, ref data);
        return (state & NativeMethods.ABS_AUTOHIDE) != 0;
    }

    public Rect CalculateTaskbarAdjacentRect(Window window, AppSettings settings)
    {
        var targetScreen = ResolveTargetScreen(settings.TargetScreenDeviceName);
        var dpiScale = GetDpiScale(window, targetScreen);

        double widgetWidthPx = Math.Max(80, window.ActualWidth) * dpiScale;
        double widgetHeightPx = Math.Max(28, window.ActualHeight) * dpiScale;

        // Try to find the taskbar window on the target screen
        if (TryGetTaskbarAndTrayRects(targetScreen, out var taskbarRect, out var trayRect, out int edge))
        {
            double leftPx;
            double topPx;

            if (edge == NativeMethods.ABE_BOTTOM || edge == NativeMethods.ABE_TOP)
            {
                // Vertically centered inside the taskbar strip
                topPx = taskbarRect.Top + (taskbarRect.Height - widgetHeightPx) / 2.0 + settings.TaskbarOffsetY * dpiScale;

                // If taskbar is auto-hidden and collapsed off-screen, clamp inside screen edge
                if (IsTaskbarAutoHide())
                {
                    if (edge == NativeMethods.ABE_BOTTOM && taskbarRect.Top >= targetScreen.Bounds.Bottom - 6)
                    {
                        topPx = targetScreen.Bounds.Bottom - widgetHeightPx - 4 * dpiScale;
                    }
                    else if (edge == NativeMethods.ABE_TOP && taskbarRect.Bottom <= targetScreen.Bounds.Top + 6)
                    {
                        topPx = targetScreen.Bounds.Top + 4 * dpiScale;
                    }
                }

                switch (settings.TaskbarAnchor)
                {
                    case TaskbarHorizontalAnchor.FarLeft:
                        leftPx = taskbarRect.Left + (12 + settings.TaskbarOffsetX) * dpiScale;
                        break;
                    case TaskbarHorizontalAnchor.Center:
                        leftPx = taskbarRect.Left + (taskbarRect.Width - widgetWidthPx) / 2.0 + settings.TaskbarOffsetX * dpiScale;
                        break;
                    default: // NearTrayLeft
                        if (trayRect.Width > 0 && trayRect.Left > taskbarRect.Left)
                        {
                            leftPx = trayRect.Left - widgetWidthPx - settings.TaskbarOffsetX * dpiScale;
                        }
                        else
                        {
                            leftPx = taskbarRect.Right - widgetWidthPx - (180 + settings.TaskbarOffsetX) * dpiScale;
                        }
                        break;
                }

                // Clamp so we never go off-screen or cover the tray
                double minLeft = targetScreen.Bounds.Left + 4 * dpiScale;
                double maxLeft = (trayRect.Width > 0 && settings.TaskbarAnchor == TaskbarHorizontalAnchor.NearTrayLeft)
                    ? trayRect.Left - widgetWidthPx - 4 * dpiScale
                    : targetScreen.Bounds.Right - widgetWidthPx - 4 * dpiScale;
                if (maxLeft < minLeft) maxLeft = minLeft;
                leftPx = Math.Clamp(leftPx, minLeft, maxLeft);
            }
            else
            {
                // Left or Right vertical taskbar
                leftPx = taskbarRect.Left + (taskbarRect.Width - widgetWidthPx) / 2.0 + settings.TaskbarOffsetX * dpiScale;
                topPx = (trayRect.Height > 0 ? trayRect.Top : taskbarRect.Bottom - 120 * dpiScale) - widgetHeightPx - 8 * dpiScale;
                leftPx = Math.Clamp(leftPx, targetScreen.Bounds.Left + 4 * dpiScale, targetScreen.Bounds.Right - widgetWidthPx - 4 * dpiScale);
                topPx = Math.Clamp(topPx, targetScreen.Bounds.Top + 4 * dpiScale, targetScreen.Bounds.Bottom - widgetHeightPx - 4 * dpiScale);
            }

            return new Rect(
                leftPx / dpiScale,
                topPx / dpiScale,
                widgetWidthPx / dpiScale,
                widgetHeightPx / dpiScale);
        }

        // Fallback: bottom-right of working area
        var wa = targetScreen.WorkingArea;
        return new Rect(
            (wa.Right - widgetWidthPx - 12 * dpiScale) / dpiScale,
            (wa.Bottom - widgetHeightPx - 8 * dpiScale) / dpiScale,
            widgetWidthPx / dpiScale,
            widgetHeightPx / dpiScale);
    }

    public Point CalculateFloatingStartPosition(Window window, AppSettings settings)
    {
        var screen = ResolveTargetScreen(settings.TargetScreenDeviceName);
        double dpi = GetDpiScale(window, screen);
        var wa = screen.WorkingArea;

        double w = Math.Max(100, window.ActualWidth);
        double h = Math.Max(36, window.ActualHeight);

        if (!double.IsNaN(settings.FloatingLeft) && !double.IsNaN(settings.FloatingTop))
        {
            // Ensure saved position is still visible on at least one screen
            bool visible = Screen.AllScreens.Any(s =>
                settings.FloatingLeft * dpi >= s.Bounds.Left - 40 &&
                settings.FloatingLeft * dpi <= s.Bounds.Right - 40 &&
                settings.FloatingTop * dpi >= s.Bounds.Top - 20 &&
                settings.FloatingTop * dpi <= s.Bounds.Bottom - 20);

            if (visible)
            {
                return new Point(settings.FloatingLeft, settings.FloatingTop);
            }
        }

        return new Point(
            (wa.Right / dpi) - w - 20,
            (wa.Bottom / dpi) - h - 20);
    }

    public Rect CalculatePopupPosition(Window popup, Window? anchorMeter, AppSettings settings)
    {
        var screen = ResolveTargetScreen(settings.TargetScreenDeviceName);
        double dpi = GetDpiScale(popup, screen);
        double pw = popup.Width > 0 ? popup.Width : 340;
        double ph = popup.Height > 0 ? popup.Height : 430;

        double waLeft = screen.WorkingArea.Left / dpi;
        double waTop = screen.WorkingArea.Top / dpi;
        double waRight = screen.WorkingArea.Right / dpi;
        double waBottom = screen.WorkingArea.Bottom / dpi;

        double left;
        double top;

        if (anchorMeter is not null && anchorMeter.IsVisible)
        {
            left = anchorMeter.Left + anchorMeter.ActualWidth - pw;
            top = anchorMeter.Top - ph - 8;
            if (top < waTop + 8)
            {
                top = anchorMeter.Top + anchorMeter.ActualHeight + 8;
            }
        }
        else
        {
            left = waRight - pw - 12;
            top = waBottom - ph - 12;
        }

        left = Math.Clamp(left, waLeft + 8, Math.Max(waLeft + 8, waRight - pw - 8));
        top = Math.Clamp(top, waTop + 8, Math.Max(waTop + 8, waBottom - ph - 8));

        return new Rect(left, top, pw, ph);
    }

    private static Screen ResolveTargetScreen(string? deviceName)
    {
        if (!string.IsNullOrWhiteSpace(deviceName))
        {
            var match = Screen.AllScreens.FirstOrDefault(s =>
                string.Equals(s.DeviceName, deviceName, StringComparison.OrdinalIgnoreCase));
            if (match is not null) return match;
        }
        return Screen.PrimaryScreen ?? Screen.AllScreens[0];
    }

    private static double GetDpiScale(Window window, Screen screen)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd != IntPtr.Zero)
        {
            uint dpi = NativeMethods.GetDpiForWindow(hwnd);
            if (dpi > 0) return dpi / 96.0;
        }

        var source = PresentationSource.FromVisual(window);
        if (source?.CompositionTarget is not null)
        {
            return source.CompositionTarget.TransformToDevice.M11;
        }

        return 1.0;
    }

    private static bool TryGetTaskbarAndTrayRects(
        Screen targetScreen,
        out NativeMethods.RECT taskbarRect,
        out NativeMethods.RECT trayRect,
        out int edge)
    {
        taskbarRect = default;
        trayRect = default;
        edge = NativeMethods.ABE_BOTTOM;

        if (targetScreen.Primary)
        {
            var shellTray = NativeMethods.FindWindow("Shell_TrayWnd", null);
            if (shellTray == IntPtr.Zero) return false;
            if (!NativeMethods.GetWindowRect(shellTray, out taskbarRect)) return false;

            var data = new NativeMethods.APPBARDATA
            {
                cbSize = (uint)Marshal.SizeOf<NativeMethods.APPBARDATA>(),
                hWnd = shellTray
            };
            if (NativeMethods.SHAppBarMessage(NativeMethods.ABM_GETTASKBARPOS, ref data) != IntPtr.Zero)
            {
                edge = (int)data.uEdge;
            }

            var trayNotify = NativeMethods.FindWindowEx(shellTray, IntPtr.Zero, "TrayNotifyWnd", null);
            if (trayNotify != IntPtr.Zero)
            {
                NativeMethods.GetWindowRect(trayNotify, out trayRect);
            }
            return true;
        }

        // Secondary monitor taskbar
        IntPtr foundSecondary = IntPtr.Zero;
        NativeMethods.EnumWindows((hWnd, _) =>
        {
            if (!NativeMethods.IsWindowVisible(hWnd)) return true;
            var sb = new StringBuilder(64);
            NativeMethods.GetClassName(hWnd, sb, sb.Capacity);
            if (sb.ToString() == "Shell_SecondaryTrayWnd" &&
                NativeMethods.GetWindowRect(hWnd, out var rc))
            {
                int cx = (rc.Left + rc.Right) / 2;
                int cy = (rc.Top + rc.Bottom) / 2;
                if (targetScreen.Bounds.Contains(cx, cy))
                {
                    foundSecondary = hWnd;
                    return false;
                }
            }
            return true;
        }, IntPtr.Zero);

        if (foundSecondary == IntPtr.Zero) return false;
        if (!NativeMethods.GetWindowRect(foundSecondary, out taskbarRect)) return false;

        edge = taskbarRect.Top <= targetScreen.Bounds.Top + 10 ? NativeMethods.ABE_TOP : NativeMethods.ABE_BOTTOM;
        var clockBtn = NativeMethods.FindWindowEx(foundSecondary, IntPtr.Zero, "ClockButton", null);
        if (clockBtn != IntPtr.Zero)
        {
            NativeMethods.GetWindowRect(clockBtn, out trayRect);
        }
        return true;
    }
}
