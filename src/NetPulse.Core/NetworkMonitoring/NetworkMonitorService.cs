using System.Diagnostics;
using NetPulse.Core.Models;
using NetPulse.Core.Utilities;

namespace NetPulse.Core.NetworkMonitoring;

public interface INetworkMonitorService : IDisposable
{
    event EventHandler<SpeedMeasurement>? MeasurementAvailable;
    event EventHandler<ConnectionStatus>? ConnectionStatusChanged;
    event EventHandler<string>? ActiveAdapterChanged;

    bool IsPaused { get; }
    SpeedMeasurement? LatestMeasurement { get; }
    IReadOnlyList<NetworkAdapterInfo> AvailableAdapters { get; }

    void Start();
    void Stop();
    void Pause();
    void Resume();
    void ResetBaseline();
    void UpdateConfiguration(AdapterSelectionMode mode, string? selectedAdapterId, int intervalMs);
    SpeedMeasurement SampleOnce();
}

public sealed class NetworkMonitorService : INetworkMonitorService
{
    private readonly INetworkAdapterProvider _provider;
    private readonly IAppLogger _logger;
    private readonly object _gate = new();

    private PeriodicTimer? _timer;
    private CancellationTokenSource? _cts;
    private Task? _loopTask;

    private AdapterSelectionMode _mode = AdapterSelectionMode.CurrentActive;
    private string? _selectedAdapterId;
    private int _intervalMs = 1000;
    private bool _isPaused;

    private string? _lastAdapterKey;
    private long _lastTimestampTicks;
    private long _lastRxBytes;
    private long _lastTxBytes;
    private bool _hasBaseline;
    private ConnectionStatus _lastStatus = ConnectionStatus.Disconnected;
    private DateTimeOffset _lastStatusNotifyTime = DateTimeOffset.MinValue;
    private int _cooldownSeconds = 15;

    public event EventHandler<SpeedMeasurement>? MeasurementAvailable;
    public event EventHandler<ConnectionStatus>? ConnectionStatusChanged;
    public event EventHandler<string>? ActiveAdapterChanged;

    public bool IsPaused => _isPaused;
    public SpeedMeasurement? LatestMeasurement { get; private set; }
    public IReadOnlyList<NetworkAdapterInfo> AvailableAdapters { get; private set; } = [];

    public NetworkMonitorService(INetworkAdapterProvider provider, IAppLogger logger)
    {
        _provider = provider;
        _logger = logger;
    }

    public void SetNotificationCooldown(int seconds) => _cooldownSeconds = Math.Max(0, seconds);

    public void Start()
    {
        lock (_gate)
        {
            if (_loopTask is not null) return;
            _cts = new CancellationTokenSource();
            _timer = new PeriodicTimer(TimeSpan.FromMilliseconds(_intervalMs));
            _loopTask = RunLoopAsync(_timer, _cts.Token);
            _logger.Info($"Network monitor started (interval: {_intervalMs} ms, mode: {_mode}).");
        }
    }

    public void Stop()
    {
        CancellationTokenSource? cts;
        PeriodicTimer? timer;
        lock (_gate)
        {
            cts = _cts;
            timer = _timer;
            _cts = null;
            _timer = null;
            _loopTask = null;
        }

        cts?.Cancel();
        timer?.Dispose();
        cts?.Dispose();
        _logger.Info("Network monitor stopped.");
    }

    public void Pause()
    {
        _isPaused = true;
        ResetBaseline();
        _logger.Info("Network monitor paused.");
    }

    public void Resume()
    {
        ResetBaseline();
        _isPaused = false;
        _logger.Info("Network monitor resumed.");
    }

    public void ResetBaseline()
    {
        lock (_gate)
        {
            _hasBaseline = false;
            _lastRxBytes = 0;
            _lastTxBytes = 0;
            _lastTimestampTicks = 0;
        }
    }

    public void UpdateConfiguration(AdapterSelectionMode mode, string? selectedAdapterId, int intervalMs)
    {
        intervalMs = Math.Clamp(intervalMs, 250, 60_000);
        bool restartTimer = false;

        lock (_gate)
        {
            if (_mode != mode || !string.Equals(_selectedAdapterId, selectedAdapterId, StringComparison.Ordinal))
            {
                _mode = mode;
                _selectedAdapterId = selectedAdapterId;
                _hasBaseline = false;
            }

            if (_intervalMs != intervalMs)
            {
                _intervalMs = intervalMs;
                restartTimer = _loopTask is not null;
            }
        }

        if (restartTimer)
        {
            Stop();
            Start();
        }
    }

    private async Task RunLoopAsync(PeriodicTimer timer, CancellationToken token)
    {
        // Take initial baseline immediately
        try
        {
            SampleOnce();
            while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
            {
                if (_isPaused) continue;
                var m = SampleOnce();
                MeasurementAvailable?.Invoke(this, m);
            }
        }
        catch (OperationCanceledException)
        {
            // Expected on stop
        }
        catch (Exception ex)
        {
            _logger.Error("Unexpected error in network monitoring loop.", ex);
        }
    }

    public SpeedMeasurement SampleOnce()
    {
        var snapshots = _provider.GetSnapshots();
        AvailableAdapters = snapshots
            .Select(s => new NetworkAdapterInfo(s.Id, s.Name, s.Description, s.Kind, s.IsUp, s.HasGateway, s.SpeedBitsPerSecond))
            .ToList();

        var now = DateTimeOffset.Now;
        long nowTicks = Stopwatch.GetTimestamp();

        var selected = SelectAdapters(snapshots);
        bool isCombined = _mode == AdapterSelectionMode.CombinedAll;

        string adapterKey;
        string displayName;
        AdapterKind kind;
        ConnectionStatus status;
        long totalRx = 0;
        long totalTx = 0;

        if (selected.Count == 0)
        {
            adapterKey = "none";
            displayName = "No Active Adapter";
            kind = AdapterKind.Unknown;
            status = ConnectionStatus.Disconnected;
        }
        else if (isCombined)
        {
            adapterKey = "combined";
            displayName = $"Combined ({selected.Count} adapters)";
            kind = AdapterKind.Other;
            bool anyUp = selected.Any(a => a.IsUp);
            bool anyGateway = selected.Any(a => a.IsUp && a.HasGateway);
            status = !anyUp ? ConnectionStatus.Disconnected : anyGateway ? ConnectionStatus.Connected : ConnectionStatus.Limited;
            foreach (var a in selected)
            {
                totalRx += a.BytesReceived;
                totalTx += a.BytesSent;
            }
        }
        else
        {
            var primary = selected[0];
            adapterKey = primary.Id;
            displayName = string.IsNullOrWhiteSpace(primary.Name) ? primary.Description : primary.Name;
            kind = primary.Kind;
            status = !primary.IsUp ? ConnectionStatus.Disconnected : primary.HasGateway ? ConnectionStatus.Connected : ConnectionStatus.Limited;
            totalRx = primary.BytesReceived;
            totalTx = primary.BytesSent;
        }

        double dlSpeed = 0;
        double ulSpeed = 0;
        long deltaRx = 0;
        long deltaTx = 0;
        bool adapterChanged = false;
        bool statusChanged = false;

        lock (_gate)
        {
            if (_lastAdapterKey is not null && !string.Equals(_lastAdapterKey, adapterKey, StringComparison.Ordinal))
            {
                _hasBaseline = false;
                adapterChanged = true;
            }

            if (_hasBaseline && _lastTimestampTicks > 0)
            {
                double elapsedSec = (double)(nowTicks - _lastTimestampTicks) / Stopwatch.Frequency;
                if (elapsedSec > 0.05)
                {
                    long rxDiff = totalRx - _lastRxBytes;
                    long txDiff = totalTx - _lastTxBytes;

                    // Guard against counter reset / adapter reset / sleep jump
                    if (rxDiff >= 0 && txDiff >= 0 && elapsedSec < 30.0)
                    {
                        deltaRx = rxDiff;
                        deltaTx = txDiff;
                        dlSpeed = rxDiff / elapsedSec;
                        ulSpeed = txDiff / elapsedSec;
                    }
                }
            }

            _lastAdapterKey = adapterKey;
            _lastTimestampTicks = nowTicks;
            _lastRxBytes = totalRx;
            _lastTxBytes = totalTx;
            _hasBaseline = true;

            if (_lastStatus != status)
            {
                var elapsedSinceNotify = (now - _lastStatusNotifyTime).TotalSeconds;
                if (elapsedSinceNotify >= _cooldownSeconds || _lastStatusNotifyTime == DateTimeOffset.MinValue)
                {
                    statusChanged = true;
                    _lastStatusNotifyTime = now;
                }
                _lastStatus = status;
            }
        }

        var measurement = new SpeedMeasurement(
            now,
            dlSpeed,
            ulSpeed,
            deltaRx,
            deltaTx,
            adapterKey,
            displayName,
            kind,
            isCombined,
            status);

        LatestMeasurement = measurement;

        if (adapterChanged)
        {
            ActiveAdapterChanged?.Invoke(this, displayName);
        }
        if (statusChanged)
        {
            ConnectionStatusChanged?.Invoke(this, status);
        }

        return measurement;
    }

    private List<AdapterSnapshot> SelectAdapters(IReadOnlyList<AdapterSnapshot> snapshots)
    {
        return _mode switch
        {
            AdapterSelectionMode.CombinedAll => snapshots
                .Where(s => s.IsUp && s.Kind != AdapterKind.Unknown)
                .ToList(),

            AdapterSelectionMode.WifiOnly => PickBest(snapshots.Where(s => s.Kind == AdapterKind.WiFi)),
            AdapterSelectionMode.EthernetOnly => PickBest(snapshots.Where(s => s.Kind == AdapterKind.Ethernet)),
            AdapterSelectionMode.VpnOnly => PickBest(snapshots.Where(s => s.Kind == AdapterKind.Vpn)),

            AdapterSelectionMode.SpecificAdapter => string.IsNullOrEmpty(_selectedAdapterId)
                ? PickBest(snapshots)
                : snapshots.Where(s => string.Equals(s.Id, _selectedAdapterId, StringComparison.Ordinal)).Take(1).ToList(),

            _ => PickBest(snapshots)
        };
    }

    private static List<AdapterSnapshot> PickBest(IEnumerable<AdapterSnapshot> candidates)
    {
        var best = candidates
            .OrderByDescending(s => s.IsUp)
            .ThenByDescending(s => s.HasGateway)
            .ThenByDescending(s => s.Kind != AdapterKind.Vpn) // Prefer physical primary if tied, unless VPN has gateway
            .ThenByDescending(s => s.BytesReceived + s.BytesSent)
            .FirstOrDefault();

        return best is null ? [] : [best];
    }

    public void Dispose()
    {
        Stop();
    }
}
