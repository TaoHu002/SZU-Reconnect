using System;
using System.Linq;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

// A saved adapter ID is local to this Windows installation. Do not silently
// switch to a different NIC if the campus cable is unplugged.
internal sealed class Adapter
{
    public int Index { get; private set; }
    public string Id { get; private set; }
    public string Address { get; private set; }
    public string Label { get; private set; }
    public bool Wireless {get;private set;}
    public string Gateway {get;private set;}
    public bool HasGateway { get; private set; }
    public bool IsVirtual { get; private set; }

    public override string ToString() { return Label; }

    // A hint for the picker only. A manually selected virtual NIC can still be
    // valid (for example, a physical port bridged through Hyper-V).
    internal static bool LooksVirtual(string description)
    {
        string s = (description ?? "").ToLowerInvariant();
        return new[] { "virtual", "hyper-v", "vmware", "vbox", "vpn", "sangfor", "tap-windows",
            "wintun", "wireguard", "clash", "tun2socks", "loopback", "zerotier", "tailscale", "虚拟" }
            .Any(s.Contains);
    }

    internal static bool UsableV4(IPAddress address)
    {
        if (address == null || address.AddressFamily != AddressFamily.InterNetwork) return false;
        byte[] a = address.GetAddressBytes();
        return a[0] != 0 && a[0] != 127 && a[0] < 224 && !(a[0] == 169 && a[1] == 254);
    }

    internal static bool SharesSubnet(IPAddress address, IPAddress mask, IPAddress gateway)
    {
        if (!UsableV4(address) || !UsableV4(gateway) || mask == null ||
            mask.AddressFamily != AddressFamily.InterNetwork || mask.Equals(IPAddress.Any)) return false;
        byte[] a = address.GetAddressBytes(), m = mask.GetAddressBytes(), g = gateway.GetAddressBytes();
        for (int i = 0; i < 4; i++) if ((a[i] & m[i]) != (g[i] & m[i])) return false;
        return true;
    }

    internal static Adapter[] Available()
    {
#if UI_PREVIEW
        return new[]{new Adapter {Address="192.0.2.1",Id="00000000-0000-0000-0000-000000000010",
            Index=10,Gateway="192.0.2.254",HasGateway=true,Label="以太网  ·  192.0.2.1  ·  Gigabit Ethernet"},
            new Adapter {Address="192.0.2.2",Id="00000000-0000-0000-0000-000000000011",
            Index=11,HasGateway=true,Label="以太网 2  ·  192.0.2.2  ·  USB Ethernet"},
            new Adapter{Address="192.0.2.3",Id="00000000-0000-0000-0000-000000000012",Wireless=true,
            Gateway="192.0.2.254",Index=12,HasGateway=true,Label="Wi-Fi  ·  192.0.2.3  ·  Wi-Fi 6"}};
#else
        var result = new List<Adapter>();
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up) continue;
            switch (nic.NetworkInterfaceType)
            {
                case NetworkInterfaceType.Wireless80211:
                case NetworkInterfaceType.Ethernet:
                case NetworkInterfaceType.GigabitEthernet:
                case NetworkInterfaceType.FastEthernetFx:
                case NetworkInterfaceType.FastEthernetT:
                    break;
                default:
                    continue;
            }
            try
            {
                var props = nic.GetIPProperties();
                var gateways = props.GatewayAddresses.Select(g => g.Address).Where(UsableV4).ToArray();
                var address = props.UnicastAddresses
                    .Where(a => UsableV4(a.Address) && a.DuplicateAddressDetectionState == DuplicateAddressDetectionState.Preferred)
                    .OrderByDescending(a => gateways.Any(g => SharesSubnet(a.Address, a.IPv4Mask, g)))
                    .ThenByDescending(a => a.PrefixOrigin == PrefixOrigin.Dhcp)
                    .ThenBy(a => a.Address.ToString(), StringComparer.Ordinal)
                    .Select(a => a.Address).FirstOrDefault();
                if (address == null) continue;
                var ipv4 = props.GetIPv4Properties();
                if (ipv4 == null) continue;
                result.Add(new Adapter {
                    Id = nic.Id,
                    Wireless = nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211,
                    Gateway = gateways.Length==1?gateways[0].ToString():null,
                    Index = ipv4.Index,
                    Address = address.ToString(),
                    HasGateway = gateways.Length != 0,
                    IsVirtual = LooksVirtual(nic.Description + " " + nic.Name),
                    Label = nic.Name + "  ·  " + address + "  ·  " + nic.Description
                });
            }
            catch (NetworkInformationException) { /* disconnected while enumerating */ }
            catch (NotSupportedException) { /* interface no longer supports IPv4 */ }
        }
        return result.OrderBy(a => a.IsVirtual).ThenByDescending(a => a.HasGateway)
            .ThenBy(a => a.Wireless).ThenBy(a => a.Label, StringComparer.OrdinalIgnoreCase).ToArray();
#endif
    }

    // A status is descriptive only. Never switch interfaces on an absent link.
    internal static string LinkHint(OperationalStatus status, bool conflict, bool linkLocal, bool usable)
    {
        if(status==OperationalStatus.Down || status==OperationalStatus.LowerLayerDown)
            return "有线链路未接通";
        if(status!=OperationalStatus.Up)return "网卡未就绪";
        if(usable)return "等待网卡稳定";
        if(conflict)return "检测到 IPv4 地址冲突";
        if(linkLocal)return "仅获取到链路本地地址";
        return "等待分配 IPv4 地址";
    }

    internal static string Absence(string id)
    {
        try{
            var card=NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(
                x=>string.Equals(x.Id,id,StringComparison.OrdinalIgnoreCase));
            if(card==null)return "所选网卡未找到";
            var status=card.OperationalStatus;
            if(status!=OperationalStatus.Up)return LinkHint(status,false,false,false);
            var addresses=card.GetIPProperties().UnicastAddresses
                .Where(u=>u.Address.AddressFamily==AddressFamily.InterNetwork).ToArray();
            return LinkHint(status,addresses.Any(u=>u.DuplicateAddressDetectionState==DuplicateAddressDetectionState.Duplicate),
                addresses.Any(u=>{var b=u.Address.GetAddressBytes();return b[0]==169 && b[1]==254;}),
                addresses.Any(u=>UsableV4(u.Address) && u.DuplicateAddressDetectionState==DuplicateAddressDetectionState.Preferred));
        }catch{return "网卡状态暂不可读";}
    }

    public static Adapter Find(string id)
    {
        return Available().FirstOrDefault(a => string.Equals(a.Id, id, StringComparison.OrdinalIgnoreCase));
    }
}
