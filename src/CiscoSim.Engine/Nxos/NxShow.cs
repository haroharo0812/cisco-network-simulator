using System.Globalization;
using System.Text;

namespace CiscoSim.Engine;

/// <summary>NX-OS の show コマンドの出力。</summary>
public static partial class NxShow
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static string Pad(string s, int w) => (s ??= "").Length >= w ? s + " " : s.PadRight(w);
    static string RPad(object s, int w) => (s?.ToString() ?? "").PadLeft(w);

    /// <summary>経過時間(NX-OS: 00:07:38 / 1d02h / 5w2d)。</summary>
    public static string Age(TimeSpan t) => IosShow.Age(t);

    /// <summary>show コマンドを特権モードの文法に登録する。</summary>
    public static void Register(Grammar p)
    {
        void S(string pattern, Action<CmdCtx> run, string feature = null, bool hidden = false)
        {
            p.Add("show " + pattern, run, hidden);
            if (feature != null) p.Gate("show " + pattern.Split(' ')[0] + (pattern.StartsWith("ip ") ? " " + pattern.Split(' ')[1] : ""), feature);
        }
        void H(string path, string help) => p.H("show " + path, help);
        H("", "Show running system information");

        S("version", Version);
        H("version", "Show the software & hardware version");
        S("running-config [all]", c => c.W(NxRun.Render(c.Dev, all: c.A.Has("all"))));
        S("running-config interface [IFACE:if]", RunIf);
        S("running-config {ospf|bgp|vpc|hsrp|vlan|dhcp|aclmgr|spanning-tree}:sec", RunSection);
        H("running-config", "Current operating configuration");
        H("running-config interface", "Show interface configuration");
        H("running-config ospf", "Display OSPF configuration");
        H("running-config vpc", "Display vPC configuration");
        H("running-config hsrp", "Display HSRP configuration");
        S("startup-config", c =>
        {
            if (c.Dev.StartupText == null) { c.Wl("No startup configuration found"); return; }
            c.W(c.Dev.StartupText);
        });
        H("startup-config", "Contents of startup configuration");
        S("clock", c => c.Wl($"{c.Net.DeviceTime(c.Dev).ToString("HH:mm:ss.fff", Inv)} {c.Dev.Cfg.TzName ?? "UTC"} {c.Net.DeviceTime(c.Dev).ToString("ddd MMM dd yyyy", Inv)}\nTime source is {(c.Net.NtpSynced(c.Dev) ? "NTP" : "Hardware Calendar")}"));
        H("clock", "Display current date");
        S("hostname", c => c.Wl(c.Dev.Fqdn));
        S("switchname", c => c.Wl(c.Dev.Fqdn));
        H("hostname", "Display host name");
        S("users", Users);
        H("users", "Show the current users logged in the system");
        S("feature", Feature);
        H("feature", "Show feature status");
        S("logging [logfile]", Logging);
        S("logging last <1-9999>:n", Logging);
        H("logging", "Show logging configuration and contents of logfile");
        S("inventory", Inventory);
        H("inventory", "Show physical inventory");
        S("module", Module);
        H("module", "Show module information");

        // インターフェース
        S("interface brief", IfBrief);
        S("interface [IFACE:if]", IfDetail);
        S("interface [IFACE:if] status", IfStatus);
        S("interface status", IfStatus);
        S("interface [IFACE:if] trunk", Trunk);
        S("interface trunk", Trunk);
        S("interface description", IfDescr);
        S("interface [IFACE:if] counters", IfCounters);
        H("interface", "Display interface status and information");
        H("interface brief", "Show brief info of interface");
        H("interface status", "Show interface line status");
        H("interface trunk", "Show trunk information");
        H("interface description", "Show interface description");
        S("ip interface brief [vrf {WORD:vrf|all:all}]", IpIntBrief);
        S("ip interface [IFACE:if] [vrf WORD:vrf]", IpInt);
        H("ip", "Display IP information");
        H("ip interface", "Display IP interface status and configuration");
        H("ip interface brief", "Display the summary of IP interface status and configuration");

        // L2
        S("vlan [brief]", Vlan);
        S("vlan id <1-4094>:v", Vlan);
        H("vlan", "Vlan commands");
        H("vlan brief", "Display VLAN information in brief format");
        S("port-channel summary", PoSummary);
        H("port-channel", "Port-channel information");
        H("port-channel summary", "Show port-channel summary");
        S("lacp neighbor [interface IFACE:if]", LacpNeighbor, "lacp");
        H("lacp", "LACP commands");
        S("spanning-tree [vlan VLANS:v]", Stp);
        S("spanning-tree summary", StpSummary);
        H("spanning-tree", "Show spanning tree information");
        H("spanning-tree summary", "Show summary of port states");
        S("mac address-table [dynamic] [vlan <1-4094>:vlan] [interface IFACE:if] [address H.H.H:mac]", Mac);
        H("mac", "MAC configuration and status");
        H("mac address-table", "Display MAC Address Table");
        S("vpc [brief]", Vpc, "vpc");
        S("vpc consistency-parameters {global|vpc <1-4096>:n|interface IFACE:if}", VpcConsistency, "vpc");
        S("vpc peer-keepalive", VpcKeepalive, "vpc");
        S("vpc role", VpcRole, "vpc");
        H("vpc", "vPC configuration and status");
        H("vpc brief", "vPC brief information");
        H("vpc consistency-parameters", "Show vpc consistency parameters");
        H("vpc peer-keepalive", "Peer-keepalive information");
        H("vpc role", "Show vpc role");
        S("cdp neighbors [detail]", Cdp);
        S("cdp neighbors interface IFACE:if [detail]", Cdp);
        H("cdp", "Show CDP information");
        H("cdp neighbors", "Show CDP neighbors");
        S("lldp neighbors [detail]", Lldp, "lldp");
        H("lldp", "Display LLDP information");

        // L3
        S("ip route [vrf {WORD:vrf|all:all}] [{A.B.C.D:ip|A.B.C.D/nn:pfx}] [{ospf:proto|direct:proto|static:proto|bgp:proto|hsrp:proto|local:proto|summary:sum}]", Route);
        S("ip route [{A.B.C.D:ip|A.B.C.D/nn:pfx}] [{ospf:proto|direct:proto|static:proto|bgp:proto|summary:sum}] [vrf {WORD:vrf|all:all}]", Route, hidden: true);
        H("ip route", "IP unicast routing table");
        S("ip arp [vrf {WORD:vrf|all:all}] [A.B.C.D:ip]", Arp);
        H("ip arp", "Display ARP table");
        S("ip ospf neighbors [detail] [vrf WORD]", OspfNbr, "ospf");
        S("ip ospf interface brief [vrf WORD]", OspfIfBrief, "ospf");
        S("ip ospf interface [IFACE:if]", OspfIf, "ospf");
        S("ip ospf [vrf WORD]", OspfProcShow, "ospf");
        S("ip ospf database [vrf WORD]", OspfDb, "ospf");
        H("ip ospf", "Display OSPF information");
        H("ip ospf neighbors", "Display OSPF neighbors");
        H("ip ospf interface", "Display OSPF interface information");
        H("ip ospf database", "Display OSPF database");
        S("hsrp [brief]", Hsrp, "hsrp");
        S("hsrp interface IFACE:if", Hsrp, "hsrp");
        H("hsrp", "HSRP information");
        H("hsrp brief", "Brief information");
        S("ip dhcp relay [address]", DhcpRelay, "dhcp");
        H("ip dhcp", "Show DHCP information");
        S("ip bgp summary", BgpSummary, "bgp");
        S("ip bgp", BgpTable, "bgp");
        S("bgp ipv4 unicast summary", BgpSummary, "bgp");
        H("ip bgp", "Display BGP information");
        S("ip access-lists [WORD:name]", Acls);
        S("access-lists [WORD:name]", Acls);
        H("ip access-lists", "List IP access lists");
        H("access-lists", "List access lists");
    }

    // ======================= show version =======================
    public static void Version(CmdCtx c)
    {
        var d = c.Dev; var p = d.P; var net = c.Net;
        var sb = new StringBuilder();
        sb.Append("Cisco Nexus Operating System (NX-OS) Software\nTAC support: http://www.cisco.com/tac\n");
        sb.Append("Documents: http://www.cisco.com/en/US/products/ps9372/tsd_products_support_series_home.html\n");
        sb.Append("Copyright (c) 2002-2025, Cisco Systems, Inc. All rights reserved.\nThe copyrights to certain works contained herein are owned by\nother third parties and are used and distributed under license.\nSome parts of this software are covered under the GNU Public\nLicense. A copy of the license is available at\nhttp://www.gnu.org/licenses/gpl.html.\n\n");
        sb.Append($"Software\n  BIOS: version {p.RomVersion}\n  NXOS: version {p.SwVersion} [Maintenance Release]\n  Host NXOS: version {p.SwVersion}\n  BIOS compile time:  04/09/2024\n");
        sb.Append($"  NXOS image file is: {p.SysImage}\n  NXOS compile time:  6/20/2025 12:00:00 [06/21/2025 02:14:23]\n\n");
        sb.Append($"\nHardware\n  {p.Cpu}\n  Intel(R) Xeon(R) CPU D-1633N @ 2.50GHz with {p.MemKb} kB of memory.\n  Processor Board ID {d.Serial}\n  Device name: {d.Hostname}\n  bootflash: 115805708 kB\n\n");
        var up = net.Now - d.BootTime;
        sb.Append($"Kernel uptime is {up.Days} day(s), {up.Hours} hour(s), {up.Minutes} minute(s), {up.Seconds} second(s)\n\n");
        var boot = net.DeviceTime(d) - (net.Now - d.BootTime);
        sb.Append($"Last reset at {Math.Abs(d.Name.GetHashCode()) % 900000 + 100000} usecs after {NxRun.CTime(boot.AddSeconds(-40))}\n");
        sb.Append($"  Reason: {(d.LastReloadReason == "Reload Command" ? "Reset Requested by CLI command reload" : d.LastReloadReason)}\n  System version: {p.SwVersion}\n  Service: \n\n");
        sb.Append("plugin\n  Core Plugin, Ethernet Plugin\n\nActive Package(s):\n \n");
        c.W(sb.ToString());
    }

    static void RunIf(CmdCtx c)
    {
        var d = c.Dev;
        var r = c.A.If("if");
        var list = r == null ? NxRun.Ordered(d).ToList() : new List<Iface> { IosCli.IfOf(d, r) };
        if (list.Any(x => x == null)) { c.Wl("ERROR: Invalid interface"); return; }
        var sb = new StringBuilder(NxRun.Header(d, "show running-config interface" + (r != null ? " " + list[0].Name : "")));
        foreach (var i in list)
        {
            sb.Append($"\ninterface {i.Name}\n");
            foreach (var l in NxRun.IfaceLines(i)) sb.Append(l).Append('\n');
        }
        sb.Append('\n');
        c.W(sb.ToString());
    }

    static void RunSection(CmdCtx c)
    {
        var d = c.Dev; var cfg = d.Cfg;
        var sec = c.A.Str("sec");
        var sb = new StringBuilder(NxRun.Header(d, "show running-config " + sec));
        switch (sec)
        {
            case "ospf":
                if (!cfg.Features.Contains("ospf")) break;
                sb.Append("feature ospf\n\n");
                foreach (var o in cfg.Ospf.Values) sb.Append(NxRun.Ospf(o));
                foreach (var i in NxRun.Ordered(d).Where(i => i.Cfg.OspfPid != null || i.Cfg.NxOspfPassive != null || i.Cfg.OspfNetType != null))
                {
                    sb.Append($"\ninterface {i.Name}\n");
                    foreach (var l in NxRun.IfaceLines(i).Where(l => l.Contains("ospf"))) sb.Append(l).Append('\n');
                }
                break;
            case "bgp":
                if (!cfg.Features.Contains("bgp")) break;
                sb.Append("feature bgp\n\n");
                if (cfg.Bgp != null) sb.Append(NxRun.Bgp(cfg.Bgp));
                break;
            case "vpc":
                if (!cfg.Features.Contains("vpc")) break;
                sb.Append("feature vpc\nvpc domain " + cfg.VpcDomain?.Id + "\n");
                var full = NxRun.Render(d);
                var blk = full.Split('\n').SkipWhile(l => !l.StartsWith("vpc domain")).Skip(1).TakeWhile(l => l.StartsWith("  "));
                foreach (var l in blk) sb.Append(l).Append('\n');
                foreach (var i in NxRun.Ordered(d).Where(i => i.Cfg.Vpc != null || i.Cfg.VpcPeerLink))
                {
                    sb.Append($"\ninterface {i.Name}\n");
                    foreach (var l in NxRun.IfaceLines(i).Where(l => l.Contains("vpc"))) sb.Append(l).Append('\n');
                }
                break;
            case "hsrp":
                if (!cfg.Features.Contains("hsrp")) break;
                sb.Append("feature hsrp\n\n");
                foreach (var i in NxRun.Ordered(d).Where(i => i.Cfg.Hsrp.Count > 0))
                {
                    sb.Append($"\ninterface {i.Name}\n");
                    bool inH = false;
                    foreach (var l in NxRun.IfaceLines(i))
                    {
                        if (l.StartsWith("  hsrp")) inH = true;
                        else if (!l.StartsWith("    ")) inH = false;
                        if (inH) sb.Append(l).Append('\n');
                    }
                }
                break;
            case "vlan":
            {
                var vs = new VlanSet(); foreach (var v in cfg.Vlans.Keys) vs.Add(v);
                sb.Append($"vlan {vs}\n");
                foreach (var v in cfg.Vlans.Values.Where(v => v.Name != null)) sb.Append($"vlan {v.Id}\n  name {v.Name}\n");
                break;
            }
            case "dhcp":
                if (!cfg.Features.Contains("dhcp")) break;
                sb.Append("feature dhcp\n\nservice dhcp\nip dhcp relay\n");
                foreach (var i in NxRun.Ordered(d).Where(i => i.Cfg.Helpers.Count > 0))
                {
                    sb.Append($"\ninterface {i.Name}\n");
                    foreach (var h in i.Cfg.Helpers) sb.Append($"  ip dhcp relay address {h}\n");
                }
                break;
            case "aclmgr":
                foreach (var a in cfg.Acls.Values) sb.Append(NxRun.Acl(a));
                break;
            case "spanning-tree":
                if (cfg.StpMode == "mst") sb.Append("spanning-tree mode mst\n");
                foreach (var g in cfg.StpPriority.GroupBy(kv => kv.Value)) { var s = new VlanSet(); foreach (var kv in g) s.Add(kv.Key); sb.Append($"spanning-tree vlan {s} priority {g.Key}\n"); }
                foreach (var i in NxRun.Ordered(d).Where(i => i.Cfg.NxPortType != null || i.Cfg.BpduGuard != null))
                {
                    sb.Append($"\ninterface {i.Name}\n");
                    foreach (var l in NxRun.IfaceLines(i).Where(l => l.Contains("spanning-tree"))) sb.Append(l).Append('\n');
                }
                break;
        }
        sb.Append('\n');
        c.W(sb.ToString());
    }

    static void Users(CmdCtx c)
    {
        var sb = new StringBuilder("NAME     LINE         TIME             IDLE          PID COMMENT\n");
        foreach (var t in IosShow.TerminalsProvider?.Invoke(c.Net).Where(t => t.Dev == c.Dev && t is IosSession s && s.LoggedIn) ?? Enumerable.Empty<Terminal>())
        {
            var line = t.IsConsole ? "ttyS0" : "pts/" + t.VtyNo;
            var when = c.Net.DeviceTime(c.Dev) - (c.Net.Now - t.LoginTime);
            var me = t == c.T ? " *" : "";
            sb.Append($"{Pad(t.User ?? "admin", 9)}{Pad(line, 13)}{when.ToString("MMM dd HH:mm", Inv),-17}.      {3000 + t.VtyNo * 7,10} {(t.IsConsole ? "" : "(" + t.FromIp + ")")}{me}\n");
        }
        c.W(sb.ToString());
    }

    static void Feature(CmdCtx c)
    {
        var sb = new StringBuilder("Feature Name          Instance  State   \n--------------------  --------  --------\n");
        foreach (var (f, _) in IosCli.NxFeatures.OrderBy(x => x.Name, StringComparer.Ordinal))
            sb.Append($"{Pad(f, 23)}{Pad("1", 11)}{(c.Cfg.Features.Contains(f) ? "enabled" : "disabled")}\n");
        c.W(sb.ToString());
    }

    static void Logging(CmdCtx c)
    {
        var logs = c.Dev.St.Log.ToList();
        if (c.A.HasArg("n")) logs = logs.Skip(Math.Max(0, logs.Count - c.A.Int("n"))).ToList();
        var sb = new StringBuilder();
        if (!c.A.Has("logfile") && !c.A.HasArg("n"))
        {
            sb.Append("Logging console:                enabled (Severity: critical)\nLogging monitor:                enabled (Severity: notifications)\nLogging linecard:               enabled (Severity: notifications)\nLogging timestamp:              Seconds\n");
            foreach (var h in c.Cfg.LoggingHosts) sb.Append($"Logging server:                 enabled\n{{{h}}}\n\tserver severity:        notifications\n\tserver facility:        local7\n\tserver VRF:             default\n\tserver port:            514\n");
            sb.Append("Logging logflash:              enabled (Severity: notifications)\nLogging logfile:                enabled\n\tName - messages: Severity - notifications Size - 4194304\n\n");
            sb.Append("Log File:\n");
        }
        foreach (var l in logs) sb.Append(l.Text).Append('\n');
        c.W(sb.ToString());
    }

    static void Inventory(CmdCtx c)
    {
        var d = c.Dev;
        var sb = new StringBuilder();
        sb.Append($"NAME: \"Chassis\",  DESCR: \"Nexus9000 C93180YC-FX3 Chassis\"          \nPID: {d.P.Pid}     ,  VID: V02 ,  SN: {d.Serial}          \n\n");
        sb.Append($"NAME: \"Slot 1\",  DESCR: \"48x10/25G + 6x40/100G Ethernet Module\"    \nPID: {d.P.Pid}     ,  VID: V02 ,  SN: {d.Serial}          \n\n");
        sb.Append("NAME: \"Power Supply 1\",  DESCR: \"Nexus9000 C93180YC-FX3 Chassis Power Supply\"\nPID: NXA-PAC-650W-PE    ,  VID: V01 ,  SN: LIT24050A1B          \n\n");
        sb.Append("NAME: \"Power Supply 2\",  DESCR: \"Nexus9000 C93180YC-FX3 Chassis Power Supply\"\nPID: NXA-PAC-650W-PE    ,  VID: V01 ,  SN: LIT24050A1C          \n\n");
        for (int f = 1; f <= 4; f++) sb.Append($"NAME: \"Fan {f}\",  DESCR: \"Nexus9000 C93180YC-FX3 Chassis Fan Module\"\nPID: NXA-FAN-30CFM-B     ,  VID: V01 ,  SN: N/A                  \n\n");
        c.W(sb.ToString());
    }

    static void Module(CmdCtx c)
    {
        var d = c.Dev;
        var sb = new StringBuilder();
        sb.Append("Mod Ports             Module-Type                      Model           Status\n--- ----- ------------------------------------- --------------------- ---------\n");
        sb.Append($"1    54   48x10/25G + 6x40/100G Ethernet Module {Pad(d.P.Pid, 22)}active *\n\n");
        sb.Append("Mod  Sw                       Hw    Slot\n---  ----------------------- ------ ----\n");
        sb.Append($"1    {Pad(d.P.SwVersion, 24)}1.0    NA\n\n\n");
        sb.Append("Mod  MAC-Address(es)                         Serial-Num\n---  --------------------------------------  ----------\n");
        sb.Append($"1    {d.BaseMac} to {d.BaseMac.Add(0x7F)}  {d.Serial}\n\n");
        sb.Append("Mod  Online Diag Status\n---  ------------------\n1    Pass\n\n* this terminal session \n");
        c.W(sb.ToString());
    }

    // ======================= インターフェース =======================
    static string Speed(Iface i)
    {
        if (!i.Op.PhyUp && i.Kind != IfKind.PortChannel) return i.Cfg.Speed is null or "auto" ? "auto(D)" : SpeedLabel(int.Parse(i.Cfg.Speed)) + "(D)";
        int s = i.SpeedMbps;
        var l = SpeedLabel(s);
        return i.Kind == IfKind.PortChannel ? (i.Op.PhyUp ? "a-" + SpeedLabel(i.Op.Members.Where(m => m.Op.Bundled).Select(m => m.SpeedMbps).DefaultIfEmpty(1000).First()) + "(D)" : "auto(D)") : l + "(D)";
    }

    static string SpeedLabel(int mbps) => mbps >= 1000 ? $"{mbps / 1000}G" : $"{mbps}M";

    /// <summary>ポートが down の理由(show interface brief の Reason 列)。</summary>
    public static string Reason(Iface i)
    {
        var op = i.Op;
        if (i.AdminDown) return "Administratively down";
        if (i.ErrDisabled != null) return "errDisabled";
        if (op.VpcSuspended) return op.DownReason ?? "vpc peerlink is down";
        if (i.Kind == IfKind.PortChannel) return op.PhyUp ? "none" : i.Op.Members.Count == 0 ? "No operational members" : "No operational members";
        if (op.ChFlag == 's' && i.Cfg.ChannelGroup != null) return op.ChReason?.StartsWith("vpc") == true ? op.ChReason : "suspended(no LACP PDUs)";
        if (op.ChFlag == 'I' && i.Cfg.ChannelGroup != null && i.Cfg.NxLacpSuspendIndividual) return "suspended(no LACP PDUs)";
        if (op.Status == "inactive") return "VLAN/BD is down";
        if (op.PhyUp) return "none";
        if (i.Transceiver == null && i.Spec?.Media == null && i.Link == null) return "SFP not inserted";
        return "Link not connected";
    }

    static bool Up(Iface i) => i.Op.PhyUp && !(i.Op.ChFlag == 'I' && i.Cfg.ChannelGroup != null && i.Cfg.NxLacpSuspendIndividual) && i.Op.ChFlag != 's';

    static string Mode(Iface i) => !i.IsSwitchport ? "routed" : i.Cfg.Mode == SwMode.Trunk ? "trunk" : "access";

    static string VlanCol(Iface i) => !i.IsSwitchport ? "--" : i.Cfg.Mode == SwMode.Trunk ? i.Cfg.NativeVlan.ToString() : i.Cfg.AccessVlan.ToString();

    public static void IfBrief(CmdCtx c)
    {
        var d = c.Dev;
        var sb = new StringBuilder();
        var eth = d.Live.Where(i => i.Kind == IfKind.Physical).OrderBy(IosRun.SortKey).ToList();
        sb.Append("\n--------------------------------------------------------------------------------\n");
        sb.Append("Ethernet      VLAN    Type Mode   Status  Reason                   Speed     Port\nInterface                                                                    Ch #\n");
        sb.Append("--------------------------------------------------------------------------------\n");
        foreach (var i in eth)
        {
            var st = Up(i) ? "up" : "down";
            var reason = Up(i) ? "none" : Reason(i);
            sb.Append($"{Pad(i.Short, 14)}{Pad(VlanCol(i), 8)}{Pad("eth", 5)}{Pad(Mode(i), 7)}{Pad(st, 8)}{Pad(reason, 25)}{RPad(Speed(i), 9)} {(i.Cfg.ChannelGroup is int g ? g.ToString() : "--")}\n");
        }
        var pos = d.Live.Where(i => i.Kind == IfKind.PortChannel).OrderBy(i => int.Parse(i.Num)).ToList();
        if (pos.Count > 0)
        {
            sb.Append("\n--------------------------------------------------------------------------------\n");
            sb.Append("Port-channel VLAN    Type Mode   Status  Reason                    Speed   Protocol\nInterface                                                                     \n");
            sb.Append("--------------------------------------------------------------------------------\n");
            foreach (var i in pos)
            {
                var proto = i.Op.Members.Concat(d.Live.Where(m => m.Cfg.ChannelGroup?.ToString() == i.Num)).Any(m => m.Cfg.ChannelMode is ChMode.Active or ChMode.Passive) ? "lacp" : "none";
                sb.Append($"{Pad(i.Short, 13)}{Pad(VlanCol(i), 8)}{Pad("eth", 5)}{Pad(Mode(i), 7)}{Pad(i.Op.PhyUp ? "up" : "down", 8)}{Pad(i.Op.PhyUp ? "none" : Reason(i), 26)}{RPad(Speed(i), 9)}  {proto}\n");
            }
        }
        var mg = d.Live.FirstOrDefault(i => i.Kind == IfKind.Mgmt);
        if (mg != null)
        {
            sb.Append("\n---------------------------------------------------------------------------------\nPort   VRF          Status IP Address                              Speed    MTU\n---------------------------------------------------------------------------------\n");
            sb.Append($"{Pad("mgmt0", 7)}{Pad("--", 13)}{Pad(mg.Op.PhyUp ? "up" : "down", 7)}{Pad(mg.PrimaryIp?.ToString() ?? "--", 40)}{Pad(mg.Op.PhyUp ? "1000" : "--", 9)}1500\n");
        }
        var svis = d.Live.Where(i => i.Kind == IfKind.Svi).OrderBy(i => int.Parse(i.Num)).ToList();
        if (svis.Count > 0)
        {
            sb.Append("\n---------------------------------------------------------------------------------\nInterface Secondary VLAN(Type)                    Status Reason                 \n---------------------------------------------------------------------------------\n");
            foreach (var i in svis)
            {
                var reason = i.AdminDown ? "Administratively down" : i.Op.Up ? "--" : i.Op.DownReason ?? (Network.VlanActive(d, int.Parse(i.Num)) ? "VLAN/BD is down" : "VLAN/BD does not exist");
                sb.Append($"{Pad(i.Short, 10)}{Pad("--", 40)}{Pad(i.Op.Up ? "up" : "down", 7)}{reason}\n");
            }
        }
        var los = d.Live.Where(i => i.Kind == IfKind.Loopback).OrderBy(i => int.Parse(i.Num)).ToList();
        if (los.Count > 0)
        {
            sb.Append("\n--------------------------------------------------------------------------------\nInterface     Status     Description\n--------------------------------------------------------------------------------\n");
            foreach (var i in los) sb.Append($"{Pad(i.Name, 14)}{Pad(i.Op.Up ? "up" : "down", 11)}{i.Cfg.Description ?? "--"}\n");
        }
        sb.Append('\n');
        c.W(sb.ToString());
    }

    public static void IfStatus(CmdCtx c)
    {
        var d = c.Dev;
        var only = IosCli.IfOf(d, c.A.If("if"));
        var sb = new StringBuilder("\n--------------------------------------------------------------------------------\nPort          Name               Status    Vlan      Duplex  Speed   Type\n--------------------------------------------------------------------------------\n");
        foreach (var i in d.Live.Where(i => i.Kind is IfKind.Mgmt or IfKind.Physical or IfKind.PortChannel).OrderBy(i => i.Kind == IfKind.Mgmt ? 0 : i.Kind == IfKind.Physical ? 1 : 2).ThenBy(IosRun.SortKey))
        {
            if (only != null && i != only) continue;
            string st = i.AdminDown ? "disabled" : i.ErrDisabled != null ? "err-disabled" : i.Op.VpcSuspended || i.Op.ChFlag == 's' ? "suspnd" : i.Op.PhyUp ? "connected" : i.Link == null && i.Spec?.Media == null ? "sfpAbsent" : "notconnec";
            var vlan = i.Kind == IfKind.Mgmt ? "routed" : !i.IsSwitchport ? "routed" : i.Cfg.Mode == SwMode.Trunk ? "trunk" : i.Cfg.AccessVlan.ToString();
            var x = i.Transceiver ?? "";
            var type = i.Kind is IfKind.Mgmt or IfKind.PortChannel || x == "" ? "--" : x.Contains("100G") ? "100Gbase-SR4" : x.Contains("40G") ? "40Gbase-SR4" : x.Contains("25G") ? "25Gbase-SR" : x.Contains("10G") ? "10Gbase-SR" : "1000base-SX";
            var name = i.Cfg.Description ?? "--";
            if (name.Length > 18) name = name[..18];
            var dup = i.Op.PhyUp ? "full" : "auto";
            var spd = i.Op.PhyUp ? SpeedLabel(i.Kind == IfKind.PortChannel ? i.Op.Members.Where(m => m.Op.Bundled).Select(m => m.SpeedMbps).DefaultIfEmpty(1000).First() : i.SpeedMbps) : "auto";
            sb.Append($"{Pad(i.Kind == IfKind.Mgmt ? "mgmt0" : i.Short, 14)}{Pad(name, 19)}{Pad(st, 10)}{Pad(vlan, 10)}{Pad(dup, 8)}{Pad(spd, 8)}{type}\n");
        }
        c.W(sb.ToString());
    }

    public static void IfDescr(CmdCtx c)
    {
        var d = c.Dev;
        var sb = new StringBuilder("\n-------------------------------------------------------------------------------\nPort          Type   Speed   Description\n-------------------------------------------------------------------------------\n");
        sb.Append($"{Pad("mgmt0", 14)}{Pad("eth", 7)}{Pad("1000", 8)}{d.Find("mgmt0")?.Cfg.Description ?? "--"}\n");
        foreach (var i in d.Live.Where(i => i.Kind == IfKind.Physical).OrderBy(IosRun.SortKey))
            sb.Append($"{Pad(i.Short, 14)}{Pad("eth", 7)}{Pad(SpeedLabel(i.Spec?.SpeedMbps ?? 25000), 8)}{i.Cfg.Description ?? "--"}\n");
        var others = d.Live.Where(i => i.Kind is IfKind.PortChannel or IfKind.Svi or IfKind.Loopback).ToList();
        if (others.Count > 0)
        {
            sb.Append("\n-------------------------------------------------------------------------------\nInterface                Description                                            \n-------------------------------------------------------------------------------\n");
            foreach (var i in others.OrderBy(i => i.Type.Order).ThenBy(IosRun.SortKey)) sb.Append($"{Pad(i.Short, 25)}{i.Cfg.Description ?? "--"}\n");
        }
        c.W(sb.ToString());
    }

    public static void Trunk(CmdCtx c)
    {
        var d = c.Dev;
        var only = IosCli.IfOf(d, c.A.If("if"));
        var ports = Network.L2Ports(d).Where(p => p.Op.Trunk && p.Op.PhyUp && (only == null || p == only)).OrderBy(p => p.Kind == IfKind.PortChannel ? 1 : 0).ThenBy(IosRun.SortKey).ToList();
        var mem = d.Live.Where(i => i.Kind == IfKind.Physical && i.Op.Bundled && i.Op.BundledIn?.Op.Trunk == true && (only == null || i == only)).ToList();
        var all = mem.Concat(ports).OrderBy(p => p.Kind == IfKind.PortChannel ? 1 : 0).ThenBy(IosRun.SortKey).ToList();
        var sb = new StringBuilder("\n--------------------------------------------------------------------------------\nPort          Native  Status        Port\n              Vlan                  Channel\n--------------------------------------------------------------------------------\n");
        foreach (var p in all)
        {
            var lp = p.Op.BundledIn ?? p;
            sb.Append($"{Pad(p.Short, 14)}{Pad(lp.Op.OperVlan.ToString(), 8)}{Pad(p.Op.Bundled ? "trnk-bndl" : "trunking", 14)}{(p.Op.BundledIn != null ? p.Op.BundledIn.Short : "--")}\n");
        }
        sb.Append("\n-----------------------------------------------------------------------------------\nPort          Vlans Allowed on Trunk\n-----------------------------------------------------------------------------------\n");
        foreach (var p in all) sb.Append($"{Pad(p.Short, 14)}{(p.Op.BundledIn ?? p).Cfg.Allowed}\n");
        sb.Append("\n-----------------------------------------------------------------------------------\nPort          Vlans Err-disabled on Trunk\n-----------------------------------------------------------------------------------\n");
        foreach (var p in all) sb.Append($"{Pad(p.Short, 14)}none\n");
        sb.Append("\n-----------------------------------------------------------------------------------\nPort          STP Forwarding\n-----------------------------------------------------------------------------------\n");
        foreach (var p in all)
        {
            var lp = p.Op.BundledIn ?? p;
            var fwd = new VlanSet();
            foreach (var v in lp.Op.TrunkActive.Items()) if (Network.StpForwarding(lp, v)) fwd.Add(v);
            sb.Append($"{Pad(p.Short, 14)}{(fwd.IsEmpty ? "none" : fwd.ToString())}\n");
        }
        sb.Append("\n-----------------------------------------------------------------------------------\nPort          Vlans in spanning tree forwarding state and not pruned\n-----------------------------------------------------------------------------------\n");
        foreach (var p in all)
        {
            var lp = p.Op.BundledIn ?? p;
            var fwd = new VlanSet();
            foreach (var v in lp.Op.TrunkActive.Items()) if (Network.StpForwarding(lp, v)) fwd.Add(v);
            sb.Append($"{Pad(p.Short, 14)}Feature VTP is not enabled\n{Pad(p.Short, 14)}{(fwd.IsEmpty ? "none" : fwd.ToString())}\n");
        }
        c.W(sb.ToString());
    }

    static string HwLabel(Iface i) => i.Kind switch
    {
        IfKind.Mgmt => "Hardware: GigabitEthernet",
        IfKind.PortChannel => "Hardware: Port-Channel",
        IfKind.Svi => "Hardware is EtherSVI",
        IfKind.Loopback => "Hardware: Loopback",
        _ => "Hardware: 100/1000/10000/25000 Ethernet"
    };

    public static void IfDetail(CmdCtx c)
    {
        var d = c.Dev;
        var only = IosCli.IfOf(d, c.A.If("if"));
        if (c.A.If("if") != null && only == null) { c.Wl("ERROR: Invalid interface"); return; }
        var list = only != null ? new List<Iface> { only } : d.Live.Where(i => i.Kind is IfKind.Mgmt or IfKind.Physical or IfKind.PortChannel or IfKind.Svi or IfKind.Loopback)
                                                              .OrderBy(i => i.Kind == IfKind.Mgmt ? 0 : i.Kind == IfKind.Physical ? 1 : i.Kind == IfKind.PortChannel ? 2 : i.Kind == IfKind.Loopback ? 3 : 4).ThenBy(IosRun.SortKey).ToList();
        var sb = new StringBuilder();
        foreach (var i in list) sb.Append(IfDetailOne(c.Net, i));
        c.W(sb.ToString());
    }

    static string IfDetailOne(Network net, Iface i)
    {
        var sb = new StringBuilder();
        var up = i.Kind == IfKind.Svi || i.Kind == IfKind.Loopback ? i.Op.Up : Up(i);
        var flap = net.Now - (i.LastChange == default ? i.Dev.BootTime : i.LastChange);
        long inP = i.InPkts + 1200000 + Math.Abs(i.Name.GetHashCode() % 900000), outP = i.OutPkts + 2400000 + Math.Abs(i.Name.GetHashCode() % 800000);
        if (!up && i.AdminDown) { inP = 0; outP = 0; }
        switch (i.Kind)
        {
            case IfKind.Svi:
                sb.Append($"{i.Name} is {(up ? "up" : "down")}, line protocol is {(up ? "up" : "down")}, autostate {(i.Cfg.AutostateExclude ? "disabled" : "enabled")}\n");
                sb.Append($"  Hardware is EtherSVI, address is  {i.Mac}\n");
                if (i.Cfg.Description != null) sb.Append($"  Description: {i.Cfg.Description}\n");
                if (i.PrimaryIp != null) sb.Append($"  Internet Address is {i.PrimaryIp}/{i.PrimaryMask.Value.MaskLen()}\n");
                sb.Append($"  MTU {i.Mtu} bytes, BW 1000000 Kbit, DLY 10 usec,\n   reliability 255/255, txload 1/255, rxload 1/255\n  Encapsulation ARPA, loopback not set\n  Keepalive not supported\n  ARP type: ARPA\n");
                sb.Append($"  Last clearing of \"show interface\" counters {(i.CountersCleared == default || i.CountersCleared == DateTime.MinValue ? "never" : Age(net.Now - i.CountersCleared))}\n");
                sb.Append($"  L3 in Switched:\n    ucast: {inP} pkts, {inP * 412} bytes\n  L3 out Switched:\n    ucast: {outP} pkts, {outP * 388} bytes\n");
                return sb.ToString();
            case IfKind.Loopback:
                sb.Append($"{i.Name} is {(up ? "up" : "down")}\n{(up ? "" : "admin state is down\n")}  Hardware: Loopback\n");
                if (i.Cfg.Description != null) sb.Append($"  Description: {i.Cfg.Description}\n");
                if (i.PrimaryIp != null) sb.Append($"  Internet Address is {i.PrimaryIp}/{i.PrimaryMask.Value.MaskLen()}\n");
                sb.Append("  MTU 1500 bytes, BW 8000000 Kbit, DLY 5000 usec\n  reliability 255/255, txload 1/255, rxload 1/255\n  Encapsulation LOOPBACK, medium is broadcast\n  Auto-mdix is turned off\n    0 packets input 0 bytes\n    0 multicast frames 0 compressed\n    0 input errors 0 frame 0 overrun 0 fifo\n    0 packets output 0 bytes 0 underruns\n    0 output errors 0 collisions 0 fifo\n    0 out_carrier_errors\n\n");
                return sb.ToString();
        }
        sb.Append($"{(i.Kind == IfKind.Mgmt ? "mgmt0" : i.Name)} is {(up ? "up" : "down")}{(up ? "" : " (" + Reason(i) + ")")}\n");
        sb.Append($"admin state is {(i.AdminDown ? "down" : "up")},{(i.Kind == IfKind.Physical ? " Dedicated Interface" : "")}\n");
        if (i.Op.BundledIn != null || i.Cfg.ChannelGroup != null) sb.Append($"  Belongs to Po{i.Cfg.ChannelGroup}\n");
        sb.Append($"  {HwLabel(i)}, address: {i.Mac} (bia {i.Mac})\n");
        if (i.Cfg.Description != null) sb.Append($"  Description: {i.Cfg.Description}\n");
        if (!i.IsSwitchport && i.PrimaryIp != null) sb.Append($"  Internet Address is {i.PrimaryIp}/{i.PrimaryMask.Value.MaskLen()}\n");
        long bw = i.Kind == IfKind.PortChannel ? (i.Op.PhyUp ? i.SpeedMbps * 1000L : 100000L) : (i.Op.PhyUp ? i.SpeedMbps : i.Spec?.SpeedMbps ?? 1000) * 1000L;
        sb.Append($"  MTU {i.Mtu} bytes, BW {bw} Kbit , DLY 10 usec\n  reliability 255/255, txload 1/255, rxload 1/255\n  Encapsulation ARPA, medium is broadcast\n");
        if (i.Kind == IfKind.PortChannel)
        {
            sb.Append($"  Port mode is {Mode(i)}\n  {(i.Op.PhyUp ? "full-duplex, " + SpeedLabel(i.Op.Members.Where(m => m.Op.Bundled).Select(m => m.SpeedMbps).DefaultIfEmpty(1000).First()).Replace("G", " Gb/s") : "auto-duplex, auto-speed")}\n");
            sb.Append("  Input flow-control is off, output flow-control is off\n  Auto-mdix is turned off\n");
            var mem = i.Op.Members;
            sb.Append($"  Members in this channel: {string.Join(", ", mem.Select(m => m.Short))}\n");
        }
        else if (i.Kind == IfKind.Physical)
        {
            sb.Append($"  Port mode is {Mode(i)}\n");
            sb.Append(i.Op.PhyUp ? $"  full-duplex, {SpeedLabel(i.SpeedMbps).Replace("G", " Gb/s")}, media type is {SpeedLabel(i.SpeedMbps)}\n" : "  auto-duplex, auto-speed, media type is 25G\n");
            sb.Append("  Beacon is turned off\n  Auto-Negotiation is turned on  FEC mode is Auto\n  Input flow-control is off, output flow-control is off\n  Auto-mdix is turned off\n  Rate mode is dedicated\n  Switchport monitor is off \n  EtherType is 0x8100 \n  EEE (efficient-ethernet) : n/a\n    admin fec state is auto, oper fec state is off\n    admin RX CRC stomp detection state is disabled, oper RX CRC stomp detection state is disabled\n");
        }
        else sb.Append($"  {(i.Op.PhyUp ? "full-duplex, 1000 Mb/s" : "auto-duplex, auto-speed")}\n  Auto-Negotiation is turned on\n  Auto-mdix is turned on\n  EtherType is 0x0000 \n");
        sb.Append($"  Last link flapped {Flap(flap)}\n");
        sb.Append($"  Last clearing of \"show interface\" counters {(i.CountersCleared == default || i.CountersCleared == DateTime.MinValue ? "never" : Age(net.Now - i.CountersCleared))}\n");
        sb.Append($"  {i.Resets + 1} interface resets\n");
        var inRate = up ? 1232 + Math.Abs(i.Name.GetHashCode() % 50000) : 0;
        var outRate = up ? 3456 + Math.Abs(i.Name.GetHashCode() % 70000) : 0;
        sb.Append($"  Load-Interval #1: 30 seconds\n    30 seconds input rate {inRate} bits/sec, {inRate / 800} packets/sec\n    30 seconds output rate {outRate} bits/sec, {outRate / 800} packets/sec\n");
        sb.Append($"    input rate {inRate / 1000.0:0.##} Kbps, {inRate / 800} pps; output rate {outRate / 1000.0:0.##} Kbps, {outRate / 800} pps\n");
        sb.Append($"  Load-Interval #2: 5 minute (300 seconds)\n    300 seconds input rate {inRate} bits/sec, {inRate / 800} packets/sec\n    300 seconds output rate {outRate} bits/sec, {outRate / 800} packets/sec\n");
        sb.Append($"    input rate {inRate / 1000.0:0.##} Kbps, {inRate / 800} pps; output rate {outRate / 1000.0:0.##} Kbps, {outRate / 800} pps\n");
        sb.Append($"  RX\n    {inP - i.InBcast - 4000} unicast packets  {i.InMcast + 3800} multicast packets  {i.InBcast + 200} broadcast packets\n    {inP} input packets  {inP * 420} bytes\n    0 jumbo packets  0 storm suppression bytes\n    0 runts  0 giants  {i.Crc} CRC  0 no buffer\n    {i.InErrors} input error  0 short frame  0 overrun   0 underrun  0 ignored\n    0 watchdog  0 bad etype drop  0 bad proto drop  0 if down drop\n    0 input with dribble  0 input discard\n    0 Rx pause\n");
        sb.Append($"  TX\n    {outP - 9000} unicast packets  {i.OutMcast + 8600} multicast packets  {i.OutBcast + 400} broadcast packets\n    {outP} output packets  {outP * 395} bytes\n    0 jumbo packets\n    0 output error  0 collision  0 deferred  0 late collision\n    0 lost carrier  0 no carrier  0 babble  0 output discard\n    0 Tx pause\n\n");
        return sb.ToString();
    }

    static string Flap(TimeSpan t)
    {
        if (t.TotalHours < 24) return $"{(int)t.TotalHours:D2}:{t.Minutes:D2}:{t.Seconds:D2}";
        int w = t.Days / 7, dd = t.Days % 7;
        return w > 0 ? $"{w}week(s) {dd}day(s)" : $"{t.Days}d{t.Hours:D2}h";
    }

    public static void IfCounters(CmdCtx c)
    {
        var d = c.Dev;
        var only = IosCli.IfOf(d, c.A.If("if"));
        var list = d.Live.Where(i => (i.Kind is IfKind.Mgmt or IfKind.Physical or IfKind.PortChannel) && (only == null || i == only)).OrderBy(i => i.Kind == IfKind.Mgmt ? 0 : i.Kind == IfKind.Physical ? 1 : 2).ThenBy(IosRun.SortKey).ToList();
        var sb = new StringBuilder("\n----------------------------------------------------------------------------------\nPort                                     InOctets                      InUcastPkts\n----------------------------------------------------------------------------------\n");
        foreach (var i in list) sb.Append($"{Pad(i.Kind == IfKind.Mgmt ? "mgmt0" : i.Short, 20)}{RPad(i.InBytes, 29)}{RPad(i.InPkts, 33)}\n");
        sb.Append("\n----------------------------------------------------------------------------------\nPort                                    OutOctets                     OutUcastPkts\n----------------------------------------------------------------------------------\n");
        foreach (var i in list) sb.Append($"{Pad(i.Kind == IfKind.Mgmt ? "mgmt0" : i.Short, 20)}{RPad(i.OutBytes, 29)}{RPad(i.OutPkts, 33)}\n");
        c.W(sb.ToString());
    }

    public static void IpIntBrief(CmdCtx c)
    {
        var d = c.Dev;
        var vrfs = c.A.Has("all") ? new[] { "" }.Concat(d.Cfg.Vrfs.Keys).Distinct().ToList() : new List<string> { c.A.Str("vrf") is string v && v != "default" ? v : "" };
        var sb = new StringBuilder();
        foreach (var vrf in vrfs)
        {
            var list = d.Live.Where(i => i.Vrf == vrf && i.PrimaryIp != null && !i.IsSwitchport).OrderBy(i => i.Kind == IfKind.Svi ? 0 : i.Kind == IfKind.Loopback ? 1 : i.Kind == IfKind.PortChannel ? 2 : i.Kind == IfKind.Physical ? 3 : 4).ThenBy(IosRun.SortKey).ToList();
            int id = vrf == "" ? 1 : vrf == "management" ? 2 : 3 + d.Cfg.Vrfs.Keys.ToList().IndexOf(vrf);
            sb.Append($"\nIP Interface Status for VRF \"{(vrf == "" ? "default" : vrf)}\"({id})\n");
            sb.Append("Interface            IP Address      Interface Status\n");
            foreach (var i in list)
            {
                var name = i.Kind == IfKind.Mgmt ? "mgmt0" : i.Short;
                var st = $"protocol-{(i.Op.Up ? "up" : "down")}/link-{(i.Kind is IfKind.Svi or IfKind.Loopback ? (i.Op.PhyUp ? "up" : "down") : (i.Op.PhyUp ? "up" : "down"))}/admin-{(i.AdminDown ? "down" : "up")}";
                sb.Append($"{Pad(name, 21)}{Pad(i.PrimaryIp.ToString(), 16)}{st}       \n");
            }
        }
        c.W(sb.ToString());
    }

    public static void IpInt(CmdCtx c)
    {
        var d = c.Dev;
        var only = IosCli.IfOf(d, c.A.If("if"));
        var vrf = c.A.Str("vrf") is string v && v != "default" ? v : "";
        var list = d.Live.Where(i => i.PrimaryIp != null && (only != null ? i == only : i.Vrf == vrf)).OrderBy(i => i.Type.Order).ThenBy(IosRun.SortKey).ToList();
        var sb = new StringBuilder();
        foreach (var i in list)
        {
            sb.Append($"IP Interface Status for VRF \"{(i.Vrf == "" ? "default" : i.Vrf)}\"\n");
            sb.Append($"{i.Name}, Interface status: protocol-{(i.Op.Up ? "up" : "down")}/link-{(i.Op.PhyUp ? "up" : "down")}/admin-{(i.AdminDown ? "down" : "up")}, iod: {40 + i.PortIndex},\n");
            sb.Append($"  IP address: {i.PrimaryIp}, IP subnet: {i.PrimaryNet} route-preference: 0, tag: 0 \n");
            foreach (var s in i.Cfg.Secondaries) sb.Append($"  IP address: {s.Addr}, IP subnet: {Pfx.FromMask(s.Addr, s.Mask)} secondary route-preference: 0, tag: 0 \n");
            sb.Append($"  IP broadcast address: 255.255.255.255\n  IP multicast groups locally joined: \n      224.0.0.2  224.0.0.5  224.0.0.6  224.0.0.102  \n  IP MTU: {i.Mtu} bytes (using link MTU)\n  IP primary address route-preference: 0, tag: 0\n");
            sb.Append($"  IP unnumbered interface (loopback): none\n  IP proxy ARP : disabled\n  IP Local Proxy ARP : disabled\n  IP multicast routing: disabled\n  IP icmp redirects: {(i.Cfg.IpRedirects ? "enabled" : "disabled")}\n  IP directed-broadcast: disabled \n  IP Forwarding: disabled \n  IP icmp unreachables (except port): disabled\n  IP icmp port-unreachable: enabled\n  IP unicast reverse path forwarding: none\n  IP load sharing: none \n");
            sb.Append($"  IP interface statistics last reset: never\n  IP interface software stats: (sent/received/forwarded/originated/consumed)\n    Unicast packets    : {i.OutPkts}/{i.InPkts}/0/{i.OutPkts}/{i.InPkts}\n");
            sb.Append($"  WCCP Redirect outbound: disabled\n  WCCP Redirect inbound: disabled\n  WCCP Redirect exclude: disabled\n\n");
        }
        c.W(sb.ToString());
    }
}
