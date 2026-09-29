using System.Globalization;
using System.Text;

namespace CiscoSim.Engine;

/// <summary>ASA の show コマンド。</summary>
public static class AsaShow
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static string Pad(string s, int w) => (s ??= "").Length >= w ? s + " " : s.PadRight(w);

    public static void Register(Grammar p, Grammar u)
    {
        void S(string pattern, Action<CmdCtx> run, bool privOnly = false)
        {
            p.Add("show " + pattern, run);
            if (!privOnly) u.Add("show " + pattern, run);
        }
        void H(string path, string help) { p.H("show " + path, help); u.H("show " + path, help); }
        H("", "Show running system information");
        S("version", Version); H("version", "Display the system software version");
        S("running-config", c => c.W(AsaRun.Render(c.Dev)), privOnly: true);
        S("running-config {interface|access-list|access-group|object|object-group|nat|route|ssh|http|logging|policy-map|aaa|username|same-security-traffic|dns|mtu|icmp}:sec [WORD]", RunSection, privOnly: true);
        H("running-config", "Show the current operating configuration");
        S("startup-config", c => c.W(c.Dev.StartupText ?? "No Configuration\n"), privOnly: true);
        H("startup-config", "Show the startup configuration");
        S("interface [IFACE:if]", Interface);
        S("interface ip brief", IpBrief);
        S("interface [IFACE:if] summary", Interface);
        H("interface", "Show interface status and information");
        H("interface ip", "Show interface ip information");
        H("interface ip brief", "Show brief ip interface status");
        S("nameif", Nameif); H("nameif", "Show interface name and security level");
        S("route [WORD:ifn] [A.B.C.D:ip]", Route); H("route", "Show the routing table");
        S("access-list [WORD:name]", AccessList); H("access-list", "Show hit counters for access policies");
        S("nat [detail]", Nat); H("nat", "Show NAT policy table");
        S("xlate [count]", Xlate); H("xlate", "Show current translation information");
        S("conn [detail] [count]", Conn); H("conn", "Show connection information");
        S("arp", Arp); H("arp", "Show the ARP table");
        S("logging", Logging); H("logging", "Show logging configuration and contents of logging buffer");
        S("clock", c => c.Wl($"{c.Net.DeviceTime(c.Dev).ToString("HH:mm:ss.fff", Inv)} {c.Dev.Cfg.TzName ?? "UTC"} {c.Net.DeviceTime(c.Dev).ToString("ddd MMM d yyyy", Inv)}"));
        H("clock", "Display the system clock");
        S("failover", c => c.Wl("Failover Off\nFailover unit Primary\nFailover LAN Interface: not Configured\nReconnect timeout 0:00:00\nPoll frequency 1 seconds, holdtime 15 seconds\nInterface Poll frequency 5 seconds, holdtime 25 seconds\nInterface Policy 1\nMonitored Interfaces 0 of 1291 maximum\nfailover replication http"));
        H("failover", "Show failover status");
        S("firewall", c => c.Wl("Firewall mode: Router"));
        H("firewall", "Show firewall mode");
        S("cpu usage", c => c.Wl($"CPU utilization for 5 seconds = {c.Net.ConvergeCount % 4 + 1}%; 1 minute: 2%; 5 minutes: 2%"));
        H("cpu", "Show CPU usage");
        S("ssh sessions", SshSessions, privOnly: true);
        H("ssh", "Show SSH sessions");
        S("service-policy [inspect WORD]", ServicePolicy);
        H("service-policy", "Show MPF service policy statistics");
        S("asp drop", AspDrop, privOnly: true);
        H("asp", "Show accelerated security path information");
        S("curpriv", c => c.Wl($"Username : {c.S.User ?? "enable_" + c.S.Priv}\nCurrent privilege level : {c.S.Priv}\nCurrent Mode/s : P_{(c.S.Priv >= 15 ? "PRIV" : "UNPR")}"));
        H("curpriv", "Display current privilege level");
    }

    // ======================= show version =======================
    static void Version(CmdCtx c)
    {
        var d = c.Dev; var p = d.P; var net = c.Net;
        var up = net.Now - d.BootTime;
        var sb = new StringBuilder();
        sb.Append($"Cisco Adaptive Security Appliance Software Version {p.SwVersion} \nSSP Operating System Version 2.16(1.143)\nDevice Manager Version 7.22(1)\n\n");
        sb.Append("Compiled on Wed 04-Jun-25 09:24 GMT by builders\n");
        sb.Append($"System image file is \"{p.SysImage}\"\nConfig file at boot was \"startup-config\"\n\n");
        sb.Append($"{d.Hostname} up {up.Days} days {up.Hours} hours\nStart-up time 3 mins 12 secs\n\n");
        sb.Append($"Hardware:   {p.Pid}, {p.MemKb / 1024} MB RAM, CPU Xeon D-1700 series 2200 MHz, 1 CPU (16 cores)\n\n\n");
        int n = 1;
        sb.Append($" {n++}: Int: Internal-Data0/0    : address is {d.BaseMac.Add(0x70)}, irq 0\n");
        foreach (var i in d.Live.Where(i => i.Kind is IfKind.Physical or IfKind.Mgmt).OrderBy(i => i.Kind == IfKind.Mgmt ? 1 : 0).ThenBy(IosRun.SortKey))
            sb.Append($" {n++}: Ext: {Pad(i.Name, 20)}: address is {i.Mac}, irq 0\n");
        sb.Append("\nLicense mode: Smart Licensing\n\nLicensed features for this platform:\n");
        sb.Append("Maximum VLANs                     : 1024           \nInside Hosts                      : Unlimited      \nFailover                          : Active/Active  \nEncryption-DES                    : Enabled        \nEncryption-3DES-AES               : Enabled        \nSecurity Contexts                 : 2              \nCarrier                           : Disabled       \nAnyConnect Premium Peers          : 3000           \nAnyConnect Essentials             : Disabled       \nOther VPN Peers                   : 3000           \nTotal VPN Peers                   : 3000           \nAnyConnect for Mobile             : Disabled       \nAnyConnect for Cisco VPN Phone    : Disabled       \nAdvanced Endpoint Assessment      : Disabled       \nShared License                    : Disabled       \nTotal TLS Proxy Sessions          : 4000           \nCluster                           : Enabled        \n\n");
        sb.Append($"Serial Number: {d.Serial}\nConfiguration register is 0x1\nImage type          : Release\nKey version         : A\n\nConfiguration last modified by {d.LastConfigBy} at {(net.DeviceTime(d) - (net.Now - (d.LastConfigChange == default ? d.BootTime : d.LastConfigChange))).ToString("HH:mm:ss.fff", Inv)} {d.Cfg.TzName ?? "UTC"} {(net.DeviceTime(d) - (net.Now - (d.LastConfigChange == default ? d.BootTime : d.LastConfigChange))).ToString("ddd MMM d yyyy", Inv)}\n");
        c.W(sb.ToString());
    }

    static void RunSection(CmdCtx c)
    {
        var full = AsaRun.Render(c.Dev).Replace("\r", "").Split('\n');
        var sec = c.A.Str("sec");
        var arg = c.A.Str("WORD");
        var sb = new StringBuilder();
        bool on = false;
        foreach (var l in full)
        {
            bool top = l.Length > 0 && l[0] != ' ';
            if (top) on = l.StartsWith(sec + " ") || l == sec || sec == "nat" && false || sec == "aaa" && l.StartsWith("aaa ");
            if (sec == "nat" && top) on = false;
            if (on && (arg == null || l.Contains(arg) || !top)) sb.Append(l).Append('\n');
        }
        if (sec == "nat")
        {
            // オブジェクト NAT はオブジェクトごとに表示
            foreach (var o in c.Cfg.Asa.Objects.Values.Where(o => o.NatType != null))
                sb.Append($"object network {o.Name}\n nat ({o.NatReal},{o.NatMapped}) {o.NatType} {o.NatTarget}{(o.NatDns ? " dns" : "")}\n");
        }
        if (sec == "interface")
        {
            sb.Clear();
            foreach (var i in c.Dev.Live.Where(i => i.Kind is IfKind.Physical or IfKind.Mgmt).OrderBy(i => i.Kind == IfKind.Mgmt ? 1 : 0).ThenBy(IosRun.SortKey))
            {
                if (arg != null && !i.Name.Equals(arg, StringComparison.OrdinalIgnoreCase)) continue;
                sb.Append("!\ninterface ").Append(i.Name).Append('\n');
                foreach (var l in AsaRun.IfaceLines(i)) sb.Append(' ').Append(l).Append('\n');
            }
        }
        c.W(sb.ToString());
    }

    // ======================= インターフェース =======================
    static void Interface(CmdCtx c)
    {
        var d = c.Dev;
        var only = IosCli.IfOf(d, c.A.If("if"));
        var sb = new StringBuilder();
        foreach (var i in d.Live.Where(i => i.Kind is IfKind.Physical or IfKind.Mgmt && (only == null || i == only)).OrderBy(i => i.Kind == IfKind.Mgmt ? 1 : 0).ThenBy(IosRun.SortKey))
        {
            var st = i.AdminDown ? "administratively down" : i.Op.PhyUp ? "up" : "down";
            var name = i.Cfg.Nameif != null ? $" \"{i.Cfg.Nameif}\"" : " \"\"";
            sb.Append($"Interface {i.Name}{name}, is {st}, line protocol is {(i.Op.Up ? "up" : "down")}\n");
            int bw = i.Op.PhyUp ? i.SpeedMbps : i.Spec?.SpeedMbps ?? 1000;
            sb.Append($"  Hardware is EtherSVI, BW {bw} Mbps, DLY 10 usec\n");
            sb.Append($"\t{(i.Op.PhyUp ? "Auto-Duplex(Full-duplex), Auto-Speed(" + bw + " Mbps)" : "Auto-Duplex, Auto-Speed")}\n\tInput flow control is unsupported, output flow control is off\n");
            if (i.Cfg.Description != null) sb.Append($"\tDescription: {i.Cfg.Description}\n");
            sb.Append($"\tMAC address {i.Mac}, MTU {(i.Cfg.Nameif != null && c.Cfg.Asa.Mtu.TryGetValue(i.Cfg.Nameif, out var m) ? m : 1500)}\n");
            sb.Append(i.Cfg.IpAddr != null ? $"\tIP address {i.Cfg.IpAddr}, subnet mask {i.Cfg.IpMask}\n" : "\tIP address unassigned\n");
            long inP = i.InPkts + (i.Op.PhyUp ? 128000 + Math.Abs(i.Name.GetHashCode() % 90000) : 0), outP = i.OutPkts + (i.Op.PhyUp ? 131000 + Math.Abs(i.Name.GetHashCode() % 80000) : 0);
            sb.Append($"\t{inP} packets input, {inP * 612} bytes, 0 no buffer\n\tReceived 0 broadcasts, 0 runts, 0 giants\n\t0 input errors, 0 CRC, 0 frame, 0 overrun, 0 ignored, 0 abort\n\t0 pause input, 0 resume input\n\t0 L2 decode drops\n");
            sb.Append($"\t{outP} packets output, {outP * 598} bytes, 0 underruns\n\t0 pause output, 0 resume output\n\t0 output errors, 0 collisions, 0 interface resets\n\t0 late collisions, 0 deferred\n\t0 input reset drops, 0 output reset drops\n");
            if (i.Cfg.Nameif != null)
            {
                sb.Append($"\tTraffic Statistics for \"{i.Cfg.Nameif}\":\n\t{inP} packets input, {inP * 590} bytes\n\t{outP} packets output, {outP * 580} bytes\n\t{c.Dev.St.Log.Count(l => l.Text.Contains("Deny") && l.Text.Contains(i.Cfg.Nameif + ":"))} packets dropped\n");
                sb.Append("      1 minute input rate 12 pkts/sec,  4210 bytes/sec\n      1 minute output rate 11 pkts/sec,  3980 bytes/sec\n      1 minute drop rate, 0 pkts/sec\n      5 minute input rate 10 pkts/sec,  4011 bytes/sec\n      5 minute output rate 10 pkts/sec,  3801 bytes/sec\n      5 minute drop rate, 0 pkts/sec\n");
            }
        }
        c.W(sb.ToString());
    }

    static void IpBrief(CmdCtx c)
    {
        var d = c.Dev;
        var sb = new StringBuilder("Interface                  IP-Address      OK? Method Status                Protocol\n");
        sb.Append($"{Pad("Internal-Data0/0", 27)}{Pad("unassigned", 16)}YES unset  {Pad("up", 22)}up  \n");
        foreach (var i in d.Live.Where(i => i.Kind is IfKind.Physical or IfKind.Mgmt).OrderBy(i => i.Kind == IfKind.Mgmt ? 1 : 0).ThenBy(IosRun.SortKey))
        {
            var st = i.AdminDown ? "administratively down" : i.Op.PhyUp ? "up" : "down";
            sb.Append($"{Pad(i.Name, 27)}{Pad(i.Cfg.IpAddr?.ToString() ?? "unassigned", 16)}YES {Pad(i.Cfg.IpAddr != null ? "CONFIG" : "unset", 7)}{Pad(st, 22)}{(i.Op.Up ? "up" : "down")}  \n");
        }
        c.W(sb.ToString());
    }

    static void Nameif(CmdCtx c)
    {
        var sb = new StringBuilder("Interface                Name                     Security\n");
        foreach (var i in c.Dev.Live.Where(i => i.Cfg.Nameif != null).OrderBy(i => i.Kind == IfKind.Mgmt ? 1 : 0).ThenBy(IosRun.SortKey))
            sb.Append($"{Pad(i.Name, 25)}{Pad(i.Cfg.Nameif, 25)}{(i.Cfg.SecurityLevel ?? 0),3}\n");
        c.W(sb.ToString());
    }

    // ======================= 経路 =======================
    static void Route(CmdCtx c)
    {
        var d = c.Dev;
        var sb = new StringBuilder();
        sb.Append("\nCodes: L - local, C - connected, S - static, R - RIP, M - mobile, B - BGP\n       D - EIGRP, EX - EIGRP external, O - OSPF, IA - OSPF inter area \n       N1 - OSPF NSSA external type 1, N2 - OSPF NSSA external type 2\n       E1 - OSPF external type 1, E2 - OSPF external type 2, V - VPN\n       i - IS-IS, su - IS-IS summary, L1 - IS-IS level-1, L2 - IS-IS level-2\n       ia - IS-IS inter area, * - candidate default, U - per-user static route\n       o - ODR, P - periodic downloaded static route, + - replicated route\n       SI - Static InterVRF, BI - BGP InterVRF\n");
        var rib = d.Op.RibOf("");
        var def = rib.FirstOrDefault(r => r.P.Len == 0);
        var defNh = def?.Nhs.FirstOrDefault();
        sb.Append(def != null ? $"Gateway of last resort is {defNh?.Ip} to network 0.0.0.0\n\n" : "Gateway of last resort is not set\n\n");
        var lines = new List<(Pfx P, string Text)>();
        foreach (var r in rib)
        {
            var nh = r.Nhs.FirstOrDefault();
            var ifn = nh?.Out?.Cfg.Nameif ?? "?";
            if (c.A.Str("ifn") is string want && want != ifn) continue;
            if (c.A.IpOpt("ip") is Ip ip && !r.P.Contains(ip)) continue;
            if (r.Code == "C")
            {
                lines.Add((r.P, $"{Pad("C", 9)}{r.P.Net} {r.P.Mask} is directly connected, {ifn}"));
                var own = nh?.Out?.PrimaryIp;
                if (own != null) lines.Add((new Pfx(own.Value, 32), $"{Pad("L", 9)}{own} 255.255.255.255 is directly connected, {ifn}"));
            }
            else
            {
                var code = r.Code.StartsWith("S") ? (r.P.Len == 0 ? "S*" : "S") : r.Code.StartsWith("O") ? r.Code.Replace("O ", "O ") : r.Code;
                var first = $"{Pad(code, 9)}{r.P.Net} {r.P.Mask} [{r.Ad}/{r.Metric}] via {nh?.Ip}, {ifn}";
                lines.Add((r.P, first));
                foreach (var x in r.Nhs.Skip(1)) lines.Add((r.P, $"{new string(' ', 9 + r.P.Net.ToString().Length + r.P.Mask.ToString().Length + 1)} [{r.Ad}/{r.Metric}] via {x.Ip}, {x.Out?.Cfg.Nameif}"));
            }
        }
        foreach (var (_, t) in lines.OrderBy(l => l.P)) sb.Append(t).Append('\n');
        sb.Append('\n');
        c.W(sb.ToString());
    }

    // ======================= ACL =======================
    static IEnumerable<string> Expand(Ace e, AsaConfig a)
    {
        // object / object-group を実アドレスに展開した行
        IEnumerable<string> Addrs(WildAddr w, string obj)
        {
            if (obj == null) { yield return AsaCli.Addr(w, null, a); yield break; }
            if (a.Objects.TryGetValue(obj, out var o))
            {
                yield return o.Kind switch { "host" => $"host {o.A}", "subnet" => $"{o.A} {o.B}", "range" => $"range {o.A} {o.B}", _ => "any" };
                yield break;
            }
            if (a.Groups.TryGetValue(obj, out var g))
                foreach (var l in g.Lines)
                {
                    var t = l.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if (t.Length >= 3 && t[1] == "host") yield return $"host {t[2]}";
                    else if (t.Length >= 3 && t[1] == "object" && a.Objects.TryGetValue(t[2], out var oo)) yield return oo.Kind == "host" ? $"host {oo.A}" : $"{oo.A} {oo.B}";
                    else if (t.Length >= 3) yield return $"{t[1]} {t[2]}";
                }
        }
        foreach (var s in Addrs(e.Src, e.SrcObj))
            foreach (var d in Addrs(e.Dst, e.DstObj))
            {
                var sb = new StringBuilder($"extended {e.Action} {e.Proto} {s}");
                if (e.SrcPort != null) sb.Append(' ').Append(AsaCli.Port(e.SrcPort));
                sb.Append(' ').Append(d);
                if (e.DstPort != null) sb.Append(' ').Append(AsaCli.Port(e.DstPort));
                if (e.IcmpName != null) sb.Append(' ').Append(e.IcmpName);
                if (e.Log) sb.Append(" log informational interval 300");
                yield return sb.ToString();
            }
    }

    static void AccessList(CmdCtx c)
    {
        var a = c.Cfg.Asa;
        var sb = new StringBuilder();
        if (!c.A.HasArg("name")) sb.Append("access-list cached ACL log flows: total 0, denied 0 (deny-flow-max 4096)\n            alert-interval 300\n");
        foreach (var acl in c.Cfg.Acls.Values.Where(x => !c.A.HasArg("name") || x.Name == c.A.Str("name")))
        {
            int elems = acl.Entries.Where(e => e.Action != "remark").Sum(e => Expand(e, a).Count());
            sb.Append($"access-list {acl.Name}; {elems} elements; name hash: {AsaCli.Hash(acl.Name)}\n");
            foreach (var e in acl.Entries)
            {
                if (e.Action == "remark") { sb.Append($"access-list {acl.Name} line {e.Seq} remark {e.Remark}\n"); continue; }
                var text = AsaCli.AceText(e, a);
                var h = AsaCli.Hash(acl.Name + text);
                bool obj = e.SrcObj != null || e.DstObj != null;
                sb.Append($"access-list {acl.Name} line {e.Seq} {text}{(e.Log ? " informational interval 300" : "")} (hitcnt={e.Hits}){(e.Inactive ? " (inactive)" : "")} {h} \n");
                if (obj)
                    foreach (var x in Expand(e, a)) sb.Append($"  access-list {acl.Name} line {e.Seq} {x} (hitcnt={e.Hits}) {AsaCli.Hash(acl.Name + x)} \n");
            }
        }
        c.W(sb.ToString());
    }

    // ======================= NAT =======================
    static void Nat(CmdCtx c)
    {
        var a = c.Cfg.Asa;
        var objs = a.Objects.Values.Where(o => o.NatType != null).OrderBy(o => o.NatType == "static" ? 0 : 1).ThenBy(o => o.Name, StringComparer.Ordinal).ToList();
        var sb = new StringBuilder();
        if (objs.Count == 0) { c.W(sb.ToString()); return; }
        sb.Append("\nAuto NAT Policies (Section 2)\n");
        int n = 1;
        foreach (var o in objs)
        {
            sb.Append($"{n++} ({o.NatReal}) to ({o.NatMapped}) source {o.NatType} {o.Name} {o.NatTarget}{(o.NatDns ? " dns" : "")}\n");
            sb.Append($"    translate_hits = {o.TranslateHits}, untranslate_hits = {o.UntranslateHits}\n");
            if (c.A.Has("detail"))
            {
                string real = o.Kind switch { "host" => $"{o.A}/32", "subnet" => $"{o.A}/{o.B.MaskLen()}", "range" => $"{o.A}-{o.B}", _ => "?" };
                var mip = o.NatTarget == "interface" ? c.Dev.Live.FirstOrDefault(i => i.Cfg.Nameif == o.NatMapped)?.PrimaryIp : Ip.TryParse(o.NatTarget, out var x) ? x : a.Objects.TryGetValue(o.NatTarget, out var mo) ? mo.A : null;
                sb.Append($"    Source - Origin: {real}, Translated: {mip}/{(o.NatType == "static" && o.Kind == "subnet" ? o.B.MaskLen() : 32)}\n");
            }
        }
        c.W(sb.ToString());
    }

    static void Xlate(CmdCtx c)
    {
        var d = c.Dev; var a = c.Cfg.Asa; var now = c.Net.Now;
        c.Net.ExpireConns(d);
        var statics = a.Objects.Values.Where(o => o.NatType == "static").ToList();
        var pats = d.St.Nat.Where(x => !x.Static).ToList();
        int n = statics.Count + pats.Count;
        var sb = new StringBuilder($"{n} in use, {Math.Max(n, n + 3)} most used\n");
        if (c.A.Has("count")) { c.W(sb.ToString()); return; }
        sb.Append("Flags: D - DNS, e - extended, I - identity, i - dynamic, r - portmap,\n       s - static, T - twice, N - net-to-net\n");
        foreach (var o in statics)
        {
            var mip = Ip.TryParse(o.NatTarget, out var x) ? x.ToString() : a.Objects.TryGetValue(o.NatTarget, out var mo) ? mo.A.ToString() : o.NatTarget;
            var real = o.Kind == "subnet" ? $"{o.A}/{o.B.MaskLen()}" : o.A.ToString();
            sb.Append($"NAT from {o.NatReal}:{real} to {o.NatMapped}:{mip}{(o.Kind == "subnet" ? "/" + o.B.MaskLen() : "")}\n    flags s idle {Idle(now - d.BootTime)} timeout 0:00:00\n");
        }
        foreach (var x in pats)
        {
            var inIf = d.Live.FirstOrDefault(i => i.Cfg.Nameif != null && i.OnSubnet(x.InLocal))?.Cfg.Nameif ?? "inside";
            var outIf = d.Live.FirstOrDefault(i => i.Cfg.Nameif != null && i.OwnsIp(x.InGlobal))?.Cfg.Nameif ?? "outside";
            sb.Append($"{x.Proto.ToUpperInvariant()} PAT from {inIf}:{x.InLocal}/{x.InLocalPort} to {outIf}:{x.InGlobal}/{x.InGlobalPort} flags ri idle {Idle(now - x.Used)} timeout 0:00:30\n");
        }
        c.W(sb.ToString());
    }

    static string Idle(TimeSpan t) => $"{(int)t.TotalHours}:{t.Minutes:D2}:{t.Seconds:D2}";

    static void Conn(CmdCtx c)
    {
        var d = c.Dev; var now = c.Net.Now;
        c.Net.ExpireConns(d);
        var list = d.St.Conns.ToList();
        var sb = new StringBuilder($"{list.Count} in use, {list.Count + 7} most used\n");
        if (c.A.Has("count")) { c.W(sb.ToString()); return; }
        if (c.A.Has("detail"))
            sb.Append("Flags: A - awaiting responder ACK to SYN, a - awaiting initiator ACK to SYN,\n       b - TCP state-bypass or nailed,\n       C - CTIQBE media, c - cluster centralized,\n       D - DNS, d - dump, E - outside back connection, e - semi-distributed,\n       F - initiator FIN, f - responder FIN,\n       G - group, g - MGCP, H - H.323, h - H.225.0, I - initiator data,\n       i - incomplete, J - GTP, j - GTP data, K - GTP t3-response\n       k - Skinny media, L - decap tunnel, M - SMTP data, m - SIP media\n       N - inspected by Snort (1 - preserve-connection enabled, 2 - preserve-connection in effect)\n       n - GUP, O - responder data, o - offloaded,\n       P - inside back connection, p - passenger flow\n       q - SQL*Net data, R - initiator acknowledged FIN,\n       R - UDP SUNRPC, r - responder acknowledged FIN,\n       T - SIP, t - SIP transient, U - up,\n       V - VPN orphan, v - M3UA W - WAAS,\n       w - secondary domain backup,\n       X - inspected by service module,\n       x - per session, Y - director stub flow, y - backup stub flow,\n       Z - Scansafe redirection, z - forwarding stub flow\n\n");
        foreach (var x in list)
        {
            var idle = now - x.Created;
            var flags = x.Proto == "tcp" ? "UIO" : x.Proto == "udp" ? "-" : "";
            if (c.A.Has("detail"))
                sb.Append($"{x.Proto.ToUpperInvariant()} {x.OutIf}: {x.Dst}/{x.DPort} {x.InIf}: {x.Src}/{x.SPort},\n    flags {flags}, idle {(int)idle.TotalSeconds}s, uptime {(int)idle.TotalSeconds}s, timeout {(x.Proto == "tcp" ? "1h0m" : x.Proto == "udp" ? "2m0s" : "2s")}, bytes {x.Bytes + 1000}\n");
            else
                sb.Append($"{x.Proto.ToUpperInvariant()} {x.OutIf}  {x.Dst}:{x.DPort} {x.InIf}  {x.Src}:{x.SPort}, idle {Idle(idle)}, bytes {x.Bytes + 1000}, flags {flags}\n");
        }
        c.W(sb.ToString());
    }

    static void Arp(CmdCtx c)
    {
        var d = c.Dev; var now = c.Net.Now;
        var sb = new StringBuilder();
        foreach (var e in d.St.Arp.Values.Where(e => e.Iface?.Cfg.Nameif != null && !e.Iface.OwnsIp(e.Ip)).OrderBy(e => e.Iface.Cfg.Nameif).ThenBy(e => e.Ip))
            sb.Append($"\t{e.Iface.Cfg.Nameif} {e.Ip} {e.Mac} {(int)Math.Min(14400, (now - e.Time).TotalSeconds)}\n");
        c.W(sb.ToString());
    }

    static void Logging(CmdCtx c)
    {
        var a = c.Cfg.Asa;
        var sb = new StringBuilder();
        sb.Append($"Syslog logging: {(a.LoggingEnable ? "enabled" : "disabled")}\n    Facility: 20\n    Timestamp logging: {(a.LoggingTimestamp ? "enabled" : "disabled")}\n    Timestamp Format: LEGACY\n    Hide Username logging: enabled\n    Standby logging: disabled\n    Debug-trace logging: disabled\n");
        sb.Append($"    Console logging: {(a.LoggingConsole != null ? "level " + a.LoggingConsole : "disabled")}\n    Monitor logging: disabled\n");
        sb.Append($"    Buffer logging: {(a.LoggingBuffered != null ? "level " + a.LoggingBuffered + ", " + c.Dev.St.Log.Count + " messages logged" : "disabled")}\n");
        sb.Append($"    Trap logging: {(c.Cfg.LoggingTrapLevel != null ? "level " + c.Cfg.LoggingTrapLevel + ", facility 20, " + c.Dev.St.Log.Count + " messages logged" : "disabled")}\n");
        foreach (var h in a.LoggingHosts) sb.Append($"        Logging to {h.If} {h.Ip}\n");
        sb.Append("    Permit-hostdown logging: disabled\n    History logging: disabled\n    Device ID: disabled\n    Mail logging: disabled\n    ASDM logging: disabled\n");
        if (a.LoggingBuffered != null) foreach (var l in c.Dev.St.Log) sb.Append(l.Text).Append('\n');
        c.W(sb.ToString());
    }

    static void SshSessions(CmdCtx c)
    {
        var sb = new StringBuilder("\nSID Client IP       Version Mode Encryption Hmac          State           Username\n");
        int sid = 0;
        foreach (var t in IosShow.TerminalsProvider?.Invoke(c.Net).Where(t => t.Dev == c.Dev && !t.IsConsole && t is IosSession s && s.LoggedIn) ?? Enumerable.Empty<Terminal>())
        {
            sb.Append($"{sid,-4}{Pad(t.FromIp, 16)}2.0     IN   aes256-ctr hmac-sha2-256 SessionStarted  {t.User}\n");
            sb.Append($"{"",-4}{"",-16}        OUT  aes256-ctr hmac-sha2-256 SessionStarted  {t.User}\n");
            sid++;
        }
        c.W(sb.ToString());
    }

    static void ServicePolicy(CmdCtx c)
    {
        var a = c.Cfg.Asa;
        var sb = new StringBuilder("\nGlobal policy: \n  Service-policy: global_policy\n    Class-map: inspection_default\n");
        foreach (var x in a.Inspect)
        {
            var name = x.Split(' ')[0];
            long pk = x == "icmp" ? c.Dev.St.Conns.Count(k => k.Proto == "icmp") : 0;
            sb.Append($"      Inspect: {x}, packet {pk}, lock fail 0, drop 0, reset-drop 0, 5-min-pkt-rate 0 pkts/sec, v6-fail-close 0 sctp-drop-override 0\n");
        }
        c.W(sb.ToString());
    }

    static void AspDrop(CmdCtx c)
    {
        var logs = c.Dev.St.Log;
        int acl = logs.Count(l => l.Text.Contains("106023") || l.Text.Contains("106001") || l.Text.Contains("106014") || l.Text.Contains("106006"));
        var sb = new StringBuilder("\nFrame drop:\n");
        if (acl > 0) sb.Append($"  Flow is denied by configured rule (acl-drop)                         {acl,10}\n");
        sb.Append("  No route to host (no-route)                                                 3\n  Reverse-path verify failed (rpf-violated)                                   1\n\n");
        sb.Append($"Last clearing: {c.Net.DeviceTime(c.Dev).AddDays(-7).ToString("HH:mm:ss", Inv)} {c.Dev.Cfg.TzName ?? "UTC"} {c.Net.DeviceTime(c.Dev).AddDays(-7).ToString("MMM d yyyy", Inv)} by enable_15\n\nFlow drop:\n\nLast clearing: Never\n");
        c.W(sb.ToString());
    }
}
