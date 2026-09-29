using System.Globalization;
using System.Text;

namespace CiscoSim.Engine;

/// <summary>IOS XE の running-config を組み立てる。</summary>
public static class IosRun
{
    static string Enc7(DeviceConfig c, string plain) => c.ServicePasswordEncryption ? "7 " + CiscoPassword.Encode7(plain, Seed(plain)) : plain;
    static int Seed(string s) => s.Sum(ch => ch) % 16;

    public static string Stamp(Device d, DateTime local) =>
        $"{local:HH:mm:ss} {d.Net.TzLabel(d)} {local.ToString("ddd MMM d yyyy", CultureInfo.InvariantCulture)}";

    /// <summary>show running-config の全文。forStartup なら NVRAM に保存する本文(見出しなし)。</summary>
    public static string Render(Device d, bool forStartup = false, bool all = false)
    {
        var body = Body(d);
        if (forStartup) return body;
        var head = "Building configuration...\n\n";
        return head + $"Current configuration : {Encoding.ASCII.GetByteCount(body)} bytes\n" + body;
    }

    static string Body(Device d)
    {
        var c = d.Cfg;
        var net = d.Net;
        var sb = new StringBuilder();
        void L(string s = "!") => sb.Append(s).Append('\n');
        L();
        if (d.LastConfigChange != default)
        {
            var t = d.LastConfigChange.ToUniversalTime().AddHours(c.TzHours).AddMinutes(c.TzMins);
            L($"! Last configuration change at {Stamp(d, t)} by {d.LastConfigBy}");
        }
        if (d.StartupSavedAt != default)
        {
            var t = d.StartupSavedAt.ToUniversalTime().AddHours(c.TzHours).AddMinutes(c.TzMins);
            L($"! NVRAM config last updated at {Stamp(d, t)} by {d.StartupSavedBy}");
        }
        L();
        L("version " + string.Join(".", d.P.SwVersion.Split('.').Take(2)));
        if (!c.TimestampsDebug) L("no service timestamps debug uptime"); else L("service timestamps debug datetime msec");
        if (!c.TimestampsLog) L("no service timestamps log uptime");
        else L("service timestamps log datetime" + (c.TimestampsMsec ? " msec" : "") + (c.TimestampsLocalTime ? " localtime" : "") + (c.TimestampsShowTz ? " show-timezone" : ""));
        if (c.ServicePasswordEncryption) L("service password-encryption");
        foreach (var x in c.ExtraGlobal.Where(x => x.StartsWith("service "))) L(x);
        if (c.ServiceCallHome) L("service call-home");
        if (d.P.IsSwitch) L("platform punt-keepalive disable-kernel-core");
        else { L("platform qfp utilization monitor load 80"); L("platform punt-keepalive disable-kernel-core"); }
        L();
        L("hostname " + d.Hostname);
        L();
        L("boot-start-marker");
        foreach (var x in c.ExtraGlobal.Where(x => x.StartsWith("boot "))) L(x);
        if (!c.ExtraGlobal.Any(x => x.StartsWith("boot system")))
            L(d.P.Pid.StartsWith("C9300") || d.P.Pid.StartsWith("C9200") ? $"boot system switch all {d.P.SysImage}" : $"boot system {d.P.SysImage}");
        L("boot-end-marker");
        L();
        L();
        foreach (var v in c.Vrfs.Values)
        {
            L("vrf definition " + v.Name);
            if (v.Description != null) L(" description " + v.Description);
            if (v.Rd != null) L(" rd " + v.Rd);
            if (v.Ipv4Af) { L(" !"); L(" address-family ipv4"); L(" exit-address-family"); }
            if (v.Ipv6Af) { L(" !"); L(" address-family ipv6"); L(" exit-address-family"); }
            L();
        }
        if (c.LoggingBufferedLevel != null || c.LoggingBufferedSize != null)
            L("logging buffered" + (c.LoggingBufferedSize != null ? " " + c.LoggingBufferedSize : "") + (c.LoggingBufferedLevel != null && c.LoggingBufferedLevel != "debugging" ? " " + c.LoggingBufferedLevel : ""));
        if (c.LoggingConsoleOff) L("no logging console");
        else if (c.LoggingConsoleLevel != null) L("logging console " + c.LoggingConsoleLevel);
        if (c.EnableSecretHash != null) L($"enable secret {c.EnableSecretType} {c.EnableSecretHash}");
        if (c.EnablePassword != null) L("enable password " + Enc7(c, c.EnablePassword));
        L();
        if (c.AaaNewModel)
        {
            L("aaa new-model");
            L();
            L();
            foreach (var gsv in c.AaaGroups.Values)
            {
                L("aaa group server tacacs+ " + gsv.Name);
                foreach (var s in gsv.Servers) L(" server name " + s);
                if (gsv.SourceIface != null) L(" ip tacacs source-interface " + gsv.SourceIface);
                L();
            }
            foreach (var a in c.AaaLines.Where(x => x.StartsWith("aaa authentication"))) L(a);
            foreach (var a in c.AaaLines.Where(x => x.StartsWith("aaa authorization"))) L(a);
            foreach (var a in c.AaaLines.Where(x => x.StartsWith("aaa accounting"))) L(a);
            L();
            L();
            L();
            L();
            L();
            if (c.AaaSessionIdCommon) L("aaa session-id common");
        }
        if (c.TzName != null) L($"clock timezone {c.TzName} {c.TzHours} {c.TzMins}");
        if (c.SummerTime != null) L("clock summer-time " + c.SummerTime);
        if (d.P.Pid == "C9300-48P") L("switch 1 provision c9300-48p");
        if (d.P.Pid == "C9200L-24P-4G") L("switch 1 provision c9200l-24p-4g");
        L();
        L();
        L();
        L();
        if (d.P.IsSwitch && c.IpRouting) L("ip routing");
        L();
        L();
        L();
        if (!c.DomainLookup) L("no ip domain lookup");
        if (c.DomainName != null) L("ip domain name " + c.DomainName);
        if (c.NameServers.Count > 0) L("ip name-server " + string.Join(" ", c.NameServers));
        if (c.DhcpExcluded.Count > 0 || c.DhcpPools.Count > 0)
        {
            foreach (var (lo, hi) in c.DhcpExcluded) L("ip dhcp excluded-address " + lo + (hi != lo ? " " + hi : ""));
            L();
            foreach (var p in c.DhcpPools.Values)
            {
                L("ip dhcp pool " + p.Name);
                if (p.HostAddr != null) L($" host {p.HostAddr}" + (p.HostMask != null ? " " + p.HostMask : ""));
                if (p.ClientId != null) L(" client-identifier " + p.ClientId);
                if (p.Network != null) L($" network {p.Network.Value.Net} {p.Network.Value.Mask}");
                if (p.DefaultRouters.Count > 0) L(" default-router " + string.Join(" ", p.DefaultRouters));
                if (p.DnsServers.Count > 0) L(" dns-server " + string.Join(" ", p.DnsServers));
                if (p.DomainName != null) L(" domain-name " + p.DomainName);
                foreach (var o in p.Options) L(" option " + o);
                if (p.LeaseSet) L(p.LeaseInfinite ? " lease infinite" : $" lease {p.LeaseDays}" + (p.LeaseHours > 0 || p.LeaseMins > 0 ? $" {p.LeaseHours}" : "") + (p.LeaseMins > 0 ? $" {p.LeaseMins}" : ""));
                L();
            }
        }
        L();
        L();
        if (c.LoginBlockFor != null) L("login block-for " + c.LoginBlockFor);
        if (c.LoginOnFailureLog) L("login on-failure log");
        if (c.LoginOnSuccessLog) L("login on-success log");
        if (d.P.IsSwitch && (c.VtpMode != "server" || c.VtpDomain != null || c.VtpVersion != 1))
        {
            if (c.VtpDomain != null) L("vtp domain " + c.VtpDomain);
            L("vtp mode " + c.VtpMode);
            if (c.VtpVersion != 1) L("vtp version " + c.VtpVersion);
        }
        L();
        L();
        if (c.ArpInspectionVlans.Count > 0) L("ip arp inspection vlan " + c.ArpInspectionVlans);
        if (c.DhcpSnoopVlans.Count > 0) L("ip dhcp snooping vlan " + c.DhcpSnoopVlans);
        if (c.DhcpSnooping && !c.DhcpSnoopInfoOption) L("no ip dhcp snooping information option");
        if (c.DhcpRelayInfoTrustAll) L("ip dhcp relay information trust-all");
        if (c.DhcpSnooping) L("ip dhcp snooping");
        if (!c.DhcpService) L("no service dhcp");
        L();
        L();
        L();
        if (d.P.IsSwitch) L($"license boot level {d.P.LicenseLevel}" + (d.P.LicenseLevel == "network-advantage" ? " addon dna-advantage" : ""));
        else if (d.P.Pid.StartsWith("C8")) { L("license udi pid " + d.P.Pid + " sn " + d.Serial); L("license boot level network-advantage addon dna-advantage"); }
        if (d.P.IsSwitch) { L("memory free low-watermark processor " + (d.P.Pid.StartsWith("C9500") ? 176448 : 134344)); }
        L();
        if (d.P.IsSwitch) L("diagnostic bootup level minimal");
        L();
        if (d.P.IsSwitch)
        {
            L("spanning-tree mode " + c.StpMode);
            if (c.StpPortfastDefault) L("spanning-tree portfast default");
            if (c.StpBpduguardDefault) L("spanning-tree portfast bpduguard default");
            if (c.StpBpdufilterDefault) L("spanning-tree portfast bpdufilter default");
            if (c.StpLoopguardDefault) L("spanning-tree loopguard default");
            if (!c.StpPathcostLong) L("spanning-tree pathcost method short");
            if (!c.StpEtherchannelGuard) L("no spanning-tree etherchannel guard misconfig");
            L("spanning-tree extend system-id");
            if (c.StpDisabledVlans.Count > 0) L("no spanning-tree vlan " + VlanSet.Of(c.StpDisabledVlans.ToArray()));
            foreach (var grp in c.StpPriority.GroupBy(kv => kv.Value).OrderBy(gp => gp.Min(kv => kv.Key)))
                L($"spanning-tree vlan {VlanSet.Of(grp.Select(kv => kv.Key).ToArray())} priority {grp.Key}");
        }
        foreach (var x in c.ExtraGlobal.Where(x => x.StartsWith("system mtu"))) L(x);
        L();
        foreach (var cause in c.ErrdisableCauses) L("errdisable recovery cause " + cause);
        if (c.ErrdisableInterval != null) L("errdisable recovery interval " + c.ErrdisableInterval);
        if (c.PortChannelLoadBalance != null) L("port-channel load-balance " + c.PortChannelLoadBalance);
        if (c.LacpSystemPriority != null) L("lacp system-priority " + c.LacpSystemPriority);
        L();
        foreach (var u in c.Users.Values)
        {
            var priv = u.PrivSet || u.Privilege != 1 ? $" privilege {u.Privilege}" : "";
            if (u.SecretType == null) { L($"username {u.Name}{priv}"); continue; }
            if (u.IsSecret) L($"username {u.Name}{priv} secret {u.SecretType} {u.Hash}");
            else if (u.SecretType == "7" || c.ServicePasswordEncryption) L($"username {u.Name}{priv} password 7 {(u.SecretType == "7" ? u.Hash : CiscoPassword.Encode7(u.Hash, Seed(u.Hash)))}");
            else L($"username {u.Name}{priv} password 0 {u.Hash}");
        }
        L();
        if (d.P.IsSwitch || d.P.Pid.StartsWith("ASR") || d.P.Pid.StartsWith("C8")) { L("redundancy"); L(" mode " + (d.P.IsSwitch ? "sso" : "none")); }
        L();
        if (!c.CdpRun) L("no cdp run");
        if (c.CdpTimer != 60) L("cdp timer " + c.CdpTimer);
        if (c.CdpHoldtime != 180) L("cdp holdtime " + c.CdpHoldtime);
        if (c.LldpRun) L("lldp run");
        L();
        foreach (var t in c.Tracks.Values)
        {
            L(t.Kind switch
            {
                "interface-line" => $"track {t.Id} interface {t.Iface} line-protocol",
                "interface-routing" => $"track {t.Id} interface {t.Iface} ip routing",
                "ip-route" => $"track {t.Id} ip route {t.Route} reachability",
                "ip-sla-state" => $"track {t.Id} ip sla {t.SlaId} state",
                _ => $"track {t.Id} ip sla {t.SlaId} reachability"
            });
            if (t.DelayUp != null || t.DelayDown != null) L(" delay" + (t.DelayDown != null ? " down " + t.DelayDown : "") + (t.DelayUp != null ? " up " + t.DelayUp : ""));
            L();
        }
        L();
        if (d.P.IsSwitch) { L("transceiver type all"); L(" monitoring"); }
        L();
        if (d.P.IsSwitch && (c.VtpMode is "transparent" or "off"))
        {
            foreach (var v in c.Vlans.Values.Where(v => v.Id != 1 && (v.Id < 1002 || v.Id > 1005)))
            {
                L("vlan " + v.Id);
                if (v.Name != null) L(" name " + v.Name);
                if (v.Suspended) L(" state suspend");
                if (v.Shutdown) L(" shutdown");
                L();
            }
        }
        foreach (var cm in c.ClassMaps.Values)
        {
            L($"class-map {cm.MatchType} {cm.Name}");
            foreach (var x in cm.Lines) L(" " + x);
            L();
        }
        foreach (var pm in c.PolicyMaps.Values)
        {
            L("policy-map " + pm.Name);
            foreach (var pc in pm.Classes)
            {
                L(" class " + pc.Name);
                foreach (var x in pc.Lines) L("  " + x);
            }
            L();
        }
        L();
        L();
        // ----- インターフェース -----
        foreach (var i in OrderedIfaces(d))
        {
            L("interface " + i.Name);
            foreach (var x in IfaceLines(i)) L(" " + x);
            L();
        }
        // ----- ルーティング -----
        foreach (var o in c.Ospf.Values)
        {
            L("router ospf " + o.Pid);
            foreach (var l in OspfLines(o)) L(" " + l);
            L();
        }
        if (c.Bgp != null)
        {
            L("router bgp " + AsText(c.Bgp.Asn));
            foreach (var l in BgpLines(c.Bgp, c)) L(l);
            L();
        }
        L("ip forward-protocol nd");
        L(c.HttpServer ? "ip http server" : "no ip http server");
        if (c.HttpAuth != null) L("ip http authentication " + c.HttpAuth);
        L(c.HttpSecureServer ? "ip http secure-server" : "no ip http secure-server");
        foreach (var x in c.ExtraGlobal.Where(x => x.StartsWith("ip http client") || x.StartsWith("ip tacacs"))) L(x);
        foreach (var p in c.NatPools.Values)
            L($"ip nat pool {p.Name} {p.Start} {p.End} " + (p.PrefixLen != null ? $"prefix-length {p.PrefixLen}" : $"netmask {p.Mask}"));
        foreach (var r in c.NatRules.Where(r => !r.Static))
            L($"ip nat inside source list {r.Acl} " + (r.Iface != null ? $"interface {r.Iface} overload" : $"pool {r.Pool}" + (r.Overload ? " overload" : "")));
        foreach (var r in c.NatRules.Where(r => r.Static))
        {
            if (r.Proto == null) L($"ip nat inside source static {r.Local} {r.Global}" + (r.Extendable ? " extendable" : ""));
            else L($"ip nat inside source static {r.Proto} {r.Local} {r.LocalPort} " + (r.GlobalIface != null ? $"interface {r.GlobalIface}" : r.Global.ToString()) + $" {r.GlobalPort} extendable");
        }
        foreach (var x in c.ExtraGlobal.Where(x => x.StartsWith("ip nat translation"))) L(x);
        if (d.P.IsSwitch && !c.IpRouting && c.DefaultGateway != null) L("ip default-gateway " + c.DefaultGateway);
        foreach (var r in c.StaticRoutes.OrderBy(r => r.Vrf ?? "").ThenBy(r => r.P.Net.V).ThenBy(r => r.P.Len))
        {
            var s = new StringBuilder("ip route ");
            if (r.Vrf != null) s.Append("vrf ").Append(r.Vrf).Append(' ');
            s.Append(r.P.Net).Append(' ').Append(r.P.Mask);
            if (r.Iface != null) s.Append(' ').Append(r.Iface);
            if (r.Nh != null) s.Append(' ').Append(r.Nh);
            if (r.Ad != 1) s.Append(' ').Append(r.Ad);
            if (r.Name != null) s.Append(" name ").Append(r.Name);
            if (r.Permanent) s.Append(" permanent");
            if (r.Track != null) s.Append(" track ").Append(r.Track);
            if (r.Tag != null) s.Append(" tag ").Append(r.Tag);
            L(s.ToString());
        }
        if (c.SshSourceIface != null) L("ip ssh source-interface " + c.SshSourceIface);
        if (c.SshTimeout != null) L("ip ssh time-out " + c.SshTimeout);
        if (c.SshRetries != null) L("ip ssh authentication-retries " + c.SshRetries);
        if (c.SshV2) L("ip ssh version 2");
        L();
        // IOS XE は番号付き ACL も「ip access-list standard 10」の形で表示する
        foreach (var a in c.Acls.Values)
        {
            L($"ip access-list {(a.Extended ? "extended" : "standard")} {a.Name}");
            foreach (var e in a.Entries) L($" {e.Seq} {AclSyntax.Text(e, !a.Extended)}");
        }
        L();
        foreach (var pl in c.PrefixLists.Values)
        {
            if (pl.Description != null) L($"ip prefix-list {pl.Name} description {pl.Description}");
            foreach (var e in pl.Entries) L($"ip prefix-list {pl.Name} seq {e.Seq} {(e.Permit ? "permit" : "deny")} {e.P}" + (e.Ge != null ? $" ge {e.Ge}" : "") + (e.Le != null ? $" le {e.Le}" : ""));
        }
        foreach (var s in c.IpSlas.Values)
        {
            L("ip sla " + s.Id);
            L($" icmp-echo {s.Target}" + (s.SourceIface != null ? " source-interface " + s.SourceIface : "") + (s.SourceIp != null ? " source-ip " + s.SourceIp : ""));
            if (s.Vrf != null) L(" vrf " + s.Vrf);
            if (s.Threshold != null) L(" threshold " + s.Threshold);
            if (s.Timeout != null) L(" timeout " + s.Timeout);
            if (s.Frequency != 60) L(" frequency " + s.Frequency);
            if (s.Scheduled) L($"ip sla schedule {s.Id} life forever start-time now");
        }
        if (c.LoggingTrapLevel != null) L("logging trap " + c.LoggingTrapLevel);
        if (c.LoggingSourceIface != null) L("logging source-interface " + c.LoggingSourceIface);
        foreach (var h in c.LoggingHosts) L("logging host " + h);
        L();
        foreach (var rm in c.RouteMaps.Values)
        {
            foreach (var e in rm.Entries.Values)
            {
                L($"route-map {rm.Name} {(e.Permit ? "permit" : "deny")} {e.Seq} ");
                if (e.Description != null) L(" description " + e.Description);
                foreach (var x in e.MatchPrefixLists) L(" match ip address prefix-list " + x);
                foreach (var x in e.MatchAcls) L(" match ip address " + x);
                foreach (var x in e.MatchInterfaces) L(" match interface " + x);
                foreach (var x in e.MatchAsPath) L(" match as-path " + x);
                if (e.MatchTag != null) L(" match tag " + e.MatchTag);
                if (e.MatchRouteType != null) L(" match route-type " + e.MatchRouteType);
                if (e.SetLocalPref != null) L(" set local-preference " + e.SetLocalPref);
                if (e.SetPrepend.Count > 0) L(" set as-path prepend " + string.Join(" ", e.SetPrepend.Select(AsText)));
                if (e.SetMetric != null) L(" set metric " + e.SetMetric);
                if (e.SetMetricType != null) L(" set metric-type " + e.SetMetricType);
                if (e.SetWeight != null) L(" set weight " + e.SetWeight);
                if (e.SetCommunity != null) L(" set community " + e.SetCommunity + (e.SetCommunityAdditive ? " additive" : ""));
                if (e.SetNextHop != null) L(" set ip next-hop " + e.SetNextHop);
                if (e.SetTag != null) L(" set tag " + e.SetTag);
                if (e.SetOrigin != null) L(" set origin " + e.SetOrigin);
                L();
            }
        }
        foreach (var s in c.SnmpLines) L(s);
        L();
        foreach (var t in c.TacacsServers.Values)
        {
            L("tacacs server " + t.Name);
            if (t.Address != null) L(" address ipv4 " + t.Address);
            if (t.Key != null) L(" key " + (c.ServicePasswordEncryption ? "7 " + CiscoPassword.Encode7(t.Key, Seed(t.Key)) : t.Key));
            if (t.Timeout != null) L(" timeout " + t.Timeout);
        }
        L();
        L();
        L("control-plane");
        if (d.P.IsSwitch) L(" service-policy input system-cpp-policy");
        L();
        foreach (var (kind, text) in new[] { ("exec", c.BannerExec), ("login", c.BannerLogin), ("motd", c.BannerMotd) })
        {
            if (text == null) continue;
            L($"banner {kind} ^C");
            foreach (var line in text.Split('\n')) L(line);
            L("^C");
        }
        L();
        foreach (var (hdr, lc) in GroupLines(c.Lines))
        {
            L(hdr);
            foreach (var x in LineLines(lc, c)) L(" " + x);
        }
        L();
        if (c.NtpSource != null) L("ntp source " + c.NtpSource);
        if (c.NtpMaster) L("ntp master" + (c.NtpMasterStratum != null ? " " + c.NtpMasterStratum : ""));
        foreach (var x in c.ExtraGlobal.Where(x => x.StartsWith("ntp "))) L(x);
        foreach (var n in c.NtpServers) L("ntp server " + n.Ip + (n.Prefer ? " prefer" : "") + (n.Key != null ? " key " + n.Key : ""));
        foreach (var x in c.ExtraGlobal.Where(x => !x.StartsWith("service ") && !x.StartsWith("boot ") && !x.StartsWith("system mtu") && !x.StartsWith("ip http client") && !x.StartsWith("ip tacacs") && !x.StartsWith("ip nat translation") && !x.StartsWith("ntp "))) L(x);
        L();
        L();
        L();
        L();
        L();
        L("end");
        // IOS は空の "!" 行を 1 つに詰めない(実機の出力と同じく、ブロックの区切りとして残す)
        return Compact(sb.ToString());
    }

    /// <summary>"!" が 6 行以上続く部分を詰める(実機でも空の区画は数行の ! になる)。</summary>
    static string Compact(string s)
    {
        var lines = s.Split('\n').ToList();
        var res = new List<string>();
        int run = 0;
        foreach (var l in lines)
        {
            if (l == "!") { run++; if (run <= 5) res.Add(l); }
            else { run = 0; res.Add(l); }
        }
        return string.Join("\n", res);
    }

    public static string AsText(long asn) => asn.ToString();

    /// <summary>running-config でのインターフェースの並び順。</summary>
    public static IEnumerable<Iface> OrderedIfaces(Device d)
    {
        return d.Live.Where(i => i.Kind != IfKind.Null).OrderBy(i => i.Type.Order).ThenBy(i => SortKey(i)).ThenBy(i => i.IsSub ? 1 : 0);
    }

    public static string SortKey(Iface i)
    {
        var parts = i.Num.Split('/', '.');
        return string.Join("/", parts.Select(p => int.TryParse(p, out var n) ? n.ToString("D8") : p));
    }

    /// <summary>インターフェースの設定行(先頭の空白なし)。</summary>
    public static List<string> IfaceLines(Iface i)
    {
        var c = i.Cfg;
        var d = i.Dev;
        var dc = d.Cfg;
        var r = new List<string>();
        if (c.Description != null) r.Add("description " + c.Description);
        if (i.IsSub && c.Dot1qVlan != null) r.Add($"encapsulation dot1Q {c.Dot1qVlan}" + (c.Dot1qNative ? " native" : ""));
        if (c.Mtu != null) r.Add("mtu " + c.Mtu);
        if (c.BandwidthKbps != null) r.Add("bandwidth " + c.BandwidthKbps);
        if (c.DelayTensUs != null) r.Add("delay " + c.DelayTensUs);
        if (c.Vrf != null) r.Add("vrf forwarding " + c.Vrf);
        bool l2 = i.IsSwitchport;
        if (d.P.IsSwitch && i.Kind is IfKind.Physical or IfKind.PortChannel && !l2 && i.Spec?.Mgmt != true) r.Add("no switchport");
        if (l2)
        {
            if (c.AccessVlan != 1) r.Add("switchport access vlan " + c.AccessVlan);
            if (c.NativeVlan != 1) r.Add("switchport trunk native vlan " + c.NativeVlan);
            if (!c.Allowed.IsAll)
            {
                var chunks = c.Allowed.ToChunks(60);
                if (c.Allowed.IsEmpty) r.Add("switchport trunk allowed vlan none");
                else
                {
                    r.Add("switchport trunk allowed vlan " + chunks[0].TrimEnd(','));
                    foreach (var ch in chunks.Skip(1)) r.Add("switchport trunk allowed vlan add " + ch.TrimEnd(','));
                }
            }
            if (c.ModeSet)
                r.Add("switchport mode " + c.Mode switch { SwMode.Access => "access", SwMode.Trunk => "trunk", SwMode.DynamicDesirable => "dynamic desirable", SwMode.PrivateVlan => "private-vlan host", _ => "dynamic auto" });
            if (c.Nonegotiate) r.Add("switchport nonegotiate");
            if (c.VoiceVlan != null) r.Add("switchport voice vlan " + (c.VoiceVlan == 0 ? "dot1p" : c.VoiceVlan.ToString()));
            if (c.PortSecurity || c.PsMaxSet || c.PsMacs.Count > 0 || c.PsSticky || c.PsViolation != "shutdown")
            {
                if (c.PsMaxSet) r.Add("switchport port-security maximum " + c.PsMax);
                if (c.PsViolation != "shutdown") r.Add("switchport port-security violation " + c.PsViolation);
                if (c.PsAgingTime != null) r.Add("switchport port-security aging time " + c.PsAgingTime);
                if (c.PsAgingType != null) r.Add("switchport port-security aging type " + c.PsAgingType);
                if (c.PsSticky) r.Add("switchport port-security mac-address sticky");
                foreach (var m in c.PsMacs) r.Add($"switchport port-security mac-address {(m.Sticky ? "sticky " : "")}{m.Mac}" + (c.VoiceVlan != null && m.Vlan == c.VoiceVlan ? " vlan voice" : ""));
                if (c.PortSecurity) r.Add("switchport port-security");
            }
        }
        if (!l2 && i.Kind is not (IfKind.App))
        {
            if (c.IpDhcp) r.Add("ip address dhcp");
            else if (c.IpAddr != null)
            {
                r.Add($"ip address {c.IpAddr} {c.IpMask}");
                foreach (var (a, m) in c.Secondaries) r.Add($"ip address {a} {m} secondary");
            }
            else if (i.Kind is IfKind.Svi or IfKind.Physical or IfKind.Mgmt or IfKind.PortChannel or IfKind.SubIf or IfKind.Bluetooth or IfKind.Tunnel or IfKind.Loopback) r.Add("no ip address");
            if (c.AclIn != null) r.Add($"ip access-group {c.AclIn} in");
            if (c.AclOut != null) r.Add($"ip access-group {c.AclOut} out");
            foreach (var h in c.Helpers) r.Add("ip helper-address " + h);
            if (!c.IpRedirects) r.Add("no ip redirects");
            if (!c.IpUnreachables) r.Add("no ip unreachables");
            if (!c.IpProxyArp) r.Add("no ip proxy-arp");
            if (c.IpMtu != null) r.Add("ip mtu " + c.IpMtu);
            if (c.NatInside) r.Add("ip nat inside");
            if (c.NatOutside) r.Add("ip nat outside");
            if (c.OspfAuth != null) r.Add("ip ospf authentication" + (c.OspfAuth.Length > 0 ? " " + c.OspfAuth : ""));
            if (c.OspfAuthKey != null) r.Add("ip ospf authentication-key " + Enc7(dc, c.OspfAuthKey));
            foreach (var kv in c.OspfMd5Keys) r.Add($"ip ospf message-digest-key {kv.Key} md5 {Enc7(dc, kv.Value)}");
            if (c.OspfNetType != null) r.Add("ip ospf network " + c.OspfNetType);
            if (c.OspfDead != null) r.Add("ip ospf dead-interval " + c.OspfDead);
            if (c.OspfHello != null) r.Add("ip ospf hello-interval " + c.OspfHello);
            if (c.OspfMtuIgnore) r.Add("ip ospf mtu-ignore");
            if (c.OspfPriority != null) r.Add("ip ospf priority " + c.OspfPriority);
            if (c.OspfPid != null) r.Add($"ip ospf {c.OspfPid} area {c.OspfArea}");
            if (c.OspfCost != null) r.Add("ip ospf cost " + c.OspfCost);
            if (c.OspfBfd) r.Add("ip ospf bfd");
        }
        if (c.TunnelSource != null) r.Add("tunnel source " + c.TunnelSource);
        if (c.TunnelDest != null) r.Add("tunnel destination " + c.TunnelDest);
        if (c.TunnelMode != null && c.TunnelMode != "gre ip") r.Add("tunnel mode " + c.TunnelMode);
        if (c.LoadInterval != null) r.Add("load-interval " + c.LoadInterval);
        if (i.AdminDown && i.Kind is not (IfKind.App)) r.Add("shutdown");
        if (c.Speed != null) r.Add("speed " + c.Speed);
        if (c.Duplex != null) r.Add("duplex " + c.Duplex);
        if (!d.P.IsSwitch && i.Kind is IfKind.Physical or IfKind.Mgmt && !i.IsSub && c.Negotiation != false && i.Type.Full == "GigabitEthernet") r.Add("negotiation auto");
        if (d.P.IsSwitch && i.Kind == IfKind.Mgmt && c.Negotiation != false) r.Add("negotiation auto");
        if (!l2 && i.Kind is not (IfKind.App))
        {
            if (c.Hsrp.Count > 0)
            {
                if (c.HsrpVersion != 1) r.Add("standby version " + c.HsrpVersion);
                foreach (var g in c.Hsrp.Values)
                {
                    var gp = g.Group == 0 && c.HsrpVersion == 1 ? "standby" : "standby " + g.Group;
                    if (g.Vip != null) r.Add($"{gp} ip {g.Vip}");
                    else if (g.VipLearn) r.Add($"{gp} ip");
                    foreach (var s in g.SecondaryVips) r.Add($"{gp} ip {s} secondary");
                    if (g.TimersSet) r.Add($"{gp} timers {g.Hello} {g.Hold}");
                    if (g.Priority != 100) r.Add($"{gp} priority {g.Priority}");
                    if (g.Preempt) r.Add($"{gp} preempt" + (g.PreemptDelayMin != null ? $" delay minimum {g.PreemptDelayMin}" : ""));
                    if (g.AuthMd5 != null) r.Add($"{gp} authentication md5 key-string {Enc7(dc, g.AuthMd5)}");
                    if (g.AuthText != null) r.Add($"{gp} authentication {g.AuthText}");
                    if (g.Name != null) r.Add($"{gp} name {g.Name}");
                    foreach (var (obj, dec) in g.Tracks) r.Add($"{gp} track {obj} decrement {dec}");
                }
            }
            foreach (var v in c.Vrrp.Values)
            {
                r.Add($"vrrp {v.Group} ip {v.Vip}");
                if (v.Priority != 100) r.Add($"vrrp {v.Group} priority {v.Priority}");
                if (!v.Preempt) r.Add($"no vrrp {v.Group} preempt");
            }
        }
        if (c.StormBcastLevel != null) r.Add("storm-control broadcast level " + c.StormBcastLevel);
        if (c.StormMcastLevel != null) r.Add("storm-control multicast level " + c.StormMcastLevel);
        if (c.StormAction != null) r.Add("storm-control action " + c.StormAction);
        if (!c.CdpEnable) r.Add("no cdp enable");
        if (!c.LldpTx) r.Add("no lldp transmit");
        if (!c.LldpRx) r.Add("no lldp receive");
        if (c.PowerInlineNever == true) r.Add("power inline never");
        if (c.UdldAggressive) r.Add("udld port aggressive");
        if (c.ChannelGroup != null)
        {
            if (c.ChannelProtocol != null) r.Add("channel-protocol " + c.ChannelProtocol);
            r.Add($"channel-group {c.ChannelGroup} mode " + c.ChannelMode switch { ChMode.Active => "active", ChMode.Passive => "passive", ChMode.On => "on", ChMode.Desirable => "desirable", _ => "auto" });
        }
        if (c.LacpPortPriority != null) r.Add("lacp port-priority " + c.LacpPortPriority);
        if (c.LacpRateFast) r.Add("lacp rate fast");
        if (c.Portfast != null) r.Add(c.Portfast == "" ? "spanning-tree portfast" : "spanning-tree portfast " + c.Portfast);
        if (c.BpduGuard != null) r.Add("spanning-tree bpduguard " + c.BpduGuard);
        if (c.BpduFilter != null) r.Add("spanning-tree bpdufilter " + c.BpduFilter);
        if (c.StpGuard != null) r.Add("spanning-tree guard " + c.StpGuard);
        if (c.StpLinkType != null) r.Add("spanning-tree link-type " + c.StpLinkType);
        if (c.StpCost != null) r.Add("spanning-tree cost " + c.StpCost);
        if (c.StpPortPriority != null) r.Add("spanning-tree port-priority " + c.StpPortPriority);
        foreach (var kv in c.StpVlanCost) r.Add($"spanning-tree vlan {kv.Key} cost {kv.Value}");
        if (c.SvcPolicyIn != null) r.Add("service-policy input " + c.SvcPolicyIn);
        if (c.SvcPolicyOut != null) r.Add("service-policy output " + c.SvcPolicyOut);
        if (c.ArpInspectionTrust) r.Add("ip arp inspection trust");
        if (c.DhcpSnoopRate != null) r.Add("ip dhcp snooping limit rate " + c.DhcpSnoopRate);
        if (c.DhcpRelayInfoTrusted) r.Add("ip dhcp relay information trusted");
        if (c.DhcpSnoopTrust) r.Add("ip dhcp snooping trust");
        r.AddRange(c.Extra);
        return r;
    }

    static List<string> OspfLines(OspfCfg o)
    {
        var r = new List<string>();
        if (o.RouterId != null) r.Add("router-id " + o.RouterId);
        if (o.Shutdown) r.Add("shutdown");
        if (o.LogAdjOff) r.Add("no log-adjacency-changes");
        else if (o.LogAdjDetail) r.Add("log-adjacency-changes detail");
        if (o.RefBwMbps != 100) r.Add("auto-cost reference-bandwidth " + o.RefBwMbps);
        foreach (var a in o.Areas.Values)
        {
            if (a.Auth != null) r.Add($"area {a.Id} authentication" + (a.Auth.Length > 0 ? " " + a.Auth : ""));
            if (a.Stub) r.Add($"area {a.Id} stub" + (a.NoSummary ? " no-summary" : ""));
            if (a.Nssa) r.Add($"area {a.Id} nssa" + (a.NssaDefaultOriginate ? " default-information-originate" : "") + (a.NoSummary ? " no-summary" : "") + (a.NssaNoRedistribution ? " no-redistribution" : ""));
            if (a.DefaultCost != null) r.Add($"area {a.Id} default-cost {a.DefaultCost}");
            foreach (var rg in a.Ranges) r.Add($"area {a.Id} range {rg.P.Net} {rg.P.Mask}" + (rg.NotAdvertise ? " not-advertise" : "") + (rg.Cost != null ? $" cost {rg.Cost}" : ""));
        }
        if (o.SpfThrottle != null) r.Add("timers throttle spf " + o.SpfThrottle);
        foreach (var rd in o.Redistribute)
        {
            var s = "redistribute " + rd.Proto + (rd.Proto is "bgp" or "ospf" ? " " + rd.ProcId : "");
            if (rd.Metric != null) s += " metric " + rd.Metric;
            if (rd.MetricType != null) s += " metric-type " + rd.MetricType;
            if (rd.Tag != null) s += " tag " + rd.Tag;
            if (rd.RouteMap != null) s += " route-map " + rd.RouteMap;
            r.Add(s);
        }
        if (o.PassiveDefault) r.Add("passive-interface default");
        foreach (var p in o.NoPassive) r.Add("no passive-interface " + p);
        foreach (var p in o.Passive) r.Add("passive-interface " + p);
        foreach (var n in o.Networks) r.Add($"network {n.Addr} {n.Wild} area {n.Area}");
        if (o.DefaultInfo)
            r.Add("default-information originate" + (o.DefaultInfoAlways ? " always" : "") + (o.DefaultInfoMetric != null ? " metric " + o.DefaultInfoMetric : "") + (o.DefaultInfoMetricType != null ? " metric-type " + o.DefaultInfoMetricType : "") + (o.DefaultInfoRouteMap != null ? " route-map " + o.DefaultInfoRouteMap : ""));
        if (o.Distance != null) r.Add("distance " + o.Distance);
        if (o.MaxPathsSet) r.Add("maximum-paths " + o.MaxPaths);
        r.AddRange(o.Extra);
        return r;
    }

    static List<string> BgpLines(BgpCfg b, DeviceConfig dc)
    {
        var r = new List<string>();
        if (b.RouterId != null) r.Add(" bgp router-id " + b.RouterId);
        if (b.LogNeighborChanges) r.Add(" bgp log-neighbor-changes");
        if (b.AlwaysCompareMed) r.Add(" bgp always-compare-med");
        if (b.ClusterId != null) r.Add(" bgp cluster-id " + b.ClusterId);
        if (b.RedistributeInternal) r.Add(" bgp redistribute-internal");
        if (!b.DefaultIpv4Unicast) r.Add(" no bgp default ipv4-unicast");
        if (b.TimersSet) r.Add($" timers bgp {b.Keepalive} {b.Hold}");
        foreach (var n in b.Neighbors.Values)
        {
            var p = " neighbor " + n.Addr;
            r.Add($"{p} remote-as {AsText(n.RemoteAs)}");
            if (n.Description != null) r.Add($"{p} description {n.Description}");
            if (n.Password != null) r.Add($"{p} password {(dc.ServicePasswordEncryption ? "7 " + CiscoPassword.Encode7(n.Password, Seed(n.Password)) : n.Password)}");
            if (n.EbgpMultihop != null) r.Add($"{p} ebgp-multihop {n.EbgpMultihop}");
            if (n.DisableConnectedCheck) r.Add($"{p} disable-connected-check");
            if (n.UpdateSource != null) r.Add($"{p} update-source {n.UpdateSource}");
            if (n.Keepalive != null) r.Add($"{p} timers {n.Keepalive} {n.Hold}");
            if (n.FallOver != null) r.Add($"{p} fall-over" + (n.FallOver.Length > 0 ? " " + n.FallOver : ""));
            if (n.Shutdown) r.Add($"{p} shutdown");
        }
        r.Add(" !");
        r.Add(" address-family ipv4");
        foreach (var (pf, rm) in b.Networks) r.Add($"  network {pf.Net} mask {pf.Mask}" + (rm != null ? " route-map " + rm : ""));
        foreach (var a in b.Aggregates) r.Add($"  aggregate-address {a.P.Net} {a.P.Mask}" + (a.AsSet ? " as-set" : "") + (a.SummaryOnly ? " summary-only" : ""));
        foreach (var rd in b.Redistribute) r.Add("  redistribute " + rd.Proto + (rd.Proto == "ospf" ? " " + rd.ProcId : "") + (rd.Metric != null ? " metric " + rd.Metric : "") + (rd.RouteMap != null ? " route-map " + rd.RouteMap : ""));
        foreach (var n in b.Neighbors.Values)
        {
            var p = "  neighbor " + n.Addr;
            bool act = n.Activate ?? b.DefaultIpv4Unicast;
            if (act) r.Add($"{p} activate");
            if (n.SendCommunity != null) r.Add($"{p} send-community" + (n.SendCommunity.Length > 0 ? " " + n.SendCommunity : ""));
            if (n.RrClient) r.Add($"{p} route-reflector-client");
            if (n.NextHopSelf) r.Add($"{p} next-hop-self");
            if (n.RemovePrivateAs) r.Add($"{p} remove-private-as");
            if (n.AsOverride) r.Add($"{p} as-override");
            if (n.AllowAsIn != null) r.Add($"{p} allowas-in" + (n.AllowAsIn != 3 ? " " + n.AllowAsIn : ""));
            if (n.DefaultOriginate) r.Add($"{p} default-originate");
            if (n.SoftReconfigIn) r.Add($"{p} soft-reconfiguration inbound");
            if (n.Weight != null) r.Add($"{p} weight {n.Weight}");
            if (n.PlIn != null) r.Add($"{p} prefix-list {n.PlIn} in");
            if (n.PlOut != null) r.Add($"{p} prefix-list {n.PlOut} out");
            if (n.RmIn != null) r.Add($"{p} route-map {n.RmIn} in");
            if (n.RmOut != null) r.Add($"{p} route-map {n.RmOut} out");
            if (n.MaxPrefix != null) r.Add($"{p} maximum-prefix {n.MaxPrefix}");
        }
        if (b.MaxPaths != 1) r.Add("  maximum-paths " + b.MaxPaths);
        if (b.MaxPathsIbgp != 1) r.Add("  maximum-paths ibgp " + b.MaxPathsIbgp);
        if (b.DistExt != 20 || b.DistInt != 200 || b.DistLocal != 200) r.Add($"  distance bgp {b.DistExt} {b.DistInt} {b.DistLocal}");
        r.Add(" exit-address-family");
        return r;
    }

    /// <summary>line 設定を「内容が同じ連続した行」にまとめる(vty 4 と 5 の間では区切る)。</summary>
    static List<(string Header, LineCfg Cfg)> GroupLines(List<LineCfg> lines)
    {
        var res = new List<(string, LineCfg)>();
        foreach (var kind in new[] { "con", "aux", "vty" })
        {
            var ls = lines.Where(l => l.Kind == kind).OrderBy(l => l.From).ToList();
            int i = 0;
            while (i < ls.Count)
            {
                int j = i;
                while (j + 1 < ls.Count && ls[j + 1].From == ls[j].To + 1 && Sig(ls[j + 1]) == Sig(ls[i]) && !(kind == "vty" && ls[j].To == 4)) j++;
                var hdr = kind switch { "con" => "line con 0", "aux" => "line aux 0", _ => ls[i].From == ls[j].To ? $"line vty {ls[i].From}" : $"line vty {ls[i].From} {ls[j].To}" };
                res.Add((hdr, ls[i]));
                i = j + 1;
            }
        }
        return res;
    }

    static string Sig(LineCfg l) => string.Join("|", l.ExecTimeoutMin, l.ExecTimeoutSec, l.ExecTimeoutSet, l.Password, l.Login, l.TransportInput, l.TransportOutput, l.AccessClassIn, l.AccessClassVrfAlso, l.LoggingSync, l.Privilege, l.Stopbits1, l.Length, l.AuthorizationExec);

    static List<string> LineLines(LineCfg l, DeviceConfig c)
    {
        var r = new List<string>();
        if (l.AccessClassIn != null) r.Add($"access-class {l.AccessClassIn} in" + (l.AccessClassVrfAlso ? " vrf-also" : ""));
        if (l.ExecTimeoutSet) r.Add($"exec-timeout {l.ExecTimeoutMin} {l.ExecTimeoutSec}");
        if (l.Privilege != null) r.Add("privilege level " + l.Privilege);
        if (l.Password != null) r.Add("password " + Enc7(c, l.Password));
        if (l.LoggingSync) r.Add("logging synchronous");
        if (l.AuthorizationExec != null) r.Add("authorization exec " + l.AuthorizationExec);
        if (l.Login == "login") r.Add("login");
        else if (l.Login == "local") r.Add("login local");
        else if (l.Login?.StartsWith("auth:") == true) r.Add("login authentication " + l.Login[5..]);
        if (l.Length != null) r.Add("length " + l.Length);
        if (l.Stopbits1) r.Add("stopbits 1");
        if (l.TransportInput != null) r.Add("transport input " + l.TransportInput);
        if (l.TransportOutput != null) r.Add("transport output " + l.TransportOutput);
        return r;
    }
}
