using System.Net.NetworkInformation;
using NetPulse.Core.Models;

namespace NetPulse.Core.NetworkMonitoring;

public sealed record AdapterSnapshot(
    string Id,
    string Name,
    string Description,
    AdapterKind Kind,
    bool IsUp,
    bool HasGateway,
    long SpeedBitsPerSecond,
    long BytesReceived,
    long BytesSent);

public interface INetworkAdapterProvider
{
    IReadOnlyList<AdapterSnapshot> GetSnapshots();
}

public sealed class SystemNetworkAdapterProvider : INetworkAdapterProvider
{
    private static readonly string[] VpnKeywords =
    [
        "vpn", "wireguard", "openvpn", "tap-", "tun", "cisco", "anyconnect",
        "fortinet", "forticlient", "pulse", "globalprotect", "tailscale",
        "zerotier", "nordlynx", "proton", "mullvad", "surfshark", "expressvpn",
        "checkpoint", "juniper", "wintun"
    ];

    public IReadOnlyList<AdapterSnapshot> GetSnapshots()
    {
        var interfaces = NetworkInterface.GetAllNetworkInterfaces();
        var list = new List<AdapterSnapshot>(interfaces.Length);

        foreach (var nic in interfaces)
        {
            if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                continue;

            var kind = ClassifyAdapter(nic);
            bool isUp = nic.OperationalStatus == OperationalStatus.Up;

            bool hasGateway = false;
            try
            {
                var ipProps = nic.GetIPProperties();
                hasGateway = ipProps.GatewayAddresses.Any(g =>
                    g.Address is not null &&
                    !g.Address.Equals(System.Net.IPAddress.Any) &&
                    !g.Address.Equals(System.Net.IPAddress.IPv6Any));
            }
            catch
            {
                hasGateway = false;
            }

            long rx = 0;
            long tx = 0;
            try
            {
                var stats = nic.GetIPStatistics();
                rx = stats.BytesReceived;
                tx = stats.BytesSent;
            }
            catch
            {
                // Some virtual/disconnected adapters may throw on GetIPStatistics.
            }

            list.Add(new AdapterSnapshot(
                nic.Id,
                nic.Name,
                nic.Description,
                kind,
                isUp,
                hasGateway,
                nic.Speed,
                rx,
                tx));
        }

        return list;
    }

    public static AdapterKind ClassifyAdapter(NetworkInterface nic)
    {
        var desc = nic.Description ?? string.Empty;
        var name = nic.Name ?? string.Empty;

        if (nic.NetworkInterfaceType is NetworkInterfaceType.Tunnel or NetworkInterfaceType.Ppp)
            return AdapterKind.Vpn;

        foreach (var keyword in VpnKeywords)
        {
            if (desc.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                name.Contains(keyword, StringComparison.OrdinalIgnoreCase))
            {
                return AdapterKind.Vpn;
            }
        }

        return nic.NetworkInterfaceType switch
        {
            NetworkInterfaceType.Wireless80211 => AdapterKind.WiFi,
            NetworkInterfaceType.Ethernet or
            NetworkInterfaceType.Ethernet3Megabit or
            NetworkInterfaceType.FastEthernetT or
            NetworkInterfaceType.FastEthernetFx or
            NetworkInterfaceType.GigabitEthernet => AdapterKind.Ethernet,
            _ => AdapterKind.Other
        };
    }
}
