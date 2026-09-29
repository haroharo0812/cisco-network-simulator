namespace CiscoSim.Engine;

/// <summary>スパニングツリー(PVST+ / Rapid PVST+)。VLAN ごとにルート・ブリッジとポートの役割を計算する。</summary>
public sealed partial class Network
{
    public static bool StpRuns(Device d) => d.IsSwitch && d.PoweredOn && (d.Os == Os.IosXe || d.Os == Os.NxOs);

    static bool StpOnVlan(Device d, int v) => StpRuns(d) && !d.Cfg.StpDisabledVlans.Contains(v);

    public static int BridgePriority(Device d, int v) => (d.Cfg.StpPriority.TryGetValue(v, out var p) ? p : 32768) + v;

    static ulong Bid(Device d, int v) => ((ulong)BridgePriority(d, v) << 48) | d.BaseMac.V;

    /// <summary>ポートのコスト(long / short 方式)。</summary>
    public static int PortCost(Iface p, int v)
    {
        if (p.Cfg.StpVlanCost.TryGetValue(v, out var vc)) return vc;
        if (p.Cfg.StpCost is int c) return c;
        long mbps = p.Kind == IfKind.PortChannel ? p.Op.Members.Where(m => m.Op.Bundled).Sum(m => (long)m.SpeedMbps) : p.SpeedMbps;
        if (mbps <= 0) mbps = 1000;
        bool longM = p.Dev.Os == Os.NxOs ? false : p.Dev.Cfg.StpPathcostLong;
        if (longM) return (int)Math.Max(1, 20_000_000_000_000L / (mbps * 1_000_000L));
        return mbps switch
        {
            <= 10 => 100,
            <= 100 => 19,
            <= 1000 => 4,
            <= 2000 => 3,
            <= 10000 => 2,
            _ => 1
        };
    }

    /// <summary>STP のポート番号(Prio.Nbr の Nbr)。</summary>
    public static int PortNumber(Iface p)
    {
        if (p.Kind == IfKind.PortChannel)
            return p.Dev.Os == Os.NxOs ? 4095 + int.Parse(p.Num) : 2080 + int.Parse(p.Num);
        if (p.Dev.Os == Os.NxOs && p.Num.StartsWith("1/")) return int.Parse(p.Num[2..]);
        if (p.Dev.P.Pid == "C9300-48P" && p.Type == IfTypes.IosTe) return 52 + int.Parse(p.Num.Split('/').Last());
        return p.PortIndex;
    }

    static bool IsEdgeCfg(Iface p)
    {
        var pf = p.Cfg.Portfast;
        if (pf == "disable") return false;
        if (p.Dev.Os == Os.NxOs) return p.Cfg.NxPortType == "edge" || p.Cfg.NxPortType == "edge trunk";
        if (pf is "" or "edge" or "trunk") return pf == "trunk" || !p.Op.Trunk;
        return p.Dev.Cfg.StpPortfastDefault && !p.Op.Trunk;
    }

    static bool BpduGuardOn(Iface p)
    {
        if (p.Cfg.BpduGuard == "enable") return true;
        if (p.Cfg.BpduGuard == "disable") return false;
        return p.Dev.Cfg.StpBpduguardDefault && IsEdgeCfg(p);
    }

    static bool BpduFilterOn(Iface p)
    {
        if (p.Cfg.BpduFilter == "enable") return true;
        if (p.Cfg.BpduFilter == "disable") return false;
        return p.Dev.Cfg.StpBpdufilterDefault && IsEdgeCfg(p);
    }

    sealed class StpLink
    {
        public Iface A, B;          // それぞれの機器の論理ポート
        public int V;
    }

    /// <summary>全 VLAN の STP を計算する。err-disable が発生したら true。</summary>
    bool Stp()
    {
        bool err = false;
        var sws = Devices.Where(StpRuns).ToList();
        // BPDU ガード: PortFast(エッジ)のポートで、STP を動かしている相手のスイッチ・ポートから BPDU が届く(VLAN は問わない)
        foreach (var d in sws)
            foreach (var p in L2Ports(d).Where(p => p.Op.PhyUp && p.ErrDisabled == null && IsEdgeCfg(p) && BpduGuardOn(p) && !BpduFilterOn(p)).ToList())
            {
                var peerSw = Attachments(p).Select(a => a.Peer).FirstOrDefault(x => x.IsSwitchport && StpRuns(x.Dev) && !BpduFilterOn(x) && x.Dev.Cfg.Vlans.Keys.Any(v => VlanActive(x.Dev, v) && StpOnVlan(x.Dev, v)));
                if (peerSw == null) continue;
                var phys = p.Kind == IfKind.PortChannel ? p.Op.Members : new List<Iface> { p };
                foreach (var m in phys) { m.ErrDisabled = "bpduguard"; m.ErrDisabledAt = Now; }
                if (p.Kind == IfKind.PortChannel) { p.ErrDisabled = "bpduguard"; p.ErrDisabledAt = Now; }
                Syslog(d, "SPANTREE-2-BLOCK_BPDUGUARD", $"Received BPDU on port {p.Name} with BPDU Guard enabled. Disabling port.",
                    $"{d.Hostname} {p.Short}: PortFast のポートで BPDU を受信しました({peerSw.Dev.Hostname} がつながれた)。BPDU ガードによりポートを停止します", "ERROR");
                Syslog(d, "PM-4-ERR_DISABLE", $"bpduguard error detected on {p.Short}, putting {p.Short} in err-disable state");
                err = true;
            }
        if (err) return true;
        var allVlans = sws.SelectMany(d => d.Cfg.Vlans.Keys.Where(v => VlanActive(d, v))).Distinct().OrderBy(v => v).ToList();
        foreach (var v in allVlans)
        {
            var parts = sws.Where(d => StpOnVlan(d, v) && VlanActive(d, v)).ToList();
            // BPDU をやり取りするリンク
            var links = new List<StpLink>();
            var portsOf = new Dictionary<Device, List<Iface>>();
            foreach (var d in parts)
            {
                var ports = L2Ports(d).Where(p => p.Op.PhyUp && CarriedVlans(p).Contains(v)).ToList();
                portsOf[d] = ports;
            }
            // PVID 不一致(ネイティブ VLAN の食い違い)とリンクの抽出
            var inconsistent = new Dictionary<Iface, string>();
            var bpduFrom = new Dictionary<Iface, Iface>();   // ポート → BPDU を送ってくる相手のポート
            foreach (var d in parts)
                foreach (var p in portsOf[d])
                {
                    if (BpduFilterOn(p)) continue;
                    foreach (var (_, peer) in Attachments(p))
                    {
                        if (!StpRuns(peer.Dev) || !peer.IsSwitchport || BpduFilterOn(peer)) continue;
                        if (!StpOnVlan(peer.Dev, v))
                        {
                            // 相手で STP 無効 → BPDU はデータとして通り抜ける(ここでは届かない扱い)
                            continue;
                        }
                        // この VLAN のフレームが相手で同じ VLAN として受け取られるか
                        int? tag = p.Op.Trunk ? (v == p.Op.OperVlan ? null : v) : (v == p.Op.OperVlan ? null : v);
                        int pv = tag == null ? peer.Op.OperVlan : peer.Op.Trunk ? (tag == peer.Op.OperVlan ? -1 : tag.Value) : (peer.Op.OperVoice == tag ? tag.Value : -1);
                        if (pv != v)
                        {
                            if (tag == null && pv > 0 && (p.Op.Trunk || peer.Op.Trunk || p.Op.OperVlan != peer.Op.OperVlan))
                                inconsistent[p] = "*PVID_Inc";
                            continue;
                        }
                        if (!parts.Contains(peer.Dev) || !CarriedVlans(peer).Contains(v)) continue;
                        bpduFrom[p] = peer;
                    }
                }
            // PVID 不一致は相手の native VLAN 側でも起きる
            foreach (var d in parts)
                foreach (var p in portsOf[d])
                    foreach (var (_, peer) in Attachments(p))
                    {
                        if (!peer.IsSwitchport || !StpRuns(peer.Dev) || BpduFilterOn(p) || BpduFilterOn(peer)) continue;
                        if (p.Op.OperVlan != peer.Op.OperVlan && (p.Op.Trunk || peer.Op.Trunk || !p.Op.Trunk && !peer.Op.Trunk) && (v == p.Op.OperVlan || v == peer.Op.OperVlan) && CarriedVlans(p).Contains(v))
                            inconsistent[p] = "*PVID_Inc";
                    }

            // BPDU ガード: エッジ(PortFast)ポートで BPDU を受信
            foreach (var (p, peer) in bpduFrom.ToList())
            {
                if (IsEdgeCfg(p) && BpduGuardOn(p) && p.ErrDisabled == null)
                {
                    var phys = p.Kind == IfKind.PortChannel ? p.Op.Members : new List<Iface> { p };
                    foreach (var m in phys) { m.ErrDisabled = "bpduguard"; m.ErrDisabledAt = Now; }
                    if (p.Kind == IfKind.PortChannel) { p.ErrDisabled = "bpduguard"; p.ErrDisabledAt = Now; }
                    var d = p.Dev;
                    Syslog(d, "SPANTREE-2-BLOCK_BPDUGUARD", $"Received BPDU on port {p.Name} with BPDU Guard enabled. Disabling port.",
                        $"{d.Hostname} {p.Short}: PortFast のポートで BPDU を受信しました(スイッチがつながれた)。BPDU ガードによりポートを停止します", "ERROR");
                    Syslog(d, "PM-4-ERR_DISABLE", $"bpduguard error detected on {p.Short}, putting {p.Short} in err-disable state");
                    err = true;
                }
            }
            if (err) return true;

            // ルート・ガードのポートでは優位な BPDU を受け付けない(2 段階で計算)
            var rgBlocked = new HashSet<Iface>();
            Dictionary<Device, (ulong RootBid, int Cost, Iface RootPort, ulong SenderBid, int SenderPort)> best = null;
            for (int phase = 0; phase < 2; phase++)
            {
                var edges = bpduFrom.Where(kv => !inconsistent.ContainsKey(kv.Key) && !inconsistent.ContainsKey(kv.Value) && !rgBlocked.Contains(kv.Key) && !rgBlocked.Contains(kv.Value)).ToList();
                if (phase == 0) edges = edges.Where(kv => kv.Key.Cfg.StpGuard != "root" && kv.Value.Cfg.StpGuard != "root").ToList();
                best = ComputeStp(parts, v, edges.Select(kv => (kv.Key, kv.Value)).ToList());
                if (phase == 1) break;
                // ルート・ガード: 相手が今のルートより優位なルートを持っていたら ROOT_Inc
                foreach (var (p, peer) in bpduFrom.Where(kv => kv.Key.Cfg.StpGuard == "root" || kv.Value.Cfg.StpGuard == "root"))
                {
                    var guardSide = p.Cfg.StpGuard == "root" ? p : peer;
                    var other = guardSide == p ? peer : p;
                    if (best[other.Dev].RootBid < best[guardSide.Dev].RootBid)
                    {
                        rgBlocked.Add(guardSide);
                        inconsistent[guardSide] = "*ROOT_Inc";
                        if (guardSide.Dev.St.Logged.Add($"rg:{guardSide.Name}:{v}"))
                            Syslog(guardSide.Dev, "SPANTREE-2-ROOTGUARD_BLOCK", $"Root guard blocking port {guardSide.Name} on VLAN{v:D4}.",
                                $"{guardSide.Dev.Hostname} {guardSide.Short}: ルート・ガードが優位な BPDU を受信したので VLAN {v} でポートをブロックしました", "STP");
                    }
                }
            }
            foreach (var d in parts)
                foreach (var p in L2Ports(d)) if (p.Cfg.StpGuard == "root" && !rgBlocked.Contains(p)) d.St.Logged.Remove($"rg:{p.Name}:{v}");

            // ポートの役割
            foreach (var d in parts)
            {
                var (rootBid, cost, rootPort, _, _) = best[d];
                var br = new StpBridge { Vlan = v, Bid = Bid(d, v), RootBid = rootBid, RootCost = cost, RootPort = rootPort, Priority = BridgePriority(d, v), Mac = d.BaseMac };
                d.Op.Stp[v] = br;
                foreach (var p in portsOf[d])
                {
                    var sp = new StpPort { Cost = PortCost(p, v), Priority = p.Cfg.StpPortPriority ?? 128, Number = PortNumber(p) };
                    sp.Type = p.Kind == IfKind.PortChannel || p.Op.Duplex == "full" ? "P2p" : "Shr";
                    if (inconsistent.TryGetValue(p, out var inc))
                    {
                        sp.Role = inc == "*ROOT_Inc" ? "Desg" : "Desg"; sp.State = "BKN"; sp.Inconsistent = inc;
                        sp.Type += " " + inc;
                    }
                    else if (p == rootPort) { sp.Role = "Root"; sp.State = "FWD"; }
                    else if (bpduFrom.TryGetValue(p, out var peer) && StpOnVlan(peer.Dev, v))
                    {
                        // 同じリンクの両端のどちらが代表(designated)か
                        var mine = (best[d].RootBid, best[d].Cost, Bid(d, v), (sp.Priority << 12) | sp.Number);
                        var pc = best[peer.Dev];
                        var theirs = (pc.RootBid, pc.Cost, Bid(peer.Dev, v), ((peer.Cfg.StpPortPriority ?? 128) << 12) | PortNumber(peer));
                        bool iAmDesg = Compare(mine, theirs) < 0;
                        if (iAmDesg) { sp.Role = "Desg"; sp.State = "FWD"; }
                        else if (peer.Dev == d) { sp.Role = "Back"; sp.State = "BLK"; }
                        else { sp.Role = "Altn"; sp.State = "BLK"; }
                        sp.DesignatedRootBid = pc.RootBid; sp.DesignatedBridgeBid = iAmDesg ? Bid(d, v) : Bid(peer.Dev, v); sp.DesignatedCost = iAmDesg ? best[d].Cost : pc.Cost;
                    }
                    else
                    {
                        sp.Role = "Desg"; sp.State = "FWD";
                        sp.Edge = IsEdgeCfg(p) && !bpduFrom.ContainsKey(p);
                        if (sp.Edge) sp.Type += " Edge";
                    }
                    if (sp.DesignatedRootBid == 0) { sp.DesignatedRootBid = best[d].RootBid; sp.DesignatedBridgeBid = Bid(d, v); sp.DesignatedCost = best[d].Cost; }
                    // PVST と Rapid PVST の混在
                    if (bpduFrom.TryGetValue(p, out var pr) && d.Os == Os.IosXe && pr.Dev.Os == Os.IosXe && d.Cfg.StpMode == "rapid-pvst" && pr.Dev.Cfg.StpMode == "pvst")
                        sp.Type += " Peer(STP)";
                    p.Op.Stp[v] = sp;
                    if (p.Kind == IfKind.PortChannel) foreach (var m in p.Op.Members.Where(m => m.Op.Bundled)) m.Op.Stp[v] = sp;
                }
            }
        }
        return err;
    }

    static int Compare((ulong, int, ulong, int) a, (ulong, int, ulong, int) b)
    {
        int c = a.Item1.CompareTo(b.Item1); if (c != 0) return c;
        c = a.Item2.CompareTo(b.Item2); if (c != 0) return c;
        c = a.Item3.CompareTo(b.Item3); if (c != 0) return c;
        return a.Item4.CompareTo(b.Item4);
    }

    /// <summary>ルートとルート・パス・コストの計算(BPDU を交換するリンクだけで)。</summary>
    Dictionary<Device, (ulong RootBid, int Cost, Iface RootPort, ulong SenderBid, int SenderPort)> ComputeStp(List<Device> parts, int v, List<(Iface P, Iface Peer)> edges)
    {
        var res = parts.ToDictionary(d => d, d => (Bid(d, v), 0, (Iface)null, Bid(d, v), 0));
        // BPDU の到達範囲ごとにルートを選び、ベルマン・フォードで経路コストを求める
        bool changed = true;
        int guard = 0;
        while (changed && guard++ < 200)
        {
            changed = false;
            foreach (var (p, peer) in edges)
            {
                var d = p.Dev; var n = peer.Dev;
                var nb = res[n];
                var cand = (RootBid: nb.Item1, Cost: nb.Item2 + PortCost(p, v), SenderBid: Bid(n, v), SenderPort: ((peer.Cfg.StpPortPriority ?? 128) << 12) | PortNumber(peer), Own: ((p.Cfg.StpPortPriority ?? 128) << 12) | PortNumber(p));
                var cur = res[d];
                if (cand.RootBid > Bid(d, v)) continue;   // 自分の方がルートにふさわしい
                bool better;
                if (cur.Item3 == null)
                    better = cand.RootBid < cur.Item1;
                else
                {
                    var curOwn = ((cur.Item3.Cfg.StpPortPriority ?? 128) << 12) | PortNumber(cur.Item3);
                    better = (cand.RootBid, cand.Cost, cand.SenderBid, cand.SenderPort, cand.Own).CompareTo((cur.Item1, cur.Item2, cur.Item4, cur.Item5, curOwn)) < 0;
                }
                if (better)
                {
                    res[d] = (cand.RootBid, cand.Cost, p, cand.SenderBid, cand.SenderPort);
                    changed = true;
                }
            }
            // ルート・ポートの情報が古くなった(相手のルートが変わった)ものは作り直す
            foreach (var d in parts)
            {
                var cur = res[d];
                if (cur.Item3 == null) continue;
                var e = edges.FirstOrDefault(x => x.P == cur.Item3);
                if (e.P == null) { res[d] = (Bid(d, v), 0, null, Bid(d, v), 0); changed = true; continue; }
                var nb = res[e.Peer.Dev];
                if (nb.Item1 != cur.Item1 || nb.Item2 + PortCost(cur.Item3, v) != cur.Item2)
                {
                    res[d] = (Bid(d, v), 0, null, Bid(d, v), 0);
                    changed = true;
                }
            }
        }
        return res;
    }

    // ======================= root primary のための問い合わせ =======================
    public int CurrentRootPriority(Device d, int v)
    {
        if (d.Op.Stp.TryGetValue(v, out var br)) return (int)(br.RootBid >> 48) - v;
        return 32768;
    }

    public bool IsRootBridge(Device d, int v) => d.Op.Stp.TryGetValue(v, out var br) && br.IsRoot;
}
