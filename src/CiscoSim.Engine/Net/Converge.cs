namespace CiscoSim.Engine;

/// <summary>L2 の転送グラフの節(スイッチの VLAN、または L3 の端点)。</summary>
public sealed class L2Node
{
    public int Id;
    public Device Dev;
    public int Vlan;              // ブリッジ節の VLAN
    public Iface Ep;              // 端点(L3 インターフェース・ホストの NIC)
    public List<L2Edge> Adj = new();
    public int Seg = -1;
    public bool IsBridge => Ep == null;
    public override string ToString() => Ep != null ? $"EP {Ep}" : $"BR {Dev.Name}/v{Vlan}";
}

public sealed class L2Edge
{
    public L2Node To;
    public Iface Out;             // この節の機器側のポート(論理ポート)
    public Iface In;              // 相手側のポート
    public Iface Wire;            // 実際のケーブルの自分側(Port-channel のメンバー)
    public int? Tag;              // ケーブル上の 802.1Q タグ(null = タグなし)
}

public sealed partial class Network
{
    // ======================= 収束計算の結果(全体) =======================
    public readonly List<L2Node> L2Nodes = new();
    readonly Dictionary<(Device, int), L2Node> _bridge = new();
    readonly Dictionary<Iface, L2Node> _ep = new();
    public int SegCount;
    public HashSet<int> StormSegs = new();
    public int ConvergeCount;

    public L2Node EpNode(Iface i) => i != null && _ep.TryGetValue(i, out var n) ? n : null;
    public L2Node Bridge(Device d, int v) => _bridge.TryGetValue((d, v), out var n) ? n : null;
    public int SegOf(Iface i) => EpNode(i)?.Seg ?? -1;

    /// <summary>全体の収束計算。設定や状態が変わるたびに呼ぶ。</summary>
    public void Converge()
    {
        ConvergeCount++;
        _ntpCache.Clear();
        var before = Snapshot();
        foreach (var d in Devices) { foreach (var i in d.Ifaces) i.Op = new IfOp(); d.Op = new DevOp { Rib = new() }; }
        for (int pass = 0; pass < 6; pass++)
        {
            foreach (var d in Devices) foreach (var i in d.Ifaces) { var keepDhcp = (i.Op.DhcpAddr, i.Op.DhcpMask); i.Op = new IfOp { DhcpAddr = keepDhcp.DhcpAddr, DhcpMask = keepDhcp.DhcpMask }; }
            PhysicalLayer();
            bool changed = EtherChannel();
            Vpc();
            L2Ports();
            Vtp();
            changed |= Stp();
            if (!changed) break;
        }
        BuildL2Graph();
        L3States();
        CdpLldp();
        RoutingFixpoint();
        HostsDhcp();
        Background();
        Diff(before);
        ExpireErrdisable();
    }

    // ======================= 物理層 =======================
    void PhysicalLayer()
    {
        foreach (var d in Devices)
            foreach (var i in d.Ifaces.Where(x => x.Exists && x.IsPhysical && !x.IsSub))
            {
                var op = i.Op;
                if (!d.PoweredOn) { op.Status = "notconnect"; continue; }
                if (i.AdminDown) { op.Status = "disabled"; op.DownReason = "administratively down"; continue; }
                if (i.ErrDisabled != null) { op.Status = "err-disabled"; op.DownReason = "err-disabled"; continue; }
                var peer = i.PeerIface;
                if (peer == null || i.Link.Cut || !peer.Dev.PoweredOn || peer.AdminDown || peer.ErrDisabled != null || !peer.Exists)
                {
                    op.Status = "notconnect"; op.DownReason = "down"; continue;
                }
                // 速度・デュプレックス
                string s1 = i.Cfg.Speed, s2 = peer.Cfg.Speed;
                bool fixed1 = s1 != null && s1 != "auto", fixed2 = s2 != null && s2 != "auto";
                if (fixed1 && fixed2 && s1 != s2) { op.Status = "notconnect"; op.DownReason = "speed mismatch"; continue; }
                op.PhyUp = true;
                op.Status = "connected";
                op.AutoSpeed = !fixed1;
                op.AutoDuplex = i.Cfg.Duplex is null or "auto";
                // 片側固定(速度・全二重)＋片側自動 → 自動側は半二重になる(デュプレックス不一致)
                bool myFixedFull = fixed1 && i.Cfg.Duplex == "full";
                bool peerFixedFull = fixed2 && peer.Cfg.Duplex == "full";
                if (peerFixedFull && op.AutoDuplex && i.Spec?.Media?.Contains("BaseTX") == true) { op.Duplex = "half"; op.DuplexMismatch = true; }
                else if (myFixedFull && (peer.Cfg.Duplex is null or "auto") && peer.Spec?.Media?.Contains("BaseTX") == true) { op.Duplex = "full"; op.DuplexMismatch = true; }
                else op.Duplex = i.Cfg.Duplex == "half" ? "half" : "full";
            }
    }

    // ======================= EtherChannel =======================
    static bool IsLacp(ChMode m) => m is ChMode.Active or ChMode.Passive;
    static bool IsPagp(ChMode m) => m is ChMode.Desirable or ChMode.Auto;

    /// <summary>ポートの「論理的な相手」(相手が束ねられていればその Port-channel)。</summary>
    static Iface LogicalOf(Iface phys) => phys.Op.BundledIn ?? (phys.Dev.IsHost && phys.Dev.Host.Team ? phys.Dev.Ifaces.FirstOrDefault(x => x.Kind == IfKind.Team) ?? phys : phys);

    ChMode ModeOf(Iface i)
    {
        if (i.Dev.IsHost && i.Dev.Host?.Team == true) return ChMode.Active;
        return i.Cfg.ChannelGroup != null ? i.Cfg.ChannelMode : ChMode.None;
    }

    public static Iface PoOfPublic(Iface i) => i.Cfg.ChannelGroup == null ? null : i.Dev.Live.FirstOrDefault(x => x.Kind == IfKind.PortChannel && x.Num == i.Cfg.ChannelGroup.ToString());

    Iface PoOf(Iface i)
    {
        if (i.Dev.IsHost) return i.Dev.Host?.Team == true ? i.Dev.Ifaces.FirstOrDefault(x => x.Kind == IfKind.Team) : null;
        if (i.Cfg.ChannelGroup == null) return null;
        return i.Dev.Live.FirstOrDefault(x => x.Kind == IfKind.PortChannel && x.Num == i.Cfg.ChannelGroup.ToString());
    }

    /// <summary>LACP のシステム(vPC のペアは 1 台に見える)。</summary>
    object LacpSystem(Iface po)
    {
        if (po?.Cfg.Vpc != null && po.Dev.Cfg.VpcDomain != null) return "vpc:" + po.Dev.Cfg.VpcDomain.Id;
        return po?.Dev;
    }

    bool EtherChannel()
    {
        bool errChanged = false;
        foreach (var d in Devices)
        {
            foreach (var po in d.Live.Where(x => x.Kind is IfKind.PortChannel or IfKind.Team).ToList())
            {
                var members = d.Live.Where(x => x.IsPhysical && !x.IsSub && (d.IsHost ? d.Host?.Team == true && x.Kind == IfKind.Nic : x.Cfg.ChannelGroup?.ToString() == po.Num)).ToList();
                po.Op.Members = members;
                foreach (var m in members)
                {
                    m.Op.ChFlag = 'D';
                    if (!m.Op.PhyUp) continue;
                    var mode = ModeOf(m);
                    var peer = m.PeerIface;
                    var pmode = ModeOf(peer);
                    var ppo = PoOf(peer);
                    bool ok;
                    if (mode == ChMode.On) ok = true;
                    else if (IsLacp(mode)) ok = IsLacp(pmode) && !(mode == ChMode.Passive && pmode == ChMode.Passive);
                    else if (IsPagp(mode)) ok = IsPagp(pmode) && !(mode == ChMode.Auto && pmode == ChMode.Auto);
                    else ok = false;
                    if (!ok) { m.Op.ChFlag = 'I'; m.Op.ChReason = "LACPDU を受信していない(相手が LACP で束ねていない)"; continue; }
                    // 設定の一致(L2/L3・モード・VLAN)
                    var why = Incompatible(m, po);
                    if (why != null)
                    {
                        m.Op.ChFlag = 's'; m.Op.ChReason = why;
                        var key = $"ecsusp:{m}:{why}";
                        if (d.St.Logged.Add(key))
                            Syslog(d, "EC-5-CANNOT_BUNDLE2", $"{m.Name} is not compatible with {po.Name} and will be suspended ({why})", $"{d.Hostname} の {m.Name} は {po.Name} と設定が違うため束ねられません({why})", "LINK");
                        continue;
                    }
                    m.Op.ChFlag = 'P';
                    m.Op.Bundled = true;
                    m.Op.BundledIn = po;
                }
                // 相手システムの一致(異なる相手につながったメンバーは中断)
                var bundled = members.Where(m => m.Op.Bundled).ToList();
                if (bundled.Count > 1 && !d.IsHost)
                {
                    var groups = bundled.GroupBy(m => IsLacp(ModeOf(m)) ? LacpSystem(PoOf(m.PeerIface)) : (object)m.PeerIface.Dev).ToList();
                    if (groups.Count > 1)
                    {
                        var keep = groups.OrderByDescending(g => g.Count()).First();
                        foreach (var m in bundled.Except(keep)) { m.Op.Bundled = false; m.Op.BundledIn = null; m.Op.ChFlag = 's'; m.Op.ChReason = "別の相手機器につながっている"; }
                    }
                }
                po.Op.PhyUp = !po.AdminDown && members.Any(m => m.Op.Bundled);
                po.Op.Status = po.AdminDown ? "disabled" : po.Op.PhyUp ? "connected" : "notconnect";
                if (po.ErrDisabled != null) { po.Op.PhyUp = false; po.Op.Status = "err-disabled"; }
            }
        }
        // EtherChannel ガード: on 側がまとめているのに相手が個別ポートのまま → ループの恐れ
        foreach (var d in Devices.Where(x => x.IsSwitch && x.Os == Os.IosXe && x.Cfg.StpEtherchannelGuard))
            foreach (var po in d.Live.Where(x => x.Kind == IfKind.PortChannel && x.Op.PhyUp && x.ErrDisabled == null).ToList())
            {
                var bm = po.Op.Members.Where(m => m.Op.Bundled && ModeOf(m) == ChMode.On).ToList();
                if (bm.Count < 2) continue;
                var peers = bm.Select(m => m.PeerIface).ToList();
                if (peers.All(p => p.IsSwitchport || p.Op.Bundled) && peers.Any(p => !p.Op.Bundled) && peers.All(p => p.Dev.IsSwitch && StpRuns(p.Dev)))
                {
                    po.ErrDisabled = "channel-misconfig";
                    po.ErrDisabledAt = Now;
                    foreach (var m in po.Op.Members) { m.ErrDisabled = "channel-misconfig"; m.ErrDisabledAt = Now; }
                    Syslog(d, "SPANTREE-2-CHNL_MISCFG", $"Detected loop due to etherchannel misconfiguration of {po.Name} {string.Join(" ", bm.Select(m => m.Short))}",
                        $"{d.Hostname}: EtherChannel の設定ミス(こちらは mode on で束ね、相手は個別ポート)を検出し、ループ防止のため {po.Name} を err-disable にしました", "ERROR");
                    Syslog(d, "PM-4-ERR_DISABLE", $"channel-misconfig (STP) error detected on {po.Name}, putting {string.Join(",", bm.Select(m => m.Short))} in err-disable state");
                    errChanged = true;
                }
            }
        return errChanged;
    }

    internal static string Incompatible(Iface m, Iface po)
    {
        if (po.Kind == IfKind.Team) return null;
        bool l2m = m.IsSwitchport, l2p = po.IsSwitchport;
        if (l2m != l2p) return $"{(l2m ? "switchport" : "routed")} of {m.Short} is {(l2m ? "on" : "off")}, {po.Short} is {(l2p ? "switchport" : "routed")}";
        if (!l2m) return null;
        if (m.Cfg.Mode != po.Cfg.Mode) return $"trunk mode of {m.Short} is {ModeName(m.Cfg.Mode)}, {po.Short} is {ModeName(po.Cfg.Mode)}";
        if (m.Cfg.Mode == SwMode.Access && m.Cfg.AccessVlan != po.Cfg.AccessVlan) return $"access vlan of {m.Short} is {m.Cfg.AccessVlan}, {po.Short} id {po.Cfg.AccessVlan}";
        if (m.Cfg.NativeVlan != po.Cfg.NativeVlan) return $"native vlan of {m.Short} is {m.Cfg.NativeVlan}, {po.Short} id {po.Cfg.NativeVlan}";
        if (!m.Cfg.Allowed.SameAs(po.Cfg.Allowed)) return $"vlan mask is different";
        if (m.Cfg.Speed != null && m.Cfg.Speed != "auto" && po.Op.Members.Any(o => o != m && o.Cfg.Speed != m.Cfg.Speed)) return "speed of member ports differ";
        return null;
    }

    static string ModeName(SwMode m) => m switch { SwMode.Access => "access", SwMode.Trunk => "trunk", SwMode.DynamicDesirable => "dynamic desirable", _ => "dynamic auto" };

    // ======================= L2 ポート(DTP・VLAN)=======================
    /// <summary>L2 で動く論理ポート(束ねられていない物理ポート、または Port-channel)。</summary>
    public static IEnumerable<Iface> L2Ports(Device d) =>
        d.Live.Where(i => i.IsSwitchport && (i.Kind == IfKind.PortChannel || i.Kind == IfKind.Physical && !i.Op.Bundled));

    /// <summary>L2 ポートの向こう側にある相手の論理ポート(vPC なら複数)。</summary>
    public static List<(Iface Wire, Iface Peer)> Attachments(Iface p)
    {
        var res = new List<(Iface, Iface)>();
        var wires = p.Kind == IfKind.PortChannel || p.Kind == IfKind.Team ? p.Op.Members.Where(m => m.Op.Bundled).ToList() : new List<Iface> { p };
        foreach (var w in wires)
        {
            if (!w.Op.PhyUp) continue;
            var peer = w.PeerIface;
            var lp = LogicalOf(peer);
            if (!res.Any(r => r.Item2 == lp)) res.Add((w, lp));
        }
        return res;
    }

    bool DtpSpeaks(Iface p) => p.Dev.Os == Os.IosXe && p.IsSwitchport && !p.Cfg.Nonegotiate;

    void L2Ports()
    {
        foreach (var d in Devices.Where(x => x.IsSwitch && x.PoweredOn))
        {
            var vlans = d.Cfg.Vlans;
            foreach (var p in L2Ports(d).ToList())
            {
                var op = p.Op;
                op.L2 = true;
                bool up = p.Kind == IfKind.PortChannel ? op.PhyUp : op.PhyUp;
                if (!up) { op.DtpOper = "down"; continue; }
                var att = Attachments(p);
                var peer = att.FirstOrDefault().Peer;
                bool trunk;
                switch (p.Cfg.Mode)
                {
                    case SwMode.Access: trunk = false; op.DtpOper = "static access"; break;
                    case SwMode.Trunk: trunk = true; op.DtpOper = "trunk"; break;
                    default:
                        if (d.Os == Os.NxOs) { trunk = false; op.DtpOper = "access"; break; }
                        bool peerDtp = peer != null && DtpSpeaks(peer);
                        var pm = peer?.Cfg.Mode;
                        if (!peerDtp) trunk = false;
                        else if (p.Cfg.Mode == SwMode.DynamicDesirable) trunk = pm is SwMode.Trunk or SwMode.DynamicDesirable or SwMode.DynamicAuto;
                        else trunk = pm is SwMode.Trunk or SwMode.DynamicDesirable;
                        op.DtpOper = trunk ? "trunk" : "static access";
                        break;
                }
                op.Trunk = trunk;
                if (!trunk)
                {
                    op.OperVlan = p.Cfg.AccessVlan;
                    op.OperVoice = p.Cfg.VoiceVlan is > 0 ? p.Cfg.VoiceVlan : null;
                    if (!VlanActive(d, op.OperVlan)) { op.Status = "inactive"; }
                }
                else
                {
                    op.OperVlan = p.Cfg.NativeVlan;
                    var active = new VlanSet();
                    foreach (var v in p.Cfg.Allowed.Items()) if (VlanActive(d, v)) active.Add(v);
                    op.TrunkActive = active;
                }
            }
        }
    }

    public static bool VlanActive(Device d, int v) => d.Cfg.Vlans.TryGetValue(v, out var vc) && !vc.Shutdown && !vc.Suspended;

    /// <summary>ポートが運ぶ VLAN(STP の対象)。</summary>
    public static IEnumerable<int> CarriedVlans(Iface p)
    {
        var op = p.Op;
        if (!op.L2 || !op.PhyUp && p.Kind != IfKind.PortChannel || op.Status == "inactive" && !op.Trunk) yield break;
        if (!op.PhyUp) yield break;
        if (op.Trunk) { foreach (var v in op.TrunkActive.Items()) yield return v; yield break; }
        if (VlanActive(p.Dev, op.OperVlan)) yield return op.OperVlan;
        if (op.OperVoice is int vv && VlanActive(p.Dev, vv)) yield return vv;
    }

    // ======================= VTP =======================
    public void BumpVtp(Device d)
    {
        if (d.Cfg.VtpMode == "server")
        {
            d.St.VtpRevision++;
            d.St.VtpLastUpdater = d.Live.Where(i => i.Kind == IfKind.Svi && i.PrimaryIp != null).Select(i => i.PrimaryIp.ToString()).FirstOrDefault() ?? "0.0.0.0";
        }
    }

    void Vtp()
    {
        var sws = Devices.Where(d => d.Os == Os.IosXe && d.P.IsSwitch && d.PoweredOn && d.Cfg.VtpDomain != null && d.Cfg.VtpMode is "server" or "client").ToList();
        if (sws.Count < 2) return;
        // トランクでつながった同じドメインの機器ごとに、リビジョンの一番大きい機器の VLAN を配る
        var seen = new HashSet<Device>();
        foreach (var s in sws)
        {
            if (!seen.Add(s)) continue;
            var comp = new List<Device> { s };
            var q = new Queue<Device>(); q.Enqueue(s);
            while (q.Count > 0)
            {
                var x = q.Dequeue();
                foreach (var p in L2Ports(x).Where(p => p.Op.Trunk && p.Op.PhyUp))
                    foreach (var (_, peer) in Attachments(p))
                    {
                        var y = peer.Dev;
                        if (!peer.Op.Trunk || seen.Contains(y) || !sws.Contains(y)) continue;
                        if (y.Cfg.VtpDomain != x.Cfg.VtpDomain || y.Cfg.VtpPassword != x.Cfg.VtpPassword || y.Cfg.VtpVersion != x.Cfg.VtpVersion) continue;
                        seen.Add(y); comp.Add(y); q.Enqueue(y);
                    }
            }
            if (comp.Count < 2) continue;
            var master = comp.OrderByDescending(x => x.St.VtpRevision).ThenBy(x => x.Cfg.VtpMode == "server" ? 0 : 1).First();
            foreach (var x in comp.Where(x => x != master && x.St.VtpRevision != master.St.VtpRevision || x != master && !SameVlans(x, master)))
            {
                var old = x.Cfg.Vlans.Keys.Where(v => v <= 1005).ToHashSet();
                foreach (var v in old) if (!master.Cfg.Vlans.ContainsKey(v)) x.Cfg.Vlans.Remove(v);
                foreach (var kv in master.Cfg.Vlans.Where(kv => kv.Key <= 1005))
                    x.Cfg.Vlans[kv.Key] = new VlanCfg { Id = kv.Key, Name = kv.Value.Name, Shutdown = kv.Value.Shutdown, Suspended = kv.Value.Suspended };
                x.St.VtpRevision = master.St.VtpRevision;
                x.St.VtpLastUpdater = master.St.VtpLastUpdater;
                var removed = old.Where(v => !x.Cfg.Vlans.ContainsKey(v)).ToList();
                Explain(x, "VTP", $"{x.Hostname}: VTP で {master.Hostname}(リビジョン {master.St.VtpRevision})の VLAN 情報に置き換わりました" + (removed.Count > 0 ? $"。VLAN {string.Join(",", removed)} が消えました" : ""));
            }
        }
    }

    static bool SameVlans(Device a, Device b) =>
        a.Cfg.Vlans.Keys.Where(v => v <= 1005).OrderBy(v => v).SequenceEqual(b.Cfg.Vlans.Keys.Where(v => v <= 1005).OrderBy(v => v)) &&
        a.Cfg.Vlans.Where(kv => kv.Key <= 1005).All(kv => b.Cfg.Vlans.TryGetValue(kv.Key, out var o) && o.Name == kv.Value.Name);

    // ======================= L2 転送グラフ =======================
    void BuildL2Graph()
    {
        L2Nodes.Clear(); _bridge.Clear(); _ep.Clear(); StormSegs.Clear();
        L2Node Br(Device d, int v)
        {
            if (_bridge.TryGetValue((d, v), out var n)) return n;
            n = new L2Node { Id = L2Nodes.Count, Dev = d, Vlan = v };
            L2Nodes.Add(n); _bridge[(d, v)] = n;
            return n;
        }
        L2Node Ep(Iface i)
        {
            if (_ep.TryGetValue(i, out var n)) return n;
            n = new L2Node { Id = L2Nodes.Count, Dev = i.Dev, Ep = i };
            L2Nodes.Add(n); _ep[i] = n;
            return n;
        }
        void Link(L2Node a, L2Node b, Iface aOut, Iface bIn, Iface wire, int? tag)
        {
            if (a.Adj.Any(e => e.To == b && e.Out == aOut && e.Tag == tag)) return;
            a.Adj.Add(new L2Edge { To = b, Out = aOut, In = bIn, Wire = wire, Tag = tag });
            b.Adj.Add(new L2Edge { To = a, Out = bIn, In = aOut, Wire = wire.PeerIface, Tag = tag });
        }
        // 端点になる L3 インターフェース(IP を持つ、または DHCP クライアント、ホストの NIC)
        foreach (var d in Devices.Where(x => x.PoweredOn))
            foreach (var i in d.Live)
            {
                if (d.IsHost) { if (i.Kind == IfKind.Team && d.Host.Team || i.Kind == IfKind.Nic && !d.Host.Team) Ep(i); continue; }
                if (i.IsSwitchport || i.Kind is IfKind.Null or IfKind.App or IfKind.Bluetooth) continue;
                if (i.Kind == IfKind.Physical && i.Op.Bundled) continue;
                Ep(i);
            }
        // スイッチの VLAN ごとのブリッジと SVI
        foreach (var d in Devices.Where(x => x.IsSwitch && x.PoweredOn))
        {
            foreach (var v in d.Cfg.Vlans.Keys.Where(v => VlanActive(d, v))) Br(d, v);
            foreach (var svi in d.Live.Where(i => i.Kind == IfKind.Svi && !i.AdminDown))
                if (int.TryParse(svi.Num, out var v) && _bridge.TryGetValue((d, v), out var br)) Link(br, Ep(svi), svi, svi, svi, null);
        }
        // ケーブル(論理ポート単位)
        var done = new HashSet<(Iface, Iface)>();
        foreach (var d in Devices.Where(x => x.PoweredOn))
            foreach (var p in d.Live.Where(i => i.Kind is IfKind.Physical or IfKind.PortChannel or IfKind.Nic or IfKind.Mgmt or IfKind.Team && !i.IsSub))
            {
                if (p.Kind is IfKind.Physical or IfKind.Nic && p.Op.Bundled) continue;
                if (p.Kind == IfKind.Nic && p.Dev.IsHost && p.Dev.Host.Team) continue;
                foreach (var (wire, peer) in Attachments(p))
                {
                    if (done.Contains((peer, p))) continue;
                    done.Add((p, peer));
                    ConnectPorts(p, peer, wire, Br, Ep, Link);
                }
            }
        // 連結成分(セグメント)
        int seg = 0;
        foreach (var n in L2Nodes)
        {
            if (n.Seg >= 0) continue;
            var q = new Queue<L2Node>(); q.Enqueue(n); n.Seg = seg;
            while (q.Count > 0)
            {
                var x = q.Dequeue();
                foreach (var e in x.Adj) if (e.To.Seg < 0) { e.To.Seg = seg; q.Enqueue(e.To); }
            }
            seg++;
        }
        SegCount = seg;
        DetectStorms();
    }

    /// <summary>ポート p と相手 peer をフレームの種類(タグなし・タグ付き)ごとに結ぶ。</summary>
    void ConnectPorts(Iface p, Iface peer, Iface wire, Func<Device, int, L2Node> br, Func<Iface, L2Node> ep, Action<L2Node, L2Node, Iface, Iface, Iface, int?> link)
    {
        // p 側で送り出せるフレーム(タグ, 接続先ノード)
        foreach (var (tag, node) in Frames(p, br, ep))
        {
            var other = Accept(peer, tag, br, ep);
            if (other != null) link(node, other, p, peer, wire, tag);
        }
    }

    /// <summary>ポートから出ていくフレームの種類と、それを出す節。</summary>
    IEnumerable<(int? Tag, L2Node Node)> Frames(Iface p, Func<Device, int, L2Node> br, Func<Iface, L2Node> ep)
    {
        var d = p.Dev;
        if (p.IsSwitchport)
        {
            if (!p.Op.PhyUp) yield break;
            foreach (var v in CarriedVlans(p))
            {
                if (!StpForwarding(p, v)) continue;
                if (!_bridge.ContainsKey((d, v))) continue;
                int? tag = p.Op.Trunk ? (v == p.Op.OperVlan ? null : v) : (v == p.Op.OperVlan ? null : v);
                yield return (tag, br(d, v));
            }
            yield break;
        }
        // L3 ポート(ルーター・ホスト・ASA)
        if (!p.Op.PhyUp) yield break;
        var main = _ep.GetValueOrDefault(p);
        bool mainHasNative = !d.Live.Any(s => s.IsSub && s.Parent == p && s.Cfg.Dot1qNative);
        if (main != null && mainHasNative && !(d.Os == Os.Asa && p.Cfg.Nameif == null && p.PrimaryIp == null && d.Live.Any(s => s.IsSub && s.Parent == p))) yield return (null, main);
        foreach (var s in d.Live.Where(s => s.IsSub && s.Parent == p && s.Cfg.Dot1qVlan != null && !s.AdminDown))
        {
            var n = _ep.GetValueOrDefault(s);
            if (n == null) continue;
            yield return (s.Cfg.Dot1qNative ? null : s.Cfg.Dot1qVlan, n);
        }
    }

    /// <summary>ポート peer にフレーム(tag)が届いたとき、どの節に入るか。</summary>
    L2Node Accept(Iface peer, int? tag, Func<Device, int, L2Node> br, Func<Iface, L2Node> ep)
    {
        var d = peer.Dev;
        if (peer.IsSwitchport)
        {
            if (!peer.Op.PhyUp) return null;
            int v;
            if (tag == null) v = peer.Op.OperVlan;
            else if (peer.Op.Trunk) v = tag.Value == peer.Op.OperVlan ? -1 : tag.Value;   // native と同じタグは破棄
            else v = peer.Op.OperVoice == tag ? tag.Value : -1;
            if (v < 0 || !CarriedVlans(peer).Contains(v) || !StpForwarding(peer, v)) return null;
            return _bridge.TryGetValue((d, v), out var n) ? n : null;
        }
        if (!peer.Op.PhyUp) return null;
        if (tag == null)
        {
            var nat = d.Live.FirstOrDefault(s => s.IsSub && s.Parent == peer && s.Cfg.Dot1qNative && !s.AdminDown);
            if (nat != null) return _ep.GetValueOrDefault(nat);
            return _ep.GetValueOrDefault(peer);
        }
        var sub = d.Live.FirstOrDefault(s => s.IsSub && s.Parent == peer && s.Cfg.Dot1qVlan == tag && !s.AdminDown);
        return sub == null ? null : _ep.GetValueOrDefault(sub);
    }

    public static bool StpForwarding(Iface p, int v)
    {
        if (!p.Op.Stp.TryGetValue(v, out var s)) return true;   // STP が動いていない VLAN はそのまま転送
        return s.Forwarding;
    }

    /// <summary>ループ(ブロードキャスト・ストーム)の検出。</summary>
    void DetectStorms()
    {
        foreach (var d in Devices) d.Op.StormVlans.Clear();
        // ブリッジ節だけのグラフで閉路を探す(vPC のペアは 1 台とみなす)
        var bridges = L2Nodes.Where(n => n.IsBridge).ToList();
        var parent = new Dictionary<L2Node, L2Node>();
        L2Node Find(L2Node x) { while (parent.TryGetValue(x, out var p) && p != x) x = p; return x; }
        foreach (var b in bridges) parent[b] = b;
        var byPair = new HashSet<(L2Node, L2Node, Iface)>();
        foreach (var b in bridges)
        {
            foreach (var e in b.Adj.Where(e => e.To.IsBridge))
            {
                if (IsVpcPeerLink(e.Out)) continue;
                var key = b.Id < e.To.Id ? (b, e.To, e.Out) : (e.To, b, e.In);
                if (!byPair.Add(key)) continue;
                if (b.Id > e.To.Id && byPair.Contains((e.To, b, e.In))) continue;
                var ra = Find(b); var rb = Find(e.To);
                if (ra == rb)
                {
                    StormSegs.Add(b.Seg);
                    continue;
                }
                parent[ra] = rb;
            }
        }
        foreach (var n in L2Nodes.Where(n => n.IsBridge && StormSegs.Contains(n.Seg))) n.Dev.Op.StormVlans.Add(n.Vlan);
        foreach (var d in Devices.Where(x => x.Op.StormVlans.Count > 0))
        {
            var key = "storm:" + string.Join(",", d.Op.StormVlans.OrderBy(v => v));
            if (d.St.Logged.Add(key))
            {
                var port = L2Ports(d).FirstOrDefault(p => p.Op.PhyUp && d.Op.StormVlans.Any(v => CarriedVlans(p).Contains(v)));
                var other = L2Ports(d).LastOrDefault(p => p.Op.PhyUp && p != port && d.Op.StormVlans.Any(v => CarriedVlans(p).Contains(v)));
                var v0 = d.Op.StormVlans.Min();
                var host = L2Nodes.FirstOrDefault(n => !n.IsBridge && n.Ep.Dev.IsHost && StormSegs.Contains(n.Seg))?.Ep;
                Syslog(d, "SW_MATM-4-MACFLAP_NOTIF", $"Host {(host?.Mac ?? d.BaseMac)} in vlan {v0} is flapping between port {port?.Short ?? "?"} and port {other?.Short ?? "?"}",
                    $"{d.Hostname}: VLAN {string.Join(",", d.Op.StormVlans.OrderBy(v => v))} でループが発生しています(ブロードキャスト・ストーム)。同じ MAC アドレスが複数のポートで交互に学習されています", "ERROR");
            }
        }
        foreach (var d in Devices.Where(x => x.Op.StormVlans.Count == 0)) d.St.Logged.RemoveWhere(k => k.StartsWith("storm:"));
    }

    bool IsVpcPeerLink(Iface p) => p.Cfg.VpcPeerLink && p.Dev.Op.VpcPeerOk;

    // ======================= L3 インターフェースの状態 =======================
    void L3States()
    {
        foreach (var d in Devices.Where(x => x.PoweredOn))
            foreach (var i in d.Live)
            {
                var op = i.Op;
                switch (i.Kind)
                {
                    case IfKind.Physical:
                    case IfKind.Mgmt:
                    case IfKind.Nic:
                        op.Up = op.PhyUp;
                        break;
                    case IfKind.PortChannel:
                    case IfKind.Team:
                        op.Up = op.PhyUp;
                        break;
                    case IfKind.SubIf:
                        op.PhyUp = i.Parent.Op.PhyUp && !i.AdminDown;
                        op.Up = op.PhyUp;
                        op.Status = i.AdminDown ? "disabled" : op.Up ? "connected" : "notconnect";
                        break;
                    case IfKind.Loopback:
                        op.PhyUp = op.Up = !i.AdminDown;
                        break;
                    case IfKind.Null:
                        op.PhyUp = op.Up = true;
                        break;
                    case IfKind.Svi:
                    {
                        int v = int.Parse(i.Num);
                        bool exists = VlanActive(d, v);
                        op.PhyUp = !i.AdminDown && exists;
                        // autostate: その VLAN でフォワーディングしているポートが 1 つ以上あれば up
                        bool hasPort = L2Ports(d).Any(p => p.Op.PhyUp && !p.Cfg.AutostateExclude && CarriedVlans(p).Contains(v) && StpForwarding(p, v));
                        if (d.Os == Os.NxOs && !d.Cfg.Features.Contains("interface-vlan")) op.PhyUp = false;
                        // vPC: ピアリンクが切れたセカンダリは、ピアリンクで運ぶ VLAN の SVI を落とす(デュアル・アクティブ防止)
                        bool vpcSusp = d.Os == Os.NxOs && d.Op.VpcSuspendSvis && d.Live.Any(p => p.Kind == IfKind.PortChannel && p.Cfg.VpcPeerLink && p.Cfg.Allowed.Contains(v));
                        op.Up = op.PhyUp && hasPort && !vpcSusp;
                        if (vpcSusp) op.DownReason = "vpc peerlink is down";
                        op.Status = i.AdminDown ? "disabled" : op.Up ? "connected" : "notconnect";
                        break;
                    }
                    case IfKind.Tunnel:
                    {
                        var src = i.Cfg.TunnelSource == null ? null : d.Find(i.Cfg.TunnelSource);
                        op.PhyUp = op.Up = !i.AdminDown && src != null && src.Op.Up && i.Cfg.TunnelDest != null;
                        break;
                    }
                    case IfKind.App:
                        op.PhyUp = op.Up = true;
                        break;
                    case IfKind.Bluetooth:
                        op.PhyUp = op.Up = false;
                        break;
                }
                if (i.IsSwitchport && i.Kind == IfKind.Physical && op.Status == "connected" && op.Bundled) op.Status = "connected";
            }
    }

    // ======================= CDP / LLDP =======================
    void CdpLldp()
    {
        foreach (var d in Devices.Where(x => x.PoweredOn && !x.IsHost))
        {
            foreach (var i in d.Live.Where(x => (x.Kind is IfKind.Physical or IfKind.Mgmt) && !x.IsSub && x.Op.PhyUp))
            {
                var peer = i.PeerIface;
                if (peer == null || !peer.Dev.PoweredOn || peer.Dev.IsHost) continue;
                bool cdp = CdpOn(d) && i.Cfg.CdpEnable && CdpOn(peer.Dev) && peer.Cfg.CdpEnable;
                if (cdp)
                {
                    var key = "cdp:" + i.Name + ":" + peer.Dev.Name + ":" + peer.Name;
                    if (!d.St.Since.ContainsKey(key)) d.St.Since[key] = Now.AddSeconds(-(Initial ? 3600 * 24 * 30 : 0));
                    d.Op.Cdp.Add(new CdpNbr { Dev = peer.Dev, Local = i, Remote = peer, Since = d.St.Since[key], Capab = Capab(peer.Dev), MgmtIp = MgmtIp(peer.Dev), NativeVlan = peer.IsSwitchport ? (peer.Op.BundledIn ?? peer).Op.OperVlan : 0, Duplex = peer.Op.Duplex });
                }
                bool lldp = LldpOn(d) && i.Cfg.LldpTx && i.Cfg.LldpRx && LldpOn(peer.Dev) && peer.Cfg.LldpTx && peer.Cfg.LldpRx;
                if (lldp) d.Op.Lldp.Add(new CdpNbr { Dev = peer.Dev, Local = i, Remote = peer, Since = Now, Capab = Capab(peer.Dev), MgmtIp = MgmtIp(peer.Dev) });
            }
            // ネイティブ VLAN 不一致(CDP が検出してログを出す)
            foreach (var n in d.Op.Cdp)
            {
                var lp = n.Local.Op.BundledIn ?? n.Local;
                var rp = n.Remote.Op.BundledIn ?? n.Remote;
                if (!lp.IsSwitchport || !rp.IsSwitchport || !lp.Op.PhyUp) continue;
                int mine = lp.Op.OperVlan, theirs = rp.Op.OperVlan;
                var key = $"nvm:{n.Local.Name}:{mine}:{theirs}";
                if (mine != theirs && (lp.Op.Trunk || rp.Op.Trunk))
                {
                    if (d.St.Logged.Add(key))
                        Syslog(d, "CDP-4-NATIVE_VLAN_MISMATCH", $"Native VLAN mismatch discovered on {n.Local.Name} ({mine}), with {n.Dev.Fqdn} {n.Remote.Name} ({theirs}).",
                            $"{d.Hostname} {n.Local.Short} と {n.Dev.Hostname} {n.Remote.Short} でネイティブ VLAN が違います({mine} と {theirs})。タグなしフレームが別の VLAN に漏れます", "ERROR");
                }
                else d.St.Logged.RemoveWhere(k => k.StartsWith($"nvm:{n.Local.Name}:"));
                if (n.Local.Op.DuplexMismatch)
                {
                    var k2 = "dup:" + n.Local.Name;
                    if (d.St.Logged.Add(k2))
                        Syslog(d, "CDP-4-DUPLEX_MISMATCH", $"duplex mismatch discovered on {n.Local.Name} ({(n.Local.Op.Duplex == "full" ? "not half duplex" : "not full duplex")}), with {n.Dev.Fqdn} {n.Remote.Name} ({(n.Remote.Op.Duplex == "full" ? "full duplex" : "half duplex")}).",
                            $"{d.Hostname} {n.Local.Short}: デュプレックスが一致していません(片側を固定、片側を自動にしたため自動側が半二重になりました)。遅延衝突や CRC エラーが増えます", "ERROR");
                }
            }
        }
    }

    static bool CdpOn(Device d) => d.Os switch { Os.IosXe => d.Cfg.CdpRun, Os.NxOs => d.Cfg.CdpRun, _ => false };
    static bool LldpOn(Device d) => d.Os switch { Os.IosXe => d.Cfg.LldpRun, Os.NxOs => d.Cfg.Features.Contains("lldp"), _ => false };

    static string Capab(Device d)
    {
        if (d.Os == Os.NxOs) return "R S I s";
        if (d.P.IsSwitch) return d.Routing ? "R S I" : "S I";
        return "R I";
    }

    static Ip? MgmtIp(Device d) =>
        d.Live.Where(i => i.Kind == IfKind.Loopback && i.PrimaryIp != null).Select(i => i.PrimaryIp).FirstOrDefault()
        ?? d.Live.Where(i => i.Op.Up && i.PrimaryIp != null && i.Vrf == "").Select(i => i.PrimaryIp).FirstOrDefault();

    // ======================= err-disable の自動回復 =======================
    void ExpireErrdisable()
    {
        foreach (var d in Devices)
        {
            if (d.Cfg.ErrdisableCauses.Count == 0) continue;
            int interval = int.TryParse(d.Cfg.ErrdisableInterval, out var n) ? n : 300;
            foreach (var i in d.Live.Where(x => x.ErrDisabled != null))
            {
                var cause = i.ErrDisabled switch { "psecure-violation" => "psecure-violation", "bpduguard" => "bpduguard", "channel-misconfig" => "channel-misconfig", _ => i.ErrDisabled };
                if (!d.Cfg.ErrdisableCauses.Contains(cause)) continue;
                if ((Now - i.ErrDisabledAt).TotalSeconds < interval) continue;
                _pendingRecover.Add(i);
            }
        }
    }
    readonly HashSet<Iface> _pendingRecover = new();

    /// <summary>時間の経過で起きること(err-disable の自動回復など)。画面のタイマーから定期的に呼ぶ。</summary>
    public void Tick()
    {
        if (Loading) return;
        bool any = false;
        foreach (var d in Devices)
        {
            if (d.Cfg.ErrdisableCauses.Count == 0) continue;
            int interval = int.TryParse(d.Cfg.ErrdisableInterval, out var n) ? n : 300;
            foreach (var i in d.Live.Where(x => x.ErrDisabled != null).ToList())
            {
                var cause = i.ErrDisabled;
                if (!d.Cfg.ErrdisableCauses.Contains(cause)) continue;
                if ((Now - i.ErrDisabledAt).TotalSeconds < interval) continue;
                Syslog(d, "PM-4-ERR_RECOVER", $"Attempting to recover from {cause} err-disable state on {i.Short}", $"{d.Hostname}: {i.Short} を err-disable から自動回復させます(errdisable recovery)", "LINK");
                i.ErrDisabled = null;
                if (i.Kind == IfKind.Nic) continue;
                // 違反の原因が残っていれば、また err-disable になる
                i.PsLearned.Clear();
                any = true;
            }
        }
        if (any) Touch();
    }
}
