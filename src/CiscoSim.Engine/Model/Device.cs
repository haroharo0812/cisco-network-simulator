namespace CiscoSim.Engine;

/// <summary>インターフェース(物理・論理)。設定(Cfg)・運用状態(Op)・累積の状態を持つ。</summary>
public sealed class Iface
{
    public Device Dev;
    public IfType Type;
    public string Num;                 // "1/0/1"、サブインターフェースは "0/0/1.10"
    public bool IsSub;
    public Iface Parent;
    public PortSpec Spec;
    public int PortIndex;              // STP のポート番号
    public string Transceiver;         // 装着している光モジュール(SFP-10GBase-SR 等)
    public Link Link;
    public Mac Mac;
    public IfCfg Cfg = new();
    public IfOp Op = new();
    public bool Exists = true;         // 論理インターフェースを no interface で消したら false

    // 再計算をまたいで保持する状態
    public string ErrDisabled;         // err-disable の原因(bpduguard など)
    public DateTime ErrDisabledAt;
    public DateTime LastChange;
    public int Resets;
    public List<Mac> PsLearned = new();
    public long PsViolations;
    public Mac? PsLastViolator;
    public long InPkts, OutPkts, InBytes, OutBytes, InBcast, OutBcast, InMcast, OutMcast, InErrors, Crc;
    public DateTime CountersCleared;
    public bool WasUp, WasLineUp;
    public bool LoggedInit;

    public string Name => Type.Full + Num;
    public string Short => Type.Short + Num;
    public string CdpShort => Type.Cdp + " " + Num;
    public IfKind Kind => IsSub ? IfKind.SubIf : Type.Kind;
    public bool IsPhysical => Kind is IfKind.Physical or IfKind.Mgmt or IfKind.Nic;
    public override string ToString() => $"{Dev?.Name}:{Name}";

    /// <summary>この機種で switchport(L2)として動くか。</summary>
    public bool IsSwitchport
    {
        get
        {
            if (Kind is not (IfKind.Physical or IfKind.PortChannel)) return false;
            if (Spec?.Mgmt == true) return false;   // 管理ポート(Catalyst の Gi0/0 など)は常に L3
            if (Dev.Os == Os.Asa || Dev.Os == Os.Windows) return false;
            return Cfg.Switchport ?? Dev.P.IsSwitch;
        }
    }

    public bool AdminDown
    {
        get
        {
            if (Cfg.Shutdown.HasValue) return Cfg.Shutdown.Value;
            return DefaultShutdown;
        }
    }

    /// <summary>設定がないときに shutdown か(ルーターの物理ポート・Vlan1・NX-OS 物理ポートなど)。</summary>
    public bool DefaultShutdown
    {
        get
        {
            if (Dev.Os == Os.Windows) return false;
            if (Kind == IfKind.Bluetooth || Kind == IfKind.App) return false;
            if (Dev.Os == Os.IosXe)
            {
                if (Kind == IfKind.Svi) return Num == "1";
                if (Kind == IfKind.Physical && !Dev.P.IsSwitch) return true;
                if (Kind == IfKind.Mgmt) return false;
                return false;
            }
            if (Dev.Os == Os.NxOs)
            {
                if (Kind == IfKind.Physical) return true;
                if (Kind == IfKind.Svi) return true;
                return false;
            }
            if (Dev.Os == Os.Asa) return Kind == IfKind.Physical;
            return false;
        }
    }

    public Iface PeerIface => Link == null ? null : Link.A == this ? Link.B : Link.A;

    /// <summary>リンクが使っている速度(Mbps)。</summary>
    public int SpeedMbps
    {
        get
        {
            if (Kind == IfKind.PortChannel) return Op.Members.Where(m => m.Op.Bundled).Sum(m => m.SpeedMbps);
            if (Kind == IfKind.Svi || Kind == IfKind.Loopback || Kind == IfKind.Tunnel) return Kind == IfKind.Svi ? 1000 : Kind == IfKind.Loopback ? 8000 : 100;
            if (IsSub) return Parent?.SpeedMbps ?? 1000;
            int max = Spec?.SpeedMbps ?? 1000;
            if (Cfg.Speed != null && Cfg.Speed != "auto" && int.TryParse(Cfg.Speed, out var s)) max = Math.Min(max, s);
            if (Transceiver != null)
            {
                if (Transceiver.Contains("100G")) max = Math.Min(max, 100000);
                else if (Transceiver.Contains("40G")) max = Math.Min(max, 40000);
                else if (Transceiver.Contains("25G")) max = Math.Min(max, 25000);
                else if (Transceiver.Contains("10G")) max = Math.Min(max, 10000);
                else if (Transceiver.Contains("1000Base")) max = Math.Min(max, 1000);
            }
            var peer = PeerIface;
            if (peer != null && peer.Kind != IfKind.PortChannel)
            {
                int pm = peer.Spec?.SpeedMbps ?? 1000;
                if (peer.Cfg.Speed != null && peer.Cfg.Speed != "auto" && int.TryParse(peer.Cfg.Speed, out var ps)) pm = Math.Min(pm, ps);
                if (peer.Transceiver != null && peer.Transceiver.Contains("10G")) pm = Math.Min(pm, 10000);
                if (peer.Transceiver != null && peer.Transceiver.Contains("25G")) pm = Math.Min(pm, 25000);
                max = Math.Min(max, pm);
            }
            return max;
        }
    }

    /// <summary>OSPF・EIGRP のコスト計算に使う帯域(kbps)。bandwidth コマンドで上書き可。</summary>
    public long BandwidthKbps
    {
        get
        {
            if (Cfg.BandwidthKbps.HasValue) return Cfg.BandwidthKbps.Value;
            return Kind switch
            {
                IfKind.Loopback => 8000000,
                IfKind.Tunnel => 100,
                IfKind.Svi => 1000000,
                IfKind.Null => 0,
                _ => (long)(Op.PhyUp || Kind == IfKind.PortChannel ? SpeedMbps : Spec?.SpeedMbps ?? 1000) * 1000
            };
        }
    }

    public int Mtu => Cfg.Mtu ?? (Kind == IfKind.Loopback ? 1514 : Kind == IfKind.Tunnel ? 9976 : Dev.Os == Os.NxOs && Kind == IfKind.Svi ? 1500 : 1500);
    public int IpMtu => Cfg.IpMtu ?? (Kind == IfKind.Tunnel ? 1476 : Math.Min(Mtu, 1500) == 1500 ? Mtu : Mtu);

    /// <summary>設定されている IPv4 アドレス(プライマリ＋セカンダリ)。</summary>
    public IEnumerable<(Ip Addr, Ip Mask)> Addresses()
    {
        if (Op.DhcpAddr.HasValue) yield return (Op.DhcpAddr.Value, Op.DhcpMask.Value);
        if (Cfg.IpAddr.HasValue) yield return (Cfg.IpAddr.Value, Cfg.IpMask.Value);
        foreach (var s in Cfg.Secondaries) yield return s;
    }

    public Ip? PrimaryIp => Op.DhcpAddr ?? Cfg.IpAddr;
    public Ip? PrimaryMask => Op.DhcpAddr.HasValue ? Op.DhcpMask : Cfg.IpMask;
    public Pfx? PrimaryNet => PrimaryIp.HasValue ? Pfx.FromMask(PrimaryIp.Value, PrimaryMask.Value) : null;
    public bool OwnsIp(Ip ip) => Addresses().Any(a => a.Addr == ip);
    public bool OnSubnet(Ip ip) => Addresses().Any(a => Pfx.FromMask(a.Addr, a.Mask).Contains(ip));
    public string Vrf => Cfg.Vrf ?? "";
}

/// <summary>インターフェースの運用状態(収束計算のたびに作り直す)。</summary>
public sealed class IfOp
{
    public bool PhyUp;                 // 物理リンク
    public bool Up;                    // line protocol
    public string Status = "notconnect";
    public string DownReason;
    // L2
    public bool L2;
    public bool Trunk;                 // 運用上トランク
    public int OperVlan;               // アクセス VLAN(トランクなら native)
    public int? OperVoice;
    public VlanSet TrunkActive = new();       // 許可かつ存在する VLAN
    public VlanSet TrunkForwarding = new();   // そのうち STP フォワーディング
    public Iface BundledIn;            // メンバーとして束ねられている Port-channel
    public bool Bundled;
    public char ChFlag = 'D';          // P/I/s/D/H/w
    public string ChReason;
    public List<Iface> Members = new();
    public Dictionary<int, StpPort> Stp = new();
    public string DtpOper;             // show interfaces switchport の Operational Mode
    public bool PvidInconsistent;
    // L3
    public Ip? DhcpAddr, DhcpMask;
    public string Duplex = "full";
    public bool AutoSpeed = true, AutoDuplex = true;
    public bool DuplexMismatch;
    public bool VpcSuspended;
}

public sealed class StpPort
{
    public string Role = "Desg";       // Root / Desg / Altn / Back / Mstr / Dis
    public string State = "FWD";       // FWD / BLK / LRN / LIS / BKN
    public int Cost;
    public int Priority = 128;
    public int Number;
    public bool Edge;
    public string Type = "P2p";
    public string Inconsistent;        // *ROOT_Inc / *PVID_Inc / *TYPE_Inc / *LOOP_Inc
    public bool Forwarding => State == "FWD";
    // 受信した最良 BPDU(表示用)
    public ulong DesignatedRootBid;
    public ulong DesignatedBridgeBid;
    public int DesignatedCost;
    public int DesignatedPortId;
}

/// <summary>ケーブル(2 つの物理インターフェースを結ぶ)。</summary>
public sealed class Link
{
    public Iface A, B;
    public bool Cut;                   // 障害注入: ケーブル断
    public string Cable;               // 表示用
    public Iface Other(Iface i) => i == A ? B : A;
}

/// <summary>Windows ホストの IP 設定。</summary>
public sealed class HostConfig
{
    public bool Dhcp;
    public Ip? Ip, Mask, Gateway;
    public List<Ip> Dns = new();
    public string DnsSuffix;
    public string AdapterName = "イーサネット";
    public string AdapterDescr = "Intel(R) Ethernet Connection (17) I219-LM";
    public bool Team;                  // NIC チーミング(LACP)
    public string TeamName = "Team1";
    public bool IcmpBlocked;           // Windows Defender ファイアウォールでエコー要求を拒否
    // DHCP で得た値(運用状態)
    public Ip? LeaseIp, LeaseMask, LeaseGw, LeaseServer;
    public List<Ip> LeaseDns = new();
    public string LeaseDomain;
    public DateTime LeaseObtained, LeaseExpires;
    public bool Apipa;
    public Ip ApipaIp;
    public bool Released;              // ipconfig /release 後(/renew まで取りにいかない)
    // サーバーとしての役割
    public List<WinDhcpScope> Scopes = new();
    public bool DnsServer, NtpServer;
    public string Roles;               // 表示用(AD DS / DNS / DHCP など)
}
