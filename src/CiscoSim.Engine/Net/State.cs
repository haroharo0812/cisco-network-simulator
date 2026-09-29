namespace CiscoSim.Engine;

/// <summary>収束の前後の比較(ログの生成)と、背景のトラフィック(MAC・ARP の学習、ポート・セキュリティ)。</summary>
public sealed partial class Network
{
    sealed class Snap
    {
        public Dictionary<Iface, (bool Phy, bool Up, bool Admin, string Status)> Ifs = new();
        public Dictionary<string, (string State, OspfNbr N)> Ospf = new();
        public Dictionary<string, (string State, DateTime Since, BgpSession S)> Bgp = new();
        public Dictionary<string, string> Hsrp = new();
        public Dictionary<string, bool> Tracks = new();
        public Dictionary<(Device, int), ulong> Roots = new();
        public Dictionary<string, string> VpcRole = new();
    }

    Snap Snapshot()
    {
        var s = new Snap();
        foreach (var d in Devices)
        {
            foreach (var i in d.Ifaces.Where(i => i.Exists)) s.Ifs[i] = (i.Op.PhyUp, i.Op.Up, i.AdminDown, i.Op.Status);
            foreach (var n in d.Op.OspfNbrs) s.Ospf[OspfKey(n)] = (n.State, n);
            if (d.Op.Bgp != null) foreach (var b in d.Op.Bgp.Sessions) s.Bgp[$"{d.Name}|{b.Peer}"] = (b.State, b.Since, b);
            foreach (var h in d.Op.Hsrp) s.Hsrp[$"{d.Name}|{h.Iface.Name}|{h.Cfg.Group}"] = h.State;
            foreach (var t in d.Op.Tracks) s.Tracks[$"{d.Name}|{t.Key}"] = t.Value;
            foreach (var (v, br) in d.Op.Stp) s.Roots[(d, v)] = br.RootBid;
            if (d.Op.VpcRole != null) s.VpcRole[d.Name] = d.Op.VpcRole;
        }
        return s;
    }

    static string OspfKey(OspfNbr n) => $"{n.Local.Dev.Name}|{n.Local.Proc.Pid}|{n.Local.If.Name}|{n.Remote.Dev.Name}|{n.Remote.If.Name}";

    void Diff(Snap b)
    {
        if (Initial || Loading) return;
        // ----- リンク -----
        foreach (var d in Devices.Where(x => !x.IsHost))
            foreach (var i in d.Ifaces.Where(i => i.Exists && i.Kind is not (IfKind.Null or IfKind.App or IfKind.Bluetooth)))
            {
                if (!b.Ifs.TryGetValue(i, out var old)) old = (false, false, true, "notconnect");
                bool phy = i.Op.PhyUp || i.Kind is IfKind.Loopback && !i.AdminDown;
                bool up = i.Op.Up;
                if (!d.PoweredOn) continue;
                if (old.Phy != phy)
                {
                    if (d.Os == Os.NxOs)
                    {
                        var lp = i.Op.BundledIn ?? i;
                        if (phy && i.Op.BundledIn != null) Syslog(d, "ETH_PORT_CHANNEL-5-PORT_UP", $"{i.Op.BundledIn.Name}: {i.Name} is up", null, null);
                        if (phy) Syslog(d, "ETHPORT-5-IF_UP", $"Interface {i.Name} is up in {(lp.IsSwitchport ? (lp.Op.Trunk || lp.Cfg.Mode == SwMode.Trunk ? "mode trunk" : "mode access") : "Layer3")}", $"{d.Hostname} {i.Name} がアップしました", "LINK");
                        else Syslog(d, i.AdminDown ? "ETHPORT-5-IF_DOWN_ADMIN_DOWN" : "ETHPORT-5-IF_DOWN_LINK_FAILURE", i.AdminDown ? $"Interface {i.Name} is down (Administratively down)" : $"Interface {i.Name} is down (Link failure)", $"{d.Hostname} {i.Name} がダウンしました", "LINK");
                    }
                    else if (d.Os == Os.Asa)
                        Syslog(d, "ASA-4-411002", $"Line protocol on Interface {i.Name}{(i.Cfg.Nameif != null ? ", changed state to " : "")}{(phy ? "up" : "down")}".Replace(", changed state to up", ", changed state to up").Replace(", changed state to down", ", changed state to down"), $"{d.Hostname} {i.Name} が{(phy ? "アップ" : "ダウン")}しました", "LINK");
                    else if (!phy && i.AdminDown)
                        Syslog(d, "LINK-5-CHANGED", $"Interface {i.Name}, changed state to administratively down", $"{d.Hostname} {i.Name} を shutdown しました", "LINK");
                    else
                        Syslog(d, "LINK-3-UPDOWN", $"Interface {i.Name}, changed state to {(phy ? "up" : "down")}", $"{d.Hostname} {i.Name} のリンクが{(phy ? "アップ" : "ダウン")}しました" + (!phy && i.ErrDisabled != null ? $"(err-disable: {i.ErrDisabled})" : ""), "LINK");
                }
                if (old.Up != up && d.Os == Os.IosXe && !(i.IsSub && false))
                    Syslog(d, "LINEPROTO-5-UPDOWN", $"Line protocol on Interface {i.Name}, changed state to {(up ? "up" : "down")}", null, null);
            }
        // ----- OSPF -----
        var now = new Dictionary<string, OspfNbr>();
        foreach (var d in Devices) foreach (var n in d.Op.OspfNbrs) now[OspfKey(n)] = n;
        foreach (var (k, n) in now)
        {
            b.Ospf.TryGetValue(k, out var old);
            if (n.State == "FULL" && old.State != "FULL")
            {
                var d = n.Local.Dev;
                if (d.Os == Os.NxOs) Syslog(d, "OSPF-5-ADJCHANGE", $" ospf-{n.Local.Proc.Pid} [{3200 + n.Local.Proc.Pid}]  Nbr {n.Rid} on {n.Local.If.Name} went FULL", $"{d.Hostname}: OSPF の隣接 {n.Remote.Dev.Hostname}({n.Rid})が FULL になりました", "OSPF");
                else if (!n.Local.Proc.Cfg.LogAdjOff)
                    Syslog(d, "OSPF-5-ADJCHG", $"Process {n.Local.Proc.Pid}, Nbr {n.Rid} on {n.Local.If.Name} from LOADING to FULL, Loading Done",
                        $"{d.Hostname}: OSPF の隣接 {n.Remote.Dev.Hostname}({n.Rid}, {n.Local.If.Short})が FULL になりました", "OSPF");
                _nbrSince[NbrKey(n.Local, n.Remote)] = Now;
                n.Since = Now;
            }
        }
        foreach (var (k, old) in b.Ospf)
        {
            if (old.State is not ("FULL" or "2WAY")) continue;
            if (now.TryGetValue(k, out var n) && (n.State == old.State || n.State == "FULL")) continue;
            var o = old.N;
            var d = o.Local.Dev;
            if (!d.PoweredOn) continue;
            string reason;
            if (!o.Local.If.Op.Up || !d.Op.Ospf.ContainsKey(o.Local.Proc.Pid)) reason = "Interface down or detached";
            else if (_ospfCleared.Contains($"{o.Remote.Dev.Name}:{o.Remote.Proc.Pid}")) reason = "Dead timer expired";
            else reason = "Dead timer expired";
            if (_ospfCleared.Contains($"{d.Name}:{o.Local.Proc.Pid}")) continue;   // clear ip ospf process 側はすでに出力済み
            if (d.Os == Os.NxOs) Syslog(d, "OSPF-5-ADJCHANGE", $" ospf-{o.Local.Proc.Pid} [{3200 + o.Local.Proc.Pid}]  Nbr {o.Rid} on {o.Local.If.Name} went DOWN", $"{d.Hostname}: OSPF の隣接 {o.Remote.Dev.Hostname} が切れました", "OSPF");
            else if (!o.Local.Proc.Cfg.LogAdjOff)
                Syslog(d, "OSPF-5-ADJCHG", $"Process {o.Local.Proc.Pid}, Nbr {o.Rid} on {o.Local.If.Name} from {old.State} to DOWN, Neighbor Down: {reason}",
                    $"{d.Hostname}: OSPF の隣接 {o.Remote.Dev.Hostname}({o.Rid})が切れました({(reason.StartsWith("Dead") ? "相手の Hello が届かない / 条件が合わない。実機では Dead 間隔の経過後" : "インターフェースのダウン")})", "OSPF");
            _nbrSince.Remove(NbrKey(o.Local, o.Remote));
        }
        _ospfCleared.Clear();
        // ----- BGP -----
        foreach (var d in Devices.Where(x => x.Op.Bgp != null))
            foreach (var s in d.Op.Bgp.Sessions)
            {
                var k = $"{d.Name}|{s.Peer}";
                b.Bgp.TryGetValue(k, out var old);
                bool nowUp = s.Established, wasUp = old.State == "Established";
                if (nowUp && (!wasUp || old.Since != s.Since))
                {
                    if (d.Cfg.Bgp.LogNeighborChanges) Syslog(d, "BGP-5-ADJCHANGE", $"neighbor {s.Peer} Up ", $"{d.Hostname}: BGP ネイバー {s.Peer}(AS {s.RemoteAs})とのセッションが確立しました", "BGP");
                    if (!d.St.BgpPeers.TryGetValue(s.Peer.ToString(), out var st)) d.St.BgpPeers[s.Peer.ToString()] = st = new BgpPeerStats();
                    st.Established = s.Since;
                }
                else if (!nowUp && wasUp && !_bgpReset.Contains(k))
                {
                    var localDown = !d.Live.Any(i => i.Op.Up && i.OnSubnet(s.Peer)) && s.Cfg.UpdateSource == null;
                    var reason = localDown ? "Interface flap" : s.State == "Idle (Admin)" ? "Admin. shutdown" : "BGP Notification sent";
                    if (reason == "BGP Notification sent") Syslog(d, "BGP-3-NOTIFICATION", $"sent to neighbor {s.Peer} 4/0 (hold time expired) 0 bytes");
                    if (d.Cfg.Bgp.LogNeighborChanges) Syslog(d, "BGP-5-ADJCHANGE", $"neighbor {s.Peer} Down {reason}", $"{d.Hostname}: BGP ネイバー {s.Peer} とのセッションが切れました({s.Reason ?? reason}){(reason == "BGP Notification sent" ? "。実機ではホールド・タイム(180 秒)の経過後" : "")}", "BGP");
                    Syslog(d, "BGP_SESSION-5-ADJCHANGE", $"neighbor {s.Peer} IPv4 Unicast topology base removed from session  {reason}");
                    if (d.St.BgpPeers.TryGetValue(s.Peer.ToString(), out var st)) { st.Flaps++; st.LastReset = reason; st.LastResetAt = Now; }
                }
            }
        _bgpReset.Clear();
        // ----- HSRP -----
        foreach (var d in Devices)
            foreach (var h in d.Op.Hsrp)
            {
                var k = $"{d.Name}|{h.Iface.Name}|{h.Cfg.Group}";
                b.Hsrp.TryGetValue(k, out var old);
                if (old == h.State) continue;
                var name = d.Os == Os.NxOs ? h.Iface.Name : h.Iface.Short.Replace("Vl", "Vlan");
                if (old == null) old = "Init";
                if (d.Os == Os.NxOs)
                {
                    Syslog(d, "HSRP_ENGINE-5-STATECHANGE", $"Interface {h.Iface.Name} Grp {h.Cfg.Group} state {old} -> {h.State}", $"{d.Hostname} {h.Iface.Name} HSRP グループ {h.Cfg.Group}: {old} → {h.State}", "HSRP");
                    continue;
                }
                var seq = (old, h.State) switch
                {
                    ("Init", "Active") => new[] { ("Speak", "Standby"), ("Standby", "Active") },
                    ("Init", "Standby") => new[] { ("Speak", "Standby") },
                    ("Listen", "Active") => new[] { ("Speak", "Standby"), ("Standby", "Active") },
                    ("Listen", "Standby") => new[] { ("Speak", "Standby") },
                    ("Active", "Standby") => new[] { ("Active", "Speak"), ("Speak", "Standby") },
                    _ => new[] { (old, h.State) }
                };
                foreach (var (a, z) in seq)
                    Syslog(d, "HSRP-5-STATECHANGE", $"{h.Iface.Name} Grp {h.Cfg.Group} state {a} -> {z}",
                        z == h.State ? $"{d.Hostname} {h.Iface.Short} の HSRP グループ {h.Cfg.Group} が {old} → {h.State} になりました" + (h.State == "Active" ? $"(仮想 IP {h.Vip} の応答を引き継ぎ)" : "") : null, z == h.State ? "HSRP" : null);
            }
        // ----- トラッキング -----
        foreach (var d in Devices)
            foreach (var (id, up) in d.Op.Tracks)
            {
                if (!b.Tracks.TryGetValue($"{d.Name}|{id}", out var old) || old == up) continue;
                var t = d.Cfg.Tracks[id];
                var what = t.Kind switch
                {
                    "interface-line" => $"interface {IfShortName(d, t.Iface)} line-protocol",
                    "interface-routing" => $"interface {IfShortName(d, t.Iface)} ip routing",
                    "ip-route" => $"ip route {t.Route} reachability",
                    "ip-sla-state" => $"ip sla {t.SlaId} state",
                    _ => $"ip sla {t.SlaId} reachability"
                };
                Syslog(d, "TRACK-6-STATE", $"{id} {what} {(old ? "Up" : "Down")} -> {(up ? "Up" : "Down")}", $"{d.Hostname}: トラッキング {id}({what})が {(up ? "Up" : "Down")} になりました", "TRACK");
            }
        // ----- STP のルート変化(説明だけ)-----
        foreach (var d in Devices)
            foreach (var (v, br) in d.Op.Stp)
                if (b.Roots.TryGetValue((d, v), out var oldRoot) && oldRoot != br.RootBid && br.IsRoot)
                    Explain(d, "STP", $"{d.Hostname} が VLAN {v} のルート・ブリッジになりました(ブリッジ優先度 {br.Priority})");
    }

    static string IfShortName(Device d, string name)
    {
        var i = d.Find(name);
        return i == null ? name : i.Short;
    }

    // ======================= 背景のトラフィック =======================
    /// <summary>
    /// 実機では常に流れている ARP・HSRP hello・ルーティング・プロトコルのパケットで学習される状態を作る
    /// (ホストの ARP、ゲートウェイでのホストの ARP、スイッチの MAC アドレス・テーブル)。
    /// </summary>
    void Background()
    {
        bool changed = false;
        // リンクがダウンしたポートの MAC・ARP を消す
        foreach (var d in Devices)
        {
            foreach (var k in d.St.MacTable.Where(kv => kv.Value.Type == "DYNAMIC" && (kv.Value.Port == null || !kv.Value.Port.Op.PhyUp && kv.Value.Port.Kind != IfKind.Svi || !kv.Value.Port.Exists)).Select(kv => kv.Key).ToList()) d.St.MacTable.Remove(k);
            foreach (var k in d.St.Arp.Where(kv => !kv.Value.Static && (kv.Value.Iface == null || !kv.Value.Iface.Op.Up || !kv.Value.Iface.OnSubnet(kv.Key.Ip))).Select(kv => kv.Key).ToList()) d.St.Arp.Remove(k);
        }
        // ポート・セキュリティ
        foreach (var sw in Devices.Where(x => x.IsSwitch && x.Os == Os.IosXe && x.PoweredOn))
            foreach (var p in sw.Live.Where(p => p.Kind == IfKind.Physical && p.IsSwitchport && p.Cfg.PortSecurity && p.Op.PhyUp && !p.Op.Trunk).ToList())
                changed |= PortSecurity(sw, p);
        if (changed)
        {
            // err-disable にしたポートがある → 物理層から計算し直す
            foreach (var d in Devices) foreach (var i in d.Ifaces) { var keep = (i.Op.DhcpAddr, i.Op.DhcpMask); i.Op = new IfOp { DhcpAddr = keep.DhcpAddr, DhcpMask = keep.DhcpMask }; }
            PhysicalLayer(); EtherChannel(); L2Ports(); Stp(); BuildL2Graph(); L3States(); CdpLldp(); RoutingFixpoint();
        }
        // 各セグメントの端点が一度は通信した(ARP・hello)とみなして MAC を学習させる
        foreach (var n in L2Nodes.Where(n => !n.IsBridge && !StormSegs.Contains(n.Seg)))
        {
            var i = n.Ep;
            if (!i.Op.Up) continue;
            if (i.Dev.IsHost && HostAddr(i.Dev).Ip == null) continue;
            if (!i.Dev.IsHost && i.PrimaryIp == null) continue;
            LearnFlood(n, i.Mac);
        }
        // HSRP の仮想 MAC(Active が hello を送る)
        foreach (var d in Devices)
            foreach (var h in d.Op.Hsrp.Where(h => h.State == "Active"))
                if (EpNode(h.Iface) is L2Node hn) LearnFlood(hn, h.VMac);
        // ホスト ↔ 既定ゲートウェイの ARP
        foreach (var d in Devices.Where(x => x.IsHost && x.PoweredOn))
        {
            var nic = HostNic(d);
            var (ip, mask, gw) = HostAddr(d);
            if (nic == null || !nic.Op.Up || ip == null || gw == null) continue;
            var seg = SegOf(nic);
            var g = FindOnSegment(seg, gw.Value, nic);
            if (g == null) continue;
            var hk = ("", gw.Value);
            if (!d.St.Arp.ContainsKey(hk)) d.St.Arp[hk] = new ArpEntry { Ip = gw.Value, Mac = MacOf(g, gw.Value), Iface = nic, Time = Now.AddMinutes(-_rng.Next(1, 20)) };
            else d.St.Arp[hk].Mac = MacOf(g, gw.Value);
            var gk = (g.Vrf, ip.Value);
            if (!g.Dev.St.Arp.ContainsKey(gk)) g.Dev.St.Arp[gk] = new ArpEntry { Ip = ip.Value, Mac = nic.Mac, Iface = g, Time = Now.AddMinutes(-_rng.Next(1, 30)) };
        }
        // ルーティング・プロトコルの隣接(OSPF・BGP の直結ネイバー)と IP SLA の宛先の ARP
        foreach (var d in Devices)
        {
            foreach (var s in d.Cfg.IpSlas.Values.Where(s => s.Scheduled))
            {
                var li = d.Live.FirstOrDefault(i => i.Op.Up && i.OnSubnet(s.Target));
                var ri = li == null ? null : FindOnSegment(SegOf(li), s.Target, li);
                if (ri == null) continue;
                var k = (li.Vrf, s.Target);
                if (!d.St.Arp.ContainsKey(k)) d.St.Arp[k] = new ArpEntry { Ip = s.Target, Mac = MacOf(ri, s.Target), Iface = li, Time = Now.AddSeconds(-_rng.Next(0, 50)) };
                var rk = (ri.Vrf, li.PrimaryIp.Value);
                if (!ri.Dev.St.Arp.ContainsKey(rk)) ri.Dev.St.Arp[rk] = new ArpEntry { Ip = li.PrimaryIp.Value, Mac = li.Mac, Iface = ri, Time = Now.AddSeconds(-_rng.Next(0, 50)) };
            }
            // vPC の ip arp synchronize: ピアの SVI で学習した ARP を同じ VLAN の SVI に同期する
            if (d.Os == Os.NxOs && d.Cfg.VpcDomain?.IpArpSynchronize == true && d.Op.VpcPeerOk && d.Op.VpcPeer is Device vp && vp.Cfg.VpcDomain?.IpArpSynchronize == true)
                foreach (var e in vp.St.Arp.Values.Where(e => e.Iface?.Kind == IfKind.Svi && !e.Static).ToList())
                {
                    var mine = d.Live.FirstOrDefault(i => i.Kind == IfKind.Svi && i.Num == e.Iface.Num && i.Op.Up);
                    if (mine == null || mine.OwnsIp(e.Ip) || d.St.Arp.ContainsKey((mine.Vrf, e.Ip))) continue;
                    d.St.Arp[(mine.Vrf, e.Ip)] = new ArpEntry { Ip = e.Ip, Mac = e.Mac, Iface = mine, Time = e.Time };
                }
            // 静的経路の次ホップ(常に通信があるので双方で ARP を学習済み)
            foreach (var r in d.Op.RibOf("").Where(r => r.Code.StartsWith("S")))
                foreach (var nh in r.Nhs.Where(n => n.Out != null && !n.Ip.IsZero && n.Out.OnSubnet(n.Ip)))
                {
                    var ri = FindOnSegment(SegOf(nh.Out), nh.Ip, nh.Out);
                    if (ri == null || nh.Out.PrimaryIp == null) continue;
                    var k = (nh.Out.Vrf, nh.Ip);
                    if (!d.St.Arp.ContainsKey(k)) d.St.Arp[k] = new ArpEntry { Ip = nh.Ip, Mac = MacOf(ri, nh.Ip), Iface = nh.Out, Time = Now.AddMinutes(-_rng.Next(0, 200)) };
                    var rk = (ri.Vrf, nh.Out.PrimaryIp.Value);
                    if (!ri.Dev.St.Arp.ContainsKey(rk)) ri.Dev.St.Arp[rk] = new ArpEntry { Ip = nh.Out.PrimaryIp.Value, Mac = nh.Out.Mac, Iface = ri, Time = Now.AddMinutes(-_rng.Next(0, 200)) };
                }
            foreach (var nb in d.Op.OspfNbrs.Where(x => x.State is "FULL" or "2WAY"))
            {
                var k = (nb.Local.If.Vrf, nb.Addr);
                if (!d.St.Arp.ContainsKey(k)) d.St.Arp[k] = new ArpEntry { Ip = nb.Addr, Mac = nb.Remote.If.Mac, Iface = nb.Local.If, Time = Now.AddMinutes(-_rng.Next(0, 200)) };
            }
            if (d.Op.Bgp != null)
                foreach (var s in d.Op.Bgp.Sessions.Where(s => s.Established))
                {
                    var li = d.Live.FirstOrDefault(i => i.Op.Up && i.OnSubnet(s.Peer));
                    var ri = s.PeerDev?.Live.FirstOrDefault(i => i.OwnsIp(s.Peer));
                    if (li == null || ri == null) continue;
                    var k = (li.Vrf, s.Peer);
                    if (!d.St.Arp.ContainsKey(k)) d.St.Arp[k] = new ArpEntry { Ip = s.Peer, Mac = ri.Mac, Iface = li, Time = Now.AddMinutes(-_rng.Next(0, 200)) };
                }
            // HSRP の相手
            foreach (var h in d.Op.Hsrp)
                foreach (var peer in new[] { h.ActiveIf, h.StandbyIf }.Where(p => p != null && p != h.Iface && p.PrimaryIp != null))
                {
                    var k = (h.Iface.Vrf, peer.PrimaryIp.Value);
                    if (!d.St.Arp.ContainsKey(k)) d.St.Arp[k] = new ArpEntry { Ip = peer.PrimaryIp.Value, Mac = peer.Mac, Iface = h.Iface, Time = Now.AddMinutes(-_rng.Next(0, 60)) };
                }
        }
    }

    /// <summary>端点から出たブロードキャストで、セグメント中のスイッチが送信元 MAC を学習する。</summary>
    void LearnFlood(L2Node src, Mac mac)
    {
        var q = new Queue<L2Node>(); q.Enqueue(src);
        var seen = new HashSet<L2Node> { src };
        while (q.Count > 0)
        {
            var x = q.Dequeue();
            if (!x.IsBridge && x != src) continue;
            foreach (var e in x.Adj)
            {
                if (!seen.Add(e.To)) continue;
                if (e.To.IsBridge)
                {
                    var key = (e.To.Vlan, mac);
                    if (!e.To.Dev.St.MacTable.TryGetValue(key, out var ex) || ex.Type == "DYNAMIC" && ex.Port != e.In)
                        e.To.Dev.St.MacTable[key] = new MacEntry { Vlan = e.To.Vlan, Mac = mac, Port = e.In, Time = Now };
                }
                q.Enqueue(e.To);
            }
        }
    }

    /// <summary>ポート・セキュリティの判定。err-disable にしたら true。</summary>
    bool PortSecurity(Device sw, Iface p)
    {
        var c = p.Cfg;
        // ポートの先にいる機器の MAC
        var macs = new List<Mac>();
        foreach (var (_, peer) in Attachments(p))
        {
            if (peer.Dev.IsHost) { macs.Add(HostNic(peer.Dev).Mac); continue; }
            if (peer.IsSwitchport && peer.Dev.IsSwitch)
            {
                // 先にスイッチがある(ハブ・持ち込みスイッチ)→ その向こうの端末と、スイッチ自身
                macs.Add(peer.Mac);
                foreach (var n in L2Nodes.Where(n => !n.IsBridge && n.Ep.Dev != sw && n.Ep.Dev.IsHost && Attachments(p).Any()).Where(n => L2Path(n, Bridge(sw, p.Op.OperVlan))?.LastOrDefault()?.In == p))
                    macs.Add(n.Ep.Mac);
                continue;
            }
            macs.Add(peer.Mac);
        }
        macs = macs.Distinct().ToList();
        var allowed = c.PsMacs.Select(m => m.Mac).Concat(p.PsLearned).ToList();
        foreach (var m in macs)
        {
            if (allowed.Contains(m)) continue;
            if (allowed.Count < c.PsMax)
            {
                if (c.PsSticky) { c.PsMacs.Add((m, p.Op.OperVlan, true)); sw.ConfigDirty = true; }
                else p.PsLearned.Add(m);
                allowed.Add(m);
                continue;
            }
            // 違反
            p.PsLastViolator = m;
            switch (c.PsViolation)
            {
                case "protect":
                    break;
                case "restrict":
                    p.PsViolations++;
                    if (sw.St.Logged.Add($"psv:{p.Name}:{m}"))
                        Syslog(sw, "PORT_SECURITY-2-PSECURE_VIOLATION", $"Security violation occurred, caused by MAC address {m} on port {p.Name}.", $"{sw.Hostname} {p.Short}: 許可されていない MAC {m} を検出しました(restrict: そのフレームを破棄して数える)", "SEC");
                    break;
                default:
                    p.PsViolations++;
                    p.ErrDisabled = "psecure-violation";
                    p.ErrDisabledAt = Now;
                    Syslog(sw, "PORT_SECURITY-2-PSECURE_VIOLATION", $"Security violation occurred, caused by MAC address {m} on port {p.Name}.", $"{sw.Hostname} {p.Short}: 許可されていない MAC {m} を検出しました", "SEC");
                    Syslog(sw, "PM-4-ERR_DISABLE", $"psecure-violation error detected on {p.Short}, putting {p.Short} in err-disable state", $"{sw.Hostname} {p.Short} を err-disable にしました(ポート・セキュリティ違反)", "ERROR");
                    return true;
            }
        }
        return false;
    }

    /// <summary>このポートで、この MAC のフレームを受け付けるか(ポート・セキュリティ)。</summary>
    public static bool PortSecurityAllows(Iface p, Mac m)
    {
        if (p == null || !p.Cfg.PortSecurity || p.Op.Trunk) return true;
        return p.Cfg.PsMacs.Any(x => x.Mac == m) || p.PsLearned.Contains(m);
    }

}
