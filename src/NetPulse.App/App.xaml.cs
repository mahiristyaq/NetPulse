using System.IO;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Win32;
using NetPulse.App.ViewModels;
using NetPulse.App.Views;
using NetPulse.App.WindowsIntegration;
using NetPulse.Core.Data;
using NetPulse.Core.Models;
using NetPulse.Core.NetworkMonitoring;
using NetPulse.Core.Services;
using NetPulse.Core.Utilities;
using Application = System.Windows.Application;

namespace NetPulse.App;

public partial class App : Application
{
    private const string MutexName = @"Local\NetPulse_SingleInstance_Mutex_v1";
    private const string ActivateEventName = @"Local\NetPulse_Activate_Event_v1";

    private Mutex? _instanceMutex;
    private EventWaitHandle? _activateEvent;
    private CancellationTokenSource? _ipcCts;

    private ServiceProvider? _services;
    private CompactMeterWindow? _meterWindow;
    private DashboardPopupWindow? _dashboardPopup;
    private HistoryWindow? _historyWindow;
    private SettingsWindow? _settingsWindow;
    private TrayIconService? _trayService;
    private DispatcherTimer? _taskbarWatchTimer;
    private string? _notifiedUpdateVersion;
    private bool _isExiting;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _instanceMutex = new Mutex(true, MutexName, out bool createdNew);
        if (!createdNew)
        {
            try
            {
                using var ev = EventWaitHandle.OpenExisting(ActivateEventName);
                ev.Set();
            }
            catch { }
            Shutdown(0);
            return;
        }

        _activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ActivateEventName);
        StartSingleInstanceListener();

        DispatcherUnhandledException += (_, args) =>
        {
            _services?.GetService<IAppLogger>()?.Error("Unhandled UI exception.", args.Exception);
            args.Handled = true;
        };

        var exeDir = AppContext.BaseDirectory;
        bool isPortable = File.Exists(Path.Combine(exeDir, "portable.flag"));
        string dataDir = isPortable
            ? Path.Combine(exeDir, "data")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NetPulse");

        Directory.CreateDirectory(dataDir);

        var services = new ServiceCollection();
        var logger = new FileLogger(Path.Combine(dataDir, "logs"));
        services.AddSingleton<IAppLogger>(logger);
        services.AddSingleton<ISettingsService>(sp => new SettingsService(dataDir, isPortable, sp.GetRequiredService<IAppLogger>()));
        services.AddSingleton<IHistoryRepository>(sp => new SqliteHistoryRepository(Path.Combine(dataDir, "netpulse.db"), sp.GetRequiredService<IAppLogger>()));
        services.AddSingleton<INetworkAdapterProvider, SystemNetworkAdapterProvider>();
        services.AddSingleton<INetworkMonitorService, NetworkMonitorService>();
        services.AddSingleton<TaskbarPositionService>();
        services.AddSingleton<ThemeService>();
        services.AddSingleton<StartupService>();
        services.AddSingleton<IUpdateService>(sp => new UpdateService(
            sp.GetRequiredService<ISettingsService>(),
            sp.GetRequiredService<IAppLogger>(),
            installedVersion: "1.0.0"));
        services.AddSingleton<TrayIconService>();
        services.AddSingleton<AppStateViewModel>();

        _services = services.BuildServiceProvider();

        var settingsService = _services.GetRequiredService<ISettingsService>();
        var settings = settingsService.Load();
        logger.Enabled = settings.EnableDiagnosticLogging;

        var history = _services.GetRequiredService<IHistoryRepository>();
        history.Initialize();
        history.CompactAndCleanup(settings.RetentionDays);

        var themeService = _services.GetRequiredService<ThemeService>();
        themeService.Initialize(settings.Theme);

        var stateVm = _services.GetRequiredService<AppStateViewModel>();
        var monitor = _services.GetRequiredService<INetworkMonitorService>();
        var posService = _services.GetRequiredService<TaskbarPositionService>();
        var startupService = _services.GetRequiredService<StartupService>();

        // Sync startup registry state with saved preference
        if (settings.StartWithWindows != startupService.IsEnabled())
        {
            startupService.SetEnabled(settings.StartWithWindows, settings.LaunchMinimized);
        }

        _meterWindow = new CompactMeterWindow(stateVm, settingsService, posService);
        _trayService = _services.GetRequiredService<TrayIconService>();

        WireEvents(settingsService, monitor, history, themeService, stateVm, startupService, logger);

        monitor.UpdateConfiguration(settings.AdapterMode, settings.SelectedAdapterId, settings.RefreshIntervalMs);
        if (monitor is NetworkMonitorService nms)
        {
            nms.SetNotificationCooldown(settings.NotificationCooldownSeconds);
        }

        monitor.Start();

        bool launchedMinimized = e.Args.Any(a => string.Equals(a, "--minimized", StringComparison.OrdinalIgnoreCase));
        ApplyWidgetVisibility(settings, launchedMinimized);

        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;

        _taskbarWatchTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _taskbarWatchTimer.Tick += (_, _) =>
        {
            if (_meterWindow is { IsVisible: true } && settingsService.Current.WidgetMode == WidgetMode.TaskbarAdjacent)
            {
                _meterWindow.UpdatePosition();
            }
        };
        _taskbarWatchTimer.Start();

        StartPeriodicUpdateChecks(_services.GetRequiredService<IUpdateService>(), settingsService);

        _ = Task.Delay(TimeSpan.FromSeconds(4)).ContinueWith(_ =>
        {
            if (!_isExiting)
            {
                Dispatcher.BeginInvoke(MemoryOptimizer.TrimWorkingSet);
            }
        }, TaskScheduler.Default);

        logger.Info("NetPulse started successfully.");
    }

    private void WireEvents(
        ISettingsService settingsService,
        INetworkMonitorService monitor,
        IHistoryRepository history,
        ThemeService themeService,
        AppStateViewModel stateVm,
        StartupService startupService,
        IAppLogger logger)
    {
        monitor.MeasurementAvailable += (_, m) =>
        {
            var s = settingsService.Current;
            history.RecordSample(m, s.RecordHistory);
            if (history is SqliteHistoryRepository repo && repo.ShouldRunMaintenance())
            {
                repo.CompactAndCleanup(s.RetentionDays);
            }

            Dispatcher.BeginInvoke(() =>
            {
                stateVm.UpdateFromMeasurement(m);
                _trayService?.UpdateState(m, s.UnitSystem, monitor.IsPaused, _meterWindow?.IsVisible ?? false, s.StartWithWindows);
            });
        };

        monitor.ConnectionStatusChanged += (_, status) =>
        {
            var s = settingsService.Current;
            if (status == ConnectionStatus.Disconnected && s.NotifyOnDisconnect)
            {
                _trayService?.ShowNotification("NetPulse", "Internet connection disconnected.", ToolTipIcon.Warning);
            }
            else if (status == ConnectionStatus.Connected && s.NotifyOnReconnect)
            {
                _trayService?.ShowNotification("NetPulse", "Internet connection restored.", ToolTipIcon.Info);
            }
        };

        monitor.ActiveAdapterChanged += (_, adapterName) =>
        {
            if (settingsService.Current.NotifyOnAdapterChange)
            {
                _trayService?.ShowNotification("NetPulse", $"Active adapter changed to {adapterName}.", ToolTipIcon.Info);
            }
        };

        settingsService.SettingsChanged += (_, s) =>
        {
            logger.Enabled = s.EnableDiagnosticLogging;
            themeService.ApplyTheme(s.Theme);
            monitor.UpdateConfiguration(s.AdapterMode, s.SelectedAdapterId, s.RefreshIntervalMs);
            if (monitor is NetworkMonitorService nms)
            {
                nms.SetNotificationCooldown(s.NotificationCooldownSeconds);
            }

            if (s.BackgroundMonitoringEnabled && monitor.IsPaused)
            {
                monitor.Resume();
                stateVm.IsPaused = false;
            }

            stateVm.ApplySettings(s);
            _meterWindow?.ApplySettingsAndReposition();
            ApplyWidgetVisibility(s, launchedMinimized: false);
            _trayService?.UpdateState(monitor.LatestMeasurement, s.UnitSystem, monitor.IsPaused, _meterWindow?.IsVisible ?? false, s.StartWithWindows);
        };

        _meterWindow!.MeterClicked += (_, _) => ToggleDashboard();
        _meterWindow.OpenHistoryRequested += (_, _) => OpenHistory();
        _meterWindow.OpenSettingsRequested += (_, _) => OpenSettings();
        _meterWindow.TogglePauseRequested += (_, _) => TogglePause(monitor, stateVm, settingsService);
        _meterWindow.HideMeterRequested += (_, _) => _meterWindow.Hide();

        _trayService!.ToggleMeterRequested += (_, _) => ToggleMeterVisibility(settingsService);
        _trayService.OpenDashboardRequested += (_, _) => ToggleDashboard();
        _trayService.OpenHistoryRequested += (_, _) => OpenHistory();
        _trayService.OpenSettingsRequested += (_, _) => OpenSettings();
        _trayService.TogglePauseRequested += (_, _) => TogglePause(monitor, stateVm, settingsService);
        _trayService.ToggleStartupRequested += (_, _) =>
        {
            var next = settingsService.Current.Clone();
            next.StartWithWindows = !next.StartWithWindows;
            startupService.SetEnabled(next.StartWithWindows, next.LaunchMinimized);
            settingsService.Save(next);
        };
        _trayService.ExitRequested += (_, _) => ExitApplication();
    }

    private void ApplyWidgetVisibility(AppSettings s, bool launchedMinimized)
    {
        if (_meterWindow is null) return;

        bool shouldShowMeter = s.WidgetMode is WidgetMode.TaskbarAdjacent or WidgetMode.FloatingMini;
        if (launchedMinimized && !s.ShowMeterOnStartup)
        {
            shouldShowMeter = false;
        }

        if (shouldShowMeter)
        {
            if (!_meterWindow.IsVisible)
            {
                _meterWindow.Show();
            }
            _meterWindow.ApplySettingsAndReposition();
        }
        else if (_meterWindow.IsVisible)
        {
            _meterWindow.Hide();
        }
    }

    private void ToggleMeterVisibility(ISettingsService settingsService)
    {
        if (_meterWindow is null) return;
        if (_meterWindow.IsVisible)
        {
            _meterWindow.Hide();
        }
        else
        {
            if (settingsService.Current.WidgetMode is WidgetMode.TrayWithPopup or WidgetMode.HiddenTrayOnly)
            {
                var next = settingsService.Current.Clone();
                next.WidgetMode = WidgetMode.TaskbarAdjacent;
                settingsService.Save(next);
            }
            else
            {
                _meterWindow.Show();
                _meterWindow.ApplySettingsAndReposition();
            }
        }
    }

    private void ToggleDashboard()
    {
        if (_services is null) return;
        if (_dashboardPopup is null)
        {
            _dashboardPopup = new DashboardPopupWindow(
                _services.GetRequiredService<AppStateViewModel>(),
                _services.GetRequiredService<ISettingsService>(),
                _services.GetRequiredService<TaskbarPositionService>());
            _dashboardPopup.OpenHistoryRequested += (_, _) => OpenHistory();
            _dashboardPopup.OpenSettingsRequested += (_, _) => OpenSettings();
            _dashboardPopup.IsVisibleChanged += (_, args) =>
            {
                if (args.NewValue is false && !_isExiting)
                {
                    MemoryOptimizer.TrimWorkingSet();
                }
            };
        }

        if (_dashboardPopup.IsVisible)
        {
            _dashboardPopup.Hide();
        }
        else
        {
            _dashboardPopup.ShowNearMeter(_meterWindow);
        }
    }

    private void OpenHistory()
    {
        if (_services is null) return;
        if (_historyWindow is null || !_historyWindow.IsLoaded)
        {
            _historyWindow = new HistoryWindow(
                _services.GetRequiredService<IHistoryRepository>(),
                _services.GetRequiredService<INetworkMonitorService>(),
                _services.GetRequiredService<ISettingsService>(),
                _services.GetRequiredService<AppStateViewModel>(),
                _services.GetRequiredService<ThemeService>());
            _historyWindow.Closed += (_, _) =>
            {
                _historyWindow = null;
                if (!_isExiting) MemoryOptimizer.TrimWorkingSet();
            };
            _historyWindow.Show();
        }
        else
        {
            _historyWindow.LoadData();
            _historyWindow.Activate();
        }
    }

    private void OpenSettings()
    {
        if (_services is null) return;
        if (_settingsWindow is null || !_settingsWindow.IsLoaded)
        {
            var vm = new SettingsViewModel(
                _services.GetRequiredService<ISettingsService>(),
                _services.GetRequiredService<INetworkMonitorService>(),
                _services.GetRequiredService<IHistoryRepository>(),
                _services.GetRequiredService<StartupService>(),
                _services.GetRequiredService<IUpdateService>(),
                _services.GetRequiredService<IAppLogger>(),
                () => _meterWindow?.ApplySettingsAndReposition());

            _settingsWindow = new SettingsWindow(vm, _services.GetRequiredService<ThemeService>());
            _settingsWindow.Closed += (_, _) =>
            {
                _settingsWindow = null;
                if (!_isExiting) MemoryOptimizer.TrimWorkingSet();
            };
            _settingsWindow.Show();
        }
        else
        {
            _settingsWindow.Activate();
        }
    }

    private void StartPeriodicUpdateChecks(IUpdateService updateService, ISettingsService settingsService)
    {
        updateService.UpdateAvailable += (_, result) =>
        {
            var latest = result.Manifest?.LatestVersion;
            if (string.IsNullOrWhiteSpace(latest)) return;

            var s = settingsService.Current;
            if (string.Equals(_notifiedUpdateVersion, latest, StringComparison.OrdinalIgnoreCase))
                return;

            if (string.Equals(s.DismissedUpdateVersion, latest, StringComparison.OrdinalIgnoreCase) &&
                s.DismissedUpdateUntilUtc is { } until &&
                until > DateTimeOffset.UtcNow)
            {
                return;
            }

            _notifiedUpdateVersion = latest;
            Dispatcher.BeginInvoke(() =>
            {
                var win = new UpdateNotificationWindow(result, settingsService, updateService);
                win.Show();
            });
        };

        Task.Run(async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            if (_isExiting) return;
            await updateService.CheckForUpdatesAsync(force: false).ConfigureAwait(false);

            using var timer = new PeriodicTimer(TimeSpan.FromHours(6));
            while (await timer.WaitForNextTickAsync().ConfigureAwait(false))
            {
                if (_isExiting) break;
                await updateService.CheckForUpdatesAsync(force: false).ConfigureAwait(false);
            }
        });
    }

    private void TogglePause(INetworkMonitorService monitor, AppStateViewModel stateVm, ISettingsService settingsService)
    {
        if (monitor.IsPaused)
        {
            monitor.Resume();
            stateVm.IsPaused = false;
        }
        else
        {
            monitor.Pause();
            stateVm.IsPaused = true;
        }
        _trayService?.UpdateState(monitor.LatestMeasurement, settingsService.Current.UnitSystem, monitor.IsPaused, _meterWindow?.IsVisible ?? false, settingsService.Current.StartWithWindows);
    }

    private void StartSingleInstanceListener()
    {
        _ipcCts = new CancellationTokenSource();
        var token = _ipcCts.Token;
        Task.Run(() =>
        {
            while (!token.IsCancellationRequested)
            {
                if (_activateEvent?.WaitOne(500) == true)
                {
                    Dispatcher.BeginInvoke(ToggleDashboard);
                }
            }
        }, token);
    }

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume)
        {
            _services?.GetService<INetworkMonitorService>()?.ResetBaseline();
            _services?.GetService<IAppLogger>()?.Info("System resumed from sleep; network baseline reset.");
        }
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        Dispatcher.BeginInvoke(() => _meterWindow?.ApplySettingsAndReposition());
    }

    private void ExitApplication()
    {
        if (_isExiting) return;
        _isExiting = true;

        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        _taskbarWatchTimer?.Stop();
        _ipcCts?.Cancel();

        _services?.GetService<INetworkMonitorService>()?.Stop();
        _trayService?.Dispose();
        _meterWindow?.Close();
        _dashboardPopup?.Close();
        _historyWindow?.Close();
        _settingsWindow?.Close();
        _services?.Dispose();
        _activateEvent?.Dispose();
        _instanceMutex?.ReleaseMutex();
        _instanceMutex?.Dispose();

        Shutdown(0);
    }
}
