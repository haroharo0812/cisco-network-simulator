using System.Text;

namespace CiscoSim.Engine;

public static partial class NxShow
{
    // ======================= show ip route =======================
    static string ProtoLabel(Device d, Route r)
    {
        if (r.Code is "C") return "direct";
        if (r.Code is "L") return "local";
        if (r.Code.StartsWith("S")) return "static";
        if (r.Code.StartsWith("O"))
        {
            var pid = (r.Src as OspfProc)?.Pid ?? d.Cfg.Ospf.Keys.FirstOrDefault();
            var t = r.Summary ? "discard" : r.Code switch { "O" => "intra", "O IA" => "inter", "O E1" => "type-1", "O E2" => "type-2", "O N1" => "nssa type-1", "O N2" => "nssa type-2", _ => "intra" };
            return $"ospf-{pid}, {t}" + (r.Tag is int tg && r.Code is "O E1" or "O E2" or "O N1" or "O N2" ? $", tag {tg}" : "");
        }
        if (r.Code.StartsWith("B")) return $"bgp-{d.Cfg.Bgp?.Asn}, {((r.Src as BgpPath)?.Ibgp == true ? "internal" : "external")}, tag {((r.Src as BgpPath)?.AsPath.FirstOrDefault() ?? d.Cfg.Bgp?.Asn ?? 0)}";
        return r.Proto;
    }

    static string ViaIf(Iface i) => i == null ? "" : i.Kind == IfKind.Mgmt ? "mgmt0" : i.Kind == IfKind.Null ? "Null0" : i.Short;

    static void Route(CmdCtx c)
    {
        var d = c.Dev;
        var vrfs = c.A.Has("all") ? new[] { "" }.Concat(d.Cfg.Vrfs.Keys).Distinct().ToList() : new List<string> { c.A.Str("vrf") is string v && v != "default" ? v : "" };
        var sb = new StringBuilder();
        foreach (var vrf in vrfs)
        {
            var list = d.Op.RibOf(vrf).ToList();
            // HSRP の仮想 IP(Active のとき、ローカルの /32 経路として入る)
            var hsrp = d.Op.Hsrp.Where(h => h.State == "Active" && h.Vip != null && h.Iface.Vrf == vrf).ToList();
            if (c.A.Has("sum"))
            {
                sb.Append($"IP Route Table for VRF \"{(vrf == "" ? "default" : vrf)}\"\nTotal number of routes: {list.Count + hsrp.Count}\nTotal number of paths:  {list.Sum(r => r.Nhs.Count) + hsrp.Count}\n\n");
                sb.Append("Best paths per protocol:      Backup paths per protocol:\n");
                foreach (var g in list.GroupBy(r => r.Code is "C" ? "direct" : r.Code is "L" ? "local" : r.Code.StartsWith("O") ? "ospf-" + d.Cfg.Ospf.Keys.FirstOrDefault() : r.Code.StartsWith("B") ? "bgp-" + d.Cfg.Bgp?.Asn : r.Code.StartsWith("S") ? "static" : r.Proto))
                    sb.Append($"  {Pad(g.Key, 12)}: {g.Sum(r => r.Nhs.Count),-16}\n");
                if (hsrp.Count > 0) sb.Append($"  {Pad("hsrp", 12)}: {hsrp.Count,-16}\n");
                sb.Append("\nNumber of routes per mask-length:\n");
                foreach (var g in list.GroupBy(r => r.P.Len).OrderBy(g => g.Key)) sb.Append($"  /{g.Key}: {g.Count(),-5}");
                sb.Append("\n\n");
                continue;
            }
            sb.Append($"IP Route Table for VRF \"{(vrf == "" ? "default" : vrf)}\"\n'*' denotes best ucast next-hop\n'**' denotes best mcast next-hop\n'[x/y]' denotes [preference/metric]\n'%<string>' in via output denotes VRF <string>\n\n");
            var proto = c.A.Str("proto");
            IEnumerable<(Pfx P, List<string> Vias, bool Attached)> Entries()
            {
                foreach (var g in list.GroupBy(r => r.P).OrderBy(g => g.Key))
                {
                    var vias = new List<string>();
                    bool attached = false;
                    foreach (var r in g.OrderBy(r => r.Code == "L" ? 0 : 1))
                    {
                        if (proto != null && !Matches(r, proto)) continue;
                        attached |= r.Code is "C" or "L";
                        var age = Age(c.Net.Now - r.Since);
                        foreach (var nh in r.Nhs)
                        {
                            if (r.Code is "C" or "L")
                            {
                                var own = r.Code == "L" ? r.P.Net : nh.Out?.PrimaryIp ?? r.P.Net;
                                if (r.Code == "C") own = nh.Out?.Addresses().FirstOrDefault(a => r.P.Contains(a.Addr)).Addr ?? own;
                                vias.Add($"    *via {own}, {ViaIf(nh.Out)}, [0/0], {age}, {ProtoLabel(d, r)}");
                            }
                            else if (nh.Null0 || nh.Out?.Kind == IfKind.Null)
                                vias.Add($"    *via Null0, [{r.Ad}/{r.Metric}], {age}, {ProtoLabel(d, r)}");
                            else if (r.Code.StartsWith("B") || r.Recursive && r.Code.StartsWith("S") && false)
                                vias.Add($"    *via {r.RecursiveNh ?? nh.Ip}, [{r.Ad}/{r.Metric}], {age}, {ProtoLabel(d, r)}");
                            else
                                vias.Add($"    *via {nh.Ip}{(nh.Out != null ? ", " + ViaIf(nh.Out) : "")}, [{r.Ad}/{r.Metric}], {age}, {ProtoLabel(d, r)}");
                        }
                        // ループバックの /32 は local と direct の 2 本
                        if (r.Code == "C" && r.P.Len == 32)
                            vias.Add($"    *via {r.P.Net}, {ViaIf(r.Nhs[0].Out)}, [0/0], {age}, local");
                    }
                    if (vias.Count > 0) yield return (g.Key, vias, attached);
                }
                if (proto is null or "hsrp")
                    foreach (var h in hsrp)
                        yield return (new Pfx(h.Vip.Value, 32), new List<string> { $"    *via {h.Vip}, {ViaIf(h.Iface)}, [0/0], {Age(c.Net.Now - d.BootTime)}, hsrp" }, true);
            }
            var entries = Entries().OrderBy(e => e.P).ToList();
            if (c.A.IpOpt("ip") is Ip ip)
            {
                var best = entries.Where(e => e.P.Contains(ip)).OrderByDescending(e => e.P.Len).FirstOrDefault();
                entries = best.Vias == null ? new() : new() { best };
                if (entries.Count == 0) { sb.Append("Route not found\n"); continue; }
            }
            else if (c.A.HasArg("pfx"))
            {
                var pf = c.A.Pfx("pfx");
                entries = entries.Where(e => e.P == pf).ToList();
                if (entries.Count == 0) { sb.Append("Route not found\n"); continue; }
            }
            foreach (var e in entries)
            {
                sb.Append($"{e.P}, ubest/mbest: {e.Vias.Count}/0{(e.Attached ? ", attached" : "")}\n");
                foreach (var via in e.Vias) sb.Append(via).Append('\n');
            }
            sb.Append('\n');
        }
        c.W(sb.ToString());
    }

    static bool Matches(Route r, string proto) => proto switch
    {
        "ospf" => r.Code.StartsWith("O"),
        "direct" => r.Code == "C",
        "local" => r.Code == "L",
        "static" => r.Code.StartsWith("S"),
        "bgp" => r.Code.StartsWith("B"),
        "hsrp" => false,
        _ => true
    };

    // ======================= ARP =======================
    static void Arp(CmdCtx c)
    {
        var d = c.Dev;
        var vrf = c.A.Has("all") ? null : c.A.Str("vrf") is string v && v != "default" ? v : "";
        var entries = d.St.Arp.Values.Where(e => e.Iface != null && (vrf == null || e.Iface.Vrf == vrf) && !e.Iface.OwnsIp(e.Ip)).Where(e => c.A.IpOpt("ip") is not Ip ip || e.Ip == ip).OrderBy(e => e.Ip).ToList();
        var sb = new StringBuilder();
        sb.Append("\nFlags: * - Adjacencies learnt on non active FHRP router\n       + - Adjacencies synced via CFSoE\n       # - Adjacencies Throttled for Glean\n       CP - Added via L2RIB, Control plane Adjacencies\n       PS - Added via L2RIB, Peer Sync\n       RO - Re-Originated Peer Sync Entry\n       D - Static Adjacencies attached to down interface\n\n");
        sb.Append($"IP ARP Table for context {(vrf == null ? "all" : vrf == "" ? "default" : vrf)}\nTotal number of entries: {entries.Count}\n");
        sb.Append("Address         Age       MAC Address     Interface       Flags\n");
        foreach (var e in entries)
        {
            var age = e.Static ? "   -     " : Age(c.Net.Now - e.Time);
            bool nonActive = d.Op.Hsrp.Any(h => h.Iface == e.Iface && h.State != "Active");
            sb.Append($"{Pad(e.Ip.ToString(), 16)}{Pad(age, 10)}{Pad(e.Mac.ToString(), 16)}{Pad(ViaIf(e.Iface), 16)}{(nonActive ? "*" : "")}\n");
        }
        c.W(sb.ToString());
    }

    // ======================= OSPF =======================
    static string NxState(OspfNbr n) => n.Role is "-" or null ? $"{n.State}/ -" : $"{n.State}/{n.Role}";

    static void OspfNbr(CmdCtx c)
    {
        var d = c.Dev;
        var sb = new StringBuilder();
        foreach (var p in d.Op.Ospf.Values)
        {
            var nbrs = d.Op.OspfNbrs.Where(n => n.Local.Proc == p).OrderBy(n => n.Rid).ToList();
            if (c.A.Has("detail"))
            {
                foreach (var n in nbrs)
                {
                    sb.Append($" Neighbor {n.Rid}, interface address {n.Addr}\n    Process ID {p.Pid} VRF default, in area {n.Local.Area.Dot} via interface {n.Local.If.Name}\n");
                    sb.Append($"    State is {n.State}, {n.Changes} state changes, last change {Age(c.Net.Now - n.Since)}\n");
                    sb.Append($"    Neighbor priority is {n.Prio}\n    DR is {(n.Local.Dr?.Ip.ToString() ?? "0.0.0.0")} BDR is {(n.Local.Bdr?.Ip.ToString() ?? "0.0.0.0")}\n");
                    sb.Append($"    Hello options 0x12, dbd options 0x52\n    Last non-hello packet received never\n    Dead timer due in {IosShow.DeadTimePublic(n, c.Net)}\n\n");
                }
                continue;
            }
            sb.Append($" OSPF Process ID {p.Pid} VRF default\n Total number of neighbors: {nbrs.Count}\n");
            sb.Append(" Neighbor ID     Pri State            Up Time  Address         Interface\n");
            foreach (var n in nbrs)
                sb.Append($" {Pad(n.Rid.ToString(), 15)} {RPad(n.Prio, 3)} {Pad(NxState(n), 16)} {Pad(Age(c.Net.Now - n.Since), 8)} {Pad(n.Addr.ToString(), 15)} {ViaIf(n.Local.If)} \n");
        }
        c.W(sb.ToString());
    }

    static string NxIfState(OspfIf oi) => oi.Passive && oi.NetType != "LOOPBACK" ? (oi.State == "P2P" ? "P2P" : oi.State) : oi.State switch { "LOOP" => "LOOPBACK", "DROTHER" => "DROTHER", _ => oi.State };

    static void OspfIfBrief(CmdCtx c)
    {
        var d = c.Dev;
        var sb = new StringBuilder();
        foreach (var p in d.Op.Ospf.Values)
        {
            sb.Append($" OSPF Process ID {p.Pid} VRF default\n Total number of interface: {p.Ifs.Count}\n");
            sb.Append(" Interface               ID     Area            Cost   State    Neighbors Status\n");
            foreach (var oi in p.Ifs.OrderBy(i => i.If.Type.Order).ThenBy(i => IosRun.SortKey(i.If)))
            {
                int nb = oi.Nbrs.Count(n => n.State == "FULL");
                sb.Append($" {Pad(ViaIf(oi.If), 23)} {RPad(p.Ifs.IndexOf(oi) + 1, 3)}    {Pad(oi.Area.Dot, 15)} {Pad(oi.Cost.ToString(), 6)} {Pad(NxIfState(oi), 8)} {Pad(nb.ToString(), 9)} {(oi.If.Op.Up ? "up" : "down")}  \n");
            }
        }
        c.W(sb.ToString());
    }

    static void OspfIf(CmdCtx c)
    {
        var d = c.Dev;
        var only = IosCli.IfOf(d, c.A.If("if"));
        var sb = new StringBuilder();
        foreach (var p in d.Op.Ospf.Values)
            foreach (var oi in p.Ifs.Where(i => only == null || i.If == only))
            {
                sb.Append($" {oi.If.Name} is up, line protocol is up\n    IP address {oi.Ip}/{oi.Mask.MaskLen()}\n    Process ID {p.Pid} VRF default, area {oi.Area.Dot}\n");
                sb.Append($"    Enabled by interface configuration\n    State {NxIfState(oi)}, Network type {(oi.NetType == "POINT_TO_POINT" ? "P2P" : oi.NetType == "LOOPBACK" ? "LOOPBACK" : "BROADCAST")}, cost {oi.Cost}\n");
                if (oi.Passive) sb.Append("    Passive interface\n");
                if (oi.NetType == "BROADCAST")
                {
                    sb.Append($"    Index {p.Ifs.IndexOf(oi) + 1}, Transmit delay 1 sec, Router Priority {oi.Prio}\n");
                    if (oi.Dr != null) sb.Append($"    Designated Router ID: {oi.Dr.Proc.Rid}, address: {oi.Dr.Ip}\n");
                    if (oi.Bdr != null) sb.Append($"    Backup Designated Router ID: {oi.Bdr.Proc.Rid}, address: {oi.Bdr.Ip}\n");
                }
                else sb.Append($"    Index {p.Ifs.IndexOf(oi) + 1}, Transmit delay 1 sec\n");
                sb.Append($"    {oi.Nbrs.Count} Neighbors, flooding to {oi.Nbrs.Count(n => n.State == "FULL")}, adjacent with {oi.Nbrs.Count(n => n.State == "FULL")}\n");
                sb.Append($"    Timer intervals: Hello {oi.Hello}, Dead {oi.Dead}, Wait {oi.Dead}, Retransmit 5\n      Hello timer due in 00:00:0{(c.Net.ConvergeCount % 9) + 1}\n");
                sb.Append($"    {(oi.Auth == "md5" ? "Message-digest authentication, using key id " + oi.AuthKey.Split(':')[0] : oi.Auth == "plain" ? "Simple authentication" : "No authentication")}\n");
                sb.Append($"    Number of opaque link LSAs: 0, checksum sum 0\n");
            }
        c.W(sb.ToString());
    }

    static void OspfProcShow(CmdCtx c)
    {
        var d = c.Dev;
        var sb = new StringBuilder();
        foreach (var p in d.Op.Ospf.Values)
        {
            var o = p.Cfg;
            sb.Append($"\n Routing Process {p.Pid} with ID {p.Rid} VRF default\n Routing Process Instance Number 1\n Stateful High Availability enabled\n Graceful-restart is configured\n   Grace period: 60 state: Inactive \n   Last graceful restart exit status: None\n");
            sb.Append($" Supports only single TOS(TOS0) routes\n Supports opaque LSA\n{(p.Abr ? " This router is an area border router\n" : "")}{(p.Asbr ? " This router is an autonomous system boundary\n" : "")}");
            sb.Append($" Administrative distance {o.Distance ?? 110}\n Reference Bandwidth is {o.RefBwMbps} Mbps\n SPF throttling delay time of 200.000 msecs,\n   SPF throttling hold time of 1000.000 msecs, \n   SPF throttling maximum wait time of 5000.000 msecs\n");
            sb.Append(" LSA throttling start time of 0.000 msecs,\n   LSA throttling hold interval of 5000.000 msecs, \n   LSA throttling maximum wait time of 5000.000 msecs\n Minimum LSA arrival 1000.000 msec\n LSA group pacing timer 10 secs\n");
            sb.Append($" Maximum paths to destination {(o.MaxPathsSet ? o.MaxPaths : 8)}\n Number of external LSAs {p.Ext.Count}, checksum sum 0x0\n Number of opaque AS LSAs 0, checksum sum 0\n");
            sb.Append($" Number of areas is {p.Areas.Count}, {p.Areas.Count(a => !(o.Areas.TryGetValue(a, out var ac) && (ac.Stub || ac.Nssa)))} normal, {p.Areas.Count(a => o.Areas.TryGetValue(a, out var ac) && ac.Stub)} stub, {p.Areas.Count(a => o.Areas.TryGetValue(a, out var ac) && ac.Nssa)} nssa\n");
            sb.Append($" Number of active areas is {p.Areas.Count}, {p.Areas.Count} normal, 0 stub, 0 nssa\n Install discard route for summarized external routes.\n Install discard route for summarized internal routes.\n");
            foreach (var a in p.Areas.OrderBy(x => x))
            {
                var ifs = p.Ifs.Where(i => i.Area.V == a).ToList();
                sb.Append($"   Area {(a == 0 ? "BACKBONE(0.0.0.0)" : "(" + new Ip(a) + ")")} \n        Area has existed for {Age(c.Net.Now - d.BootTime)}\n        Interfaces in this area: {ifs.Count} Active interfaces: {ifs.Count(i => i.If.Op.Up)}\n        Passive interfaces: {ifs.Count(i => i.Passive)}  Loopback interfaces: {ifs.Count(i => i.NetType == "LOOPBACK")}\n        No authentication available\n        SPF calculation has run {Math.Max(1, p.SpfRuns)} times\n         Last SPF ran for 0.000321s\n");
                if (o.Areas.TryGetValue(a, out var ac))
                    foreach (var r in ac.Ranges) sb.Append($"        Area ranges are\n        {r.P} {(r.NotAdvertise ? "DoNotAdvertise" : "Passive (Num nets: 1)")} Advertise\n");
                sb.Append($"        Number of LSAs: {(p.Lsdb.TryGetValue(a, out var db) ? db.Count : 0)}, checksum sum 0x{(a + 0x3a5f1):x}\n");
            }
        }
        c.W(sb.ToString());
    }

    static void OspfDb(CmdCtx c)
    {
        var d = c.Dev; var now = c.Net.Now;
        var sb = new StringBuilder();
        foreach (var p in d.Op.Ospf.Values)
        {
            sb.Append($"        OSPF Router with ID ({p.Rid}) (Process ID {p.Pid} VRF default)\n");
            foreach (var (area, lsas) in p.Lsdb)
            {
                var aid = new Ip(area).ToString();
                void Sec(string title, int type, bool count)
                {
                    var ls = lsas.Where(l => l.Type == type).OrderBy(l => l.LsId).ToList();
                    if (ls.Count == 0) return;
                    sb.Append($"\n                {title} (Area {aid})\n\nLink ID         ADV Router      Age        Seq#       Checksum{(count ? " Link Count" : "")}\n");
                    foreach (var l in ls) sb.Append($"{Pad(l.LsId.ToString(), 16)}{Pad(l.Adv.ToString(), 16)}{Pad(l.Age(now).ToString(), 11)}0x{l.Seq:x8} 0x{l.Checksum:x4}  {(count ? " " + l.Links.Count : "")}\n");
                }
                Sec("Router Link States", 1, true);
                Sec("Network Link States", 2, false);
                Sec("Summary Network Link States", 3, false);
            }
            var ext = c.Net.ExternalLsas(p).OrderBy(l => l.LsId).ToList();
            if (ext.Count > 0)
            {
                sb.Append("\n                Type-5 AS External Link States\n\nLink ID         ADV Router      Age        Seq#       Checksum Tag\n");
                foreach (var l in ext) sb.Append($"{Pad(l.LsId.ToString(), 16)}{Pad(l.Adv.ToString(), 16)}{Pad(l.Age(now).ToString(), 11)}0x{l.Seq:x8} 0x{l.Checksum:x4}   {l.Tag}\n");
            }
        }
        c.W(sb.ToString());
    }

    // ======================= HSRP =======================
    static void Hsrp(CmdCtx c)
    {
        var d = c.Dev;
        var only = IosCli.IfOf(d, c.A.If("if"));
        var list = d.Op.Hsrp.Where(h => only == null || h.Iface == only).OrderBy(h => IosRun.SortKey(h.Iface)).ThenBy(h => h.Cfg.Group).ToList();
        var sb = new StringBuilder();
        if (c.A.Has("brief"))
        {
            sb.Append("*:IPv6 group   #:group belongs to a bundle\n                     P indicates configured to preempt.\n                     |\n");
            sb.Append(" Interface   Grp  Prio P State    Active addr      Standby addr     Group addr\n");
            foreach (var h in list)
            {
                var act = h.State == "Active" ? "local" : h.ActiveIf?.PrimaryIp?.ToString() ?? "unknown";
                var stb = h.State == "Standby" ? "local" : h.StandbyIf?.PrimaryIp?.ToString() ?? "unknown";
                sb.Append($"  {Pad(h.Iface.Short, 12)}{Pad(h.Cfg.Group.ToString(), 5)}{Pad(h.Priority.ToString(), 5)}{(h.Cfg.Preempt ? "P" : " ")} {Pad(h.State, 9)}{Pad(act, 17)}{Pad(stb, 17)}{Pad(h.Vip?.ToString() ?? "unknown", 16)}{(h.Cfg.Vip != null ? "(conf)" : "")}\n");
            }
            c.W(sb.ToString());
            return;
        }
        foreach (var h in list)
        {
            var g = h.Cfg;
            sb.Append($"{h.Iface.Name} - Group {g.Group} (HSRP-V{h.Version}) (IPv4)\n");
            sb.Append($"  Local state is {h.State}, priority {h.Priority} (Cfged {g.Priority}){(g.Preempt ? ", may preempt" : "")}\n");
            if (g.Preempt && g.PreemptDelayMin != null) sb.Append($"    Preemption Delay (Seconds) Minimum:{g.PreemptDelayMin}\n");
            sb.Append($"    Forwarding threshold(for vPC), lower: 1 upper: {g.Priority} \n");
            sb.Append($"  Hellotime {g.Hello} sec, holdtime {g.Hold} sec\n");
            if (h.State is "Active" or "Standby") sb.Append($"  Next hello sent in {(c.Net.ConvergeCount % 3) + 0.504:0.000000} sec(s)\n");
            sb.Append($"  Virtual IP address is {h.Vip?.ToString() ?? "unknown"} ({(g.Vip != null ? "Cfged" : "Learnt")})\n");
            sb.Append($"  Active router is {(h.State == "Active" ? "local" : h.ActiveIf?.PrimaryIp?.ToString() ?? "unknown")}{(h.State != "Active" && h.ActiveIf != null ? $", priority {HPrio(d, h.ActiveIf, g.Group)} expires in {7 + c.Net.ConvergeCount % 3}.{c.Net.ConvergeCount % 997:000}000 sec(s)" : "")}\n");
            sb.Append($"  Standby router is {(h.State == "Standby" ? "local" : h.StandbyIf?.PrimaryIp?.ToString() ?? "unknown")}{(h.State != "Standby" && h.StandbyIf != null ? $" , priority {HPrio(d, h.StandbyIf, g.Group)} expires in {8 + c.Net.ConvergeCount % 2}.{c.Net.ConvergeCount % 991:000}000 sec(s)" : "")}\n");
            sb.Append(g.AuthMd5 != null ? "  Authentication MD5, key-string \"" + g.AuthMd5 + "\"\n" : "  Authentication text \"cisco\"\n");
            sb.Append($"  Virtual mac address is {h.VMac} (Default MAC)\n");
            var changes = d.St.HsrpChanges.TryGetValue(h.Iface.Name + ":" + g.Group, out var n) ? n : 2;
            sb.Append($"  {changes} state changes, last state change {Age(c.Net.Now - d.BootTime.AddMinutes(2))}\n");
            sb.Append($"  IP redundancy name is {g.Name ?? $"hsrp-{h.Iface.Short}-{g.Group}"} (default)\n\n");
        }
        c.W(sb.ToString());
    }

    static int HPrio(Device d, Iface other, int grp) => other.Dev.Op.Hsrp.FirstOrDefault(x => x.Iface == other && x.Cfg.Group == grp)?.Priority ?? 100;

    // ======================= DHCP リレー =======================
    static void DhcpRelay(CmdCtx c)
    {
        var d = c.Dev;
        var sb = new StringBuilder();
        if (!c.A.Has("address"))
        {
            sb.Append($"DHCP relay service is {(d.Cfg.DhcpService ? "enabled" : "disabled")}\nInsertion of option 82 is disabled\nInsertion of VPN suboptions is disabled\nInsertion of cisco suboptions is disabled\nGlobal smart-relay is disabled\nRelay Trusted functionality is disabled\nRelay Trusted Port is Globally disabled\nV4 Relay Source Address HSRP is Globally disabled\n\n");
            sb.Append("Helper addresses are configured on the following interfaces:\n Interface        Relay Address     VRF Name\n -------------    -------------     --------\n");
        }
        else sb.Append("Interface        Relay Address     VRF Name\n-------------    -------------     --------\n");
        foreach (var i in d.Live.Where(i => i.Cfg.Helpers.Count > 0).OrderBy(i => IosRun.SortKey(i)))
            foreach (var h in i.Cfg.Helpers) sb.Append($"{(c.A.Has("address") ? "" : " ")}{Pad(i.Short, 17)}{Pad(h.ToString(), 18)}\n");
        c.W(sb.ToString());
    }

    // ======================= BGP =======================
    static void BgpSummary(CmdCtx c)
    {
        var d = c.Dev; var rt = d.Op.Bgp;
        if (d.Cfg.Bgp == null || rt == null) { c.Wl("BGP summary information for VRF default, address family IPv4 Unicast\n% BGP instance not found"); return; }
        int nets = rt.Table.Count, paths = rt.Table.Values.Sum(l => l.Count);
        var sb = new StringBuilder();
        sb.Append($"BGP summary information for VRF default, address family IPv4 Unicast\nBGP router identifier {rt.Rid}, local AS number {d.Cfg.Bgp.Asn}\n");
        sb.Append($"BGP table version is {rt.TableVersion}, IPv4 Unicast config peers {rt.Sessions.Count}, capable peers {rt.Sessions.Count(s => s.Established)}\n");
        sb.Append($"{nets} network entries and {paths} paths using {nets * 144 + paths * 132} bytes of memory\n");
        int attr = rt.Table.Values.SelectMany(l => l).Select(p => string.Join(" ", p.AsPath) + p.NextHop).Distinct().Count();
        int asp = rt.Table.Values.SelectMany(l => l).Select(p => string.Join(" ", p.AsPath)).Distinct().Count(s => s.Length > 0);
        sb.Append($"BGP attribute entries [{attr}/{attr * 352}], BGP AS path entries [{asp}/{asp * 26}]\nBGP community entries [0/0], BGP clusterlist entries [0/0]\n\n");
        sb.Append("Neighbor        V    AS    MsgRcvd    MsgSent   TblVer  InQ OutQ Up/Down  State/PfxRcd\n");
        foreach (var s in rt.Sessions.OrderBy(s => s.Peer))
        {
            long msgs = s.Established ? (long)(c.Net.Now - s.Since).TotalSeconds / 60 + 5 : 0;
            var up = s.Established ? Age(c.Net.Now - s.Since) : "never";
            sb.Append($"{Pad(s.Peer.ToString(), 16)}4 {RPad(s.RemoteAs, 5)} {RPad(msgs + s.Recv.Count, 10)} {RPad(msgs + s.Sent.Count, 10)} {RPad(s.Established ? rt.TableVersion : 0, 8)} {RPad(0, 4)} {RPad(0, 4)} {Pad(up, 8)} {(s.Established ? s.Recv.Count.ToString() : s.State)}\n");
        }
        c.W(sb.ToString());
    }

    static void BgpTable(CmdCtx c)
    {
        var d = c.Dev; var rt = d.Op.Bgp;
        if (d.Cfg.Bgp == null || rt == null) { c.Wl("% BGP instance not found"); return; }
        var sb = new StringBuilder($"BGP routing table information for VRF default, address family IPv4 Unicast\nBGP table version is {rt.TableVersion}, Local Router ID is {rt.Rid}\n");
        sb.Append("Status: s-suppressed, x-deleted, S-stale, d-dampened, h-history, *-valid, >-best\nPath type: i-internal, e-external, c-confed, l-local, a-aggregate, r-redist, I-injected\nOrigin codes: i - IGP, e - EGP, ? - incomplete, | - multipath, & - backup, 2 - best2\n\n");
        sb.Append("   Network            Next Hop            Metric     LocPrf     Weight Path\n");
        foreach (var (pfx, ps) in rt.Table)
            foreach (var p in ps.OrderByDescending(p => p.Best))
            {
                var t = p.Local ? (p.Aggregate ? "a" : "l") : p.Ibgp ? "i" : "e";
                var st = (p.Valid ? "*" : " ") + (p.Best ? ">" : p.Multipath ? "|" : " ") + t;
                var path = string.Join(" ", p.AsPath) + (p.AsPath.Count > 0 ? " " : "") + p.Origin;
                sb.Append($"{st}{Pad(pfx.ToString(), 19)}{Pad(p.Local ? "0.0.0.0" : p.NextHop.ToString(), 20)}{RPad(p.Med?.ToString() ?? "", 6)}{RPad(p.LocalPref, 11)}{RPad(p.Local ? 32768 : p.Weight, 11)} {path}\n");
            }
        c.W(sb.ToString());
    }

    // ======================= ACL =======================
    static void Acls(CmdCtx c)
    {
        var sb = new StringBuilder();
        foreach (var a in c.Cfg.Acls.Values.Where(a => !c.A.HasArg("name") || a.Name == c.A.Str("name")))
        {
            sb.Append($"\nIP access list {a.Name}\n");
            if (a.NxStats) sb.Append("        statistics per-entry\n");
            foreach (var e in a.Entries) sb.Append($"        {NxRun.AceText(e)}{(a.NxStats && e.Action != "remark" ? $" [match={e.Hits}]" : "")} \n");
        }
        c.W(sb.ToString());
    }
}
