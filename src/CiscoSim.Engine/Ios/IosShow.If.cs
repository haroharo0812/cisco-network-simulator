using System.Text;

namespace CiscoSim.Engine;

public static partial class IosShow
{
    static int H(string s) { unchecked { int h = 17; foreach (var ch in s) h = h * 31 + ch; return Math.Abs(h); } }

    /// <summary>show の対象になるインターフェース(IOS の表示順)。</summary>
    public static IEnumerable<Iface> ShowOrder(Device d)
    {
        var all = d.Live.Where(i => i.Kind != IfKind.Null).ToList();
        var first = all.Where(i => i.Kind == IfKind.Svi && i.Num == "1");
        var phys = all.Where(i => i.Kind is IfKind.Mgmt or IfKind.Physical or IfKind.App && !i.IsSub).OrderBy(i => i.Spec?.Mgmt == true ? 0 : 1).ThenBy(i => i.Type.Order).ThenBy(IosRun.SortKey);
        var subs = all.Where(i => i.IsSub).OrderBy(IosRun.SortKey);
        var bt = all.Where(i => i.Kind == IfKind.Bluetooth);
        var rest = all.Where(i => i.Kind is IfKind.PortChannel or IfKind.Loopback or IfKind.Tunnel || i.Kind == IfKind.Svi && i.Num != "1").OrderBy(i => i.Kind == IfKind.Svi ? 2 : i.Kind == IfKind.PortChannel ? 0 : 1).ThenBy(IosRun.SortKey);
        return first.Concat(phys).Concat(subs).Concat(bt).Concat(rest);
    }

    static string LineState(Iface i, out string proto, out string paren)
    {
        paren = null;
        if (i.AdminDown) { proto = "down"; paren = i.IsSwitchport || i.Dev.P.IsSwitch && i.Kind == IfKind.Physical ? "disabled" : null; return "administratively down"; }
        if (i.Kind is IfKind.Physical or IfKind.PortChannel or IfKind.Mgmt)
        {
            if (i.ErrDisabled != null) { proto = "down"; paren = "err-disabled"; return "down"; }
            if (i.Op.Bundled && i.Dev.P.IsSwitch) { proto = i.Op.PhyUp ? "up" : "down"; paren = i.Op.PhyUp ? "connected" : "notconnect"; return i.Op.PhyUp ? "up" : "down"; }
            if (i.Dev.P.IsSwitch && (i.IsSwitchport || i.Kind == IfKind.Physical)) paren = i.Op.PhyUp ? (i.Op.ChFlag == 's' ? "suspended" : "connected") : "notconnect";
        }
        proto = i.Op.Up ? "up" : "down";
        return i.Op.PhyUp ? "up" : "down";
    }

    static string Bw(Iface i) => i.BandwidthKbps.ToString();

    static int Dly(Iface i) => i.Cfg.DelayTensUs is int d ? d * 10 : i.Kind switch { IfKind.Loopback => 5000, IfKind.Tunnel => 50000, _ => i.SpeedMbps >= 1000 || i.Kind is IfKind.Svi or IfKind.PortChannel ? 10 : 100 };

    static string SpeedText(int mbps) => mbps >= 1000 && mbps % 1000 == 0 ? $"{mbps / 1000}Gb/s" : $"{mbps}Mb/s";

    static string MediaOf(Iface i)
    {
        if (i.Spec?.Media != null) return i.Spec.Media;
        if (i.Transceiver != null) return i.Transceiver switch
        {
            "SFP-10G-SR" => "SFP-10GBase-SR",
            "SFP-25G-SR-S" => "SFP-25GBase-SR",
            "QSFP-100G-SR4-S" => "QSFP 100G SR4",
            "GLC-SX-MMD" => "1000BaseSX SFP",
            _ => i.Transceiver
        };
        return "unknown";
    }

    static (long InP, long OutP, long InB, long OutB, long InBc, long OutBc, long InMc, int InRate, int OutRate, int InPps, int OutPps) Counters(Iface i, Network net)
    {
        if (!i.Op.PhyUp && i.InPkts == 0) return (0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
        var since = i.CountersCleared == DateTime.MinValue || i.CountersCleared == default ? i.Dev.BootTime : i.CountersCleared;
        double secs = Math.Max(1, (net.Now - since).TotalSeconds);
        int h = H(i.Dev.Name + i.Name);
        bool host = i.PeerIface?.Dev.IsHost == true;
        bool uplink = i.PeerIface != null && !i.PeerIface.Dev.IsHost;
        double pps = !i.Op.PhyUp ? 0 : host ? 3 + h % 7 : uplink ? 180 + h % 900 : i.Kind == IfKind.Svi ? 20 + h % 50 : 1 + h % 3;
        long inP = (long)(pps * secs) + i.InPkts, outP = (long)(pps * 1.7 * secs) + i.OutPkts;
        long inB = inP * (380 + h % 400) + i.InBytes, outB = outP * (420 + h % 500) + i.OutBytes;
        long inBc = inP / 40, outBc = outP / 25, inMc = inP / 30;
        int inRate = (int)(pps * (380 + h % 400) * 8), outRate = (int)(pps * 1.7 * (420 + h % 500) * 8);
        return (inP, outP, inB, outB, inBc, outBc, inMc, inRate / 1000 * 1000, outRate / 1000 * 1000, (int)pps, (int)(pps * 1.7));
    }

    // ======================= show interfaces =======================
    public static void Interfaces(CmdCtx c)
    {
        var d = c.Dev;
        var r = c.A.If("if");
        var list = r != null ? new List<Iface> { IosCli.IfOf(d, r) } : ShowOrder(d).ToList();
        if (list[0] == null) { c.Wl("% Invalid interface"); return; }
        var sb = new StringBuilder();
        foreach (var i in list) sb.Append(IfDetail(i, c.Net));
        c.W(sb.ToString());
    }

    public static string IfDetail(Iface i, Network net)
    {
        var d = i.Dev;
        var sb = new StringBuilder();
        var st = LineState(i, out var proto, out var paren);
        sb.Append($"{i.Name} is {st}, line protocol is {proto}{(paren != null ? $" ({paren})" : "")} \n");
        if (i.Kind == IfKind.Svi) sb.Length -= 2 - 1; // 下で Autostate を付ける
        if (i.Kind == IfKind.Svi) { sb.Length--; sb.Append(" , Autostate Enabled\n"); }
        string hw = i.Kind switch
        {
            IfKind.Svi => "Ethernet SVI",
            IfKind.Loopback => "Loopback",
            IfKind.PortChannel => "EtherChannel",
            IfKind.Tunnel => "Tunnel",
            IfKind.App => "App-hosting Gigabit Ethernet",
            IfKind.Bluetooth => "BT management port",
            _ when !d.P.IsSwitch && i.Kind is IfKind.Physical or IfKind.SubIf => d.P.Pid.StartsWith("ASR") ? "BUILT-IN-2T+6X1GE" : d.P.Pid,
            _ => i.Type.Full switch { "TenGigabitEthernet" => "Ten Gigabit Ethernet", "TwentyFiveGigE" => "Twenty Five Gigabit Ethernet", "HundredGigE" => "Hundred Gigabit Ethernet", _ => "Gigabit Ethernet" }
        };
        if (i.Kind == IfKind.Loopback || i.Kind == IfKind.Tunnel) sb.Append($"  Hardware is {hw}\n");
        else sb.Append($"  Hardware is {hw}, address is {i.Mac} (bia {i.Mac})\n");
        if (i.Cfg.Description != null) sb.Append($"  Description: {i.Cfg.Description}\n");
        if (i.PrimaryIp != null) sb.Append($"  Internet address is {i.PrimaryIp}/{i.PrimaryMask.Value.MaskLen()}\n");
        if (i.Kind == IfKind.PortChannel && i.IsSwitchport == false && false) { }
        sb.Append($"  MTU {i.Mtu} bytes, BW {Bw(i)} Kbit/sec, DLY {Dly(i)} usec, \n");
        var ct = Counters(i, net);
        int txl = Math.Max(1, (int)(ct.OutRate / (double)Math.Max(1, i.BandwidthKbps * 1000) * 255)), rxl = Math.Max(1, (int)(ct.InRate / (double)Math.Max(1, i.BandwidthKbps * 1000) * 255));
        sb.Append($"     reliability 255/255, txload {txl}/255, rxload {rxl}/255\n");
        if (i.IsSub && i.Cfg.Dot1qVlan != null) sb.Append($"  Encapsulation 802.1Q Virtual LAN, Vlan ID  {i.Cfg.Dot1qVlan}.\n");
        else sb.Append($"  Encapsulation {(i.Kind == IfKind.Loopback ? "LOOPBACK" : i.Kind == IfKind.Tunnel ? "TUNNEL" : "ARPA")}, loopback not set\n");
        if (i.Kind != IfKind.Tunnel) sb.Append("  Keepalive set (10 sec)\n");
        if (i.Kind is IfKind.Physical or IfKind.Mgmt && !i.IsSub)
        {
            if (!i.Op.PhyUp && (i.Cfg.Duplex is null or "auto")) sb.Append($"  Auto-duplex, Auto-speed, media type is {MediaOf(i)}\n");
            else if (i.Spec?.Media?.Contains("BaseTX") == true || i.Spec?.Media == "RJ45")
                sb.Append($"  {(i.Op.Duplex == "half" ? "Half" : "Full")}-duplex, {SpeedText(i.SpeedMbps)}, media type is {MediaOf(i)}\n");
            else sb.Append($"  Full-duplex, {SpeedText(i.SpeedMbps)}, link type is auto, media type is {MediaOf(i)}\n");
            sb.Append("  input flow-control is on, output flow-control is unsupported \n");
        }
        if (i.Kind == IfKind.PortChannel)
        {
            var mem = i.Op.Members;
            sb.Append($"  {(i.Op.PhyUp ? "Full-duplex" : "Auto-duplex")}, {(i.Op.PhyUp ? SpeedText(i.SpeedMbps) : "Auto-speed")}, link type is auto, media type is N/A\n");
            sb.Append("  input flow-control is on, output flow-control is unsupported \n");
            sb.Append($"  Members in this channel: {string.Join(" ", mem.Where(m => m.Op.Bundled).Select(m => m.Short))} \n");
        }
        if (i.Kind != IfKind.Loopback && i.Kind != IfKind.Tunnel) sb.Append("  ARP type: ARPA, ARP Timeout 04:00:00\n");
        sb.Append(i.Op.PhyUp ? "  Last input 00:00:00, output 00:00:00, output hang never\n" : "  Last input never, output never, output hang never\n");
        sb.Append($"  Last clearing of \"show interface\" counters {(i.CountersCleared == default || i.CountersCleared == DateTime.MinValue ? "never" : Age(net.Now - i.CountersCleared))}\n");
        sb.Append("  Input queue: 0/2000/0/0 (size/max/drops/flushes); Total output drops: 0\n");
        sb.Append("  Queueing strategy: fifo\n  Output queue: 0/40 (size/max)\n");
        sb.Append($"  5 minute input rate {ct.InRate} bits/sec, {ct.InPps} packets/sec\n");
        sb.Append($"  5 minute output rate {ct.OutRate} bits/sec, {ct.OutPps} packets/sec\n");
        sb.Append($"     {ct.InP} packets input, {ct.InB} bytes, 0 no buffer\n");
        sb.Append($"     Received {ct.InBc} broadcasts ({ct.InMc} multicasts)\n");
        long lateCol = i.Op.DuplexMismatch && i.Op.Duplex == "half" ? ct.OutP / 200 : 0;
        long crc = i.Op.DuplexMismatch && i.Op.Duplex == "full" ? ct.InP / 150 + i.Crc : i.Crc;
        sb.Append("     0 runts, 0 giants, 0 throttles \n");
        sb.Append($"     {crc + i.InErrors} input errors, {crc} CRC, 0 frame, 0 overrun, 0 ignored\n");
        sb.Append($"     0 watchdog, {ct.InMc} multicast, 0 pause input\n");
        sb.Append("     0 input packets with dribble condition detected\n");
        sb.Append($"     {ct.OutP} packets output, {ct.OutB} bytes, 0 underruns\n");
        sb.Append($"     Output {ct.OutBc} broadcasts (0 multicasts)\n");
        sb.Append($"     {lateCol} output errors, {lateCol * 3} collisions, {Math.Max(1, i.Resets)} interface resets\n");
        sb.Append("     0 unknown protocol drops\n");
        sb.Append($"     0 babbles, {lateCol} late collision, 0 deferred\n");
        sb.Append("     0 lost carrier, 0 no carrier, 0 pause output\n");
        sb.Append("     0 output buffer failures, 0 output buffers swapped out\n");
        return sb.ToString();
    }

    // ======================= show interfaces status =======================
    public static void IfStatus(CmdCtx c)
    {
        var d = c.Dev;
        if (!d.P.IsSwitch) { c.Wl("                         ^\n% Invalid input detected at '^' marker."); return; }
        bool err = c.A.Has("err-disabled");
        var one = c.A.If("if");
        var sb = new StringBuilder();
        if (err)
        {
            sb.Append("\nPort         Name               Status       Reason               Err-disabled Vlans\n");
            foreach (var i in PortsForStatus(d).Where(i => i.ErrDisabled != null))
                sb.Append($"{Pad(i.Short, 13)}{Pad(Trunc(i.Cfg.Description, 18), 19)}{Pad("err-disabled", 13)}{i.ErrDisabled}\n");
            c.W(sb.ToString());
            return;
        }
        sb.Append("\nPort         Name               Status       Vlan       Duplex  Speed Type \n");
        foreach (var i in PortsForStatus(d))
        {
            if (one != null && i.Name != one.Canonical) continue;
            string status = i.ErrDisabled != null ? "err-disabled" : i.AdminDown ? "disabled" : i.Op.ChFlag == 's' && i.Op.PhyUp ? "suspended" : i.Op.Status == "inactive" ? "inactive" : i.Op.PhyUp ? "connected" : "notconnect";
            string vlan = !i.IsSwitchport ? "routed" : i.Op.Trunk ? "trunk" : (i.Op.BundledIn?.Op.Trunk == true ? "trunk" : i.Cfg.AccessVlan.ToString());
            if (i.IsSwitchport && i.Cfg.Mode == SwMode.Trunk) vlan = "trunk";
            bool copper = i.Spec?.Media?.Contains("BaseTX") == true;
            string duplex, speed;
            if (i.Kind == IfKind.PortChannel) { duplex = i.Op.PhyUp ? "a-full" : "auto"; speed = i.Op.PhyUp ? "a-" + SpeedShort(i.SpeedMbps) : "auto"; }
            else if (!i.Op.PhyUp) { duplex = i.Cfg.Duplex ?? (copper ? "auto" : "full"); speed = i.Cfg.Speed ?? (copper || i.Kind == IfKind.Mgmt ? "auto" : SpeedShort(i.Spec?.SpeedMbps ?? 1000)); }
            else if (copper || i.Kind == IfKind.Mgmt) { duplex = (i.Op.AutoDuplex ? "a-" : "") + i.Op.Duplex; speed = (i.Op.AutoSpeed ? "a-" : "") + SpeedShort(i.SpeedMbps); }
            else { duplex = "full"; speed = SpeedShort(i.SpeedMbps); }
            string type = i.Kind == IfKind.PortChannel ? "N/A" : i.Transceiver != null ? MediaOf(i) : i.Spec?.Media ?? "Not Present";
            sb.Append($"{Pad(i.Short, 13)}{Pad(Trunc(i.Cfg.Description, 18), 19)}{Pad(status, 13)}{Pad(vlan, 11)}{RPad(duplex, 6)} {RPad(speed, 6)} {type}\n");
        }
        c.W(sb.ToString());
    }

    static string SpeedShort(int mbps) => mbps >= 1000 && mbps % 1000 == 0 && mbps > 1000 ? $"{mbps / 1000}G" : mbps.ToString();
    static string Trunc(string s, int n) => s == null ? "" : s.Length > n ? s[..n] : s;

    static IEnumerable<Iface> PortsForStatus(Device d) =>
        ShowOrder(d).Where(i => i.Kind is IfKind.Physical or IfKind.Mgmt or IfKind.PortChannel && !i.IsSub);

    public static void IfDescr(CmdCtx c)
    {
        var sb = new StringBuilder("Interface                      Status         Protocol Description\n");
        foreach (var i in ShowOrder(c.Dev))
        {
            var st = LineState(i, out var proto, out _);
            var s = st == "administratively down" ? "admin down" : st;
            sb.Append($"{Pad(i.Short, 31)}{Pad(s, 15)}{Pad(proto, 9)}{i.Cfg.Description}\n");
        }
        c.W(sb.ToString());
    }

    // ======================= trunk / switchport =======================
    public static void Trunk(CmdCtx c)
    {
        var d = c.Dev;
        var one = c.A.If("if");
        var ports = Network.L2Ports(d).Where(p => p.Op.Trunk && p.Op.PhyUp && (one == null || p.Name == one.Canonical)).OrderBy(p => p.Kind == IfKind.PortChannel ? 1 : 0).ThenBy(p => p.Type.Order).ThenBy(IosRun.SortKey).ToList();
        if (one != null && ports.Count == 0)
        {
            var i = IosCli.IfOf(d, one);
            if (i != null && i.IsSwitchport)
            {
                c.W($"\nPort        Mode             Encapsulation  Status        Native vlan\n{Pad(i.Short, 12)}{Pad(ModeWord(i), 17)}{Pad("802.1q", 15)}{Pad("not-trunking", 14)}{i.Cfg.NativeVlan}\n\nPort        Vlans allowed on trunk\n{Pad(i.Short, 12)}{i.Cfg.Allowed}\n\nPort        Vlans allowed and active in management domain\n{Pad(i.Short, 12)}none\n\nPort        Vlans in spanning tree forwarding state and not pruned\n{Pad(i.Short, 12)}none\n");
            }
            return;
        }
        if (ports.Count == 0) return;
        var sb = new StringBuilder("\nPort        Mode             Encapsulation  Status        Native vlan\n");
        foreach (var p in ports) sb.Append($"{Pad(p.Short, 12)}{Pad(ModeWord(p), 17)}{Pad("802.1q", 15)}{Pad("trunking", 14)}{p.Op.OperVlan}\n");
        sb.Append("\nPort        Vlans allowed on trunk\n");
        foreach (var p in ports) foreach (var (ch, k) in p.Cfg.Allowed.ToChunks(60).Select((x, k) => (x, k))) sb.Append($"{Pad(k == 0 ? p.Short : "", 12)}{ch}\n");
        sb.Append("\nPort        Vlans allowed and active in management domain\n");
        foreach (var p in ports) sb.Append($"{Pad(p.Short, 12)}{(p.Op.TrunkActive.IsEmpty ? "none" : p.Op.TrunkActive.ToString())}\n");
        sb.Append("\nPort        Vlans in spanning tree forwarding state and not pruned\n");
        foreach (var p in ports)
        {
            var fwd = new VlanSet();
            foreach (var v in p.Op.TrunkActive.Items()) if (Network.StpForwarding(p, v)) fwd.Add(v);
            sb.Append($"{Pad(p.Short, 12)}{(fwd.IsEmpty ? "none" : fwd.ToString())}\n");
        }
        c.W(sb.ToString());
    }

    static string ModeWord(Iface p) => p.Cfg.Mode switch { SwMode.Trunk => "on", SwMode.DynamicDesirable => "desirable", SwMode.DynamicAuto => "auto", _ => "off" };

    public static void Switchport(CmdCtx c)
    {
        var d = c.Dev;
        var one = c.A.If("if");
        var ports = ShowOrder(d).Where(i => i.Kind is IfKind.Physical or IfKind.PortChannel && !i.IsSub && (one == null || i.Name == one.Canonical)).ToList();
        var sb = new StringBuilder();
        foreach (var i in ports)
        {
            sb.Append($"Name: {i.Short}\n");
            if (!i.IsSwitchport) { sb.Append("Switchport: Disabled\n\n"); continue; }
            sb.Append("Switchport: Enabled\n");
            var admin = i.Cfg.Mode switch { SwMode.Access => "static access", SwMode.Trunk => "trunk", SwMode.DynamicDesirable => "dynamic desirable", _ => "dynamic auto" };
            sb.Append($"Administrative Mode: {admin}\n");
            var oper = i.Op.Bundled ? $"{(i.Op.BundledIn.Op.Trunk ? "trunk" : "static access")} (member of bundle {i.Op.BundledIn.Short})" : !i.Op.PhyUp ? "down" : i.Op.Trunk ? "trunk" : "static access";
            sb.Append($"Operational Mode: {oper}\n");
            sb.Append("Administrative Trunking Encapsulation: dot1q\n");
            if (i.Op.PhyUp) sb.Append("Operational Trunking Encapsulation: " + (i.Op.Trunk ? "dot1q" : "native") + "\n");
            sb.Append($"Negotiation of Trunking: {(i.Cfg.Nonegotiate || i.Cfg.Mode == SwMode.Access ? "Off" : "On")}\n");
            var vn = i.Dev.Cfg.Vlans.TryGetValue(i.Cfg.AccessVlan, out var av) ? av.DisplayName : "Inactive";
            sb.Append($"Access Mode VLAN: {i.Cfg.AccessVlan} ({(i.Cfg.AccessVlan == 1 ? "default" : vn)})\n");
            var nn = i.Dev.Cfg.Vlans.TryGetValue(i.Cfg.NativeVlan, out var nv) ? nv.DisplayName : "Inactive";
            sb.Append($"Trunking Native Mode VLAN: {i.Cfg.NativeVlan} ({(i.Cfg.NativeVlan == 1 ? "default" : nn)})\n");
            sb.Append("Administrative Native VLAN tagging: enabled\n");
            sb.Append($"Voice VLAN: {(i.Cfg.VoiceVlan is int vv && vv > 0 ? $"{vv} ({(i.Dev.Cfg.Vlans.TryGetValue(vv, out var vvc) ? vvc.DisplayName : "Inactive")})" : "none")}\n");
            sb.Append("Administrative private-vlan host-association: none\nAdministrative private-vlan mapping: none\nAdministrative private-vlan trunk native VLAN: none\nAdministrative private-vlan trunk Native VLAN tagging: enabled\nAdministrative private-vlan trunk encapsulation: dot1q\nAdministrative private-vlan trunk normal VLANs: none\nAdministrative private-vlan trunk associations: none\nAdministrative private-vlan trunk mappings: none\nOperational private-vlan: none\n");
            sb.Append($"Trunking VLANs Enabled: {(i.Cfg.Allowed.IsAll ? "ALL" : i.Cfg.Allowed.ToString())}\n");
            sb.Append("Pruning VLANs Enabled: 2-1001\nCapture Mode Disabled\nCapture VLANs Allowed: ALL\n\nProtected: false\nUnknown unicast blocked: disabled\nUnknown multicast blocked: disabled\nAppliance trust: none\n\n");
        }
        c.W(sb.ToString());
    }

    public static void IfCounters(CmdCtx c)
    {
        var d = c.Dev;
        var one = c.A.If("if");
        var ports = PortsForStatus(d).Where(i => one == null || i.Name == one.Canonical).ToList();
        var sb = new StringBuilder();
        if (c.A.Has("errors"))
        {
            sb.Append("\nPort        Align-Err     FCS-Err    Xmit-Err     Rcv-Err  UnderSize  OutDiscards\n");
            foreach (var i in ports)
            {
                long crc = i.Op.DuplexMismatch && i.Op.Duplex == "full" ? Counters(i, c.Net).InP / 150 : i.Crc;
                sb.Append($"{Pad(i.Short, 12)}{RPad(0, 9)}{RPad(crc, 12)}{RPad(0, 12)}{RPad(crc, 12)}{RPad(0, 11)}{RPad(0, 13)}\n");
            }
            sb.Append("\nPort      Single-Col  Multi-Col   Late-Col  Excess-Col  Carri-Sen      Runts \n");
            foreach (var i in ports)
            {
                long late = i.Op.DuplexMismatch && i.Op.Duplex == "half" ? Counters(i, c.Net).OutP / 200 : 0;
                sb.Append($"{Pad(i.Short, 10)}{RPad(late * 2, 11)}{RPad(late, 11)}{RPad(late, 11)}{RPad(0, 12)}{RPad(0, 11)}{RPad(0, 11)} \n");
            }
            c.W(sb.ToString());
            return;
        }
        sb.Append("\nPort                           InOctets    InUcastPkts    InMcastPkts    InBcastPkts \n");
        foreach (var i in ports) { var ct = Counters(i, c.Net); sb.Append($"{Pad(i.Short, 23)}{RPad(ct.InB, 16)}{RPad(ct.InP - ct.InBc - ct.InMc, 15)}{RPad(ct.InMc, 15)}{RPad(ct.InBc, 15)} \n"); }
        sb.Append("\nPort                          OutOctets   OutUcastPkts   OutMcastPkts   OutBcastPkts \n");
        foreach (var i in ports) { var ct = Counters(i, c.Net); sb.Append($"{Pad(i.Short, 23)}{RPad(ct.OutB, 16)}{RPad(ct.OutP - ct.OutBc, 15)}{RPad(0, 15)}{RPad(ct.OutBc, 15)} \n"); }
        c.W(sb.ToString());
    }

    public static void IfEtherchannel(CmdCtx c)
    {
        var d = c.Dev;
        var sb = new StringBuilder();
        foreach (var po in d.Live.Where(i => i.Kind == IfKind.PortChannel).OrderBy(IosRun.SortKey))
        {
            sb.Append("----\n").Append($"{po.Name}:\n");
            sb.Append($"Age of the Port-channel   = {PoAge(po, c.Net)}\n");
            sb.Append($"Logical slot/port   = 9/{po.Num}          Number of ports = {po.Op.Members.Count(m => m.Op.Bundled)}\n");
            sb.Append("GC                  = 0x00000000      HotStandBy port = null\n");
            sb.Append($"Port state          = Port-channel {(po.IsSwitchport ? "" : "L3-")}Ag-{(po.Op.PhyUp ? "Inuse" : "Not-Inuse")}\n");
            var proto = po.Op.Members.Select(m => m.Cfg.ChannelMode).FirstOrDefault();
            sb.Append($"Protocol            =   {(proto is ChMode.Active or ChMode.Passive ? "LACP" : proto is ChMode.Desirable or ChMode.Auto ? "PAgP" : "-")}\n");
            sb.Append("Port security       = Disabled\n\n");
        }
        c.W(sb.ToString());
    }

    static string PoAge(Iface po, Network net)
    {
        var t = net.Now - (po.LastChange == default ? po.Dev.BootTime : po.LastChange);
        return $"{t.Days}d:{t.Hours:D2}h:{t.Minutes:D2}m:{t.Seconds:D2}s";
    }

    public static void Transceiver(CmdCtx c)
    {
        var sb = new StringBuilder("If device is externally calibrated, only calibrated values are printed.\n++ : high alarm, +  : high warning, -  : low warning, -- : low alarm.\nNA or N/A: not applicable, Tx: transmit, Rx: receive.\nmA: milliamperes, dBm: decibels (milliwatts).\n\n                                             Optical   Optical\n             Temperature  Voltage  Current   Tx Power  Rx Power\nPort         (Celsius)    (Volts)  (mA)      (dBm)     (dBm)\n---------    -----------  -------  --------  --------  --------\n");
        foreach (var i in c.Dev.Physical.Where(i => i.Transceiver != null && i.Op.PhyUp).OrderBy(i => i.Type.Order).ThenBy(IosRun.SortKey))
        {
            int h = H(i.Name);
            sb.Append($"{Pad(i.Short, 13)}{RPad((31 + h % 9) + "." + (h % 10), 11)}  {RPad("3.29", 7)}  {RPad((6 + h % 3) + ".3", 8)}  {RPad("-" + (1 + h % 3) + "." + (h % 9), 8)}  {RPad("-" + (2 + h % 3) + "." + (h % 7), 8)}\n");
        }
        c.W(sb.ToString());
    }

    // ======================= show ip interface =======================
    public static void IpIntBrief(CmdCtx c)
    {
        var d = c.Dev;
        var one = c.A.If("if");
        var sb = new StringBuilder("Interface              IP-Address      OK? Method Status                Protocol\n");
        foreach (var i in ShowOrder(d))
        {
            if (one != null && i.Name != one.Canonical) continue;
            var st = LineState(i, out var proto, out _);
            if (i.Kind == IfKind.App) { st = "up"; proto = "up"; }
            var ip = i.IsSwitchport ? "unassigned" : i.PrimaryIp?.ToString() ?? "unassigned";
            var method = MethodOf(i);
            sb.Append($"{Pad(i.Name, 23)}{Pad(ip, 16)}YES {Pad(method, 7)}{Pad(st, 22)}{proto}    \n");
        }
        c.W(sb.ToString());
    }

    static string MethodOf(Iface i)
    {
        if (i.Cfg.IpDhcp) return "DHCP";
        var st = i.Dev.StartupText;
        bool inNvram = st != null && st.Contains("\ninterface " + i.Name + "\n");
        if (i.Cfg.IpAddr != null)
        {
            if (inNvram && st.Contains($" ip address {i.Cfg.IpAddr} {i.Cfg.IpMask}")) return "NVRAM";
            return "manual";
        }
        return inNvram && !i.IsSwitchport ? "NVRAM" : "unset";
    }

    public static void IpInt(CmdCtx c)
    {
        var d = c.Dev;
        var one = c.A.If("if");
        var list = one != null ? new List<Iface> { IosCli.IfOf(d, one) } : ShowOrder(d).ToList();
        var sb = new StringBuilder();
        foreach (var i in list)
        {
            if (i == null) continue;
            var st = LineState(i, out var proto, out _);
            sb.Append($"{i.Name} is {st}, line protocol is {proto}\n");
            if (i.IsSwitchport || i.PrimaryIp == null) { sb.Append("  Internet protocol processing disabled\n"); continue; }
            sb.Append($"  Internet address is {i.PrimaryIp}/{i.PrimaryMask.Value.MaskLen()}\n");
            sb.Append($"  Broadcast address is 255.255.255.255\n  Address determined by {(MethodOf(i) == "NVRAM" ? "non-volatile memory" : i.Cfg.IpDhcp ? "DHCP" : "setup command")}\n");
            sb.Append($"  MTU is {i.IpMtu} bytes\n");
            sb.Append(i.Cfg.Helpers.Count == 0 ? "  Helper address is not set\n" : i.Cfg.Helpers.Count == 1 ? $"  Helper address is {i.Cfg.Helpers[0]}\n" : "  Helper addresses are " + string.Join("\n                       ", i.Cfg.Helpers) + "\n");
            sb.Append("  Directed broadcast forwarding is disabled\n");
            foreach (var (a, m) in i.Cfg.Secondaries) sb.Append($"  Secondary address {a}/{m.MaskLen()}\n");
            sb.Append($"  Multicast reserved groups joined: 224.0.0.1 224.0.0.2{(i.Dev.Op.Ospf.Values.Any(p => p.Ifs.Any(o => o.If == i)) ? " 224.0.0.5 224.0.0.6" : "")}{(i.Cfg.Hsrp.Count > 0 ? (i.Cfg.HsrpVersion == 2 ? " 224.0.0.102" : "") : "")}\n");
            sb.Append($"  Outgoing Common access list is not set \n  Outgoing access list is {(i.Cfg.AclOut ?? "not set")}\n");
            sb.Append($"  Inbound Common access list is not set \n  Inbound  access list is {(i.Cfg.AclIn ?? "not set")}\n");
            sb.Append($"  Proxy ARP is {(i.Cfg.IpProxyArp ? "enabled" : "disabled")}\n  Local Proxy ARP is disabled\n  Security level is default\n  Split horizon is enabled\n");
            sb.Append($"  ICMP redirects are {(i.Cfg.IpRedirects ? "always sent" : "never sent")}\n  ICMP unreachables are {(i.Cfg.IpUnreachables ? "always sent" : "never sent")}\n  ICMP mask replies are never sent\n");
            sb.Append("  IP fast switching is enabled\n  IP Flow switching is disabled\n  IP CEF switching is enabled\n  IP CEF switching turbo vector\n  IP Null turbo vector\n  Associated unicast routing topologies:\n        Topology \"base\", operation state is " + (i.Op.Up ? "UP" : "DOWN") + "\n");
            sb.Append($"  IP multicast fast switching is enabled\n  IP multicast distributed fast switching is disabled\n  IP route-cache flags are Fast, CEF\n  Router Discovery is disabled\n  IP output packet accounting is disabled\n  IP access violation accounting is disabled\n  TCP/IP header compression is disabled\n  RTP/IP header compression is disabled\n  Probe proxy name replies are disabled\n  Policy routing is disabled\n");
            sb.Append($"  Network address translation is {(i.Cfg.NatInside ? "enabled, interface in domain inside" : i.Cfg.NatOutside ? "enabled, interface in domain outside" : "disabled")}\n");
            sb.Append("  BGP Policy Mapping is disabled\n  Input features: MCI Check\n  IPv4 WCCP Redirect outbound is disabled\n  IPv4 WCCP Redirect inbound is disabled\n  IPv4 WCCP Redirect exclude is disabled\n");
        }
        c.W(sb.ToString());
    }

    // ======================= show vlan / vtp =======================
    public static void Vlan(CmdCtx c)
    {
        var d = c.Dev;
        if (!d.P.IsSwitch) { c.Wl("% Invalid input detected at '^' marker."); return; }
        int? only = c.A.IntOpt("v");
        bool brief = c.A.Has("brief") || only == null && false;
        var sb = new StringBuilder("\nVLAN Name                             Status    Ports\n---- -------------------------------- --------- -------------------------------\n");
        foreach (var v in d.Cfg.Vlans.Values)
        {
            if (only != null && v.Id != only) continue;
            var status = v.Id >= 1002 && v.Id <= 1005 ? "act/unsup" : v.Shutdown ? "act/lshut" : v.Suspended ? "suspended" : "active";
            var ports = d.Live.Where(i => i.IsSwitchport && !i.Op.Bundled && i.Kind is IfKind.Physical or IfKind.PortChannel && !(i.Op.Trunk || i.Cfg.Mode == SwMode.Trunk) && (i.Cfg.AccessVlan == v.Id || i.Cfg.VoiceVlan == v.Id))
                .OrderBy(i => i.Type.Order).ThenBy(IosRun.SortKey).Select(i => i.Short).ToList();
            var lines = new List<string>();
            var cur = new StringBuilder();
            int n = 0;
            foreach (var p in ports)
            {
                if (n == 6) { lines.Add(cur.ToString()); cur.Clear(); n = 0; }
                if (cur.Length > 0) cur.Append(", ");
                cur.Append(p); n++;
            }
            if (cur.Length > 0) lines.Add(cur.ToString());
            sb.Append($"{Pad(v.Id.ToString(), 5)}{Pad(v.DisplayName, 33)}{Pad(status, 10)}{(lines.Count > 0 ? lines[0] : "")}\n");
            foreach (var l in lines.Skip(1)) sb.Append(new string(' ', 48)).Append(l).Append('\n');
        }
        if (!c.A.Has("brief"))
        {
            sb.Append("\nVLAN Type  SAID       MTU   Parent RingNo BridgeNo Stp  BrdgMode Trans1 Trans2\n---- ----- ---------- ----- ------ ------ -------- ---- -------- ------ ------\n");
            foreach (var v in d.Cfg.Vlans.Values)
            {
                if (only != null && v.Id != only) continue;
                var type = v.Id switch { 1002 => "fddi ", 1003 => "tr   ", 1004 => "fdnet", 1005 => "trnet", _ => "enet " };
                var stp = v.Id == 1004 ? "ieee" : v.Id == 1005 ? "ibm " : "-   ";
                sb.Append($"{Pad(v.Id.ToString(), 5)}{type} {100000 + v.Id,-10} 1500  -      -      -        {stp} -        0      0   \n");
            }
            sb.Append("\nRemote SPAN VLANs\n------------------------------------------------------------------------------\n\n\nPrimary Secondary Type              Ports\n------- --------- ----------------- ------------------------------------------\n");
        }
        c.W(sb.ToString());
    }

    public static void VlanSummary(CmdCtx c)
    {
        var d = c.Dev;
        int n = d.Cfg.Vlans.Count;
        c.W($"Number of existing VLANs              : {n}\n Number of existing VTP VLANs         : {d.Cfg.Vlans.Keys.Count(v => v <= 1005)}\n Number of existing extended VLANS     : {d.Cfg.Vlans.Keys.Count(v => v > 1005)}\n\n");
    }

    public static void VtpStatus(CmdCtx c)
    {
        var d = c.Dev;
        var cfg = d.Cfg;
        var mode = cfg.VtpMode switch { "server" => "Server", "client" => "Client", "transparent" => "Transparent", _ => "Off" };
        var upd = d.Live.Where(i => i.Kind == IfKind.Svi && i.PrimaryIp != null).OrderBy(i => int.Parse(i.Num)).FirstOrDefault();
        var sb = new StringBuilder();
        sb.Append("VTP Version capable             : 1 to 3\n");
        sb.Append($"VTP version running             : {cfg.VtpVersion}\n");
        sb.Append($"VTP Domain Name                 : {cfg.VtpDomain}\n");
        sb.Append("VTP Pruning Mode                : Disabled\n");
        sb.Append("VTP Traps Generation            : Disabled\n");
        sb.Append($"Device ID                       : {d.BaseMac}\n");
        if (cfg.VtpMode is "server" or "client")
        {
            sb.Append($"Configuration last modified by {d.St.VtpLastUpdater ?? "0.0.0.0"} at {d.BootTime:M-d-yy HH:mm:ss}\n");
            if (cfg.VtpMode == "server") sb.Append($"Local updater ID is {upd?.PrimaryIp.ToString() ?? "0.0.0.0"} on interface {(upd != null ? upd.Short : "LIIN0")} ({(upd != null ? "lowest numbered VLAN interface found" : "first layer3 interface found")})\n");
        }
        else sb.Append("Configuration last modified by 0.0.0.0 at 0-0-00 00:00:00\n");
        sb.Append("\nFeature VLAN:\n--------------\n");
        sb.Append($"VTP Operating Mode                : {mode}\n");
        sb.Append("Maximum VLANs supported locally   : 1005\n");
        sb.Append($"Number of existing VLANs          : {cfg.Vlans.Keys.Count(v => v <= 1005)}\n");
        sb.Append($"Configuration Revision            : {(cfg.VtpMode is "transparent" or "off" ? 0 : d.St.VtpRevision)}\n");
        var h = H(string.Join(",", cfg.Vlans.Keys) + cfg.VtpDomain);
        sb.Append($"MD5 digest                        : 0x{h % 256:X2} 0x{h / 7 % 256:X2} 0x{h / 11 % 256:X2} 0x{h / 13 % 256:X2} 0x{h / 17 % 256:X2} 0x{h / 19 % 256:X2} 0x{h / 23 % 256:X2} 0x{h / 29 % 256:X2}\n");
        sb.Append($"                                    0x{h / 31 % 256:X2} 0x{h / 37 % 256:X2} 0x{h / 41 % 256:X2} 0x{h / 43 % 256:X2} 0x{h / 47 % 256:X2} 0x{h / 53 % 256:X2} 0x{h / 59 % 256:X2} 0x{h / 61 % 256:X2}\n");
        c.W(sb.ToString());
    }

    public static void VtpPassword(CmdCtx c) => c.Wl(c.Dev.Cfg.VtpPassword == null ? "The VTP password is not configured." : $"VTP Password: {c.Dev.Cfg.VtpPassword}");
}
