using System.Windows;
using System.Windows.Controls;
using NetPulse.App.ViewModels;
using NetPulse.App.WindowsIntegration;
using MessageBox = System.Windows.MessageBox;

namespace NetPulse.App.Views;

public partial class SettingsWindow : Window
{
    private readonly SettingsViewModel _vm;
    private readonly ThemeService _themeService;
    private readonly StackPanel[] _sections;

    public SettingsWindow(SettingsViewModel vm, ThemeService themeService)
    {
        InitializeComponent();
        _vm = vm;
        _themeService = themeService;
        DataContext = vm;

        _sections =
        [
            SectionGeneral,
            SectionAppearance,
            SectionNetwork,
            SectionHistory,
            SectionPosition,
            SectionNotifications,
            SectionPrivacy,
            SectionAbout
        ];

        SourceInitialized += (_, _) => ThemeService.ApplyDwmDarkMode(this, _themeService.IsDarkMode);
        Loaded += (_, _) =>
        {
            _vm.RefreshAdapters();
            _vm.RefreshScreens();
        };
    }

    private void OnSectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_sections is null) return;
        int idx = NavList.SelectedIndex;
        for (int i = 0; i < _sections.Length; i++)
        {
            _sections[i].Visibility = i == idx ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private void OnRefreshAdaptersClick(object sender, RoutedEventArgs e) => _vm.RefreshAdapters();
    private void OnExportHistoryClick(object sender, RoutedEventArgs e) => _vm.ExportHistoryCsv();
    private void OnExportUsageClick(object sender, RoutedEventArgs e) => _vm.ExportUsageCsv();
    private void OnResetPositionClick(object sender, RoutedEventArgs e) => _vm.ResetPosition();
    private void OnOpenDataFolderClick(object sender, RoutedEventArgs e) => _vm.OpenDataFolder();
    private async void OnCheckUpdatesClick(object sender, RoutedEventArgs e) => await _vm.CheckForUpdatesAsync();
    private void OnUpdateNowClick(object sender, RoutedEventArgs e) => _vm.OpenUpdateDownloadUrl();
    private void OnRemindLaterClick(object sender, RoutedEventArgs e) => _vm.RemindLaterForUpdate();

    private void OnResetTodayClick(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show("Reset today's data usage counters?", "Confirm Reset", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
        {
            _vm.ResetTodayUsage();
        }
    }

    private void OnClearHistoryClick(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show("Clear all recorded speed history and daily usage data?", "Confirm Clear", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes)
        {
            _vm.ClearHistory();
        }
    }

    private void OnResetAllClick(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show("Restore all settings to their default values?", "Reset Settings", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
        {
            _vm.ResetAllSettings();
        }
    }
}
