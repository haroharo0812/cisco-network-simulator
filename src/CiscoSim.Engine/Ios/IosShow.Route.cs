using System.Text;

namespace CiscoSim.Engine;

public static partial class IosShow
{
    const string RouteLegend =
        "Codes: L - local, C - connected, S - static, R - RIP, M - mobile, B - BGP\n" +
        "       D - EIGRP, EX - EIGRP external, O - OSPF, IA - OSPF inter area \n" +
        "       N1 - OSPF NSSA external type 1, N2 - OSPF NSSA external type 2\n" +
        "       E1 - OSPF external type 1, E2 - OSPF external type 2, m - OMP\n" +
        "       n - NAT, Ni - NAT inside, No - NAT outside, Nd - NAT DIA\n" +
        "       i - IS-IS, su - IS-IS summary, L1 - IS-IS level-1, L2 - IS-IS level-2\n" +
        "       ia - IS-IS inter area, * - candidate default, U - per-user static route\n" +
        "       H - NHRP, G - NHRP registered, g - NHRP registration summary\n" +
        "       o - ODR, P - periodic downloaded static route, l - LISP\n" +
        "       a - application route\n" +
        "       + - replicated route, % - next hop override, p - overrides from PfR\n" +
        "       & - replicated local route overrides by connected\n\n";

    static string CodeOf(Route r)
    {
        var code = r.Code;
        if (r.P.IsDefault && !code.Contains('*'))
            code = code switch { "S" => "S*", "B" => "B*", "O" => "O*", _ => code.Length > 1 && code[1] == ' ' ? code[0] + "*" + code[2..] : code + "*" };
        return code;
    }

    /// <summary>1 経路の行(分類ヘッダーの下なら indent = 9、ヘッダーなしなら 6)。</summary>
    static string RouteLines(Route r, int indent, Network net)
    {
        var sb = new StringBuilder();
        var code = CodeOf(r);
        var head = Pad(code, indent);
        var age = Age(net.Now - r.Since);
        if (r.Code is "C" or "L")
        {
            sb.Append($"{head}{r.P} is directly connected, {r.Nhs[0].Out.Name}\n");
            return sb.ToString();
        }
        if (r.Summary)
        {
            sb.Append($"{head}{r.P} is a summary, {age}, Null0\n");
            return sb.ToString();
        }
        if (r.Code.StartsWith("S") && r.Nhs.All(n => n.Ip.IsZero))
        {
            foreach (var (n, k) in r.Nhs.Select((n, k) => (n, k)))
                sb.Append(k == 0 ? $"{head}{r.P} is directly connected, {n.Out.Name}\n" : $"{new string(' ', indent + r.P.ToString().Length)} is directly connected, {n.Out.Name}\n");
            return sb.ToString();
        }
        var metric = $"[{r.Ad}/{r.Metric}]";
        var first = true;
        var src = r.Src as StaticRoute;
        IEnumerable<NextHop> nhs = r.Recursive ? r.Nhs.Select(n => n.Ip).Distinct().Select(ip => new NextHop { Ip = ip }) : r.Nhs;
        if (r.Recursive && r.Code.StartsWith("S")) nhs = new[] { new NextHop { Ip = r.RecursiveNh ?? r.Nhs[0].Ip } };
        foreach (var n in nhs)
        {
            var tail = r.Code.StartsWith("S") || r.Code == "B" ? $"via {n.Ip}" : $"via {n.Ip}, {age}, {n.Out?.Name}";
            if (r.Code == "B") tail = $"via {n.Ip}, {age}";
            if (first) sb.Append($"{head}{r.P} {metric} {tail}\n");
            else sb.Append($"{new string(' ', indent + r.P.ToString().Length + 1)}{metric} {tail}\n");
            first = false;
        }
        return sb.ToString();
    }

    public static void IpRoute(CmdCtx c)
    {
        var d = c.Dev;
        var vrf = c.A.Str("vrf") ?? "";
        if (vrf != "" && !d.Cfg.Vrfs.ContainsKey(vrf)) { c.Wl($"% IP routing table {vrf} does not exist"); return; }
        if (d.P.IsSwitch && !d.Cfg.IpRouting && vrf == "")
        {
            c.W($"Default gateway is {(d.Cfg.DefaultGateway?.ToString() ?? "not set")}\n\nHost               Gateway           Last Use    Total Uses  Interface\nICMP redirect cache is empty\n");
            return;
        }
        var proto = c.A.Str("proto");
        var all = d.Op.RibOf(vrf);
        if (proto == "summary") { RouteSummary(c, all, vrf); return; }
        var list = all.Where(r => proto switch
        {
            "connected" => r.Code == "C",
            "local" => r.Code == "L",
            "static" => r.Code.StartsWith("S"),
            "ospf" => r.Code.StartsWith("O"),
            "bgp" => r.Code.StartsWith("B"),
            _ => true
        }).ToList();
        var sb = new StringBuilder();
        if (vrf != "") sb.Append($"\nRouting Table: {vrf}\n");
        sb.Append(RouteLegend);
        var def = all.FirstOrDefault(r => r.P.IsDefault);
        if (def != null)
        {
            var nh = def.Nhs.FirstOrDefault();
            var via = def.Recursive ? def.RecursiveNh?.ToString() ?? nh?.Ip.ToString() : nh != null && !nh.Ip.IsZero ? nh.Ip.ToString() : "0.0.0.0";
            sb.Append($"Gateway of last resort is {via} to network 0.0.0.0\n\n");
        }
        else sb.Append("Gateway of last resort is not set\n\n");
        sb.Append(RouteTable(list, c.Net));
        c.W(sb.ToString());
    }

    /// <summary>クラスフル・ネットワークごとにまとめて表示する(IOS の形式)。</summary>
    static string RouteTable(List<Route> list, Network net)
    {
        var sb = new StringBuilder();
        var items = list.OrderBy(r => r.P.Net.V).ThenBy(r => r.P.Len).ToList();
        var done = new HashSet<Route>();
        foreach (var r in items)
        {
            if (done.Contains(r)) continue;
            int cl = r.P.Net.ClassfulLen();
            if (r.P.Len < cl)
            {
                // スーパーネット・既定経路
                sb.Append(RouteLines(r, 6, net));
                done.Add(r);
                continue;
            }
            var major = new Pfx(r.P.Net, cl);
            var group = items.Where(x => !done.Contains(x) && x.P.Len >= cl && major.Contains(x.P.Net)).ToList();
            foreach (var g in group) done.Add(g);
            if (group.Count == 1 && group[0].P.Len == cl)
            {
                sb.Append(RouteLines(group[0], 6, net));
                continue;
            }
            var masks = group.Select(g => g.P.Len).Distinct().Count();
            int subnets = group.Select(g => g.P).Distinct().Count();
            if (masks == 1) sb.Append($"      {major} is subnetted, {subnets} subnet{(subnets == 1 ? "" : "s")}\n");
            else sb.Append($"      {major} is variably subnetted, {subnets} subnets, {masks} masks\n");
            foreach (var g in group) sb.Append(RouteLines(g, 9, net));
        }
        return sb.ToString();
    }

    static void RouteSummary(CmdCtx c, List<Route> rib, string vrf)
    {
        var sb = new StringBuilder($"IP routing table name is {(vrf == "" ? "default" : vrf)} (0x{(vrf == "" ? 0 : 1)})\nIP routing table maximum-paths is 32\n");
        sb.Append("Route Source    Networks    Subnets     Replicates  Overhead    Memory (bytes)\n");
        foreach (var (name, pred) in new (string, Func<Route, bool>)[] { ("application", _ => false), ("connected", r => r.Code == "C"), ("static", r => r.Code.StartsWith("S")), ("ospf", r => r.Code.StartsWith("O")), ("bgp", r => r.Code.StartsWith("B")), ("local", r => r.Code == "L") })
        {
            var rs = rib.Where(pred).ToList();
            int nets = rs.Count(r => r.P.Len <= r.P.Net.ClassfulLen()), subs = rs.Count - nets;
            if (name is "ospf" && rs.Count == 0) continue;
            if (name is "bgp" && c.Dev.Cfg.Bgp == null) continue;
            sb.Append($"{Pad(name + (name == "ospf" ? " " + c.Dev.Cfg.Ospf.Keys.FirstOrDefault() : name == "bgp" ? " " + c.Dev.Cfg.Bgp?.Asn : ""), 16)}{Pad(nets.ToString(), 12)}{Pad(subs.ToString(), 12)}{Pad("0", 12)}{Pad((rs.Count * 136).ToString(), 12)}{rs.Count * 408}\n");
        }
        sb.Append($"Total           {Pad(rib.Count(r => r.P.Len <= r.P.Net.ClassfulLen()).ToString(), 12)}{Pad(rib.Count(r => r.P.Len > r.P.Net.ClassfulLen()).ToString(), 12)}{Pad("0", 12)}{Pad((rib.Count * 136).ToString(), 12)}{rib.Count * 408}\n");
        c.W(sb.ToString());
    }

    public static void IpRouteOne(CmdCtx c)
    {
        var d = c.Dev;
        var vrf = c.A.Str("vrf") ?? "";
        var ip = c.A.Ip("ip");
        var maskOpt = c.A.IpOpt("mask");
        var rib = d.Op.RibOf(vrf);
        if (c.A.Has("longer-prefixes"))
        {
            var p0 = Pfx.FromMask(ip, maskOpt ?? Ip.MaskFromLen(32));
            var sb0 = new StringBuilder(RouteLegend + "Gateway of last resort is " + (rib.Any(r => r.P.IsDefault) ? "set" : "not set") + "\n\n");
            sb0.Append(RouteTable(rib.Where(r => p0.Contains(r.P)).ToList(), c.Net));
            c.W(sb0.ToString());
            return;
        }
        Route r;
        if (maskOpt != null) r = rib.FirstOrDefault(x => x.P == Pfx.FromMask(ip, maskOpt.Value));
        else r = c.Net.Lookup(d, vrf, ip);
        if (r == null || r.P.IsDefault && maskOpt == null && !ip.IsZero)
        {
            var major = new Pfx(ip, ip.ClassfulLen());
            c.Wl(rib.Any(x => major.Contains(x.P.Net) && x.P.Len >= major.Len) ? "% Subnet not in table" : "% Network not in table");
            return;
        }
        var sb = new StringBuilder($"Routing entry for {r.P}");
        var sameMajor = rib.Count(x => new Pfx(r.P.Net, r.P.Net.ClassfulLen()).Contains(x.P.Net) && x.P.Len >= r.P.Net.ClassfulLen());
        if (sameMajor > 1 && r.P.Len > r.P.Net.ClassfulLen()) sb.Append($", {sameMajor} known subnets\n  Attached (2 connections)\n  Variably subnetted with {rib.Where(x => new Pfx(r.P.Net, r.P.Net.ClassfulLen()).Contains(x.P.Net)).Select(x => x.P.Len).Distinct().Count()} masks\n");
        else sb.Append('\n');
        var redist = new List<string>();
        foreach (var o in d.Cfg.Ospf.Values) if (r.Code is "C" && d.Op.Ospf.TryGetValue(o.Pid, out var op) && op.Ifs.Any(i => i.Net == r.P) || o.Redistribute.Any(x => r.Proto == x.Proto)) redist.Add("ospf " + o.Pid);
        if (d.Cfg.Bgp != null && d.Cfg.Bgp.Redistribute.Any(x => r.Proto == x.Proto || x.Proto == "ospf" && r.Code.StartsWith("O"))) redist.Add("bgp " + d.Cfg.Bgp.Asn);
        switch (r.Proto)
        {
            case "connected":
                sb.Append($"  Known via \"connected\", distance 0, metric 0 (connected, via interface)\n");
                break;
            case "static":
                sb.Append($"  Known via \"static\", distance {r.Ad}, metric 0{(r.Nhs.All(n => n.Ip.IsZero) ? " (connected)" : "")}\n");
                break;
            case "ospf":
            {
                var op = r.Src as OspfProc;
                var type = r.Code switch { "O" => "intra area", "O IA" or "O*IA" => "inter area", "O E1" or "O*E1" => "extern 1", "O E2" or "O*E2" => "extern 2, forward metric " + (r.Metric > 0 ? r.Metric : 1), "O N1" => "NSSA extern 1", "O N2" => "NSSA extern 2", _ => "intra area" };
                sb.Append($"  Known via \"ospf {op?.Pid}\", distance {r.Ad}, metric {r.Metric}, type {type}\n");
                break;
            }
            case "bgp":
            {
                var bp = r.Src as BgpPath;
                sb.Append($"  Known via \"bgp {d.Cfg.Bgp?.Asn}\", distance {r.Ad}, metric {r.Metric}{(bp?.Ibgp == true ? ", type internal" : ", type external")}\n");
                break;
            }
        }
        if (redist.Count > 0) sb.Append($"  Redistributing via {string.Join(", ", redist)}\n");
        if (r.Proto is "ospf" or "bgp")
        {
            var n0 = r.Nhs.FirstOrDefault();
            sb.Append($"  Last update from {(r.Recursive ? r.RecursiveNh : n0?.Ip)}{(n0?.Out != null && !r.Recursive ? " on " + n0.Out.Name : "")}, {Age(c.Net.Now - r.Since)} ago\n");
        }
        sb.Append("  Routing Descriptor Blocks:\n");
        bool firstNh = true;
        foreach (var n in r.Recursive ? r.Nhs.GroupBy(x => x.Ip).Select(g => g.First()) : r.Nhs)
        {
            var star = firstNh ? "*" : " ";
            firstNh = false;
            if (r.Code is "C" or "L" || n.Ip.IsZero && !r.Recursive)
                sb.Append($"  {star} directly connected, via {n.Out?.Name}\n");
            else if (r.Proto == "ospf")
                sb.Append($"  {star} {n.Ip}, from {OspfFrom(r, n)}, {Age(c.Net.Now - r.Since)} ago, via {n.Out?.Name}\n");
            else if (r.Proto == "bgp")
                sb.Append($"  {star} {(r.RecursiveNh ?? n.Ip)}, from {((r.Src as BgpPath)?.FromPeer)}, {Age(c.Net.Now - r.Since)} ago\n");
            else
                sb.Append($"  {star} {n.Ip}{(n.Out != null && !r.Recursive ? ", via " + n.Out.Name : "")}\n");
            sb.Append($"      Route metric is {r.Metric}, traffic share count is 1\n");
            if (r.Proto == "bgp") sb.Append($"      AS Hops {((r.Src as BgpPath)?.AsPath.Count ?? 0)}\n      MPLS label: none\n");
        }
        c.W(sb.ToString());
    }

    static Ip OspfFrom(Route r, NextHop n)
    {
        if (r.Src is not OspfProc p) return n.Ip;
        var nb = p.Ifs.SelectMany(i => i.Nbrs).FirstOrDefault(x => x.Addr == n.Ip);
        return nb?.Rid ?? n.Ip;
    }

    public static void Cef(CmdCtx c)
    {
        var d = c.Dev;
        var ipo = c.A.IpOpt("ip");
        var rib = d.Op.RibOf("");
        var sb = new StringBuilder();
        if (ipo != null)
        {
            var r = c.Net.Lookup(d, "", ipo.Value);
            if (r == null) { c.W("0.0.0.0/0\n  no route\n"); return; }
            sb.Append($"{r.P}\n");
            foreach (var n in r.Nhs)
            {
                if (n.Null0) sb.Append("  attached to Null0\n");
                else if (r.Code is "C") sb.Append($"  attached to {n.Out.Name}\n");
                else if (r.Code is "L") sb.Append($"  receive for {n.Out.Name}\n");
                else sb.Append($"  nexthop {n.Ip} {n.Out?.Name}\n");
            }
            c.W(sb.ToString());
            return;
        }
        sb.Append("Prefix               Next Hop             Interface\n");
        foreach (var r in rib)
            foreach (var n in r.Nhs)
                sb.Append($"{Pad(r.P.ToString(), 21)}{Pad(r.Code == "L" ? "receive" : r.Code == "C" ? "attached" : n.Null0 ? "drop" : n.Ip.ToString(), 21)}{(n.Null0 ? "Null0" : n.Out?.Name)}\n");
        c.W(sb.ToString());
    }

    public static void IpProtocols(CmdCtx c)
    {
        var d = c.Dev;
        var sb = new StringBuilder("*** IP Routing is NSF aware ***\n\n");
        sb.Append("Routing Protocol is \"application\"\n  Sending updates every 0 seconds\n  Invalid after 0 seconds, hold down 0, flushed after 0\n  Outgoing update filter list for all interfaces is not set\n  Incoming update filter list for all interfaces is not set\n  Maximum path: 32\n  Routing for Networks:\n  Routing Information Sources:\n    Gateway         Distance      Last Update\n  Distance: (default is 4)\n\n");
        foreach (var o in d.Cfg.Ospf.Values)
        {
            d.Op.Ospf.TryGetValue(o.Pid, out var p);
            sb.Append($"Routing Protocol is \"ospf {o.Pid}\"\n  Outgoing update filter list for all interfaces is not set\n  Incoming update filter list for all interfaces is not set\n");
            sb.Append($"  Router ID {p?.Rid}\n");
            if (p?.Asbr == true) sb.Append("  It is an autonomous system boundary router\n  Redistributing External Routes from,\n" + string.Join("", o.Redistribute.Select(r => $"    {r.Proto}{(r.Proto is "bgp" or "ospf" ? " " + r.ProcId : "")}, includes subnets in redistribution\n")));
            var areas = p?.Areas ?? new HashSet<uint>();
            int normal = areas.Count(a => !(o.Areas.GetValueOrDefault(a)?.Stub == true || o.Areas.GetValueOrDefault(a)?.Nssa == true)), stub = areas.Count(a => o.Areas.GetValueOrDefault(a)?.Stub == true), nssa = areas.Count(a => o.Areas.GetValueOrDefault(a)?.Nssa == true);
            sb.Append($"  Number of areas in this router is {areas.Count}. {normal} normal {stub} stub {nssa} nssa\n  Maximum path: {o.MaxPaths}\n  Routing for Networks:\n");
            foreach (var n in o.Networks) sb.Append($"    {n.Addr} {n.Wild} area {n.Area}\n");
            var ifArea = d.Live.Where(i => i.Cfg.OspfPid == o.Pid).ToList();
            if (ifArea.Count > 0) { sb.Append("  Routing on Interfaces Configured Explicitly (Area 0):\n"); foreach (var i in ifArea) sb.Append($"    {i.Name}\n"); }
            var passive = p?.Ifs.Where(i => i.Passive).Select(i => i.If.Name).ToList() ?? new();
            if (passive.Count > 0) { sb.Append("  Passive Interface(s):\n"); foreach (var x in passive) sb.Append($"    {x}\n"); }
            sb.Append("  Routing Information Sources:\n    Gateway         Distance      Last Update\n");
            foreach (var g in (p?.Routes ?? new()).Where(r => !r.Summary).Select(r => r.Src).Distinct())
            {
            }
            var srcs = d.Op.RibOf("").Where(r => r.Src == p).SelectMany(r => r.Nhs).Select(n => OspfFrom(new Route { Src = p }, n)).Distinct().OrderBy(x => x);
            foreach (var s in srcs) sb.Append($"    {Pad(s.ToString(), 16)}{RPad(o.Distance ?? 110, 8)}      {Age(c.Net.Now - d.BootTime.AddMinutes(3))}\n");
            sb.Append($"  Distance: (default is {o.Distance ?? 110})\n\n");
        }
        if (d.Cfg.Bgp is BgpCfg b)
        {
            sb.Append($"Routing Protocol is \"bgp {b.Asn}\"\n  Outgoing update filter list for all interfaces is not set\n  Incoming update filter list for all interfaces is not set\n  IGP synchronization is disabled\n  Automatic route summarization is disabled\n");
            if (b.Redistribute.Count > 0) sb.Append("  Redistributing: " + string.Join(", ", b.Redistribute.Select(r => r.Proto + (r.Proto == "ospf" ? " " + r.ProcId : ""))) + "\n");
            foreach (var n in b.Neighbors.Values.Where(n => n.RmIn != null || n.RmOut != null))
                sb.Append($"  Neighbor(s):\n    Address          FiltIn FiltOut DistIn DistOut Weight RouteMap\n    {Pad(n.Addr.ToString(), 17)}                                          {n.RmIn ?? n.RmOut}\n");
            sb.Append($"  Maximum path: {b.MaxPaths}\n  Routing Information Sources:\n    Gateway         Distance      Last Update\n");
            if (d.Op.Bgp != null) foreach (var s in d.Op.Bgp.Sessions.Where(s => s.Established)) sb.Append($"    {Pad(s.Peer.ToString(), 16)}{RPad(s.Ibgp ? b.DistInt : b.DistExt, 8)}      {Age(c.Net.Now - s.Since)}\n");
            sb.Append($"  Distance: external {b.DistExt} internal {b.DistInt} local {b.DistLocal}\n\n");
        }
        c.W(sb.ToString());
    }

    // ======================= OSPF =======================
    public static string DeadTimePublic(OspfNbr n, Network net) => DeadTime(n, net);

    static string DeadTime(OspfNbr n, Network net)
    {
        int dead = n.Local.Dead, hello = n.Local.Hello;
        int left = dead - (int)((net.Now - n.Since).TotalSeconds % hello);
        return $"00:00:{Math.Clamp(left, 0, 59):D2}";
    }

    public static void Ospf(CmdCtx c)
    {
        var d = c.Dev;
        var sb = new StringBuilder();
        foreach (var o in d.Cfg.Ospf.Values.Where(o => c.A.IntOpt("pid") == null || o.Pid == c.A.IntOpt("pid")))
        {
            d.Op.Ospf.TryGetValue(o.Pid, out var p);
            sb.Append($" Routing Process \"ospf {o.Pid}\" with ID {p?.Rid}\n Start time: {Age(d.BootTime.AddSeconds(30) - d.BootTime)}.{H(d.Name) % 1000:D3}, Time elapsed: {Age(c.Net.Now - d.BootTime)}.{H(d.Name + "e") % 1000:D3}\n");
            sb.Append(" Supports only single TOS(TOS0) routes\n Supports opaque LSA\n Supports Link-local Signaling (LLS)\n Supports area transit capability\n Supports NSSA (compatible with RFC 3101)\n Supports Database Exchange Summary List Optimization (RFC 5243)\n Event-log enabled, Maximum number of events: 1000, Mode: cyclic\n");
            if (p?.Abr == true) sb.Append(" It is an area border router\n");
            if (p?.Asbr == true)
            {
                sb.Append(" It is an autonomous system boundary router\n Redistributing External Routes from,\n");
                foreach (var r in o.Redistribute) sb.Append($"    {r.Proto}{(r.Proto is "bgp" or "ospf" ? " " + r.ProcId : "")}, includes subnets in redistribution\n");
                if (o.DefaultInfo) sb.Append($" Originating default route{(o.DefaultInfoAlways ? " (always)" : "")}\n");
            }
            sb.Append(" Router is not originating router-LSAs with maximum metric\n Initial SPF schedule delay 50 msecs\n Minimum hold time between two consecutive SPFs 200 msecs\n Maximum wait time between two consecutive SPFs 5000 msecs\n Incremental-SPF disabled\n Initial LSA throttle delay 50 msecs\n Minimum hold time for LSA throttle 200 msecs\n Maximum wait time for LSA throttle 5000 msecs\n Minimum LSA arrival 100 msecs\n LSA group pacing timer 240 secs\n Interface flood pacing timer 33 msecs\n Retransmission pacing timer 66 msecs\n EXCHANGE/LOADING adjacency limit: initial 300, process maximum 300\n");
            var ext = p == null ? new List<Lsa>() : c.Net.ExternalLsas(p).ToList();
            sb.Append($" Number of external LSA {ext.Count}. Checksum Sum 0x{ext.Sum(l => (long)l.Checksum) % 0xFFFFFF:X6}\n Number of opaque AS LSA 0. Checksum Sum 0x000000\n Number of DCbitless external and opaque AS LSA 0\n Number of DoNotAge external and opaque AS LSA 0\n");
            var areas = p?.Areas.OrderBy(a => a).ToList() ?? new List<uint>();
            int stub = areas.Count(a => o.Areas.GetValueOrDefault(a)?.Stub == true), nssa = areas.Count(a => o.Areas.GetValueOrDefault(a)?.Nssa == true);
            sb.Append($" Number of areas in this router is {areas.Count}. {areas.Count - stub - nssa} normal {stub} stub {nssa} nssa\n Number of areas transit capable is 0\n External flood list length 0\n IETF NSF helper support enabled\n Cisco NSF helper support enabled\n");
            sb.Append($" Reference bandwidth unit is {o.RefBwMbps} mbps\n");
            foreach (var a in areas)
            {
                var ac = o.Areas.GetValueOrDefault(a);
                var aid = p.Ifs.First(i => i.Area.V == a).Area;
                sb.Append(a == 0 ? "    Area BACKBONE(0)\n" : $"    Area {aid}\n");
                sb.Append($"        Number of interfaces in this area is {p.Ifs.Count(i => i.Area.V == a)}{(p.Ifs.Any(i => i.Area.V == a && i.NetType == "LOOPBACK") ? $" ({p.Ifs.Count(i => i.Area.V == a && i.NetType == "LOOPBACK")} loopback)" : "")}\n");
                if (ac?.Stub == true) sb.Append(ac.NoSummary ? "        It is a stub area, no summary LSA in this area\n" : "        It is a stub area\n");
                if (ac?.Nssa == true) sb.Append("        It is a NSSA area\n");
                sb.Append($"        Area has {(ac?.Auth == "message-digest" ? "message digest authentication" : ac?.Auth == "" ? "simple password authentication" : "no authentication")}\n");
                sb.Append($"        SPF algorithm last executed {Age(c.Net.Now - p.LastSpf)}.{H(d.Name + a) % 1000:D3} ago\n        SPF algorithm executed {p.SpfRuns} times\n");
                sb.Append("        Area ranges are\n");
                foreach (var rg in ac?.Ranges ?? new()) sb.Append($"           {rg.P} {(rg.NotAdvertise ? "DoNotAdvertise" : "Passive Advertise")} \n");
                var n = p.Lsdb.GetValueOrDefault(a)?.Count ?? 0;
                sb.Append($"        Number of LSA {n}. Checksum Sum 0x{(p.Lsdb.GetValueOrDefault(a)?.Sum(l => (long)l.Checksum) ?? 0) % 0xFFFFFF:X6}\n        Number of opaque link LSA 0. Checksum Sum 0x000000\n        Number of DCbitless LSA 0\n        Number of indication LSA 0\n        Number of DoNotAge LSA 0\n        Flood list length 0\n\n");
            }
        }
        if (sb.Length == 0) sb.Append("%OSPF: Router process not running\n");
        c.W(sb.ToString());
    }

    public static void OspfNeighbor(CmdCtx c)
    {
        var d = c.Dev;
        var ifr = c.A.If("if");
        var nbrs = d.Op.OspfNbrs.Where(n => ifr == null || n.Local.If.Name == ifr.Canonical).OrderByDescending(n => n.Local.Proc.Pid).ThenBy(n => n.Local.If.Type.Order).ToList();
        if (c.A.Has("detail"))
        {
            var sb0 = new StringBuilder();
            foreach (var n in nbrs)
            {
                sb0.Append($" Neighbor {n.Rid}, interface address {n.Addr}, interface-id {n.Remote.If.PortIndex + 7}\n");
                sb0.Append($"    In the area {n.Local.Area} via interface {n.Local.If.Name}\n");
                sb0.Append($"    Neighbor priority is {n.Prio}, State is {n.State}, {n.Changes} state changes\n");
                sb0.Append($"    DR is {(n.Local.Dr?.Ip.ToString() ?? "0.0.0.0")} BDR is {(n.Local.Bdr?.Ip.ToString() ?? "0.0.0.0")}\n");
                sb0.Append("    Options is 0x12 in Hello (E-bit, L-bit)\n    Options is 0x52 in DBD (E-bit, L-bit, O-bit)\n    LLS Options is 0x1 (LR)\n");
                sb0.Append($"    Dead timer due in {DeadTime(n, c.Net)}\n    Neighbor is up for {Age(c.Net.Now - n.Since)}\n");
                sb0.Append("    Index 1/1/1, retransmission queue length 0, number of retransmission 0\n    First 0x0(0)/0x0(0)/0x0(0) Next 0x0(0)/0x0(0)/0x0(0)\n    Last retransmission scan length is 0, maximum is 0\n    Last retransmission scan time is 0 msec, maximum is 0 msec\n\n");
            }
            c.W(sb0.ToString());
            return;
        }
        var sb = new StringBuilder("\nNeighbor ID     Pri   State           Dead Time   Address         Interface\n");
        foreach (var n in nbrs)
        {
            var st = $"{n.State}/{(n.Role == "-" ? " -" : n.Role)}";
            if (n.Role == "-") st = $"{n.State}/  -";
            sb.Append($"{Pad(n.Rid.ToString(), 16)}{RPad(n.Prio, 3)}   {Pad(st, 16)}{Pad(DeadTime(n, c.Net), 12)}{Pad(n.Addr.ToString(), 16)}{n.Local.If.Name}\n");
        }
        c.W(sb.ToString());
    }

    public static void OspfInterface(CmdCtx c)
    {
        var d = c.Dev;
        var ifs = d.Op.Ospf.Values.SelectMany(p => p.Ifs).ToList();
        if (c.A.Has("brief"))
        {
            var sb0 = new StringBuilder("Interface    PID   Area            IP Address/Mask    Cost  State Nbrs F/C\n");
            foreach (var o in ifs.OrderBy(i => i.NetType == "LOOPBACK" ? 0 : 1).ThenBy(i => i.If.Type.Order).ThenBy(i => IosRun.SortKey(i.If)))
            {
                int full = o.Nbrs.Count(n => n.State == "FULL"), all = o.Nbrs.Count;
                var st = o.NetType == "LOOPBACK" ? "LOOP" : o.NetType == "POINT_TO_POINT" ? "P2P" : o.State == "DROTHER" ? "DROTH" : o.State;
                if (o.Passive && o.NetType is "BROADCAST") st = "DR";
                sb0.Append($"{Pad(o.If.Short, 13)}{Pad(o.Proc.Pid.ToString(), 6)}{Pad(o.Area.ToString(), 16)}{Pad($"{o.Ip}/{o.Mask.MaskLen()}", 19)}{Pad(o.Cost.ToString(), 6)}{Pad(st, 6)}{full}/{all}\n");
            }
            c.W(sb0.ToString());
            return;
        }
        var ifr = c.A.If("if");
        var sb = new StringBuilder();
        foreach (var o in ifs.Where(o => ifr == null || o.If.Name == ifr.Canonical))
        {
            var st = LineState(o.If, out var proto, out _);
            sb.Append($"{o.If.Name} is {st}, line protocol is {proto} \n");
            sb.Append($"  Internet Address {o.Ip}/{o.Mask.MaskLen()}, Interface ID {o.If.PortIndex + 7}, Area {o.Area}\n");
            sb.Append($"  Attached via {(o.If.Cfg.OspfPid != null ? "Interface Enable" : "Network Statement")}\n");
            sb.Append($"  Process ID {o.Proc.Pid}, Router ID {o.Proc.Rid}, Network Type {o.NetType}, Cost: {o.Cost}\n");
            sb.Append("  Topology-MTID    Cost    Disabled    Shutdown      Topology Name\n");
            sb.Append($"        0           {Pad(o.Cost.ToString(), 8)}no          no            Base\n");
            if (o.NetType == "LOOPBACK") { sb.Append("  Loopback interface is treated as a stub Host\n"); continue; }
            sb.Append($"  Enabled by interface config, including secondary ip addresses\n".Replace("Enabled by interface config", o.If.Cfg.OspfPid != null ? "Enabled by interface config" : "Enabled by network statement"));
            if (o.NetType is "BROADCAST" or "NON_BROADCAST")
            {
                sb.Append($"  Transmit Delay is 1 sec, State {o.State}, Priority {o.Prio}\n");
                if (o.Dr != null) sb.Append($"  Designated Router (ID) {o.Dr.Proc.Rid}, Interface address {o.Dr.Ip}\n");
                else sb.Append("  No designated router on this network\n");
                if (o.Bdr != null) sb.Append($"  Backup Designated router (ID) {o.Bdr.Proc.Rid}, Interface address {o.Bdr.Ip}\n");
                else sb.Append("  No backup designated router on this network\n");
            }
            else sb.Append("  Transmit Delay is 1 sec, State POINT_TO_POINT\n");
            sb.Append($"  Timer intervals configured, Hello {o.Hello}, Dead {o.Dead}, Wait {o.Dead}, Retransmit 5\n    oob-resync timeout {o.Dead}\n");
            if (o.Passive) sb.Append("    No Hellos (Passive interface) \n");
            else sb.Append($"    Hello due in 00:00:0{(c.Net.Now.Second % o.Hello)}\n");
            sb.Append("  Supports Link-local Signaling (LLS)\n  Cisco NSF helper support enabled\n  IETF NSF helper support enabled\n  Can not be protected by per-prefix Loop-Free FastReroute\n  Can not be used for per-prefix Loop-Free FastReroute repair paths\n  Not Protected by per-prefix TI-LFA\n  Index 1/1/1, flood queue length 0\n  Next 0x0(0)/0x0(0)/0x0(0)\n  Last flood scan length is 1, maximum is 3\n  Last flood scan time is 0 msec, maximum is 1 msec\n");
            int adj = o.Nbrs.Count(n => n.State == "FULL");
            sb.Append($"  Neighbor Count is {o.Nbrs.Count}, Adjacent neighbor count is {adj} \n");
            foreach (var n in o.Nbrs.Where(n => n.State == "FULL"))
                sb.Append($"    Adjacent with neighbor {n.Rid}{(n.Role == "DR" ? "  (Designated Router)" : n.Role == "BDR" ? "  (Backup Designated Router)" : "")}\n");
            sb.Append("  Suppress hello for 0 neighbor(s)\n");
            if (o.Auth == "md5") sb.Append($"  Cryptographic authentication enabled\n    Youngest key id is {o.AuthKey.Split(':')[0]}\n");
            else if (o.Auth == "plain") sb.Append("  Simple password authentication enabled\n");
        }
        c.W(sb.ToString());
    }

    public static void OspfDatabase(CmdCtx c)
    {
        var d = c.Dev;
        var type = c.A.Str("type");
        var lsid = c.A.IpOpt("lsid");
        bool Want(Lsa l) => lsid == null || l.LsId == lsid;
        var sb = new StringBuilder();
        var now = c.Net.Now;
        foreach (var p in d.Op.Ospf.Values)
        {
            sb.Append($"\n            OSPF Router with ID ({p.Rid}) (Process ID {p.Pid})\n");
            foreach (var (area, lsas) in p.Lsdb)
            {
                var aid = p.Ifs.FirstOrDefault(i => i.Area.V == area)?.Area ?? new AreaId(area);
                if (type == null)
                {
                    var r = lsas.Where(l => l.Type == 1 && Want(l)).OrderBy(l => l.LsId).ToList();
                    if (r.Count > 0)
                    {
                        sb.Append($"\n\t\tRouter Link States (Area {aid})\n\nLink ID         ADV Router      Age         Seq#       Checksum Link count\n");
                        foreach (var l in r) sb.Append($"{Pad(l.LsId.ToString(), 16)}{Pad(l.Adv.ToString(), 16)}{Pad(l.Age(now).ToString(), 12)}0x{l.Seq:X8} 0x{l.Checksum:X6} {l.Links.Count}\n");
                    }
                    var n = lsas.Where(l => l.Type == 2 && Want(l)).OrderBy(l => l.LsId).ToList();
                    if (n.Count > 0)
                    {
                        sb.Append($"\n\t\tNet Link States (Area {aid})\n\nLink ID         ADV Router      Age         Seq#       Checksum\n");
                        foreach (var l in n) sb.Append($"{Pad(l.LsId.ToString(), 16)}{Pad(l.Adv.ToString(), 16)}{Pad(l.Age(now).ToString(), 12)}0x{l.Seq:X8} 0x{l.Checksum:X6}\n");
                    }
                    var s = lsas.Where(l => l.Type == 3 && Want(l)).OrderBy(l => l.LsId).ToList();
                    if (s.Count > 0)
                    {
                        sb.Append($"\n\t\tSummary Net Link States (Area {aid})\n\nLink ID         ADV Router      Age         Seq#       Checksum\n");
                        foreach (var l in s) sb.Append($"{Pad(l.LsId.ToString(), 16)}{Pad(l.Adv.ToString(), 16)}{Pad(l.Age(now).ToString(), 12)}0x{l.Seq:X8} 0x{l.Checksum:X6}\n");
                    }
                    var t7 = c.Net.NssaLsas(p, area).ToList();
                    if (t7.Count > 0)
                    {
                        sb.Append($"\n\t\tType-7 AS External Link States (Area {aid})\n\nLink ID         ADV Router      Age         Seq#       Checksum Tag\n");
                        foreach (var l in t7) sb.Append($"{Pad(l.LsId.ToString(), 16)}{Pad(l.Adv.ToString(), 16)}{Pad(l.Age(now).ToString(), 12)}0x{l.Seq:X8} 0x{l.Checksum:X6} {l.Tag}\n");
                    }
                }
                else if (type == "router")
                {
                    sb.Append($"\n\t\tRouter Link States (Area {aid})\n\n");
                    foreach (var l in lsas.Where(l => l.Type == 1 && Want(l)).OrderBy(l => l.LsId))
                    {
                        sb.Append($"  LS age: {l.Age(now)}\n  Options: (No TOS-capability, DC)\n  LS Type: Router Links\n  Link State ID: {l.LsId}\n  Advertising Router: {l.Adv}\n  LS Seq Number: {l.Seq:X8}\n  Checksum: 0x{l.Checksum:X}\n  Length: {24 + 12 * l.Links.Count}\n");
                        if (l.B) sb.Append("  Area Border Router\n");
                        if (l.E) sb.Append("  AS Boundary Router\n");
                        sb.Append($"  Number of Links: {l.Links.Count}\n\n");
                        foreach (var k in l.Links)
                        {
                            switch (k.Type)
                            {
                                case 1: sb.Append($"    Link connected to: another Router (point-to-point)\n     (Link ID) Neighboring Router ID: {k.Id}\n     (Link Data) Router Interface address: {k.Data}\n"); break;
                                case 2: sb.Append($"    Link connected to: a Transit Network\n     (Link ID) Designated Router address: {k.Id}\n     (Link Data) Router Interface address: {k.Data}\n"); break;
                                default: sb.Append($"    Link connected to: a Stub Network\n     (Link ID) Network/subnet number: {k.Id}\n     (Link Data) Network Mask: {k.Data}\n"); break;
                            }
                            sb.Append($"      Number of MTID metrics: 0\n       TOS 0 Metrics: {k.Metric}\n\n");
                        }
                    }
                }
                else if (type == "network")
                {
                    sb.Append($"\n\t\tNet Link States (Area {aid})\n\n");
                    foreach (var l in lsas.Where(l => l.Type == 2 && Want(l)).OrderBy(l => l.LsId))
                    {
                        sb.Append($"  LS age: {l.Age(now)}\n  Options: (No TOS-capability, DC)\n  LS Type: Network Links\n  Link State ID: {l.LsId} (address of Designated Router)\n  Advertising Router: {l.Adv}\n  LS Seq Number: {l.Seq:X8}\n  Checksum: 0x{l.Checksum:X}\n  Length: {24 + 4 * l.Attached.Count}\n  Network Mask: /{l.Mask.MaskLen()}\n");
                        foreach (var a in l.Attached) sb.Append($"\tAttached Router: {a}\n");
                        sb.Append('\n');
                    }
                }
                else if (type == "summary")
                {
                    sb.Append($"\n\t\tSummary Net Link States (Area {aid})\n\n");
                    foreach (var l in lsas.Where(l => l.Type == 3 && Want(l)).OrderBy(l => l.LsId))
                        sb.Append($"  LS age: {l.Age(now)}\n  Options: (No TOS-capability, DC, Upward)\n  LS Type: Summary Links(Network)\n  Link State ID: {l.LsId} (summary Network Number)\n  Advertising Router: {l.Adv}\n  LS Seq Number: {l.Seq:X8}\n  Checksum: 0x{l.Checksum:X}\n  Length: 28\n  Network Mask: /{l.Mask.MaskLen()}\n\tMTID: 0 \tMetric: {l.Metric} \n\n");
                }
                else if (type == "nssa-external")
                {
                    foreach (var l in c.Net.NssaLsas(p, area).Where(Want))
                        sb.Append($"\n\t\tType-7 AS External Link States (Area {aid})\n\n  LS age: {l.Age(now)}\n  Options: (No TOS-capability, Type 7/5 translation, DC, Upward)\n  LS Type: AS External Link\n  Link State ID: {l.LsId} (External Network Number )\n  Advertising Router: {l.Adv}\n  LS Seq Number: {l.Seq:X8}\n  Checksum: 0x{l.Checksum:X}\n  Length: 36\n  Network Mask: /{l.Mask.MaskLen()}\n\tMetric Type: {l.EType} ({(l.EType == 2 ? "Larger than any link state path" : "Comparable directly to link state metric")})\n\tMTID: 0 \n\tMetric: {l.Metric} \n\tForward Address: {l.Fwd}\n\tExternal Route Tag: {l.Tag}\n\n");
                }
            }
            var ext = c.Net.ExternalLsas(p).Where(Want).OrderBy(l => l.LsId).ToList();
            if (type == null && ext.Count > 0)
            {
                sb.Append("\n\t\tType-5 AS External Link States\n\nLink ID         ADV Router      Age         Seq#       Checksum Tag\n");
                foreach (var l in ext) sb.Append($"{Pad(l.LsId.ToString(), 16)}{Pad(l.Adv.ToString(), 16)}{Pad(l.Age(now).ToString(), 12)}0x{l.Seq:X8} 0x{l.Checksum:X6} {l.Tag}\n");
            }
            if (type == "external")
            {
                sb.Append("\n\t\tType-5 AS External Link States\n\n");
                foreach (var l in ext)
                    sb.Append($"  LS age: {l.Age(now)}\n  Options: (No TOS-capability, DC, Upward)\n  LS Type: AS External Link\n  Link State ID: {l.LsId} (External Network Number )\n  Advertising Router: {l.Adv}\n  LS Seq Number: {l.Seq:X8}\n  Checksum: 0x{l.Checksum:X}\n  Length: 36\n  Network Mask: /{l.Mask.MaskLen()}\n\tMetric Type: {l.EType} ({(l.EType == 2 ? "Larger than any link state path" : "Comparable directly to link state metric")})\n\tMTID: 0 \n\tMetric: {l.Metric} \n\tForward Address: {l.Fwd}\n\tExternal Route Tag: {l.Tag}\n\n");
            }
        }
        c.W(sb.ToString());
    }

    public static void OspfBorder(CmdCtx c)
    {
        var d = c.Dev;
        var sb = new StringBuilder();
        foreach (var p in d.Op.Ospf.Values)
        {
            sb.Append($"\nOSPF Router with ID ({p.Rid}) (Process ID {p.Pid})\n\n\nBase Topology (MTID 0)\n\nInternal Router Routing Table\nCodes: i - Intra-area route, I - Inter-area route\n\n");
            foreach (var l in p.Lsdb.Values.SelectMany(x => x).Where(l => l.Type == 1 && (l.B || l.E) && l.Origin != p))
            {
                var r = c.Net.Lookup(d, "", l.Origin.Ifs.FirstOrDefault()?.Ip ?? l.LsId);
                var nh = r?.Nhs.FirstOrDefault();
                sb.Append($"i {l.Adv} [{r?.Metric ?? 0}] via {nh?.Ip}, {nh?.Out?.Name}, {(l.B ? "ABR" : "")}{(l.B && l.E ? "/" : "")}{(l.E ? "ASBR" : "")}, Area {l.Area}, SPF {p.SpfRuns}\n");
            }
        }
        c.W(sb.ToString());
    }

    public static void OspfRib(CmdCtx c)
    {
        var sb = new StringBuilder();
        foreach (var p in c.Dev.Op.Ospf.Values)
            foreach (var r in p.Routes) sb.Append($"{r.Code,-5} {r.P,-18} cost {r.Metric} via {string.Join(", ", r.Nhs.Select(n => n.Ip + " " + n.Out?.Short))}\n");
        c.W(sb.ToString());
    }

    // ======================= BGP =======================
    const string BgpLegend =
        "Status codes: s suppressed, d damped, h history, * valid, > best, i - internal, \n" +
        "              r RIB-failure, S Stale, m multipath, b backup-path, f RT-Filter, \n" +
        "              x best-external, a additional-path, c RIB-compressed, \n" +
        "              t secondary path, L long-lived-stale,\n" +
        "Origin codes: i - IGP, e - EGP, ? - incomplete\n" +
        "RPKI validation codes: V valid, I invalid, N Not found\n\n";

    static string PathText(BgpPath p) => (p.AsPath.Count > 0 ? string.Join(" ", p.AsPath) + " " : "") + p.Origin;

    public static void Bgp(CmdCtx c)
    {
        var d = c.Dev;
        var rt = d.Op.Bgp;
        if (d.Cfg.Bgp == null) { c.Wl("% BGP not active"); return; }
        if (rt == null) return;
        var sb = new StringBuilder($"BGP table version is {rt.TableVersion}, local router ID is {rt.Rid}\n");
        sb.Append(BgpLegend);
        sb.Append("     Network          Next Hop            Metric LocPrf Weight Path\n");
        foreach (var (pfx, paths) in rt.Table)
        {
            bool first = true;
            foreach (var p in paths.OrderByDescending(p => p.Best))
            {
                var st = (p.Suppressed ? "s" : p.RibFailure && p.Best ? "r" : p.Valid ? "*" : " ") + (p.Best ? ">" : p.Multipath ? "m" : " ") + (p.Ibgp ? "i" : "");
                var net = first ? pfx.ToString() : "";
                var lp = p.Ibgp || p.LpSet ? p.LocalPref.ToString() : "";
                sb.Append($" {Pad(st, 5)}{Pad(net, 17)}{Pad(p.NextHop.ToString(), 19)}{RPad(p.Med?.ToString() ?? "", 7)}{RPad(lp, 7)}{RPad(p.Weight, 7)} {PathText(p)}\n");
                first = false;
            }
        }
        c.W(sb.ToString());
    }

    public static void BgpSummary(CmdCtx c)
    {
        var d = c.Dev;
        var rt = d.Op.Bgp;
        if (d.Cfg.Bgp == null) { c.Wl("% BGP not active"); return; }
        if (rt == null) return;
        int nets = rt.Table.Count, paths = rt.Table.Values.Sum(l => l.Count);
        var sb = new StringBuilder();
        sb.Append($"BGP router identifier {rt.Rid}, local AS number {d.Cfg.Bgp.Asn}\n");
        sb.Append($"BGP table version is {rt.TableVersion}, main routing table version {rt.TableVersion}\n");
        if (nets > 0)
        {
            sb.Append($"{nets} network entries using {nets * 248} bytes of memory\n{paths} path entries using {paths * 136} bytes of memory\n");
            int attr = rt.Table.Values.SelectMany(l => l).Select(p => string.Join(" ", p.AsPath) + p.NextHop).Distinct().Count();
            sb.Append($"{attr}/{rt.Table.Values.Count(l => l.Any(p => p.Best))} BGP path/bestpath attribute entries using {attr * 280} bytes of memory\n");
            int asp = rt.Table.Values.SelectMany(l => l).Select(p => string.Join(" ", p.AsPath)).Distinct().Count(s => s.Length > 0);
            if (asp > 0) sb.Append($"{asp} BGP AS-PATH entries using {asp * 40} bytes of memory\n");
            sb.Append("0 BGP route-map cache entries using 0 bytes of memory\n0 BGP filter-list cache entries using 0 bytes of memory\n");
            sb.Append($"BGP using {nets * 248 + paths * 136 + attr * 280 + asp * 40} total bytes of memory\nBGP activity {nets + 2}/2 prefixes, {paths + 3}/3 paths, scan interval 60 secs\n");
            sb.Append($"{nets} networks peaked at {d.BootTime.AddMinutes(4):HH:mm:ss MMM d yyyy} {c.Net.TzLabel(d)} ({Age(c.Net.Now - d.BootTime.AddMinutes(4))}.{H(d.Name) % 1000:D3} ago)\n");
        }
        sb.Append("\nNeighbor        V           AS MsgRcvd MsgSent   TblVer  InQ OutQ Up/Down  State/PfxRcd\n");
        foreach (var s in rt.Sessions.OrderBy(s => s.Peer))
        {
            var up = s.Established ? s.Since : (d.St.BgpPeers.TryGetValue(s.Peer.ToString(), out var st) && st.LastResetAt != default ? st.LastResetAt : DateTime.MinValue);
            var upStr = up == DateTime.MinValue ? "never" : Age(c.Net.Now - up);
            long msgs = s.Established ? (long)(c.Net.Now - s.Since).TotalSeconds / 60 + 5 : 0;
            var state = s.Established ? s.Recv.Count.ToString() : s.State;
            sb.Append($"{Pad(s.Peer.ToString(), 16)}4 {RPad(s.RemoteAs, 12)} {RPad(msgs + s.Recv.Count, 7)} {RPad(msgs + s.Sent.Count, 7)} {RPad(s.Established ? rt.TableVersion : 1, 8)} {RPad(0, 4)} {RPad(0, 4)} {Pad(upStr, 8)} {RPad(state, s.Established ? 8 : 0)}\n");
        }
        c.W(sb.ToString());
    }

    public static void BgpPrefix(CmdCtx c)
    {
        var d = c.Dev;
        var rt = d.Op.Bgp;
        if (rt == null) { c.Wl("% BGP not active"); return; }
        Pfx pf;
        if (c.A.HasArg("pfx")) pf = c.A.Pfx("pfx");
        else if (c.A.IpOpt("mask") is Ip m) pf = Pfx.FromMask(c.A.Ip("ip"), m);
        else
        {
            var ip = c.A.Ip("ip");
            var match = rt.Table.Keys.Where(k => k.Contains(ip)).OrderByDescending(k => k.Len).FirstOrDefault();
            if (!rt.Table.Keys.Any(k => k.Contains(ip))) { c.Wl("% Network not in table"); return; }
            pf = match;
        }
        if (!rt.Table.TryGetValue(pf, out var paths)) { c.Wl("% Network not in table"); return; }
        var best = paths.FindIndex(p => p.Best);
        var sb = new StringBuilder($"BGP routing table entry for {pf}, version {rt.TableVersion - (H(pf.ToString()) % Math.Max(1, (int)rt.TableVersion))}\n");
        sb.Append(best >= 0 ? $"Paths: ({paths.Count} available, best #{best + 1}, table default)\n" : $"Paths: ({paths.Count} available, no best path)\n");
        if (paths.Any(p => p.Multipath)) sb.Append($"Multipath: {(paths.First(p => p.Best).Ibgp ? "iBGP" : "eBGP")}\n");
        var adv = rt.Sessions.Where(s => s.Sent.Any(x => x.P == pf)).Select(s => s.Peer).ToList();
        if (adv.Count == 0) sb.Append("  Not advertised to any peer\n");
        else sb.Append($"  Advertised to update-groups:\n     {string.Join("          ", Enumerable.Range(1, Math.Min(3, adv.Count)))}\n");
        foreach (var p in paths)
        {
            sb.Append("  Refresh Epoch 1\n");
            sb.Append($"  {(p.AsPath.Count > 0 ? string.Join(" ", p.AsPath) : "Local")}{(p.Aggregate ? ", (aggregated by " + d.Cfg.Bgp.Asn + " " + rt.Rid + ")" : "")}\n");
            var from = p.Local ? "0.0.0.0" : p.FromPeer.ToString();
            var fromRid = p.Local ? rt.Rid : p.FromRid;
            sb.Append($"    {p.NextHop}{(p.Valid ? "" : " (inaccessible)")} from {from} ({fromRid})\n");
            var attrs = new List<string> { $"Origin {(p.Origin == "i" ? "IGP" : p.Origin == "e" ? "EGP" : "incomplete")}" };
            if (p.Med != null) attrs.Add($"metric {p.Med}");
            attrs.Add($"localpref {p.LocalPref}");
            if (p.Weight != 0) attrs.Add($"weight {p.Weight}");
            if (p.Valid) attrs.Add("valid");
            attrs.Add(p.Local ? (p.Aggregate ? "aggregated, local, atomic-aggregate" : "sourced, local") : p.Ibgp ? "internal" : "external");
            if (p.Multipath) attrs.Add("multipath");
            if (p.Best) attrs.Add("best");
            sb.Append($"      {string.Join(", ", attrs)}\n");
            if (p.Community != null) sb.Append($"      Community: {p.Community}\n");
            if (p.RibFailure) sb.Append("      RIB-failure: Higher admin distance\n");
            sb.Append($"      rx pathid: 0, tx pathid: {(p.Best ? "0x0" : "0")}\n      Updated on {p.Since.ToString("MMM d yyyy HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture)} {c.Net.TzLabel(d)}\n");
        }
        c.W(sb.ToString());
    }

    public static void BgpNeighbors(CmdCtx c)
    {
        var d = c.Dev;
        var rt = d.Op.Bgp;
        if (rt == null) { c.Wl("% BGP not active"); return; }
        var want = c.A.IpOpt("n");
        if (want != null && rt.Session(want.Value) == null) { c.Wl($"% No such neighbor or address family"); return; }
        var sb = new StringBuilder();
        foreach (var s in rt.Sessions.Where(s => want == null || s.Peer == want))
        {
            var n = s.Cfg;
            sb.Append($"BGP neighbor is {s.Peer},  remote AS {s.RemoteAs}, {(s.Ibgp ? "internal" : "external")} link\n");
            if (n.Description != null) sb.Append($" Description: {n.Description}\n");
            sb.Append($"  BGP version 4, remote router ID {(s.Established ? s.PeerDev.Op.Bgp.Rid.ToString() : "0.0.0.0")}\n");
            sb.Append(s.Established ? $"  BGP state = Established, up for {Age(c.Net.Now - s.Since)}\n" : $"  BGP state = {s.State.Replace(" (Admin)", "").Replace(" (PfxCt)", "")}{(n.Shutdown ? ", down for " + Age(TimeSpan.FromMinutes(3)) : "")}\n");
            if (!s.Established && s.Reason != null) sb.Append($"  (シミュレーター注記: {s.Reason})\n");
            if (n.Shutdown) sb.Append("  Administratively shut down\n");
            sb.Append($"  Last read {(s.Established ? "00:00:" + (c.Net.Now.Second % 60).ToString("D2") : "never")}, last write {(s.Established ? "00:00:" + ((c.Net.Now.Second + 11) % 60).ToString("D2") : "never")}, hold time is {n.Hold ?? d.Cfg.Bgp.Hold}, keepalive interval is {n.Keepalive ?? d.Cfg.Bgp.Keepalive} seconds\n");
            if (s.Established)
            {
                sb.Append("  Neighbor sessions:\n    1 active, is not multisession capable (disabled)\n  Neighbor capabilities:\n    Route refresh: advertised and received(new)\n    Four-octets ASN Capability: advertised and received\n    Address family IPv4 Unicast: advertised and received\n    Enhanced Refresh Capability: advertised and received\n    Multisession Capability: \n    Stateful switchover support enabled: NO for session 1\n");
                long ka = (long)(c.Net.Now - s.Since).TotalSeconds / 60;
                sb.Append($"  Message statistics:\n    InQ depth is 0\n    OutQ depth is 0\n    \n                         Sent       Rcvd\n    Opens:                  1          1\n    Notifications:          0          0\n    Updates:     {RPad(s.Sent.Count + 1, 14)}{RPad(s.Recv.Count + 1, 11)}\n    Keepalives:  {RPad(ka, 14)}{RPad(ka, 11)}\n    Route Refresh:          0          0\n    Total:       {RPad(ka + s.Sent.Count + 2, 14)}{RPad(ka + s.Recv.Count + 2, 11)}\n");
            }
            sb.Append("  Do log neighbor state changes (via global configuration)\n  Default minimum time between advertisement runs is " + (s.Ibgp ? "0" : "30") + " seconds\n\n");
            sb.Append(" For address family: IPv4 Unicast\n  Session: " + s.Peer + "\n");
            sb.Append($"  BGP table version {rt.TableVersion}, neighbor version {(s.Established ? rt.TableVersion : 1)}/0\n  Output queue size : 0\n  Index 1, Advertise bit 0\n  1 update-group member\n");
            if (n.NextHopSelf) sb.Append("  NEXT_HOP is always this router for eBGP paths\n");
            if (n.RmIn != null) sb.Append($"  Route map for incoming advertisements is {n.RmIn}\n");
            if (n.RmOut != null) sb.Append($"  Route map for outgoing advertisements is {n.RmOut}\n");
            if (n.PlIn != null) sb.Append($"  Incoming update prefix filter list is {n.PlIn}\n");
            if (n.PlOut != null) sb.Append($"  Outgoing update prefix filter list is {n.PlOut}\n");
            if (n.SoftReconfigIn) sb.Append("  Inbound soft reconfiguration allowed\n");
            if (n.SendCommunity != null) sb.Append("  Community attribute sent to this neighbor\n");
            if (n.DefaultOriginate) sb.Append("  Default information originate, default sent\n");
            sb.Append($"                                 Sent       Rcvd\n  Prefix activity:               ----       ----\n    Prefixes Current:          {RPad(s.Sent.Count, 4)}{RPad(s.Recv.Count, 11)} ({s.Recv.Count(p => rt.Table.TryGetValue(p.P, out var l) && l.Any(x => x.Best && x.FromPeer == s.Peer))} best)\n    Prefixes Total:            {RPad(s.Sent.Count, 4)}{RPad(s.Recv.Count, 11)}\n    Implicit Withdraw:            0          0\n    Explicit Withdraw:            0          0\n    Used as bestpath:           n/a{RPad(s.Recv.Count(p => rt.Table.TryGetValue(p.P, out var l) && l.Any(x => x.Best && x.FromPeer == s.Peer)), 11)}\n    Used as multipath:          n/a          0\n");
            sb.Append($"\n                                   Outbound    Inbound\n  Local Policy Denied Prefixes:    --------    -------\n    Total:                                0{RPad(s.RecvRaw.Count - s.Recv.Count, 11)}\n");
            sb.Append($"  Number of NLRIs in the update sent: max {s.Sent.Count}, min 0\n");
            var stats = d.St.BgpPeers.GetValueOrDefault(s.Peer.ToString());
            sb.Append($"  Connections established {(stats?.Flaps ?? 0) + (s.Established ? 1 : 0)}; dropped {stats?.Flaps ?? 0}\n");
            sb.Append($"  Last reset {(stats?.LastResetAt != default && stats != null ? Age(c.Net.Now - stats.LastResetAt) + ", due to " + stats.LastReset : "never")}\n");
            if (!s.Ibgp && n.EbgpMultihop == null) sb.Append("  External BGP neighbor configured for connected checks (single-hop no-disable-connected-check)\n");
            else if (n.EbgpMultihop != null) sb.Append($"  External BGP neighbor may be up to {n.EbgpMultihop} hops away.\n");
            if (s.Established)
            {
                sb.Append($"Connection state is ESTAB, I/O status: 1, unread input bytes: 0        \nConnection is ECN Disabled, Mininum incoming TTL 0, Outgoing TTL {(s.Ibgp ? 255 : n.EbgpMultihop ?? 1)}\n");
                bool active = s.LocalIp < s.Peer;
                sb.Append($"Local host: {s.LocalIp}, Local port: {(active ? 179 : 30000 + H(s.Peer.ToString()) % 30000)}\nForeign host: {s.Peer}, Foreign port: {(active ? 30000 + H(s.LocalIp.ToString()) % 30000 : 179)}\n");
                sb.Append("Connection tableid (VRF): 0\nMaximum output segment queue size: 50\n\nEnqueued packets for retransmit: 0, input: 0  mis-ordered: 0 (0 bytes)\n\n");
            }
            sb.Append('\n');
        }
        c.W(sb.ToString());
    }

    public static void BgpNeighborRoutes(CmdCtx c)
    {
        var d = c.Dev;
        var rt = d.Op.Bgp;
        var s = rt?.Session(c.A.Ip("n"));
        if (s == null) { c.Wl("% No such neighbor or address family"); return; }
        var what = c.A.Str("what");
        if (what == "received-routes" && !s.Cfg.SoftReconfigIn) { c.Wl($"% Inbound soft reconfiguration not enabled on {s.Peer}"); return; }
        var list = what == "advertised-routes" ? s.Sent : what == "received-routes" ? s.RecvRaw : s.Recv;
        var sb = new StringBuilder($"BGP table version is {rt.TableVersion}, local router ID is {rt.Rid}\n{BgpLegend}     Network          Next Hop            Metric LocPrf Weight Path\n");
        foreach (var p in list.OrderBy(p => p.P))
        {
            bool best = rt.Table.TryGetValue(p.P, out var l) && l.Any(x => x.Best && (what == "advertised-routes" || x.FromPeer == s.Peer));
            var st = "*" + (best ? ">" : " ") + (what == "advertised-routes" ? (p.Ibgp ? "i" : "") : s.Ibgp ? "i" : "");
            var lp = s.Ibgp && what != "advertised-routes" ? p.LocalPref.ToString() : "";
            sb.Append($" {Pad(st, 5)}{Pad(p.P.ToString(), 17)}{Pad((what == "advertised-routes" && p.NextHop == s.LocalIp && !s.Ibgp ? Ip.Zero : p.NextHop).ToString(), 19)}{RPad(p.Med?.ToString() ?? "", 7)}{RPad(lp, 7)}{RPad(what == "advertised-routes" ? (p.Weight == 0 && p.AsPath.Count <= 1 && !s.Ibgp ? 32768 : p.Weight) : p.Weight, 7)} {PathText(p)}\n");
        }
        sb.Append($"\nTotal number of prefixes {list.Count} \n");
        c.W(sb.ToString());
    }

    // ======================= HSRP・VRRP・track・IP SLA =======================
    public static void Standby(CmdCtx c)
    {
        var d = c.Dev;
        var ifr = c.A.If("if");
        int? g = c.A.IntOpt("g");
        var list = d.Op.Hsrp.Where(h => (ifr == null || h.Iface.Name == ifr.Canonical) && (g == null || h.Cfg.Group == g)).OrderBy(h => h.Iface.Type.Order).ThenBy(h => IosRun.SortKey(h.Iface)).ThenBy(h => h.Cfg.Group).ToList();
        var sb = new StringBuilder();
        if (c.A.Has("brief"))
        {
            sb.Append("                     P indicates configured to preempt.\n                     |\nInterface   Grp  Pri P State   Active          Standby         Virtual IP\n");
            foreach (var h in list)
            {
                var act = h.ActiveIf == h.Iface ? "local" : h.ActiveIf?.PrimaryIp?.ToString() ?? "unknown";
                var sby = h.StandbyIf == h.Iface ? "local" : h.StandbyIf?.PrimaryIp?.ToString() ?? "unknown";
                sb.Append($"{Pad(h.Iface.Short, 12)}{Pad(h.Cfg.Group.ToString(), 5)}{RPad(h.Priority, 3)} {(h.Cfg.Preempt ? "P" : " ")} {Pad(h.State, 8)}{Pad(act, 16)}{Pad(sby, 16)}{h.Vip}\n");
            }
            c.W(sb.ToString());
            return;
        }
        foreach (var h in list)
        {
            var i = h.Iface;
            var key = $"{d.Name}|{i.Name}|{h.Cfg.Group}";
            sb.Append($"{i.Name} - Group {h.Cfg.Group}{(h.Version == 2 ? " (version 2)" : "")}\n");
            sb.Append($"  State is {h.State}\n");
            if (h.State is "Active" or "Standby") sb.Append($"    {2 + H(key) % 5} state changes, last state change {Age(c.Net.Now - d.BootTime.AddMinutes(4))}\n");
            sb.Append($"  Virtual IP address is {h.Vip}\n");
            if (h.VipConflict) sb.Append($"    (設定の仮想 IP {h.Cfg.Vip} は Active の {h.Vip} と異なる)\n");
            sb.Append($"  Active virtual MAC address is {(h.ActiveIf != null ? h.VMac.ToString() : "unknown")}{(h.State == "Active" ? " (MAC In Use)" : "")}\n");
            sb.Append($"    Local virtual MAC address is {h.VMac} ({(h.Version == 2 ? "v2 default" : "v1 default")})\n");
            sb.Append($"  Hello time {h.Cfg.Hello} sec, hold time {h.Cfg.Hold} sec\n    Next hello sent in {(c.Net.Now.Millisecond % 3000) / 1000.0 + 0.5:0.000} secs\n");
            sb.Append(h.Cfg.Preempt ? "  Preemption enabled\n" : "  Preemption disabled\n");
            if (h.Cfg.AuthMd5 != null) sb.Append("  Authentication MD5, key-string\n");
            sb.Append(h.ActiveIf == h.Iface ? "  Active router is local\n" : $"  Active router is {h.ActiveIf?.PrimaryIp?.ToString() ?? "unknown"}{(h.ActiveIf != null ? $", priority {d.Net.Devices.SelectMany(x => x.Op.Hsrp).FirstOrDefault(x => x.Iface == h.ActiveIf && x.Cfg.Group == h.Cfg.Group)?.Priority} (expires in {8 + H(key) % 2}.{H(key) % 1000:D3} sec)" : "")}\n");
            sb.Append(h.StandbyIf == h.Iface ? "  Standby router is local\n" : $"  Standby router is {h.StandbyIf?.PrimaryIp?.ToString() ?? "unknown"}{(h.StandbyIf != null ? $", priority {d.Net.Devices.SelectMany(x => x.Op.Hsrp).FirstOrDefault(x => x.Iface == h.StandbyIf && x.Cfg.Group == h.Cfg.Group)?.Priority} (expires in {9 + H(key) % 2}.{H(key + "s") % 1000:D3} sec)" : "")}\n");
            sb.Append(h.Priority == h.Cfg.Priority ? $"  Priority {h.Priority} (configured {h.Cfg.Priority})\n" : $"  Priority {h.Priority} (configured {h.Cfg.Priority})\n");
            foreach (var (obj, dec) in h.Cfg.Tracks)
                sb.Append($"    Track object {obj} state {(d.Op.Tracks.TryGetValue(obj, out var up) && up ? "Up" : "Down")} decrement {dec}\n");
            sb.Append($"  Group name is \"{h.Cfg.Name ?? $"hsrp-{i.Short}-{h.Cfg.Group}"}\" {(h.Cfg.Name == null ? "(default)" : "(cfgd)")}\n");
            sb.Append($"  FLAGS: {(h.State == "Active" ? "1/1" : "0/1")}\n");
        }
        c.W(sb.ToString());
    }

    public static void Vrrp(CmdCtx c)
    {
        var sb = new StringBuilder("Interface          Grp Pri Time  Own Pre State   Master addr     Group addr\n");
        foreach (var i in c.Dev.Live)
            foreach (var v in i.Cfg.Vrrp.Values)
                sb.Append($"{Pad(i.Short, 19)}{Pad(v.Group.ToString(), 4)}{Pad(v.Priority.ToString(), 4)}{Pad("3609", 6)}{Pad(" ", 4)}{Pad(v.Preempt ? "Y" : "N", 4)}{Pad("Master", 8)}{Pad(i.PrimaryIp?.ToString(), 16)}{v.Vip}\n");
        c.W(sb.ToString());
    }

    public static void Track(CmdCtx c)
    {
        var d = c.Dev;
        int? id = c.A.IntOpt("id");
        var sb = new StringBuilder();
        if (c.A.Has("brief"))
        {
            sb.Append("Track Type        Instance                   Parameter        State Last Change\n");
            foreach (var t in d.Cfg.Tracks.Values.Where(t => id == null || t.Id == id))
            {
                bool up = d.Op.Tracks.TryGetValue(t.Id, out var u) && u;
                var (type, inst, par) = t.Kind switch
                {
                    "interface-line" => ("interface", IfShort(d, t.Iface), "line-protocol"),
                    "interface-routing" => ("interface", IfShort(d, t.Iface), "ip routing"),
                    "ip-route" => ("ip route", t.Route.ToString(), "reachability"),
                    "ip-sla-state" => ("ip sla", t.SlaId.ToString(), "state"),
                    _ => ("ip sla", t.SlaId.ToString(), "reachability")
                };
                sb.Append($"{Pad(t.Id.ToString(), 6)}{Pad(type, 12)}{Pad(inst, 27)}{Pad(par, 17)}{Pad(up ? "Up" : "Down", 6)}{Age(c.Net.Now - d.BootTime.AddMinutes(3))}\n");
            }
            c.W(sb.ToString());
            return;
        }
        foreach (var t in d.Cfg.Tracks.Values.Where(t => id == null || t.Id == id))
        {
            bool up = d.Op.Tracks.TryGetValue(t.Id, out var u) && u;
            var desc = t.Kind switch
            {
                "interface-line" => $"Interface {t.Iface} line-protocol",
                "interface-routing" => $"Interface {t.Iface} ip routing",
                "ip-route" => $"IP route {t.Route.Net} {t.Route.Mask} reachability",
                "ip-sla-state" => $"IP SLA {t.SlaId} state",
                _ => $"IP SLA {t.SlaId} reachability"
            };
            sb.Append($"Track {t.Id}\n  {desc}\n  {(t.Kind.StartsWith("ip-sla") ? "Reachability" : t.Kind == "interface-line" ? "Line protocol" : t.Kind == "ip-route" ? "Reachability" : "IP routing")} is {(up ? "Up" : "Down")}\n    {1 + H(desc) % 4} change{(1 + H(desc) % 4 == 1 ? "" : "s")}, last change {Age(c.Net.Now - d.BootTime.AddMinutes(3))}\n");
            if (t.Kind.StartsWith("ip-sla")) sb.Append($"  Latest operation return code: {(up ? "OK" : "Timeout")}\n{(up ? "  Latest RTT (millisecs) 1\n" : "")}");
            if (t.DelayUp != null || t.DelayDown != null) sb.Append($"  Delay{(t.DelayUp != null ? " up " + t.DelayUp + " secs" : "")}{(t.DelayDown != null ? ", down " + t.DelayDown + " secs" : "")}\n");
            var users = new List<string>();
            foreach (var i in d.Live) foreach (var g in i.Cfg.Hsrp.Values) if (g.Tracks.Any(x => x.Obj == t.Id)) users.Add($"  HSRP {i.Short} {g.Group}");
            foreach (var s in d.Cfg.StaticRoutes.Where(s => s.Track == t.Id)) users.Add($"  STATIC-IP-ROUTING 0");
            if (users.Count > 0) sb.Append("  Tracked by:\n" + string.Join("\n", users.Select(x => "  " + x)) + "\n");
        }
        c.W(sb.ToString());
    }

    static string IfShort(Device d, string name) => d.Find(name)?.Short ?? name;

    public static void SlaSummary(CmdCtx c)
    {
        var d = c.Dev;
        var sb = new StringBuilder("IPSLAs Latest Operation Summary\nCodes: * active, ^ inactive, ~ pending\nAll Stats are in milliseconds. Stats with u are in microseconds\n\nID           Type        Destination       Stats       Return      Last\n                                                       Code        Run \n-----------------------------------------------------------------------\n");
        foreach (var s in d.Cfg.IpSlas.Values)
        {
            bool ok = d.Op.Slas.TryGetValue(s.Id, out var v) && v;
            sb.Append($"{(s.Scheduled ? "*" : "^")}{Pad(s.Id.ToString(), 12)}{Pad("icmp-echo", 12)}{Pad(s.Target.ToString(), 18)}{Pad(ok ? "RTT=1" : "-", 12)}{Pad(ok ? "OK" : s.Scheduled ? "Timeout" : "-", 12)}{(c.Net.Now.Second % s.Frequency)} seconds ago\n");
        }
        c.W(sb.ToString());
    }

    public static void SlaStats(CmdCtx c)
    {
        var d = c.Dev;
        var sb = new StringBuilder("IPSLAs Latest Operation Statistics\n\n");
        foreach (var s in d.Cfg.IpSlas.Values.Where(s => c.A.IntOpt("id") == null || s.Id == c.A.IntOpt("id")))
        {
            bool ok = d.Op.Slas.TryGetValue(s.Id, out var v) && v;
            sb.Append($"IPSLA operation id: {s.Id}\n\tLatest RTT: {(ok ? "1 milliseconds" : "NoConnection/Busy/Timeout")}\nLatest operation start time: {c.Net.DeviceTime(d).AddSeconds(-(c.Net.Now.Second % s.Frequency)):HH:mm:ss} {c.Net.TzLabel(d)} {c.Net.DeviceTime(d):ddd MMM d yyyy}\nLatest operation return code: {(ok ? "OK" : "Timeout")}\nNumber of successes: {(ok ? 100 + H(s.Target.ToString()) % 900 : 0)}\nNumber of failures: {(ok ? 0 : 12)}\nOperation time to live: Forever\n\n");
        }
        c.W(sb.ToString());
    }

    public static void SlaConfig(CmdCtx c)
    {
        var d = c.Dev;
        var sb = new StringBuilder("IP SLAs Infrastructure Engine-III\n");
        foreach (var s in d.Cfg.IpSlas.Values.Where(s => c.A.IntOpt("id") == null || s.Id == c.A.IntOpt("id")))
            sb.Append($"Entry number: {s.Id}\nOwner: \nTag: \nOperation timeout (milliseconds): {s.Timeout ?? 5000}\nType of operation to perform: icmp-echo\nTarget address/Source interface: {s.Target}/{s.SourceIface ?? s.SourceIp?.ToString() ?? ""}\nType Of Service parameter: 0x0\nRequest size (ARR data portion): 28\nData pattern: 0xABCDABCD\nVrf Name: {s.Vrf}\nVerify data: No\nVrf Name: \nSchedule:\n   Operation frequency (seconds): {s.Frequency}  (not considered if randomly scheduled)\n   Next Scheduled Start Time: {(s.Scheduled ? "Start Time already passed" : "Pending trigger")}\n   Group Scheduled : FALSE\n   Randomly Scheduled : FALSE\n   Life (seconds): Forever\n   Entry Ageout (seconds): never\n   Recurring (Starting Everyday): FALSE\n   Status of entry (SNMP RowStatus): Active\nThreshold (milliseconds): {s.Threshold ?? 5000}\n\n");
        c.W(sb.ToString());
    }
}
