using System.Text;

namespace CiscoSim.Engine;

public static partial class NxShow
{
    // ======================= VLAN =======================
    static IEnumerable<Iface> VlanPorts(Device d, int v) =>
        Network.L2Ports(d).Where(p => p.Op.PhyUp && Network.CarriedVlans(p).Contains(v)).OrderBy(p => p.Kind == IfKind.PortChannel ? 0 : 1).ThenBy(IosRun.SortKey);

    static void Vlan(CmdCtx c)
    {
        var d = c.Dev;
        var only = c.A.IntOpt("v");
        if (only != null && !d.Cfg.Vlans.ContainsKey(only.Value)) { c.Wl($"VLAN {only} not found in current VLAN database"); return; }
        var sb = new StringBuilder("\nVLAN Name                             Status    Ports\n---- -------------------------------- --------- -------------------------------\n");
        foreach (var v in d.Cfg.Vlans.Values.Where(v => only == null || v.Id == only))
        {
            var st = v.Suspended ? "suspend" : v.Shutdown ? "act/lshut" : "active";
            var ports = VlanPorts(d, v.Id).Select(p => p.Short).ToList();
            var lines = new List<string>();
            var cur = new StringBuilder();
            foreach (var p in ports)
            {
                if (cur.Length > 0 && cur.Length + 2 + p.Length > 31) { lines.Add(cur.ToString() + ","); cur.Clear(); }
                if (cur.Length > 0) cur.Append(", ");
                cur.Append(p);
            }
            if (cur.Length > 0) lines.Add(cur.ToString());
            sb.Append($"{Pad(v.Id.ToString(), 5)}{Pad(v.DisplayName, 33)}{Pad(st, 10)}{(lines.Count > 0 ? lines[0] : "")}\n");
            foreach (var l in lines.Skip(1)) sb.Append(new string(' ', 48)).Append(l).Append('\n');
        }
        if (!c.A.Has("brief") && only == null)
        {
            sb.Append("\nVLAN Type         Vlan-mode\n---- -----        ----------\n");
            foreach (var v in d.Cfg.Vlans.Values) sb.Append($"{Pad(v.Id.ToString(), 5)}{Pad("enet", 13)}CE     \n");
            sb.Append("\nRemote SPAN VLANs\n-------------------------------------------------------------------------------\n\n");
            sb.Append("Primary  Secondary  Type             Ports\n-------  ---------  ---------------  -------------------------------------------\n\n");
        }
        c.W(sb.ToString());
    }

    // ======================= port-channel =======================
    static void PoSummary(CmdCtx c)
    {
        var d = c.Dev;
        var sb = new StringBuilder();
        sb.Append("Flags:  D - Down        P - Up in port-channel (members)\n        I - Individual  H - Hot-standby (LACP only)\n        s - Suspended   r - Module-removed\n        b - BFD Session Wait\n        S - Switched    R - Routed\n        U - Up (port-channel)\n        p - Up in delay-lacp mode (member)\n        M - Not in use. Min-links not met\n");
        sb.Append("--------------------------------------------------------------------------------\nGroup Port-       Type     Protocol  Member Ports\n      Channel\n--------------------------------------------------------------------------------\n");
        foreach (var po in d.Live.Where(i => i.Kind == IfKind.PortChannel).OrderBy(i => int.Parse(i.Num)))
        {
            var members = d.Live.Where(m => m.Cfg.ChannelGroup?.ToString() == po.Num).OrderBy(IosRun.SortKey).ToList();
            var flags = (po.IsSwitchport ? "S" : "R") + (po.Op.PhyUp ? "U" : "D");
            var proto = members.Any(m => m.Cfg.ChannelMode is ChMode.Active or ChMode.Passive) ? "LACP" : "NONE";
            var mem = members.Select(m =>
            {
                char f = m.Op.Bundled ? 'P' : !m.Op.PhyUp ? 'D' : m.Op.ChFlag == 's' ? 's' : m.Op.ChFlag == 'I' ? (m.Cfg.NxLacpSuspendIndividual && proto == "LACP" ? 's' : 'I') : 'D';
                if (m.AdminDown) f = 'D';
                return $"{m.Short}({f})";
            }).ToList();
            var head = $"{Pad(po.Num, 6)}{Pad($"{po.Short}({flags})", 12)}{Pad("Eth", 9)}{Pad(proto, 10)}";
            if (mem.Count == 0) { sb.Append(head).Append("--\n"); continue; }
            for (int k = 0; k < mem.Count; k += 3)
            {
                sb.Append(k == 0 ? head : new string(' ', 37));
                sb.Append(string.Join("", mem.Skip(k).Take(3).Select((m, j) => j < 2 && k + j < mem.Count - 1 ? Pad(m, 13) : m))).Append(' ').Append('\n');
            }
        }
        c.W(sb.ToString());
    }

    static void LacpNeighbor(CmdCtx c)
    {
        var d = c.Dev;
        var sb = new StringBuilder("Flags:  S - Device is sending Slow LACPDUs F - Device is sending Fast LACPDUs\n        A - Device is in Active mode       P - Device is in Passive mode\n");
        foreach (var po in d.Live.Where(i => i.Kind == IfKind.PortChannel).OrderBy(i => int.Parse(i.Num)))
        {
            var members = d.Live.Where(m => m.Cfg.ChannelGroup?.ToString() == po.Num && m.Cfg.ChannelMode is ChMode.Active or ChMode.Passive && m.Op.PhyUp).OrderBy(IosRun.SortKey).ToList();
            if (members.Count == 0) continue;
            sb.Append($"{po.Name} neighbors\nPartner's information\n            Partner                Partner                     Partner\nPort        System ID              Port Number     Age         Flags\n");
            foreach (var m in members)
            {
                var peer = m.PeerIface;
                var pd = peer.Dev;
                var sysMac = pd.Os == Os.NxOs && Network.PoOfPublic(peer)?.Cfg.Vpc != null ? IosShow.VpcSysMac(pd) : pd.IsHost ? peer.Mac : pd.BaseMac;
                var mode = pd.IsHost ? "A" : (peer.Cfg.ChannelMode == ChMode.Passive ? "P" : "A");
                sb.Append($"{Pad(m.Short, 12)}{Pad("32768," + sysMac.ToString().Replace(".", "").Insert(10, "-").Insert(8, "-").Insert(6, "-").Insert(4, "-").Insert(2, "-"), 23)}{Pad("0x" + (0x100 + peer.PortIndex).ToString("x"), 16)}{Pad(Age(c.Net.Now - (m.LastChange == default ? d.BootTime : m.LastChange)), 12)}S{mode}\n\n");
                sb.Append($"            LACP Partner           Partner                     Partner\n            Port Priority          Oper Key                    Port State\n            32768                  0x{(pd.IsHost ? 0x1 : 0x8000 + int.Parse((peer.Cfg.ChannelGroup ?? 1).ToString())):x}                      0x3d\n\n");
            }
            sb.Append("Our information\n            Our                    Our                         Our\nPort        Actor System ID        Port Number     Age         Flags\n");
            foreach (var m in members) sb.Append($"{Pad(m.Short, 12)}32768,{d.BaseMac}   0x{(0x100 + m.PortIndex):x}           {Age(c.Net.Now - (m.LastChange == default ? d.BootTime : m.LastChange))}      S{(m.Cfg.ChannelMode == ChMode.Passive ? "P" : "A")}\n\n");
        }
        c.W(sb.ToString());
    }

    // ======================= スパニングツリー =======================
    static Mac BidMac(ulong bid) => new(bid & 0xFFFFFFFFFFFF);
    static int BidPrio(ulong bid) => (int)(bid >> 48);

    static string StpType(Iface p, StpPort s)
    {
        var sb = new StringBuilder();
        if (p.Cfg.VpcPeerLink) sb.Append("(vPC peer-link) ");
        else if (p.Cfg.Vpc != null) sb.Append("(vPC) ");
        if (s.Edge) sb.Append("Edge ");
        else if (p.Cfg.NxPortType == "network" || p.Cfg.VpcPeerLink) sb.Append("Network ");
        sb.Append(s.Type.Replace(" Edge", ""));
        if (s.Inconsistent != null) sb.Append(' ').Append(s.Inconsistent);
        return sb.ToString();
    }

    static void Stp(CmdCtx c)
    {
        var d = c.Dev;
        var want = c.A.Vlans("v");
        var vlans = d.Op.Stp.Keys.OrderBy(v => v).Where(v => want == null || want.Contains(v)).Where(v => Network.L2Ports(d).Any(p => p.Op.Stp.ContainsKey(v))).ToList();
        if (vlans.Count == 0) { c.Wl(want != null ? "ERROR: Spanning tree instance(s) for vlan does not exist." : "No spanning tree instance exists."); return; }
        var sb = new StringBuilder();
        foreach (var v in vlans)
        {
            var br = d.Op.Stp[v];
            sb.Append($"\nVLAN{v:D4}\n  Spanning tree enabled protocol {(d.Cfg.StpMode == "mst" ? "mstp" : "rstp")}\n");
            sb.Append($"  Root ID    Priority    {BidPrio(br.RootBid)}\n             Address     {BidMac(br.RootBid)}\n");
            if (br.IsRoot) sb.Append("             This bridge is the root\n");
            else
            {
                sb.Append($"             Cost        {br.RootCost}\n");
                sb.Append($"             Port        {Network.PortNumber(br.RootPort)} ({br.RootPort.Name})\n");
            }
            sb.Append("             Hello Time  2  sec  Max Age 20 sec  Forward Delay 15 sec\n\n");
            var bp = Network.BridgePriority(d, v);
            sb.Append($"  Bridge ID  Priority    {bp,-5}  (priority {bp - v} sys-id-ext {v})\n             Address     {d.BaseMac}\n");
            sb.Append("             Hello Time  2  sec  Max Age 20 sec  Forward Delay 15 sec\n\n");
            sb.Append("Interface        Role Sts Cost      Prio.Nbr Type\n---------------- ---- --- --------- -------- --------------------------------\n");
            foreach (var p in Network.L2Ports(d).Where(p => p.Op.Stp.ContainsKey(v)).OrderBy(p => p.Kind == IfKind.PortChannel ? 0 : 1).ThenBy(IosRun.SortKey))
            {
                var s = p.Op.Stp[v];
                var sts = s.State == "BKN" ? "BKN*" : s.State;
                sb.Append($"{Pad(p.Short, 17)}{Pad(s.Role, 5)}{Pad(sts, 4)}{Pad(s.Cost.ToString(), 10)}{Pad($"{s.Priority}.{s.Number}", 9)}{StpType(p, s)}\n");
            }
            sb.Append('\n');
        }
        c.W(sb.ToString());
    }

    static void StpSummary(CmdCtx c)
    {
        var d = c.Dev; var cfg = d.Cfg;
        var roots = d.Op.Stp.Where(kv => kv.Value.IsRoot).Select(kv => $"VLAN{kv.Key:D4}").ToList();
        var sb = new StringBuilder();
        sb.Append($"Switch is in {cfg.StpMode} mode\n");
        sb.Append($"Root bridge for: {(roots.Count == 0 ? "none" : string.Join(", ", roots))}\n");
        sb.Append("Port Type Default                        is disable\nEdge Port [PortFast] BPDU Guard Default  is " + (cfg.StpBpduguardDefault ? "enabled" : "disabled") + "\nEdge Port [PortFast] BPDU Filter Default is disabled\n");
        sb.Append("Bridge Assurance                         is enabled\nLoopguard Default                        is disabled\nPathcost method used                     is " + (cfg.StpPathcostLong ? "long" : "short") + "\nSTP-Lite                                 is enabled\n\n");
        sb.Append("Name                   Blocking Listening Learning Forwarding STP Active\n---------------------- -------- --------- -------- ---------- ----------\n");
        int tb = 0, tf = 0;
        foreach (var v in d.Op.Stp.Keys.OrderBy(x => x))
        {
            var ps = Network.L2Ports(d).Where(p => p.Op.Stp.ContainsKey(v)).Select(p => p.Op.Stp[v]).ToList();
            int blk = ps.Count(s => s.State is "BLK" or "BKN"), fwd = ps.Count(s => s.State == "FWD");
            tb += blk; tf += fwd;
            sb.Append($"{Pad($"VLAN{v:D4}", 23)}{RPad(blk, 8)}{RPad(0, 10)}{RPad(0, 9)}{RPad(fwd, 11)}{RPad(blk + fwd, 11)}\n");
        }
        sb.Append("---------------------- -------- --------- -------- ---------- ----------\n");
        sb.Append($"{Pad($"{d.Op.Stp.Count} vlan{(d.Op.Stp.Count == 1 ? "" : "s")}", 23)}{RPad(tb, 8)}{RPad(0, 10)}{RPad(0, 9)}{RPad(tf, 11)}{RPad(tb + tf, 11)}\n");
        c.W(sb.ToString());
    }

    // ======================= MAC アドレス・テーブル =======================
    static void Mac(CmdCtx c)
    {
        var d = c.Dev;
        var sb = new StringBuilder("Legend: \n        * - primary entry, G - Gateway MAC, (R) - Routed MAC, O - Overlay MAC\n        age - seconds since last seen,+ - primary entry using vPC Peer-Link,\n        (T) - True, (F) - False, C - ControlPlane MAC, ~ - vsan,\n        (NA)- Not Applicable\n");
        sb.Append("   VLAN     MAC Address      Type      age     Secure NTFY Ports\n---------+-----------------+--------+---------+------+----+------------------\n");
        var only = IosCli.IfOf(d, c.A.If("if"));
        // ゲートウェイ MAC(SVI・HSRP の仮想 MAC)
        if (!c.A.Has("dynamic") && only == null)
        {
            sb.Append($"G     -    {Pad(d.BaseMac.ToString(), 17)}static   -         F      F    sup-eth1(R)\n");
            foreach (var h in d.Op.Hsrp.Where(h => h.State == "Active" && (c.A.IntOpt("vlan") == null || h.Iface.Num == c.A.IntOpt("vlan").ToString())))
                sb.Append($"G {RPad(h.Iface.Num, 4)}     {Pad(h.VMac.ToString(), 17)}static   -         F      F    sup-eth1(R)\n");
        }
        foreach (var e in d.St.MacTable.Values.OrderBy(e => e.Vlan).ThenBy(e => e.Mac.V))
        {
            if (c.A.IntOpt("vlan") is int vl && e.Vlan != vl) continue;
            if (c.A.HasArg("mac") && e.Mac != c.A.Mac("mac")) continue;
            if (only != null && e.Port != only) continue;
            if (e.Port?.Dev == d && e.Port.Kind == IfKind.Svi) continue;   // 自分の SVI・HSRP の MAC は G(ゲートウェイ)として上に出る
            var port = e.Port?.Short ?? "--";
            bool viaPeer = e.Port?.Cfg.VpcPeerLink == true;
            sb.Append($"{(viaPeer ? "+" : "*")} {RPad(e.Vlan, 4)}     {Pad(e.Mac.ToString(), 17)}{Pad(e.Type == "DYNAMIC" ? "dynamic" : "static", 9)}{Pad(e.Type == "DYNAMIC" ? "NA" : "-", 10)}F      F    {(viaPeer ? "vPC Peer-Link" : port)}\n");
        }
        c.W(sb.ToString());
    }

    // ======================= vPC =======================
    static void Vpc(CmdCtx c)
    {
        var d = c.Dev; var op = d.Op; var dom = d.Cfg.VpcDomain;
        if (dom == null) { c.Wl("vPC domain id                     : Not configured"); return; }
        var sb = new StringBuilder("Legend:\n                (*) - local vPC is down, forwarding via vPC peer-link\n\n");
        void Row(string k, string v) => sb.Append($"{Pad(k, 34)}: {v}\n");
        Row("vPC domain id", dom.Id.ToString());
        Row("Peer status", op.VpcPeerStatus);
        Row("vPC keep-alive status", dom.KeepaliveDest == null ? "Suspended (Destination IP not reachable)" : op.VpcKeepaliveOk ? "peer is alive" : "peer is not reachable through peer-keepalive");
        Row("Configuration consistency status", op.VpcPeerOk ? op.VpcGlobalConsistency : "failed");
        Row("Per-vlan consistency status", op.VpcPeerOk ? "success" : "failed");
        if (!op.VpcPeerOk) Row("Configuration inconsistency reason", "Consistency Check Not Performed");
        Row("Type-2 consistency status", op.VpcPeerOk ? "success" : "failed");
        if (!op.VpcPeerOk) Row("Type-2 inconsistency reason", "Consistency Check Not Performed");
        Row("vPC role", op.VpcRole ?? "none established");
        Row("Number of vPCs configured", op.Vpcs.Count.ToString());
        Row("Peer Gateway", dom.PeerGateway ? "Enabled" : "Disabled");
        Row("Dual-active excluded VLANs", "-");
        Row("Graceful Consistency Check", "Enabled");
        Row("Auto-recovery status", dom.AutoRecovery ? "Enabled, timer is off.(timeout = 240s)" : "Disabled");
        Row("Delay-restore status", $"Timer is off.(timeout = {dom.DelayRestore ?? 30}s)");
        Row("Delay-restore SVI status", "Timer is off.(timeout = 10s)");
        Row("Delay-restore Orphan-port status", "Timer is off.(timeout = 0s)");
        Row("Operational Layer3 Peer-router", "Disabled");
        Row("Virtual-peerlink mode", "Disabled");
        sb.Append("\nvPC Peer-link status\n---------------------------------------------------------------------\nid    Port   Status Active vlans    \n--    ----   ------ -------------------------------------------------\n");
        var pl = d.Live.FirstOrDefault(i => i.Kind == IfKind.PortChannel && i.Cfg.VpcPeerLink);
        if (pl != null)
        {
            var act = new VlanSet();
            if (op.VpcPeerLinkUp) foreach (var v in pl.Op.TrunkActive.Items()) act.Add(v);
            sb.Append($"1     {Pad(pl.Short, 7)}{Pad(op.VpcPeerLinkUp ? "up" : "down", 7)}{(act.IsEmpty ? "-" : act.ToString())}\n");
        }
        sb.Append("\n\nvPC status\n----------------------------------------------------------------------------\nId    Port          Status Consistency Reason                Active vlans\n--    ------------  ------ ----------- ------                ---------------\n");
        foreach (var v in op.Vpcs.Values)
        {
            var act = new VlanSet();
            if (v.Status == "up") foreach (var x in Network.CarriedVlans(v.Po)) act.Add(x);
            sb.Append($"{Pad(v.Id.ToString(), 6)}{Pad(v.Po.Short, 14)}{Pad(v.Status, 7)}{Pad(v.Consistency, 12)}{Pad(v.Reason, 22)}{(act.IsEmpty ? "-" : act.ToString())}\n");
        }
        if (!c.A.Has("brief"))
        {
            sb.Append("\n\nPlease check \"show vpc consistency-parameters vpc <vpc-num>\" for the \nconsistency reason of down vpc and for type-2 consistency reasons for \nany vpc.\n");
        }
        c.W(sb.ToString());
    }

    static void VpcConsistency(CmdCtx c)
    {
        var d = c.Dev; var op = d.Op;
        var sb = new StringBuilder("\n    Legend:\n        Type 1 : vPC will be suspended in case of mismatch\n\n");
        sb.Append("Name                        Type  Local Value            Peer Value             \n-------------               ----  ---------------------- -----------------------\n");
        void R(string n, string t, string l, string p) => sb.Append($"{Pad(n, 28)}{Pad(t, 6)}{Pad(l, 23)}{p}\n");
        if (c.A.Has("global"))
        {
            var peer = op.VpcPeer;
            string pv(Func<Device, string> f) => op.VpcPeerOk && peer != null ? f(peer) : "-";
            R("STP Mode", "1", d.Cfg.StpMode == "mst" ? "MST" : "Rapid-PVST", pv(x => x.Cfg.StpMode == "mst" ? "MST" : "Rapid-PVST"));
            R("STP Disabled", "1", "None", pv(_ => "None"));
            R("STP MST Region Name", "1", "\"\"", pv(_ => "\"\""));
            R("STP MST Region Revision", "1", "0", pv(_ => "0"));
            R("STP Loopguard", "1", "Disabled", pv(_ => "Disabled"));
            R("STP Bridge Assurance", "1", "Enabled", pv(_ => "Enabled"));
            R("STP Port Type, Edge", "1", "Normal, Disabled,", pv(_ => "Normal, Disabled,"));
            R("BPDUFilter, Edge BPDUGuard", "", "Disabled", pv(_ => "Disabled"));
            R("STP MST Simulate PVST", "1", "Enabled", pv(_ => "Enabled"));
            string svis(Device x) { var s = new VlanSet(); foreach (var i in x.Live.Where(i => i.Kind == IfKind.Svi && !i.AdminDown)) s.Add(int.Parse(i.Num)); return s.IsEmpty ? "" : s.ToString(); }
            R("Interface-vlan admin up", "2", svis(d), pv(svis));
            R("Interface-vlan routing", "2", "1," + svis(d), pv(x => "1," + svis(x)));
            R("capability", "", "", "");
            R("Allowed VLANs", "-", string.Join(",", d.Cfg.Vlans.Keys), pv(x => string.Join(",", x.Cfg.Vlans.Keys)));
            R("Local suspended VLANs", "-", "-", pv(_ => "-"));
        }
        else
        {
            int? n = c.A.IntOpt("n");
            if (c.A.If("if") is IfRef r) n = IosCli.IfOf(d, r)?.Cfg.Vpc;
            if (n == null || !op.Vpcs.TryGetValue(n.Value, out var st)) { c.Wl("ERROR: vPC is not configured"); return; }
            foreach (var (name, l, p) in st.Params)
                R(name, name is "Allowed VLANs" or "Local suspended VLANs" ? "-" : "1", l, p);
        }
        c.W(sb.ToString());
    }

    static void VpcKeepalive(CmdCtx c)
    {
        var d = c.Dev; var op = d.Op; var dom = d.Cfg.VpcDomain;
        if (dom == null) { c.Wl("vPC domain not configured"); return; }
        var now = c.Net.DeviceTime(d);
        var sb = new StringBuilder();
        sb.Append($"\nvPC keep-alive status           : {(op.VpcKeepaliveOk ? "peer is alive" : "peer is not reachable through peer-keepalive")}                 \n\n");
        if (op.VpcKeepaliveOk)
        {
            var secs = (long)(c.Net.Now - d.BootTime).TotalSeconds;
            sb.Append($"--Peer is alive for             : ({secs}) seconds, ({secs % 1000}) msec\n--Send status                   : Success \n--Last send at                  : {now:yyyy.MM.dd HH:mm:ss} {now.Millisecond} ms\n--Sent on interface             : mgmt0\n--Receive status                : Success\n--Last receive at               : {now:yyyy.MM.dd HH:mm:ss} {(now.Millisecond + 311) % 1000} ms\n--Received from interface       : mgmt0\n--Last update from peer         : (0) seconds, ({(now.Millisecond + 311) % 1000}) msec\n");
        }
        else sb.Append("--Send status                   : Failed \n--Receive status                : Failed\n--Last update from peer         : never\n");
        sb.Append($"\nvPC Keep-alive parameters\n--Destination                   : {dom.KeepaliveDest}\n--Keepalive interval            : 1000 msec\n--Keepalive timeout             : 5 seconds\n--Keepalive hold timeout        : 3 seconds\n--Keepalive vrf                 : {dom.KeepaliveVrf ?? "management"}\n--Keepalive udp port            : 3200\n--Keepalive tos                 : 192\n");
        c.W(sb.ToString());
    }

    static void VpcRole(CmdCtx c)
    {
        var d = c.Dev; var op = d.Op; var dom = d.Cfg.VpcDomain;
        if (dom == null) { c.Wl("vPC domain not configured"); return; }
        var peer = op.VpcPeer;
        var sb = new StringBuilder("\nPrimary Secondary vPC role:\n\n");
        sb.Append($"vPC Role status\n----------------------------------------------------\nvPC role                        : {op.VpcRole}\n");
        sb.Append($"Dual Active Detection Status    : 0\nvPC system-mac                  : {IosShow.VpcSysMac(d).ToString().Replace(".", "").Insert(10, ":").Insert(8, ":").Insert(6, ":").Insert(4, ":").Insert(2, ":")}\n");
        sb.Append($"vPC system-priority             : {dom.SystemPriority ?? 32667}\nvPC local system-mac            : {d.BaseMac.ToColon()}\nvPC local role-priority         : {dom.RolePriority ?? Network.VpcDefaultRolePriority}\nvPC local config role-priority  : {dom.RolePriority ?? Network.VpcDefaultRolePriority}\n");
        if (peer != null && (op.VpcPeerOk || op.VpcKeepaliveOk))
            sb.Append($"vPC peer system-mac             : {peer.BaseMac.ToColon()}\nvPC peer role-priority          : {peer.Cfg.VpcDomain?.RolePriority ?? Network.VpcDefaultRolePriority}\nvPC peer config role-priority   : {peer.Cfg.VpcDomain?.RolePriority ?? Network.VpcDefaultRolePriority}\n");
        c.W(sb.ToString());
    }

    // ======================= CDP / LLDP =======================
    static void Cdp(CmdCtx c)
    {
        var d = c.Dev;
        var only = IosCli.IfOf(d, c.A.If("if"));
        var list = d.Op.Cdp.Where(n => only == null || n.Local == only).OrderBy(n => n.Local.Kind == IfKind.Mgmt ? 0 : 1).ThenBy(n => IosRun.SortKey(n.Local)).ToList();
        var sb = new StringBuilder();
        if (c.A.Has("detail"))
        {
            foreach (var n in list)
            {
                var pd = n.Dev;
                sb.Append($"----------------------------------------\nDevice ID:{DevId(pd)}\nSystem Name: {pd.Hostname}\n\nInterface address(es):\n");
                var ips = pd.Live.Where(i => i.PrimaryIp != null && i.Op.Up).Take(1).Select(i => i.PrimaryIp).ToList();
                sb.Append($"    IPv4 Address: {n.MgmtIp ?? ips.FirstOrDefault()}\n");
                sb.Append($"Platform: {(pd.Os == Os.NxOs ? pd.P.Pid : "cisco " + pd.P.CdpPlatform)}, Capabilities: {CapWords(pd)}\n");
                sb.Append($"Interface: {(n.Local.Kind == IfKind.Mgmt ? "mgmt0" : n.Local.Name)}, Port ID (outgoing port): {(n.Remote.Kind == IfKind.Mgmt && pd.Os == Os.NxOs ? "mgmt0" : n.Remote.Name)}\n");
                sb.Append($"Holdtime: {150 + (c.Net.ConvergeCount % 30)} sec\n\nVersion:\n");
                sb.Append(pd.Os == Os.NxOs ? $"Cisco Nexus Operating System (NX-OS) Software, Version {pd.P.SwVersion}\n" : $"Cisco IOS Software [IOSXE], {IosShow.ImageLine(pd)}\nTechnical Support: http://www.cisco.com/techsupport\nCopyright (c) 1986-2025 by Cisco Systems, Inc.\nCompiled Thu 10-Jul-25 04:12 by mcpre\n");
                sb.Append($"\nAdvertisement Version: 2\n\nNative VLAN: {(n.NativeVlan == 0 ? 1 : n.NativeVlan)}\nDuplex: full\n");
                if (n.MgmtIp != null) sb.Append($"\nMgmt address(es):\n    IPv4 Address: {n.MgmtIp}\n");
                sb.Append('\n');
            }
            c.W(sb.ToString());
            return;
        }
        sb.Append("Capability Codes: R - Router, T - Trans-Bridge, B - Source-Route-Bridge\n                  S - Switch, H - Host, I - IGMP, r - Repeater,\n                  V - VoIP-Phone, D - Remotely-Managed-Device,\n                  s - Supports-STP-Dispute\n\n");
        sb.Append("Device-ID          Local Intrfce  Hldtme Capability  Platform      Port ID\n");
        foreach (var n in list)
        {
            var pd = n.Dev;
            var id = DevId(pd);
            if (id.Length > 19) sb.Append(id).Append('\n').Append(new string(' ', 20));
            else sb.Append(Pad(id, 20));
            var plat = pd.Os == Os.NxOs ? pd.P.Pid : pd.P.CdpPlatform;
            if (plat.Length > 13) plat = plat[..13];
            var cap = pd.Os == Os.NxOs ? "R S I s" : pd.P.IsSwitch ? (pd.Routing ? "R S I" : "S I") : "R I";
            sb.Append($"{Pad(n.Local.Kind == IfKind.Mgmt ? "mgmt0" : n.Local.Short, 15)}{Pad((150 + (c.Net.ConvergeCount + n.Local.PortIndex) % 30).ToString(), 7)}{Pad(cap, 12)}{Pad(plat, 14)}{(n.Remote.Kind == IfKind.Mgmt && pd.Os == Os.NxOs ? "mgmt0" : n.Remote.Short)}\n");
        }
        sb.Append($"\nTotal entries displayed: {list.Count}\n");
        c.W(sb.ToString());
    }

    static string DevId(Device pd) => pd.Os == Os.NxOs ? $"{pd.Hostname}({pd.Serial})" : pd.Fqdn;

    static string CapWords(Device pd) => pd.Os == Os.NxOs ? "Router Switch IGMP Filtering Supports-STP-Dispute" : pd.P.IsSwitch ? "Router Switch IGMP" : "Router Source-Route-Bridge";

    static void Lldp(CmdCtx c)
    {
        var d = c.Dev;
        var sb = new StringBuilder("Capability codes:\n  (R) Router, (B) Bridge, (T) Telephone, (C) DOCSIS Cable Device\n  (W) WLAN Access Point, (P) Repeater, (S) Station, (O) Other\n");
        sb.Append("Device ID            Local Intf      Hold-time  Capability  Port ID  \n");
        foreach (var n in d.Op.Lldp.OrderBy(n => IosRun.SortKey(n.Local)))
        {
            var id = n.Dev.Hostname;
            if (id.Length > 20) id = id[..20];
            sb.Append($"{Pad(id, 21)}{Pad(n.Local.Kind == IfKind.Mgmt ? "mgmt0" : n.Local.Short, 16)}{Pad("120", 11)}{Pad(n.Dev.P.IsSwitch ? "BR" : "R", 12)}{n.Remote.Short}\n");
        }
        sb.Append($"Total entries displayed: {d.Op.Lldp.Count}\n");
        c.W(sb.ToString());
    }
}
