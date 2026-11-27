using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NetPulse.App.ViewModels;
using NetPulse.App.WindowsIntegration;
using NetPulse.Core.Data;
using NetPulse.Core.Models;
using NetPulse.Core.NetworkMonitoring;
using NetPulse.Core.Services;
using NetPulse.Core.Utilities;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;
using MessageBox = System.Windows.MessageBox;

namespace NetPulse.App.Views;

public partial class HistoryWindow : Window
{
    private readonly IHistoryRepository _history;
    private readonly INetworkMonitorService _monitor;
    private readonly ISettingsService _settingsService;
    private readonly AppStateViewModel _state;
    private readonly ThemeService _themeService;

    public HistoryWindow(
        IHistoryRepository history,
        INetworkMonitorService monitor,
        ISettingsService settingsService,
        AppStateViewModel state,
        ThemeService themeService)
    {
        InitializeComponent();
        _history = history;
        _monitor = monitor;
        _settingsService = settingsService;
        _state = state;
        _themeService = themeService;

        SourceInitialized += (_, _) => ThemeService.ApplyDwmDarkMode(this, _themeService.IsDarkMode);
        Loaded += (_, _) => LoadData();
    }

    public void LoadData()
    {
        if (!IsLoaded) return;

        var settings = _settingsService.Current;
        var period = (HistoryPeriod)int.Parse(((ComboBoxItem)PeriodCombo.SelectedItem).Tag.ToString()!);
        bool allAdapters = ((ComboBoxItem)ScopeCombo.SelectedItem).Tag.ToString() == "all";

        string? adapterKey = allAdapters ? null : _monitor.LatestMeasurement?.AdapterKey;
        if (adapterKey == "none") adapterKey = null;

        ScopeSubtitle.Text = allAdapters
            ? "Scope: All Recorded Adapters (Local SQLite)"
            : $"Scope: {_monitor.LatestMeasurement?.AdapterDisplayName ?? "Selected Adapter"}";

        var result = _history.QueryHistory(period, adapterKey);

        PeakDlText.Text = SpeedFormatter.FormatSpeed(result.PeakDownloadBytesPerSec, settings.UnitSystem).FullText;
        PeakUlText.Text = SpeedFormatter.FormatSpeed(result.PeakUploadBytesPerSec, settings.UnitSystem).FullText;
        AvgDlText.Text = SpeedFormatter.FormatSpeed(result.AverageDownloadBytesPerSec, settings.UnitSystem).FullText;
        AvgUlText.Text = SpeedFormatter.FormatSpeed(result.AverageUploadBytesPerSec, settings.UnitSystem).FullText;

        try
        {
            HistoryChart.DownloadBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(settings.DownloadColorHex));
            HistoryChart.UploadBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(settings.UploadColorHex));
        }
        catch { }

        HistoryChart.UnitSystem = settings.UnitSystem;
        HistoryChart.Samples = result.Samples;
        HistoryChart.Refresh();

        var usage = _history.GetUsageSummary(adapterKey, allAdapters || settings.AdapterMode == AdapterSelectionMode.CombinedAll, 0, 0);
        TodayUsageText.Text = $"↓ {SpeedFormatter.FormatBytes(usage.TodayDownloadBytes, settings.UnitSystem)}  |  ↑ {SpeedFormatter.FormatBytes(usage.TodayUploadBytes, settings.UnitSystem)}";
        MonthUsageText.Text = $"↓ {SpeedFormatter.FormatBytes(usage.MonthDownloadBytes, settings.UnitSystem)}  |  ↑ {SpeedFormatter.FormatBytes(usage.MonthUploadBytes, settings.UnitSystem)}";
        SessionUsageText.Text = $"↓ {_state.SessionDownloadText}  |  ↑ {_state.SessionUploadText}";

        var daily = _history.GetDailyUsage(30, adapterKey);
        DailyList.Items.Clear();
        foreach (var d in daily)
        {
            DailyList.Items.Add($"{d.Date:MMM dd}:  ↓ {SpeedFormatter.FormatBytes(d.BytesReceived, settings.UnitSystem)}   ↑ {SpeedFormatter.FormatBytes(d.BytesSent, settings.UnitSystem)}");
        }
    }

    private void OnFilterChanged(object sender, SelectionChangedEventArgs e) => LoadData();
    private void OnRefreshClick(object sender, RoutedEventArgs e) => LoadData();

    private void OnExportHistoryClick(object sender, RoutedEventArgs e)
    {
        var period = (HistoryPeriod)int.Parse(((ComboBoxItem)PeriodCombo.SelectedItem).Tag.ToString()!);
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Filter = "CSV files (*.csv)|*.csv",
            FileName = $"NetPulse-History-{DateTime.Now:yyyyMMdd}.csv"
        };
        if (dlg.ShowDialog() == true)
        {
            _history.ExportHistoryCsv(dlg.FileName, period, null);
            MessageBox.Show("History exported successfully.", "NetPulse", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private void OnExportUsageClick(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Filter = "CSV files (*.csv)|*.csv",
            FileName = $"NetPulse-Usage-{DateTime.Now:yyyyMMdd}.csv"
        };
        if (dlg.ShowDialog() == true)
        {
            _history.ExportUsageCsv(dlg.FileName, null);
            MessageBox.Show("Usage statistics exported successfully.", "NetPulse", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private void OnResetTodayClick(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show("Reset today's data usage counters?", "Confirm Reset", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
        {
            _history.ResetTodayUsage(null);
            _state.RefreshUsageSummary();
            LoadData();
        }
    }

    private void OnClearHistoryClick(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show("Clear all recorded speed history and daily usage data?", "Confirm Clear", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes)
        {
            _history.ClearHistory();
            _state.RefreshUsageSummary();
            LoadData();
        }
    }
}
