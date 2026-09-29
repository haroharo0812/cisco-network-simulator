using System.Text;

namespace CiscoSim.Engine;

public static partial class IosShow
{
    // ======================= スパニングツリー =======================
    static string StpProto(Device d) => d.Cfg.StpMode == "rapid-pvst" ? "rstp" : d.Cfg.StpMode == "mst" ? "mstp" : "ieee";
    static Mac BidMac(ulong bid) => new(bid & 0xFFFFFFFFFFFF);
    static int BidPrio(ulong bid) => (int)(bid >> 48);

    static IEnumerable<Iface> StpPorts(Device d, int v) =>
        Network.L2Ports(d).Where(p => p.Op.Stp.ContainsKey(v)).OrderBy(p => p.Kind == IfKind.PortChannel ? 1 : 0).ThenBy(p => p.Type.Order).ThenBy(IosRun.SortKey);

    public static void Stp(CmdCtx c)
    {
        var d = c.Dev;
        if (!d.IsSwitch) { c.Wl("No spanning tree instance exists."); return; }
        var want = c.A.Vlans("v");
        var sb = new StringBuilder();
        var vlans = d.Op.Stp.Keys.OrderBy(v => v).Where(v => want == null || want.Contains(v)).ToList();
        if (vlans.Count == 0)
        {
            if (want != null) { foreach (var v in want.Items()) sb.Append($"Spanning tree instance(s) for vlan {v} does not exist.\n"); c.W(sb.ToString()); }
            else c.Wl("No spanning tree instance exists.");
            return;
        }
        foreach (var v in vlans)
        {
            var br = d.Op.Stp[v];
            sb.Append($"\nVLAN{v:D4}\n  Spanning tree enabled protocol {StpProto(d)}\n");
            sb.Append($"  Root ID    Priority    {BidPrio(br.RootBid)}\n             Address     {BidMac(br.RootBid)}\n");
            if (br.IsRoot) sb.Append("             This bridge is the root\n");
            else
            {
                sb.Append($"             Cost        {br.RootCost}\n");
                sb.Append($"             Port        {Network.PortNumber(br.RootPort)} ({br.RootPort.Name})\n");
            }
            sb.Append("             Hello Time   2 sec  Max Age 20 sec  Forward Delay 15 sec\n\n");
            var bp = Network.BridgePriority(d, v);
            sb.Append($"  Bridge ID  Priority    {bp,-5}  (priority {bp - v} sys-id-ext {v})\n             Address     {d.BaseMac}\n");
            sb.Append("             Hello Time   2 sec  Max Age 20 sec  Forward Delay 15 sec\n             Aging Time  300 sec\n\n");
            sb.Append("Interface           Role Sts Cost      Prio.Nbr Type\n------------------- ---- --- --------- -------- --------------------------------\n");
            foreach (var p in StpPorts(d, v))
            {
                var s = p.Op.Stp[v];
                var sts = s.State == "BKN" ? "BKN*" : s.State;
                sb.Append($"{Pad(p.Short, 20)}{Pad(s.Role, 5)}{Pad(sts, 4)}{Pad(s.Cost.ToString(), 10)}{Pad($"{s.Priority}.{s.Number}", 9)}{s.Type}\n");
            }
        }
        sb.Append('\n');
        c.W(sb.ToString());
    }

    public static void StpDetail(CmdCtx c)
    {
        var d = c.Dev;
        var want = c.A.Vlans("v");
        var sb = new StringBuilder();
        foreach (var v in d.Op.Stp.Keys.OrderBy(v => v).Where(v => want == null || want.Contains(v)))
        {
            var br = d.Op.Stp[v];
            var bp = Network.BridgePriority(d, v);
            sb.Append($" VLAN{v:D4} is executing the {StpProto(d)} compatible Spanning Tree protocol\n");
            sb.Append($"  Bridge Identifier has priority {bp - v}, sysid {v}, address {d.BaseMac}\n");
            sb.Append("  Configured hello time 2, max age 20, forward delay 15, transmit hold-count 6\n");
            if (br.IsRoot) sb.Append("  We are the root of the spanning tree\n");
            else sb.Append($"  Current root has priority {BidPrio(br.RootBid)}, address {BidMac(br.RootBid)}\n  Root port is {Network.PortNumber(br.RootPort)} ({br.RootPort.Name}), cost of root path is {br.RootCost}\n");
            sb.Append("  Topology change flag not set, detected flag not set\n");
            sb.Append($"  Number of topology changes {3 + H(d.Name + v) % 20} last change occurred {Age(c.Net.Now - d.BootTime.AddMinutes(5))} ago\n");
            sb.Append("  Times:  hold 1, topology change 35, notification 2\n          hello 2, max age 20, forward delay 15\n  Timers: hello 0, topology change 0, notification 0, aging 300\n\n");
            foreach (var p in StpPorts(d, v))
            {
                var s = p.Op.Stp[v];
                var roleWord = s.Role switch { "Root" => "root", "Desg" => "designated", "Altn" => "alternate", "Back" => "backup", _ => "designated" };
                var stWord = s.State switch { "FWD" => "forwarding", "BLK" => "blocking", _ => "broken" };
                sb.Append($" Port {s.Number} ({p.Name}) of VLAN{v:D4} is {roleWord} {stWord}\n");
                sb.Append($"   Port path cost {s.Cost}, Port priority {s.Priority}, Port Identifier {s.Priority}.{s.Number}.\n");
                sb.Append($"   Designated root has priority {BidPrio(s.DesignatedRootBid)}, address {BidMac(s.DesignatedRootBid)}\n");
                sb.Append($"   Designated bridge has priority {BidPrio(s.DesignatedBridgeBid)}, address {BidMac(s.DesignatedBridgeBid)}\n");
                sb.Append($"   Designated port id is {s.Priority}.{s.Number}, designated path cost {s.DesignatedCost}\n");
                sb.Append("   Timers: message age 0, forward delay 0, hold 0\n");
                sb.Append($"   Number of transitions to forwarding state: {(s.State == "FWD" ? 1 : 0)}\n");
                sb.Append(s.Edge ? "   The port is in the portfast edge mode\n" : "");
                sb.Append("   Link type is point-to-point by default\n");
                var sent = (long)(c.Net.Now - d.BootTime).TotalSeconds / 2;
                sb.Append(s.Role == "Desg" ? $"   BPDU: sent {sent}, received {(s.Edge ? 0 : 1)}\n\n" : $"   BPDU: sent 3, received {sent}\n\n");
            }
        }
        c.W(sb.ToString());
    }

    public static void StpSummary(CmdCtx c)
    {
        var d = c.Dev;
        var cfg = d.Cfg;
        var roots = d.Op.Stp.Where(kv => kv.Value.IsRoot).Select(kv => $"VLAN{kv.Key:D4}").ToList();
        var sb = new StringBuilder();
        sb.Append($"Switch is in {cfg.StpMode} mode\n");
        sb.Append($"Root bridge for: {(roots.Count == 0 ? "none" : string.Join(", ", roots))}\n");
        sb.Append("Extended system ID                      is enabled\n");
        sb.Append($"Portfast Default                        is {(cfg.StpPortfastDefault ? "enabled" : "disabled")}\n");
        sb.Append($"PortFast BPDU Guard Default            is {(cfg.StpBpduguardDefault ? "enabled" : "disabled")}\n");
        sb.Append($"Portfast BPDU Filter Default           is {(cfg.StpBpdufilterDefault ? "enabled" : "disabled")}\n");
        sb.Append($"Loopguard Default                      is {(cfg.StpLoopguardDefault ? "enabled" : "disabled")}\n");
        sb.Append($"EtherChannel misconfig guard            is {(cfg.StpEtherchannelGuard ? "enabled" : "disabled")}\n");
        sb.Append("UplinkFast                              is disabled\nBackboneFast                            is disabled\n");
        sb.Append($"Configured Pathcost method used is {(cfg.StpPathcostLong ? "long" : "short")}\n\n");
        sb.Append("Name                   Blocking Listening Learning Forwarding STP Active\n---------------------- -------- --------- -------- ---------- ----------\n");
        int tb = 0, tf = 0;
        foreach (var v in d.Op.Stp.Keys.OrderBy(x => x))
        {
            var ps = StpPorts(d, v).Select(p => p.Op.Stp[v]).ToList();
            int blk = ps.Count(s => s.State is "BLK" or "BKN"), fwd = ps.Count(s => s.State == "FWD");
            tb += blk; tf += fwd;
            if (!c.A.Has("totals")) sb.Append($"{Pad($"VLAN{v:D4}", 22)}{RPad(blk, 9)}{RPad(0, 10)}{RPad(0, 9)}{RPad(fwd, 11)}{RPad(blk + fwd, 11)}\n");
        }
        sb.Append("---------------------- -------- --------- -------- ---------- ----------\n");
        sb.Append($"{Pad($"{d.Op.Stp.Count} vlan{(d.Op.Stp.Count == 1 ? "" : "s")}", 22)}{RPad(tb, 9)}{RPad(0, 10)}{RPad(0, 9)}{RPad(tf, 11)}{RPad(tb + tf, 11)}\n");
        c.W(sb.ToString());
    }

    public static void StpRoot(CmdCtx c)
    {
        var d = c.Dev;
        var sb = new StringBuilder("\n                                        Root    Hello Max Fwd\nVlan                   Root ID          Cost    Time  Age Dly  Root Port\n---------------- -------------------- --------- ----- --- ---  ------------\n");
        foreach (var (v, br) in d.Op.Stp.OrderBy(kv => kv.Key))
            sb.Append($"{Pad($"VLAN{v:D4}", 17)}{Pad($"{BidPrio(br.RootBid)} {BidMac(br.RootBid)}", 21)}{RPad(br.RootCost, 9)}{RPad(2, 6)}{RPad(20, 4)}{RPad(15, 4)}  {br.RootPort?.Short}\n");
        c.W(sb.ToString());
    }

    public static void StpBridge(CmdCtx c)
    {
        var d = c.Dev;
        var sb = new StringBuilder("\n                                                   Hello  Max  Fwd\nVlan                         Bridge ID              Time  Age  Dly  Protocol\n---------------- --------------------------------- -----  ---  ---  --------\n");
        foreach (var v in d.Op.Stp.Keys.OrderBy(x => x))
        {
            var bp = Network.BridgePriority(d, v);
            sb.Append($"{Pad($"VLAN{v:D4}", 17)}{Pad($"{bp} ({bp - v},{v,4}) {d.BaseMac}", 34)}{RPad(2, 4)}{RPad(20, 5)}{RPad(15, 5)}  {StpProto(d)}\n");
        }
        c.W(sb.ToString());
    }

    public static void StpIf(CmdCtx c)
    {
        var d = c.Dev;
        var i = IosCli.IfOf(d, c.A.If("if"));
        if (i == null) return;
        var p = i.Op.BundledIn ?? i;
        if (p.Op.Stp.Count == 0) { c.Wl("no spanning tree info available for " + i.Name); return; }
        var sb = new StringBuilder("\nVlan                Role Sts Cost      Prio.Nbr Type\n------------------- ---- --- --------- -------- --------------------------------\n");
        foreach (var (v, s) in p.Op.Stp.OrderBy(kv => kv.Key))
            sb.Append($"{Pad($"VLAN{v:D4}", 20)}{Pad(s.Role, 5)}{Pad(s.State == "BKN" ? "BKN*" : s.State, 4)}{Pad(s.Cost.ToString(), 10)}{Pad($"{s.Priority}.{s.Number}", 9)}{s.Type}\n");
        c.W(sb.ToString());
    }

    public static void StpBlocked(CmdCtx c)
    {
        var d = c.Dev;
        var sb = new StringBuilder("\nName                 Blocked Interfaces List\n-------------------- ------------------------------------\n");
        int n = 0;
        foreach (var (v, _) in d.Op.Stp.OrderBy(kv => kv.Key))
        {
            var blk = StpPorts(d, v).Where(p => p.Op.Stp[v].State is "BLK" or "BKN").Select(p => p.Short).ToList();
            if (blk.Count == 0) continue;
            n += blk.Count;
            sb.Append($"{Pad($"VLAN{v:D4}", 21)}{string.Join(", ", blk)}\n");
        }
        sb.Append($"\nNumber of blocked ports (segments) in the system : {n}\n");
        c.W(sb.ToString());
    }

    public static void StpInconsistent(CmdCtx c)
    {
        var d = c.Dev;
        var sb = new StringBuilder("\nName                 Interface                Inconsistency\n-------------------- ------------------------ ------------------\n");
        int n = 0;
        foreach (var (v, _) in d.Op.Stp.OrderBy(kv => kv.Key))
            foreach (var p in StpPorts(d, v).Where(p => p.Op.Stp[v].Inconsistent != null))
            {
                n++;
                var w = p.Op.Stp[v].Inconsistent switch { "*PVID_Inc" => "Port VLAN ID Mismatch", "*ROOT_Inc" => "Root Inconsistent", _ => "Type Inconsistent" };
                sb.Append($"{Pad($"VLAN{v:D4}", 21)}{Pad(p.Name, 25)}{w}\n");
            }
        sb.Append($"\nNumber of inconsistent ports (segments) in the system : {n}\n");
        c.W(sb.ToString());
    }

    // ======================= EtherChannel / LACP =======================
    static readonly string EcFlags = "Flags:  D - down        P - bundled in port-channel\n        I - stand-alone s - suspended\n        H - Hot-standby (LACP only)\n        R - Layer3      S - Layer2\n        U - in use      f - failed to allocate aggregator\n\n        M - not in use, minimum links not met\n        u - unsuitable for bundling\n        w - waiting to be aggregated\n        d - default port\n\n        A - formed by Auto LAG\n\n";

    static string ProtoOf(Iface po)
    {
        var m = po.Op.Members.Select(x => x.Cfg.ChannelMode).FirstOrDefault();
        return m is ChMode.Active or ChMode.Passive ? "LACP" : m is ChMode.Desirable or ChMode.Auto ? "PAgP" : "-";
    }

    public static void EcSummary(CmdCtx c)
    {
        var d = c.Dev;
        int? n = c.A.IntOpt("n");
        var pos = d.Live.Where(i => i.Kind == IfKind.PortChannel && (n == null || i.Num == n.ToString())).OrderBy(IosRun.SortKey).ToList();
        var sb = new StringBuilder(EcFlags);
        sb.Append($"\nNumber of channel-groups in use: {pos.Count}\nNumber of aggregators:           {pos.Count}\n\n");
        sb.Append("Group  Port-channel  Protocol    Ports\n------+-------------+-----------+-----------------------------------------------\n");
        foreach (var po in pos)
        {
            var flag = (po.IsSwitchport ? "S" : "R") + (po.Op.PhyUp ? "U" : "D");
            var members = string.Join("  ", po.Op.Members.OrderBy(IosRun.SortKey).Select(m => $"{m.Short}({(m.ErrDisabled != null || !m.Op.PhyUp ? 'D' : m.Op.ChFlag)})"));
            sb.Append($"{Pad(po.Num, 7)}{Pad($"{po.Short}({flag})", 14)}{Pad(ProtoOf(po), 12)}{members}\n");
        }
        sb.Append('\n');
        c.W(sb.ToString());
    }

    public static void EcDetail(CmdCtx c)
    {
        var d = c.Dev;
        int? n = c.A.IntOpt("n");
        var sb = new StringBuilder();
        foreach (var po in d.Live.Where(i => i.Kind == IfKind.PortChannel && (n == null || i.Num == n.ToString())).OrderBy(IosRun.SortKey))
        {
            sb.Append($"Group state = {(po.IsSwitchport ? "L2" : "L3")} \nPorts: {po.Op.Members.Count}   Maxports = 8\nPort-channels: 1 Max Port-channels = 1\nProtocol:   {ProtoOf(po)}\nMinimum Links: 0\n\n");
            sb.Append("                Ports in the group:\n                -------------------\n");
            foreach (var m in po.Op.Members.OrderBy(IosRun.SortKey))
            {
                var mode = m.Cfg.ChannelMode.ToString();
                sb.Append($"Port: {m.Short}\n------------\n\nPort state    = {(m.Op.Bundled ? "Up Mstr Assoc In-Bndl" : m.Op.PhyUp ? "Up Mstr In-Bndl".Replace("In-Bndl", "Not-Bndl") : "Down Not-Bndl")} \nChannel group = {po.Num}           Mode = {mode}          Gcchange = -\nPort-channel  = {(m.Op.Bundled ? po.Short : "null")}           GC   =   -             Pseudo port-channel = {po.Short}\nPort index    = 0           Load = 0x00           Protocol =   {ProtoOf(po)}\n\n");
                if (m.Op.ChReason != null && !m.Op.Bundled) sb.Append($"  (シミュレーター注記: {m.Op.ChReason})\n\n");
            }
            sb.Append($"                Port-channels in the group:\n                ---------------------------\n\nPort-channel: {po.Short}    ({(ProtoOf(po) == "LACP" ? "Primary Aggregator" : "")})\n\n------------\n\nAge of the Port-channel   = {PoAge(po, c.Net)}\nLogical slot/port   = 9/{po.Num}          Number of ports = {po.Op.Members.Count(m => m.Op.Bundled)}\nHotStandBy port = null \nPort state          = Port-channel Ag-{(po.Op.PhyUp ? "Inuse" : "Not-Inuse")} \nProtocol            =   {ProtoOf(po)}\nPort security       = Disabled\n\n");
        }
        c.W(sb.ToString());
    }

    public static void EcLoadBalance(CmdCtx c)
    {
        var m = c.Dev.Cfg.PortChannelLoadBalance ?? "src-dst-ip";
        c.W($"EtherChannel Load-Balancing Configuration:\n        {m}\n\nEtherChannel Load-Balancing Addresses Used Per-Protocol:\nNon-IP: {(m.Contains("mac") ? m.Replace("-ip", "-mac") : "Source XOR Destination MAC address")}\n  IPv4: {(m == "src-dst-ip" ? "Source XOR Destination IP address" : m)}\n  IPv6: Source XOR Destination IP address\n\n");
    }

    public static void LacpNeighbor(CmdCtx c)
    {
        var d = c.Dev;
        int? n = c.A.IntOpt("n");
        var sb = new StringBuilder("Flags:  S - Device is requesting Slow LACPDUs \n        F - Device is requesting Fast LACPDUs\n        A - Device is in Active mode       P - Device is in Passive mode     \n\n");
        foreach (var po in d.Live.Where(i => i.Kind == IfKind.PortChannel && ProtoOf(i) == "LACP" && (n == null || i.Num == n.ToString())).OrderBy(IosRun.SortKey))
        {
            sb.Append($"Channel group {po.Num} neighbors\n\n");
            sb.Append("                  LACP port                        Admin  Oper   Port    Port\nPort      Flags   Priority  Dev ID          Age    key    Key    Number  State\n");
            foreach (var m in po.Op.Members.Where(m => m.Op.PhyUp).OrderBy(IosRun.SortKey))
            {
                var peer = m.PeerIface;
                var mode = peer.Dev.IsHost ? ChMode.Active : peer.Cfg.ChannelMode;
                if (mode is not (ChMode.Active or ChMode.Passive)) continue;
                var pdev = peer.Dev.Os == Os.NxOs && peer.Op.BundledIn?.Cfg.Vpc != null ? VpcSysMac(peer.Dev) : peer.Dev.BaseMac;
                var flags = (peer.Cfg.LacpRateFast ? "F" : "S") + (mode == ChMode.Active ? "A" : "P");
                int key = peer.Dev.IsHost ? 0x9 : int.Parse(peer.Op.BundledIn?.Num ?? peer.Cfg.ChannelGroup?.ToString() ?? "0");
                sb.Append($"{Pad(m.Short, 10)}{Pad(flags, 8)}{Pad((peer.Cfg.LacpPortPriority ?? 32768).ToString(), 10)}{Pad(pdev.ToString(), 16)}{RPad((H(m.Name) % 25) + "s", 4)}    0x0    0x{key:X}    0x{Network.PortNumber(peer):X}   0x3D\n");
            }
            sb.Append('\n');
        }
        c.W(sb.ToString());
    }

    public static Mac VpcSysMac(Device nx) => new(0x002304EEBE00UL | (ulong)(uint)((nx.Cfg.VpcDomain?.Id ?? 0) & 0xFF));

    public static void LacpSysId(CmdCtx c) => c.Wl($"{c.Dev.Cfg.LacpSystemPriority ?? 32768}, {c.Dev.BaseMac}");

    public static void LacpInternal(CmdCtx c)
    {
        var d = c.Dev;
        var sb = new StringBuilder("Flags:  S - Device is requesting Slow LACPDUs \n        F - Device is requesting Fast LACPDUs\n        A - Device is in Active mode       P - Device is in Passive mode     \n\n");
        foreach (var po in d.Live.Where(i => i.Kind == IfKind.PortChannel && ProtoOf(i) == "LACP").OrderBy(IosRun.SortKey))
        {
            sb.Append($"Channel group {po.Num}\n                            LACP port     Admin     Oper    Port        Port\nPort      Flags   State     Priority      Key       Key     Number      State\n");
            foreach (var m in po.Op.Members.OrderBy(IosRun.SortKey))
                sb.Append($"{Pad(m.Short, 10)}{Pad((m.Cfg.LacpRateFast ? "F" : "S") + (m.Cfg.ChannelMode == ChMode.Active ? "A" : "P"), 8)}{Pad(m.Op.Bundled ? "bndl" : m.Op.ChFlag == 's' ? "susp" : m.Op.PhyUp ? "indep" : "down", 10)}{Pad((m.Cfg.LacpPortPriority ?? 32768).ToString(), 14)}{Pad("0x" + int.Parse(po.Num).ToString("X"), 10)}{Pad("0x" + int.Parse(po.Num).ToString("X"), 8)}{Pad("0x" + Network.PortNumber(m).ToString("X"), 12)}0x3D\n");
            sb.Append('\n');
        }
        c.W(sb.ToString());
    }

    public static void PagpNeighbor(CmdCtx c)
    {
        var d = c.Dev;
        var sb = new StringBuilder("Flags:  S - Device is sending Slow hello.  C - Device is in Consistent state.\n        A - Device is in Auto mode.        P - Device learns on physical port.\n\n");
        foreach (var po in d.Live.Where(i => i.Kind == IfKind.PortChannel && ProtoOf(i) == "PAgP").OrderBy(IosRun.SortKey))
        {
            sb.Append($"Channel group {po.Num} neighbors\n          Partner              Partner          Partner         Partner Group\nPort      Name                 Device ID        Port       Age  Flags   Cap.\n");
            foreach (var m in po.Op.Members.Where(m => m.Op.PhyUp && m.Op.Bundled).OrderBy(IosRun.SortKey))
                sb.Append($"{Pad(m.Short, 10)}{Pad(m.PeerIface.Dev.Hostname, 21)}{Pad(m.PeerIface.Dev.BaseMac.ToString(), 17)}{Pad(m.PeerIface.Short, 11)}{RPad((H(m.Name) % 25) + "s", 4)}  SC      {int.Parse(po.Num) * 65536 + 1:X}\n");
        }
        c.W(sb.ToString());
    }

    // ======================= CDP / LLDP =======================
    const string CdpLegend = "Capability Codes: R - Router, T - Trans Bridge, B - Source Route Bridge\n                  S - Switch, H - Host, I - IGMP, r - Repeater, P - Phone, \n                  D - Remote, C - CVTA, M - Two-port Mac Relay \n\n";

    static int Holdtime(CdpNbr n, Network net) => n.Local.Dev.Cfg.CdpHoldtime - (int)((net.Now.Second + H(n.Local.Name)) % 60);

    public static void Cdp(CmdCtx c)
    {
        var d = c.Dev;
        if (!d.Cfg.CdpRun) { c.Wl("% CDP is not enabled"); return; }
        c.W($"Global CDP information:\n\tSending CDP packets every {d.Cfg.CdpTimer} seconds\n\tSending a holdtime value of {d.Cfg.CdpHoldtime} seconds\n\tSending CDPv2 advertisements is  enabled\n");
    }

    public static void CdpNeighbors(CmdCtx c)
    {
        var d = c.Dev;
        if (!d.Cfg.CdpRun) { c.Wl("% CDP is not enabled"); return; }
        var one = c.A.If("if");
        var list = d.Op.Cdp.Where(n => one == null || n.Local.Name == one.Canonical).OrderBy(n => n.Dev.Hostname).ThenBy(n => n.Local.Type.Order).ThenBy(n => IosRun.SortKey(n.Local)).ToList();
        if (c.A.Has("detail")) { c.W(CdpDetail(list, c.Net)); return; }
        var sb = new StringBuilder(CdpLegend);
        sb.Append("Device ID        Local Intrfce     Holdtme    Capability  Platform  Port ID\n");
        foreach (var n in list)
        {
            var id = n.Dev.Fqdn;
            if (id.Length > 16) { sb.Append(id).Append('\n'); id = ""; }
            sb.Append($"{Pad(id, 17)}{Pad(n.Local.CdpShort, 18)}{Pad(Holdtime(n, c.Net).ToString(), 3)}{RPad(n.Capab, 18)}  {Pad(n.Dev.P.CdpPlatform, 9)} {n.Remote.CdpShort}\n");
        }
        sb.Append($"\nTotal cdp entries displayed : {list.Count}\n");
        c.W(sb.ToString());
    }

    static string CdpDetail(IEnumerable<CdpNbr> list, Network net)
    {
        var sb = new StringBuilder();
        int n = 0;
        foreach (var x in list)
        {
            n++;
            var pd = x.Dev;
            sb.Append("-------------------------\n");
            sb.Append($"Device ID: {pd.Fqdn}\nEntry address(es): \n");
            if (x.MgmtIp != null) sb.Append($"  IP address: {x.MgmtIp}\n");
            var caps = string.Join(" ", x.Capab.Split(' ').Select(k => k switch { "R" => "Router", "S" => "Switch", "I" => "IGMP", "s" => "Supports-STP-Dispute", _ => k }));
            sb.Append($"Platform: {(pd.Os == Os.NxOs ? "N9K-C93180YC-FX3" : "cisco " + pd.P.CdpPlatform)},  Capabilities: {caps} \n");
            sb.Append($"Interface: {x.Local.Name},  Port ID (outgoing port): {x.Remote.Name}\n");
            sb.Append($"Holdtime : {Holdtime(x, net)} sec\n\nVersion :\n");
            if (pd.Os == Os.NxOs) sb.Append($"Cisco Nexus Operating System (NX-OS) Software, Version {pd.P.SwVersion}\n");
            else sb.Append($"Cisco IOS Software [IOSXE], {ImageLine(pd)}\nTechnical Support: http://www.cisco.com/techsupport\nCopyright (c) 1986-2025 by Cisco Systems, Inc.\nCompiled Thu 10-Jul-25 04:12 by mcpre\n");
            sb.Append($"\nadvertisement version: 2\n");
            if (pd.IsSwitch && pd.Os == Os.IosXe) sb.Append($"VTP Management Domain: '{pd.Cfg.VtpDomain}'\n");
            if (x.Remote.IsSwitchport || x.Remote.Op.BundledIn?.IsSwitchport == true) sb.Append($"Native VLAN: {x.NativeVlan}\n");
            sb.Append($"Duplex: {x.Duplex ?? "full"}\n");
            if (x.MgmtIp != null) sb.Append($"Management address(es): \n  IP address: {x.MgmtIp}\n");
            sb.Append('\n');
        }
        sb.Append($"\nTotal cdp entries displayed : {n}\n");
        return sb.ToString();
    }

    public static void CdpEntry(CmdCtx c)
    {
        var name = c.A.Str("name");
        var list = c.Dev.Op.Cdp.Where(n => name == null || n.Dev.Hostname.Equals(name, StringComparison.OrdinalIgnoreCase) || n.Dev.Fqdn.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
        c.W(CdpDetail(list, c.Net).Replace("\nTotal cdp entries displayed : " + list.Count + "\n", ""));
    }

    public static void CdpInterface(CmdCtx c)
    {
        var d = c.Dev;
        var one = c.A.If("if");
        var sb = new StringBuilder();
        foreach (var i in ShowOrder(d).Where(i => i.Kind is IfKind.Physical or IfKind.Mgmt && (one == null || i.Name == one.Canonical)))
        {
            if (!i.Cfg.CdpEnable) continue;
            var st = LineState(i, out var proto, out _);
            sb.Append($"{i.Name} is {st}, line protocol is {proto}\n  Encapsulation ARPA\n  Sending CDP packets every {d.Cfg.CdpTimer} seconds\n  Holdtime is {d.Cfg.CdpHoldtime} seconds\n");
        }
        sb.Append($"\n cdp enabled interfaces : {d.Live.Count(i => i.Kind is IfKind.Physical or IfKind.Mgmt && i.Cfg.CdpEnable)}\n interfaces up          : {d.Live.Count(i => i.Kind is IfKind.Physical && i.Op.PhyUp)}\n interfaces down        : {d.Live.Count(i => i.Kind is IfKind.Physical && !i.Op.PhyUp)}\n");
        c.W(sb.ToString());
    }

    public static void Lldp(CmdCtx c)
    {
        var d = c.Dev;
        if (!d.Cfg.LldpRun) { c.Wl("% LLDP is not enabled"); return; }
        c.W("\nGlobal LLDP Information:\n    Status: ACTIVE\n    LLDP advertisements are sent every 30 seconds\n    LLDP hold time advertised is 120 seconds\n    LLDP interface reinitialisation delay is 2 seconds\n");
    }

    public static void LldpNeighbors(CmdCtx c)
    {
        var d = c.Dev;
        if (!d.Cfg.LldpRun) { c.Wl("% LLDP is not enabled"); return; }
        var one = c.A.If("if");
        var list = d.Op.Lldp.Where(n => one == null || n.Local.Name == one.Canonical).OrderBy(n => n.Dev.Hostname).ToList();
        var sb = new StringBuilder("\nCapability codes:\n    (R) Router, (B) Bridge, (T) Telephone, (C) DOCSIS Cable Device\n    (W) WLAN Access Point, (P) Repeater, (S) Station, (O) Other\n\n");
        if (c.A.Has("detail") || c.A.Has("entry"))
        {
            foreach (var n in list)
            {
                sb.Append("------------------------------------------------\n");
                sb.Append($"Local Intf: {n.Local.Short}\nChassis id: {n.Dev.BaseMac}\nPort id: {n.Remote.Short}\nPort Description: {n.Remote.Cfg.Description ?? n.Remote.Name}\nSystem Name: {n.Dev.Fqdn}\n\nSystem Description: \n");
                sb.Append(n.Dev.Os == Os.NxOs ? $"Cisco Nexus Operating System (NX-OS) Software {n.Dev.P.SwVersion}\n" : $"Cisco IOS Software [IOSXE], {ImageLine(n.Dev)}\nTechnical Support: http://www.cisco.com/techsupport\nCopyright (c) 1986-2025 by Cisco Systems, Inc.\nCompiled Thu 10-Jul-25 04:12 by mcpre\n");
                sb.Append($"\nTime remaining: {90 + H(n.Local.Name) % 30} seconds\nSystem Capabilities: B,R\nEnabled Capabilities: {(n.Dev.P.IsSwitch ? (n.Dev.Routing ? "B,R" : "B") : "R")}\nManagement Addresses:\n    IP: {n.MgmtIp}\nAuto Negotiation - not supported\nPhysical media capabilities - not advertised\nMedia Attachment Unit type - not advertised\nVlan ID: - not advertised\n\n");
            }
            sb.Append($"\nTotal entries displayed: {list.Count}\n");
            c.W(sb.ToString());
            return;
        }
        sb.Append("Device ID           Local Intf     Hold-time  Capability      Port ID\n");
        foreach (var n in list)
            sb.Append($"{Pad(Trunc(n.Dev.Hostname, 20), 20)}{Pad(n.Local.Short, 15)}{Pad("120", 11)}{Pad(n.Dev.P.IsSwitch ? (n.Dev.Routing ? "B,R" : "B") : "R", 16)}{n.Remote.Short}\n");
        sb.Append($"\nTotal entries displayed: {list.Count}\n");
        c.W(sb.ToString());
    }

    // ======================= MAC アドレス・テーブル =======================
    static readonly string[] CpuMacs = { "0100.0ccc.cccc", "0100.0ccc.cccd", "0180.c200.0000", "0180.c200.0001", "0180.c200.0002", "0180.c200.0003", "0180.c200.0004", "0180.c200.0005", "0180.c200.0006", "0180.c200.0007", "0180.c200.0008", "0180.c200.0009", "0180.c200.000a", "0180.c200.000b", "0180.c200.000c", "0180.c200.000d", "0180.c200.000e", "0180.c200.000f", "0180.c200.0010", "0180.c200.0021", "ffff.ffff.ffff" };

    static IEnumerable<(int Vlan, Mac Mac, string Type, string Port)> MacRows(Device d)
    {
        // SVI・HSRP の仮想 MAC(自分のもの)
        foreach (var i in d.Live.Where(i => i.Kind == IfKind.Svi && !i.AdminDown))
        {
            yield return (int.Parse(i.Num), i.Mac, "STATIC", i.Short);
            foreach (var h in d.Op.Hsrp.Where(h => h.Iface == i && h.State == "Active")) yield return (int.Parse(i.Num), h.VMac, "STATIC", i.Short);
        }
        // ポート・セキュリティの MAC
        foreach (var p in d.Live.Where(p => p.Cfg.PortSecurity && p.IsSwitchport))
            foreach (var m in p.Cfg.PsMacs.Select(x => x.Mac).Concat(p.PsLearned)) yield return (p.Cfg.AccessVlan, m, "STATIC", p.Short);
        foreach (var e in d.St.MacTable.Values)
        {
            if (e.Port == null) continue;
            if (d.Live.Any(p => p.Cfg.PortSecurity && p == e.Port && (p.Cfg.PsMacs.Any(x => x.Mac == e.Mac) || p.PsLearned.Contains(e.Mac)))) continue;
            if (d.Live.Any(i => i.Kind == IfKind.Svi && i.Mac == e.Mac)) continue;
            yield return (e.Vlan, e.Mac, e.Type, e.Port.Short);
        }
    }

    public static void MacTable(CmdCtx c)
    {
        var d = c.Dev;
        if (!d.P.IsSwitch) { c.Wl("                ^\n% Invalid input detected at '^' marker."); return; }
        int? v = c.A.IntOpt("v");
        var ifr = c.A.If("if");
        Mac? mac = c.A.HasArg("mac") ? c.A.Mac("mac") : null;
        bool dyn = c.A.Has("dynamic"), stat = c.A.Has("static"), sec = c.A.Has("secure");
        bool filtered = v != null || ifr != null || mac != null || dyn || stat || sec;
        var rows = MacRows(d).Where(r =>
            (v == null || r.Vlan == v) && (ifr == null || r.Port == IosCli.IfOf(d, ifr)?.Short) && (mac == null || r.Mac == mac) &&
            (!dyn || r.Type == "DYNAMIC") && (!stat || r.Type == "STATIC")).OrderBy(r => r.Vlan).ThenBy(r => r.Mac).ToList();
        var sb = new StringBuilder("          Mac Address Table\n-------------------------------------------\n\nVlan    Mac Address       Type        Ports\n----    -----------       --------    -----\n");
        if (!filtered) foreach (var m in CpuMacs) sb.Append($" All    {m}    STATIC      CPU\n");
        foreach (var r in rows) sb.Append($"{RPad(r.Vlan, 4)}    {r.Mac}    {Pad(r.Type, 12)}{r.Port}\n");
        sb.Append($"Total Mac Addresses for this criterion: {rows.Count + (filtered ? 0 : CpuMacs.Length)} \n");
        c.W(sb.ToString());
    }

    public static void MacCount(CmdCtx c)
    {
        var d = c.Dev;
        var rows = MacRows(d).ToList();
        var sb = new StringBuilder("\nMac Entries for Vlan All:\n---------------------------\n");
        int dyn = rows.Count(r => r.Type == "DYNAMIC"), st = rows.Count(r => r.Type != "DYNAMIC") + CpuMacs.Length;
        sb.Append($"Dynamic Address Count  : {dyn}\nStatic  Address Count  : {st}\nTotal Mac Addresses    : {dyn + st}\n\nTotal Mac Address Space Available: 32730\n\n");
        c.W(sb.ToString());
    }

    public static void MacAging(CmdCtx c)
    {
        var sb = new StringBuilder("\nGlobal Aging Time:  300\nVlan    Aging Time\n----    ----------\n");
        foreach (var v in c.Dev.Cfg.Vlans.Keys.Where(v => c.A.IntOpt("v") == null || v == c.A.IntOpt("v")).Where(v => v < 1002)) sb.Append($"{RPad(v, 4)}     300\n");
        c.W(sb.ToString());
    }

    // ======================= ARP =======================
    public static void Arp(CmdCtx c)
    {
        var d = c.Dev;
        var vrf = c.A.Str("vrf") ?? "";
        var sb = new StringBuilder("Protocol  Address          Age (min)  Hardware Addr   Type   Interface\n");
        var rows = new List<(Ip Ip, string Age, string Mac, string If)>();
        foreach (var i in d.Live.Where(i => i.Op.Up && i.Vrf == vrf && !i.IsSwitchport))
        {
            foreach (var (a, _) in i.Addresses()) rows.Add((a, "-", i.Mac.ToString(), i.Name));
            foreach (var h in d.Op.Hsrp.Where(h => h.Iface == i && h.State == "Active" && h.Vip != null)) rows.Add((h.Vip.Value, "-", h.VMac.ToString(), i.Name));
        }
        foreach (var e in d.St.Arp.Where(kv => kv.Key.Vrf == vrf).Select(kv => kv.Value))
        {
            if (rows.Any(r => r.Ip == e.Ip)) continue;
            var age = ((int)(c.Net.Now - e.Time).TotalMinutes).ToString();
            rows.Add((e.Ip, age, e.Mac == Mac.Zero ? "Incomplete" : e.Mac.ToString(), e.Mac == Mac.Zero ? "" : e.Iface?.Name ?? ""));
        }
        var ifr = c.A.If("if");
        var ipf = c.A.IpOpt("ip");
        foreach (var r in rows.OrderBy(r => r.Ip))
        {
            if (ifr != null && r.If != ifr.Canonical) continue;
            if (ipf != null && r.Ip != ipf) continue;
            sb.Append($"Internet  {Pad(r.Ip.ToString(), 16)}{RPad(r.Age, 9)}   {Pad(r.Mac, 14)}  ARPA   {r.If}\n");
        }
        c.W(sb.ToString());
    }

    // ======================= ポート・セキュリティ / err-disable =======================
    public static void PortSecurity(CmdCtx c)
    {
        var d = c.Dev;
        var ifr = c.A.If("if");
        if (ifr != null)
        {
            var i = IosCli.IfOf(d, ifr);
            if (i == null) return;
            if (c.A.Has("address")) { PortSecurityAddr(c); return; }
            var cfg = i.Cfg;
            var status = !cfg.PortSecurity ? "Secure-down" : i.ErrDisabled == "psecure-violation" ? "Secure-shutdown" : i.Op.PhyUp ? "Secure-up" : "Secure-down";
            var total = cfg.PsMacs.Count + i.PsLearned.Count;
            var sb = new StringBuilder();
            sb.Append($"Port Security              : {(cfg.PortSecurity ? "Enabled" : "Disabled")}\n");
            sb.Append($"Port Status                : {status}\n");
            sb.Append($"Violation Mode             : {char.ToUpperInvariant(cfg.PsViolation[0]) + cfg.PsViolation[1..]}\n");
            sb.Append($"Aging Time                 : {cfg.PsAgingTime ?? 0} mins\n");
            sb.Append($"Aging Type                 : {(cfg.PsAgingType == "inactivity" ? "Inactivity" : "Absolute")}\n");
            sb.Append("SecureStatic Address Aging : Disabled\n");
            sb.Append($"Maximum MAC Addresses      : {cfg.PsMax}\n");
            sb.Append($"Total MAC Addresses        : {total}\n");
            sb.Append($"Configured MAC Addresses   : {cfg.PsMacs.Count(m => !m.Sticky)}\n");
            sb.Append($"Sticky MAC Addresses       : {cfg.PsMacs.Count(m => m.Sticky)}\n");
            var last = i.PsLastViolator ?? cfg.PsMacs.Select(m => (Mac?)m.Mac).LastOrDefault() ?? (i.PsLearned.Count > 0 ? i.PsLearned[^1] : (Mac?)null);
            sb.Append($"Last Source Address:Vlan   : {(last != null ? $"{last}:{cfg.AccessVlan}" : "0000.0000.0000:0")}\n");
            sb.Append($"Security Violation Count   : {i.PsViolations}\n");
            c.W(sb.ToString());
            return;
        }
        var s2 = new StringBuilder("Secure Port  MaxSecureAddr  CurrentAddr  SecurityViolation  Security Action\n                (Count)       (Count)          (Count)\n---------------------------------------------------------------------------\n");
        foreach (var i in d.Live.Where(i => i.Cfg.PortSecurity).OrderBy(i => i.Type.Order).ThenBy(IosRun.SortKey))
            s2.Append($"{RPad(i.Short, 11)}{RPad(i.Cfg.PsMax, 15)}{RPad(i.Cfg.PsMacs.Count + i.PsLearned.Count, 13)}{RPad(i.PsViolations, 19)}{RPad(char.ToUpperInvariant(i.Cfg.PsViolation[0]) + i.Cfg.PsViolation[1..], 17)}\n");
        s2.Append("---------------------------------------------------------------------------\n");
        s2.Append($"Total Addresses in System (excluding one mac per port)     : {Math.Max(0, d.Live.Where(i => i.Cfg.PortSecurity).Sum(i => i.Cfg.PsMacs.Count + i.PsLearned.Count - 1))}\n");
        s2.Append("Max Addresses limit in System (excluding one mac per port) : 4096\n");
        c.W(s2.ToString());
    }

    public static void PortSecurityAddr(CmdCtx c)
    {
        var d = c.Dev;
        var sb = new StringBuilder("               Secure Mac Address Table\n-----------------------------------------------------------------------------\nVlan    Mac Address       Type                          Ports   Remaining Age\n                                                                   (mins)    \n----    -----------       ----                          -----   -------------\n");
        int n = 0;
        foreach (var i in d.Live.Where(i => i.Cfg.PortSecurity).OrderBy(i => i.Type.Order).ThenBy(IosRun.SortKey))
        {
            foreach (var m in i.Cfg.PsMacs) { n++; sb.Append($"{RPad(m.Vlan, 4)}    {m.Mac}    {Pad(m.Sticky ? "SecureSticky" : "SecureConfigured", 30)}{Pad(i.Short, 8)}        -\n"); }
            foreach (var m in i.PsLearned) { n++; sb.Append($"{RPad(i.Cfg.AccessVlan, 4)}    {m}    {Pad("SecureDynamic", 30)}{Pad(i.Short, 8)}        -\n"); }
        }
        sb.Append("-----------------------------------------------------------------------------\n");
        sb.Append($"Total Addresses in System (excluding one mac per port)     : {Math.Max(0, n - d.Live.Count(i => i.Cfg.PortSecurity))}\nMax Addresses limit in System (excluding one mac per port) : 4096\n");
        c.W(sb.ToString());
    }

    static readonly string[] RecoveryCauses = { "arp-inspection", "bpduguard", "channel-misconfig", "dhcp-rate-limit", "dtp-flap", "gbic-invalid", "inline-power", "l2ptguard", "link-flap", "link-monitor-failure", "loopback", "mac-limit", "pagp-flap", "port-mode-failure", "pppoe-ia-rate-limit", "psecure-violation", "security-violation", "sfp-config-mismatch", "storm-control", "udld", "psp", "dual-active-recovery", "evc-lite input mapping fa", "Recovery command: \"clear", "mrp-miscabling", "loop-detect" };

    public static void ErrRecovery(CmdCtx c)
    {
        var d = c.Dev;
        var sb = new StringBuilder("ErrDisable Reason            Timer Status\n-----------------            --------------\n");
        foreach (var r in RecoveryCauses) sb.Append($"{Pad(r, 29)}{(d.Cfg.ErrdisableCauses.Contains(r) ? "Enabled" : "Disabled")}\n");
        int interval = int.TryParse(d.Cfg.ErrdisableInterval, out var n) ? n : 300;
        sb.Append($"\nTimer interval: {interval} seconds\n\nInterfaces that will be enabled at the next timeout:\n\n");
        var pend = d.Live.Where(i => i.ErrDisabled != null && d.Cfg.ErrdisableCauses.Contains(i.ErrDisabled)).ToList();
        if (pend.Count > 0)
        {
            sb.Append("Interface       Errdisable reason       Time left(sec)\n---------       -----------------       --------------\n");
            foreach (var i in pend) sb.Append($"{Pad(i.Short, 16)}{RPad(i.ErrDisabled, 17)}{RPad(Math.Max(0, interval - (int)(c.Net.Now - i.ErrDisabledAt).TotalSeconds), 13)}\n");
        }
        c.W(sb.ToString());
    }

    public static void ErrDetect(CmdCtx c)
    {
        var sb = new StringBuilder("ErrDisable Reason            Detection    Mode\n-----------------            ---------    ----\n");
        foreach (var r in new[] { "arp-inspection", "bpduguard", "channel-misconfig (STP)", "dhcp-rate-limit", "dtp-flap", "gbic-invalid", "inline-power", "link-flap", "loopback", "pagp-flap", "port-mode-failure", "psecure-violation", "security-violation", "sfp-config-mismatch", "storm-control", "udld" })
            sb.Append($"{Pad(r, 29)}Enabled      port\n");
        c.W(sb.ToString());
    }

    // ======================= DHCP スヌーピング =======================
    public static void DhcpSnooping(CmdCtx c)
    {
        var d = c.Dev;
        var cfg = d.Cfg;
        var sb = new StringBuilder();
        sb.Append($"Switch DHCP snooping is {(cfg.DhcpSnooping ? "enabled" : "disabled")}\nSwitch DHCP gleaning is disabled\n");
        sb.Append($"DHCP snooping is configured on following VLANs:\n{(cfg.DhcpSnoopVlans.IsEmpty ? "none" : cfg.DhcpSnoopVlans.ToString())}\n");
        var oper = cfg.DhcpSnooping ? cfg.DhcpSnoopVlans.Intersect(VlanSet.Of(cfg.Vlans.Keys.ToArray())) : new VlanSet();
        sb.Append($"DHCP snooping is operational on following VLANs:\n{(oper.IsEmpty ? "none" : oper.ToString())}\n");
        sb.Append("DHCP snooping is configured on the following L3 Interfaces:\n\n");
        sb.Append($"Insertion of option 82 is {(cfg.DhcpSnoopInfoOption ? "enabled" : "disabled")}\n   circuit-id default format: vlan-mod-port\n   remote-id: {d.BaseMac} (MAC)\n");
        sb.Append("Option 82 on untrusted port is not allowed\nVerification of hwaddr field is enabled\nVerification of giaddr field is enabled\n");
        sb.Append("DHCP snooping trust/rate is configured on the following Interfaces:\n\nInterface                  Trusted    Allow option    Rate limit (pps)\n-----------------------    -------    ------------    ----------------   \n");
        foreach (var i in d.Live.Where(i => (i.Cfg.DhcpSnoopTrust || i.Cfg.DhcpSnoopRate != null) && i.IsSwitchport).OrderBy(i => i.Type.Order).ThenBy(IosRun.SortKey))
            sb.Append($"{Pad(i.Name, 27)}{Pad(i.Cfg.DhcpSnoopTrust ? "yes" : "no", 11)}{Pad(i.Cfg.DhcpSnoopTrust ? "yes" : "no", 16)}{(i.Cfg.DhcpSnoopRate?.ToString() ?? "unlimited")}\n  Custom circuit-ids:\n");
        c.W(sb.ToString());
    }

    public static void DhcpSnoopingBinding(CmdCtx c)
    {
        var d = c.Dev;
        var sb = new StringBuilder("MacAddress          IpAddress        Lease(sec)  Type           VLAN  Interface\n------------------  ---------------  ----------  -------------  ----  --------------------\n");
        foreach (var b in d.St.SnoopBindings)
            sb.Append($"{Pad(b.Mac.ToColon().ToUpperInvariant(), 20)}{Pad(b.Ip.ToString(), 17)}{Pad(b.Lease.ToString(), 12)}{Pad("dhcp-snooping", 15)}{Pad(b.Vlan.ToString(), 6)}{b.Port?.Name}\n");
        sb.Append($"Total number of bindings: {d.St.SnoopBindings.Count}\n");
        c.W(sb.ToString());
    }

    public static void DhcpSnoopingStats(CmdCtx c) =>
        c.W($" Packets Forwarded                                     = {c.Dev.St.SnoopBindings.Count * 4}\n Packets Dropped                                       = {c.Dev.St.Counters.GetValueOrDefault("snoopdrop")}\n Packets Dropped From untrusted ports                  = {c.Dev.St.Counters.GetValueOrDefault("snoopdrop")}\n");
}
