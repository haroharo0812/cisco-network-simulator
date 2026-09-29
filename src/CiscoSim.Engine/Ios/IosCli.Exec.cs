using System.Globalization;
using System.Text;

namespace CiscoSim.Engine;

public static partial class IosCli
{
    static void BuildExec()
    {
        var u = G("user");
        var p = G("priv");

        // ---------- enable / disable / exit ----------
        u.Add("enable [<0-15>:lvl]", c => c.S.DoEnable(c));
        p.Add("enable [<0-15>:lvl]", c => { var l = c.A.IntOpt("lvl") ?? 15; if (l < c.S.Priv) { c.S.Priv = l; if (l < 15) c.S.Mode = "user"; } });
        H("user", "enable", "Turn on privileged commands"); H("priv", "enable", "Turn on privileged commands");
        H("user", "enable <0-15>", "Enable level"); H("priv", "enable <0-15>", "Enable level");
        p.Add("disable [<0-15>:lvl]", c => { c.S.Priv = c.A.IntOpt("lvl") ?? 1; c.S.Mode = c.S.Priv >= 15 ? "priv" : "user"; });
        H("priv", "disable", "Turn off privileged commands");
        foreach (var m in ExecModes)
        {
            G(m).Add("exit", c => c.S.Logout(c));
            G(m).Add("logout", c => c.S.Logout(c));
            G(m).Add("quit", c => c.S.Logout(c), hidden: true);
            H(m, "exit", "Exit from the EXEC");
            H(m, "logout", "Exit from the EXEC");
        }
        p.Add("configure [terminal]", c =>
        {
            c.S.Mode = "config";
            c.Wl("Enter configuration commands, one per line.  End with CNTL/Z.");
            c.ConfigChanged = false;
        });
        H("priv", "configure", "Enter configuration mode");
        H("priv", "configure terminal", "Configure from the terminal");

        // ---------- terminal ----------
        foreach (var m in ExecModes)
        {
            var g = G(m);
            g.Add("terminal length <0-512>:n", c => c.T.TermLength = c.A.Int("n"));
            g.Add("terminal width <0-512>:n", c => c.T.TermWidth = c.A.Int("n"));
            g.Add("terminal monitor", c => { if (c.T.IsConsole) { } c.T.Monitor = true; });
            g.Add("terminal no monitor", c => c.T.Monitor = false);
            g.Add("terminal no length", c => c.T.TermLength = 24);
            g.H("terminal length", "Set number of lines on a screen");
            g.H("terminal length <0-512>", "Number of lines on screen (0 for no pausing)");
            g.H("terminal width", "Set width of the display terminal");
            g.H("terminal monitor", "Copy debug output to the current terminal line");
            g.H("terminal no", "Negate a command or set its defaults");
            g.H("terminal", "Set terminal line parameters");
        }

        // ---------- ping / traceroute ----------
        foreach (var m in ExecModes)
        {
            var g = G(m);
            g.Add("ping", c => c.S.ExtendedPing(c));
            g.Add("ping [vrf WORD:vrf] {A.B.C.D:dst|WORD:host} [source {IFACE:srcif|A.B.C.D:srcip}] [repeat <1-2147483647>:rep] [size <36-18024>:size] [df-bit] [timeout <0-3600>:to]", c => IosExec.Ping(c));
            g.Add("ping [vrf WORD:vrf] {A.B.C.D:dst|WORD:host} [repeat <1-2147483647>:rep] [size <36-18024>:size] [source {IFACE:srcif|A.B.C.D:srcip}] [df-bit] [timeout <0-3600>:to]", c => IosExec.Ping(c), hidden: true);
            g.Add("ping [vrf WORD:vrf] {A.B.C.D:dst|WORD:host} [size <36-18024>:size] [df-bit] [source {IFACE:srcif|A.B.C.D:srcip}] [repeat <1-2147483647>:rep]", c => IosExec.Ping(c), hidden: true);
            g.H("ping WORD", "Ping destination address or hostname");
            g.H("ping A.B.C.D", "Ping destination address or hostname");
            g.H("ping vrf WORD", "VRF name");
            g.Add("traceroute [vrf WORD:vrf] {A.B.C.D:dst|WORD:host} [source {IFACE:srcif|A.B.C.D:srcip}] [numeric] [timeout <0-3600>:to] [probe <1-65535>:probe] [ttl <0-255>:minttl <0-255>:maxttl]", c => IosExec.Trace(c));
            g.Add("traceroute [vrf WORD:vrf] {A.B.C.D:dst|WORD:host} [numeric] [source {IFACE:srcif|A.B.C.D:srcip}]", c => IosExec.Trace(c), hidden: true);
            g.H("traceroute WORD", "Trace route to destination address or hostname");
            g.H("traceroute A.B.C.D", "Trace route to destination address or hostname");
            g.H("traceroute numeric", "display numeric address");
            g.H("traceroute ttl", "Set time-to-live");

            g.Add("ssh [-v {1|2}] -l WORD:user [-p <0-65535>:port] {A.B.C.D:dst|WORD:host}", c => IosExec.Ssh(c));
            g.Add("ssh [-v {1|2}] {A.B.C.D:dst|WORD:host} -l WORD:user", c => IosExec.Ssh(c), hidden: true);
            g.H("ssh", "Open a secure shell client connection");
            g.H("ssh -l", "Log in using this user name");
            g.H("ssh -v", "Specify SSH Protocol Version");
            g.H("ssh -p", "Connect to this port");
            g.Add("telnet {A.B.C.D:dst|WORD:host} [<0-65535>:port]", c => IosExec.Telnet(c));
            g.H("telnet", "Open a telnet connection");
            g.Add("show", _ => { }, hidden: true);
        }

        // ---------- 設定の保存・再起動 ----------
        p.Add("copy running-config startup-config", c => c.S.CopyRunStart(c));
        p.Add("copy startup-config running-config", c => c.S.CopyStartRun(c));
        p.Add("copy running-config {tftp:|flash:|bootflash:|scp:|ftp:} [LINE]", c => c.Wl("%Error opening tftp://255.255.255.255/ (Timed out)"));
        p.H("copy", "Copy from one file to another");
        p.H("copy running-config", "Copy from current system configuration");
        p.H("copy startup-config", "Copy from startup configuration");
        p.H("copy running-config startup-config", "Copy to startup configuration");
        p.H("copy startup-config running-config", "Update (merge with) current system configuration");
        p.Add("write [memory]", c => { c.S.SaveConfig(c); });
        p.Add("write erase", c => c.S.EraseStartup(c));
        p.Add("write terminal", c => c.W(IosRun.Render(c.Dev)));
        p.H("write", "Write running configuration to memory, network, or terminal");
        p.H("write memory", "Write to NV memory");
        p.H("write erase", "Erase NV memory");
        p.H("write terminal", "Write to terminal");
        p.Add("erase {startup-config|nvram:}", c => c.S.EraseStartup(c));
        p.H("erase", "Erase a filesystem");
        p.H("erase startup-config", "Erase contents of configuration memory");
        p.Add("reload [in <1-999>:min] [LINE]", c => c.S.Reload(c));
        p.Add("reload cancel", c => c.Wl("% No reload is scheduled."));
        p.H("reload", "Halt and perform a cold restart");
        p.Add("dir [{flash:|bootflash:|nvram:}]", c => IosExec.Dir(c));
        p.H("dir", "List files on a filesystem");
        p.Add("clock set TIME:t <1-31>:day WORD:month <1993-2035>:year", c => IosExec.ClockSet(c));
        p.H("clock", "Manage the system clock");
        p.H("clock set", "Set the time and date");
        p.H("clock set TIME", "Current Time");

        // ---------- clear ----------
        p.Add("clear arp-cache [interface IFACE:if]", c => { c.Dev.St.Arp.Clear(); });
        p.Add("clear counters [IFACE:if]", c => c.S.ClearCounters(c));
        p.Add("clear ip ospf [<1-65535>:pid] process", c => c.S.ClearOspf(c));
        p.Add("clear ip bgp {*|A.B.C.D:peer} [soft] [in|out]", c => IosExec.ClearBgp(c));
        p.Add("clear ip nat translation *", c => { c.Dev.St.Nat.RemoveAll(e => !e.Static); });
        p.Add("clear ip nat statistics", c => { c.Dev.St.NatHits = 0; c.Dev.St.NatMisses = 0; });
        p.Add("clear mac address-table dynamic [address H.H.H:mac] [interface IFACE:if] [vlan <1-4094>:vlan]", c => IosExec.ClearMac(c));
        p.Add("clear logging", c => c.S.Ask("Clear logging buffer [confirm]", _ => { c.Dev.St.Log.Clear(); return "\n"; }, confirm: true));
        p.Add("clear ip dhcp binding {*|A.B.C.D:ip}", c => { if (c.A.Has("*")) c.Dev.St.DhcpBindings.Clear(); else c.Dev.St.DhcpBindings.Remove(c.A.Ip("ip")); });
        p.Add("clear ip route *", c => { c.Net.Touch(); });
        p.Add("clear errdisable interface IFACE:if [vlan VLANS]", c => IosExec.ClearErrdisable(c));
        p.Add("clear port-security {all|dynamic|sticky} [interface IFACE:if]", c => IosExec.ClearPortSecurity(c));
        p.Add("clear spanning-tree detected-protocols [interface IFACE:if]", _ => { });
        p.Add("clear line <0-1869>:n", c => c.S.Ask("[confirm]", _ => " [OK]\n", confirm: true));
        p.Add("clear ip arp A.B.C.D:ip", c => { foreach (var k in c.Dev.St.Arp.Keys.Where(k => k.Ip == c.A.Ip("ip")).ToList()) c.Dev.St.Arp.Remove(k); });
        p.H("clear", "Reset functions");
        p.H("clear arp-cache", "Clear the entire ARP cache");
        p.H("clear counters", "Clear counters on one or all interfaces");
        p.H("clear ip", "IP");
        p.H("clear ip ospf", "OSPF clear commands");
        p.H("clear ip ospf process", "Reset OSPF process");
        p.H("clear ip bgp", "Clear BGP connections");
        p.H("clear ip bgp *", "Clear all peers");
        p.H("clear ip bgp soft", "Soft reconfig");
        p.H("clear ip nat", "Clear NAT");
        p.H("clear ip nat translation", "Clear dynamic translation");
        p.H("clear ip nat translation *", "Delete all dynamic translations");
        p.H("clear mac address-table", "MAC forwarding table");
        p.H("clear mac address-table dynamic", "dynamic entry type");
        p.H("clear logging", "Clear logging buffer");
        p.H("clear errdisable", "Clear the err-disabled state of an interface");
        p.H("clear port-security", "Clear secure MAC addresses and sticky MAC addresses from the database");

        // ---------- debug ----------
        foreach (var d in new[] { "ip ospf adj", "ip ospf hello", "ip ospf events", "ip icmp", "ip packet", "ip bgp", "ip bgp updates", "standby", "standby events", "spanning-tree events", "ip dhcp server events", "ip dhcp server packet", "ip nat", "ip routing", "arp", "etherchannel", "lacp" })
        {
            var key = d;
            p.Add("debug " + d, c => { c.S.Debugs.Add(key); c.Wl(IosExec.DebugOnText(key)); });
            p.Add("undebug " + d, c => { c.S.Debugs.Remove(key); c.Wl(IosExec.DebugOnText(key).Replace(" is on", " is off")); });
            p.Add("no debug " + d, c => { c.S.Debugs.Remove(key); c.Wl(IosExec.DebugOnText(key).Replace(" is on", " is off")); }, hidden: true);
        }
        p.Add("undebug all", c => { c.S.Debugs.Clear(); c.Wl("All possible debugging has been turned off"); });
        p.Add("no debug all", c => { c.S.Debugs.Clear(); c.Wl("All possible debugging has been turned off"); });
        p.Add("un all", c => { c.S.Debugs.Clear(); c.Wl("All possible debugging has been turned off"); }, hidden: true);
        p.H("debug", "Debugging functions (see also 'undebug')");
        p.H("undebug", "Disable debugging functions (see also 'debug')");
        p.H("undebug all", "Disable all debugging");
        p.H("debug ip", "IP information");
        p.H("debug ip ospf", "OSPF information");
        p.H("debug ip ospf adj", "OSPF adjacency events");
        p.H("debug ip icmp", "ICMP transactions");
        p.H("debug standby", "Hot standby protocol");

        BuildShow();
    }
}

/// <summary>EXEC コマンドの実処理。</summary>
public static class IosExec
{
    public static string DebugOnText(string key) => key switch
    {
        "ip ospf adj" => "OSPF adjacency debugging is on",
        "ip ospf hello" => "OSPF hello debugging is on",
        "ip ospf events" => "OSPF events debugging is on",
        "ip icmp" => "ICMP packet debugging is on",
        "ip packet" => "IP packet debugging is on",
        "ip bgp" => "BGP debugging is on for address family: IPv4 Unicast",
        "ip bgp updates" => "BGP updates debugging is on for address family: IPv4 Unicast",
        "standby" => "HSRP Errors debugging is on\nHSRP Events debugging is on\nHSRP Packets debugging is on",
        "standby events" => "HSRP Events debugging is on",
        "spanning-tree events" => "Spanning Tree event debugging is on",
        "ip dhcp server events" => "DHCP server event debugging is on.",
        "ip dhcp server packet" => "DHCP server packet debugging is on.",
        "ip nat" => "IP NAT debugging is on",
        "ip routing" => "IP routing debugging is on",
        "arp" => "ARP packet debugging is on",
        "etherchannel" => "EtherChannel/PAgP Shim debugging is on",
        "lacp" => "Link Aggregation Control Protocol all debugging is on",
        _ => key + " debugging is on"
    };

    static Ip? ResolveHost(CmdCtx c, out string err)
    {
        err = null;
        if (c.A.IpOpt("dst") is Ip ip) return ip;
        var host = c.A.Str("host");
        var ipByName = c.Net.ResolveName(c.Dev, host);
        if (ipByName != null) return ipByName;
        if (c.Dev.Cfg.DomainLookup && c.Dev.Cfg.NameServers.Count > 0)
            err = $"Translating \"{host}\"...domain server ({c.Dev.Cfg.NameServers[0]})\n% Unrecognized host or address, or protocol not running.\n\n";
        else if (c.Dev.Cfg.DomainLookup)
            err = $"Translating \"{host}\"...domain server (255.255.255.255)\n% Unrecognized host or address, or protocol not running.\n\n";
        else err = "% Unrecognized host or address, or protocol not running.\n\n";
        return null;
    }

    public static void Ping(CmdCtx c)
    {
        var dst = ResolveHost(c, out var err);
        if (dst == null) { c.W(err); return; }
        var o = new PingOpts
        {
            Dst = dst.Value,
            Vrf = c.A.Str("vrf") ?? "",
            Count = c.A.IntOpt("rep") ?? 5,
            Size = c.A.IntOpt("size") ?? 100,
            Df = c.A.Has("df-bit"),
            Timeout = c.A.IntOpt("to") ?? 2,
        };
        if (c.A.If("srcif") is IfRef sr)
        {
            var si = IosCli.IfOf(c.Dev, sr);
            if (si == null || si.PrimaryIp == null) { c.Wl($"% Invalid source interface - IP not enabled or interface is down"); return; }
            o.SrcIf = si;
        }
        if (c.A.IpOpt("srcip") is Ip sip)
        {
            if (!c.Dev.Live.Any(i => i.OwnsIp(sip))) { c.Wl($"% Invalid source address- IP address not on any of our {(c.Dev.P.IsSwitch ? "up " : "")}interfaces"); return; }
            o.Src = sip;
        }
        if (o.Vrf != "" && !c.Dev.Cfg.Vrfs.ContainsKey(o.Vrf)) { c.Wl($"% VRF {o.Vrf} does not have a usable source address"); return; }
        c.W(PingText(c.Net, c.Dev, o, c.S));
    }

    public static string PingText(Network net, Device d, PingOpts o, IosSession s = null)
    {
        var sb = new StringBuilder();
        sb.Append("Type escape sequence to abort.\n");
        sb.Append($"Sending {o.Count}, {o.Size}-byte ICMP Echos to {o.Dst}, timeout is {o.Timeout} seconds:\n");
        if (o.Src != null || o.SrcIf != null) sb.Append($"Packet sent with a source address of {o.Src ?? o.SrcIf.PrimaryIp}\n");
        if (o.Df) sb.Append("Packet sent with the DF bit set\n");
        var r = net.Ping(d, o);
        if (r.Error != null) { sb.Append(r.Error); return sb.ToString(); }
        var chars = r.Chars;
        for (int i = 0; i < chars.Length; i += 70) sb.Append(chars.Substring(i, Math.Min(70, chars.Length - i))).Append('\n');
        if (r.Ok > 0) sb.Append($"Success rate is {r.Ok * 100 / r.Sent} percent ({r.Ok}/{r.Sent}), round-trip min/avg/max = {r.Min}/{r.Avg}/{r.Max} ms\n");
        else sb.Append($"Success rate is 0 percent (0/{r.Sent})\n");
        if (s != null && s.Debugs.Contains("ip icmp") && r.Ok > 0)
            foreach (var _ in Enumerable.Range(0, Math.Min(r.Ok, 5)))
                sb.Append(net.FormatLog(d, "", $"ICMP: echo reply rcvd, src {o.Dst}, dst {r.SrcUsed}, topology BASE, dscp 0 topoid 0").Replace("%: ", "")).Append('\n');
        return sb.ToString();
    }

    public static void Trace(CmdCtx c)
    {
        var dst = ResolveHost(c, out var err);
        if (dst == null) { c.W(err); return; }
        var o = new PingOpts { Dst = dst.Value, Vrf = c.A.Str("vrf") ?? "", Count = c.A.IntOpt("probe") ?? 3 };
        if (c.A.If("srcif") is IfRef sr) o.SrcIf = IosCli.IfOf(c.Dev, sr);
        if (c.A.IpOpt("srcip") is Ip sip) o.Src = sip;
        int minTtl = c.A.IntOpt("minttl") ?? 1, maxTtl = c.A.IntOpt("maxttl") ?? 30;
        var sb = new StringBuilder();
        sb.Append("Type escape sequence to abort.\n");
        sb.Append($"Tracing the route to {(c.A.Str("host") != null ? c.A.Str("host") + " (" + dst + ")" : dst.ToString())}\n");
        sb.Append("VRF info: (vrf in name/id, vrf out name/id)\n");
        var hops = c.Net.Traceroute(c.Dev, o, Math.Max(1, minTtl), Math.Max(minTtl, maxTtl));
        foreach (var h in hops)
        {
            sb.Append($"{h.Ttl,3} ");
            if (h.Ip == null) { sb.Append(string.Join(" ", Enumerable.Repeat("*", o.Count)) + " \n"); continue; }
            sb.Append(h.Ip);
            if (h.As != null) sb.Append($" [AS {h.As}]");
            sb.Append(' ');
            sb.Append(string.Join(" ", h.Rtts.Select(r => r < 0 ? "*" : r + " msec")));
            if (h.Flag != null) sb.Append(' ').Append(h.Flag);
            sb.Append('\n');
        }
        c.W(sb.ToString());
    }

    public static void Ssh(CmdCtx c)
    {
        var dst = ResolveHost(c, out var err);
        if (dst == null) { c.W(err); return; }
        var user = c.A.Str("user");
        c.W(c.Net.SshFrom(c.S, dst.Value, user, c.A.IntOpt("port") ?? 22, c.A.Str("vrf")));
    }

    public static void Telnet(CmdCtx c)
    {
        var dst = ResolveHost(c, out var err);
        if (dst == null) { c.W(err); return; }
        c.W(c.Net.TelnetFrom(c.S, dst.Value, c.A.IntOpt("port") ?? 23));
    }

    public static void ClearBgp(CmdCtx c)
    {
        var b = c.Dev.Cfg.Bgp;
        if (b == null) return;
        bool soft = c.A.Has("soft") || c.A.Has("in") || c.A.Has("out");
        var peers = c.A.Has("*") ? b.Neighbors.Keys.ToList() : new List<Ip> { c.A.Ip("peer") };
        if (!c.A.Has("*") && !b.Neighbors.ContainsKey(c.A.Ip("peer"))) { c.Wl("% BGP: No such neighbor"); return; }
        if (!soft) c.Net.ResetBgpPeers(c.Dev, peers, "User reset");
        else c.Net.Touch();
    }

    public static void ClearMac(CmdCtx c)
    {
        var t = c.Dev.St.MacTable;
        foreach (var k in t.Keys.ToList())
        {
            var e = t[k];
            if (e.Type != "DYNAMIC") continue;
            if (c.A.HasArg("mac") && e.Mac != c.A.Mac("mac")) continue;
            if (c.A.HasArg("vlan") && e.Vlan != c.A.Int("vlan")) continue;
            if (c.A.If("if") is IfRef r && e.Port?.Name != r.Canonical) continue;
            t.Remove(k);
        }
    }

    public static void ClearErrdisable(CmdCtx c)
    {
        var i = IosCli.IfOf(c.Dev, c.A.If("if"));
        if (i == null) return;
        if (i.ErrDisabled != null)
        {
            i.ErrDisabled = null;
            c.Net.Touch();
        }
    }

    public static void ClearPortSecurity(CmdCtx c)
    {
        foreach (var i in c.Dev.Live)
        {
            if (c.A.If("if") is IfRef r && i.Name != r.Canonical) continue;
            if (c.A.Has("all") || c.A.Has("dynamic")) i.PsLearned.Clear();
            if (c.A.Has("all") || c.A.Has("sticky")) i.Cfg.PsMacs.RemoveAll(m => m.Sticky);
        }
        c.Net.Touch();
    }

    public static void Dir(CmdCtx c)
    {
        var d = c.Dev;
        var fs = d.P.SysImage.StartsWith("bootflash") ? "bootflash:" : "flash:";
        var files = new List<(long Size, string Name)>();
        if (d.P.Image == "CAT9K_IOSXE" || d.P.Image == "CAT9K_LITE_IOSXE")
        {
            var pfx = d.P.Image == "CAT9K_IOSXE" ? "cat9k" : "cat9k_lite";
            files.Add((7845, "packages.conf"));
            files.Add((d.P.Image == "CAT9K_IOSXE" ? 56411136 : 43025408, $"{pfx}-rpbase.17.15.03.SPA.pkg"));
            files.Add((d.P.Image == "CAT9K_IOSXE" ? 433586176 : 223756288, $"{pfx}-srdriver.17.15.03.SPA.pkg"));
            files.Add((2048, "vlan.dat"));
        }
        else files.Add((903234560, "c8000be-universalk9.17.15.03.SPA.bin"));
        files.Add((d.StartupText?.Length ?? 0, "nvram_config"));
        c.Wl($"Directory of {fs}/");
        c.Wl();
        int n = 12;
        foreach (var f in files) c.Wl($"{n++,7}  -rw-  {f.Size,12}  Sep 1 2026 03:14:15 +09:00  {f.Name}");
        c.Wl();
        c.Wl("11353194496 bytes total (8743215104 bytes free)");
    }

    public static void ClockSet(CmdCtx c)
    {
        var months = CultureInfo.InvariantCulture.DateTimeFormat.AbbreviatedMonthNames;
        var m = Array.FindIndex(months, x => x.Length > 0 && c.A.Str("month").StartsWith(x, StringComparison.OrdinalIgnoreCase)) + 1;
        if (m <= 0) { c.Wl("% Invalid input detected"); return; }
        var t = (TimeSpan)c.A.Val("t");
        var local = new DateTime(c.A.Int("year"), m, Math.Min(c.A.Int("day"), DateTime.DaysInMonth(c.A.Int("year"), m))) + t;
        var utc = local.AddHours(-c.Dev.Cfg.TzHours).AddMinutes(-c.Dev.Cfg.TzMins);
        c.Net.ClockOffset = utc - DateTime.UtcNow;
    }
}
