using System.Windows;
using NetPulse.App.ViewModels;
using NetPulse.App.WindowsIntegration;
using NetPulse.Core.Models;
using NetPulse.Core.Services;
using Brush = System.Windows.Media.Brush;

namespace NetPulse.App.Views;

public partial class DashboardPopupWindow : Window
{
    private readonly AppStateViewModel _state;
    private readonly ISettingsService _settingsService;
    private readonly TaskbarPositionService _positionService;

    public event EventHandler? OpenHistoryRequested;
    public event EventHandler? OpenSettingsRequested;

    public DashboardPopupWindow(
        AppStateViewModel state,
        ISettingsService settingsService,
        TaskbarPositionService positionService)
    {
        InitializeComponent();
        _state = state;
        _settingsService = settingsService;
        _positionService = positionService;
        DataContext = state;

        _state.LiveSamplesUpdated += (_, _) => Dispatcher.BeginInvoke(RefreshChart);
        _state.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(AppStateViewModel.ConnectionStatus) or nameof(AppStateViewModel.IsPaused))
            {
                Dispatcher.BeginInvoke(UpdateBadge);
            }
        };
    }

    public void ShowNearMeter(Window? meterWindow)
    {
        RefreshChart();
        UpdateBadge();
        var rect = _positionService.CalculatePopupPosition(this, meterWindow, _settingsService.Current);
        Left = rect.Left;
        Top = rect.Top;
        Show();
        Activate();
    }

    private void RefreshChart()
    {
        if (!IsVisible) return;
        MiniChart.UnitSystem = _settingsService.Current.UnitSystem;
        MiniChart.Samples = _state.LiveSamples.ToList();
        MiniChart.Refresh();
    }

    private void UpdateBadge()
    {
        if (_state.IsPaused)
        {
            StatusBadgeText.Text = "PAUSED";
            if (TryFindResource("WarningBrush") is Brush b) StatusDot.Fill = b;
        }
        else if (_state.ConnectionStatus == ConnectionStatus.Connected)
        {
            StatusBadgeText.Text = "LIVE";
            if (TryFindResource("SuccessBrush") is Brush b) StatusDot.Fill = b;
        }
        else if (_state.ConnectionStatus == ConnectionStatus.Limited)
        {
            StatusBadgeText.Text = "LIMITED";
            if (TryFindResource("WarningBrush") is Brush b) StatusDot.Fill = b;
        }
        else
        {
            StatusBadgeText.Text = "OFFLINE";
            if (TryFindResource("DangerBrush") is Brush b) StatusDot.Fill = b;
        }
    }

    private void OnDeactivated(object? sender, EventArgs e)
    {
        Hide();
    }

    private void OnOpenHistoryClick(object sender, RoutedEventArgs e)
    {
        Hide();
        OpenHistoryRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnOpenSettingsClick(object sender, RoutedEventArgs e)
    {
        Hide();
        OpenSettingsRequested?.Invoke(this, EventArgs.Empty);
    }
}
