namespace CiscoSim.Engine;

// ============================================================================
// OSPFv2。隣接関係 → DR/BDR → LSA(type 1/2/3/4/5/7)→ エリアごとの SPF → エリア間 → 外部経路。
// タイマーの経過は模擬せず、設定が変わるたびに収束後の状態を計算する。
// ============================================================================

public sealed class OspfIf
{
    public Device Dev;
    public OspfProc Proc;
    public Iface If;
    public AreaId Area;
    public Ip Ip, Mask;
    public int Cost, Hello, Dead, Prio;
    public string NetType;          // BROADCAST / POINT_TO_POINT / LOOPBACK
    public bool Passive;
    public string Auth;             // null / "plain" / "md5"
    public string AuthKey;
    public int Mtu;
    public bool MtuIgnore;
    public string State = "DOWN";   // DR / BDR / DROTHER / P2P / LOOP / WAIT
    public OspfIf Dr, Bdr;
    public List<OspfNbr> Nbrs = new();
    public List<(Ip Addr, Ip Mask)> Secondaries = new();
    public Pfx Net => Pfx.FromMask(Ip, Mask);
}

public sealed class OspfNbr
{
    public OspfIf Local, Remote;
    public Ip Rid => Remote.Proc.Rid;
    public Ip Addr => Remote.Ip;
    public int Prio => Remote.Prio;
    public string State;            // FULL / 2WAY / INIT / EXSTART
    public string Role;             // DR / BDR / DROTHER / -
    public DateTime Since;
    public int Changes = 6;
}

public sealed class OspfLink
{
    public int Type;                // 1=p2p, 2=transit, 3=stub
    public Ip Id, Data;
    public int Metric;
    public OspfIf If;
}

public sealed class Lsa
{
    public int Type;
    public AreaId Area;
    public Ip LsId, Adv;
    public long Seq;
    public DateTime Born;
    public int Checksum;
    public List<OspfLink> Links = new();
    public bool B, E;
    public Ip Mask;
    public List<Ip> Attached = new();
    public int Metric;
    public int EType = 2;
    public int Tag;
    public Ip Fwd;
    public OspfProc Origin;
    public int Age(DateTime now) => (int)Math.Min(3599, (now - Born).TotalSeconds % 1800);
}

public sealed class OspfProc
{
    public Device Dev;
    public OspfCfg Cfg;
    public int Pid => Cfg.Pid;
    public Ip Rid;
    public List<OspfIf> Ifs = new();
    public bool Abr, Asbr;
    public SortedDictionary<uint, List<Lsa>> Lsdb = new();   // エリアごとに見えている LSA
    public List<Lsa> Ext = new();                             // type 5
    public List<Route> Routes = new();
    public HashSet<uint> Areas => Ifs.Select(i => i.Area.V).ToHashSet();
    public int SpfRuns;
    public DateTime LastSpf;
}

public sealed partial class Network
{
    readonly Dictionary<Iface, (Iface Dr, Iface Bdr)> _drState = new();
    readonly Dictionary<string, (long Seq, DateTime Born, string Sig)> _lsaMeta = new();
    readonly Dictionary<string, DateTime> _nbrSince = new();
    readonly HashSet<string> _ospfCleared = new();

    public bool OspfRunning(Device d, int pid) => d.Op.Ospf.ContainsKey(pid);

    /// <summary>clear ip ospf process: 隣接をすべて張り直し、ルーター ID を選び直す。</summary>
    public void ClearOspf(Device d, int? pid)
    {
        foreach (var p in d.Cfg.Ospf.Keys.Where(k => pid == null || k == pid))
        {
            d.St.OspfRid.Remove(p.ToString());
            _ospfCleared.Add($"{d.Name}:{p}");
            // DR の座を明け渡す
            foreach (var i in d.Live) _drState.Remove(i);
            foreach (var kv in _drState.Where(kv => kv.Value.Dr?.Dev == d || kv.Value.Bdr?.Dev == d).ToList())
                _drState[kv.Key] = (kv.Value.Dr?.Dev == d ? null : kv.Value.Dr, kv.Value.Bdr?.Dev == d ? null : kv.Value.Bdr);
            if (d.Op.Ospf.TryGetValue(p, out var proc))
                foreach (var oi in proc.Ifs)
                    foreach (var n in oi.Nbrs.Where(n => n.State is "FULL" or "2WAY"))
                    {
                        Syslog(d, "OSPF-5-ADJCHG", $"Process {p}, Nbr {n.Rid} on {oi.If.Name} from {n.State} to DOWN, Neighbor Down: Interface down or detached", null);
                        _nbrSince.Remove(NbrKey(oi, n.Remote));
                        _nbrSince.Remove(NbrKey(n.Remote, oi));
                    }
        }
        Touch();
    }

    static string NbrKey(OspfIf a, OspfIf b) => $"{a.Dev.Name}|{a.If.Name}|{b.Dev.Name}|{b.If.Name}";

    // ======================= 本体 =======================
    void Ospf()
    {
        _ospfRoutes.Clear();
        var procs = new List<OspfProc>();
        foreach (var d in Devices.Where(x => x.PoweredOn && !x.IsHost))
        {
            d.Op.Ospf.Clear();
            d.Op.OspfNbrs.Clear();
            if (d.Os == Os.NxOs && !d.Cfg.Features.Contains("ospf")) continue;
            if (!d.Routing) continue;
            foreach (var oc in d.Cfg.Ospf.Values)
            {
                if (oc.Shutdown) continue;
                var p = new OspfProc { Dev = d, Cfg = oc };
                // ルーター ID(一度決めたら clear ip ospf process / 再起動まで変わらない)
                var key = oc.Pid.ToString();
                if (!d.St.OspfRid.TryGetValue(key, out var rid))
                {
                    rid = oc.RouterId ?? d.Live.Where(i => i.Kind == IfKind.Loopback && i.Op.Up && i.PrimaryIp != null && i.Vrf == "").Select(i => i.PrimaryIp.Value).DefaultIfEmpty(Ip.Zero).Max();
                    if (rid.IsZero) rid = d.Live.Where(i => i.Op.Up && i.PrimaryIp != null && i.Vrf == "").Select(i => i.PrimaryIp.Value).DefaultIfEmpty(Ip.Zero).Max();
                    if (rid.IsZero)
                    {
                        if (d.St.Logged.Add("nortrid:" + key)) Syslog(d, "OSPF-4-NORTRID", $"OSPF process {oc.Pid} failed to allocate unique router-id and cannot start", $"{d.Hostname}: OSPF のルーター ID を決められないため起動できません(IP アドレスのある up のインターフェースがない)", "OSPF");
                        continue;
                    }
                    d.St.OspfRid[key] = rid;
                }
                p.Rid = rid;
                // OSPF を動かすインターフェース
                foreach (var i in d.Live.Where(i => i.Op.Up && i.PrimaryIp != null && i.Vrf == "" && !i.IsSwitchport))
                {
                    AreaId? area = null;
                    if (i.Cfg.OspfPid == oc.Pid && i.Cfg.OspfArea != null) area = i.Cfg.OspfArea;
                    else if (i.Cfg.OspfPid == null)
                    {
                        var net = oc.Networks.Where(n => new WildAddr(n.Addr, n.Wild).Matches(i.PrimaryIp.Value))
                                              .OrderBy(n => System.Numerics.BitOperations.PopCount(n.Wild.V)).FirstOrDefault();
                        if (net != null) area = net.Area;
                    }
                    if (area == null) continue;
                    var nt = i.Cfg.OspfNetType?.ToUpperInvariant().Replace("-", "_") ?? (i.Kind == IfKind.Loopback ? "LOOPBACK" : "BROADCAST");
                    if (nt == "POINT_TO_POINT" && i.Kind == IfKind.Loopback) nt = "LOOPBACK_P2P";
                    var ac = oc.Areas.GetValueOrDefault(area.Value.V);
                    var oif = new OspfIf
                    {
                        Dev = d, Proc = p, If = i, Area = area.Value, Ip = i.PrimaryIp.Value, Mask = i.PrimaryMask.Value,
                        Cost = i.Cfg.OspfCost ?? (int)Math.Clamp(oc.RefBwMbps * 1000 / Math.Max(1, i.BandwidthKbps), 1, 65535),
                        Hello = i.Cfg.OspfHello ?? (nt == "NON_BROADCAST" ? 30 : 10),
                        Prio = i.Cfg.OspfPriority ?? 1,
                        NetType = nt == "LOOPBACK_P2P" ? "POINT_TO_POINT" : nt,
                        Passive = IsPassive(oc, i),
                        Mtu = i.IpMtu,
                        MtuIgnore = i.Cfg.OspfMtuIgnore,
                    };
                    if (i.Kind == IfKind.Loopback && nt == "LOOPBACK") oif.Cost = 1;
                    oif.Dead = i.Cfg.OspfDead ?? oif.Hello * 4;
                    // 認証: インターフェースの指定が優先、なければエリアの指定
                    var auth = i.Cfg.OspfAuth ?? ac?.Auth;
                    if (auth == "message-digest") { oif.Auth = "md5"; oif.AuthKey = i.Cfg.OspfMd5Keys.Count > 0 ? i.Cfg.OspfMd5Keys.Last().Key + ":" + i.Cfg.OspfMd5Keys.Last().Value : ""; }
                    else if (auth == "") { oif.Auth = "plain"; oif.AuthKey = i.Cfg.OspfAuthKey ?? ""; }
                    foreach (var s in i.Cfg.Secondaries)
                        if (oc.Networks.Any(n => n.Area == area && new WildAddr(n.Addr, n.Wild).Matches(s.Addr))) oif.Secondaries.Add(s);
                    p.Ifs.Add(oif);
                }
                if (p.Ifs.Count == 0 && oc.Networks.Count == 0 && !d.Live.Any(i => i.Cfg.OspfPid == oc.Pid)) { d.Op.Ospf[oc.Pid] = p; continue; }
                procs.Add(p);
                d.Op.Ospf[oc.Pid] = p;
            }
        }
        Adjacencies(procs);
        BuildLsas(procs);
        foreach (var p in procs) p.Routes.Clear();
        IntraAndInter(procs);
        External(procs);
        foreach (var p in procs)
        {
            if (!_ospfRoutes.TryGetValue(p.Dev, out var list)) _ospfRoutes[p.Dev] = list = new List<Route>();
            list.AddRange(p.Routes);
        }
    }

    static bool IsPassive(OspfCfg oc, Iface i)
    {
        if (i.Cfg.NxOspfPassive is bool nx) return nx;
        if (oc.PassiveDefault) return !oc.NoPassive.Contains(i.Name);
        return oc.Passive.Contains(i.Name);
    }

    // ----------------------- 隣接関係 -----------------------
    void Adjacencies(List<OspfProc> procs)
    {
        var all = procs.SelectMany(p => p.Ifs).Where(i => i.NetType != "LOOPBACK" && !i.Passive).ToList();
        foreach (var i in procs.SelectMany(p => p.Ifs)) i.State = i.NetType switch { "LOOPBACK" => "LOOP", "POINT_TO_POINT" => "P2P", _ => "DR" };
        foreach (var grp in all.GroupBy(i => SegOf(i.If)).Where(g => g.Key >= 0))
        {
            var members = grp.ToList();
            var hear = new Dictionary<(OspfIf, OspfIf), bool>();
            var compat = new List<(OspfIf A, OspfIf B, string Why)>();
            foreach (var a in members)
                foreach (var b in members)
                {
                    if (a == b || a.Dev == b.Dev) continue;
                    hear[(a, b)] = CanHear(a, b);   // b が a の hello を受け取れるか
                }
            // 隣接候補の組を調べる
            var twoWay = new List<(OspfIf, OspfIf)>();
            foreach (var a in members)
                foreach (var b in members)
                {
                    if (a.Dev == b.Dev || string.CompareOrdinal(a.Dev.Name + a.If.Name, b.Dev.Name + b.If.Name) >= 0) continue;
                    var why = Mismatch(a, b);
                    bool ab = hear[(a, b)], ba = hear[(b, a)];
                    if (why != null)
                    {
                        LogMismatch(a, b, why);
                        LogMismatch(b, a, why);
                        continue;
                    }
                    if (a.Proc.Rid == b.Proc.Rid)
                    {
                        var k = $"duprid:{a.If.Name}:{b.Proc.Rid}";
                        if (a.Dev.St.Logged.Add(k)) Syslog(a.Dev, "OSPF-4-DUP_RTRID_NBR", $"OSPF detected duplicate router-id {b.Proc.Rid} from {b.Ip} on interface {a.If.Name}",
                            $"{a.Dev.Hostname}: 隣接ルーター {b.Dev.Hostname} のルーター ID {b.Proc.Rid} が自分と同じです。OSPF の隣接関係は作られません", "OSPF");
                        var k2 = $"duprid:{b.If.Name}:{a.Proc.Rid}";
                        if (b.Dev.St.Logged.Add(k2)) Syslog(b.Dev, "OSPF-4-DUP_RTRID_NBR", $"OSPF detected duplicate router-id {a.Proc.Rid} from {a.Ip} on interface {b.If.Name}");
                        continue;
                    }
                    if (ab && ba) twoWay.Add((a, b));
                    else if (ab) AddNbr(b, a, "INIT");
                    else if (ba) AddNbr(a, b, "INIT");
                }
            // DR/BDR 選出(ブロードキャスト)
            var bcast = members.Where(i => i.NetType is "BROADCAST" or "NON_BROADCAST").ToList();
            var comps = Components(bcast, twoWay);
            foreach (var comp in comps) ElectDr(comp);
            // 隣接状態
            foreach (var (a, b) in twoWay)
            {
                bool p2p = a.NetType == "POINT_TO_POINT" || b.NetType == "POINT_TO_POINT";
                bool mtuBad = a.Mtu != b.Mtu && !(a.MtuIgnore && b.MtuIgnore);
                string st;
                if (p2p) st = "FULL";
                else st = a.Dr == a || a.Bdr == a || b.Dr == b || b.Bdr == b || a.Dr == b || a.Bdr == b ? "FULL" : "2WAY";
                if (mtuBad && st == "FULL")
                {
                    // MTU の小さい側は EXSTART、大きい側は EXCHANGE で止まる
                    AddNbr(a, b, a.Mtu > b.Mtu ? "EXCHANGE" : "EXSTART");
                    AddNbr(b, a, b.Mtu > a.Mtu ? "EXCHANGE" : "EXSTART");
                    var k = $"mtu:{a.If.Name}:{b.Ip}";
                    if (a.Dev.St.Logged.Add(k))
                        Explain(a.Dev, "OSPF", $"{a.Dev.Hostname} {a.If.Short} と {b.Dev.Hostname} {b.If.Short}: IP MTU が違う({a.Mtu} と {b.Mtu})ため DBD の交換で止まり、OSPF の隣接が FULL になりません(EXSTART/EXCHANGE)");
                    continue;
                }
                a.Dev.St.Logged.RemoveWhere(x => x.StartsWith($"mtu:{a.If.Name}:"));
                AddNbr(a, b, st);
                AddNbr(b, a, st);
            }
        }
        // 表示用の状態文字列
        foreach (var i in procs.SelectMany(p => p.Ifs))
        {
            if (i.NetType is "BROADCAST" or "NON_BROADCAST")
                i.State = i.Passive ? "DR" : i.Dr == i ? "DR" : i.Bdr == i ? "BDR" : i.Dr == null ? "WAIT" : "DROTHER";
            foreach (var n in i.Nbrs) n.Role = i.NetType == "POINT_TO_POINT" || n.Remote.NetType == "POINT_TO_POINT" ? "-" : n.Remote == i.Dr ? "DR" : n.Remote == i.Bdr ? "BDR" : "DROTHER";
            i.Dev.Op.OspfNbrs.AddRange(i.Nbrs);
        }
    }

    void AddNbr(OspfIf local, OspfIf remote, string state)
    {
        var key = NbrKey(local, remote);
        if (!_nbrSince.TryGetValue(key, out var since))
        {
            since = Initial ? local.Dev.BootTime.AddMinutes(2) : Now;
            _nbrSince[key] = since;
        }
        local.Nbrs.Add(new OspfNbr { Local = local, Remote = remote, State = state, Since = since });
    }

    /// <summary>b が a の hello を受け取れるか(受信側の inbound ACL で OSPF が落とされないか)。</summary>
    bool CanHear(OspfIf a, OspfIf b)
    {
        var acl = b.If.Cfg.AclIn;
        if (acl == null || b.Dev.Os != Os.IosXe) return true;
        var pkt = new Packet { Src = a.Ip, Dst = Ip.Parse("224.0.0.5"), Proto = "ospf", ProtoNum = 89, Ttl = 1 };
        return AclPermits(b.Dev, acl, pkt, count: false);
    }

    static string Mismatch(OspfIf a, OspfIf b)
    {
        if (a.Area != b.Area) return "area";
        bool p2p = a.NetType == "POINT_TO_POINT" && b.NetType == "POINT_TO_POINT";
        if (!p2p && a.Mask != b.Mask) return "mask";
        if (!a.Net.Contains(b.Ip) || !b.Net.Contains(a.Ip)) return "subnet";
        if (a.Hello != b.Hello) return "hello";
        if (a.Dead != b.Dead) return "dead";
        if ((a.Auth ?? "") != (b.Auth ?? "")) return "authtype";
        if (a.Auth != null && a.AuthKey != b.AuthKey) return "authkey";
        var ac = a.Proc.Cfg.Areas.GetValueOrDefault(a.Area.V);
        var bc = b.Proc.Cfg.Areas.GetValueOrDefault(b.Area.V);
        bool sa = ac?.Stub == true, sb = bc?.Stub == true, na = ac?.Nssa == true, nb = bc?.Nssa == true;
        if (sa != sb || na != nb) return "stub";
        return null;
    }

    void LogMismatch(OspfIf rx, OspfIf tx, string why)
    {
        var key = $"ospfmm:{rx.If.Name}:{tx.Ip}:{why}";
        if (!rx.Dev.St.Logged.Add(key)) return;
        switch (why)
        {
            case "area":
                Syslog(rx.Dev, "OSPF-4-ERRRCV", $"Received invalid packet: mismatched area ID from backbone area from {tx.Ip}, {rx.If.Name}",
                    $"{rx.Dev.Hostname} {rx.If.Short}: 相手({tx.Dev.Hostname})のエリア番号が違うため OSPF の隣接が作れません(自分 {rx.Area} / 相手 {tx.Area})", "OSPF");
                break;
            case "hello":
            case "dead":
                Explain(rx.Dev, "OSPF", $"{rx.Dev.Hostname} {rx.If.Short}: {tx.Dev.Hostname} と Hello/Dead 間隔が一致しません(自分 {rx.Hello}/{rx.Dead}秒、相手 {tx.Hello}/{tx.Dead}秒)。hello を無視するので隣接が作られません。実機では既存の隣接は Dead 間隔の経過後に切れます");
                break;
            case "mask":
            case "subnet":
                Explain(rx.Dev, "OSPF", $"{rx.Dev.Hostname} {rx.If.Short}: {tx.Dev.Hostname} とサブネット/マスクが一致しません({rx.Ip}/{rx.Mask.MaskLen()} と {tx.Ip}/{tx.Mask.MaskLen()})。OSPF の隣接が作られません");
                break;
            case "authtype":
                Syslog(rx.Dev, "OSPF-4-ERRRCV", $"Received invalid packet: mismatched authentication type from {tx.Ip}, {rx.If.Name}", $"{rx.Dev.Hostname}: {tx.Dev.Hostname} と OSPF 認証の種類が違います", "OSPF");
                break;
            case "authkey":
                Syslog(rx.Dev, "OSPF-4-ERRRCV", $"Received invalid packet: Bad authentication key from {tx.Ip}, {rx.If.Name}", $"{rx.Dev.Hostname}: {tx.Dev.Hostname} と OSPF 認証のキーが一致しません", "OSPF");
                break;
            case "stub":
                Explain(rx.Dev, "OSPF", $"{rx.Dev.Hostname} {rx.If.Short}: {tx.Dev.Hostname} とエリアの種類(stub / NSSA)の設定が一致しないため、隣接が作られません");
                break;
        }
    }

    static List<List<OspfIf>> Components(List<OspfIf> nodes, List<(OspfIf, OspfIf)> edges)
    {
        var res = new List<List<OspfIf>>();
        var seen = new HashSet<OspfIf>();
        foreach (var n in nodes)
        {
            if (!seen.Add(n)) continue;
            var comp = new List<OspfIf> { n };
            var q = new Queue<OspfIf>(); q.Enqueue(n);
            while (q.Count > 0)
            {
                var x = q.Dequeue();
                foreach (var (a, b) in edges)
                {
                    var y = a == x ? b : b == x ? a : null;
                    if (y == null || !nodes.Contains(y) || !seen.Add(y)) continue;
                    comp.Add(y); q.Enqueue(y);
                }
            }
            res.Add(comp);
        }
        return res;
    }

    /// <summary>DR/BDR の選出。いまの DR/BDR が残っていればそのまま(プリエンプトしない)。</summary>
    void ElectDr(List<OspfIf> comp)
    {
        var eligible = comp.Where(i => i.Prio > 0).ToList();
        (Iface Dr, Iface Bdr) prev = default;
        foreach (var i in comp) if (_drState.TryGetValue(i.If, out var s) && (s.Dr != null || s.Bdr != null)) { prev = s; break; }
        OspfIf dr = eligible.FirstOrDefault(i => i.If == prev.Dr);
        OspfIf bdr = eligible.FirstOrDefault(i => i.If == prev.Bdr && i != dr);
        OspfIf Best(IEnumerable<OspfIf> xs) => xs.OrderByDescending(i => i.Prio).ThenByDescending(i => i.Proc.Rid.V).FirstOrDefault();
        if (dr == null)
        {
            if (bdr != null) { dr = bdr; bdr = null; }
            else dr = Best(eligible);
        }
        if (bdr == null && comp.Count > 1) bdr = Best(eligible.Where(i => i != dr));
        foreach (var i in comp) { i.Dr = dr; i.Bdr = bdr; _drState[i.If] = (dr?.If, bdr?.If); }
    }

    // ----------------------- LSA -----------------------
    void Meta(Lsa l, string sig)
    {
        var key = $"{l.Area.V}|{l.Type}|{l.LsId}|{l.Adv}|{l.Origin?.Dev.Name}";
        if (!_lsaMeta.TryGetValue(key, out var m))
        {
            m = (0x80000001L + (Math.Abs(key.GetHashCode()) % 40), Initial ? Now.AddSeconds(-(Math.Abs(key.GetHashCode()) % 1700)) : Now, sig);
        }
        else if (m.Sig != sig) m = (m.Seq + 1, Now, sig);
        _lsaMeta[key] = m;
        l.Seq = m.Seq; l.Born = m.Born;
        l.Checksum = (int)((uint)(sig + m.Seq).GetHashCode() % 0xFFFF);
    }

    void BuildLsas(List<OspfProc> procs)
    {
        foreach (var p in procs)
        {
            p.Lsdb.Clear(); p.Ext.Clear();
            var areas = p.Areas;
            p.Abr = areas.Count > 1 && areas.Contains(0);
            p.Asbr = p.Cfg.Redistribute.Count > 0 || p.Cfg.DefaultInfo;
        }
        // ルーター LSA(type 1)とネットワーク LSA(type 2)
        var router = new List<Lsa>();
        var network = new List<Lsa>();
        foreach (var p in procs)
        {
            foreach (var area in p.Areas)
            {
                var l = new Lsa { Type = 1, Area = p.Ifs.First(i => i.Area.V == area).Area, LsId = p.Rid, Adv = p.Rid, Origin = p, B = p.Abr, E = p.Asbr && !IsStubLike(p, area) };
                foreach (var i in p.Ifs.Where(i => i.Area.V == area))
                {
                    if (i.NetType == "LOOPBACK")
                    {
                        l.Links.Add(new OspfLink { Type = 3, Id = i.Ip, Data = Ip.Broadcast, Metric = 1, If = i });
                        continue;
                    }
                    var full = i.Nbrs.Where(n => n.State == "FULL").ToList();
                    if (i.NetType == "POINT_TO_POINT")
                    {
                        foreach (var n in full) l.Links.Add(new OspfLink { Type = 1, Id = n.Rid, Data = i.Ip, Metric = i.Cost, If = i });
                        l.Links.Add(new OspfLink { Type = 3, Id = i.Net.Net, Data = i.Mask, Metric = i.Cost, If = i });
                    }
                    else
                    {
                        bool transit = i.Dr != null && (i.Dr == i ? full.Count > 0 : full.Any(n => n.Remote == i.Dr));
                        if (transit) l.Links.Add(new OspfLink { Type = 2, Id = i.Dr.Ip, Data = i.Ip, Metric = i.Cost, If = i });
                        else l.Links.Add(new OspfLink { Type = 3, Id = i.Net.Net, Data = i.Mask, Metric = i.Cost, If = i });
                    }
                    foreach (var s in i.Secondaries) l.Links.Add(new OspfLink { Type = 3, Id = Pfx.FromMask(s.Addr, s.Mask).Net, Data = s.Mask, Metric = i.Cost, If = i });
                }
                Meta(l, string.Join(";", l.Links.Select(x => $"{x.Type}{x.Id}{x.Data}{x.Metric}")) + l.B + l.E);
                router.Add(l);
                if (i_isDrOf(p, area, out var drs))
                    foreach (var dri in drs)
                    {
                        var nl = new Lsa { Type = 2, Area = dri.Area, LsId = dri.Ip, Adv = p.Rid, Origin = p, Mask = dri.Mask };
                        nl.Attached.Add(p.Rid);
                        nl.Attached.AddRange(dri.Nbrs.Where(n => n.State == "FULL").Select(n => n.Rid));
                        Meta(nl, string.Join(",", nl.Attached) + nl.Mask);
                        network.Add(nl);
                    }
            }
        }
        _allRouterLsa = router;
        _allNetLsa = network;
    }

    static bool i_isDrOf(OspfProc p, uint area, out List<OspfIf> drs)
    {
        drs = p.Ifs.Where(i => i.Area.V == area && i.NetType is "BROADCAST" or "NON_BROADCAST" && i.Dr == i && i.Nbrs.Any(n => n.State == "FULL")).ToList();
        return drs.Count > 0;
    }

    static bool IsStubLike(OspfProc p, uint area)
    {
        var a = p.Cfg.Areas.GetValueOrDefault(area);
        return a != null && (a.Stub || a.Nssa);
    }

    List<Lsa> _allRouterLsa = new(), _allNetLsa = new();

    // ----------------------- SPF -----------------------
    sealed class SpfResult
    {
        public Dictionary<string, int> Dist = new();
        public Dictionary<string, List<(Iface Out, Ip Nh)>> Nh = new();
    }

    /// <summary>フラッディングが届く範囲(FULL の隣接でつながったルーター)ごとの LSA。</summary>
    List<OspfProc> Domain(OspfProc root, uint area, List<OspfProc> procs)
    {
        var res = new List<OspfProc> { root };
        var q = new Queue<OspfProc>(); q.Enqueue(root);
        while (q.Count > 0)
        {
            var x = q.Dequeue();
            foreach (var i in x.Ifs.Where(i => i.Area.V == area))
                foreach (var n in i.Nbrs.Where(n => n.State == "FULL"))
                {
                    var y = n.Remote.Proc;
                    if (res.Contains(y)) continue;
                    res.Add(y); q.Enqueue(y);
                }
        }
        return res;
    }

    SpfResult Spf(OspfProc root, uint area, List<OspfProc> domain)
    {
        var rl = _allRouterLsa.Where(l => l.Area.V == area && domain.Contains(l.Origin)).ToDictionary(l => l.Origin, l => l);
        var nl = _allNetLsa.Where(l => l.Area.V == area && domain.Contains(l.Origin)).ToList();
        var r = new SpfResult();
        string RKey(OspfProc p) => "R:" + p.Rid + ":" + p.Dev.Name;
        string NKey(Lsa n) => "N:" + n.LsId;
        var byRid = domain.GroupBy(p => p.Rid).ToDictionary(g => g.Key, g => g.First());
        var dist = r.Dist; var nh = r.Nh;
        var done = new HashSet<string>();
        var pq = new List<(int D, string K, object V)>();
        void Push(string k, object v, int d, List<(Iface, Ip)> hops)
        {
            if (dist.TryGetValue(k, out var cur))
            {
                if (d > cur || done.Contains(k)) return;
                if (d == cur) { foreach (var h in hops) if (!nh[k].Contains(h)) nh[k].Add(h); return; }
            }
            dist[k] = d; nh[k] = new List<(Iface, Ip)>(hops);
            pq.Add((d, k, v));
        }
        _spfCache[(root, area)] = (rl, nl, byRid);
        if (!rl.ContainsKey(root)) return r;
        Push(RKey(root), root, 0, new());
        while (pq.Count > 0)
        {
            var best = pq.OrderBy(x => x.D).ThenBy(x => x.K.StartsWith("N:") ? 0 : 1).First();
            pq.RemoveAll(x => x.K == best.K);
            if (!done.Add(best.K)) continue;
            int d0 = dist[best.K];
            var hops0 = nh[best.K];
            if (best.V is OspfProc rp)
            {
                if (!rl.TryGetValue(rp, out var lsa)) continue;
                foreach (var link in lsa.Links)
                {
                    if (link.Type == 1)
                    {
                        if (!byRid.TryGetValue(link.Id, out var nb) || !rl.TryGetValue(nb, out var nbl)) continue;
                        // 双方向の確認(相手からもこちらへの p2p リンクがある)
                        var back = nbl.Links.FirstOrDefault(x => x.Type == 1 && x.Id == rp.Rid && SegOf(x.If.If) == SegOf(link.If.If));
                        if (back == null) continue;
                        var hops = rp == root ? new List<(Iface, Ip)> { (link.If.If, back.If.Ip) } : hops0;
                        Push(RKey(nb), nb, d0 + link.Metric, hops);
                    }
                    else if (link.Type == 2)
                    {
                        var net = nl.FirstOrDefault(n => n.LsId == link.Id && n.Attached.Contains(rp.Rid));
                        if (net == null) continue;
                        var hops = rp == root ? new List<(Iface, Ip)> { (link.If.If, Ip.Zero) } : hops0;
                        Push(NKey(net), net, d0 + link.Metric, hops);
                    }
                }
            }
            else if (best.V is Lsa net)
            {
                foreach (var rid in net.Attached)
                {
                    if (!byRid.TryGetValue(rid, out var x) || !rl.TryGetValue(x, out var xl)) continue;
                    var back = xl.Links.FirstOrDefault(l => l.Type == 2 && l.Id == net.LsId);
                    if (back == null) continue;
                    // ルートから直接つながるネットワークなら、次ホップはそのルーターのアドレス
                    var hops = hops0.Select(h => h.Item2.IsZero ? (h.Item1, back.Data) : h).ToList();
                    Push(RKey(x), x, d0, hops);
                }
            }
        }
        return r;
    }

    readonly Dictionary<(OspfProc, uint), (Dictionary<OspfProc, Lsa> Rl, List<Lsa> Nl, Dictionary<Ip, OspfProc> ByRid)> _spfCache = new();

    sealed class OspfCand
    {
        public Pfx P;
        public int Cost;
        public long Cost2;
        public string Code;
        public List<(Iface Out, Ip Nh)> Hops;
    }

    void IntraAndInter(List<OspfProc> procs)
    {
        _spfCache.Clear();
        var intra = new Dictionary<(OspfProc, uint), Dictionary<Pfx, OspfCand>>();
        var spfs = new Dictionary<(OspfProc, uint), (SpfResult Spf, List<OspfProc> Domain)>();
        foreach (var p in procs)
        {
            p.SpfRuns = p.Dev.St.OspfSpfRuns;
            foreach (var area in p.Areas)
            {
                var dom = Domain(p, area, procs);
                var spf = Spf(p, area, dom);
                spfs[(p, area)] = (spf, dom);
                var routes = new Dictionary<Pfx, OspfCand>();
                var (rl, nl, byRid) = _spfCache[(p, area)];
                foreach (var (k, dist) in spf.Dist)
                {
                    if (k.StartsWith("R:"))
                    {
                        var x = dom.First(q => "R:" + q.Rid + ":" + q.Dev.Name == k);
                        if (x == p || !rl.TryGetValue(x, out var xl)) continue;
                        foreach (var link in xl.Links.Where(l => l.Type == 3))
                            AddCand(routes, Pfx.FromMask(link.Id, link.Data), dist + link.Metric, spf.Nh[k], "O");
                    }
                    else
                    {
                        var net = nl.First(n => "N:" + n.LsId == k);
                        AddCand(routes, Pfx.FromMask(net.LsId, net.Mask), dist, spf.Nh[k], "O");
                    }
                }
                // 自分に直結しているプレフィックスは除く
                foreach (var own in p.Ifs.Where(i => i.Area.V == area)) routes.Remove(own.Net);
                intra[(p, area)] = routes;
            }
        }
        // ABR の type 3(エリア内の経路を他のエリアへ)
        var summaries = new List<Lsa>();
        var t4 = new List<Lsa>();
        foreach (var p in procs.Where(p => p.Abr))
        {
            foreach (var src in p.Areas)
                foreach (var dst in p.Areas.Where(a => a != src))
                {
                    var dstCfg = p.Cfg.Areas.GetValueOrDefault(dst);
                    if (dstCfg != null && (dstCfg.Stub || dstCfg.Nssa) && dstCfg.NoSummary) continue;
                    SummarizeInto(p, src, dst, intra[(p, src)].Values.Where(c => c.Code == "O"), summaries, "O");
                }
            // スタブ・エリアへの既定経路
            foreach (var a in p.Areas)
            {
                var ac = p.Cfg.Areas.GetValueOrDefault(a);
                if (ac != null && (ac.Stub || ac.Nssa && ac.NoSummary))
                {
                    var l = new Lsa { Type = 3, Area = ac.Id, LsId = Ip.Zero, Adv = p.Rid, Origin = p, Mask = Ip.Zero, Metric = ac.DefaultCost ?? 1 };
                    Meta(l, "def" + l.Metric);
                    summaries.Add(l);
                }
            }
        }
        // エリア間経路(1 回目: 各エリアの ABR が出した type 3 から)
        var inter = new Dictionary<(OspfProc, uint), Dictionary<Pfx, OspfCand>>();
        void ComputeInter()
        {
            inter.Clear();
            foreach (var p in procs)
                foreach (var area in p.Areas)
                {
                    if (p.Abr && area != 0) { inter[(p, area)] = new(); continue; }   // ABR はバックボーンの type 3 だけ見る
                    var (spf, dom) = spfs[(p, area)];
                    var res = new Dictionary<Pfx, OspfCand>();
                    foreach (var s in summaries.Where(s => s.Area.V == area && dom.Contains(s.Origin) && s.Origin != p))
                    {
                        var k = "R:" + s.Origin.Rid + ":" + s.Origin.Dev.Name;
                        if (!spf.Dist.TryGetValue(k, out var dd)) continue;
                        AddCand(res, Pfx.FromMask(s.LsId, s.Mask), dd + s.Metric, spf.Nh[k], "O IA");
                    }
                    inter[(p, area)] = res;
                }
        }
        ComputeInter();
        // 2 回目: ABR がバックボーンで得たエリア間経路を、非バックボーンへ流す
        foreach (var p in procs.Where(p => p.Abr))
            foreach (var dst in p.Areas.Where(a => a != 0))
            {
                var dstCfg = p.Cfg.Areas.GetValueOrDefault(dst);
                if (dstCfg != null && (dstCfg.Stub || dstCfg.Nssa) && dstCfg.NoSummary) continue;
                SummarizeInto(p, 0, dst, inter[(p, 0u)].Values, summaries, "O IA");
            }
        ComputeInter();
        _summaryLsa = summaries;

        // ルーターごとに経路を確定(エリア内 > エリア間)
        foreach (var p in procs)
        {
            var best = new Dictionary<Pfx, OspfCand>();
            foreach (var area in p.Areas)
                foreach (var c in intra[(p, area)].Values) Merge(best, c);
            foreach (var area in p.Areas)
                foreach (var c in inter[(p, area)].Values)
                    if (!best.TryGetValue(c.P, out var b) || b.Code == "O IA") Merge(best, c);
            // area range の Null0 経路(ABR)
            foreach (var a in p.Areas)
            {
                var ac = p.Cfg.Areas.GetValueOrDefault(a);
                if (ac == null || !p.Abr) continue;
                foreach (var rg in ac.Ranges.Where(r => !r.NotAdvertise))
                    if (intra[(p, a)].Values.Any(c => rg.P.Contains(c.P) && c.P != rg.P) || p.Ifs.Any(i => i.Area.V == a && rg.P.Contains(i.Net) && i.Net != rg.P))
                        p.Routes.Add(new Route { P = rg.P, Code = "O", Ad = p.Cfg.Distance ?? 110, Metric = 0, Summary = true, Nhs = { new NextHop { Out = p.Dev.Find("Null0") ?? p.Dev.Ifaces.First(), Null0 = true } }, Since = Now });
            }
            p.Dev.Op.Ospf[p.Pid] = p;
            foreach (var c in best.Values) p.Routes.Add(ToRoute(p, c));
            _intraInter[p] = best;
        }
        foreach (var p in procs)
        {
            foreach (var area in p.Areas)
            {
                var list = new List<Lsa>();
                var dom = spfs[(p, area)].Domain;
                list.AddRange(_allRouterLsa.Where(l => l.Area.V == area && dom.Contains(l.Origin)));
                list.AddRange(_allNetLsa.Where(l => l.Area.V == area && dom.Contains(l.Origin)));
                list.AddRange(summaries.Where(l => l.Area.V == area && dom.Contains(l.Origin)));
                p.Lsdb[area] = list;
            }
            var sig = string.Join(";", p.Routes.Select(r => r.P + r.Code + r.Metric));
            var sk = "spfsig:" + p.Pid;
            if (!p.Dev.St.Counters.ContainsKey(sk) || p.Dev.St.OspfLsaSig.GetValueOrDefault(sk) != sig)
            {
                p.Dev.St.OspfLsaSig[sk] = sig;
                p.Dev.St.OspfSpfRuns++;
                p.Dev.St.Counters[sk] = 1;
                p.Dev.St.OspfLastSpf = Now;
            }
            p.SpfRuns = p.Dev.St.OspfSpfRuns + 20;
            p.LastSpf = p.Dev.St.OspfLastSpf == default ? Now.AddMinutes(-30) : p.Dev.St.OspfLastSpf;
        }
        _spfResults = spfs;
    }

    readonly Dictionary<OspfProc, Dictionary<Pfx, OspfCand>> _intraInter = new();
    List<Lsa> _summaryLsa = new();
    Dictionary<(OspfProc, uint), (SpfResult Spf, List<OspfProc> Domain)> _spfResults = new();

    static void AddCand(Dictionary<Pfx, OspfCand> d, Pfx p, int cost, List<(Iface, Ip)> hops, string code)
    {
        if (d.TryGetValue(p, out var c))
        {
            if (cost > c.Cost) return;
            if (cost == c.Cost) { foreach (var h in hops) if (!c.Hops.Contains(h)) c.Hops.Add(h); return; }
        }
        d[p] = new OspfCand { P = p, Cost = cost, Code = code, Hops = new List<(Iface, Ip)>(hops) };
    }

    static void Merge(Dictionary<Pfx, OspfCand> best, OspfCand c)
    {
        if (!best.TryGetValue(c.P, out var b) || Rank(c.Code) < Rank(b.Code) || Rank(c.Code) == Rank(b.Code) && c.Cost < b.Cost) { best[c.P] = new OspfCand { P = c.P, Cost = c.Cost, Code = c.Code, Hops = new(c.Hops), Cost2 = c.Cost2 }; return; }
        if (Rank(c.Code) == Rank(b.Code) && c.Cost == b.Cost) foreach (var h in c.Hops) if (!b.Hops.Contains(h)) b.Hops.Add(h);
    }

    static int Rank(string code) => code switch { "O" => 0, "O IA" => 1, "O E1" => 2, "O N1" => 2, "O E2" => 3, "O N2" => 3, _ => 9 };

    Route ToRoute(OspfProc p, OspfCand c)
    {
        var r = new Route { P = c.P, Code = c.Code, Ad = p.Cfg.Distance ?? 110, Metric = c.Cost, Src = p, Since = SinceFor(p.Dev, "O" + c.P) };
        foreach (var (o, nh) in c.Hops.Take(p.Cfg.MaxPaths)) r.Nhs.Add(new NextHop { Ip = nh, Out = o });
        if (c.P.IsDefault) r.Code = c.Code switch { "O E2" => "O*E2", "O E1" => "O*E1", "O IA" => "O*IA", "O N2" => "O*N2", "O N1" => "O*N1", _ => c.Code };
        return r;
    }

    /// <summary>ABR が src エリアの経路を dst エリアへ type 3 として出す(area range による集約つき)。</summary>
    void SummarizeInto(OspfProc p, uint src, uint dst, IEnumerable<OspfCand> routes, List<Lsa> outList, string kind)
    {
        var srcCfg = p.Cfg.Areas.GetValueOrDefault(src);
        var ranges = srcCfg?.Ranges ?? new List<OspfRange>();
        var agg = new Dictionary<Pfx, int>();
        var dstId = p.Ifs.First(i => i.Area.V == dst).Area;
        void Emit(Pfx pf, int metric)
        {
            if (outList.Any(l => l.Area.V == dst && l.Origin == p && l.LsId == pf.Net && l.Mask == pf.Mask)) return;
            var l = new Lsa { Type = 3, Area = dstId, LsId = pf.Net, Adv = p.Rid, Origin = p, Mask = pf.Mask, Metric = metric };
            Meta(l, $"{pf}{metric}");
            outList.Add(l);
        }
        // 自分が直結しているエリア src のネットワークも含める
        var all = routes.Select(c => (c.P, c.Cost)).ToList();
        if (kind == "O") foreach (var i in p.Ifs.Where(i => i.Area.V == src)) all.Add((i.NetType == "LOOPBACK" ? new Pfx(i.Ip, 32) : i.Net, i.NetType == "LOOPBACK" ? 1 : i.Cost));
        foreach (var (pf, cost) in all)
        {
            if (pf.IsDefault) continue;
            var rg = kind == "O" ? ranges.FirstOrDefault(r => r.P.Contains(pf)) : null;
            if (rg != null)
            {
                if (rg.NotAdvertise) continue;
                // RFC 1583 互換(IOS の既定)では、集約経路のコストは構成要素の最小値
                agg[rg.P] = agg.TryGetValue(rg.P, out var cur) ? Math.Min(cur, cost) : cost;
                if (rg.Cost != null) agg[rg.P] = rg.Cost.Value;
                continue;
            }
            Emit(pf, cost);
        }
        foreach (var (pf, m) in agg) Emit(pf, m);
    }

    // ----------------------- 外部経路(type 5 / 7)-----------------------
    void External(List<OspfProc> procs)
    {
        var ext = new List<Lsa>();
        foreach (var p in procs.Where(p => p.Asbr))
        {
            var d = p.Dev;
            var rib = d.Op.RibOf("");
            var items = new List<(Pfx P, long Metric, int Type, int Tag)>();
            foreach (var rd in p.Cfg.Redistribute)
            {
                IEnumerable<Route> src = rd.Proto switch
                {
                    "connected" => rib.Where(r => r.Code == "C" && !p.Ifs.Any(i => i.If == r.Nhs.FirstOrDefault()?.Out)),
                    "static" => rib.Where(r => r.Code.StartsWith("S")),
                    "bgp" => rib.Where(r => r.Code == "B" && (d.Cfg.Bgp?.RedistributeInternal == true || r.Ad == (d.Cfg.Bgp?.DistExt ?? 20))),
                    "ospf" => rib.Where(r => r.Code.StartsWith("O") && r.Src is OspfProc op && op.Pid == rd.ProcId),
                    _ => Enumerable.Empty<Route>()
                };
                foreach (var r in src.Where(r => !r.P.IsDefault))
                {
                    long metric = rd.Metric ?? (rd.Proto == "bgp" ? 1 : 20);
                    int type = rd.MetricType ?? 2;
                    int tag = rd.Tag ?? 0;
                    if (rd.RouteMap != null)
                    {
                        var res = ApplyRouteMap(d, rd.RouteMap, r.P, r);
                        if (res == null) continue;
                        if (res.SetMetric != null) metric = res.SetMetric.Value;
                        if (res.SetMetricType == "type-1") type = 1; else if (res.SetMetricType == "type-2") type = 2;
                        if (res.SetTag != null) tag = res.SetTag.Value;
                    }
                    if (!items.Any(x => x.P == r.P)) items.Add((r.P, metric, type, tag));
                }
            }
            if (p.Cfg.DefaultInfo)
            {
                bool hasDefault = rib.Any(r => r.P.IsDefault && !(r.Src is OspfProc op && op == p) && !r.Code.StartsWith("O"));
                if (p.Cfg.DefaultInfoAlways || hasDefault)
                    items.Add((Pfx.Default, p.Cfg.DefaultInfoMetric ?? 1, p.Cfg.DefaultInfoMetricType ?? 2, 0));
            }
            p.Asbr = items.Count > 0 || p.Cfg.Redistribute.Count > 0;
            // 通常エリアへは type 5、NSSA へは type 7
            bool anyNormal = p.Areas.Any(a => !IsStubLike(p, a));
            foreach (var (pf, metric, type, tag) in items)
            {
                if (anyNormal)
                {
                    var l = new Lsa { Type = 5, LsId = pf.Net, Adv = p.Rid, Origin = p, Mask = pf.Mask, Metric = (int)metric, EType = type, Tag = tag };
                    Meta(l, $"{pf}{metric}{type}{tag}");
                    ext.Add(l);
                }
                foreach (var a in p.Areas.Where(a => p.Cfg.Areas.GetValueOrDefault(a)?.Nssa == true))
                {
                    if (pf.IsDefault) continue;
                    var l = new Lsa { Type = 7, Area = p.Cfg.Areas[a].Id, LsId = pf.Net, Adv = p.Rid, Origin = p, Mask = pf.Mask, Metric = (int)metric, EType = type, Tag = tag, Fwd = p.Ifs.First(i => i.Area.V == a).Ip };
                    Meta(l, $"{pf}{metric}{type}{tag}");
                    ext.Add(l);
                }
            }
        }
        // NSSA の ABR が type 7 を type 5 に変換する
        foreach (var t7 in ext.Where(l => l.Type == 7).ToList())
        {
            var abr = procs.Where(p => p.Abr && p.Areas.Contains(t7.Area.V) && Domain(p, t7.Area.V, procs).Contains(t7.Origin)).OrderByDescending(p => p.Rid.V).FirstOrDefault();
            if (abr == null || abr == t7.Origin) continue;
            var l = new Lsa { Type = 5, LsId = t7.LsId, Adv = abr.Rid, Origin = abr, Mask = t7.Mask, Metric = t7.Metric, EType = t7.EType, Tag = t7.Tag, Fwd = t7.Fwd };
            Meta(l, $"x{t7.LsId}{t7.Metric}");
            ext.Add(l);
            abr.Asbr = true;
        }
        _extLsa = ext;
        // ASBR の type 4(ABR が、他エリアの ASBR への到達性を出す)と外部経路の計算
        foreach (var p in procs)
        {
            p.Ext = ext.Where(l => l.Type == 5).ToList();
            var best = _intraInter.GetValueOrDefault(p) ?? new();
            var candidates = new Dictionary<Pfx, OspfCand>();
            foreach (var l in ext)
            {
                if (l.Origin == p) continue;
                bool inNssa = l.Type == 7;
                // type 5 はスタブ系エリアだけに属するルーターには届かない
                if (!inNssa && p.Areas.All(a => IsStubLike(p, a))) continue;
                if (inNssa && !p.Areas.Contains(l.Area.V)) continue;
                var cost = CostToAsbr(p, l.Origin, procs, inNssa ? l.Area.V : null);
                if (cost == null) continue;
                var (dist, hops) = cost.Value;
                var pf = Pfx.FromMask(l.LsId, l.Mask);
                string code = inNssa ? (l.EType == 1 ? "O N1" : "O N2") : (l.EType == 1 ? "O E1" : "O E2");
                int metric = l.EType == 1 ? l.Metric + dist : l.Metric;
                var c = new OspfCand { P = pf, Cost = metric, Cost2 = dist, Code = code, Hops = hops };
                if (!candidates.TryGetValue(pf, out var cur) || Rank(code) < Rank(cur.Code) || Rank(code) == Rank(cur.Code) && (metric < cur.Cost || metric == cur.Cost && dist < cur.Cost2))
                    candidates[pf] = c;
                else if (Rank(code) == Rank(cur.Code) && metric == cur.Cost && dist == cur.Cost2)
                    foreach (var h in hops) if (!cur.Hops.Contains(h)) cur.Hops.Add(h);
            }
            foreach (var c in candidates.Values)
            {
                if (best.ContainsKey(c.P)) continue;   // エリア内・エリア間が優先
                if (p.Ifs.Any(i => i.Net == c.P)) continue;
                p.Routes.Add(ToRoute(p, c));
            }
        }
    }

    List<Lsa> _extLsa = new();

    /// <summary>ASBR までのコストと次ホップ(同じエリア内なら SPF、別エリアなら ABR 経由)。</summary>
    (int, List<(Iface, Ip)>)? CostToAsbr(OspfProc p, OspfProc asbr, List<OspfProc> procs, uint? onlyArea)
    {
        (int, List<(Iface, Ip)>)? best = null;
        foreach (var area in p.Areas)
        {
            if (onlyArea != null && area != onlyArea) continue;
            if (!_spfResults.TryGetValue((p, area), out var sr)) continue;
            var k = "R:" + asbr.Rid + ":" + asbr.Dev.Name;
            if (sr.Spf.Dist.TryGetValue(k, out var d))
            {
                if (best == null || d < best.Value.Item1) best = (d, sr.Spf.Nh[k]);
            }
        }
        if (best != null || onlyArea != null) return best;
        // 別エリアの ASBR: 同じエリアの ABR まで + ABR から ASBR まで
        foreach (var area in p.Areas)
        {
            if (!_spfResults.TryGetValue((p, area), out var sr)) continue;
            foreach (var abr in sr.Domain.Where(x => x.Abr && x != p))
            {
                var k = "R:" + abr.Rid + ":" + abr.Dev.Name;
                if (!sr.Spf.Dist.TryGetValue(k, out var d1)) continue;
                int? d2 = null;
                foreach (var a2 in abr.Areas.Where(a => a != area))
                    if (_spfResults.TryGetValue((abr, a2), out var s2) && s2.Spf.Dist.TryGetValue("R:" + asbr.Rid + ":" + asbr.Dev.Name, out var dd)) d2 = d2 == null ? dd : Math.Min(d2.Value, dd);
                if (d2 == null && abr.Areas.Contains(0) && area != 0)
                {
                    // バックボーンの向こうの別エリア
                    foreach (var abr2 in procs.Where(x => x.Abr && x != abr))
                    {
                        if (!_spfResults.TryGetValue((abr, 0u), out var s0) || !s0.Spf.Dist.TryGetValue("R:" + abr2.Rid + ":" + abr2.Dev.Name, out var da)) continue;
                        foreach (var a3 in abr2.Areas.Where(a => a != 0))
                            if (_spfResults.TryGetValue((abr2, a3), out var s3) && s3.Spf.Dist.TryGetValue("R:" + asbr.Rid + ":" + asbr.Dev.Name, out var db)) d2 = d2 == null ? da + db : Math.Min(d2.Value, da + db);
                    }
                }
                if (d2 == null) continue;
                var total = d1 + d2.Value;
                if (best == null || total < best.Value.Item1) best = (total, sr.Spf.Nh[k]);
            }
        }
        return best;
    }

    // ======================= 表示用の問い合わせ =======================
    public IEnumerable<Lsa> SummaryLsas(OspfProc p, uint area) => _summaryLsa.Where(l => l.Area.V == area && p.Lsdb.TryGetValue(area, out var db) && db.Contains(l));
    public IEnumerable<Lsa> ExternalLsas(OspfProc p) => _extLsa.Where(l => l.Type == 5 && !p.Areas.All(a => IsStubLike(p, a)));
    public IEnumerable<Lsa> NssaLsas(OspfProc p, uint area) => _extLsa.Where(l => l.Type == 7 && l.Area.V == area && p.Areas.Contains(area));
}
