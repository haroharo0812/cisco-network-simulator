namespace CiscoSim.Engine;

/// <summary>
/// vPC(NX-OS)。ピアリンク・ピア キープアライブ・役割(primary / secondary)・整合性チェックを計算し、
/// ピアリンク断のときはセカンダリの vPC メンバー・ポートと SVI を止める。
/// EtherChannel の直後(L2 ポート・STP の前)に毎回呼ぶ。
/// </summary>
public sealed partial class Network
{
    public const int VpcDefaultRolePriority = 32667;

    void Vpc()
    {
        var doms = Devices.Where(d => d.Os == Os.NxOs && d.PoweredOn && d.Cfg.Features.Contains("vpc") && d.Cfg.VpcDomain != null).ToList();
        foreach (var d in Devices.Where(x => x.Os == Os.NxOs))
        {
            var op = d.Op;
            op.VpcRole = null; op.VpcPeer = null; op.VpcPeerOk = op.VpcKeepaliveOk = op.VpcPeerLinkUp = op.VpcSuspendSvis = false;
            op.VpcPeerStatus = "peer link not configured"; op.VpcGlobalConsistency = "success"; op.VpcGlobalReason = null;
            op.VpcInconsistency.Clear(); op.Vpcs.Clear();
        }
        foreach (var d in doms)
        {
            var op = d.Op;
            var dom = d.Cfg.VpcDomain;
            var pl = d.Live.FirstOrDefault(i => i.Kind == IfKind.PortChannel && i.Cfg.VpcPeerLink);
            // ピアリンクの向こうの機器
            Device peer = null;
            if (pl != null)
                peer = pl.Op.Members.Where(m => m.Op.Bundled).Select(m => m.PeerIface?.Dev).FirstOrDefault(x => x != null && x.Os == Os.NxOs);
            // キープアライブ: 送信元・宛先のアドレスを持つインターフェースがどちらも up で、同じサブネット
            var kaSrc = dom.KeepaliveSrc is Ip ks ? d.Live.FirstOrDefault(i => i.OwnsIp(ks)) : null;
            Device kaPeer = dom.KeepaliveDest is Ip kd ? Devices.FirstOrDefault(x => x != d && x.PoweredOn && x.Live.Any(i => i.OwnsIp(kd))) : null;
            var kaDst = kaPeer?.Live.FirstOrDefault(i => i.OwnsIp(dom.KeepaliveDest.Value));
            bool kaOk = kaSrc != null && kaDst != null && kaSrc.Op.PhyUp && kaDst.Op.PhyUp && kaSrc.OnSubnet(dom.KeepaliveDest.Value)
                        && (kaSrc.Vrf == (dom.KeepaliveVrf == "default" ? "" : dom.KeepaliveVrf ?? "management"))
                        && kaPeer.Os == Os.NxOs && kaPeer.Cfg.VpcDomain?.KeepaliveDest is Ip back && d.Live.Any(i => i.OwnsIp(back))
                        && kaPeer.Cfg.Features.Contains("vpc");
            // 物理的に mgmt0 同士が直結されていない場合も、同じ L2(ケーブル)でつながっていなければ届かない
            if (kaOk && kaSrc.Kind is IfKind.Mgmt or IfKind.Physical && kaSrc.PeerIface?.Dev != kaPeer) kaOk = false;
            peer ??= kaPeer;
            op.VpcPeer = peer;
            op.VpcKeepaliveOk = kaOk;
            bool plUp = pl != null && pl.Op.PhyUp && peer != null && peer.Cfg.VpcDomain != null && peer.Cfg.Features.Contains("vpc")
                        && peer.Live.Any(i => i.Kind == IfKind.PortChannel && i.Cfg.VpcPeerLink && i.Op.PhyUp && i.Op.Members.Any(m => m.Op.Bundled && m.PeerIface?.Dev == d));
            op.VpcPeerLinkUp = plUp;
            bool sameDomain = peer?.Cfg.VpcDomain?.Id == dom.Id;
            // Type-1 のグローバル整合性(STP モードなど)
            if (peer != null && peer.Cfg.VpcDomain != null)
            {
                if (peer.Cfg.StpMode != d.Cfg.StpMode) { op.VpcGlobalConsistency = "failed"; op.VpcGlobalReason = "vPC type-1 configuration incompatible - STP Mode inconsistent"; }
            }
            if (pl == null) op.VpcPeerStatus = "peer link not configured";
            else if (!plUp) op.VpcPeerStatus = "peer link is down";
            else if (!sameDomain) op.VpcPeerStatus = "peer adjacency not formed yet";
            else op.VpcPeerStatus = "peer adjacency formed ok";
            op.VpcPeerOk = plUp && sameDomain;
            // 役割: role priority の小さい方、同じならシステム MAC の小さい方が primary
            if (peer != null && (op.VpcPeerOk || kaOk))
            {
                int mine = dom.RolePriority ?? VpcDefaultRolePriority, theirs = peer.Cfg.VpcDomain?.RolePriority ?? VpcDefaultRolePriority;
                bool primary = mine < theirs || mine == theirs && d.BaseMac.V < peer.BaseMac.V;
                op.VpcRole = primary ? "primary" : "secondary";
            }
            else op.VpcRole = peer == null && pl == null ? "none established" : "primary";
        }
        // 各 vPC の状態とサスペンド
        foreach (var d in doms)
        {
            var op = d.Op;
            var peer = op.VpcPeer;
            bool secondary = op.VpcRole == "secondary";
            // ピアリンク断＋キープアライブ生存 → セカンダリは全 vPC を止める
            bool suspendAll = !op.VpcPeerOk && op.VpcKeepaliveOk && secondary;
            op.VpcSuspendSvis = suspendAll;
            foreach (var po in d.Live.Where(i => i.Kind == IfKind.PortChannel && i.Cfg.Vpc != null && !i.Cfg.VpcPeerLink).OrderBy(i => i.Cfg.Vpc))
            {
                var st = new VpcState { Id = po.Cfg.Vpc.Value, Po = po };
                op.Vpcs[st.Id] = st;
                var ppo = peer?.Live.FirstOrDefault(i => i.Kind == IfKind.PortChannel && i.Cfg.Vpc == st.Id && !i.Cfg.VpcPeerLink);
                st.Params = VpcParams(po, ppo);
                string why = null;
                if (!op.VpcPeerOk)
                {
                    st.Consistency = "failed";
                    st.Reason = op.VpcPeerStatus == "peer link is down" || op.VpcPeerStatus == "peer link not configured" ? "Peer-link is down" : "Consistency Check Not Performed";
                    if (suspendAll) why = "vpc peerlink is down";
                    else if (!op.VpcKeepaliveOk && secondary) why = "vpc peerlink is down";
                }
                else if (ppo == null)
                {
                    st.Consistency = "failed"; st.Reason = "Consistency Check Not Performed";
                    why = "vPC peer is not configured";
                }
                else
                {
                    var bad = st.Params.Where(p => p.Name != "Allowed VLANs" && p.Name != "Local suspended VLANs" && p.Local != p.Peer).ToList();
                    if (bad.Count > 0)
                    {
                        st.Consistency = "failed"; st.Reason = "Compatibility check failed for " + bad[0].Name.ToLowerInvariant();
                        // Graceful Consistency Check: Type-1 の不一致ではセカンダリ側だけを止める
                        if (secondary) why = "vpc type-1 inconsistent";
                    }
                }
                if (why != null)
                {
                    po.Op.VpcSuspended = true;
                    po.Op.PhyUp = false;
                    po.Op.Status = "suspended";
                    po.Op.DownReason = why;
                    foreach (var m in po.Op.Members.Where(m => m.Op.Bundled)) { m.Op.Bundled = false; m.Op.BundledIn = null; m.Op.ChFlag = 's'; m.Op.ChReason = why; m.Op.PhyUp = false; m.Op.Status = "suspended"; m.Op.DownReason = why; }
                    st.Status = "down*";
                }
                else st.Status = po.Op.PhyUp ? "up" : "down";
            }
            if (d.Op.Vpcs.Values.Any(v => v.Consistency == "failed" && v.Reason.StartsWith("Compat"))) op.VpcInconsistency.Add("type-1");
            // ログ(状態が変わったときだけ)
            VpcLog(d, "ka", !op.VpcKeepaliveOk && d.Cfg.VpcDomain.KeepaliveDest != null, "VPC-2-PEER_KEEP_ALIVE_RECV_FAIL", $"In domain {d.Cfg.VpcDomain.Id}, VPC peer keep-alive receive has failed",
                $"{d.Hostname}: vPC ピア キープアライブが受信できません(mgmt0 の配線・アドレス・VRF を確認)");
            VpcLog(d, "pl", d.Live.Any(i => i.Cfg.VpcPeerLink) && !op.VpcPeerLinkUp, "VPC-2-PEER_LINK_DOWN", $"vPC Peer-link down",
                $"{d.Hostname}: vPC ピアリンクがダウンしました");
            VpcLog(d, "susp", suspendAll, "VPC-2-VPC_SUSP_ALL_VPC", "Peer-link going down, suspending all vPCs on secondary",
                $"{d.Hostname}: ピアリンク断を検出。キープアライブでピアの生存を確認したため、セカンダリの全 vPC と vPC VLAN の SVI を停止しました(デュアル・アクティブ防止)");
            VpcLog(d, "dual", !op.VpcPeerOk && !op.VpcKeepaliveOk && d.Live.Any(i => i.Cfg.VpcPeerLink), "VPC-2-DUAL_ACTIVE_DETECTED", $"In domain {d.Cfg.VpcDomain.Id}, peer-link and peer keep-alive are both down (dual-active)",
                $"{d.Hostname}: ピアリンクとキープアライブがどちらも切れました。両方が primary として動くデュアル・アクティブ状態です");
        }
    }

    void VpcLog(Device d, string key, bool on, string mnem, string text, string jp)
    {
        var k = "vpc:" + key;
        if (on) { if (d.St.Logged.Add(k)) Syslog(d, mnem, text, jp, "LINK"); }
        else d.St.Logged.Remove(k);
    }

    /// <summary>vPC の Type-1 整合性パラメーター(show vpc consistency-parameters vpc N)。</summary>
    static List<(string Name, string Local, string Peer)> VpcParams(Iface a, Iface b)
    {
        (string, string)[] Vals(Iface p)
        {
            if (p == null) return null;
            var m = p.Op.Members.FirstOrDefault() ?? p.Dev.Live.FirstOrDefault(x => x.Cfg.ChannelGroup?.ToString() == p.Num);
            var mode = m == null ? "-" : m.Cfg.ChannelMode switch { ChMode.Active => "active", ChMode.Passive => "passive", ChMode.On => "on", _ => "-" };
            var sp = m == null ? "-" : (m.SpeedMbps >= 1000 ? $"{m.SpeedMbps / 1000} Gb/s" : $"{m.SpeedMbps} Mb/s");
            var pm = p.IsSwitchport ? (p.Cfg.Mode == SwMode.Trunk ? "trunk" : "access") : "routed";
            var pt = p.Cfg.NxPortType switch { "edge" => "Edge Port", "edge trunk" => "Edge Trunk Port", "network" => "Network Port", _ => "Default" };
            return new[]
            {
                ("delayed-lacp", "disabled"), ("mode", mode), ("Switchport Isolated", "0"), ("Interface type", "port-channel"),
                ("LACP Mode", mode == "on" ? "on" : "off"), ("Virtual-ethernet-bridge", "Disabled"), ("Speed", sp), ("Duplex", "full"),
                ("MTU", (p.Cfg.Mtu ?? 1500).ToString()), ("Port Mode", pm), ("Native Vlan", p.Cfg.NativeVlan.ToString()), ("Admin port mode", pm),
                ("STP Port Guard", p.Cfg.StpGuard == "root" ? "Root" : "Default"), ("STP Port Type", pt), ("STP MST Simulate PVST", "Default"),
                ("Vlan xlt mapping", "Disabled"), ("vPC card type", "N9K TOR"),
                ("Allowed VLANs", p.Cfg.Mode == SwMode.Trunk ? p.Cfg.Allowed.ToString() : p.Cfg.AccessVlan.ToString()), ("Local suspended VLANs", "-")
            };
        }
        var la = Vals(a); var lb = Vals(b);
        var res = new List<(string, string, string)>();
        for (int i = 0; i < la.Length; i++) res.Add((la[i].Item1, la[i].Item2, lb == null ? "-" : lb[i].Item2));
        return res;
    }
}
