using System.Text;

namespace CiscoSim.Engine;

/// <summary>
/// ACL のエントリ(permit/deny 以降)の構文。送信元・宛先・ポートの組合せが多いので、
/// 節を共有する有向グラフとして組み立て、? ヘルプは IOS と同じ候補を出す。
/// </summary>
public static class AclSyntax
{
    public static readonly Dictionary<string, int> TcpPorts = new()
    {
        ["bgp"] = 179, ["chargen"] = 19, ["cmd"] = 514, ["daytime"] = 13, ["discard"] = 9, ["domain"] = 53, ["echo"] = 7, ["exec"] = 512,
        ["finger"] = 79, ["ftp"] = 21, ["ftp-data"] = 20, ["gopher"] = 70, ["hostname"] = 101, ["ident"] = 113, ["irc"] = 194, ["klogin"] = 543,
        ["kshell"] = 544, ["login"] = 513, ["lpd"] = 515, ["msrpc"] = 135, ["nntp"] = 119, ["pim-auto-rp"] = 496, ["pop2"] = 109, ["pop3"] = 110,
        ["smtp"] = 25, ["sunrpc"] = 111, ["tacacs"] = 49, ["talk"] = 517, ["telnet"] = 23, ["time"] = 37, ["uucp"] = 540, ["whois"] = 43, ["www"] = 80,
    };
    public static readonly Dictionary<string, int> UdpPorts = new()
    {
        ["biff"] = 512, ["bootpc"] = 68, ["bootps"] = 67, ["discard"] = 9, ["dnsix"] = 195, ["domain"] = 53, ["echo"] = 7, ["isakmp"] = 500,
        ["mobile-ip"] = 434, ["nameserver"] = 42, ["netbios-dgm"] = 138, ["netbios-ns"] = 137, ["netbios-ss"] = 139, ["non500-isakmp"] = 4500,
        ["ntp"] = 123, ["pim-auto-rp"] = 496, ["rip"] = 520, ["snmp"] = 161, ["snmptrap"] = 162, ["sunrpc"] = 111, ["syslog"] = 514,
        ["tacacs"] = 49, ["talk"] = 517, ["tftp"] = 69, ["time"] = 37, ["who"] = 513, ["xdmcp"] = 177,
    };
    static readonly Dictionary<string, string> PortHelp = new()
    {
        ["bgp"] = "Border Gateway Protocol (179)", ["domain"] = "Domain Name Service (53)", ["ftp"] = "File Transfer Protocol (21)", ["ftp-data"] = "FTP data connections (20)",
        ["pop3"] = "Post Office Protocol v3 (110)", ["smtp"] = "Simple Mail Transport Protocol (25)", ["tacacs"] = "TAC Access Control System (49)", ["telnet"] = "Telnet (23)",
        ["www"] = "World Wide Web (HTTP, 80)", ["bootpc"] = "Bootstrap Protocol (BOOTP) client (68)", ["bootps"] = "Bootstrap Protocol (BOOTP) server (67)", ["ntp"] = "Network Time Protocol (123)",
        ["snmp"] = "Simple Network Management Protocol (161)", ["snmptrap"] = "SNMP Traps (162)", ["syslog"] = "System Logger (514)", ["tftp"] = "Trivial File Transfer Protocol (69)",
        ["isakmp"] = "Internet Security Association and Key Management Protocol (500)", ["non500-isakmp"] = "Internet Security Association and Key Management Protocol (4500)",
    };
    public static readonly Dictionary<string, (int Type, int? Code)> IcmpNames = new()
    {
        ["administratively-prohibited"] = (3, 13), ["echo"] = (8, null), ["echo-reply"] = (0, null), ["host-unreachable"] = (3, 1), ["net-unreachable"] = (3, 0),
        ["packet-too-big"] = (3, 4), ["port-unreachable"] = (3, 3), ["redirect"] = (5, null), ["time-exceeded"] = (11, null), ["ttl-exceeded"] = (11, 0),
        ["traceroute"] = (30, null), ["unreachable"] = (3, null), ["parameter-problem"] = (12, null), ["source-quench"] = (4, null), ["timestamp-request"] = (13, null), ["timestamp-reply"] = (14, null),
    };

    public static readonly Grammar Std = BuildStd();
    public static readonly Grammar Ip = BuildExt("ip");
    public static readonly Grammar Tcp = BuildExt("tcp");
    public static readonly Grammar Udp = BuildExt("udp");
    public static readonly Grammar Icmp = BuildExt("icmp");

    /// <summary>ハンドラー(登録時に差し替える)。</summary>
    public static Action<CmdCtx> OnEntry;

    static void Run(CmdCtx c) => OnEntry?.Invoke(c);

    static Grammar BuildStd()
    {
        var g = new Grammar("acl-std");
        g.Add("{any:src_any|host:src_host A.B.C.D:srch|A.B.C.D:srca [A.B.C.D:srcw]} [log]", Run);
        g.NodeHelp("any", "Any source host");
        g.NodeHelp("host", "A single host address");
        g.NodeHelp("host A.B.C.D", "Host address");
        g.NodeHelp("A.B.C.D", "Address to match");
        g.NodeHelp("A.B.C.D A.B.C.D", "Wildcard bits");
        g.NodeHelp("any log", "Log matches against this entry");
        return g;
    }

    static GNode N(TK k, string text, string name, string help, long min = 0, long max = 0) => new() { Kind = k, Text = text, Name = name, HelpText = help, Min = min, Max = max, Path = text };

    static void Term(GNode n) => n.Cmd = new CmdDef { Run = Run, Pattern = "acl" };

    static Grammar BuildExt(string proto)
    {
        var def = new CmdDef { Run = Run, Pattern = "acl" };
        // --- 末尾のオプション ---
        var log = N(TK.Kw, "log", "log", "Log matches against this entry"); log.Cmd = def;
        var logi = N(TK.Kw, "log-input", "logi", "Log matches against this entry, including input interface"); logi.Cmd = def;
        var dscpW = N(TK.Word, "WORD", "dscp", "Differentiated services codepoint value"); dscpW.Cmd = def;
        var dscp = N(TK.Kw, "dscp", "dscpkw", "Match packets with given dscp value");
        dscp.Kids.Add(dscpW);
        dscpW.Kids.AddRange(new[] { log, logi });
        var opts = new List<GNode> { dscp, log, logi };

        List<GNode> tail = new(opts);
        if (proto == "tcp")
        {
            var est = N(TK.Kw, "established", "est", "Match established connections"); est.Cmd = def;
            est.Kids = opts;
            tail = new List<GNode>(opts) { est };
        }
        List<GNode> afterDst = new(tail);
        if (proto is "tcp" or "udp") afterDst.AddRange(PortOps(proto, "d", tail, def));
        if (proto == "icmp")
        {
            var codeN = N(TK.Int, "<0-255>", "icmpc", "ICMP message code", 0, 255); codeN.Cmd = def; codeN.Kids = tail;
            var typeN = N(TK.Int, "<0-255>", "icmpn", "ICMP message type", 0, 255); typeN.Cmd = def; typeN.Kids = new List<GNode>(tail) { codeN };
            afterDst.Add(typeN);
            foreach (var kv in IcmpNames.OrderBy(k => k.Key))
            {
                var kn = N(TK.Kw, kv.Key, "icmpt", IcmpHelp(kv.Key)); kn.Cmd = def; kn.Kids = tail;
                afterDst.Add(kn);
            }
        }
        var dsts = Endpoint("dst", "Destination", afterDst, def, terminal: true);
        List<GNode> afterSrc = new(dsts);
        if (proto is "tcp" or "udp") afterSrc.AddRange(PortOps(proto, "s", dsts, null));
        var srcs = Endpoint("src", "Source", afterSrc, def, terminal: false);
        var g = new Grammar("acl-" + proto);
        g.Root.Kids = srcs;
        return g;
    }

    static string IcmpHelp(string n) => n switch
    {
        "echo" => "Echo (ping)",
        "echo-reply" => "Echo reply",
        "unreachable" => "All unreachables",
        "time-exceeded" => "All time exceededs",
        "ttl-exceeded" => "TTL exceeded",
        "port-unreachable" => "Port unreachable",
        "host-unreachable" => "Host unreachable",
        "net-unreachable" => "Net unreachable",
        "administratively-prohibited" => "Administratively prohibited",
        "packet-too-big" => "Fragmentation needed and DF set",
        "redirect" => "All redirects",
        "traceroute" => "Traceroute",
        _ => n
    };

    static List<GNode> Endpoint(string pfx, string label, List<GNode> next, CmdDef def, bool terminal)
    {
        var any = N(TK.Kw, "any", pfx + "_any", $"Any {label.ToLowerInvariant()} host");
        var host = N(TK.Kw, "host", pfx + "_host", $"A single {label.ToLowerInvariant()} host");
        var hostIp = N(TK.Ip, "A.B.C.D", pfx + "h", $"{label} address");
        var addr = N(TK.Ip, "A.B.C.D", pfx + "a", $"{label} address");
        var wild = N(TK.Ip, "A.B.C.D", pfx + "w", $"{label} wildcard bits");
        host.Kids.Add(hostIp);
        addr.Kids.Add(wild);
        foreach (var n in new[] { any, hostIp, wild })
        {
            n.Kids = next;
            if (terminal) n.Cmd = def;
        }
        return new List<GNode> { addr, any, host };
    }

    static List<GNode> PortOps(string proto, string pfx, List<GNode> next, CmdDef def)
    {
        var res = new List<GNode>();
        var names = proto == "tcp" ? TcpPorts : UdpPorts;
        foreach (var (op, help) in new[] { ("eq", "Match only packets on a given port number"), ("gt", "Match only packets with a greater port number"), ("lt", "Match only packets with a lower port number"), ("neq", "Match only packets not on a given port number") })
        {
            var opn = N(TK.Kw, op, pfx + "op", help);
            var num = N(TK.Int, "<0-65535>", pfx + "p", "Port number", 0, 65535);
            num.Kids = next; if (def != null) num.Cmd = def;
            opn.Kids.Add(num);
            foreach (var kv in names.OrderBy(k => k.Key))
            {
                var kn = N(TK.Kw, kv.Key, pfx + "pn", PortHelp.GetValueOrDefault(kv.Key) ?? $"{kv.Key} ({kv.Value})");
                kn.Kids = next; if (def != null) kn.Cmd = def;
                opn.Kids.Add(kn);
            }
            res.Add(opn);
        }
        var range = N(TK.Kw, "range", pfx + "range", "Match only packets in the range of port numbers");
        var r1 = N(TK.Int, "<0-65535>", pfx + "r1", "Port number", 0, 65535);
        var r2 = N(TK.Int, "<0-65535>", pfx + "r2", "Port number", 0, 65535);
        range.Kids.Add(r1); r1.Kids.Add(r2); r2.Kids = next; if (def != null) r2.Cmd = def;
        res.Add(range);
        return res;
    }

    /// <summary>解析結果から ACE を組み立てる。</summary>
    public static Ace ToAce(Args a, string action, string proto)
    {
        var e = new Ace { Action = action, Proto = proto };
        Ip? srca = null, srcw = null, dsta = null, dstw = null;
        foreach (var t in a.Toks)
        {
            switch (t.Node.Name)
            {
                case "src_any": e.Src = WildAddr.Any; break;
                case "srch": e.Src = WildAddr.Host((Ip)t.Value); break;
                case "srca": srca = (Ip)t.Value; break;
                case "srcw": srcw = (Ip)t.Value; break;
                case "dst_any": e.Dst = WildAddr.Any; break;
                case "dsth": e.Dst = WildAddr.Host((Ip)t.Value); break;
                case "dsta": dsta = (Ip)t.Value; break;
                case "dstw": dstw = (Ip)t.Value; break;
                case "sop": e.SrcPort = new PortOp { Op = t.Node.Text }; break;
                case "dop": e.DstPort = new PortOp { Op = t.Node.Text }; break;
                case "sp": e.SrcPort.P1 = (int)(long)t.Value; break;
                case "dp": e.DstPort.P1 = (int)(long)t.Value; break;
                case "spn": e.SrcPort.P1 = PortNum(proto, t.Node.Text); break;
                case "dpn": e.DstPort.P1 = PortNum(proto, t.Node.Text); break;
                case "srange": e.SrcPort = new PortOp { Op = "range" }; break;
                case "drange": e.DstPort = new PortOp { Op = "range" }; break;
                case "sr1": e.SrcPort.P1 = (int)(long)t.Value; break;
                case "sr2": e.SrcPort.P2 = (int)(long)t.Value; break;
                case "dr1": e.DstPort.P1 = (int)(long)t.Value; break;
                case "dr2": e.DstPort.P2 = (int)(long)t.Value; break;
                case "est": e.Established = true; break;
                case "log": e.Log = true; break;
                case "logi": e.LogInput = true; break;
                case "dscp": e.Dscp = t.Raw; break;
                case "icmpt": { var (ty, co) = IcmpNames[t.Node.Text]; e.IcmpType = ty; e.IcmpCode = co; e.IcmpName = t.Node.Text; break; }
                case "icmpn": e.IcmpType = (int)(long)t.Value; break;
                case "icmpc": e.IcmpCode = (int)(long)t.Value; break;
            }
        }
        if (srca != null) e.Src = srcw != null ? new WildAddr(srca.Value, srcw.Value) : WildAddr.Host(srca.Value);
        if (dsta != null) e.Dst = new WildAddr(dsta.Value, dstw ?? Engine.Ip.Zero);
        return e;
    }

    static int PortNum(string proto, string name) => (proto == "udp" ? UdpPorts : TcpPorts).TryGetValue(name, out var p) ? p : 0;

    public static string PortName(string proto, int port)
    {
        var d = proto == "udp" ? UdpPorts : proto == "tcp" ? TcpPorts : null;
        if (d == null) return port.ToString();
        var n = d.FirstOrDefault(kv => kv.Value == port && kv.Key is not ("cmd" or "exec" or "login" or "who" or "biff" or "nameserver"));
        return n.Key ?? port.ToString();
    }

    static string Addr(WildAddr w) => w.IsAny ? "any" : w.IsHost ? "host " + w.Addr : $"{w.Addr} {w.Wild}";

    static string Port(string proto, PortOp p) => p == null ? "" : p.Op == "range" ? $" range {PortName(proto, p.P1)} {PortName(proto, p.P2)}" : $" {p.Op} {PortName(proto, p.P1)}";

    /// <summary>running-config での表記(permit 以降)。</summary>
    public static string Text(Ace e, bool standard)
    {
        if (e.Action == "remark") return "remark " + e.Remark;
        var sb = new StringBuilder(e.Action);
        if (standard)
        {
            sb.Append(' ').Append(e.Src.IsAny ? "any" : e.Src.IsHost ? e.Src.Addr.ToString() : $"{e.Src.Addr} {e.Src.Wild}");
            if (e.Log) sb.Append(" log");
            return sb.ToString();
        }
        sb.Append(' ').Append(e.Proto).Append(' ').Append(Addr(e.Src)).Append(Port(e.Proto, e.SrcPort));
        sb.Append(' ').Append(Addr(e.Dst)).Append(Port(e.Proto, e.DstPort));
        if (e.IcmpName != null) sb.Append(' ').Append(e.IcmpName);
        else if (e.IcmpType != null) { sb.Append(' ').Append(e.IcmpType); if (e.IcmpCode != null) sb.Append(' ').Append(e.IcmpCode); }
        if (e.Established) sb.Append(" established");
        if (e.Dscp != null) sb.Append(" dscp ").Append(e.Dscp);
        if (e.Log) sb.Append(" log");
        if (e.LogInput) sb.Append(" log-input");
        return sb.ToString();
    }

    /// <summary>show access-lists での表記。</summary>
    public static string ShowText(Ace e, bool standard)
    {
        if (e.Action == "remark") return null;
        string body;
        if (standard)
        {
            body = e.Action + " " + (e.Src.IsAny ? "any" : e.Src.IsHost ? e.Src.Addr.ToString() : $"{e.Src.Addr}, wildcard bits {e.Src.Wild}");
            if (e.Log) body += " log";
        }
        else body = Text(e, false);
        if (e.Hits > 0) body += $" ({e.Hits} match{(e.Hits == 1 ? "" : "es")})";
        return body;
    }

    /// <summary>パケットが ACE に一致するか。</summary>
    public static bool Match(Ace e, bool standard, Packet p)
    {
        if (e.Action == "remark" || e.Inactive) return false;
        if (!e.Src.Matches(p.Src)) return false;
        if (standard) return true;
        if (!e.Dst.Matches(p.Dst)) return false;
        switch (e.Proto)
        {
            case "ip": break;
            case "tcp": if (p.Proto != "tcp") return false; break;
            case "udp": if (p.Proto != "udp") return false; break;
            case "icmp": if (p.Proto != "icmp") return false; break;
            case "ospf": if (p.Proto != "ospf") return false; break;
            case "gre": if (p.Proto != "gre") return false; break;
            case "esp": if (p.Proto != "esp") return false; break;
            case "eigrp": if (p.Proto != "eigrp") return false; break;
            case "pim": if (p.Proto != "pim") return false; break;
            default:
                if (int.TryParse(e.Proto, out var pn) && pn != p.ProtoNum) return false;
                break;
        }
        if (e.SrcPort != null && (p.Proto is not ("tcp" or "udp") || !e.SrcPort.Matches(p.SPort))) return false;
        if (e.DstPort != null && (p.Proto is not ("tcp" or "udp") || !e.DstPort.Matches(p.DPort))) return false;
        if (e.Established && !(p.Proto == "tcp" && p.TcpAckOrRst)) return false;
        if (e.IcmpType != null && (p.Proto != "icmp" || p.IcmpType != e.IcmpType || e.IcmpCode != null && p.IcmpCode != e.IcmpCode)) return false;
        return true;
    }
}
