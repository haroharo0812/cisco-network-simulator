using System.Text.RegularExpressions;

namespace CiscoSim.Engine;

/// <summary>
/// NX-OS(Nexus 9000)のコマンド定義。IOS XE と同じ構文木の仕組みを使い、モード・コマンド・ヘルプ文だけを NX-OS 用に持つ。
/// feature で有効にしていない機能のコマンドは隠れる(入力すると % Invalid command)。
/// </summary>
public static partial class IosCli
{
    public static readonly Dictionary<string, Grammar> NxGrammars = new();
    public static readonly Grammar NxPipeGrammar = new("nxpipe");

    static Grammar N(string m) => NxGrammars[m];
    static readonly string[] NxIfModes = { "if", "if-range" };
    static readonly string[] NxAllCfg = { "config", "if", "if-range", "vlan", "ospf", "bgp", "bgp-af", "bgp-nbr", "bgp-nbr-af", "vpc", "hsrp", "acl", "route-map", "line", "console", "vrf" };

    /// <summary>NX-OS の feature 名と説明(feature ? の一覧)。</summary>
    public static readonly (string Name, string Help)[] NxFeatures =
    {
        ("bash-shell", "Enable/Disable Bash Shell"),
        ("bfd", "Bfd"),
        ("bgp", "Enable/Disable Border Gateway Protocol (BGP)"),
        ("dhcp", "Enable/Disable DHCP Manager"),
        ("eigrp", "Enable/Disable Enhanced Interior Gateway Routing Protocol (EIGRP)"),
        ("hsrp", "Enable/Disable Hot Standby Router Protocol (HSRP)"),
        ("interface-vlan", "Enable/Disable interface vlan"),
        ("lacp", "Enable/Disable LACP"),
        ("lldp", "Enable/Disable LLDP"),
        ("nxapi", "Enable/Disable NX-API"),
        ("ospf", "Enable/Disable Open Shortest Path First Protocol (OSPF)"),
        ("pim", "Enable/Disable Protocol Independent Multicast (PIM)"),
        ("scp-server", "Enable/Disable SCP server"),
        ("ssh", "Enable/Disable ssh"),
        ("tacacs+", "Enable/Disable tacacs+"),
        ("telnet", "Enable/Disable telnet"),
        ("udld", "Enable/Disable UDLD"),
        ("vpc", "Enable/Disable VPC (Virtual Port Channel)"),
        ("vrrp", "Enable/Disable Virtual Router Redundancy Protocol (VRRP)"),
    };

    static void BuildNx()
    {
        foreach (var m in new[] { "priv" }.Concat(NxAllCfg)) NxGrammars[m] = new Grammar("nx-" + m);
        BuildNxPipe();
        BuildNxExec();
        NxShow.Register(N("priv"));
        BuildNxGlobal();
        BuildNxIface();
        BuildNxRouting();
        BuildNxSubmodeCommon();
    }

    static void BuildNxPipe()
    {
        var p = NxPipeGrammar;
        foreach (var (kw, pat, help) in new[]
        {
            ("begin", "begin LINE", "Begin with the line that matches"),
            ("count", "count", "Count number of lines"),
            ("egrep", "egrep LINE", "Egrep - print lines matching a pattern"),
            ("exclude", "exclude LINE", "Exclude lines that match"),
            ("grep", "grep LINE", "Grep - print lines matching a pattern"),
            ("head", "head [LINE]", "Display first lines"),
            ("include", "include LINE", "Include lines that match"),
            ("last", "last [LINE]", "Display last lines"),
            ("no-more", "no-more", "Turn-off pagination for command output"),
            ("section", "section LINE", "Show lines that include the pattern as well as the subsequent lines that are more indented than matching line"),
            ("wc", "wc", "Count words, lines, characters"),
        })
        {
            p.Add(pat, _ => { });
            p.H(kw, help);
        }
    }

    static void BuildNxSubmodeCommon()
    {
        foreach (var m in NxAllCfg)
        {
            var g = N(m);
            g.Add("exit", c => { c.S.Exit(); c.ConfigChanged = false; });
            g.Add("end", c => { c.S.EndConfig(); c.ConfigChanged = false; });
            g.Add("do LINE", _ => { });
            g.Add("where", c => { c.Wl($"  {NxWhere(c.S)}   {c.S.User}@{c.Dev.Hostname}"); c.ConfigChanged = false; });
            g.H("exit", "Exit from command interpreter");
            g.H("end", "Go to exec mode");
            g.H("do", "EXEC command");
            g.H("where", "Shows the cli context you are in");
            g.H("no", "Negate a command or set its defaults");
        }
        N("bgp-af").Add("exit-address-family", c => { c.S.Exit(); c.ConfigChanged = false; }, hidden: true);
    }

    static string NxWhere(IosSession s) => s.Mode switch
    {
        "config" => "conf",
        "if" => $"conf; interface {s.Ifs.FirstOrDefault()?.Name}",
        "vlan" => $"conf; vlan {string.Join(",", s.VlanCtx)}",
        "ospf" => $"conf; router ospf {s.OspfCtx?.Pid}",
        "vpc" => $"conf; vpc domain {s.Dev.Cfg.VpcDomain?.Id}",
        "hsrp" => $"conf; interface {s.Ifs.FirstOrDefault()?.Name}; hsrp {s.HsrpCtx?.Group}",
        _ => "conf"
    };

    // ============================ EXEC ============================
    static void BuildNxExec()
    {
        var p = N("priv");
        p.Add("configure [terminal]", c =>
        {
            if (c.S.NxOperator) { c.Wl("% Permission denied for the role"); return; }
            c.S.Mode = "config";
            c.Wl("Enter configuration commands, one per line. End with CNTL/Z.");
            c.ConfigChanged = false;
        });
        p.H("configure", "Enter configuration mode");
        p.H("configure terminal", "Configure the system from terminal input");
        p.Add("exit", c => c.S.NxLogout(c));
        p.H("exit", "Exit from the EXEC");
        p.Add("end", _ => { }, hidden: true);
        p.Add("terminal length <0-511>:n", c => c.T.TermLength = c.A.Int("n"));
        p.Add("terminal width <24-511>:n", c => c.T.TermWidth = c.A.Int("n"));
        p.Add("terminal monitor", c => c.T.Monitor = true);
        p.Add("terminal no monitor", c => c.T.Monitor = false);
        p.H("terminal", "Set terminal line parameters");
        p.H("terminal length", "Set number of lines on a screen");
        p.H("terminal length <0-511>", "Number of lines to display on the screen. Enter 0 to disable paging");
        p.H("terminal monitor", "Copy syslog output to the current terminal line");
        p.H("terminal width", "Set width of the display terminal");

        p.Add("ping {A.B.C.D:dst|WORD:host} [count <1-655350>:cnt] [packet-size <1-65468>:size] [source {A.B.C.D:srcip|IFACE:srcif}] [vrf WORD:vrf] [df-bit] [timeout <1-60>:to]", NxExec.Ping);
        p.Add("ping {A.B.C.D:dst|WORD:host} [vrf WORD:vrf] [source {A.B.C.D:srcip|IFACE:srcif}] [count <1-655350>:cnt] [packet-size <1-65468>:size] [df-bit]", NxExec.Ping, hidden: true);
        p.H("ping", "Test network reachability");
        p.H("ping A.B.C.D", "Enter IPv4 address");
        p.H("ping WORD", "Enter Hostname");
        p.H("ping A.B.C.D count", "Number of pings to send");
        p.H("ping A.B.C.D packet-size", "Packet size to send");
        p.H("ping A.B.C.D source", "Source IP address to use");
        p.H("ping A.B.C.D vrf", "Display per-VRF information");
        p.H("ping A.B.C.D df-bit", "Enable do not fragment bit in IP header");
        p.Add("traceroute {A.B.C.D:dst|WORD:host} [source {A.B.C.D:srcip|IFACE:srcif}] [vrf WORD:vrf]", NxExec.Trace);
        p.Add("traceroute {A.B.C.D:dst|WORD:host} [vrf WORD:vrf] [source {A.B.C.D:srcip|IFACE:srcif}]", NxExec.Trace, hidden: true);
        p.H("traceroute", "Traceroute to destination");
        p.H("traceroute A.B.C.D", "Enter IPv4 address");
        p.Add("ssh WORD:target [vrf WORD:vrf]", NxExec.Ssh);
        p.H("ssh", "SSH to another system");
        p.H("ssh WORD", "Enter hostname or user@hostname");
        p.Add("telnet {A.B.C.D:dst|WORD:host} [<1-65535>:port] [vrf WORD:vrf]", c =>
        {
            var dst = NxExec.Resolve(c);
            if (dst == null) return;
            c.W(c.Net.TelnetFrom(c.S, dst.Value, c.A.IntOpt("port") ?? 23));
        });
        p.Gate("telnet", "telnet");
        p.H("telnet", "Telnet to another system");

        p.Add("copy running-config startup-config", c => c.S.NxCopyRunStart(c));
        p.Add("copy startup-config running-config", c =>
        {
            if (c.Dev.StartupText == null) { c.Wl("No startup configuration found"); return; }
            var errs = c.Net.ApplyConfigText(c.Dev, c.Dev.StartupText, merge: true);
            c.W(errs);
            c.Wl("Copy complete.");
        });
        p.Add("copy running-config {bootflash:|tftp:|scp:} [LINE]", c => c.Wl("% Invalid destination (シミュレーターではファイル転送は扱いません)"));
        p.H("copy", "Copy from source to destination");
        p.H("copy running-config", "Copy running configuration to destination");
        p.H("copy running-config startup-config", "Copy from source to startup configuration");
        p.H("copy startup-config", "Copy startup configuration to destination");
        p.H("copy startup-config running-config", "Copy from source to running configuration");
        p.Add("write erase", c => c.S.Ask("Warning: This command will erase the startup-configuration.\nDo you wish to proceed anyway? (y/n)  [n] ", a =>
        {
            if (!a.Trim().StartsWith("y", StringComparison.OrdinalIgnoreCase)) return "";
            c.Dev.StartupText = null;
            c.Net.Explain(c.Dev, "CONFIG", $"{c.Dev.Hostname}: startup-config を消去しました");
            return "";
        }));
        p.H("write", "Write current configuration");
        p.H("write erase", "Destroys the startup configuration");
        p.Add("reload", c => c.S.NxReload(c));
        p.H("reload", "Reboot the entire box");
        p.Add("clear counters [interface IFACE:if]", c =>
        {
            foreach (var i in c.Dev.Live)
            {
                if (c.A.If("if") is IfRef r && i.Name != r.Canonical) continue;
                i.InPkts = i.OutPkts = i.InBytes = i.OutBytes = i.InBcast = i.OutBcast = i.InMcast = i.OutMcast = i.InErrors = i.Crc = 0;
                i.CountersCleared = c.Net.Now;
            }
        });
        p.Add("clear ip arp [vrf WORD]", c => { foreach (var k in c.Dev.St.Arp.Where(kv => !kv.Value.Static).Select(kv => kv.Key).ToList()) c.Dev.St.Arp.Remove(k); });
        p.Add("clear mac address-table dynamic [address H.H.H:mac] [interface IFACE:if] [vlan <1-4094>:vlan]", IosExec.ClearMac);
        p.Add("clear ip ospf neighbor *", c => { c.Net.ClearOspf(c.Dev, null); });
        p.Gate("clear ip ospf", "ospf");
        p.Add("clear ip bgp {*|A.B.C.D:peer} [soft] [in|out]", IosExec.ClearBgp);
        p.Gate("clear ip bgp", "bgp");
        p.Add("clear logging logfile", c => c.Dev.St.Log.Clear());
        p.H("clear", "Reset functions");
        p.H("clear counters", "Clear counters");
        p.H("clear ip", "Display IP information");
        p.H("clear ip arp", "Clear ARP information");
        p.H("clear mac", "MAC configuration");
        p.H("clear logging", "Clear logging information");
        p.Add("clock set TIME:t <1-31>:day WORD:month <2000-2037>:year", IosExec.ClockSet);
        p.H("clock", "Manage the system clock");
        p.Add("dir [bootflash:]", NxExec.Dir);
        p.H("dir", "List files in a directory");
        p.Add("run-script LINE", c => c.Wl("% run-script はシミュレーターでは使えません"), hidden: true);
    }

    // ============================ グローバル設定 ============================
    static void BuildNxGlobal()
    {
        var g = N("config");
        g.Cfg("hostname WORD:h", c => c.Cfg.Hostname = c.No ? "switch" : c.A.Str("h"), noPattern: "hostname");
        g.Cfg("switchname WORD:h", c => c.Cfg.Hostname = c.No ? "switch" : c.A.Str("h"), noPattern: "switchname");
        g.H("hostname", "Configure system's host name");
        g.H("switchname", "Configure system's host name");
        g.H("hostname WORD", "Enter the system's host name (Max Size 63)");

        // feature
        foreach (var (f, h) in NxFeatures)
        {
            var name = f;
            g.Cfg("feature " + name, c => NxFeature(c, name, !c.No));
            g.H("feature " + name, h);
        }
        g.H("feature", "Command to enable/disable features");

        // ユーザー
        g.Cfg("username WORD:u password [{0|5}:t] WORD:pw [role {network-admin|network-operator}:role]", NxUser, noPattern: "username WORD:u");
        g.Cfg("username WORD:u role {network-admin|network-operator}:role", NxUserRole);
        g.H("username", "Configure user information.");
        g.H("username WORD", "Enter the name of the user (Max Size 28)");
        g.H("username WORD password", "Password for the user");
        g.H("username WORD role", "Role which the user is to be assigned to");
        g.Cfg("password strength-check", c => c.Cfg.ExtraGlobal.RemoveAll(x => x == "no password strength-check"), noPattern: "password strength-check");
        G2(g, "no password strength-check", c => { if (!c.Cfg.ExtraGlobal.Contains("no password strength-check")) c.Cfg.ExtraGlobal.Add("no password strength-check"); });
        g.H("password", "Password for the user");
        g.H("password strength-check", "Enable password strength check");

        // ドメイン・DNS
        g.Cfg("ip domain-name WORD:d", c => c.Cfg.DomainName = c.No ? null : c.A.Str("d"), noPattern: "ip domain-name");
        g.Cfg("ip domain-lookup", c => c.Cfg.DomainLookup = !c.No);
        g.Cfg("ip name-server A.B.C.D:s [use-vrf WORD]", c => { if (c.No) c.Cfg.NameServers.Remove(c.A.Ip("s")); else if (!c.Cfg.NameServers.Contains(c.A.Ip("s"))) c.Cfg.NameServers.Add(c.A.Ip("s")); });
        g.H("ip", "Configure IP features");
        g.H("ip domain-name", "Configure a default domain name");
        g.H("ip domain-lookup", "Enable/disable DNS");
        g.H("ip name-server", "Configure the IP address for the name servers");

        // 静的経路
        g.Cfg("ip route A.B.C.D/nn:p {A.B.C.D:nh|IFACE:if [A.B.C.D:nh]|null0:null} [name WORD:nm] [tag <0-4294967295>:tag] [<1-255>:ad]", c => NxStatic(c, null));
        g.H("ip route", "Route information");
        g.H("ip route A.B.C.D/nn", "IP prefix and prefix length");

        // VLAN
        g.Cfg("vlan VLANS:v", c =>
        {
            var vs = c.A.Vlans("v");
            if (c.No)
            {
                foreach (var v in vs.Items())
                {
                    if (v == 1) { c.Wl("ERROR: Cannot delete default vlan 1"); continue; }
                    c.Cfg.Vlans.Remove(v);
                }
                return;
            }
            if (vs.Items().Any(v => v >= 3968 && v <= 4094)) { c.Wl("ERROR: Vlan(s) 3968-4094 are reserved and cannot be created"); c.ConfigChanged = false; return; }
            c.S.VlanCtx = vs.Items().ToList();
            foreach (var v in c.S.VlanCtx) if (!c.Cfg.Vlans.ContainsKey(v)) c.Cfg.Vlans[v] = new VlanCfg { Id = v };
            c.S.Mode = "vlan";
        }, noPattern: "vlan VLANS:v");
        g.H("vlan", "Vlan commands");
        g.H("vlan VLANS", "VLAN ID 1-4094 or range(s): 1-5, 10 or 2-5,7-19");
        var vl = N("vlan");
        vl.Cfg("name WORD:n", c => { foreach (var v in c.S.VlanCtx) c.Cfg.Vlans[v].Name = c.No ? null : c.A.Str("n"); }, noPattern: "name");
        vl.Cfg("shutdown", c => { foreach (var v in c.S.VlanCtx) c.Cfg.Vlans[v].Shutdown = !c.No; });
        vl.Cfg("state {active|suspend}", c => { foreach (var v in c.S.VlanCtx) c.Cfg.Vlans[v].Suspended = !c.No && c.A.Has("suspend"); }, noPattern: "state");
        vl.H("name", "Ascii name of the VLAN");
        vl.H("name WORD", "The ascii name for the VLAN (Max Size 32)");
        vl.H("shutdown", "Shutdown VLAN switching");
        vl.H("state", "Operational state of the VLAN");

        // スパニングツリー
        g.Cfg("spanning-tree mode {rapid-pvst|mst}", c => c.Cfg.StpMode = c.No ? "rapid-pvst" : c.A.Has("mst") ? "mst" : "rapid-pvst", noPattern: "spanning-tree mode");
        g.Cfg("spanning-tree vlan VLANS:v priority <0-61440>:p", c => StpPriority(c, c.A.Int("p")), noPattern: "spanning-tree vlan VLANS:v priority");
        g.Cfg("spanning-tree vlan VLANS:v root {primary|secondary}", StpRoot, noPattern: "spanning-tree vlan VLANS:v root");
        g.Cfg("spanning-tree port type edge bpduguard default", c => c.Cfg.StpBpduguardDefault = !c.No);
        g.Cfg("spanning-tree port type edge default", c => c.Cfg.StpPortfastDefault = !c.No);
        g.Cfg("spanning-tree pathcost method {long|short}", c => c.Cfg.StpPathcostLong = !c.No && c.A.Has("long"), noPattern: "spanning-tree pathcost method");
        g.H("spanning-tree", "Spanning Tree Subsystem");
        g.H("spanning-tree mode", "Spanning tree operating mode");
        g.H("spanning-tree vlan", "VLAN Switch Spanning Tree");
        g.H("spanning-tree vlan VLANS priority", "Set the bridge priority for the spanning tree");
        g.H("spanning-tree vlan VLANS priority <0-61440>", "Bridge priority in increments of 4096");
        g.H("spanning-tree port", "Spanning tree port options");

        // インターフェース
        g.Add("interface IFACE:if", NxEnterIface);
        g.Add("interface IFRANGE:r", NxEnterIfRange, hidden: true);
        g.Add("no interface IFACE:if", DeleteIface);
        g.Add("default interface IFACE:if", DefaultIface, hidden: true);
        g.H("interface", "Configure interfaces");
        g.Gate("interface vlan", "interface-vlan");

        // vPC
        g.Cfg("vpc domain <1-1000>:d", c =>
        {
            if (c.No) { c.Cfg.VpcDomain = null; return; }
            int id = c.A.Int("d");
            if (c.Cfg.VpcDomain != null && c.Cfg.VpcDomain.Id != id) { c.Wl($"ERROR: Cannot change vPC domain id. Please remove domain {c.Cfg.VpcDomain.Id} first"); c.ConfigChanged = false; return; }
            c.Cfg.VpcDomain ??= new VpcDomainCfg { Id = id };
            c.S.Mode = "vpc";
        }, noPattern: "vpc domain <1-1000>:d");
        g.Gate("vpc", "vpc");
        g.H("vpc", "Virtual Port Channel configuration");
        g.H("vpc domain", "Configure vPC domain");
        g.H("vpc domain <1-1000>", "Domain id");
        var vp = N("vpc");
        vp.Cfg("role priority <1-65535>:p", c => c.Cfg.VpcDomain.RolePriority = c.No ? null : c.A.Int("p"), noPattern: "role priority");
        vp.Cfg("peer-keepalive destination A.B.C.D:dst [source A.B.C.D:src] [vrf WORD:vrf]", c =>
        {
            var v = c.Cfg.VpcDomain;
            if (c.No) { v.KeepaliveDest = null; v.KeepaliveSrc = null; return; }
            v.KeepaliveDest = c.A.Ip("dst"); v.KeepaliveSrc = c.A.IpOpt("src"); v.KeepaliveVrf = c.A.Str("vrf") ?? "management";
            if (v.KeepaliveSrc == null) v.KeepaliveSrc = c.Dev.Live.FirstOrDefault(i => i.Kind == IfKind.Mgmt)?.PrimaryIp;
            c.Wl("Note:");
            c.Wl("--------:: Management VRF will be used as the default VRF ::--------");
        }, noPattern: "peer-keepalive");
        vp.Cfg("peer-switch", c => c.Cfg.VpcDomain.PeerSwitch = !c.No);
        vp.Cfg("peer-gateway", c => c.Cfg.VpcDomain.PeerGateway = !c.No);
        vp.Cfg("auto-recovery", c => c.Cfg.VpcDomain.AutoRecovery = !c.No);
        vp.Cfg("ip arp synchronize", c => c.Cfg.VpcDomain.IpArpSynchronize = !c.No);
        vp.Cfg("delay restore <1-3600>:t", c => c.Cfg.VpcDomain.DelayRestore = c.No ? null : c.A.Int("t"), noPattern: "delay restore");
        vp.Cfg("system-priority <1-65535>:p", c => c.Cfg.VpcDomain.SystemPriority = c.No ? null : c.A.Int("p"), noPattern: "system-priority");
        vp.H("role", "Configure VPC role");
        vp.H("role priority", "Configure VPC role priority");
        vp.H("role priority <1-65535>", "Specify priority value");
        vp.H("peer-keepalive", "Configure keepalive messages for vPC peer");
        vp.H("peer-keepalive destination", "Destination IP address of vPC peer");
        vp.H("peer-switch", "Enable peer switch on vPC pair switches");
        vp.H("peer-gateway", "Enable L3 forwarding for packets destined to peer's gateway mac-address.");
        vp.H("auto-recovery", "Enable auto recovery if peer is presumed non-operational");
        vp.H("ip", "Configure IP features");
        vp.H("delay", "Configure delay timers");
        vp.H("system-priority", "Configure system priority");

        // VRF(管理 VRF の静的経路)
        g.Cfg("vrf context WORD:v", c =>
        {
            var n = c.A.Str("v");
            if (c.No) { if (n is "management" or "default") { c.Wl("ERROR: Cannot delete reserved VRF"); c.ConfigChanged = false; return; } c.Cfg.Vrfs.Remove(n); return; }
            if (!c.Cfg.Vrfs.TryGetValue(n, out var v)) c.Cfg.Vrfs[n] = v = new VrfCfg { Name = n };
            c.S.VrfCtx = v;
            c.S.Mode = "vrf";
        }, noPattern: "vrf context WORD:v");
        g.H("vrf", "Configure VRF parameters");
        g.H("vrf context", "Create VRF and enter VRF mode");
        N("vrf").Cfg("ip route A.B.C.D/nn:p {A.B.C.D:nh|IFACE:if [A.B.C.D:nh]} [name WORD:nm] [tag <0-4294967295>:tag] [<1-255>:ad]", c => NxStatic(c, c.S.VrfCtx.Name));
        N("vrf").H("ip", "Configure IP features");
        N("vrf").H("ip route", "Route information");
        N("vrf").Cfg("description LINE:d", c => c.S.VrfCtx.Description = c.No ? null : c.A.Str("d"), noPattern: "description");

        // DHCP リレー(feature dhcp)
        g.Cfg("service dhcp", c => c.Cfg.DhcpService = !c.No);
        g.Cfg("ip dhcp relay", c => c.Cfg.DhcpRelayInfoTrustAll = !c.No);
        g.Gate("service dhcp", "dhcp");
        g.Gate("ip dhcp", "dhcp");
        g.H("service", "Configure service");
        g.H("service dhcp", "Enable/Disable DHCP relay agent");
        g.H("ip dhcp", "Configure DHCP");
        g.H("ip dhcp relay", "Enable DHCP relay agent");

        // CDP / NTP / ロギング / その他
        g.Cfg("cdp enable", c => c.Cfg.CdpRun = !c.No);
        g.H("cdp", "Configure CDP parameters");
        g.H("cdp enable", "Enable CDP globally");
        g.Cfg("ntp server A.B.C.D:s [prefer] [use-vrf WORD:vrf]", c =>
        {
            c.Cfg.NtpServers.RemoveAll(x => x.Ip == c.A.Ip("s"));
            if (!c.No) c.Cfg.NtpServers.Add((c.A.Ip("s"), c.A.Has("prefer"), c.A.Str("vrf")));
        }, noPattern: "ntp server A.B.C.D:s");
        g.H("ntp", "NTP Configuration");
        g.H("ntp server", "NTP server configuration");
        g.Cfg("logging server A.B.C.D:s [<0-7>] [use-vrf WORD]", c => { c.Cfg.LoggingHosts.Remove(c.A.Ip("s")); if (!c.No) c.Cfg.LoggingHosts.Add(c.A.Ip("s")); }, noPattern: "logging server A.B.C.D:s");
        g.Cfg("logging console [<0-7>:lvl]", c => { c.Cfg.LoggingConsoleOff = c.No; c.Cfg.LoggingConsoleLevel = c.No ? null : c.A.Str("lvl"); }, noPattern: "logging console");
        g.H("logging", "Modify message logging facilities");
        g.H("logging server", "Enable forwarding to Remote Syslog Server");
        g.Cfg("clock timezone WORD:tz <-23-23>:h <0-59>:m", c => { c.Cfg.TzName = c.No ? null : c.A.Str("tz"); c.Cfg.TzHours = c.No ? 0 : c.A.Int("h"); c.Cfg.TzMins = c.No ? 0 : c.A.Int("m"); }, noPattern: "clock timezone");
        g.H("clock", "Configure time-of-day clock");
        g.H("clock timezone", "Configure time zone");
        g.Cfg("banner motd LINE:b", c => c.Cfg.BannerMotd = c.No ? null : NxBanner(c.A.Str("b")), noPattern: "banner motd");
        g.H("banner", "Configure banner message");
        g.H("banner motd", "Set message of the day banner");
        g.Cfg("copp profile {strict|moderate|lenient|dense}", c => SetExtra(c, c.No ? null : "copp profile " + c.A.Keywords.Last(), "copp profile"), noPattern: "copp profile");
        g.Cfg("system default switchport [shutdown]", c => SetExtra(c, c.No ? null : "system default switchport" + (c.A.Has("shutdown") ? " shutdown" : ""), "system default switchport"));
        g.Cfg("ssh key rsa <1024-4096>:bits [force]", c => c.Cfg.RsaModulus = c.No ? 1024 : c.A.Int("bits"), noPattern: "ssh key rsa");
        g.Cfg("port-channel load-balance src-dst {ip|mac|l4port|ip-l4port}", c => c.Cfg.PortChannelLoadBalance = c.No ? null : "src-dst " + c.A.Keywords.Last(), noPattern: "port-channel load-balance");
        g.Cfg("lacp system-priority <1-65535>:p", c => c.Cfg.LacpSystemPriority = c.No ? null : c.A.Int("p"), noPattern: "lacp system-priority");
        g.Gate("lacp", "lacp");

        // ACL / プレフィックス・リスト / ルート・マップ
        g.Cfg("ip access-list WORD:name", c =>
        {
            var n = c.A.Str("name");
            if (c.No) { c.Cfg.Acls.Remove(n); return; }
            if (!c.Cfg.Acls.TryGetValue(n, out var acl)) c.Cfg.Acls[n] = acl = new Acl { Name = n, Extended = true };
            c.S.AclCtx = acl;
            c.S.Mode = "acl";
        }, noPattern: "ip access-list WORD:name");
        g.H("ip access-list", "Configure an access list");
        var acl = N("acl");
        acl.Add("[<1-4294967295>:seq] {permit|deny} LINE:rest", NxAce);
        acl.Add("[<1-4294967295>:seq] remark LINE:rem", c =>
        {
            var a = c.S.AclCtx;
            int seq = c.A.IntOpt("seq") ?? a.NextSeq;
            a.Entries.RemoveAll(e => e.Seq == seq);
            a.Entries.Add(new Ace { Seq = seq, Action = "remark", Remark = c.A.Str("rem") });
            a.Entries.Sort((x, y) => x.Seq.CompareTo(y.Seq));
        });
        acl.Add("no <1-4294967295>:seq", c => c.S.AclCtx.Entries.RemoveAll(e => e.Seq == c.A.Int("seq")));
        acl.Cfg("statistics per-entry", c => c.S.AclCtx.NxStats = !c.No);
        acl.H("permit", "Specify packets to forward");
        acl.H("deny", "Specify packets to reject");
        acl.H("remark", "Access list entry comment");
        acl.H("statistics", "Enable per-entry statistics for the ACL");
        acl.H("<1-4294967295>", "Sequence number");

        g.Cfg("ip prefix-list WORD:name [seq <1-4294967294>:seq] {permit|deny} A.B.C.D/nn:p [ge <1-32>:ge] [le <1-32>:le]", PrefixListCmd, noPattern: "ip prefix-list WORD:name [seq <1-4294967294>:seq] [{permit|deny} A.B.C.D/nn:p]");
        g.H("ip prefix-list", "Build a prefix list");
        g.Cfg("route-map WORD:name [{permit|deny}] [<0-65535>:seq]", c =>
        {
            var n = c.A.Str("name");
            int seq = c.A.IntOpt("seq") ?? 10;
            if (c.No) { if (c.A.HasArg("seq")) { if (c.Cfg.RouteMaps.TryGetValue(n, out var r0)) r0.Entries.Remove(seq); } else c.Cfg.RouteMaps.Remove(n); return; }
            if (!c.Cfg.RouteMaps.TryGetValue(n, out var rm)) c.Cfg.RouteMaps[n] = rm = new RouteMap { Name = n };
            if (!rm.Entries.TryGetValue(seq, out var e)) rm.Entries[seq] = e = new RouteMapEntry { Seq = seq };
            e.Permit = !c.A.Has("deny");
            c.S.RmCtx = e;
            c.S.Mode = "route-map";
        }, noPattern: "route-map WORD:name [{permit|deny}] [<0-65535>:seq]");
        g.H("route-map", "Create route-map or enter route-map command mode");
        var rmg = N("route-map");
        rmg.Cfg("match ip address prefix-list WORD:pl", c => ListToggle(c, c.S.RmCtx.MatchPrefixLists, c.No && !c.A.HasArg("pl") ? null : c.A.Str("pl")), noPattern: "match ip address prefix-list [WORD:pl]");
        rmg.Cfg("match interface IFACE:if", c => ListToggle(c, c.S.RmCtx.MatchInterfaces, c.A.If("if").Canonical));
        rmg.Cfg("match tag <0-4294967295>:t", c => c.S.RmCtx.MatchTag = c.No ? null : c.A.Int("t"), noPattern: "match tag");
        rmg.Cfg("set metric <0-4294967295>:m", c => c.S.RmCtx.SetMetric = c.No ? null : c.A.Long("m"), noPattern: "set metric");
        rmg.Cfg("set metric-type {type-1|type-2}", c => c.S.RmCtx.SetMetricType = c.No ? null : c.A.Keywords.Last(), noPattern: "set metric-type");
        rmg.Cfg("set tag <0-4294967295>:t", c => c.S.RmCtx.SetTag = c.No ? null : c.A.Int("t"), noPattern: "set tag");
        rmg.Cfg("set local-preference <0-4294967295>:lp", c => c.S.RmCtx.SetLocalPref = c.No ? null : c.A.Long("lp"), noPattern: "set local-preference");
        rmg.Cfg("description LINE:d", c => c.S.RmCtx.Description = c.No ? null : c.A.Str("d"), noPattern: "description");
        rmg.H("match", "Match values from routing table");
        rmg.H("set", "Set values in destination routing protocol");

        // 表示されるが模擬しない行(startup-config の読み込みで受け付ける)
        g.Add("vdc WORD id <1-8>", c => c.ConfigChanged = false, hidden: true);
        g.Add("limit-resource LINE", c => c.ConfigChanged = false, hidden: true);
        g.Add("rmon LINE", c => c.ConfigChanged = false, hidden: true);
        g.Add("icam LINE", c => c.ConfigChanged = false, hidden: true);
        g.Add("boot nxos LINE", c => c.ConfigChanged = false, hidden: true);
        g.Add("snmp-server LINE", c => c.ConfigChanged = false, hidden: true);

        // line
        g.Add("line vty", c => { c.S.LineCtx = c.Cfg.Lines.Where(l => l.Kind == "vty").ToList(); c.S.Mode = "line"; c.ConfigChanged = false; });
        g.Add("line console", c => { c.S.LineCtx = c.Cfg.Lines.Where(l => l.Kind == "con").ToList(); c.S.Mode = "console"; c.ConfigChanged = false; });
        g.H("line", "Configure a terminal line");
        g.H("line vty", "Virtual terminal line");
        g.H("line console", "Primary terminal line");
        foreach (var m in new[] { "line", "console" })
        {
            var l = N(m);
            l.Cfg("exec-timeout <0-525600>:min", c => { foreach (var x in c.S.LineCtx) { x.ExecTimeoutMin = c.No ? 30 : c.A.Int("min"); x.ExecTimeoutSet = !c.No; } }, noPattern: "exec-timeout");
            l.H("exec-timeout", "Configure exec timeout");
            l.H("exec-timeout <0-525600>", "Timeout in minutes (0 - disable timeout)");
        }
        N("line").Cfg("access-class WORD:acl in", c => { foreach (var x in c.S.LineCtx) x.AccessClassIn = c.No ? null : c.A.Str("acl"); }, noPattern: "access-class [WORD:acl] in");
        N("line").Cfg("session-limit <1-64>:n", c => SetExtra(c, c.No ? null : "line-vty-session-limit " + c.A.Int("n"), "line-vty-session-limit"), noPattern: "session-limit");
    }

    /// <summary>設定モードで no 付きの 1 行だけのコマンドを登録する(no 形しかないもの)。</summary>
    static void G2(Grammar g, string pattern, Action<CmdCtx> run) => g.Add(pattern, run);

    static string NxBanner(string s)
    {
        if (s.Length >= 2 && s[0] == s[^1] && !char.IsLetterOrDigit(s[0])) return s[1..^1];
        return s;
    }

    static void NxFeature(CmdCtx c, string f, bool on)
    {
        var cfg = c.Cfg;
        if (on) { cfg.Features.Add(f); c.Net.Touch(); return; }
        if (!cfg.Features.Remove(f)) { c.ConfigChanged = false; return; }
        // feature を無効にすると、その機能の設定はすべて消える(NX-OS の動作)
        switch (f)
        {
            case "ospf":
                cfg.Ospf.Clear();
                foreach (var i in c.Dev.Ifaces) { i.Cfg.OspfPid = null; i.Cfg.OspfArea = null; i.Cfg.OspfNetType = null; i.Cfg.OspfCost = null; i.Cfg.NxOspfPassive = null; i.Cfg.OspfHello = null; i.Cfg.OspfDead = null; }
                break;
            case "bgp": cfg.Bgp = null; break;
            case "hsrp": foreach (var i in c.Dev.Ifaces) { i.Cfg.Hsrp.Clear(); i.Cfg.HsrpVersion = 1; } break;
            case "vpc":
                cfg.VpcDomain = null;
                foreach (var i in c.Dev.Ifaces) { i.Cfg.Vpc = null; i.Cfg.VpcPeerLink = false; }
                break;
            case "interface-vlan": foreach (var i in c.Dev.Ifaces.Where(x => x.Kind == IfKind.Svi)) i.Exists = false; break;
            case "dhcp": foreach (var i in c.Dev.Ifaces) i.Cfg.Helpers.Clear(); cfg.DhcpService = true; cfg.DhcpRelayInfoTrustAll = false; break;
            case "lacp":
                foreach (var i in c.Dev.Ifaces.Where(x => x.Cfg.ChannelMode is ChMode.Active or ChMode.Passive)) { i.Cfg.ChannelGroup = null; i.Cfg.ChannelMode = ChMode.None; }
                break;
        }
        c.Net.Touch();
    }

    static void NxUser(CmdCtx c)
    {
        var name = c.A.Str("u");
        if (c.No)
        {
            if (name == "admin") { c.Wl("ERROR: Deletion of admin user is not allowed"); c.ConfigChanged = false; return; }
            c.Cfg.Users.Remove(name);
            return;
        }
        var pw = c.A.Str("pw");
        string hash;
        if (c.A.Str("t") == "5") hash = pw;
        else
        {
            if (!c.Cfg.ExtraGlobal.Contains("no password strength-check") && !StrongNx(pw, name))
            {
                c.Wl("password is weak");
                c.Wl("Password should contain characters from at least three of the following classes: lower case letters, upper case letters, digits and special characters.");
                c.ConfigChanged = false;
                return;
            }
            const string itoa = "./0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz";
            var salt = new string(Enumerable.Range(0, 6).Select(_ => itoa[Random.Shared.Next(64)]).ToArray());
            hash = CiscoPassword.Sha256Crypt(pw, salt);
        }
        if (!c.Cfg.Users.TryGetValue(name, out var u)) c.Cfg.Users[name] = u = new UserCfg { Name = name, NxRole = "network-operator", Privilege = 1 };
        u.SecretType = "5"; u.Hash = hash; u.IsSecret = false;
        if (c.A.Str("role") is string r) { u.NxRole = r; u.Privilege = r == "network-admin" ? 15 : 1; }
    }

    static bool StrongNx(string pw, string user)
    {
        if (pw.Length < 8 || pw.Contains(user, StringComparison.OrdinalIgnoreCase)) return false;
        int classes = (pw.Any(char.IsLower) ? 1 : 0) + (pw.Any(char.IsUpper) ? 1 : 0) + (pw.Any(char.IsDigit) ? 1 : 0) + (pw.Any(ch => !char.IsLetterOrDigit(ch)) ? 1 : 0);
        return classes >= 3;
    }

    static void NxUserRole(CmdCtx c)
    {
        if (!c.Cfg.Users.TryGetValue(c.A.Str("u"), out var u)) { c.Wl("ERROR: user does not exist"); c.ConfigChanged = false; return; }
        if (c.No) { u.NxRole = "network-operator"; u.Privilege = 1; return; }
        u.NxRole = c.A.Str("role"); u.Privilege = u.NxRole == "network-admin" ? 15 : 1;
    }

    static void NxStatic(CmdCtx c, string vrf)
    {
        var p = c.A.Pfx("p");
        var raw = c.A.Find("p")?.Raw ?? "";
        var r = new StaticRoute { P = new Pfx(p.Net, p.Len), Vrf = vrf, Nh = c.A.IpOpt("nh"), Ad = c.A.IntOpt("ad") ?? 1, Tag = c.A.HasArg("tag") ? (int)c.A.Long("tag") : null, Name = c.A.Str("nm") };
        if (c.A.If("if") is IfRef ir) r.Iface = ir.Canonical;
        if (c.A.Has("null0")) r.Iface = "Null0";
        if (Pfx.TryParse(raw, out var given) && given.Net != p.Net) { }
        c.Cfg.StaticRoutes.RemoveAll(x => x.Key == r.Key);
        if (!c.No) c.Cfg.StaticRoutes.Add(r);
    }

    // ---------- NX-OS の ACL(permit/deny の後ろは手で解釈する)----------
    static void NxAce(CmdCtx c)
    {
        var a = c.S.AclCtx;
        var toks = c.A.Str("rest").Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        int k = 0;
        string Next() => k < toks.Count ? toks[k++] : null;
        var e = new Ace { Seq = c.A.IntOpt("seq") ?? a.NextSeq, Action = c.A.Has("permit") ? "permit" : "deny" };
        var proto = Next();
        if (proto == null) { c.Wl("% Incomplete command"); return; }
        e.Proto = proto.ToLowerInvariant();
        if (e.Proto is not ("ip" or "tcp" or "udp" or "icmp" or "ospf" or "gre" or "esp" or "pim" or "igmp" or "ahp" or "eigrp") && !int.TryParse(e.Proto, out _)) { c.Wl("% Invalid command at '^' marker."); c.ConfigChanged = false; return; }
        bool Addr(out WildAddr w)
        {
            w = WildAddr.Any;
            var t = Next();
            if (t == null) return false;
            if (t == "any") return true;
            if (t == "host") { var h = Next(); if (h == null || !Ip.TryParse(h, out var hi)) return false; w = new WildAddr(hi, Ip.Zero); return true; }
            if (t.Contains('/') && Pfx.TryParse(t, out var pf)) { w = new WildAddr(pf.Net, new Ip(~pf.Mask.V)); return true; }
            if (Ip.TryParse(t, out var ip))
            {
                var wl = Next();
                if (wl == null || !Ip.TryParse(wl, out var wi)) return false;
                w = new WildAddr(ip, wi);
                return true;
            }
            return false;
        }
        PortOp Port()
        {
            if (k >= toks.Count || toks[k] is not ("eq" or "neq" or "lt" or "gt" or "range")) return null;
            var op = toks[k++];
            int P(string s) => int.TryParse(s, out var n) ? n : (e.Proto == "udp" ? AclSyntax.UdpPorts : AclSyntax.TcpPorts).TryGetValue(s, out var pn) ? pn : -1;
            var po = new PortOp { Op = op, P1 = P(Next() ?? "") };
            if (op == "range") po.P2 = P(Next() ?? "");
            return po;
        }
        if (!Addr(out var src)) { c.Wl("% Invalid command at '^' marker."); c.ConfigChanged = false; return; }
        e.Src = src;
        e.SrcPort = Port();
        if (!Addr(out var dst)) { c.Wl("% Incomplete command at '^' marker."); c.ConfigChanged = false; return; }
        e.Dst = dst;
        e.DstPort = Port();
        while (k < toks.Count)
        {
            var t = toks[k++];
            if (t == "log") e.Log = true;
            else if (t == "established") e.Established = true;
            else if (e.Proto == "icmp" && e.IcmpName == null) e.IcmpName = t;
        }
        a.Entries.RemoveAll(x => x.Seq == e.Seq);
        a.Entries.Add(e);
        a.Entries.Sort((x, y) => x.Seq.CompareTo(y.Seq));
    }

    // ============================ インターフェース ============================
    static void NxEnterIface(CmdCtx c)
    {
        var r = c.A.If("if");
        var i = r.Existing;
        if (i == null)
        {
            if (!r.Type.Creatable) { c.Wl("% Invalid interface"); return; }
            i = c.Dev.GetOrCreate(r.Type, r.Num);
            if (r.Type.Kind == IfKind.PortChannel) i.Cfg.Switchport = null;
            c.Net.Touch();
        }
        c.S.Ifs = new List<Iface> { i };
        c.S.Mode = "if";
        c.ConfigChanged = r.Existing == null;
    }

    static void NxEnterIfRange(CmdCtx c)
    {
        var text = c.A.Str("r");
        var list = new List<Iface>();
        foreach (var part in text.Split(','))
        {
            var p = part.Trim();
            var m = Regex.Match(p, @"^([A-Za-z\-]+)\s*((?:\d+/)*)(\d+)\s*(?:-\s*(\d+))?$");
            if (!m.Success) { c.Wl("% Invalid range"); c.ConfigChanged = false; return; }
            var types = c.S.UsableTypes().Where(t => t.Full.StartsWith(m.Groups[1].Value, StringComparison.OrdinalIgnoreCase)).ToList();
            if (types.Count != 1) { c.Wl("% Invalid interface type"); c.ConfigChanged = false; return; }
            int from = int.Parse(m.Groups[3].Value), to = m.Groups[4].Success ? int.Parse(m.Groups[4].Value) : from;
            for (int n = from; n <= to; n++)
            {
                var r = c.S.ResolveIface(types[0], m.Groups[2].Value + n);
                if (r == null) { c.Wl("% Invalid interface range"); c.ConfigChanged = false; return; }
                list.Add(r.Existing ?? (types[0].Creatable ? c.Dev.GetOrCreate(types[0], r.Num) : null));
            }
        }
        if (list.Count == 0 || list.Any(x => x == null)) { c.Wl("% Invalid interface range"); c.ConfigChanged = false; return; }
        c.S.Ifs = list;
        c.S.IfRangeText = text;
        c.S.Mode = list.Count == 1 ? "if" : "if-range";
        c.ConfigChanged = false;
    }

    static void BuildNxIface()
    {
        void Cf(string pattern, Action<CmdCtx> run, string noPattern = null) { foreach (var m in NxIfModes) N(m).Cfg(pattern, run, noPattern); }
        void Hh(string path, string help) { foreach (var m in NxIfModes) N(m).H(path, help); }
        void Gt(string path, string f) { foreach (var m in NxIfModes) N(m).Gate(path, f); }

        Cf("description LINE:d", c => ForIfs(c, i => i.Cfg.Description = c.No ? null : c.A.Str("d")), noPattern: "description");
        Hh("description", "Enter description of maximum 254 characters");
        Cf("shutdown", c => ForIfsAndMembers(c, i => { i.Cfg.Shutdown = !c.No; if (c.No) i.ErrDisabled = null; }));
        Hh("shutdown", "Enable/disable an interface");
        Cf("switchport", c => ForIfs(c, i =>
        {
            if (i.Kind is not (IfKind.Physical or IfKind.PortChannel)) { c.Wl("ERROR: Command not supported on this interface"); return; }
            if (c.No)
            {
                if (!i.IsSwitchport) return;
                var keep = i.Cfg;
                i.Cfg = new IfCfg { Switchport = false, Description = keep.Description, Shutdown = keep.Shutdown, ChannelGroup = keep.ChannelGroup, ChannelMode = keep.ChannelMode, Mtu = keep.Mtu, CdpEnable = keep.CdpEnable };
            }
            else if (!i.IsSwitchport) { var keep = i.Cfg; i.Cfg = new IfCfg { Switchport = null, Description = keep.Description, Shutdown = keep.Shutdown, ChannelGroup = keep.ChannelGroup, ChannelMode = keep.ChannelMode, Mtu = keep.Mtu }; }
        }));
        Hh("switchport", "Configure switchport parameters");
        Cf("switchport mode {access|trunk}", c => ForIfsAndMembers(c, i =>
        {
            if (!NxL2(c, i)) return;
            i.Cfg.Mode = c.No || c.A.Has("access") ? SwMode.Access : SwMode.Trunk;
            i.Cfg.ModeSet = !c.No;
        }), noPattern: "switchport mode");
        Hh("switchport mode", "Enter the port mode");
        Hh("switchport mode access", "Port mode access");
        Hh("switchport mode trunk", "Port mode trunk");
        Cf("switchport access vlan <1-4094>:v", c => ForIfsAndMembers(c, i =>
        {
            if (!NxL2(c, i)) return;
            var v = c.No ? 1 : c.A.Int("v");
            if (!c.No && !c.Cfg.Vlans.ContainsKey(v) && i == c.S.Ifs[0]) c.Wl($"Warning: The specified VLAN does not exist. Please create VLAN first.");
            i.Cfg.AccessVlan = v;
        }), noPattern: "switchport access vlan");
        Hh("switchport access", "Set access mode characteristics of the interface");
        Hh("switchport access vlan", "Set VLAN when interface is in access mode");
        Hh("switchport access vlan <1-4094>", "VLAN ID of the VLAN when this port is in access mode");
        Cf("switchport trunk native vlan <1-4094>:v", c => ForIfsAndMembers(c, i => { if (NxL2(c, i)) i.Cfg.NativeVlan = c.No ? 1 : c.A.Int("v"); }), noPattern: "switchport trunk native vlan");
        Cf("switchport trunk allowed vlan {VLANS:v|all|none|add VLANS:add|remove VLANS:rem|except VLANS:exc}", c => ForIfsAndMembers(c, i =>
        {
            if (!NxL2(c, i)) return;
            if (c.No || c.A.Has("all")) { i.Cfg.Allowed = VlanSet.All(); return; }
            if (c.A.Has("none")) { i.Cfg.Allowed = VlanSet.None(); return; }
            if (c.A.Vlans("add") is VlanSet a) { i.Cfg.Allowed.AddAll(a); return; }
            if (c.A.Vlans("rem") is VlanSet r) { i.Cfg.Allowed.RemoveAll(r); return; }
            if (c.A.Vlans("exc") is VlanSet e) { var s = VlanSet.All(); s.RemoveAll(e); i.Cfg.Allowed = s; return; }
            i.Cfg.Allowed = c.A.Vlans("v").Clone();
        }), noPattern: "switchport trunk allowed vlan");
        Hh("switchport trunk", "Configure trunking parameters on an interface");
        Hh("switchport trunk allowed", "Configure allowed VLANs when interface is trunking");
        Hh("switchport trunk allowed vlan", "Configure allowed VLANs when interface is trunking");
        Hh("switchport trunk native", "Configure native VLAN for trunk mode");
        Hh("switchport trunk native vlan", "Configure native VLAN for trunk mode");

        // EtherChannel / vPC
        Cf("channel-group <1-4096>:n [force] [mode {active|passive|on}]", c => ForIfs(c, i =>
        {
            if (i.Kind != IfKind.Physical) { c.Wl("ERROR: Command not supported on this interface"); return; }
            if (c.No) { i.Cfg.ChannelGroup = null; i.Cfg.ChannelMode = ChMode.None; c.Net.Touch(); return; }
            int n = c.A.Int("n");
            var mode = c.A.Has("active") ? ChMode.Active : c.A.Has("passive") ? ChMode.Passive : ChMode.On;
            var other = c.Dev.Live.FirstOrDefault(x => x != i && x.Cfg.ChannelGroup == n);
            if (other != null && (other.Cfg.ChannelMode == ChMode.On) != (mode == ChMode.On))
            {
                c.Wl($"{i.Name}: ERROR: Cannot add port to port-channel: channel-group mode is different from other members of this channel"); return;
            }
            var po = c.Dev.Find("port-channel" + n);
            if (po == null)
            {
                po = c.Dev.GetOrCreate(IfTypes.NxPo, n.ToString());
                // 最初のメンバーの設定を引き継いで作られる
                po.Cfg.Switchport = i.IsSwitchport ? null : false;
                po.Cfg.Mode = i.Cfg.Mode; po.Cfg.AccessVlan = i.Cfg.AccessVlan; po.Cfg.NativeVlan = i.Cfg.NativeVlan; po.Cfg.Allowed = i.Cfg.Allowed.Clone(); po.Cfg.Mtu = i.Cfg.Mtu;
                po.Cfg.Shutdown = false;
            }
            else if (Network.Incompatible(i, po) is string why && !c.A.Has("force"))
            {
                c.Wl($"command failed: port not compatible [{why}]");
                return;
            }
            i.Cfg.ChannelGroup = n;
            i.Cfg.ChannelMode = mode;
        }), noPattern: "channel-group");
        Hh("channel-group", "Configure port channel parameters");
        Hh("channel-group <1-4096>", "Channel group number");
        Hh("channel-group <1-4096> mode", "Port channel mode");
        Hh("channel-group <1-4096> mode active", "Set channeling mode to ACTIVE");
        Hh("channel-group <1-4096> mode passive", "Set channeling mode to PASSIVE");
        Hh("channel-group <1-4096> mode on", "Set channeling mode to ON");
        Hh("channel-group <1-4096> force", "Forcefully add a port");
        Gt("channel-group <1-4096> mode active", "lacp");
        Gt("channel-group <1-4096> mode passive", "lacp");
        Gt("channel-group <1-4096> force mode active", "lacp");
        Gt("channel-group <1-4096> force mode passive", "lacp");
        Cf("lacp rate fast", c => ForIfs(c, i => i.Cfg.LacpRateFast = !c.No));
        Gt("lacp", "lacp");
        Cf("lacp suspend-individual", c => ForIfs(c, i => i.Cfg.NxLacpSuspendIndividual = !c.No));
        Cf("vpc <1-4096>:n", c => ForIfs(c, i =>
        {
            if (i.Kind != IfKind.PortChannel) { c.Wl("ERROR: Command not supported on this interface"); return; }
            if (!c.No && c.Cfg.VpcDomain == null) { c.Wl("ERROR: vPC domain is not configured"); c.ConfigChanged = false; return; }
            if (!c.No && i.Cfg.VpcPeerLink) { c.Wl("ERROR: Operation failed: [Interface is already configured as peer-link]"); return; }
            i.Cfg.Vpc = c.No ? null : c.A.Int("n");
        }), noPattern: "vpc");
        Cf("vpc peer-link", c => ForIfs(c, i =>
        {
            if (i.Kind != IfKind.PortChannel) { c.Wl("ERROR: Command not supported on this interface"); return; }
            if (!c.No && c.Cfg.VpcDomain == null) { c.Wl("ERROR: vPC domain is not configured"); c.ConfigChanged = false; return; }
            i.Cfg.VpcPeerLink = !c.No;
            if (!c.No)
            {
                i.Cfg.NxPortType = "network";
                c.Wl("Please note that spanning tree port type is changed to \"network\" port type on vPC peer-link.");
                c.Wl("This will enable spanning tree Bridge Assurance on vPC peer-link provided the STP Bridge Assurance");
                c.Wl("(which is enabled by default) is not disabled.");
            }
        }));
        Gt("vpc", "vpc");
        Hh("vpc", "Virtual Port Channel configuration");
        Hh("vpc <1-4096>", "vPC number");
        Hh("vpc peer-link", "Configure peer link for vPC");

        // スパニングツリー(ポート)
        Cf("spanning-tree port type {edge [trunk]|network|normal}", c => ForIfs(c, i =>
        {
            if (c.No || c.A.Has("normal")) { i.Cfg.NxPortType = c.No ? null : "normal"; return; }
            i.Cfg.NxPortType = c.A.Has("network") ? "network" : c.A.Has("trunk") ? "edge trunk" : "edge";
            if (i.Cfg.NxPortType == "edge" && i == c.S.Ifs[0])
            {
                c.Wl("Warning: Edge port type (portfast) should only be enabled on ports connected to a single");
                c.Wl("host. Connecting hubs, concentrators, switches, bridges, etc...  to this");
                c.Wl("interface  when edge port type (portfast) is enabled, can cause temporary bridging loops.");
                c.Wl("Use with CAUTION");
            }
        }), noPattern: "spanning-tree port type");
        Cf("spanning-tree bpduguard {enable|disable}", c => ForIfs(c, i => i.Cfg.BpduGuard = c.No ? null : c.A.Has("enable") ? "enable" : "disable"), noPattern: "spanning-tree bpduguard");
        Cf("spanning-tree guard {root|loop|none}", c => ForIfs(c, i => i.Cfg.StpGuard = c.No ? null : c.A.Keywords.Last()), noPattern: "spanning-tree guard");
        Cf("spanning-tree cost <1-200000000>:cost", c => ForIfs(c, i => i.Cfg.StpCost = c.No ? null : c.A.Int("cost")), noPattern: "spanning-tree cost");
        Cf("spanning-tree port-priority <0-224>:p", c => ForIfs(c, i => i.Cfg.StpPortPriority = c.No ? null : c.A.Int("p")), noPattern: "spanning-tree port-priority");
        Hh("spanning-tree", "Spanning Tree Subsystem");
        Hh("spanning-tree port", "Spanning tree port options");
        Hh("spanning-tree port type", "Spanning tree port type");
        Hh("spanning-tree port type edge", "Consider the interface as edge port (enable portfast)");
        Hh("spanning-tree port type network", "Consider the interface as inter-switch link");
        Hh("spanning-tree bpduguard", "Don't accept BPDUs on this interface");

        // L3
        Cf("ip address {A.B.C.D/nn:pfx|A.B.C.D:ip A.B.C.D:mask} [secondary]", NxSetIp, noPattern: "ip address [{A.B.C.D/nn:pfx|A.B.C.D:ip A.B.C.D:mask}] [secondary]");
        Hh("ip", "Configure IP features");
        Hh("ip address", "Configure the IP address for the interface");
        Hh("ip address A.B.C.D/nn", "IP prefix and network mask length in format x.x.x.x/m");
        Hh("ip address A.B.C.D", "IP address");
        Cf("vrf member WORD:v", c => ForIfs(c, i =>
        {
            if (!c.No && !c.Cfg.Vrfs.ContainsKey(c.A.Str("v"))) { c.Wl($"% VRF {c.A.Str("v")} not found"); return; }
            i.Cfg.Vrf = c.No ? null : c.A.Str("v");
            i.Cfg.IpAddr = null; i.Cfg.IpMask = null;
            if (i == c.S.Ifs[0]) c.Wl($"Warning: Deleted all L3 config on interface {i.Name}");
        }), noPattern: "vrf member");
        Hh("vrf", "Configure VRF parameters");
        Hh("vrf member", "Set VRF membership");
        Cf("mtu <576-9216>:m", c => ForIfs(c, i => i.Cfg.Mtu = c.No ? null : c.A.Int("m")), noPattern: "mtu");
        Hh("mtu", "Configure mtu for the port");
        Cf("speed {100|1000|10000|25000|100000|auto}", c => ForIfs(c, i => i.Cfg.Speed = c.No ? null : c.A.Keywords.Last()), noPattern: "speed");
        Cf("duplex {full|half|auto}", c => ForIfs(c, i => i.Cfg.Duplex = c.No ? null : c.A.Keywords.Last()), noPattern: "duplex");
        Cf("bandwidth <1-400000000>:bw", c => ForIfs(c, i => i.Cfg.BandwidthKbps = c.No ? null : c.A.Long("bw")), noPattern: "bandwidth");
        Cf("ip redirects", c => ForIfs(c, i => i.Cfg.IpRedirects = !c.No));
        Cf("ip access-group WORD:acl {in|out}", c => ForIfs(c, i => { if (c.A.Has("in")) i.Cfg.AclIn = c.No ? null : c.A.Str("acl"); else i.Cfg.AclOut = c.No ? null : c.A.Str("acl"); }), noPattern: "ip access-group [WORD:acl] {in|out}");
        Cf("ip port access-group WORD:acl in", c => ForIfs(c, i => i.Cfg.AclIn = c.No ? null : c.A.Str("acl")), noPattern: "ip port access-group [WORD:acl] in");
        Cf("cdp enable", c => ForIfs(c, i => i.Cfg.CdpEnable = !c.No));
        Cf("lldp {transmit|receive}", c => ForIfs(c, i => { if (c.A.Has("transmit")) i.Cfg.LldpTx = !c.No; else i.Cfg.LldpRx = !c.No; }));
        Gt("lldp", "lldp");
        Cf("autostate", c => ForIfs(c, i => i.Cfg.AutostateExclude = c.No));
        Cf("load-interval counter {1|2|3} <5-300>:s", c => ForIfs(c, i => i.Cfg.LoadInterval = c.No ? null : c.A.Int("s")), noPattern: "load-interval counter {1|2|3}");
        Cf("ip dhcp relay address A.B.C.D:h", c => ForIfs(c, i =>
        {
            if (i.IsSwitchport) { c.Wl("ERROR: Cannot configure relay on L2 interface"); return; }
            if (c.No) i.Cfg.Helpers.Remove(c.A.Ip("h")); else if (!i.Cfg.Helpers.Contains(c.A.Ip("h"))) i.Cfg.Helpers.Add(c.A.Ip("h"));
        }));
        Gt("ip dhcp", "dhcp");
        Hh("ip dhcp", "Configure DHCP");
        Hh("ip dhcp relay", "Configure DHCP relay parameters");
        Hh("ip dhcp relay address", "Configure DHCP server address");

        // OSPF(インターフェース)
        Cf("ip router ospf WORD:tag area {A.B.C.D:area|<0-4294967295>:area}", c => ForIfs(c, i =>
        {
            if (c.No) { i.Cfg.OspfPid = null; i.Cfg.OspfArea = null; return; }
            if (!int.TryParse(c.A.Str("tag"), out var pid)) { c.Wl("% OSPF: シミュレーターでは数字のタグ(例: 1)を使ってください"); return; }
            AreaId.TryParse(c.A.Str("area"), out var a);
            i.Cfg.OspfPid = pid; i.Cfg.OspfArea = new AreaId(a.V, true);
            if (!c.Cfg.Ospf.ContainsKey(pid)) c.Cfg.Ospf[pid] = new OspfCfg { Pid = pid, RefBwMbps = 40000 };
        }), noPattern: "ip router ospf WORD:tag area");
        Cf("ip ospf network {point-to-point|broadcast}", c => ForIfs(c, i => i.Cfg.OspfNetType = c.No ? null : c.A.Keywords.Last()), noPattern: "ip ospf network");
        Cf("ip ospf cost <1-65535>:v", c => ForIfs(c, i => i.Cfg.OspfCost = c.No ? null : c.A.Int("v")), noPattern: "ip ospf cost");
        Cf("ip ospf hello-interval <1-65535>:v", c => ForIfs(c, i => i.Cfg.OspfHello = c.No ? null : c.A.Int("v")), noPattern: "ip ospf hello-interval");
        Cf("ip ospf dead-interval <1-65535>:v", c => ForIfs(c, i => i.Cfg.OspfDead = c.No ? null : c.A.Int("v")), noPattern: "ip ospf dead-interval");
        Cf("ip ospf priority <0-255>:v", c => ForIfs(c, i => i.Cfg.OspfPriority = c.No ? null : c.A.Int("v")), noPattern: "ip ospf priority");
        Cf("ip ospf passive-interface", c => ForIfs(c, i => i.Cfg.NxOspfPassive = c.No ? (c.Default ? null : false) : true));
        Cf("ip ospf mtu-ignore", c => ForIfs(c, i => i.Cfg.OspfMtuIgnore = !c.No));
        Cf("ip ospf authentication [message-digest]", c => ForIfs(c, i => i.Cfg.OspfAuth = c.No ? null : c.A.Has("message-digest") ? "message-digest" : ""), noPattern: "ip ospf authentication");
        Cf("ip ospf message-digest-key <1-255>:k md5 [{0|3}:t] WORD:key", c => ForIfs(c, i => { if (c.No) i.Cfg.OspfMd5Keys.Remove(c.A.Int("k")); else i.Cfg.OspfMd5Keys[c.A.Int("k")] = c.A.Str("t") == "3" ? CiscoPassword.Decode7(c.A.Str("key")) : c.A.Str("key"); }), noPattern: "ip ospf message-digest-key <1-255>:k");
        Gt("ip router ospf", "ospf");
        Gt("ip ospf", "ospf");
        Hh("ip router", "Configure routing");
        Hh("ip router ospf", "OSPF configuration");
        Hh("ip router ospf WORD", "Instance tag");
        Hh("ip router ospf WORD area", "Configure area");
        Hh("ip ospf", "OSPF interface commands");
        Hh("ip ospf network", "Network type");
        Hh("ip ospf network point-to-point", "Point-to-point network");
        Hh("ip ospf cost", "Cost associated with interface");
        Hh("ip ospf passive-interface", "Suppress routing updates on the interface");

        // HSRP
        Cf("hsrp version {1|2}", c => ForIfs(c, i => i.Cfg.HsrpVersion = c.No || c.A.Has("1") ? 1 : 2), noPattern: "hsrp version");
        Cf("hsrp <0-4095>:g", c =>
        {
            var i = c.S.Ifs[0];
            if (i.IsSwitchport) { c.Wl("ERROR: HSRP is not supported on L2 interface"); c.ConfigChanged = false; return; }
            int gid = c.A.Int("g");
            if (c.No) { i.Cfg.Hsrp.Remove(gid); return; }
            if (i.Cfg.HsrpVersion == 1 && gid > 255) { c.Wl("% Group number must be between 0 and 255 for hsrp version 1"); c.ConfigChanged = false; return; }
            if (!i.Cfg.Hsrp.TryGetValue(gid, out var g)) i.Cfg.Hsrp[gid] = g = new HsrpGroupCfg { Group = gid };
            c.S.HsrpCtx = g;
            c.S.Mode = "hsrp";
        }, noPattern: "hsrp <0-4095>:g");
        Gt("hsrp", "hsrp");
        Hh("hsrp", "HSRP Group");
        Hh("hsrp version", "HSRP version");
        Hh("hsrp <0-4095>", "Group number");
        var h = N("hsrp");
        h.Cfg("ip [A.B.C.D:vip] [secondary]", c =>
        {
            var g = c.S.HsrpCtx;
            if (c.No) { g.Vip = null; g.VipLearn = false; return; }
            if (c.A.IpOpt("vip") is Ip vip)
            {
                var i = c.S.Ifs[0];
                if (!i.OnSubnet(vip)) { c.Wl("% Virtual IP address is not in the subnet of the interface"); c.ConfigChanged = false; return; }
                if (c.A.Has("secondary")) { if (!g.SecondaryVips.Contains(vip)) g.SecondaryVips.Add(vip); } else { g.Vip = vip; g.VipLearn = false; }
            }
            else { g.Vip = null; g.VipLearn = true; }
        }, noPattern: "ip [A.B.C.D:vip]");
        h.Cfg("priority <0-255>:p", c => c.S.HsrpCtx.Priority = c.No ? 100 : c.A.Int("p"), noPattern: "priority");
        h.Cfg("preempt [delay minimum <0-3600>:d]", c => { c.S.HsrpCtx.Preempt = !c.No; c.S.HsrpCtx.PreemptDelayMin = c.No ? null : c.A.IntOpt("d"); }, noPattern: "preempt");
        h.Cfg("timers <1-254>:hello <3-255>:hold", c => { var g = c.S.HsrpCtx; g.Hello = c.No ? 3 : c.A.Int("hello"); g.Hold = c.No ? 10 : c.A.Int("hold"); g.TimersSet = !c.No; }, noPattern: "timers");
        h.Cfg("authentication md5 key-string WORD:k", c => c.S.HsrpCtx.AuthMd5 = c.No ? null : c.A.Str("k"), noPattern: "authentication");
        h.Cfg("name WORD:n", c => c.S.HsrpCtx.Name = c.No ? null : c.A.Str("n"), noPattern: "name");
        h.Cfg("track <1-512>:o [decrement <1-255>:dec]", c =>
        {
            var g = c.S.HsrpCtx;
            g.Tracks.RemoveAll(t => t.Obj == c.A.Int("o"));
            if (!c.No) g.Tracks.Add((c.A.Int("o"), c.A.IntOpt("dec") ?? 10));
        }, noPattern: "track <1-512>:o");
        h.H("ip", "Enable HSRP IPv4 and set the virtual IP address");
        h.H("ip A.B.C.D", "Virtual IP address");
        h.H("priority", "Specify the priority of the router in HSRP group");
        h.H("priority <0-255>", "Priority value, default 100");
        h.H("preempt", "Overthrow lower priority Active routers");
        h.H("timers", "Specify hello and hold timers");
        h.H("authentication", "Authentication");
        h.H("track", "Track an object");
        foreach (var m in NxIfModes) N(m).Gate("hsrp", "hsrp");
    }

    static bool NxL2(CmdCtx c, Iface i)
    {
        if (i.IsSwitchport) return true;
        if (i == c.S.Ifs[0]) c.Wl($"ERROR: {i.Name}: requested config change not allowed");
        return false;
    }

    static void NxSetIp(CmdCtx c)
    {
        foreach (var i in c.S.Ifs)
        {
            if (i.IsSwitchport) { c.Wl($"ERROR: {i.Name}: IP address not configured, interface is in L2 mode"); continue; }
            Ip ip, mask;
            if (c.A.HasArg("pfx"))
            {
                var raw = c.A.Find("pfx").Raw;
                var slash = raw.IndexOf('/');
                ip = Ip.Parse(raw[..slash]);
                mask = Ip.MaskFromLen(int.Parse(raw[(slash + 1)..]));
            }
            else if (c.A.HasArg("ip")) { ip = c.A.Ip("ip"); mask = c.A.Ip("mask"); }
            else { i.Cfg.IpAddr = null; i.Cfg.IpMask = null; i.Cfg.Secondaries.Clear(); continue; }
            if (c.No)
            {
                if (c.A.Has("secondary")) i.Cfg.Secondaries.RemoveAll(s => s.Addr == ip);
                else if (i.Cfg.IpAddr == ip) { i.Cfg.IpAddr = null; i.Cfg.IpMask = null; }
                continue;
            }
            int len = mask.MaskLen();
            if (len < 0) { c.Wl("% Invalid mask"); continue; }
            if (len < 31 && ((ip.V & ~mask.V) == 0 || (ip.V | mask.V) == 0xFFFFFFFF)) { c.Wl("% Invalid host address"); continue; }
            var ov = OverlapCheck(i, ip, mask);
            if (ov != null && i.Cfg.IpAddr != ip) { c.Wl($"% {ip}/{len} overlaps with address configured on {ov.Split(' ').Last()}"); continue; }
            if (c.A.Has("secondary")) { i.Cfg.Secondaries.RemoveAll(s => s.Addr == ip); i.Cfg.Secondaries.Add((ip, mask)); }
            else { i.Cfg.IpAddr = ip; i.Cfg.IpMask = mask; }
        }
    }

    // ============================ ルーティング ============================
    static void BuildNxRouting()
    {
        var g = N("config");
        g.Cfg("router ospf WORD:tag", c =>
        {
            if (!int.TryParse(c.A.Str("tag"), out var pid) || pid < 1 || pid > 65535) { c.Wl("% シミュレーターでは OSPF のインスタンス・タグは数字(1-65535)を使ってください"); c.ConfigChanged = false; return; }
            if (c.No)
            {
                c.Cfg.Ospf.Remove(pid);
                return;
            }
            if (!c.Cfg.Ospf.TryGetValue(pid, out var o)) c.Cfg.Ospf[pid] = o = new OspfCfg { Pid = pid, RefBwMbps = 40000 };
            c.S.OspfCtx = o;
            c.S.Mode = "ospf";
        }, noPattern: "router ospf WORD:tag");
        g.Gate("router ospf", "ospf");
        g.H("router", "Configure routing");
        g.H("router ospf", "Open Shortest Path First (OSPF)");
        g.H("router ospf WORD", "Instance tag");
        var o = N("ospf");
        o.Cfg("router-id A.B.C.D:rid", c => { c.S.OspfCtx.RouterId = c.No ? null : c.A.Ip("rid"); c.Dev.St.OspfRid.Remove(c.S.OspfCtx.Pid.ToString()); }, noPattern: "router-id");
        o.Cfg("log-adjacency-changes [detail]", c => { c.S.OspfCtx.LogAdjDetail = !c.No && c.A.Has("detail"); c.S.OspfCtx.LogAdjOff = c.No; }, noPattern: "log-adjacency-changes");
        o.Cfg("passive-interface default", c => c.S.OspfCtx.PassiveDefault = !c.No);
        o.Cfg("auto-cost reference-bandwidth <1-4000000>:bw [{Gbps|Mbps}:unit]", c =>
        {
            long bw = c.A.Long("bw");
            if (c.A.Str("unit") == "Gbps") bw *= 1000;
            c.S.OspfCtx.RefBwMbps = c.No ? 40000 : bw;
        }, noPattern: "auto-cost reference-bandwidth");
        o.Cfg("area {A.B.C.D:area|<0-4294967295>:area} range A.B.C.D/nn:p [not-advertise] [cost <0-16777215>:cost]", c =>
        {
            AreaId.TryParse(c.A.Str("area"), out var a);
            var ac = c.S.OspfCtx.Area(new AreaId(a.V, true));
            var p = c.A.Pfx("p");
            ac.Ranges.RemoveAll(r => r.P == p);
            if (!c.No) ac.Ranges.Add(new OspfRange { P = p, NotAdvertise = c.A.Has("not-advertise"), Cost = c.A.IntOpt("cost") });
        }, noPattern: "area {A.B.C.D:area|<0-4294967295>:area} range A.B.C.D/nn:p");
        o.Cfg("area {A.B.C.D:area|<0-4294967295>:area} stub [no-summary]", c =>
        {
            AreaId.TryParse(c.A.Str("area"), out var a);
            var ac = c.S.OspfCtx.Area(new AreaId(a.V, true));
            if (c.No) { if (c.A.Has("no-summary")) ac.NoSummary = false; else { ac.Stub = false; ac.NoSummary = false; } return; }
            ac.Stub = true; ac.NoSummary = c.A.Has("no-summary");
        });
        o.Cfg("area {A.B.C.D:area|<0-4294967295>:area} authentication [message-digest]", c =>
        {
            AreaId.TryParse(c.A.Str("area"), out var a);
            c.S.OspfCtx.Area(new AreaId(a.V, true)).Auth = c.No ? null : c.A.Has("message-digest") ? "message-digest" : "";
        }, noPattern: "area {A.B.C.D:area|<0-4294967295>:area} authentication");
        o.Cfg("default-information originate [always] [route-map WORD:rm]", c =>
        {
            var oc = c.S.OspfCtx;
            oc.DefaultInfo = !c.No; oc.DefaultInfoAlways = !c.No && c.A.Has("always"); oc.DefaultInfoRouteMap = c.No ? null : c.A.Str("rm");
        }, noPattern: "default-information originate");
        o.Cfg("redistribute {direct|static} route-map WORD:rm", c =>
        {
            var proto = c.A.Has("direct") ? "connected" : "static";
            var list = c.S.OspfCtx.Redistribute;
            list.RemoveAll(r => r.Proto == proto);
            if (!c.No) list.Add(new Redist { Proto = proto, RouteMap = c.A.Str("rm"), Subnets = true });
        }, noPattern: "redistribute {direct|static}");
        o.Cfg("maximum-paths <1-64>:n", c => { c.S.OspfCtx.MaxPaths = c.No ? 8 : c.A.Int("n"); c.S.OspfCtx.MaxPathsSet = !c.No; }, noPattern: "maximum-paths");
        o.Cfg("shutdown", c => c.S.OspfCtx.Shutdown = !c.No);
        o.Cfg("timers throttle spf <1-600000>:a <1-600000>:b <1-600000>:c2", c => c.S.OspfCtx.SpfThrottle = c.No ? null : $"{c.A.Long("a")} {c.A.Long("b")} {c.A.Long("c2")}", noPattern: "timers throttle spf");
        o.H("router-id", "Set OSPF process router-id");
        o.H("log-adjacency-changes", "Log changes in adjacency state");
        o.H("passive-interface", "Suppress routing updates on the interface");
        o.H("passive-interface default", "Interfaces passive by default");
        o.H("auto-cost", "Calculate OSPF cost according to bandwidth");
        o.H("auto-cost reference-bandwidth", "Reference bandwidth used to assign OSPF cost");
        o.H("area", "Configure area properties");
        o.H("default-information", "Control distribution of default routes");
        o.H("redistribute", "Redistribute information from another routing protocol");
        o.H("maximum-paths", "Maximum paths per destination");

        // BGP(最小限)
        g.Cfg("router bgp ASN:asn", c =>
        {
            long asn = c.A.Long("asn");
            if (c.No) { if (c.Cfg.Bgp?.Asn == asn) c.Cfg.Bgp = null; return; }
            if (c.Cfg.Bgp != null && c.Cfg.Bgp.Asn != asn) { c.Wl($"% BGP is already running; AS is {c.Cfg.Bgp.Asn}"); c.ConfigChanged = false; return; }
            c.Cfg.Bgp ??= new BgpCfg { Asn = asn, DefaultIpv4Unicast = false };
            c.S.BgpCtx = c.Cfg.Bgp;
            c.S.Mode = "bgp";
        }, noPattern: "router bgp ASN:asn");
        g.Gate("router bgp", "bgp");
        g.H("router bgp", "Border Gateway Protocol (BGP)");
        var b = N("bgp");
        b.Cfg("router-id A.B.C.D:rid", c => c.S.BgpCtx.RouterId = c.No ? null : c.A.Ip("rid"), noPattern: "router-id");
        b.Cfg("log-neighbor-changes", c => c.S.BgpCtx.LogNeighborChanges = !c.No);
        b.Add("address-family ipv4 unicast", c => { c.S.Mode = "bgp-af"; c.ConfigChanged = false; });
        b.Cfg("neighbor A.B.C.D:n [remote-as ASN:ras]", c =>
        {
            var ip = c.A.Ip("n");
            if (c.No) { c.S.BgpCtx.Neighbors.Remove(ip); return; }
            var n = c.S.BgpCtx.Nbr(ip);
            if (c.A.HasArg("ras")) n.RemoteAs = c.A.Long("ras");
            c.S.NbrCtx = n;
            c.S.Mode = "bgp-nbr";
        }, noPattern: "neighbor A.B.C.D:n");
        b.H("router-id", "Specify the IP address to use as router-id");
        b.H("address-family", "Configure an address-family");
        b.H("neighbor", "Configure a BGP neighbor");
        var af = N("bgp-af");
        af.Cfg("network A.B.C.D/nn:p [route-map WORD:rm]", c =>
        {
            var p = c.A.Pfx("p");
            c.S.BgpCtx.Networks.RemoveAll(x => x.P == p);
            if (!c.No) c.S.BgpCtx.Networks.Add((p, c.A.Str("rm")));
        }, noPattern: "network A.B.C.D/nn:p");
        af.Cfg("maximum-paths [ibgp] <1-64>:n", c => { if (c.A.Has("ibgp")) c.S.BgpCtx.MaxPathsIbgp = c.No ? 1 : c.A.Int("n"); else c.S.BgpCtx.MaxPaths = c.No ? 1 : c.A.Int("n"); }, noPattern: "maximum-paths [ibgp]");
        af.Cfg("redistribute {direct|static} route-map WORD:rm", c =>
        {
            var proto = c.A.Has("direct") ? "connected" : "static";
            c.S.BgpCtx.Redistribute.RemoveAll(r => r.Proto == proto);
            if (!c.No) c.S.BgpCtx.Redistribute.Add(new Redist { Proto = proto, RouteMap = c.A.Str("rm") });
        }, noPattern: "redistribute {direct|static}");
        af.H("network", "Configure an IP prefix to advertise");
        var nb = N("bgp-nbr");
        nb.Cfg("remote-as ASN:ras", c => c.S.NbrCtx.RemoteAs = c.No ? 0 : c.A.Long("ras"), noPattern: "remote-as");
        nb.Cfg("description LINE:d", c => c.S.NbrCtx.Description = c.No ? null : c.A.Str("d"), noPattern: "description");
        nb.Cfg("update-source IFACE:if", c => c.S.NbrCtx.UpdateSource = c.No ? null : c.A.If("if").Canonical, noPattern: "update-source");
        nb.Cfg("ebgp-multihop <2-255>:t", c => c.S.NbrCtx.EbgpMultihop = c.No ? null : c.A.Int("t"), noPattern: "ebgp-multihop");
        nb.Cfg("password [{0|3|7}:t] WORD:pw", c => c.S.NbrCtx.Password = c.No ? null : c.A.Str("t") is "3" or "7" ? CiscoPassword.Decode7(c.A.Str("pw")) : c.A.Str("pw"), noPattern: "password");
        nb.Cfg("shutdown", c => c.S.NbrCtx.Shutdown = !c.No);
        nb.Add("address-family ipv4 unicast", c => { c.S.NbrCtx.Activate = true; c.S.Mode = "bgp-nbr-af"; });
        nb.H("remote-as", "Specify Autonomous System Number of the neighbor");
        nb.H("address-family", "Configure an address-family");
        var naf = N("bgp-nbr-af");
        naf.Cfg("next-hop-self", c => c.S.NbrCtx.NextHopSelf = !c.No);
        naf.Cfg("route-map WORD:rm {in|out}", c => { if (c.A.Has("in")) c.S.NbrCtx.RmIn = c.No ? null : c.A.Str("rm"); else c.S.NbrCtx.RmOut = c.No ? null : c.A.Str("rm"); }, noPattern: "route-map [WORD:rm] {in|out}");
        naf.Cfg("prefix-list WORD:pl {in|out}", c => { if (c.A.Has("in")) c.S.NbrCtx.PlIn = c.No ? null : c.A.Str("pl"); else c.S.NbrCtx.PlOut = c.No ? null : c.A.Str("pl"); }, noPattern: "prefix-list [WORD:pl] {in|out}");
        naf.Cfg("send-community [extended]", c => c.S.NbrCtx.SendCommunity = c.No ? null : c.A.Has("extended") ? "extended" : "", noPattern: "send-community");
        naf.Cfg("soft-reconfiguration inbound [always]", c => c.S.NbrCtx.SoftReconfigIn = !c.No, noPattern: "soft-reconfiguration inbound");
        naf.Cfg("default-originate", c => c.S.NbrCtx.DefaultOriginate = !c.No);
        naf.Cfg("allowas-in [<1-10>:k]", c => c.S.NbrCtx.AllowAsIn = c.No ? null : c.A.IntOpt("k") ?? 3, noPattern: "allowas-in");
        naf.H("next-hop-self", "Set our address as nexthop (non-reflected)");
        naf.H("route-map", "Apply route-map to neighbor");
    }
}
