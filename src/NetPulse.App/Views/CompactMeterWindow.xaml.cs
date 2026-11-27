using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using NetPulse.App.ViewModels;
using NetPulse.App.WindowsIntegration;
using NetPulse.Core.Models;
using NetPulse.Core.Services;
using Brush = System.Windows.Media.Brush;
using Point = System.Windows.Point;

namespace NetPulse.App.Views;

public partial class CompactMeterWindow : Window
{
    private readonly AppStateViewModel _state;
    private readonly ISettingsService _settingsService;
    private readonly TaskbarPositionService _positionService;

    private bool _isDragging;
    private Point _dragStartPoint;
    private bool _movedDuringDrag;
    private IntPtr _foregroundHook;
    private NativeMethods.WinEventDelegate? _winEventDelegate;

    public event EventHandler? MeterClicked;
    public event EventHandler? OpenHistoryRequested;
    public event EventHandler? OpenSettingsRequested;
    public event EventHandler? TogglePauseRequested;
    public event EventHandler? HideMeterRequested;

    public CompactMeterWindow(
        AppStateViewModel state,
        ISettingsService settingsService,
        TaskbarPositionService positionService)
    {
        InitializeComponent();
        _state = state;
        _settingsService = settingsService;
        _positionService = positionService;
        DataContext = state;

        SourceInitialized += (_, _) =>
        {
            TaskbarPositionService.ApplyToolWindowStyles(this, _settingsService.Current.AlwaysOnTop);
            UpdatePosition();
            InstallForegroundHook();
        };

        Closed += (_, _) =>
        {
            if (_foregroundHook != IntPtr.Zero)
            {
                NativeMethods.UnhookWinEvent(_foregroundHook);
                _foregroundHook = IntPtr.Zero;
            }
        };

        SizeChanged += (_, _) =>
        {
            if (_settingsService.Current.WidgetMode == WidgetMode.TaskbarAdjacent && !_isDragging)
            {
                UpdatePosition();
            }
        };

        _state.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AppStateViewModel.ConnectionStatus))
            {
                UpdateStatusDot();
            }
        };
    }

    public void ApplySettingsAndReposition()
    {
        var s = _settingsService.Current;
        TaskbarPositionService.ApplyToolWindowStyles(this, s.AlwaysOnTop);

        UpdateStatusDot();
        UpdatePosition();
    }

    public void UpdatePosition()
    {
        if (!IsLoaded) return;
        var s = _settingsService.Current;

        if (s.WidgetMode == WidgetMode.TaskbarAdjacent)
        {
            var rect = _positionService.CalculateTaskbarAdjacentRect(this, s);
            Left = rect.Left;
            Top = rect.Top;
            if (s.AlwaysOnTop)
            {
                TaskbarPositionService.EnsureTopMostNoActivate(this);
            }
        }
        else if (s.WidgetMode == WidgetMode.FloatingMini)
        {
            var pt = _positionService.CalculateFloatingStartPosition(this, s);
            Left = pt.X;
            Top = pt.Y;
        }
    }

    private void InstallForegroundHook()
    {
        if (_foregroundHook != IntPtr.Zero) return;
        _winEventDelegate = (_, _, _, _, _, _, _) =>
        {
            if (IsVisible && _settingsService.Current.AlwaysOnTop)
            {
                Dispatcher.BeginInvoke(() => TaskbarPositionService.EnsureTopMostNoActivate(this));
            }
        };
        _foregroundHook = NativeMethods.SetWinEventHook(
            NativeMethods.EVENT_SYSTEM_FOREGROUND,
            NativeMethods.EVENT_SYSTEM_FOREGROUND,
            IntPtr.Zero,
            _winEventDelegate,
            0,
            0,
            NativeMethods.WINEVENT_OUTOFCONTEXT);
    }

    private void UpdateStatusDot()
    {
        var brushKey = _state.ConnectionStatus switch
        {
            ConnectionStatus.Connected => "SuccessBrush",
            ConnectionStatus.Limited => "WarningBrush",
            _ => "DangerBrush"
        };

        if (TryFindResource(brushKey) is Brush b)
        {
            StatusDotStacked.Fill = b;
            StatusDotSingle.Fill = b;
        }
    }

    private void OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _dragStartPoint = e.GetPosition(this);
        _movedDuringDrag = false;

        if (_settingsService.Current.WidgetMode == WidgetMode.FloatingMini)
        {
            _isDragging = true;
            CaptureMouse();
        }
    }

    private void OnMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_isDragging || e.LeftButton != MouseButtonState.Pressed) return;

        var current = e.GetPosition(this);
        if (Math.Abs(current.X - _dragStartPoint.X) > 3 || Math.Abs(current.Y - _dragStartPoint.Y) > 3)
        {
            _movedDuringDrag = true;
        }

        if (_movedDuringDrag)
        {
            Left += current.X - _dragStartPoint.X;
            Top += current.Y - _dragStartPoint.Y;
        }
    }

    private void OnMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_isDragging)
        {
            _isDragging = false;
            ReleaseMouseCapture();

            if (_movedDuringDrag)
            {
                var updated = _settingsService.Current.Clone();
                updated.FloatingLeft = Left;
                updated.FloatingTop = Top;
                _settingsService.Save(updated);
                return;
            }
        }

        MeterClicked?.Invoke(this, EventArgs.Empty);
    }

    private void OnMouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        var menu = new ContextMenu();

        var dash = new MenuItem { Header = "Open Dashboard" };
        dash.Click += (_, _) => MeterClicked?.Invoke(this, EventArgs.Empty);

        var hist = new MenuItem { Header = "History & Statistics" };
        hist.Click += (_, _) => OpenHistoryRequested?.Invoke(this, EventArgs.Empty);

        var settings = new MenuItem { Header = "Settings" };
        settings.Click += (_, _) => OpenSettingsRequested?.Invoke(this, EventArgs.Empty);

        var pause = new MenuItem { Header = _state.IsPaused ? "Resume Monitoring" : "Pause Monitoring" };
        pause.Click += (_, _) => TogglePauseRequested?.Invoke(this, EventArgs.Empty);

        var hide = new MenuItem { Header = "Hide Meter" };
        hide.Click += (_, _) => HideMeterRequested?.Invoke(this, EventArgs.Empty);

        menu.Items.Add(dash);
        menu.Items.Add(hist);
        menu.Items.Add(settings);
        menu.Items.Add(new Separator());
        menu.Items.Add(pause);
        menu.Items.Add(hide);
        menu.IsOpen = true;
    }
}
