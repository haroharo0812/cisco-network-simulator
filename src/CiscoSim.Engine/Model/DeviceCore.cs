namespace CiscoSim.Engine;

/// <summary>ネットワーク機器またはホスト 1 台。</summary>
public sealed class Device
{
    public string Name;                // トポロジー上の名前(初期ホスト名)
    public Platform P;
    public Os Os => P.Os;
    public DeviceConfig Cfg = new();
    public HostConfig Host;            // Windows ホストのみ
    public string StartupText;         // startup-config(NVRAM)
    public DateTime StartupSavedAt;
    public string StartupSavedBy;
    public List<Iface> Ifaces = new();
    public Mac BaseMac;
    public string Serial;
    public bool PoweredOn = true;
    public DateTime BootTime;
    public string LastReloadReason = "Reload Command";
    public Network Net;
    public string Site;                // 本社 / DC / 大阪支店 など
    public string Role;                // 表示用の役割
    public float X, Y;                 // トポロジー図の座標(0-1)
    public bool CarrierOwned;          // 通信事業者・ISP の機器(学習者が触る想定ではない)
    public bool Hidden;                // 障害注入でだけ現れる機器(持ち込みスイッチ)。ケーブルがつながっているときだけ図に出す
    public int Index;
    public DateTime LastConfigChange;
    public string LastConfigBy = "netadmin";
    public bool ConfigDirty;           // running と startup の差

    // 収束計算をまたいで保持する状態
    public DevState St = new();
    // 収束計算の結果
    public DevOp Op = new();

    public string Hostname => Os == Os.Windows ? Name : (Cfg.Hostname ?? (Os == Os.NxOs ? "switch" : Os == Os.Asa ? "ciscoasa" : P.IsSwitch ? "Switch" : "Router"));
    public string Fqdn => Cfg.DomainName != null ? Hostname + "." + Cfg.DomainName : Hostname;
    public override string ToString() => Name;
    public bool IsSwitch => P.IsSwitch || Os == Os.NxOs;
    public bool IsHost => Os == Os.Windows;
    public bool Routing => Os switch
    {
        Os.IosXe => !P.IsSwitch || Cfg.IpRouting,
        Os.NxOs => true,
        Os.Asa => true,
        _ => false
    };

    public Iface Find(string canonical) => Ifaces.FirstOrDefault(i => i.Exists && string.Equals(i.Name, canonical, StringComparison.OrdinalIgnoreCase));

    public IEnumerable<Iface> Live => Ifaces.Where(i => i.Exists);
    public IEnumerable<Iface> Physical => Live.Where(i => i.IsPhysical && !i.IsSub);

    /// <summary>論理インターフェースを作る(既にあればそれを返す)。</summary>
    public Iface GetOrCreate(IfType t, string num)
    {
        var name = t.Full + num;
        var ex = Ifaces.FirstOrDefault(i => string.Equals(i.Name, name, StringComparison.OrdinalIgnoreCase));
        if (ex != null)
        {
            if (!ex.Exists) { ex.Exists = true; ex.Cfg = NewCfgFor(ex); ex.LastChange = Net?.Now ?? DateTime.Now; }
            return ex;
        }
        var i = new Iface { Dev = this, Type = t, Num = num, Mac = BaseMac.Add(0x40 + Ifaces.Count) };
        if (t.Kind == IfKind.Svi && Os == Os.IosXe) i.Mac = BaseMac.Add(0x40 + (int.Parse(num) % 64));
        i.Cfg = NewCfgFor(i);
        i.LastChange = Net?.Now ?? DateTime.Now;
        i.CountersCleared = DateTime.MinValue;
        Ifaces.Add(i);
        return i;
    }

    public Iface CreateSub(Iface parent, int sub)
    {
        var num = parent.Num + "." + sub;
        var ex = Ifaces.FirstOrDefault(i => i.IsSub && i.Parent == parent && i.Num == num);
        if (ex != null) { if (!ex.Exists) { ex.Exists = true; ex.Cfg = NewCfgFor(ex); } return ex; }
        var i = new Iface { Dev = this, Type = parent.Type, Num = num, IsSub = true, Parent = parent, Mac = parent.Mac, Spec = parent.Spec };
        i.Cfg = NewCfgFor(i);
        Ifaces.Add(i);
        return i;
    }

    IfCfg NewCfgFor(Iface i)
    {
        var c = new IfCfg();
        if (i.Kind is IfKind.Svi or IfKind.Loopback or IfKind.Tunnel or IfKind.SubIf) c.Switchport = false;
        return c;
    }

    /// <summary>インターフェースを初期設定に戻す(default interface / reload)。</summary>
    public void ResetIface(Iface i)
    {
        i.Cfg = NewCfgFor(i);
    }
}

/// <summary>機器ごとの、収束計算をまたいで保持する状態(ARP・MAC・NAT・DHCP・ログなど)。</summary>
public sealed class DevState
{
    public Dictionary<(string Vrf, Ip Ip), ArpEntry> Arp = new();
    public Dictionary<(int Vlan, Mac Mac), MacEntry> MacTable = new();
    public List<NatEntry> Nat = new();
    public long NatHits, NatMisses;
    public Dictionary<Ip, DhcpBinding> DhcpBindings = new();
    public List<DhcpSnoopBinding> SnoopBindings = new();
    public List<LogLine> Log = new();
    public int LogSeq;
    public Dictionary<string, Ip> OspfRid = new();          // プロセスごとに一度決めたルーター ID(clear ip ospf process まで固定)
    public Dictionary<string, (Ip Dr, Ip Bdr)> OspfDr = new(); // セグメントごとの DR/BDR(先着優先)
    public Dictionary<string, DateTime> Since = new();       // 状態が変わった時刻(隣接・BGP セッションなど)
    public Dictionary<string, int> Counters = new();
    public Dictionary<string, string> HsrpActive = new();    // グループごとの現 Active(プリエンプトの判定用)
    public Dictionary<string, int> HsrpChanges = new();
    public HashSet<string> Logged = new();                   // 一度だけ出すログ
    public long BgpTableVersion = 1;
    public Dictionary<string, long> OspfLsaSeq = new();
    public Dictionary<string, DateTime> OspfLsaTime = new();
    public Dictionary<string, string> OspfLsaSig = new();
    public int OspfSpfRuns;
    public DateTime OspfLastSpf;
    public Dictionary<string, BgpPeerStats> BgpPeers = new();
    public bool VtpRevisionInit;
    public int VtpRevision;
    public string VtpLastUpdater;
    public List<string> History = new();
    public Dictionary<int, long> SlaReturn = new();
    public Dictionary<int, DateTime> TrackSince = new();
    public Dictionary<int, bool> TrackState = new();
    public int DhcpServerMsgs;
    public List<AsaConn> Conns = new();
}

public sealed class ArpEntry { public Ip Ip; public Mac Mac; public Iface Iface; public DateTime Time; public bool Static; }
public sealed class MacEntry { public int Vlan; public Mac Mac; public Iface Port; public string Type = "DYNAMIC"; public DateTime Time; }
public sealed class NatEntry
{
    public string Proto;   // icmp / tcp / udp / null(静的)
    public Ip InLocal, InGlobal, OutLocal, OutGlobal;
    public int InLocalPort, InGlobalPort, OutPort;
    public bool Static;
    public DateTime Created, Used;
}
public sealed class DhcpBinding { public Ip Ip; public string ClientId; public Mac Mac; public DateTime Expires; public bool Infinite; public string Type = "Automatic"; public string Iface; public string Pool; }
public sealed class DhcpSnoopBinding { public Mac Mac; public Ip Ip; public int Lease; public int Vlan; public Iface Port; }
public sealed class LogLine { public DateTime Time; public int Sev; public string Text; public int Seq; }
public sealed class BgpPeerStats { public long MsgRcvd, MsgSent; public DateTime Established; public int Flaps; public string LastReset = "never"; public DateTime LastResetAt; }
public sealed class AsaConn { public string Proto; public string InIf, OutIf; public Ip Src, Dst; public int SPort, DPort; public DateTime Created; public string Mapped; public long Bytes; }

/// <summary>収束計算の結果(ルーティング表・プロトコルの状態)。</summary>
public sealed class DevOp
{
    public Dictionary<string, List<Route>> Rib = new();     // VRF ごと("" = グローバル)
    public List<OspfNbr> OspfNbrs = new();
    public Dictionary<int, OspfProc> Ospf = new();
    public BgpRt Bgp;
    public List<HsrpRt> Hsrp = new();
    public Dictionary<int, StpBridge> Stp = new();
    public List<CdpNbr> Cdp = new();
    public List<CdpNbr> Lldp = new();
    public Dictionary<int, bool> Tracks = new();
    public Dictionary<int, bool> Slas = new();
    public HashSet<int> ActiveVlans = new();
    public HashSet<int> StormVlans = new();
    public string VpcRole;
    public bool VpcPeerOk, VpcKeepaliveOk, VpcPeerLinkUp;
    public bool VpcSuspendSvis;            // セカンダリでピアリンク断・キープアライブ生存 → vPC VLAN の SVI を落とす
    public Device VpcPeer;
    public string VpcPeerStatus = "peer link not configured";
    public string VpcGlobalConsistency = "success";
    public string VpcGlobalReason;
    public List<string> VpcInconsistency = new();
    public Dictionary<int, VpcState> Vpcs = new();

    public List<Route> RibOf(string vrf) => Rib.TryGetValue(vrf ?? "", out var r) ? r : (Rib[vrf ?? ""] = new List<Route>());
}

/// <summary>vPC 1 本の状態(show vpc の vPC status 行)。</summary>
public sealed class VpcState
{
    public int Id;
    public Iface Po;
    public string Status = "down";         // up / down / down*
    public string Consistency = "success"; // success / failed / not-applicable
    public string Reason = "success";
    public List<(string Name, string Local, string Peer)> Params = new();
}

public sealed class NextHop
{
    public Ip Ip;                  // 0 = 直結
    public Iface Out;              // 出力インターフェース(再帰解決後)
    public bool Null0;
}

public sealed class Route
{
    public Pfx P;
    public string Code;            // C / L / S / O / O IA / O E2 / B / D など
    public int Ad;
    public long Metric;
    public List<NextHop> Nhs = new();
    public DateTime Since;
    public string Vrf = "";
    public int? Tag;
    public bool Recursive;         // 次ホップが直結でない(BGP・静的)
    public Ip? RecursiveNh;
    public object Src;             // 由来(OSPF 経路・BGP パス)
    public bool Summary;           // OSPF の area range による Null0 経路
    public string Proto => Code.StartsWith("O") ? "ospf" : Code.StartsWith("B") ? "bgp" : Code.StartsWith("S") ? "static" : Code.StartsWith("C") || Code == "L" ? "connected" : Code.StartsWith("D") ? "eigrp" : "other";
}

public sealed class StpBridge
{
    public int Vlan;
    public ulong Bid;              // 優先度(16bit)<<48 | MAC
    public ulong RootBid;
    public int RootCost;
    public Iface RootPort;
    public int Priority;
    public Mac Mac;
    public bool IsRoot => RootBid == Bid;
    public int MaxAge = 20, Hello = 2, FwdDelay = 15;
    public int TcCount;
    public DateTime LastTc;
}

public sealed class CdpNbr
{
    public Device Dev;
    public Iface Local;
    public Iface Remote;
    public DateTime Since;
    public string Capab;
    public Ip? MgmtIp;
    public int NativeVlan;
    public string Duplex;
}
