namespace CiscoSim.Engine;

// ============================================================================
// BGP-4(IPv4 ユニキャスト)。セッションの成立 → 経路の交換(ポリシー適用)→ ベストパス選択 → RIB へ。
// ============================================================================

public sealed class BgpPath
{
    public Pfx P;
    public Ip NextHop;
    public List<long> AsPath = new();
    public string Origin = "i";     // i / e / ?
    public long? Med;
    public long LocalPref = 100;
    public bool LpSet;
    public int Weight;
    public Ip FromPeer;             // 0.0.0.0 = 自分で生成
    public Ip FromRid;
    public bool Ibgp;
    public bool Local;
    public bool Aggregate, Atomic;
    public string Community;
    public bool Valid = true;
    public bool Best, Multipath, Suppressed, RibFailure;
    public long IgpMetric;
    public DateTime Since;
    public BgpSession Session;
    public string Key => P + "|" + FromPeer + "|" + NextHop + "|" + string.Join(" ", AsPath) + "|" + LocalPref + "|" + Med + "|" + Weight + "|" + Origin + "|" + Community;
    public BgpPath Clone()
    {
        var c = (BgpPath)MemberwiseClone();
        c.AsPath = new List<long>(AsPath);
        c.Best = c.Multipath = c.Suppressed = c.RibFailure = false;
        return c;
    }
}

public sealed class BgpSession
{
    public Device Dev;
    public BgpNbrCfg Cfg;
    public Ip Peer => Cfg.Addr;
    public long RemoteAs => Cfg.RemoteAs;
    public string State = "Idle";
    public string Reason;           // 状態の理由(日本語の説明用)
    public Device PeerDev;
    public BgpSession PeerSession;
    public Ip LocalIp;
    public bool Ibgp;
    public DateTime Since;
    public List<BgpPath> RecvRaw = new();
    public List<BgpPath> Recv = new();
    public List<BgpPath> Sent = new();
    public bool Established => State == "Established";
}

public sealed class BgpRt
{
    public Device Dev;
    public BgpCfg Cfg;
    public Ip Rid;
    public List<BgpSession> Sessions = new();
    public SortedDictionary<Pfx, List<BgpPath>> Table = new();
    public long TableVersion;
    public BgpSession Session(Ip peer) => Sessions.FirstOrDefault(s => s.Peer == peer);
}

public sealed partial class Network
{
    readonly Dictionary<string, DateTime> _bgpSince = new();
    readonly HashSet<string> _bgpReset = new();

    /// <summary>セッションを張り直す(clear ip bgp、設定変更)。</summary>
    public void ResetBgpPeers(Device d, List<Ip> peers, string reason)
    {
        foreach (var ip in peers)
        {
            var key = $"{d.Name}|{ip}";
            if (d.Op.Bgp?.Session(ip) is BgpSession s && s.Established)
            {
                Syslog(d, "BGP-5-NBR_RESET", $"Neighbor {ip} reset ({reason})");
                Syslog(d, "BGP-5-ADJCHANGE", $"neighbor {ip} Down {reason}", $"{d.Hostname}: BGP ネイバー {ip} とのセッションを張り直します({reason})", "BGP");
                Syslog(d, "BGP_SESSION-5-ADJCHANGE", $"neighbor {ip} IPv4 Unicast topology base removed from session  {reason}");
                if (s.PeerDev != null)
                {
                    Syslog(s.PeerDev, "BGP-5-ADJCHANGE", $"neighbor {s.LocalIp} Down Peer closed the session");
                    Syslog(s.PeerDev, "BGP_SESSION-5-ADJCHANGE", $"neighbor {s.LocalIp} IPv4 Unicast topology base removed from session  Peer closed the session");
                    _bgpSince.Remove($"{s.PeerDev.Name}|{s.LocalIp}");
                }
                if (!d.St.BgpPeers.TryGetValue(ip.ToString(), out var st)) d.St.BgpPeers[ip.ToString()] = st = new BgpPeerStats();
                st.Flaps++; st.LastReset = reason; st.LastResetAt = Now;
            }
            _bgpSince.Remove(key);
            _bgpReset.Add(key);
        }
        Touch();
    }

    void Bgp()
    {
        _bgpRoutes.Clear();
        var rts = new List<BgpRt>();
        foreach (var d in Devices.Where(x => x.PoweredOn && x.Cfg.Bgp != null && !x.IsHost))
        {
            if (d.Os == Os.NxOs && !d.Cfg.Features.Contains("bgp")) { d.Op.Bgp = null; continue; }
            var b = d.Cfg.Bgp;
            var rt = new BgpRt { Dev = d, Cfg = b };
            rt.Rid = b.RouterId ?? d.Live.Where(i => i.Kind == IfKind.Loopback && i.Op.Up && i.PrimaryIp != null && i.Vrf == "").Select(i => i.PrimaryIp.Value).DefaultIfEmpty(Ip.Zero).Max();
            if (rt.Rid.IsZero) rt.Rid = d.Live.Where(i => i.Op.Up && i.PrimaryIp != null && i.Vrf == "").Select(i => i.PrimaryIp.Value).DefaultIfEmpty(Ip.Zero).Max();
            var old = d.Op.Bgp;
            d.Op.Bgp = rt;
            rt.TableVersion = d.St.BgpTableVersion;
            foreach (var n in b.Neighbors.Values)
                rt.Sessions.Add(new BgpSession { Dev = d, Cfg = n });
            rts.Add(rt);
        }
        // セッション
        foreach (var rt in rts) foreach (var s in rt.Sessions) SessionState(rt, s, rts);
        // 経路の交換(変化がなくなるまで)
        string last = null;
        for (int round = 0; round < 40; round++)
        {
            foreach (var rt in rts) BestPaths(rt);
            foreach (var rt in rts)
                foreach (var s in rt.Sessions.Where(s => s.Established && s.PeerSession != null))
                {
                    var adv = Advertise(rt, s);
                    s.Sent = adv;
                    Receive(s.PeerSession, adv);
                }
            var sig = string.Join(";", rts.SelectMany(r => r.Sessions).Select(s => s.Peer + ":" + string.Join(",", s.Recv.Select(p => p.Key))));
            if (sig == last) break;
            last = sig;
        }
        foreach (var rt in rts) { BestPaths(rt); Install(rt); }
    }

    // ----------------------- セッションの成立 -----------------------
    void SessionState(BgpRt rt, BgpSession s, List<BgpRt> rts)
    {
        var d = rt.Dev;
        var n = s.Cfg;
        var key = $"{d.Name}|{n.Addr}";
        bool act = n.Activate ?? rt.Cfg.DefaultIpv4Unicast;
        if (n.Shutdown) { s.State = "Idle (Admin)"; s.Reason = "neighbor shutdown で停止中"; return; }
        if (n.RemoteAs == 0) { s.State = "Idle"; return; }
        if (!act) { s.State = "Idle"; s.Reason = "address-family ipv4 で activate されていない"; return; }
        s.Ibgp = n.RemoteAs == rt.Cfg.Asn;
        // 送信元アドレス
        Iface src = null;
        if (n.UpdateSource != null)
        {
            src = d.Find(n.UpdateSource);
            if (src == null || !src.Op.Up || src.PrimaryIp == null) { s.State = "Idle"; s.Reason = $"update-source {n.UpdateSource} が使えない"; return; }
            s.LocalIp = src.PrimaryIp.Value;
        }
        var route = Lookup(d, "", n.Addr);
        if (route == null || route.Nhs.All(x => x.Null0)) { s.State = "Idle"; s.Reason = $"ネイバー {n.Addr} への経路がない"; return; }
        if (src == null)
        {
            var o = route.Nhs.FirstOrDefault(x => x.Out != null)?.Out;
            if (o?.PrimaryIp == null) { s.State = "Idle"; return; }
            s.LocalIp = o.PrimaryIp.Value;
        }
        // eBGP は既定で直結のネイバーだけ(ebgp-multihop / disable-connected-check がなければ)
        if (!s.Ibgp && n.EbgpMultihop == null && !n.DisableConnectedCheck)
        {
            bool connected = d.Live.Any(i => i.Op.Up && i.Vrf == "" && i.OnSubnet(n.Addr));
            if (!connected) { s.State = "Idle"; s.Reason = "eBGP のネイバーが直結していない(ebgp-multihop が必要)"; return; }
        }
        // 相手の機器
        var peerDev = OwnerOf(n.Addr, "");
        var prt = peerDev == null ? null : rts.FirstOrDefault(r => r.Dev == peerDev);
        if (prt == null) { s.State = "Active"; s.Reason = $"{n.Addr} で BGP が動いていない(TCP 179 に応答がない)"; return; }
        // TCP 179 が届くか(経路・ACL・ファイアウォール)
        if (!ProbeTcp(d, s.LocalIp, n.Addr, 179) || !ProbeTcp(peerDev, n.Addr, s.LocalIp, 179, fromPort: 179))
        {
            s.State = "Active"; s.Reason = "TCP 179 の通信が途中で止められている(経路または ACL)"; return;
        }
        var back = prt.Sessions.FirstOrDefault(x => x.Peer == s.LocalIp);
        if (back == null) { s.State = "Active"; s.Reason = $"相手({peerDev.Hostname})に neighbor {s.LocalIp} の設定がない(送信元アドレスが違う可能性)"; return; }
        if (back.Cfg.Shutdown) { s.State = "Active"; s.Reason = "相手側で neighbor shutdown"; return; }
        if (n.RemoteAs != prt.Cfg.Asn)
        {
            s.State = "Idle"; s.Reason = $"remote-as {n.RemoteAs} と相手の AS 番号 {prt.Cfg.Asn} が違う";
            var k = $"wrongas:{n.Addr}:{prt.Cfg.Asn}";
            if (d.St.Logged.Add(k))
            {
                Syslog(d, "BGP-3-NOTIFICATION", $"sent to neighbor {n.Addr} passive 2/2 (peer in wrong AS) 2 bytes {prt.Cfg.Asn & 0xFFFF:X4}", $"{d.Hostname}: BGP ネイバー {n.Addr} の AS 番号が設定(remote-as {n.RemoteAs})と違います(実際は AS {prt.Cfg.Asn})", "BGP");
                Syslog(peerDev, "BGP-3-NOTIFICATION", $"received from neighbor {s.LocalIp} active 2/2 (peer in wrong AS) 2 bytes {prt.Cfg.Asn & 0xFFFF:X4}");
            }
            return;
        }
        d.St.Logged.RemoveWhere(k => k.StartsWith($"wrongas:{n.Addr}:"));
        if (back.Cfg.RemoteAs != rt.Cfg.Asn) { s.State = "Idle"; s.Reason = $"相手の remote-as {back.Cfg.RemoteAs} が自分の AS {rt.Cfg.Asn} と違う"; return; }
        if ((n.Password ?? "") != (back.Cfg.Password ?? ""))
        {
            s.State = "Active"; s.Reason = "MD5 パスワードが一致しない";
            var k = $"badauth:{n.Addr}";
            if (d.St.Logged.Add(k))
                Syslog(d, "TCP-6-BADAUTH", $"{(n.Password == null ? "No" : "Invalid")} MD5 digest from {n.Addr}(179) to {s.LocalIp}({20000 + Math.Abs(k.GetHashCode()) % 40000}) tableid - 0", $"{d.Hostname}: BGP ネイバー {n.Addr} と MD5 パスワードが一致しないためセッションが張れません", "BGP");
            return;
        }
        d.St.Logged.Remove($"badauth:{n.Addr}");
        bool bAct = back.Cfg.Activate ?? prt.Cfg.DefaultIpv4Unicast;
        if (!bAct) { s.State = "Idle"; s.Reason = "相手側で activate されていない"; return; }
        s.State = "Established";
        s.PeerDev = peerDev;
        s.PeerSession = back;
        if (!_bgpSince.TryGetValue(key, out var since))
        {
            since = Initial && !_bgpReset.Contains(key) ? d.BootTime.AddMinutes(3) : Now;
            _bgpSince[key] = since;
        }
        s.Since = since;
    }

    // ----------------------- 経路の生成と広告 -----------------------
    List<BgpPath> LocalPaths(BgpRt rt)
    {
        var d = rt.Dev;
        var res = new List<BgpPath>();
        var rib = d.Op.RibOf("");
        foreach (var (p, rm) in rt.Cfg.Networks)
        {
            // network 文は RIB に完全に一致する経路(BGP 以外)が必要
            var r = rib.FirstOrDefault(x => x.P == p && x.Code != "B");
            if (r == null) continue;
            var path = new BgpPath { P = p, NextHop = Ip.Zero, Local = true, Weight = 32768, Origin = "i", Med = r.Code is "C" or "S" ? 0 : r.Metric, Since = SinceFor(d, "bgpnet" + p) };
            if (r.Code.StartsWith("S") && r.Nhs.FirstOrDefault(n => !n.Ip.IsZero) is NextHop nh) path.NextHop = nh.Ip;
            if (rm != null && ApplyBgpRouteMap(d, rm, path) == null) continue;
            res.Add(path);
        }
        foreach (var rd in rt.Cfg.Redistribute)
        {
            IEnumerable<Route> src = rd.Proto switch
            {
                "connected" => rib.Where(r => r.Code == "C"),
                "static" => rib.Where(r => r.Code.StartsWith("S")),
                "ospf" => rib.Where(r => r.Code.StartsWith("O") && r.Src is OspfProc op && op.Pid == rd.ProcId && !r.Summary),
                _ => Enumerable.Empty<Route>()
            };
            foreach (var r in src)
            {
                if (res.Any(x => x.P == r.P)) continue;
                var path = new BgpPath { P = r.P, NextHop = r.Nhs.FirstOrDefault(n => !n.Ip.IsZero)?.Ip ?? Ip.Zero, Local = true, Weight = 32768, Origin = "?", Med = rd.Metric ?? (r.Code == "C" ? 0 : r.Metric), Since = SinceFor(d, "bgpred" + r.P) };
                if (rd.RouteMap != null && ApplyBgpRouteMap(d, rd.RouteMap, path) == null) continue;
                res.Add(path);
            }
        }
        return res;
    }

    void BestPaths(BgpRt rt)
    {
        var d = rt.Dev;
        var old = rt.Table;
        rt.Table = new SortedDictionary<Pfx, List<BgpPath>>();
        void Add(BgpPath p) { if (!rt.Table.TryGetValue(p.P, out var l)) rt.Table[p.P] = l = new List<BgpPath>(); l.Add(p); }
        foreach (var p in LocalPaths(rt)) Add(p);
        foreach (var s in rt.Sessions.Where(s => s.Established)) foreach (var p in s.Recv) Add(p.Clone());
        // 集約(aggregate-address)
        foreach (var ag in rt.Cfg.Aggregates)
        {
            var comps = rt.Table.Where(kv => ag.P.Contains(kv.Key) && kv.Key != ag.P).ToList();
            if (comps.Count == 0) continue;
            Add(new BgpPath { P = ag.P, NextHop = Ip.Zero, Local = true, Aggregate = true, Atomic = !ag.AsSet, Weight = 32768, Origin = "i", Since = SinceFor(d, "agg" + ag.P) });
            if (ag.SummaryOnly) foreach (var (_, list) in comps) foreach (var p in list) p.Suppressed = true;
        }
        long changes = 0;
        foreach (var (pfx, paths) in rt.Table)
        {
            foreach (var p in paths)
            {
                if (p.Local) { p.Valid = true; continue; }
                // 次ホップへの到達性(BGP 経路自身による解決は不可)
                var nr = Lookup(d, "", p.NextHop);
                p.Valid = nr != null && !(nr.Code == "B" && nr.P.Contains(pfx.Net) && nr.P.Len <= pfx.Len) && nr.P != pfx;
                p.IgpMetric = nr?.Metric ?? 0;
            }
            var valid = paths.Where(p => p.Valid).ToList();
            if (valid.Count == 0) continue;
            var best = valid.Aggregate((a, b) => Better(rt, a, b) ? a : b);
            best.Best = true;
            // マルチパス
            int maxp = best.Ibgp ? rt.Cfg.MaxPathsIbgp : rt.Cfg.MaxPaths;
            if (maxp > 1)
                foreach (var p in valid.Where(p => p != best && p.Weight == best.Weight && p.LocalPref == best.LocalPref && p.AsPath.Count == best.AsPath.Count && p.Origin == best.Origin && p.Med == best.Med && p.Ibgp == best.Ibgp && p.IgpMetric == best.IgpMetric && FirstAs(p) == FirstAs(best)).Take(maxp - 1))
                    p.Multipath = true;
            if (!old.TryGetValue(pfx, out var op) || op.FirstOrDefault(x => x.Best)?.Key != best.Key) changes++;
        }
        foreach (var pfx in old.Keys.Where(k => !rt.Table.ContainsKey(k))) changes++;
        if (changes > 0) { d.St.BgpTableVersion += changes; }
        rt.TableVersion = d.St.BgpTableVersion;
    }

    static long FirstAs(BgpPath p) => p.AsPath.Count > 0 ? p.AsPath[0] : 0;

    /// <summary>ベストパスの比較(a の方が良ければ true)。IOS の順序どおり。</summary>
    static bool Better(BgpRt rt, BgpPath a, BgpPath b)
    {
        if (a.Weight != b.Weight) return a.Weight > b.Weight;
        if (a.LocalPref != b.LocalPref) return a.LocalPref > b.LocalPref;
        if (a.Local != b.Local) return a.Local;
        if (a.AsPath.Count != b.AsPath.Count) return a.AsPath.Count < b.AsPath.Count;
        int oa = OriginRank(a.Origin), ob = OriginRank(b.Origin);
        if (oa != ob) return oa < ob;
        if ((rt.Cfg.AlwaysCompareMed || FirstAs(a) == FirstAs(b)) && (a.Med ?? 0) != (b.Med ?? 0)) return (a.Med ?? 0) < (b.Med ?? 0);
        if (a.Ibgp != b.Ibgp) return !a.Ibgp;
        if (a.IgpMetric != b.IgpMetric) return a.IgpMetric < b.IgpMetric;
        if (a.FromRid != b.FromRid) return a.FromRid < b.FromRid;
        return a.FromPeer <= b.FromPeer;
    }

    static int OriginRank(string o) => o switch { "i" => 0, "e" => 1, _ => 2 };

    /// <summary>セッション s の相手へ広告する経路。</summary>
    List<BgpPath> Advertise(BgpRt rt, BgpSession s)
    {
        var res = new List<BgpPath>();
        var n = s.Cfg;
        var myAs = rt.Cfg.Asn;
        foreach (var (pfx, paths) in rt.Table)
        {
            var best = paths.FirstOrDefault(p => p.Best);
            if (best == null || best.Suppressed) continue;
            if (!best.Local && best.Session == s) continue;                 // 受け取った相手には返さない
            if (!best.Local && best.Ibgp && s.Ibgp && !(best.Session?.Cfg.RrClient == true || n.RrClient)) continue;   // iBGP のスプリット・ホライズン
            var p = best.Clone();
            p.Session = null;
            if (!s.Ibgp)
            {
                p.AsPath.Insert(0, myAs);
                if (n.RemovePrivateAs) p.AsPath = p.AsPath.Where(a => !(a >= 64512 && a <= 65534)).ToList();
                if (n.AsOverride) p.AsPath = p.AsPath.Select(a => a == n.RemoteAs ? myAs : a).ToList();
                p.NextHop = s.LocalIp;
                p.LocalPref = 100; p.LpSet = false;
                if (!best.Local && !best.Ibgp) p.Med = null;   // eBGP から受けた MED は他の eBGP へは渡さない
            }
            else
            {
                if (best.Local || n.NextHopSelf) p.NextHop = best.Local && !best.NextHop.IsZero && !n.NextHopSelf ? best.NextHop : s.LocalIp;
            }
            p.Weight = 0;
            if (n.SendCommunity == null) p.Community = null;
            if (n.PlOut != null && !PrefixListPermits(rt.Dev, n.PlOut, p.P)) continue;
            if (n.RmOut != null)
            {
                var r = ApplyBgpRouteMap(rt.Dev, n.RmOut, p, outbound: true, ibgp: s.Ibgp);
                if (r == null) continue;
            }
            res.Add(p);
        }
        if (n.DefaultOriginate)
            res.Add(new BgpPath { P = Pfx.Default, NextHop = s.LocalIp, AsPath = s.Ibgp ? new() : new() { myAs }, Origin = "i", Since = Now });
        return res;
    }

    /// <summary>相手から届いた経路を受け取り、受信ポリシーを適用する。</summary>
    void Receive(BgpSession s, List<BgpPath> adv)
    {
        var d = s.Dev;
        var rt = d.Op.Bgp;
        s.RecvRaw = adv.Select(p => p.Clone()).ToList();
        var res = new List<BgpPath>();
        foreach (var raw in adv)
        {
            var p = raw.Clone();
            p.Session = s;
            p.FromPeer = s.Peer;
            p.FromRid = s.PeerDev.Op.Bgp?.Rid ?? s.Peer;
            p.Ibgp = s.Ibgp;
            p.Local = false;
            p.Weight = s.Cfg.Weight ?? 0;
            if (!s.Ibgp) { p.LocalPref = 100; p.LpSet = false; }
            // AS パスのループ検出
            int own = p.AsPath.Count(a => a == rt.Cfg.Asn);
            if (!s.Ibgp && own > (s.Cfg.AllowAsIn ?? 0)) continue;
            if (s.Cfg.PlIn != null && !PrefixListPermits(d, s.Cfg.PlIn, p.P)) continue;
            if (s.Cfg.RmIn != null && ApplyBgpRouteMap(d, s.Cfg.RmIn, p, outbound: false, ibgp: s.Ibgp) == null) continue;
            var key = $"bgprx:{s.Peer}:{p.P}";
            p.Since = SinceFor(d, key);
            res.Add(p);
        }
        if (s.Cfg.MaxPrefix is int mx && res.Count > mx)
        {
            if (d.St.Logged.Add($"maxpfx:{s.Peer}"))
                Syslog(d, "BGP-3-MAXPFXEXCEED", $"Number of prefixes received from {s.Peer} (afi 0) reaches {res.Count}, max {mx}", $"{d.Hostname}: BGP ネイバー {s.Peer} から受け取った経路数が上限 {mx} を超えたためセッションを切ります", "BGP");
            s.State = "Idle (PfxCt)";
            res.Clear();
        }
        s.Recv = res;
    }

    void Install(BgpRt rt)
    {
        var d = rt.Dev;
        var list = new List<Route>();
        var rib = d.Op.RibOf("");
        foreach (var (pfx, paths) in rt.Table)
        {
            var best = paths.FirstOrDefault(p => p.Best);
            if (best == null) continue;
            if (best.Local && !best.Aggregate) continue;
            int ad = best.Aggregate ? rt.Cfg.DistLocal : best.Ibgp ? rt.Cfg.DistInt : rt.Cfg.DistExt;
            // より小さい AD の経路があれば RIB-failure
            var other = rib.FirstOrDefault(r => r.P == pfx && r.Code != "B" && r.Ad < ad);
            if (other != null) { best.RibFailure = true; continue; }
            var r = new Route { P = pfx, Code = "B", Ad = ad, Metric = best.Med ?? 0, Src = best, Since = best.Since };
            if (best.Aggregate) r.Nhs.Add(new NextHop { Out = d.Find("Null0") ?? d.Ifaces.First(), Null0 = true });
            else
            {
                r.Recursive = true;
                r.RecursiveNh = best.NextHop;
                foreach (var p in paths.Where(p => p.Best || p.Multipath)) r.Nhs.Add(new NextHop { Ip = p.NextHop });
            }
            list.Add(r);
        }
        _bgpRoutes[d] = list;
    }

    // ----------------------- ポリシー -----------------------
    public bool PrefixListPermits(Device d, string name, Pfx p)
    {
        if (!d.Cfg.PrefixLists.TryGetValue(name, out var pl)) return true;   // 存在しない prefix-list はすべて許可(IOS の動作)
        foreach (var e in pl.Entries)
        {
            if (!e.P.Contains(p.Net) || p.Len < e.P.Len) continue;
            if (e.Ge == null && e.Le == null) { if (p.Len != e.P.Len) continue; }
            else
            {
                int lo = e.Ge ?? e.P.Len, hi = e.Le ?? 32;
                if (p.Len < lo || p.Len > hi) continue;
            }
            return e.Permit;
        }
        return false;
    }

    /// <summary>BGP 経路に route-map を適用(不許可なら null)。</summary>
    BgpPath ApplyBgpRouteMap(Device d, string name, BgpPath p, bool outbound = false, bool ibgp = false)
    {
        if (!d.Cfg.RouteMaps.TryGetValue(name, out var rm)) return null;   // 存在しない route-map は拒否
        foreach (var e in rm.Entries.Values)
        {
            if (!RouteMapMatches(d, e, p.P, null)) continue;
            if (!e.Permit) return null;
            if (e.SetLocalPref != null) { p.LocalPref = e.SetLocalPref.Value; p.LpSet = true; }
            if (e.SetWeight != null && !outbound) p.Weight = e.SetWeight.Value;
            if (e.SetMetric != null) p.Med = e.SetMetric;
            if (e.SetPrepend.Count > 0) p.AsPath.InsertRange(outbound ? 1 : 0, e.SetPrepend);
            if (e.SetCommunity != null) p.Community = e.SetCommunityAdditive && p.Community != null ? p.Community + " " + e.SetCommunity : e.SetCommunity;
            if (e.SetNextHop != null) p.NextHop = e.SetNextHop.Value;
            if (e.SetOrigin != null) p.Origin = e.SetOrigin == "igp" ? "i" : "?";
            return p;
        }
        return null;
    }

    /// <summary>再配布などで使う route-map(不許可なら null、許可ならその節)。</summary>
    public RouteMapEntry ApplyRouteMap(Device d, string name, Pfx p, Route r)
    {
        if (!d.Cfg.RouteMaps.TryGetValue(name, out var rm)) return null;
        foreach (var e in rm.Entries.Values)
        {
            if (!RouteMapMatches(d, e, p, r)) continue;
            return e.Permit ? e : null;
        }
        return null;
    }

    bool RouteMapMatches(Device d, RouteMapEntry e, Pfx p, Route r)
    {
        foreach (var pl in e.MatchPrefixLists) if (!PrefixListPermits(d, pl, p)) return false;
        foreach (var acl in e.MatchAcls)
            if (d.Cfg.Acls.TryGetValue(acl, out var a) && !AclPermits(d, acl, new Packet { Src = p.Net, Dst = p.Mask, Proto = "ip" }, count: false)) return false;
        if (e.MatchTag != null && r?.Tag != e.MatchTag) return false;
        if (e.MatchInterfaces.Count > 0 && r != null && !r.Nhs.Any(n => e.MatchInterfaces.Contains(n.Out?.Name))) return false;
        return true;
    }
}
