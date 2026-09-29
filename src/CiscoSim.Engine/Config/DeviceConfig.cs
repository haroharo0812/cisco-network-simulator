namespace CiscoSim.Engine;

// ============================================================================
// 機器の設定(running-config の構造化表現)。IOS XE を基準に、NX-OS / ASA の固有項目も持つ。
// 画面の show running-config は、この構造から各 OS の書式で組み立て直す。
// ============================================================================

public enum SwMode { DynamicAuto, DynamicDesirable, Access, Trunk, PrivateVlan }
public enum ChMode { None, On, Active, Passive, Desirable, Auto }

/// <summary>OSPF のエリア番号(10 進入力と x.x.x.x 入力の表記を保持する)。</summary>
public readonly struct AreaId : IEquatable<AreaId>
{
    public readonly uint V;
    public readonly bool Dotted;
    public AreaId(uint v, bool dotted = false) { V = v; Dotted = dotted; }
    public static bool TryParse(string s, out AreaId a)
    {
        a = default;
        if (Ip.TryParse(s, out var ip)) { a = new AreaId(ip.V, true); return true; }
        if (uint.TryParse(s, out var n)) { a = new AreaId(n); return true; }
        return false;
    }
    public override string ToString() => Dotted ? new Ip(V).ToString() : V.ToString();
    public string Dot => new Ip(V).ToString();
    public bool IsBackbone => V == 0;
    public bool Equals(AreaId o) => o.V == V;
    public override bool Equals(object obj) => obj is AreaId o && o.V == V;
    public override int GetHashCode() => (int)V;
    public static bool operator ==(AreaId a, AreaId b) => a.V == b.V;
    public static bool operator !=(AreaId a, AreaId b) => a.V != b.V;
}

public sealed class HsrpGroupCfg
{
    public int Group;
    public Ip? Vip;
    public bool VipLearn;                 // standby N ip(アドレスなし=Active から学習)
    public List<Ip> SecondaryVips = new();
    public int Priority = 100;
    public bool Preempt;
    public int? PreemptDelayMin;
    public int Hello = 3, Hold = 10;
    public bool TimersSet;
    public List<(int Obj, int Dec)> Tracks = new();
    public string AuthMd5;                // key-string
    public string AuthText;
    public string Name;
    public HsrpGroupCfg Clone() { var c = (HsrpGroupCfg)MemberwiseClone(); c.SecondaryVips = new(SecondaryVips); c.Tracks = new(Tracks); return c; }
}

public sealed class VrrpGroupCfg
{
    public int Group;
    public Ip? Vip;
    public int Priority = 100;
    public bool Preempt = true;
    public string Description;
    public VrrpGroupCfg Clone() => (VrrpGroupCfg)MemberwiseClone();
}

public sealed class IfCfg
{
    public string Description;
    public bool? Shutdown;                 // null = 機種の既定
    public bool? Switchport;               // null = 機種の既定(スイッチ=L2、ルーター=L3)
    public SwMode Mode = SwMode.DynamicAuto;
    public bool ModeSet;                   // switchport mode を明示したか
    public int AccessVlan = 1;
    public int? VoiceVlan;
    public int NativeVlan = 1;
    public VlanSet Allowed = VlanSet.All();
    public bool Nonegotiate;
    public bool TrunkEncapSet;             // switchport trunk encapsulation dot1q(9k では不要)
    public int? ChannelGroup;
    public ChMode ChannelMode;
    public string ChannelProtocol;
    public int? LacpPortPriority;
    public bool LacpRateFast;

    public Ip? IpAddr, IpMask;
    public List<(Ip Addr, Ip Mask)> Secondaries = new();
    public bool IpDhcp;                    // ip address dhcp
    public string IpUnnumbered;
    public bool NoIpAddressExplicit;       // no ip address を表示するか(SVI・ルーター物理)
    public List<Ip> Helpers = new();
    public string AclIn, AclOut;
    public bool NatInside, NatOutside;
    public bool IpRedirects = true, IpUnreachables = true, IpProxyArp = true;
    public string Vrf;

    public int? OspfCost, OspfHello, OspfDead, OspfPriority;
    public string OspfNetType;             // point-to-point / broadcast / non-broadcast
    public int? OspfPid;
    public AreaId? OspfArea;
    public string OspfAuth;                // null / "message-digest" / "null" / ""(平文)
    public SortedDictionary<int, string> OspfMd5Keys = new();
    public string OspfAuthKey;
    public bool OspfMtuIgnore;
    public bool OspfBfd;

    public long? BandwidthKbps;
    public int? DelayTensUs;
    public int? Mtu;
    public int? IpMtu;
    public string Speed;                   // auto / 10 / 100 / 1000 / 10000 / 25000 / 100000
    public string Duplex;                  // auto / full / half
    public bool? Negotiation;              // negotiation auto
    public bool CdpEnable = true;
    public bool LldpTx = true, LldpRx = true;
    public int? LoadInterval;

    public string Portfast;                // null / "" (portfast) / "trunk" / "disable" / "edge" / "network"
    public string BpduGuard;               // null / "enable" / "disable"
    public string BpduFilter;              // null / "enable" / "disable"
    public string StpGuard;                // null / "root" / "loop" / "none"
    public int? StpCost;
    public int? StpPortPriority;
    public string StpLinkType;
    public SortedDictionary<int, int> StpVlanCost = new();

    public bool PortSecurity;
    public int PsMax = 1;
    public bool PsMaxSet;
    public string PsViolation = "shutdown";
    public bool PsSticky;
    public List<(Mac Mac, int Vlan, bool Sticky)> PsMacs = new();
    public int? PsAgingTime;
    public string PsAgingType;

    public int HsrpVersion = 1;
    public SortedDictionary<int, HsrpGroupCfg> Hsrp = new();
    public SortedDictionary<int, VrrpGroupCfg> Vrrp = new();

    public int? Dot1qVlan;                 // サブインターフェース encapsulation dot1Q
    public bool Dot1qNative;
    public bool DhcpSnoopTrust;
    public int? DhcpSnoopRate;
    public bool DhcpRelayInfoTrusted;
    public bool ArpInspectionTrust;
    public string SvcPolicyIn, SvcPolicyOut;
    public string StormBcastLevel, StormMcastLevel, StormAction;
    public bool AutostateExclude;
    public bool? KeepaliveOff;
    public string TunnelSource, TunnelMode;
    public Ip? TunnelDest;
    public bool UdldAggressive;
    public bool? PowerInlineNever;
    public List<string> Extra = new();     // シミュレーションしないが受け付けた行(そのまま表示)

    // NX-OS
    public int? Vpc;                       // vpc N
    public bool VpcPeerLink;
    public string NxPortType;              // spanning-tree port type edge/network
    public bool? NxOspfPassive;            // ip ospf passive-interface(NX-OS はインターフェースで指定)
    public bool NxLacpSuspendIndividual = true;
    public bool NxMgmtVrf;
    // ASA
    public string Nameif;
    public int? SecurityLevel;
    public bool AsaManagementOnly;

    public IfCfg Clone()
    {
        var c = (IfCfg)MemberwiseClone();
        c.Allowed = Allowed.Clone();
        c.Secondaries = new(Secondaries);
        c.Helpers = new(Helpers);
        c.OspfMd5Keys = new(OspfMd5Keys);
        c.StpVlanCost = new(StpVlanCost);
        c.PsMacs = new(PsMacs);
        c.Hsrp = new(Hsrp.ToDictionary(kv => kv.Key, kv => kv.Value.Clone()));
        c.Vrrp = new(Vrrp.ToDictionary(kv => kv.Key, kv => kv.Value.Clone()));
        c.Extra = new(Extra);
        return c;
    }
}

public sealed class VlanCfg
{
    public int Id;
    public string Name;
    public bool Shutdown;         // shutdown(act/lshut)
    public bool Suspended;        // state suspend
    public string DefaultName => Id == 1 ? "default" : Id switch
    {
        1002 => "fddi-default", 1003 => "token-ring-default", 1004 => "fddinet-default", 1005 => "trnet-default",
        _ => "VLAN" + Id.ToString("D4")
    };
    public string DisplayName => Name ?? DefaultName;
}

public sealed class OspfNetwork { public Ip Addr; public Ip Wild; public AreaId Area; }
public sealed class OspfRange { public Pfx P; public bool NotAdvertise; public int? Cost; }
public sealed class OspfAreaCfg
{
    public AreaId Id;
    public bool Stub, NoSummary, Nssa, NssaDefaultOriginate, NssaNoRedistribution;
    public int? DefaultCost;
    public string Auth;           // null / "" / "message-digest"
    public List<OspfRange> Ranges = new();
}
public sealed class Redist
{
    public string Proto;          // connected / static / ospf / bgp / eigrp
    public long ProcId;           // ospf プロセス / bgp AS
    public bool Subnets = true;
    public long? Metric;
    public int? MetricType;       // 1 / 2
    public string RouteMap;
    public int? Tag;
    public Redist Clone() => (Redist)MemberwiseClone();
}

public sealed class OspfCfg
{
    public int Pid;
    public Ip? RouterId;
    public List<OspfNetwork> Networks = new();
    public bool PassiveDefault;
    public SortedSet<string> Passive = new(StringComparer.OrdinalIgnoreCase);
    public SortedSet<string> NoPassive = new(StringComparer.OrdinalIgnoreCase);
    public long RefBwMbps = 100;
    public SortedDictionary<uint, OspfAreaCfg> Areas = new();
    public bool DefaultInfo, DefaultInfoAlways;
    public long? DefaultInfoMetric;
    public int? DefaultInfoMetricType;
    public string DefaultInfoRouteMap;
    public List<Redist> Redistribute = new();
    public int? Distance;
    public int MaxPaths = 4;
    public bool MaxPathsSet;
    public bool LogAdjDetail;
    public bool LogAdjOff;
    public bool Shutdown;
    public string SpfThrottle;
    public List<string> Extra = new();
    public string NxAreaFormatDotted;      // NX-OS は常に x.x.x.x
    public OspfAreaCfg Area(AreaId a)
    {
        if (!Areas.TryGetValue(a.V, out var c)) Areas[a.V] = c = new OspfAreaCfg { Id = a };
        return c;
    }
}

public sealed class BgpNbrCfg
{
    public Ip Addr;
    public long RemoteAs;
    public string Description;
    public string UpdateSource;
    public int? EbgpMultihop;
    public bool DisableConnectedCheck;
    public bool NextHopSelf;
    public string RmIn, RmOut, PlIn, PlOut;
    public string Password;               // 平文(表示時に type 7)
    public bool Shutdown;
    public string SendCommunity;           // null / "" (standard) / "extended" / "both"
    public bool SoftReconfigIn;
    public bool DefaultOriginate;
    public int? Weight;
    public int? AllowAsIn;
    public bool? Activate;                 // null = 既定(bgp default ipv4-unicast に従う)
    public int? MaxPrefix;
    public bool RrClient;
    public bool AsOverride;
    public int? Keepalive, Hold;
    public bool RemovePrivateAs;
    public string FallOver;
}

public sealed class BgpAggregate { public Pfx P; public bool SummaryOnly; public bool AsSet; }

public sealed class BgpCfg
{
    public long Asn;
    public Ip? RouterId;
    public bool LogNeighborChanges = true;
    public bool DefaultIpv4Unicast = true;
    public SortedDictionary<Ip, BgpNbrCfg> Neighbors = new();
    public List<(Pfx P, string RouteMap)> Networks = new();
    public List<BgpAggregate> Aggregates = new();
    public List<Redist> Redistribute = new();
    public int MaxPaths = 1, MaxPathsIbgp = 1;
    public int DistExt = 20, DistInt = 200, DistLocal = 200;
    public bool AlwaysCompareMed;
    public bool RedistributeInternal;
    public int Keepalive = 60, Hold = 180;
    public bool TimersSet;
    public string ClusterId;
    public List<string> Extra = new();
    public BgpNbrCfg Nbr(Ip ip)
    {
        if (!Neighbors.TryGetValue(ip, out var n)) Neighbors[ip] = n = new BgpNbrCfg { Addr = ip };
        return n;
    }
}

public sealed class StaticRoute
{
    public Pfx P;
    public Ip? Nh;
    public string Iface;
    public int Ad = 1;
    public int? Tag;
    public string Name;
    public bool Permanent;
    public int? Track;
    public string Vrf;
    public string AsaIfName;               // ASA: route <nameif> ...
    public string Key => $"{Vrf}|{P}|{Iface}|{Nh}";
}

public sealed class PortOp
{
    public string Op;             // eq / neq / lt / gt / range
    public int P1, P2;
    public bool Matches(int port) => Op switch
    {
        "eq" => port == P1,
        "neq" => port != P1,
        "lt" => port < P1,
        "gt" => port > P1,
        "range" => port >= P1 && port <= P2,
        _ => true
    };
}

public sealed class Ace
{
    public int Seq;
    public string Action;         // permit / deny / remark
    public string Remark;
    public string Proto = "ip";   // ip / tcp / udp / icmp / ospf / gre / esp / ... / 番号
    public WildAddr Src = WildAddr.Any, Dst = WildAddr.Any;
    public string SrcObj, DstObj;          // ASA: object / object-group 名
    public string SvcObj;
    public PortOp SrcPort, DstPort;
    public int? IcmpType, IcmpCode;
    public string IcmpName;
    public bool Established;
    public bool Log, LogInput;
    public long Hits;
    public bool Inactive;
    public string Dscp;
}

public sealed class Acl
{
    public string Name;
    public bool Extended;
    public bool Numbered;
    public List<Ace> Entries = new();
    public string AsaType;        // ASA: extended / standard
    public bool NxStats;          // NX-OS: statistics per-entry
    public int NextSeq => Entries.Count == 0 ? 10 : (Entries.Max(e => e.Seq) / 10 + 1) * 10;
}

public sealed class PrefixListEntry { public int Seq; public bool Permit; public Pfx P; public int? Ge, Le; public string Desc; }
public sealed class PrefixList { public string Name; public string Description; public List<PrefixListEntry> Entries = new(); }

public sealed class RouteMapEntry
{
    public int Seq;
    public bool Permit = true;
    public string Description;
    public List<string> MatchPrefixLists = new();
    public List<string> MatchAcls = new();
    public List<string> MatchInterfaces = new();
    public List<string> MatchAsPath = new();
    public List<string> MatchCommunity = new();
    public int? MatchTag;
    public string MatchRouteType;
    public long? SetLocalPref;
    public List<long> SetPrepend = new();
    public long? SetMetric;
    public string SetMetricType;
    public int? SetWeight;
    public string SetCommunity;
    public bool SetCommunityAdditive;
    public Ip? SetNextHop;
    public int? SetTag;
    public string SetOrigin;
}
public sealed class RouteMap { public string Name; public SortedDictionary<int, RouteMapEntry> Entries = new(); }

public sealed class NatPool { public string Name; public Ip Start, End; public Ip Mask; public int? PrefixLen; }
public sealed class NatRule
{
    public bool Static;
    public string Proto;          // null / tcp / udp(静的ポート変換)
    public Ip Local, Global;
    public int LocalPort, GlobalPort;
    public string GlobalIface;    // static ... interface Gi0/0/2
    public string Acl;
    public string Pool;
    public string Iface;          // dynamic ... interface X overload
    public bool Overload;
    public bool Extendable;
    public string RouteMap;
}

public sealed class DhcpPool
{
    public string Name;
    public Pfx? Network;
    public List<Ip> DefaultRouters = new();
    public List<Ip> DnsServers = new();
    public string DomainName;
    public int LeaseDays = 1, LeaseHours, LeaseMins;
    public bool LeaseInfinite;
    public bool LeaseSet;
    public Ip? HostAddr; public Ip? HostMask;
    public string ClientId;
    public List<string> Options = new();
}

public sealed class TrackCfg
{
    public int Id;
    public string Kind;           // interface-line / interface-routing / ip-route / ip-sla-reach / ip-sla-state
    public string Iface;
    public Pfx Route;
    public int SlaId;
    public int? DelayUp, DelayDown;
}

public sealed class IpSlaCfg
{
    public int Id;
    public Ip Target;
    public string SourceIface;
    public Ip? SourceIp;
    public int Frequency = 60;
    public int? Threshold, Timeout;
    public bool Scheduled;
    public string Vrf;
}

public sealed class LineCfg
{
    public string Kind;           // con / vty / aux
    public int From, To;
    public int ExecTimeoutMin = 10, ExecTimeoutSec;
    public bool ExecTimeoutSet;
    public string Password;       // 平文
    public int PasswordType = 0;
    public string PasswordHash;
    public string Login;          // null / "login" / "local" / "auth:LIST" / "no"
    public string TransportInput; // null = 既定
    public string TransportOutput;
    public string AccessClassIn;
    public bool AccessClassVrfAlso;
    public bool LoggingSync;
    public int? Privilege;
    public bool Stopbits1;
    public int? Length;
    public string AuthorizationExec;
    public string Name => Kind == "con" ? "con 0" : Kind == "aux" ? "aux 0" : $"vty {From} {To}";
    public bool Covers(int n) => n >= From && n <= To;
}

public sealed class UserCfg
{
    public string Name;
    public int Privilege = 1;
    public bool PrivSet;
    public string SecretType;     // "9" / "8" / "5" / "0"(password) / "7"
    public string Hash;           // 暗号化済み文字列(type 0 は平文)
    public bool IsSecret;         // secret / password
    public string NxRole;         // NX-OS: network-admin 等
}

public sealed class ClassMapCfg { public string Name; public string MatchType = "match-all"; public List<string> Lines = new(); }
public sealed class PolicyClassCfg { public string Name; public List<string> Lines = new(); }
public sealed class PolicyMapCfg { public string Name; public List<PolicyClassCfg> Classes = new(); }

public sealed class TacacsServerCfg { public string Name; public Ip? Address; public string Key; public int? Timeout; }
public sealed class AaaGroupCfg { public string Kind = "tacacs+"; public string Name; public List<string> Servers = new(); public string SourceIface; }

public sealed class VrfCfg
{
    public string Name;
    public string Rd;
    public bool Ipv4Af, Ipv6Af;
    public string Description;
}

/// <summary>機器全体の設定。</summary>
public sealed class DeviceConfig
{
    public string Hostname;
    public string DomainName;
    public bool DomainLookup = true;
    public List<Ip> NameServers = new();
    public string EnableSecretType, EnableSecretHash;
    public string EnablePassword;
    public bool ServicePasswordEncryption;
    public bool TimestampsLog = true, TimestampsDebug = true;
    public bool TimestampsLocalTime, TimestampsShowTz, TimestampsMsec = true;
    public bool ServiceCallHome = true;
    public bool AaaNewModel;
    public List<string> AaaLines = new();       // aaa authentication / authorization / accounting の行
    public bool AaaSessionIdCommon = true;
    public SortedDictionary<string, TacacsServerCfg> TacacsServers = new(StringComparer.Ordinal);
    public SortedDictionary<string, AaaGroupCfg> AaaGroups = new(StringComparer.Ordinal);
    public SortedDictionary<string, UserCfg> Users = new(StringComparer.Ordinal);
    public string TzName; public int TzHours; public int TzMins;
    public string SummerTime;
    public bool IpRouting;
    public Ip? DefaultGateway;
    public bool IpCef = true;
    public bool HttpServer = true, HttpSecureServer = true;
    public string HttpAuth;
    public bool SshV2; public int? SshTimeout; public int? SshRetries; public string SshSourceIface;
    public int? RsaModulus;
    public bool CdpRun = true;
    public int CdpTimer = 60, CdpHoldtime = 180;
    public bool LldpRun;
    public string VtpMode = "server";
    public string VtpDomain;
    public int VtpVersion = 1;
    public string VtpPassword;
    public string StpMode = "rapid-pvst";
    public SortedDictionary<int, int> StpPriority = new();
    public bool StpPortfastDefault, StpBpduguardDefault, StpBpdufilterDefault, StpLoopguardDefault;
    public bool StpPathcostLong = true;      // Cat9k の実機出力は long 方式(1G=20000)
    public bool StpEtherchannelGuard = true;
    public SortedSet<int> StpDisabledVlans = new();
    public SortedDictionary<int, VlanCfg> Vlans = new();
    public List<StaticRoute> StaticRoutes = new();
    public SortedDictionary<int, OspfCfg> Ospf = new();
    public BgpCfg Bgp;
    public SortedDictionary<string, Acl> Acls = new(AclNameComparer.Instance);
    public SortedDictionary<string, PrefixList> PrefixLists = new(StringComparer.Ordinal);
    public SortedDictionary<string, RouteMap> RouteMaps = new(StringComparer.Ordinal);
    public SortedDictionary<string, NatPool> NatPools = new(StringComparer.Ordinal);
    public List<NatRule> NatRules = new();
    public List<(Ip Lo, Ip Hi)> DhcpExcluded = new();
    public SortedDictionary<string, DhcpPool> DhcpPools = new(StringComparer.Ordinal);
    public bool DhcpService = true;
    public bool DhcpSnooping;
    public VlanSet DhcpSnoopVlans = new();
    public bool DhcpSnoopInfoOption = true;
    public bool DhcpRelayInfoTrustAll;
    public SortedDictionary<int, TrackCfg> Tracks = new();
    public SortedDictionary<int, IpSlaCfg> IpSlas = new();
    public List<LineCfg> Lines = new();
    public string BannerMotd, BannerLogin, BannerExec;
    public char BannerDelim = '^';
    public List<(Ip Ip, bool Prefer, string Key)> NtpServers = new();
    public string NtpSource;
    public bool NtpMaster; public int? NtpMasterStratum;
    public string LoggingBufferedLevel; public int? LoggingBufferedSize;
    public string LoggingConsoleLevel; public bool LoggingConsoleOff;
    public string LoggingTrapLevel;
    public List<Ip> LoggingHosts = new();
    public string LoggingSourceIface;
    public List<string> SnmpLines = new();
    public string ErrdisableInterval;
    public SortedSet<string> ErrdisableCauses = new();
    public string PortChannelLoadBalance;
    public SortedDictionary<string, ClassMapCfg> ClassMaps = new(StringComparer.Ordinal);
    public SortedDictionary<string, PolicyMapCfg> PolicyMaps = new(StringComparer.Ordinal);
    public SortedDictionary<string, VrfCfg> Vrfs = new(StringComparer.Ordinal);
    public bool LoginOnSuccessLog, LoginOnFailureLog;
    public string LoginBlockFor;
    public List<string> ExtraGlobal = new();     // シミュレーションしないが受け付けた行
    public int? LacpSystemPriority;
    public bool ArpInspection;
    public VlanSet ArpInspectionVlans = new();
    public string MotdExecBannerOff;

    // NX-OS 固有
    public SortedSet<string> Features = new(StringComparer.Ordinal);
    public VpcDomainCfg VpcDomain;
    public bool NxCopp = true;
    // ASA 固有
    public AsaConfig Asa;
}

public sealed class VpcDomainCfg
{
    public int Id;
    public int? RolePriority;
    public Ip? KeepaliveDest, KeepaliveSrc;
    public string KeepaliveVrf = "management";
    public bool PeerSwitch, PeerGateway, AutoRecovery, IpArpSynchronize;
    public int? SystemPriority;
    public int? DelayRestore;
}

/// <summary>ACL 名の並び順(番号付き ACL は番号順、名前付きは文字列順)。</summary>
public sealed class AclNameComparer : IComparer<string>
{
    public static readonly AclNameComparer Instance = new();
    public int Compare(string a, string b)
    {
        bool na = int.TryParse(a, out var ia), nb = int.TryParse(b, out var ib);
        if (na && nb) return ia.CompareTo(ib);
        if (na) return -1;
        if (nb) return 1;
        return string.CompareOrdinal(a, b);
    }
}
