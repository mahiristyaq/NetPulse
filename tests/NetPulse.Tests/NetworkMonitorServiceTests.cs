using NetPulse.Core.Models;
using NetPulse.Core.NetworkMonitoring;
using NetPulse.Core.Utilities;

namespace NetPulse.Tests;

public sealed class NetworkMonitorServiceTests : IDisposable
{
    private sealed class FakeAdapterProvider : INetworkAdapterProvider
    {
        public IReadOnlyList<AdapterSnapshot> Snapshots { get; set; } = [];
        public IReadOnlyList<AdapterSnapshot> GetSnapshots() => Snapshots;
    }

    private sealed class NullLogger : IAppLogger
    {
        public bool Enabled { get; set; } = true;
        public string LogDirectory => Path.GetTempPath();
        public void Info(string message) { }
        public void Warn(string message) { }
        public void Error(string message, Exception? ex = null) { }
    }

    private readonly FakeAdapterProvider _provider = new();
    private readonly NetworkMonitorService _service;

    public NetworkMonitorServiceTests()
    {
        _service = new NetworkMonitorService(_provider, new NullLogger());
    }

    public void Dispose()
    {
        _service.Dispose();
    }

    private static AdapterSnapshot MakeAdapter(
        string id,
        string name,
        AdapterKind kind,
        bool isUp = true,
        bool hasGateway = true,
        long rx = 0,
        long tx = 0) =>
        new(id, name, $"{name} Desc", kind, isUp, hasGateway, 1_000_000_000, rx, tx);

    [Fact]
    public void SampleOnce_CalculatesRealDeltaAndSpeed_AfterElapsedTime()
    {
        _provider.Snapshots = [MakeAdapter("eth0", "Ethernet", AdapterKind.Ethernet, rx: 1000, tx: 500)];
        var first = _service.SampleOnce();

        Assert.Equal(0, first.DeltaBytesReceived);
        Assert.Equal(0, first.DeltaBytesSent);
        Assert.Equal(0, first.DownloadBytesPerSec);
        Assert.Equal(0, first.UploadBytesPerSec);

        Thread.Sleep(100); // Ensure elapsedSec > 0.05s threshold
        _provider.Snapshots = [MakeAdapter("eth0", "Ethernet", AdapterKind.Ethernet, rx: 101_000, tx: 25_500)];
        var second = _service.SampleOnce();

        Assert.Equal(100_000, second.DeltaBytesReceived);
        Assert.Equal(25_000, second.DeltaBytesSent);
        Assert.True(second.DownloadBytesPerSec > 0);
        Assert.True(second.UploadBytesPerSec > 0);
        Assert.True(second.DownloadBytesPerSec > second.UploadBytesPerSec);
        Assert.Same(second, _service.LatestMeasurement);
    }

    [Fact]
    public void SampleOnce_AdapterSelectionModes_SelectExpectedAdapters()
    {
        var wifi = MakeAdapter("wifi0", "Wi-Fi", AdapterKind.WiFi, isUp: true, hasGateway: true, rx: 500, tx: 100);
        var eth = MakeAdapter("eth0", "Ethernet", AdapterKind.Ethernet, isUp: true, hasGateway: true, rx: 1000, tx: 200);
        var vpn = MakeAdapter("vpn0", "WireGuard", AdapterKind.Vpn, isUp: true, hasGateway: true, rx: 2000, tx: 300);
        _provider.Snapshots = [wifi, eth, vpn];

        // CurrentActive prefers physical over VPN when both are up with gateway, then highest traffic (eth > wifi)
        _service.UpdateConfiguration(AdapterSelectionMode.CurrentActive, null, 1000);
        var active = _service.SampleOnce();
        Assert.Equal("eth0", active.AdapterKey);
        Assert.Equal(AdapterKind.Ethernet, active.AdapterKind);
        Assert.False(active.IsCombined);

        // WifiOnly
        _service.UpdateConfiguration(AdapterSelectionMode.WifiOnly, null, 1000);
        var wifiResult = _service.SampleOnce();
        Assert.Equal("wifi0", wifiResult.AdapterKey);
        Assert.Equal(AdapterKind.WiFi, wifiResult.AdapterKind);

        // EthernetOnly
        _service.UpdateConfiguration(AdapterSelectionMode.EthernetOnly, null, 1000);
        var ethResult = _service.SampleOnce();
        Assert.Equal("eth0", ethResult.AdapterKey);

        // VpnOnly
        _service.UpdateConfiguration(AdapterSelectionMode.VpnOnly, null, 1000);
        var vpnResult = _service.SampleOnce();
        Assert.Equal("vpn0", vpnResult.AdapterKey);
        Assert.Equal(AdapterKind.Vpn, vpnResult.AdapterKind);

        // SpecificAdapter
        _service.UpdateConfiguration(AdapterSelectionMode.SpecificAdapter, "wifi0", 1000);
        var specificResult = _service.SampleOnce();
        Assert.Equal("wifi0", specificResult.AdapterKey);

        // CombinedAll sums all up adapters
        _service.UpdateConfiguration(AdapterSelectionMode.CombinedAll, null, 1000);
        var combinedBaseline = _service.SampleOnce();
        Assert.Equal("combined", combinedBaseline.AdapterKey);
        Assert.True(combinedBaseline.IsCombined);
        Assert.Equal("Combined (3 adapters)", combinedBaseline.AdapterDisplayName);

        Thread.Sleep(100);
        _provider.Snapshots =
        [
            MakeAdapter("wifi0", "Wi-Fi", AdapterKind.WiFi, rx: 1500, tx: 200),
            MakeAdapter("eth0", "Ethernet", AdapterKind.Ethernet, rx: 3000, tx: 400),
            MakeAdapter("vpn0", "WireGuard", AdapterKind.Vpn, rx: 2500, tx: 500)
        ];
        var combinedSample = _service.SampleOnce();
        Assert.Equal(1000 + 2000 + 500, combinedSample.DeltaBytesReceived);
        Assert.Equal(100 + 200 + 200, combinedSample.DeltaBytesSent);
    }

    [Fact]
    public void SampleOnce_NegativeDeltaOrCounterReset_OutputsZeroAndResetsBaseline()
    {
        _provider.Snapshots = [MakeAdapter("eth0", "Ethernet", AdapterKind.Ethernet, rx: 50_000, tx: 20_000)];
        _service.SampleOnce();

        Thread.Sleep(80);
        // Simulate counter reset (e.g. adapter disable/enable)
        _provider.Snapshots = [MakeAdapter("eth0", "Ethernet", AdapterKind.Ethernet, rx: 1_000, tx: 500)];
        var resetSample = _service.SampleOnce();

        Assert.Equal(0, resetSample.DeltaBytesReceived);
        Assert.Equal(0, resetSample.DeltaBytesSent);
        Assert.Equal(0, resetSample.DownloadBytesPerSec);
        Assert.Equal(0, resetSample.UploadBytesPerSec);

        // Subsequent sample should measure from the new baseline (1000 / 500)
        Thread.Sleep(80);
        _provider.Snapshots = [MakeAdapter("eth0", "Ethernet", AdapterKind.Ethernet, rx: 5_000, tx: 2_500)];
        var recoveredSample = _service.SampleOnce();

        Assert.Equal(4_000, recoveredSample.DeltaBytesReceived);
        Assert.Equal(2_000, recoveredSample.DeltaBytesSent);
        Assert.True(recoveredSample.DownloadBytesPerSec > 0);
    }

    [Fact]
    public void PauseResumeAndResetBaseline_BehaveCorrectly()
    {
        _provider.Snapshots = [MakeAdapter("eth0", "Ethernet", AdapterKind.Ethernet, rx: 10_000, tx: 5_000)];
        _service.SampleOnce();

        _service.Pause();
        Assert.True(_service.IsPaused);

        Thread.Sleep(80);
        _provider.Snapshots = [MakeAdapter("eth0", "Ethernet", AdapterKind.Ethernet, rx: 90_000, tx: 45_000)];
        // Even if SampleOnce is called manually, Pause() called ResetBaseline() so delta is 0
        var afterPause = _service.SampleOnce();
        Assert.Equal(0, afterPause.DeltaBytesReceived);

        _service.Resume();
        Assert.False(_service.IsPaused);

        Thread.Sleep(80);
        _provider.Snapshots = [MakeAdapter("eth0", "Ethernet", AdapterKind.Ethernet, rx: 120_000, tx: 60_000)];
        // Resume() also resets baseline, so first sample after Resume is a new baseline (0 delta)
        var firstAfterResume = _service.SampleOnce();
        Assert.Equal(0, firstAfterResume.DeltaBytesReceived);

        // ResetBaseline() explicitly clears baseline
        Thread.Sleep(80);
        _provider.Snapshots = [MakeAdapter("eth0", "Ethernet", AdapterKind.Ethernet, rx: 150_000, tx: 75_000)];
        _service.ResetBaseline();
        var afterReset = _service.SampleOnce();
        Assert.Equal(0, afterReset.DeltaBytesReceived);
    }

    [Fact]
    public void ConnectionStatusChanged_And_ActiveAdapterChanged_EventsFire()
    {
        _service.SetNotificationCooldown(0);

        var statusEvents = new List<ConnectionStatus>();
        var adapterEvents = new List<string>();
        _service.ConnectionStatusChanged += (_, s) => statusEvents.Add(s);
        _service.ActiveAdapterChanged += (_, name) => adapterEvents.Add(name);

        // Initial sample: Disconnected -> Connected on eth0 (ActiveAdapterChanged does NOT fire on first sample)
        _provider.Snapshots = [MakeAdapter("eth0", "Ethernet", AdapterKind.Ethernet, isUp: true, hasGateway: true, rx: 100)];
        _service.SampleOnce();

        Assert.Single(statusEvents);
        Assert.Equal(ConnectionStatus.Connected, statusEvents[0]);
        Assert.Empty(adapterEvents);

        // Switch primary adapter to Wi-Fi with no gateway (Limited)
        _provider.Snapshots = [MakeAdapter("wifi0", "Wi-Fi", AdapterKind.WiFi, isUp: true, hasGateway: false, rx: 200)];
        _service.SampleOnce();

        Assert.Equal(2, statusEvents.Count);
        Assert.Equal(ConnectionStatus.Limited, statusEvents[1]);
        Assert.Single(adapterEvents);
        Assert.Equal("Wi-Fi", adapterEvents[0]);

        // Disconnect all adapters
        _provider.Snapshots = [];
        var noneSample = _service.SampleOnce();

        Assert.Equal("none", noneSample.AdapterKey);
        Assert.Equal(3, statusEvents.Count);
        Assert.Equal(ConnectionStatus.Disconnected, statusEvents[2]);
        Assert.Equal(2, adapterEvents.Count);
        Assert.Equal("No Active Adapter", adapterEvents[1]);
    }
}
