namespace CiscoSim.Engine;

/// <summary>ASA のネットワーク・オブジェクト(object network)。</summary>
public sealed class AsaNetObject
{
    public string Name;
    public string Kind;            // host / subnet / range / fqdn
    public Ip A, B;                // host=A、subnet=A/B(マスク)、range=A-B
    public string Fqdn;
    public string Description;
    // オブジェクト NAT
    public string NatReal, NatMapped;   // (inside,outside)
    public string NatType;              // dynamic / static
    public string NatTarget;            // "interface" / オブジェクト名 / IP
    public bool NatDns;
    public string NatService;           // service tcp 80 80 など
    public long TranslateHits, UntranslateHits;
    public bool Matches(Ip ip) => Kind switch
    {
        "host" => ip == A,
        "subnet" => Pfx.FromMask(A, B).Contains(ip),
        "range" => ip >= A && ip <= B,
        _ => false
    };
}

public sealed class AsaObjectGroup
{
    public string Name;
    public string Kind;            // network / service
    public string Proto;           // service tcp / udp / tcp-udp
    public List<string> Lines = new();
    public string Description;
}

/// <summary>twice NAT(nat (inside,outside) source ... )。</summary>
public sealed class AsaTwiceNat
{
    public int Line;
    public string RealIf, MappedIf;
    public string SrcType;         // static / dynamic
    public string SrcReal, SrcMapped;
    public string DstReal, DstMapped;
    public bool AfterAuto;
    public string Raw;
}

public sealed class AsaConfig
{
    public SortedDictionary<string, AsaNetObject> Objects = new(StringComparer.Ordinal);
    public SortedDictionary<string, AsaObjectGroup> Groups = new(StringComparer.Ordinal);
    public List<(string Acl, string Dir, string If)> AccessGroups = new();
    public List<AsaTwiceNat> TwiceNat = new();
    public bool SameSecurityInter, SameSecurityIntra;
    public List<string> Inspect = new()
    {
        "dns preset_dns_map", "ftp", "h323 h225", "h323 ras", "ip-options", "netbios", "rsh", "rtsp", "skinny", "esmtp", "sqlnet", "sunrpc", "tftp", "sip", "xdmcp"
    };
    public List<(Ip Net, Ip Mask, string If)> SshAllow = new();
    public List<(Ip Net, Ip Mask, string If)> HttpAllow = new();
    public List<(string Rule, string If)> IcmpRules = new();
    public int SshTimeout = 5;
    public bool SshV2 = true;
    public bool HttpServer;
    public string LoggingConsole;
    public string LoggingBuffered;
    public bool LoggingEnable;
    public bool LoggingTimestamp;
    public List<(string If, Ip Ip)> LoggingHosts = new();
    public string Firewall = "routed";
    public string EnablePasswordHash;      // pbkdf2 形式の表示用
    public int PagerLines = 24;
    public bool DnsLookupInside;
    public string DomainName;
    public List<string> Extra = new();
    public int MtuDefault = 1500;
    public Dictionary<string, int> Mtu = new();
}
