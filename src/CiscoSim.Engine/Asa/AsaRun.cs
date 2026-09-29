using System.Security.Cryptography;
using System.Text;

namespace CiscoSim.Engine;

/// <summary>ASA の ACE の表記(show running-config / show access-list 共通)。</summary>
public static class AsaCli
{
    public static string Addr(WildAddr w, string obj, AsaConfig a)
    {
        if (obj != null) return (a != null && a.Groups.ContainsKey(obj) ? "object-group " : "object ") + obj;
        if (w.Wild == Ip.Broadcast) return "any";
        if (w.Wild.V == 0) return "host " + w.Addr;
        return $"{w.Addr} {new Ip(~w.Wild.V)}";
    }

    static readonly Dictionary<int, string> PortName = new()
    {
        [80] = "www", [443] = "https", [22] = "ssh", [23] = "telnet", [53] = "domain", [21] = "ftp", [25] = "smtp", [123] = "ntp", [161] = "snmp", [514] = "syslog", [389] = "ldap", [636] = "ldaps", [3389] = "3389", [69] = "tftp", [110] = "pop3", [143] = "imap4"
    };

    public static string Port(PortOp p) => p.Op == "range" ? $"range {Pn(p.P1)} {Pn(p.P2)}" : $"{p.Op} {Pn(p.P1)}";
    static string Pn(int n) => PortName.TryGetValue(n, out var s) ? s : n.ToString();

    public static string AceText(Ace e, AsaConfig a = null)
    {
        if (e.Action == "remark") return "remark " + e.Remark;
        var sb = new StringBuilder($"extended {e.Action} ");
        sb.Append(e.SvcObj != null ? "object-group " + e.SvcObj : e.Proto);
        sb.Append(' ').Append(Addr(e.Src, e.SrcObj, a));
        if (e.SrcPort != null) sb.Append(' ').Append(Port(e.SrcPort));
        sb.Append(' ').Append(Addr(e.Dst, e.DstObj, a));
        if (e.DstPort != null) sb.Append(' ').Append(Port(e.DstPort));
        if (e.IcmpName != null) sb.Append(' ').Append(e.IcmpName);
        if (e.Log) sb.Append(" log");
        if (e.Inactive) sb.Append(" inactive");
        return sb.ToString();
    }

    /// <summary>ACE ごとの 8 桁のハッシュ(show access-list の末尾)。内容から決まる。</summary>
    public static string Hash(string s)
    {
        var h = SHA1.HashData(Encoding.UTF8.GetBytes(s));
        return "0x" + Convert.ToHexString(h, 0, 4).ToLowerInvariant();
    }
}

/// <summary>ASA の show running-config。</summary>
public static class AsaRun
{
    public static string Render(Device d, bool forStartup = false)
    {
        var c = d.Cfg; var a = c.Asa;
        var sb = new StringBuilder();
        sb.Append(": Saved\n\n: \n");
        sb.Append($": Serial Number: {d.Serial}\n: Hardware:   {d.P.Pid}, {d.P.MemKb / 1024} MB RAM, CPU Xeon D-1700 series 2200 MHz, 1 CPU (16 cores)\n:\n");
        sb.Append($"ASA Version {d.P.SwVersion} \n!\n");
        sb.Append($"hostname {d.Hostname}\n");
        if (c.DomainName != null) sb.Append($"domain-name {c.DomainName}\n");
        if (c.TzName != null) sb.Append($"clock timezone {c.TzName} {c.TzHours}{(c.TzMins != 0 ? " " + c.TzMins : "")}\n");
        if (a.EnablePasswordHash != null) sb.Append($"enable password {(forStartup ? a.EnablePasswordHash : "*****")} pbkdf2\n");
        sb.Append("service-module 0 keepalive-timeout 4\nservice-module 0 keepalive-counter 6\nnames\nno mac-address auto\n\n");
        foreach (var i in d.Live.Where(i => i.Kind is IfKind.Physical or IfKind.Mgmt).OrderBy(i => i.Kind == IfKind.Mgmt ? 1 : 0).ThenBy(IosRun.SortKey))
        {
            sb.Append("!\n").Append("interface ").Append(i.Name).Append('\n');
            foreach (var l in IfaceLines(i)) sb.Append(' ').Append(l).Append('\n');
        }
        sb.Append("!\nftp mode passive\n");
        if (a.DnsLookupInside) sb.Append("dns domain-lookup inside\n");
        if (c.NameServers.Count > 0 || a.DomainName != null)
        {
            sb.Append("dns server-group DefaultDNS\n");
            foreach (var n in c.NameServers) sb.Append($" name-server {n} inside\n");
            if (a.DomainName != null) sb.Append($" domain-name {a.DomainName}\n");
        }
        if (a.SameSecurityInter) sb.Append("same-security-traffic permit inter-interface\n");
        if (a.SameSecurityIntra) sb.Append("same-security-traffic permit intra-interface\n");
        // オブジェクト(定義部分)
        foreach (var o in a.Objects.Values)
        {
            sb.Append($"object network {o.Name}\n");
            sb.Append(o.Kind switch
            {
                "host" => $" host {o.A}\n",
                "subnet" => $" subnet {o.A} {o.B}\n",
                "range" => $" range {o.A} {o.B}\n",
                "fqdn" => $" fqdn {o.Fqdn}\n",
                _ => ""
            });
            if (o.Description != null) sb.Append($" description {o.Description}\n");
        }
        foreach (var g in a.Groups.Values)
        {
            sb.Append($"object-group {g.Kind} {g.Name}{(g.Kind == "service" && g.Proto != null ? " " + g.Proto : "")}\n");
            if (g.Description != null) sb.Append($" description {g.Description}\n");
            foreach (var l in g.Lines) sb.Append(' ').Append(l).Append('\n');
        }
        foreach (var acl in c.Acls.Values)
            foreach (var e in acl.Entries) sb.Append($"access-list {acl.Name} {AsaCli.AceText(e, a)}\n");
        sb.Append($"pager lines {a.PagerLines}\n");
        if (a.LoggingEnable) sb.Append("logging enable\n");
        if (a.LoggingTimestamp) sb.Append("logging timestamp\n");
        if (a.LoggingBuffered != null) sb.Append($"logging buffered {a.LoggingBuffered}\n");
        if (a.LoggingConsole != null) sb.Append($"logging console {a.LoggingConsole}\n");
        if (c.LoggingTrapLevel != null) sb.Append($"logging trap {c.LoggingTrapLevel}\n");
        foreach (var h in a.LoggingHosts) sb.Append($"logging host {h.If} {h.Ip}\n");
        foreach (var i in d.Live.Where(i => i.Cfg.Nameif != null).OrderBy(i => i.Kind == IfKind.Mgmt ? 1 : 0).ThenBy(IosRun.SortKey))
            sb.Append($"mtu {i.Cfg.Nameif} {(a.Mtu.TryGetValue(i.Cfg.Nameif, out var m) ? m : 1500)}\n");
        sb.Append("no failover\nno failover wait-disable\nno monitor-interface service-module \n");
        foreach (var (rule, ifn) in a.IcmpRules) sb.Append($"icmp {rule} {ifn}\n");
        sb.Append("icmp unreachable rate-limit 1 burst-size 1\nno asdm history enable\narp timeout 14400\nno arp permit-nonconnected\narp rate-limit 16384\n");
        // オブジェクト NAT(NAT の節に改めて出る)
        foreach (var o in a.Objects.Values.Where(o => o.NatType != null))
            sb.Append($"object network {o.Name}\n nat ({o.NatReal},{o.NatMapped}) {o.NatType} {o.NatTarget}{(o.NatDns ? " dns" : "")}\n");
        foreach (var (acl, dir, ifn) in a.AccessGroups)
            sb.Append(ifn == "global" ? $"access-group {acl} global\n" : $"access-group {acl} {dir} interface {ifn}\n");
        foreach (var r in c.StaticRoutes.Where(r => r.AsaIfName != null))
            sb.Append($"route {r.AsaIfName} {r.P.Net} {r.P.Mask} {r.Nh} {r.Ad}{(r.Track != null ? " track " + r.Track : "")}\n");
        sb.Append("timeout xlate 3:00:00\ntimeout pat-xlate 0:00:30\ntimeout conn 1:00:00 half-closed 0:10:00 udp 0:02:00 sctp 0:02:00 icmp 0:00:02\n");
        sb.Append("timeout sunrpc 0:10:00 h323 0:05:00 h225 1:00:00 mgcp 0:05:00 mgcp-pat 0:05:00\ntimeout sip 0:30:00 sip_media 0:02:00 sip-invite 0:03:00 sip-disconnect 0:02:00\n");
        sb.Append("timeout sip-provisional-media 0:02:00 uauth 0:05:00 absolute\ntimeout tcp-proxy-reassembly 0:01:00\ntimeout floating-conn 0:00:00\ntimeout conn-holddown 0:00:15\ntimeout igp stale-route 0:01:10\n");
        sb.Append("user-identity default-domain LOCAL\n");
        foreach (var l in c.AaaLines) sb.Append(l).Append('\n');
        if (a.HttpServer) sb.Append("http server enable\n");
        foreach (var h in a.HttpAllow) sb.Append($"http {h.Net} {h.Mask} {h.If}\n");
        sb.Append("no snmp-server location\nno snmp-server contact\ncrypto ipsec security-association pmtu-aging infinite\ncrypto ca trustpool policy\ntelnet timeout 5\nssh stricthostkeycheck\n");
        foreach (var s in a.SshAllow) sb.Append($"ssh {s.Net} {s.Mask} {s.If}\n");
        sb.Append($"ssh timeout {a.SshTimeout}\n");
        if (a.SshV2) sb.Append("ssh version 2\n");
        sb.Append("ssh key-exchange group dh-group14-sha256\nconsole timeout 0\nthreat-detection basic-threat\nthreat-detection statistics access-list\nno threat-detection statistics tcp-intercept\n");
        foreach (var n in c.NtpServers) sb.Append($"ntp server {n.Ip}{(n.Key != null ? " source " + n.Key : "")}{(n.Prefer ? " prefer" : "")}\n");
        sb.Append("dynamic-access-policy-record DfltAccessPolicy\n");
        foreach (var u in c.Users.Values) sb.Append($"username {u.Name} password {(forStartup ? u.Hash : "*****")} pbkdf2 privilege {u.Privilege}\n");
        sb.Append("!\nclass-map inspection_default\n match default-inspection-traffic\n!\n!\n");
        sb.Append("policy-map type inspect dns preset_dns_map\n parameters\n  message-length maximum client auto\n  message-length maximum 512\n  no tcp-inspection\n");
        sb.Append("policy-map global_policy\n class inspection_default\n");
        foreach (var x in a.Inspect) sb.Append($"  inspect {x} \n");
        sb.Append("!\nservice-policy global_policy global\nprompt hostname context \nno call-home reporting anonymous\n");
        var body = sb.ToString();
        var sum = Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(body))).ToLowerInvariant();
        sb.Append($"Cryptochecksum:{sum}\n: end\n");
        return sb.ToString();
    }

    public static List<string> IfaceLines(Iface i)
    {
        var c = i.Cfg;
        var r = new List<string>();
        if (c.Description != null) r.Add("description " + c.Description);
        if (c.Speed != null) r.Add("speed " + c.Speed);
        if (c.Duplex != null) r.Add("duplex " + c.Duplex);
        if (i.AdminDown) r.Add("shutdown");
        if (c.AsaManagementOnly || i.Kind == IfKind.Mgmt && c.Nameif != null) r.Add("management-only");
        if (c.Nameif == null) { r.Add("no nameif"); r.Add("no security-level"); }
        else { r.Add($"nameif {c.Nameif}"); r.Add($"security-level {c.SecurityLevel ?? 0}"); }
        r.Add(c.IpAddr != null ? $"ip address {c.IpAddr} {c.IpMask}" : "no ip address");
        return r;
    }
}
