using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace CodeBridge.Core;

public sealed record NetworkAddress(string Address, string InterfaceName, bool IsTailscale, int Score)
{
    public string Label => IsTailscale ? $"Tailscale · {Address}" : $"{InterfaceName} · {Address}";
}

/// <summary>Finds usable LAN addresses for the setup screen, best first.</summary>
public static class NetworkAddresses
{
    private static readonly string[] VirtualHints =
    {
        "vmware", "virtualbox", "hyper-v", "vethernet", "loopback", "tap-windows", "wintun",
        "npcap", "bluetooth", "isatap", "teredo", "pseudo",
    };

    public static IReadOnlyList<NetworkAddress> GetCandidates()
    {
        var result = new List<NetworkAddress>();
        NetworkInterface[] interfaces;
        try
        {
            interfaces = NetworkInterface.GetAllNetworkInterfaces();
        }
        catch (NetworkInformationException)
        {
            return result;
        }

        foreach (var nic in interfaces)
        {
            if (nic.OperationalStatus != OperationalStatus.Up)
            {
                continue;
            }

            IPInterfaceProperties properties;
            try
            {
                properties = nic.GetIPProperties();
            }
            catch (NetworkInformationException)
            {
                continue;
            }

            var hasGateway = properties.GatewayAddresses.Any(gateway =>
                gateway.Address is not null &&
                gateway.Address.AddressFamily == AddressFamily.InterNetwork &&
                !gateway.Address.Equals(IPAddress.Any));

            foreach (var unicast in properties.UnicastAddresses)
            {
                if (unicast.Address.AddressFamily != AddressFamily.InterNetwork)
                {
                    continue;
                }

                var address = unicast.Address;
                var bytes = address.GetAddressBytes();
                if (IPAddress.IsLoopback(address) || bytes[0] == 0)
                {
                    continue;
                }

                var isTailscale = bytes[0] == 100 && bytes[1] is >= 64 and <= 127;
                var isRfc1918 = bytes[0] == 10 ||
                                (bytes[0] == 172 && bytes[1] is >= 16 and <= 31) ||
                                (bytes[0] == 192 && bytes[1] == 168);
                var isLinkLocal = bytes[0] == 169 && bytes[1] == 254;
                if (!isTailscale && !isRfc1918 && !isLinkLocal)
                {
                    continue;
                }

                var text = (nic.Name + " " + nic.Description).ToLowerInvariant();
                var looksVirtual = VirtualHints.Any(hint => text.Contains(hint, StringComparison.Ordinal));

                if (isTailscale)
                {
                    // Tailscale's adapter name varies; classify it explicitly and
                    // keep it after ordinary LAN interfaces.
                    result.Add(new NetworkAddress(address.ToString(), "Tailscale", true, 40 + (hasGateway ? 5 : 0)));
                    continue;
                }

                if (looksVirtual || isLinkLocal)
                {
                    continue;
                }

                var score = 0;
                score += nic.NetworkInterfaceType switch
                {
                    NetworkInterfaceType.Wireless80211 => 0,
                    NetworkInterfaceType.Ethernet => 10,
                    NetworkInterfaceType.GigabitEthernet => 10,
                    NetworkInterfaceType.FastEthernetT => 10,
                    NetworkInterfaceType.FastEthernetFx => 10,
                    _ => 20,
                };
                if (hasGateway)
                {
                    score -= 5;
                }

                var name = string.IsNullOrWhiteSpace(nic.Name) ? "局域网" : nic.Name;
                result.Add(new NetworkAddress(address.ToString(), name, false, score));
            }
        }

        return result
            .GroupBy(item => item.Address)
            .Select(group => group.OrderBy(item => item.Score).First())
            .OrderBy(item => item.Score)
            .ThenBy(item => item.Address, StringComparer.Ordinal)
            .ToList();
    }

    public static bool IsPrivateOrLoopback(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (IPAddress.IsLoopback(address))
        {
            return true;
        }

        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var bytes = address.GetAddressBytes();
            return bytes[0] == 10 ||
                   (bytes[0] == 172 && bytes[1] is >= 16 and <= 31) ||
                   (bytes[0] == 192 && bytes[1] == 168) ||
                   (bytes[0] == 169 && bytes[1] == 254) ||
                   (bytes[0] == 100 && bytes[1] is >= 64 and <= 127);
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            return address.IsIPv6LinkLocal || address.IsIPv6SiteLocal ||
                   (address.GetAddressBytes()[0] & 0xFE) == 0xFC;
        }

        return false;
    }
}
