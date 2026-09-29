namespace CiscoSim.Engine;

/// <summary>IOS XE のコマンド定義(モードごとの構文木)。</summary>
public static partial class IosCli
{
    public static readonly Dictionary<string, Grammar> Grammars = new();
    public static readonly Grammar PipeGrammar = new("pipe");

    static IosCli()
    {
        foreach (var m in new[] { "user", "priv", "config", "if", "if-range", "subif", "line", "vlan", "ospf", "bgp", "bgp-af", "std-nacl", "ext-nacl", "route-map", "dhcp", "track", "ip-sla", "ip-sla-echo", "cmap", "pmap", "pmap-c", "vrf", "vrf-af", "tacacs", "aaa-grp" })
            Grammars[m] = new Grammar(m);
        KeywordHelp();
        BuildPipe();
        BuildExec();
        BuildGlobal();
        BuildIface();
        BuildRouting();
        BuildSecurity();
        BuildServices();
        BuildSubmodeCommon();
        BuildNx();
        BuildAsa();
    }

    static Grammar G(string m) => Grammars[m];

    /// <summary>複数モードに同じコマンドを登録する。</summary>
    static void Many(IEnumerable<string> modes, string pattern, Action<CmdCtx> run, bool hidden = false)
    {
        foreach (var m in modes) G(m).Add(pattern, run, hidden);
    }
    static void ManyCfg(IEnumerable<string> modes, string pattern, Action<CmdCtx> run, string noPattern = null)
    {
        foreach (var m in modes) G(m).Cfg(pattern, run, noPattern);
    }
    static void H(string mode, string path, string help) => G(mode).H(path, help);
    static void HMany(IEnumerable<string> modes, string path, string help) { foreach (var m in modes) G(m).H(path, help); }

    static readonly string[] IfModes = { "if", "if-range", "subif" };
    static readonly string[] ExecModes = { "user", "priv" };

    /// <summary>インターフェース設定モードの対象すべてに適用する。</summary>
    static void ForIfs(CmdCtx c, Action<Iface> a)
    {
        foreach (var i in c.S.Ifs.ToList()) a(i);
    }

    /// <summary>Port-channel に入れた設定を、メンバー・ポートにも反映する(IOS の動作)。</summary>
    static void ForIfsAndMembers(CmdCtx c, Action<Iface> a)
    {
        foreach (var i in c.S.Ifs.ToList())
        {
            a(i);
            if (i.Kind == IfKind.PortChannel)
                foreach (var m in i.Dev.Ifaces.Where(x => x.Exists && x.Cfg.ChannelGroup?.ToString() == i.Num)) a(m);
        }
    }

    static void KeywordHelp()
    {
        var k = Grammar.KwHelp;
        k["no"] = "Negate a command or set its defaults";
        k["default"] = "Set a command to its defaults";
        k["do"] = "To run exec commands in config mode";
        k["exit"] = "Exit from configure mode";
        k["end"] = "Exit from configure mode";
        k["description"] = "Interface specific description";
        k["shutdown"] = "Shutdown the selected interface";
        k["show"] = "Show running system information";
        k["ping"] = "Send echo messages";
        k["traceroute"] = "Trace route to destination";
        k["vrf"] = "VRF instance";
        k["source"] = "specify source address or name";
        k["repeat"] = "specify repeat count";
        k["size"] = "specify datagram size";
        k["timeout"] = "specify timeout interval";
        k["df-bit"] = "enable do not fragment bit in IP header";
        k["interface"] = "Select an interface to configure";
        k["vlan"] = "VLAN commands";
        k["ip"] = "Global IP configuration subcommands";
        k["in"] = "inbound packets";
        k["out"] = "outbound packets";
        k["secondary"] = "Make this IP address a secondary address";
        k["permit"] = "Specify packets to forward";
        k["deny"] = "Specify packets to reject";
        k["remark"] = "Access list entry comment";
        k["any"] = "Any source host";
        k["host"] = "A single host address";
        k["log"] = "Log matches against this entry";
        k["log-input"] = "Log matches against this entry, including input interface";
        k["eq"] = "Match only packets on a given port number";
        k["neq"] = "Match only packets not on a given port number";
        k["gt"] = "Match only packets with a greater port number";
        k["lt"] = "Match only packets with a lower port number";
        k["range"] = "Match only packets in the range of port numbers";
        k["established"] = "Match established connections";
        k["tcp"] = "Transmission Control Protocol";
        k["udp"] = "User Datagram Protocol";
        k["icmp"] = "Internet Control Message Protocol";
        k["ospf"] = "OSPF routing protocol";
        k["gre"] = "Cisco's GRE tunneling";
        k["esp"] = "Encapsulation Security Payload";
        k["ahp"] = "Authentication Header Protocol";
        k["eigrp"] = "Cisco's EIGRP routing protocol";
        k["pim"] = "Protocol Independent Multicast";
        k["bgp"] = "Border Gateway Protocol (BGP)";
        k["static"] = "Static routes";
        k["connected"] = "Connected";
        k["summary"] = "Summary";
        k["detail"] = "Detailed information";
        k["brief"] = "Brief summary";
        k["all"] = "All";
        k["priority"] = "Priority";
        k["preempt"] = "Overthrow lower priority Active routers";
        k["track"] = "Priority tracking";
        k["metric"] = "Metric for redistributed routes";
        k["metric-type"] = "OSPF/IS-IS exterior metric type for redistributed routes";
        k["route-map"] = "Route map reference";
        k["subnets"] = "Consider subnets for redistribution into OSPF";
        k["area"] = "Set the OSPF area ID";
        k["mask"] = "Network mask";
        k["prefix-list"] = "Filter prefixes in routing updates";
        k["access-list"] = "Add an access list entry";
        k["remote-as"] = "Specify a BGP neighbor";
        k["password"] = "Set a password";
        k["secret"] = "Specify the secret for the user";
        k["privilege"] = "Set user privilege level";
        k["level"] = "Set exec level password";
        k["terminal"] = "Set terminal line parameters";
        k["length"] = "Set number of lines on a screen";
        k["width"] = "Set width of the display terminal";
        k["monitor"] = "Copy debug output to the current terminal line";
    }

    static void BuildPipe()
    {
        var p = PipeGrammar;
        p.Add("append LINE", _ => { });
        p.Add("begin LINE", _ => { });
        p.Add("count [LINE]", _ => { });
        p.Add("exclude LINE", _ => { });
        p.Add("format LINE", _ => { });
        p.Add("include LINE", _ => { });
        p.Add("redirect LINE", _ => { });
        p.Add("section LINE", _ => { });
        p.Add("tee LINE", _ => { });
        p.H("append", "Append redirected output to URL (URLs supporting append operation only)");
        p.H("begin", "Begin with the line that matches");
        p.H("count", "Count number of lines which match regular expression");
        p.H("exclude", "Exclude lines that match");
        p.H("format", "Format the output using the specified spec file");
        p.H("include", "Include lines that match");
        p.H("redirect", "Redirect output to URL");
        p.H("section", "Filter a section of output");
        p.H("tee", "Copy output to URL");
        foreach (var kw in new[] { "begin", "count", "exclude", "include", "section" }) p.H(kw + " LINE", "Regular Expression");
    }

    /// <summary>サブモード共通(exit / end / no)。</summary>
    static void BuildSubmodeCommon()
    {
        foreach (var m in Grammars.Keys.Where(k => k is not ("user" or "priv")))
        {
            var g = G(m);
            g.Add("exit", c => { c.S.Exit(); c.ConfigChanged = false; });
            g.Add("end", c => { c.S.EndConfig(); c.ConfigChanged = false; }, hidden: true);
            g.Add("do LINE", _ => { });
            g.H("exit", m switch
            {
                "config" => "Exit from configure mode",
                "if" or "if-range" or "subif" => "Exit from interface configuration mode",
                "line" => "Exit from line configuration mode",
                "vlan" => "Apply changes, bump revision number, and exit mode",
                "ospf" or "bgp" => "Exit from routing protocol configuration mode",
                "std-nacl" or "ext-nacl" => "Exit from access-list configuration mode",
                "route-map" => "Exit from route-map configuration mode",
                "dhcp" => "Exit from DHCP pool configuration mode",
                _ => "Exit from the current mode"
            });
        }
        G("bgp-af").Add("exit-address-family", c => { c.S.Exit(); c.ConfigChanged = false; });
        G("bgp-af").H("exit-address-family", "Exit from Address Family configuration mode");
        G("vrf-af").Add("exit-address-family", c => { c.S.Exit(); c.ConfigChanged = false; });
    }

    // ===================== 共通の小道具 =====================

    public static string Ord(int n) => n.ToString();

    /// <summary>インターフェースを探す(存在しなければ null)。</summary>
    public static Iface IfOf(Device d, IfRef r) => r?.Existing ?? (r == null ? null : d.Find(r.Canonical));

    /// <summary>重複する IP サブネットがあればエラー文字列。</summary>
    static string OverlapCheck(Iface me, Ip ip, Ip mask)
    {
        var p = Pfx.FromMask(ip, mask);
        foreach (var i in me.Dev.Live)
        {
            if (i == me || i.Vrf != me.Vrf) continue;
            foreach (var (a, m) in i.Addresses())
            {
                var q = Pfx.FromMask(a, m);
                if (q.Contains(p.Net) || p.Contains(q.Net))
                {
                    if (i.AdminDown) return $"% {p.Net} overlaps with {i.Name}";
                    return $"% {p.Net} overlaps with {i.Name}";
                }
            }
        }
        return null;
    }
}
