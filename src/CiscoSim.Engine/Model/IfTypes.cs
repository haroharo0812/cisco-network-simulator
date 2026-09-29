using System.Text.RegularExpressions;

namespace CiscoSim.Engine;

public enum IfKind { Physical, Mgmt, Loopback, Svi, PortChannel, SubIf, Tunnel, Null, App, Bluetooth, Nic, Team }

/// <summary>インターフェースの種類(名前・略称・並び順)。</summary>
public sealed class IfType
{
    public string Full;       // GigabitEthernet
    public string Short;      // Gi(show interfaces status など)
    public string Cdp;        // Gig(show cdp neighbors の Local Intrfce 列)
    public IfKind Kind;
    public int Order;         // running-config での並び順
    public string Help;       // interface ? で出す説明
    public bool Creatable;    // interface コマンドで新規に作れる(論理インターフェース)
    public int Min, Max;      // 論理インターフェースの番号範囲
    public string Bandwidth;  // 表示用
}

public static class IfTypes
{
    public static readonly IfType IosGi = new() { Full = "GigabitEthernet", Short = "Gi", Cdp = "Gig", Kind = IfKind.Physical, Order = 30, Help = "Gigabit Ethernet IEEE 802.3z" };
    public static readonly IfType IosTe = new() { Full = "TenGigabitEthernet", Short = "Te", Cdp = "Ten", Kind = IfKind.Physical, Order = 31, Help = "Ten Gigabit Ethernet" };
    public static readonly IfType IosTwe = new() { Full = "TwentyFiveGigE", Short = "Twe", Cdp = "Twe", Kind = IfKind.Physical, Order = 32, Help = "Twenty Five GigabitEthernet " };
    public static readonly IfType IosFo = new() { Full = "FortyGigabitEthernet", Short = "Fo", Cdp = "For", Kind = IfKind.Physical, Order = 33, Help = "Forty GigabitEthernet " };
    public static readonly IfType IosHu = new() { Full = "HundredGigE", Short = "Hu", Cdp = "Hun", Kind = IfKind.Physical, Order = 34, Help = "Hundred GigabitEthernet" };
    public static readonly IfType IosAp = new() { Full = "AppGigabitEthernet", Short = "Ap", Cdp = "App", Kind = IfKind.App, Order = 40, Help = "Application Gigabit Ethernet IEEE 802.3z" };
    public static readonly IfType IosBt = new() { Full = "Bluetooth", Short = "Bl", Cdp = "Blu", Kind = IfKind.Bluetooth, Order = 41, Help = "Bluetooth interface" };
    public static readonly IfType IosPo = new() { Full = "Port-channel", Short = "Po", Cdp = "Por", Kind = IfKind.PortChannel, Order = 20, Help = "Ethernet Channel of interfaces", Creatable = true, Min = 1, Max = 128 };
    public static readonly IfType IosVlan = new() { Full = "Vlan", Short = "Vl", Cdp = "Vla", Kind = IfKind.Svi, Order = 50, Help = "Catalyst Vlans", Creatable = true, Min = 1, Max = 4094 };
    public static readonly IfType IosLo = new() { Full = "Loopback", Short = "Lo", Cdp = "Loo", Kind = IfKind.Loopback, Order = 10, Help = "Loopback interface", Creatable = true, Min = 0, Max = 2147483647 };
    public static readonly IfType IosTu = new() { Full = "Tunnel", Short = "Tu", Cdp = "Tun", Kind = IfKind.Tunnel, Order = 15, Help = "Tunnel interface", Creatable = true, Min = 0, Max = 2147483647 };
    public static readonly IfType IosNull = new() { Full = "Null", Short = "Nu", Cdp = "Nul", Kind = IfKind.Null, Order = 5, Help = "Null interface", Min = 0, Max = 0 };

    public static readonly IfType NxEth = new() { Full = "Ethernet", Short = "Eth", Cdp = "Eth", Kind = IfKind.Physical, Order = 30, Help = "Ethernet IEEE 802.3z" };
    public static readonly IfType NxMgmt = new() { Full = "mgmt", Short = "mgmt", Cdp = "mgmt", Kind = IfKind.Mgmt, Order = 25, Help = "Management interface" };
    public static readonly IfType NxPo = new() { Full = "port-channel", Short = "Po", Cdp = "Po", Kind = IfKind.PortChannel, Order = 20, Help = "Port Channel interface", Creatable = true, Min = 1, Max = 4096 };
    public static readonly IfType NxLo = new() { Full = "loopback", Short = "Lo", Cdp = "Lo", Kind = IfKind.Loopback, Order = 10, Help = "Loopback interface", Creatable = true, Min = 0, Max = 1023 };
    public static readonly IfType NxVlan = new() { Full = "Vlan", Short = "Vlan", Cdp = "Vlan", Kind = IfKind.Svi, Order = 50, Help = "Vlan interface", Creatable = true, Min = 1, Max = 4094 };

    public static readonly IfType AsaEth = new() { Full = "Ethernet", Short = "Eth", Cdp = "Eth", Kind = IfKind.Physical, Order = 30, Help = "Ethernet interface" };
    public static readonly IfType AsaMgmt = new() { Full = "Management", Short = "Ma", Cdp = "Man", Kind = IfKind.Mgmt, Order = 40, Help = "Management interface" };

    public static readonly IfType HostNic = new() { Full = "NIC", Short = "NIC", Cdp = "NIC", Kind = IfKind.Nic, Order = 30, Help = "" };
    public static readonly IfType HostTeam = new() { Full = "Team", Short = "Team", Cdp = "Team", Kind = IfKind.Team, Order = 20, Help = "" };

    /// <summary>名前の先頭の英字部分と番号部分に分ける(例: "gi1/0/1" → "gi","1/0/1")。</summary>
    public static (string Type, string Num) Split(string s)
    {
        var m = Regex.Match(s, @"^([A-Za-z][A-Za-z\-]*?)(\d.*)?$");
        if (!m.Success) return (s, "");
        return (m.Groups[1].Value, m.Groups[2].Value);
    }
}
