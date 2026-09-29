using System.Text;

namespace CiscoSim.Engine;

/// <summary>ルーティング表(RIB)の組み立てと検索。</summary>
public sealed partial class Network
{
    /// <summary>OSPF・BGP・HSRP・トラッキングは互いに依存するので、結果が変わらなくなるまで繰り返す。</summary>
    void RoutingFixpoint()
    {
        string lastSig = null;
        _ospfRoutes.Clear();
        _bgpRoutes.Clear();
        foreach (var d in Devices) d.Op.Tracks.Clear();
        for (int iter = 0; iter < 14; iter++)
        {
            Hsrp();
            foreach (var d in Devices.Where(x => x.PoweredOn && !x.IsHost)) BuildRib(d);
            Tracks();
            Ospf();
            Bgp();
            foreach (var d in Devices.Where(x => x.PoweredOn && !x.IsHost)) BuildRib(d);
            var sig = RibSignature();
            if (sig == lastSig) break;
            lastSig = sig;
        }
        Hsrp();
        foreach (var d in Devices.Where(x => x.PoweredOn && x.IsHost)) BuildHostRib(d);
    }

    string RibSignature()
    {
        var sb = new StringBuilder();
        foreach (var d in Devices)
        {
            foreach (var (vrf, list) in d.Op.Rib)
                foreach (var r in list) sb.Append(d.Index).Append(vrf).Append(r.P).Append(r.Code).Append(r.Metric).Append(string.Join(",", r.Nhs.Select(n => n.Ip + (n.Out?.Name ?? "")))).Append(';');
            foreach (var t in d.Op.Tracks) sb.Append('T').Append(t.Key).Append(t.Value);
            foreach (var h in d.Op.Hsrp) sb.Append('H').Append(h.Iface.Name).Append(h.State);
            if (d.Op.Bgp != null) foreach (var s in d.Op.Bgp.Sessions) sb.Append('B').Append(s.Peer).Append(s.State);
        }
        return sb.ToString();
    }

    // 各プロトコルの計算結果(機器ごと・VRF ごと)
    readonly Dictionary<Device, List<Route>> _ospfRoutes = new();
    readonly Dictionary<Device, List<Route>> _bgpRoutes = new();

    void BuildRib(Device d)
    {
        var old = d.Op.Rib;
        d.Op.Rib = new Dictionary<string, List<Route>>();
        var cands = new List<Route>();
        // 直結(C)とローカル(L)
        foreach (var i in d.Live.Where(i => i.Op.Up && !i.IsSwitchport && i.Kind is not (IfKind.Null or IfKind.App or IfKind.Bluetooth)))
        {
            if (d.Os == Os.Asa && i.Cfg.Nameif == null) continue;
            foreach (var (a, m) in i.Addresses())
            {
                var p = Pfx.FromMask(a, m);
                cands.Add(new Route { P = p, Code = "C", Ad = 0, Vrf = i.Vrf, Nhs = { new NextHop { Out = i } }, Since = SinceFor(d, "C" + i.Name + p) });
                if (p.Len < 32 && d.Os != Os.Asa) cands.Add(new Route { P = new Pfx(a, 32), Code = "L", Ad = 0, Vrf = i.Vrf, Nhs = { new NextHop { Out = i } }, Since = SinceFor(d, "C" + i.Name + p) });
            }
        }
        // 静的経路(次ホップの解決は、直結と他の経路で行う)
        var connected = cands.ToList();
        foreach (var s in d.Cfg.StaticRoutes)
        {
            if (s.Track is int t && !(d.Op.Tracks.TryGetValue(t, out var ts) && ts)) continue;
            var vrf = s.Vrf ?? "";
            var r = new Route { P = s.P, Code = "S", Ad = s.Ad, Vrf = vrf, Tag = s.Tag, Src = s, Since = SinceFor(d, "S" + s.Key) };
            if (s.Iface != null)
            {
                var oi = d.Find(s.Iface);
                if (oi == null || !(oi.Op.Up || oi.Kind == IfKind.Null) && !s.Permanent) continue;
                r.Nhs.Add(new NextHop { Ip = s.Nh ?? Ip.Zero, Out = oi, Null0 = oi.Kind == IfKind.Null });
            }
            else if (s.Nh is Ip nh)
            {
                r.Nhs.Add(new NextHop { Ip = nh });
                r.Recursive = true;
                r.RecursiveNh = nh;
            }
            if (d.Os == Os.Asa && s.AsaIfName != null)
            {
                var oi = d.Live.FirstOrDefault(x => x.Cfg.Nameif == s.AsaIfName);
                if (oi == null || !oi.Op.Up) continue;
                r.Nhs.Clear(); r.Nhs.Add(new NextHop { Ip = s.Nh ?? Ip.Zero, Out = oi });
                r.Recursive = false;
            }
            cands.Add(r);
        }
        if (_ospfRoutes.TryGetValue(d, out var or)) cands.AddRange(or);
        if (_bgpRoutes.TryGetValue(d, out var br)) cands.AddRange(br);
        // no ip routing のスイッチは直結だけ(既定ゲートウェイは別扱い)
        if (d.Os == Os.IosXe && d.P.IsSwitch && !d.Cfg.IpRouting)
            cands = cands.Where(c => c.Code is "C" or "L" || c.Vrf != "").ToList();

        // プレフィックスごとに AD の小さいものを採用(同じプロトコルの同値は ECMP)
        foreach (var grp in cands.GroupBy(c => (c.Vrf, c.P)))
        {
            var bestAd = grp.Min(c => c.Ad);
            var chosen = grp.Where(c => c.Ad == bestAd).ToList();
            var first = chosen[0];
            if (chosen.Count > 1 && first.Code == "S")
            {
                foreach (var extra in chosen.Skip(1)) first.Nhs.AddRange(extra.Nhs);
            }
            d.Op.RibOf(grp.Key.Vrf).Add(first);
        }
        // 再帰的な次ホップを解決(出力インターフェースを決める)
        foreach (var (vrf, list) in d.Op.Rib)
        {
            foreach (var r in list.Where(r => r.Nhs.Any(n => n.Out == null)).ToList())
            {
                var ok = new List<NextHop>();
                foreach (var nh in r.Nhs)
                {
                    if (nh.Out != null) { ok.Add(nh); continue; }
                    var res = ResolveNh(d, vrf, nh.Ip, r.P, 0);
                    if (res.Count == 0) continue;
                    foreach (var x in res) ok.Add(new NextHop { Ip = x.Ip.IsZero ? nh.Ip : x.Ip, Out = x.Out });
                }
                if (ok.Count == 0) list.Remove(r);
                else { r.Nhs = ok; }
            }
            list.Sort((a, b) => a.P.CompareTo(b.P));
        }
        // 経路が変わっていなければ時刻を引き継ぐ
        foreach (var (vrf, list) in d.Op.Rib)
        {
            if (!old.TryGetValue(vrf, out var ol)) continue;
            foreach (var r in list)
            {
                var o = ol.FirstOrDefault(x => x.P == r.P && x.Code == r.Code);
                if (o != null && o.Since < r.Since && r.Code is "O" or "O IA" or "O E1" or "O E2" or "O N1" or "O N2" or "B") r.Since = o.Since;
            }
        }
    }

    /// <summary>次ホップ IP を最長一致で解決(再帰)。</summary>
    List<NextHop> ResolveNh(Device d, string vrf, Ip nh, Pfx self, int depth)
    {
        var res = new List<NextHop>();
        if (depth > 8) return res;
        var r = Lookup(d, vrf, nh, exclude: self);
        if (r == null) return res;
        foreach (var n in r.Nhs)
        {
            if (n.Null0) continue;
            if (n.Out != null && (n.Ip.IsZero || r.Code is "C" or "L")) res.Add(new NextHop { Ip = r.Code is "C" or "L" ? nh : n.Ip, Out = n.Out });
            else if (n.Out != null) res.Add(new NextHop { Ip = n.Ip, Out = n.Out });
            else res.AddRange(ResolveNh(d, vrf, n.Ip, r.P, depth + 1));
        }
        return res;
    }

    DateTime SinceFor(Device d, string key)
    {
        if (!d.St.Since.TryGetValue("rt:" + key, out var t))
        {
            t = Initial ? d.BootTime.AddSeconds(90) : Now;
            d.St.Since["rt:" + key] = t;
        }
        return t;
    }

    /// <summary>最長一致の経路検索。</summary>
    public Route Lookup(Device d, string vrf, Ip dst, Pfx? exclude = null)
    {
        if (!d.Op.Rib.TryGetValue(vrf ?? "", out var list)) return null;
        Route best = null;
        foreach (var r in list)
        {
            if (exclude != null && r.P == exclude.Value) continue;
            if (!r.P.Contains(dst)) continue;
            if (best == null || r.P.Len > best.P.Len) best = r;
        }
        return best;
    }

    /// <summary>ホスト(Windows)の経路: 直結サブネットと既定ゲートウェイ。</summary>
    void BuildHostRib(Device d)
    {
        var nic = HostNic(d);
        d.Op.Rib = new();
        if (nic == null || !nic.Op.Up) return;
        var (ip, mask, gw) = HostAddr(d);
        if (ip == null) return;
        var list = d.Op.RibOf("");
        list.Add(new Route { P = Pfx.FromMask(ip.Value, mask.Value), Code = "C", Ad = 0, Nhs = { new NextHop { Out = nic } } });
        if (gw != null) list.Add(new Route { P = Pfx.Default, Code = "S", Ad = 0, Nhs = { new NextHop { Ip = gw.Value, Out = nic } } });
    }

    public static Iface HostNic(Device d) => d.Host?.Team == true ? d.Ifaces.FirstOrDefault(i => i.Kind == IfKind.Team) : d.Ifaces.FirstOrDefault(i => i.Kind == IfKind.Nic);

    /// <summary>ホストの現在の IP 設定(DHCP・APIPA を含む)。</summary>
    public static (Ip? Ip, Ip? Mask, Ip? Gw) HostAddr(Device d)
    {
        var h = d.Host;
        if (h == null) return (null, null, null);
        if (!h.Dhcp) return (h.Ip, h.Mask, h.Gateway);
        if (h.LeaseIp != null) return (h.LeaseIp, h.LeaseMask, h.LeaseGw);
        if (h.Apipa) return (h.ApipaIp, Ip.Parse("255.255.0.0"), null);
        return (null, null, null);
    }

    // ======================= トラッキング =======================
    void Tracks()
    {
        foreach (var d in Devices.Where(x => x.PoweredOn && x.Os == Os.IosXe))
        {
            foreach (var s in d.Cfg.IpSlas.Values)
            {
                bool ok = false;
                if (s.Scheduled)
                {
                    var o = new PingOpts { Dst = s.Target, Vrf = s.Vrf ?? "", Count = 1 };
                    if (s.SourceIface != null) o.SrcIf = d.Find(s.SourceIface);
                    if (s.SourceIp != null) o.Src = s.SourceIp;
                    ok = Probe(d, o);
                }
                d.Op.Slas[s.Id] = ok;
            }
            foreach (var t in d.Cfg.Tracks.Values)
            {
                bool up = t.Kind switch
                {
                    "interface-line" => d.Find(t.Iface)?.Op.Up == true,
                    "interface-routing" => d.Find(t.Iface) is Iface i && i.Op.Up && i.PrimaryIp != null,
                    "ip-route" => d.Op.RibOf("").Any(r => r.P == t.Route),
                    _ => d.Op.Slas.TryGetValue(t.SlaId, out var s) && s
                };
                d.Op.Tracks[t.Id] = up;
            }
        }
    }
}
