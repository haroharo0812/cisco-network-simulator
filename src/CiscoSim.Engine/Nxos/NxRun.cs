using System.Globalization;
using System.Text;

namespace CiscoSim.Engine;

/// <summary>
/// NX-OS の show running-config。IOS と違い、ブロックの中は 2 文字の字下げ、ブロックの間は空行(「!」は使わない)、
/// feature 行が先頭近くに並び、ルーティング・プロセスは末尾(boot nxos の後)に出る。
/// </summary>
public static class NxRun
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>ctime 形式の時刻(Sat Feb 10 04:16:35 2024)。</summary>
    public static string CTime(DateTime t) => t.ToString("ddd MMM ", Inv) + t.Day.ToString().PadLeft(2) + t.ToString(" HH:mm:ss yyyy", Inv);

    public static string Header(Device d, string command, bool startup = false)
    {
        var net = d.Net;
        var sb = new StringBuilder();
        sb.Append($"\n!Command: {command}\n");
        if (startup) sb.Append($"!Startup config saved at: {CTime(net.DeviceTime(d) - (net.Now - d.StartupSavedAt))}\n");
        else
        {
            var last = d.LastConfigChange == default ? d.BootTime : d.LastConfigChange;
            sb.Append($"!Running configuration last done at: {CTime(net.DeviceTime(d) - (net.Now - last))}\n");
            sb.Append($"!Time: {CTime(net.DeviceTime(d))}\n");
        }
        sb.Append($"\nversion {d.P.SwVersion} Bios:version {d.P.RomVersion} \n");
        return sb.ToString();
    }

    /// <summary>running-config 全体。</summary>
    public static string Render(Device d, bool forStartup = false, bool all = false)
    {
        var c = d.Cfg;
        var sb = new StringBuilder();
        sb.Append(Header(d, forStartup ? "show startup-config" : "show running-config" + (all ? " all" : ""), forStartup));
        sb.Append($"hostname {d.Hostname}\n");
        sb.Append($"vdc {d.Hostname} id 1\n");
        sb.Append("  limit-resource vlan minimum 16 maximum 4094\n  limit-resource vrf minimum 2 maximum 4096\n  limit-resource port-channel minimum 0 maximum 511\n");
        sb.Append("  limit-resource m4route-mem minimum 58 maximum 58\n  limit-resource m6route-mem minimum 8 maximum 8\n\n");
        // feature(NX-OS の表示順)
        string[] order = { "telnet", "nxapi", "bash-shell", "scp-server", "tacacs+", "bgp", "ospf", "eigrp", "pim", "udld", "interface-vlan", "hsrp", "vrrp", "lacp", "dhcp", "vpc", "lldp", "bfd" };
        foreach (var f in order.Where(c.Features.Contains)) sb.Append($"feature {f}\n");
        foreach (var f in c.Features.Where(f => !order.Contains(f) && f != "ssh")) sb.Append($"feature {f}\n");
        if (!c.Features.Contains("ssh")) sb.Append("no feature ssh\n");
        sb.Append('\n');
        if (c.ExtraGlobal.Contains("no password strength-check")) sb.Append("no password strength-check\n");
        foreach (var u in c.Users.Values.OrderBy(u => u.Name == "admin" ? 0 : 1).ThenBy(u => u.Name, StringComparer.Ordinal))
            sb.Append($"username {u.Name} password 5 {u.Hash}  role {u.NxRole ?? "network-operator"}\n");
        if (c.BannerMotd != null) sb.Append($"banner motd #{c.BannerMotd}#\n");
        if (!c.DomainLookup) sb.Append("no ip domain-lookup\n"); else sb.Append("ip domain-lookup\n");
        if (c.DomainName != null) sb.Append($"ip domain-name {c.DomainName}\n");
        foreach (var ns in c.NameServers) sb.Append($"ip name-server {ns}\n");
        if (c.TzName != null) sb.Append($"clock timezone {c.TzName} {c.TzHours} {c.TzMins}\n");
        if (c.RsaModulus is int rsa && rsa != 1024) sb.Append($"ssh key rsa {rsa}\n");
        foreach (var x in c.ExtraGlobal.Where(x => x.StartsWith("copp "))) sb.Append(x).Append('\n');
        if (!c.ExtraGlobal.Any(x => x.StartsWith("copp "))) sb.Append("copp profile strict\n");
        foreach (var x in c.ExtraGlobal.Where(x => x.StartsWith("system default"))) sb.Append(x).Append('\n');
        if (c.PortChannelLoadBalance != null) sb.Append($"port-channel load-balance {c.PortChannelLoadBalance}\n");
        if (c.LacpSystemPriority is int lsp) sb.Append($"lacp system-priority {lsp}\n");
        sb.Append("rmon event 1 description FATAL(1) owner PMON@FATAL\nrmon event 2 description CRITICAL(2) owner PMON@CRITICAL\nrmon event 3 description ERROR(3) owner PMON@ERROR\nrmon event 4 description WARNING(4) owner PMON@WARNING\nrmon event 5 description INFORMATION(5) owner PMON@INFO\n");
        foreach (var n in c.NtpServers) sb.Append($"ntp server {n.Ip}{(n.Prefer ? " prefer" : "")} use-vrf {n.Key ?? "default"}\n");
        sb.Append('\n');
        foreach (var a in c.Acls.Values) sb.Append(Acl(a));
        foreach (var r in c.StaticRoutes.Where(r => r.Vrf == null)) sb.Append(Static(r)).Append('\n');
        foreach (var pl in c.PrefixLists.Values)
            foreach (var e in pl.Entries) sb.Append($"ip prefix-list {pl.Name} seq {e.Seq} {(e.Permit ? "permit" : "deny")} {e.P}{(e.Ge != null ? " ge " + e.Ge : "")}{(e.Le != null ? " le " + e.Le : "")} \n");
        // VLAN: 最初に一覧(範囲表記)、名前のある VLAN を個別に
        var vset = new VlanSet();
        foreach (var v in c.Vlans.Keys) vset.Add(v);
        sb.Append($"vlan {vset}\n");
        foreach (var v in c.Vlans.Values.Where(v => v.Name != null || v.Shutdown || v.Suspended))
        {
            sb.Append($"vlan {v.Id}\n");
            if (v.Name != null) sb.Append($"  name {v.Name}\n");
            if (v.Suspended) sb.Append("  state suspend\n");
            if (v.Shutdown) sb.Append("  shutdown\n");
        }
        sb.Append('\n');
        if (c.StpMode == "mst") sb.Append("spanning-tree mode mst\n");
        if (c.StpPathcostLong) sb.Append("spanning-tree pathcost method long\n");
        if (c.StpPortfastDefault) sb.Append("spanning-tree port type edge default\n");
        if (c.StpBpduguardDefault) sb.Append("spanning-tree port type edge bpduguard default\n");
        foreach (var g in c.StpPriority.GroupBy(kv => kv.Value))
        {
            var s = new VlanSet();
            foreach (var kv in g) s.Add(kv.Key);
            sb.Append($"spanning-tree vlan {s} priority {g.Key}\n");
        }
        foreach (var rm in c.RouteMaps.Values)
            foreach (var e in rm.Entries.Values)
            {
                sb.Append($"route-map {rm.Name} {(e.Permit ? "permit" : "deny")} {e.Seq}\n");
                if (e.Description != null) sb.Append($"  description {e.Description}\n");
                foreach (var p in e.MatchPrefixLists) sb.Append($"  match ip address prefix-list {p} \n");
                foreach (var p in e.MatchInterfaces) sb.Append($"  match interface {p} \n");
                if (e.MatchTag != null) sb.Append($"  match tag {e.MatchTag} \n");
                if (e.SetMetric != null) sb.Append($"  set metric {e.SetMetric}\n");
                if (e.SetMetricType != null) sb.Append($"  set metric-type {e.SetMetricType}\n");
                if (e.SetTag != null) sb.Append($"  set tag {e.SetTag}\n");
                if (e.SetLocalPref != null) sb.Append($"  set local-preference {e.SetLocalPref}\n");
            }
        if (c.Features.Contains("dhcp"))
        {
            sb.Append(c.DhcpService ? "service dhcp\n" : "no service dhcp\n");
            sb.Append(c.DhcpRelayInfoTrustAll || true ? "ip dhcp relay\n" : "");
        }
        foreach (var v in c.Vrfs.Values.OrderBy(v => v.Name == "management" ? 0 : 1).ThenBy(v => v.Name, StringComparer.Ordinal))
        {
            sb.Append($"vrf context {v.Name}\n");
            if (v.Description != null) sb.Append($"  description {v.Description}\n");
            foreach (var r in c.StaticRoutes.Where(r => r.Vrf == v.Name)) sb.Append("  ").Append(Static(r)).Append('\n');
        }
        if (c.VpcDomain is VpcDomainCfg vd)
        {
            sb.Append($"vpc domain {vd.Id}\n");
            if (vd.PeerSwitch) sb.Append("  peer-switch\n");
            if (vd.RolePriority != null) sb.Append($"  role priority {vd.RolePriority}\n");
            if (vd.SystemPriority != null) sb.Append($"  system-priority {vd.SystemPriority}\n");
            if (vd.KeepaliveDest != null) sb.Append($"  peer-keepalive destination {vd.KeepaliveDest}{(vd.KeepaliveSrc != null ? " source " + vd.KeepaliveSrc : "")}{(vd.KeepaliveVrf != null && vd.KeepaliveVrf != "management" ? " vrf " + vd.KeepaliveVrf : "")}\n");
            if (vd.DelayRestore != null) sb.Append($"  delay restore {vd.DelayRestore}\n");
            if (vd.PeerGateway) sb.Append("  peer-gateway\n");
            if (vd.AutoRecovery) sb.Append("  auto-recovery\n");
            if (vd.IpArpSynchronize) sb.Append("  ip arp synchronize\n");
        }
        sb.Append('\n');
        foreach (var i in Ordered(d))
        {
            sb.Append('\n').Append("interface ").Append(i.Name).Append('\n');
            foreach (var l in IfaceLines(i, all)) sb.Append(l).Append('\n');
        }
        sb.Append("icam monitor scale\n\n");
        var con = c.Lines.FirstOrDefault(l => l.Kind == "con");
        sb.Append("line console\n");
        if (con?.ExecTimeoutSet == true) sb.Append($"  exec-timeout {con.ExecTimeoutMin}\n");
        var vty = c.Lines.FirstOrDefault(l => l.Kind == "vty");
        sb.Append("line vty\n");
        if (vty?.ExecTimeoutSet == true) sb.Append($"  exec-timeout {vty.ExecTimeoutMin}\n");
        if (vty?.AccessClassIn != null) sb.Append($"  access-class {vty.AccessClassIn} in\n");
        foreach (var x in c.ExtraGlobal.Where(x => x.StartsWith("line-vty-session-limit "))) sb.Append($"  session-limit {x.Split(' ')[1]}\n");
        sb.Append($"boot nxos bootflash:/{d.P.SysImage.Replace("bootflash:///", "")} \n");
        foreach (var o in c.Ospf.Values) sb.Append(Ospf(o));
        if (c.Bgp != null) sb.Append(Bgp(c.Bgp));
        foreach (var h in c.LoggingHosts) sb.Append($"logging server {h} 5 use-vrf default\n");
        if (c.LoggingConsoleOff) sb.Append("no logging console\n");
        else if (c.LoggingConsoleLevel != null) sb.Append($"logging console {c.LoggingConsoleLevel}\n");
        sb.Append('\n');
        return sb.ToString();
    }

    /// <summary>NX-OS の running-config でのインターフェースの並び(Vlan → port-channel → Ethernet → mgmt → loopback)。</summary>
    public static IEnumerable<Iface> Ordered(Device d)
    {
        int Rank(Iface i) => i.Kind switch { IfKind.Svi => 0, IfKind.PortChannel => 1, IfKind.Physical => 2, IfKind.Mgmt => 3, IfKind.Loopback => 4, _ => 5 };
        return d.Live.Where(i => i.Kind is IfKind.Svi or IfKind.PortChannel or IfKind.Physical or IfKind.Mgmt or IfKind.Loopback)
                     .OrderBy(Rank).ThenBy(IosRun.SortKey);
    }

    static string Static(StaticRoute r)
    {
        var sb = new StringBuilder($"ip route {r.P}");
        if (r.Iface != null) sb.Append(' ').Append(r.Iface == "Null0" ? "Null0" : r.Iface);
        if (r.Nh != null) sb.Append(' ').Append(r.Nh);
        if (r.Name != null) sb.Append(" name ").Append(r.Name);
        if (r.Tag != null) sb.Append(" tag ").Append(r.Tag);
        if (r.Ad != 1) sb.Append(' ').Append(r.Ad);
        return sb.ToString();
    }

    public static string Acl(Acl a)
    {
        var sb = new StringBuilder($"ip access-list {a.Name}\n");
        if (a.NxStats) sb.Append("  statistics per-entry\n");
        foreach (var e in a.Entries) sb.Append("  ").Append(AceText(e)).Append('\n');
        return sb.ToString();
    }

    public static string AceText(Ace e)
    {
        if (e.Action == "remark") return $"{e.Seq} remark {e.Remark}";
        var sb = new StringBuilder($"{e.Seq} {e.Action} {e.Proto} {Addr(e.Src)}");
        if (e.SrcPort != null) sb.Append(' ').Append(Port(e.SrcPort));
        sb.Append(' ').Append(Addr(e.Dst));
        if (e.DstPort != null) sb.Append(' ').Append(Port(e.DstPort));
        if (e.IcmpName != null) sb.Append(' ').Append(e.IcmpName);
        if (e.Established) sb.Append(" established");
        if (e.Log) sb.Append(" log");
        return sb.ToString();
    }

    static string Addr(WildAddr w)
    {
        if (w.Wild == Ip.Broadcast) return "any";
        int len = new Ip(~w.Wild.V).MaskLen();
        if (len >= 0) return $"{w.Addr}/{len}";
        return $"{w.Addr} {w.Wild}";
    }

    static string Port(PortOp p) => p.Op == "range" ? $"range {p.P1} {p.P2}" : $"{p.Op} {p.P1}";

    /// <summary>インターフェースの設定行(先頭 2 文字の字下げ込み)。</summary>
    public static List<string> IfaceLines(Iface i, bool all = false)
    {
        var c = i.Cfg;
        var r = new List<string>();
        void L(string s) => r.Add("  " + s);
        if (c.Description != null) L("description " + c.Description);
        if (i.Kind == IfKind.Svi && !i.AdminDown) L("no shutdown");
        if (i.Kind is IfKind.Physical or IfKind.PortChannel)
        {
            if (!i.IsSwitchport) L("no switchport");
            else
            {
                if (c.Mode == SwMode.Trunk) L("switchport mode trunk");
                if (c.Mode != SwMode.Trunk && c.AccessVlan != 1) L($"switchport access vlan {c.AccessVlan}");
                if (c.Mode == SwMode.Trunk && c.NativeVlan != 1) L($"switchport trunk native vlan {c.NativeVlan}");
                if (c.Mode == SwMode.Trunk && !c.Allowed.IsAll) L($"switchport trunk allowed vlan {(c.Allowed.IsEmpty ? "none" : c.Allowed.ToString())}");
            }
            if (c.NxPortType != null && !(c.VpcPeerLink && c.NxPortType == "network")) L($"spanning-tree port type {c.NxPortType}");
            if (c.BpduGuard != null) L($"spanning-tree bpduguard {c.BpduGuard}");
            if (c.StpGuard != null) L($"spanning-tree guard {c.StpGuard}");
            if (c.StpCost != null) L($"spanning-tree cost {c.StpCost}");
            if (c.StpPortPriority != null) L($"spanning-tree port-priority {c.StpPortPriority}");
            if (c.VpcPeerLink) { L("spanning-tree port type network"); L("vpc peer-link"); }
            if (c.Vpc != null) L($"vpc {c.Vpc}");
        }
        if (c.Speed != null) L("speed " + c.Speed);
        if (c.Duplex != null) L("duplex " + c.Duplex);
        if (c.Mtu != null) L($"mtu {c.Mtu}");
        if (c.BandwidthKbps != null) L($"bandwidth {c.BandwidthKbps}");
        if (c.LacpRateFast) L("lacp rate fast");
        if (c.ChannelGroup != null) L($"channel-group {c.ChannelGroup}{(c.ChannelMode is ChMode.Active or ChMode.Passive ? " mode " + (c.ChannelMode == ChMode.Active ? "active" : "passive") : "")}");
        if (!c.CdpEnable) L("no cdp enable");
        if (i.Kind == IfKind.Mgmt || c.Vrf != null) { if (c.Vrf != null) L($"vrf member {c.Vrf}"); }
        if (!c.IpRedirects) L("no ip redirects");
        if (c.IpAddr != null) L($"ip address {c.IpAddr}/{c.IpMask.Value.MaskLen()}");
        foreach (var s in c.Secondaries) L($"ip address {s.Addr}/{s.Mask.MaskLen()} secondary");
        if (c.AclIn != null) L(i.IsSwitchport ? $"ip port access-group {c.AclIn} in" : $"ip access-group {c.AclIn} in");
        if (c.AclOut != null) L($"ip access-group {c.AclOut} out");
        if (c.OspfNetType != null) L($"ip ospf network {c.OspfNetType}");
        if (c.OspfCost != null) L($"ip ospf cost {c.OspfCost}");
        if (c.OspfHello != null) L($"ip ospf hello-interval {c.OspfHello}");
        if (c.OspfDead != null) L($"ip ospf dead-interval {c.OspfDead}");
        if (c.OspfPriority != null) L($"ip ospf priority {c.OspfPriority}");
        if (c.OspfAuth != null) L("ip ospf authentication" + (c.OspfAuth == "message-digest" ? " message-digest" : ""));
        foreach (var k in c.OspfMd5Keys) L($"ip ospf message-digest-key {k.Key} md5 3 {Obfuscate(k.Value)}");
        if (c.NxOspfPassive == true) L("ip ospf passive-interface");
        if (c.NxOspfPassive == false) L("no ip ospf passive-interface");
        if (c.OspfMtuIgnore) L("ip ospf mtu-ignore");
        if (c.OspfPid != null) L($"ip router ospf {c.OspfPid} area {c.OspfArea.Value.Dot}");
        if (c.Hsrp.Count > 0 || c.HsrpVersion != 1)
        {
            if (c.HsrpVersion != 1) L($"hsrp version {c.HsrpVersion}");
            foreach (var g in c.Hsrp.Values)
            {
                L($"hsrp {g.Group} ");
                if (g.AuthMd5 != null) L($"  authentication md5 key-string {g.AuthMd5}");
                if (g.Name != null) L($"  name {g.Name}");
                if (g.Preempt) L("  preempt" + (g.PreemptDelayMin != null ? $" delay minimum {g.PreemptDelayMin}" : ""));
                if (g.Priority != 100) L($"  priority {g.Priority}");
                if (g.TimersSet) L($"  timers {g.Hello} {g.Hold}");
                foreach (var t in g.Tracks) L($"  track {t.Obj} decrement {t.Dec}");
                if (g.Vip != null) L($"  ip {g.Vip}");
                else if (g.VipLearn) L("  ip");
                foreach (var s in g.SecondaryVips) L($"  ip {s} secondary");
            }
        }
        foreach (var h in c.Helpers) L($"ip dhcp relay address {h}");
        if (c.LoadInterval != null) L($"load-interval counter 1 {c.LoadInterval}");
        // 管理状態: 既定と違うときだけ(物理・SVI は既定 shutdown なので no shutdown を明示)
        if (i.Kind is IfKind.Physical or IfKind.PortChannel or IfKind.Loopback)
        {
            if (i.DefaultShutdown && !i.AdminDown) L("no shutdown");
            if (!i.DefaultShutdown && i.AdminDown) L("shutdown");
        }
        return r;
    }

    /// <summary>NX-OS の "3"(暗号化)形式の鍵表示。実機は 3DES だが、ここでは type 7 と同じ可逆な符号化で代用する(startup-config から読み戻せるように)。</summary>
    public static string Obfuscate(string s) => CiscoPassword.Encode7(s, 2);

    public static string Ospf(OspfCfg o)
    {
        var sb = new StringBuilder($"router ospf {o.Pid}\n");
        if (o.Shutdown) sb.Append("  shutdown\n");
        if (o.RouterId != null) sb.Append($"  router-id {o.RouterId}\n");
        if (o.RefBwMbps != 40000) sb.Append(o.RefBwMbps % 1000 == 0 ? $"  auto-cost reference-bandwidth {o.RefBwMbps / 1000} Gbps\n" : $"  auto-cost reference-bandwidth {o.RefBwMbps}\n");
        foreach (var a in o.Areas.Values)
        {
            var id = new Ip(a.Id.V).ToString();
            if (a.Stub) sb.Append($"  area {id} stub{(a.NoSummary ? " no-summary" : "")}\n");
            if (a.Auth != null) sb.Append($"  area {id} authentication{(a.Auth == "message-digest" ? " message-digest" : "")}\n");
            foreach (var rg in a.Ranges) sb.Append($"  area {id} range {rg.P}{(rg.NotAdvertise ? " not-advertise" : "")}{(rg.Cost != null ? " cost " + rg.Cost : "")}\n");
        }
        if (o.DefaultInfo) sb.Append($"  default-information originate{(o.DefaultInfoAlways ? " always" : "")}{(o.DefaultInfoRouteMap != null ? " route-map " + o.DefaultInfoRouteMap : "")}\n");
        foreach (var r in o.Redistribute) sb.Append($"  redistribute {(r.Proto == "connected" ? "direct" : r.Proto)} route-map {r.RouteMap}\n");
        if (o.MaxPathsSet) sb.Append($"  maximum-paths {o.MaxPaths}\n");
        if (o.SpfThrottle != null) sb.Append($"  timers throttle spf {o.SpfThrottle}\n");
        if (o.PassiveDefault) sb.Append("  passive-interface default\n");
        if (o.LogAdjDetail) sb.Append("  log-adjacency-changes detail\n");
        return sb.ToString();
    }

    public static string Bgp(BgpCfg b)
    {
        var sb = new StringBuilder($"router bgp {b.Asn}\n");
        if (b.RouterId != null) sb.Append($"  router-id {b.RouterId}\n");
        if (b.LogNeighborChanges) sb.Append("  log-neighbor-changes\n");
        if (b.Networks.Count > 0 || b.Redistribute.Count > 0 || b.MaxPaths > 1)
        {
            sb.Append("  address-family ipv4 unicast\n");
            foreach (var n in b.Networks) sb.Append($"    network {n.P}{(n.RouteMap != null ? " route-map " + n.RouteMap : "")}\n");
            foreach (var r in b.Redistribute) sb.Append($"    redistribute {(r.Proto == "connected" ? "direct" : r.Proto)} route-map {r.RouteMap}\n");
            if (b.MaxPaths > 1) sb.Append($"    maximum-paths {b.MaxPaths}\n");
        }
        foreach (var n in b.Neighbors.Values)
        {
            sb.Append($"  neighbor {n.Addr}\n");
            if (n.RemoteAs != 0) sb.Append($"    remote-as {n.RemoteAs}\n");
            if (n.Description != null) sb.Append($"    description {n.Description}\n");
            if (n.UpdateSource != null) sb.Append($"    update-source {n.UpdateSource}\n");
            if (n.EbgpMultihop != null) sb.Append($"    ebgp-multihop {n.EbgpMultihop}\n");
            if (n.Password != null) sb.Append($"    password 3 {Obfuscate(n.Password)}\n");
            if (n.Shutdown) sb.Append("    shutdown\n");
            if (n.Activate == true)
            {
                sb.Append("    address-family ipv4 unicast\n");
                if (n.SendCommunity != null) sb.Append(n.SendCommunity == "extended" ? "      send-community extended\n" : "      send-community\n");
                if (n.RmIn != null) sb.Append($"      route-map {n.RmIn} in\n");
                if (n.RmOut != null) sb.Append($"      route-map {n.RmOut} out\n");
                if (n.PlIn != null) sb.Append($"      prefix-list {n.PlIn} in\n");
                if (n.PlOut != null) sb.Append($"      prefix-list {n.PlOut} out\n");
                if (n.NextHopSelf) sb.Append("      next-hop-self\n");
                if (n.AllowAsIn != null) sb.Append($"      allowas-in {n.AllowAsIn}\n");
                if (n.DefaultOriginate) sb.Append("      default-originate\n");
                if (n.SoftReconfigIn) sb.Append("      soft-reconfiguration inbound\n");
            }
        }
        return sb.ToString();
    }
}
