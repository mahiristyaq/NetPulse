using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using NetPulse.Core.Models;
using NetPulse.Core.Utilities;

namespace NetPulse.App.WindowsIntegration;

public sealed class TrayIconService : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly ToolStripMenuItem _showHideItem;
    private readonly ToolStripMenuItem _pauseResumeItem;
    private readonly ToolStripMenuItem _startupItem;
    private readonly Dictionary<(ConnectionStatus Status, bool IsPaused, bool DarkTaskbar), Icon> _iconCache = new();
    private Icon? _currentIcon;

    public event EventHandler? ToggleMeterRequested;
    public event EventHandler? OpenDashboardRequested;
    public event EventHandler? OpenHistoryRequested;
    public event EventHandler? OpenSettingsRequested;
    public event EventHandler? TogglePauseRequested;
    public event EventHandler? ToggleStartupRequested;
    public event EventHandler? ExitRequested;

    public TrayIconService()
    {
        _showHideItem = new ToolStripMenuItem("Show/Hide Meter", null, (_, _) => ToggleMeterRequested?.Invoke(this, EventArgs.Empty));
        var dashboardItem = new ToolStripMenuItem("Dashboard", null, (_, _) => OpenDashboardRequested?.Invoke(this, EventArgs.Empty))
        {
            Font = new Font(SystemFonts.MenuFont ?? SystemFonts.DefaultFont, FontStyle.Bold)
        };
        var historyItem = new ToolStripMenuItem("History", null, (_, _) => OpenHistoryRequested?.Invoke(this, EventArgs.Empty));
        var settingsItem = new ToolStripMenuItem("Settings", null, (_, _) => OpenSettingsRequested?.Invoke(this, EventArgs.Empty));
        _pauseResumeItem = new ToolStripMenuItem("Pause Monitoring", null, (_, _) => TogglePauseRequested?.Invoke(this, EventArgs.Empty));
        _startupItem = new ToolStripMenuItem("Start with Windows", null, (_, _) => ToggleStartupRequested?.Invoke(this, EventArgs.Empty))
        {
            CheckOnClick = false
        };
        var exitItem = new ToolStripMenuItem("Exit", null, (_, _) => ExitRequested?.Invoke(this, EventArgs.Empty));

        var menu = new ContextMenuStrip();
        menu.Items.Add(_showHideItem);
        menu.Items.Add(dashboardItem);
        menu.Items.Add(historyItem);
        menu.Items.Add(settingsItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_pauseResumeItem);
        menu.Items.Add(_startupItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(exitItem);

        _currentIcon = GetOrCreateStatusIcon(ConnectionStatus.Connected, isPaused: false);

        _notifyIcon = new NotifyIcon
        {
            Icon = _currentIcon,
            Text = "NetPulse — Initializing...",
            Visible = true,
            ContextMenuStrip = menu
        };

        _notifyIcon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
            {
                OpenDashboardRequested?.Invoke(this, EventArgs.Empty);
            }
        };
    }

    public void UpdateState(SpeedMeasurement? measurement, UnitSystem unitSystem, bool isPaused, bool isMeterVisible, bool startWithWindows)
    {
        _showHideItem.Text = isMeterVisible ? "Hide Meter" : "Show Meter";
        _pauseResumeItem.Text = isPaused ? "Resume Monitoring" : "Pause Monitoring";
        _startupItem.Checked = startWithWindows;

        string tooltip;
        ConnectionStatus status = measurement?.Status ?? ConnectionStatus.Disconnected;

        if (isPaused)
        {
            tooltip = "NetPulse.mir — Monitoring Paused";
        }
        else if (measurement is null || status == ConnectionStatus.Disconnected)
        {
            tooltip = "NetPulse.mir — Disconnected";
        }
        else
        {
            var dl = SpeedFormatter.FormatSpeed(measurement.DownloadBytesPerSec, unitSystem).FullText;
            var ul = SpeedFormatter.FormatSpeed(measurement.UploadBytesPerSec, unitSystem).FullText;
            tooltip = $"NetPulse.mir ({measurement.AdapterDisplayName})\n↓ {dl}  ↑ {ul}";
        }

        // NotifyIcon.Text max length is 63 chars on Windows
        if (tooltip.Length > 63)
        {
            tooltip = tooltip[..63];
        }
        _notifyIcon.Text = tooltip;

        var nextIcon = GetOrCreateStatusIcon(status, isPaused);
        if (!ReferenceEquals(nextIcon, _currentIcon))
        {
            _currentIcon = nextIcon;
            _notifyIcon.Icon = _currentIcon;
        }
    }

    private Icon GetOrCreateStatusIcon(ConnectionStatus status, bool isPaused)
    {
        bool darkTaskbar = ThemeService.IsTaskbarDarkMode();
        var key = (status, isPaused, darkTaskbar);
        if (!_iconCache.TryGetValue(key, out var icon))
        {
            icon = CreateStatusIcon(status, isPaused, darkTaskbar);
            _iconCache[key] = icon;
        }
        return icon;
    }

    public void ShowNotification(string title, string message, ToolTipIcon icon = ToolTipIcon.Info)
    {
        _notifyIcon.ShowBalloonTip(3500, title, message, icon);
    }

    private static Icon CreateStatusIcon(ConnectionStatus status, bool isPaused, bool darkTaskbar)
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            Color baseColor = isPaused
                ? Color.FromArgb(255, 160, 165, 175)
                : status == ConnectionStatus.Disconnected
                    ? Color.FromArgb(255, 248, 113, 113)
                    : darkTaskbar
                        ? Color.FromArgb(255, 243, 244, 246)
                        : Color.FromArgb(255, 24, 25, 27);

            Color dlColor = isPaused || status == ConnectionStatus.Disconnected
                ? baseColor
                : Color.FromArgb(255, 56, 189, 248);

            Color ulColor = isPaused || status == ConnectionStatus.Disconnected
                ? baseColor
                : Color.FromArgb(255, 167, 139, 250);

            using var dlPen = new Pen(dlColor, 3.2f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            using var ulPen = new Pen(ulColor, 3.2f) { StartCap = LineCap.Round, EndCap = LineCap.Round };

            // Down arrow (left)
            g.DrawLine(dlPen, 10, 6, 10, 24);
            g.DrawLine(dlPen, 5, 19, 10, 25);
            g.DrawLine(dlPen, 15, 19, 10, 25);

            // Up arrow (right)
            g.DrawLine(ulPen, 22, 25, 22, 7);
            g.DrawLine(ulPen, 17, 12, 22, 6);
            g.DrawLine(ulPen, 27, 12, 22, 6);
        }

        IntPtr hIcon = bmp.GetHicon();
        using var temp = Icon.FromHandle(hIcon);
        var cloned = (Icon)temp.Clone();
        DestroyIcon(hIcon);
        return cloned;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr handle);

    public void Dispose()
    {
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        foreach (var icon in _iconCache.Values)
        {
            icon.Dispose();
        }
        _iconCache.Clear();
        _currentIcon = null;
    }
}
