namespace CiscoSim.Engine;

public enum Os { IosXe, NxOs, Asa, Windows }

/// <summary>物理ポートの並び(型・番号の範囲・媒体)。</summary>
public sealed class PortSpec
{
    public IfType Type;
    public string Prefix;       // "1/0/"
    public int From, To;
    public int SpeedMbps;       // 最大速度
    public string Media;        // 銅線ポートの媒体名(光ポートは null = 装着するトランシーバーで決まる)
    public bool Mgmt;
}

/// <summary>機種の定義。</summary>
public sealed class Platform
{
    public string Pid;              // C9300-48P
    public Os Os;
    public bool IsSwitch;           // 既定で switchport
    public bool IsL3Capable = true;
    public string Family;           // Catalyst 9300 Series
    public string CdpPlatform;      // show cdp の Platform 列
    public string Image;            // CAT9K_IOSXE など
    public string SwVersion;        // 17.15.3
    public string SwLabel;          // 17.15.03
    public string RomVersion;
    public long MemKb;
    public string Cpu;
    public List<PortSpec> Ports = new();
    public IfType[] Types;          // この機種で使えるインターフェースの型
    public string SerialPrefix;
    public string LicenseLevel;
    public string SysImage;         // System image file is "..."
    public string Description;      // 画面の説明(日本語)

    public static readonly Dictionary<string, Platform> All = Build();

    static Dictionary<string, Platform> Build()
    {
        var d = new Dictionary<string, Platform>();
        var iosSwitchTypes = new[] { IfTypes.IosGi, IfTypes.IosTe, IfTypes.IosTwe, IfTypes.IosFo, IfTypes.IosHu, IfTypes.IosAp, IfTypes.IosBt, IfTypes.IosPo, IfTypes.IosVlan, IfTypes.IosLo, IfTypes.IosTu, IfTypes.IosNull };
        var iosRouterTypes = new[] { IfTypes.IosGi, IfTypes.IosTe, IfTypes.IosPo, IfTypes.IosLo, IfTypes.IosTu, IfTypes.IosNull };

        d["C9300-48P"] = new Platform
        {
            Pid = "C9300-48P", Os = Os.IosXe, IsSwitch = true, Family = "Catalyst 9300", CdpPlatform = "C9300-48P",
            Image = "CAT9K_IOSXE", SwVersion = "17.15.3", SwLabel = "17.15.03", RomVersion = "17.12.1r[FC2]", MemKb = 1333273,
            Cpu = "cisco C9300-48P (X86) processor with 1333273K/6147K bytes of memory.", SerialPrefix = "FOC",
            LicenseLevel = "network-advantage", SysImage = "flash:packages.conf",
            Types = iosSwitchTypes.Where(t => t != IfTypes.IosTwe && t != IfTypes.IosHu && t != IfTypes.IosFo).ToArray(),
            Description = "アクセス・スイッチ(48 ポート PoE+、アップリンク 10G×8: C9300-NM-8X)",
            Ports =
            {
                new PortSpec { Type = IfTypes.IosGi, Prefix = "0/", From = 0, To = 0, SpeedMbps = 1000, Media = "10/100/1000BaseTX", Mgmt = true },
                new PortSpec { Type = IfTypes.IosGi, Prefix = "1/0/", From = 1, To = 48, SpeedMbps = 1000, Media = "10/100/1000BaseTX" },
                new PortSpec { Type = IfTypes.IosTe, Prefix = "1/1/", From = 1, To = 8, SpeedMbps = 10000 },
                new PortSpec { Type = IfTypes.IosAp, Prefix = "1/0/", From = 1, To = 1, SpeedMbps = 1000, Media = "App-hosting port" },
                new PortSpec { Type = IfTypes.IosBt, Prefix = "0/", From = 4, To = 4, SpeedMbps = 0, Media = "Bluetooth" },
            }
        };
        d["C9200L-24P-4G"] = new Platform
        {
            Pid = "C9200L-24P-4G", Os = Os.IosXe, IsSwitch = true, Family = "Catalyst 9200", CdpPlatform = "C9200L-24P-4G",
            Image = "CAT9K_LITE_IOSXE", SwVersion = "17.15.3", SwLabel = "17.15.03", RomVersion = "17.12.1r", MemKb = 1048576,
            Cpu = "cisco C9200L-24P-4G (ARM64) processor with 572594K/3071K bytes of memory.", SerialPrefix = "JAE",
            LicenseLevel = "network-essentials", SysImage = "flash:packages.conf",
            Types = new[] { IfTypes.IosGi, IfTypes.IosPo, IfTypes.IosVlan, IfTypes.IosLo, IfTypes.IosNull },
            Description = "拠点用アクセス・スイッチ(24 ポート PoE+、アップリンク 1G SFP×4)",
            Ports =
            {
                new PortSpec { Type = IfTypes.IosGi, Prefix = "1/0/", From = 1, To = 24, SpeedMbps = 1000, Media = "10/100/1000BaseTX" },
                new PortSpec { Type = IfTypes.IosGi, Prefix = "1/1/", From = 1, To = 4, SpeedMbps = 1000 },
            }
        };
        d["C9500-48Y4C"] = new Platform
        {
            Pid = "C9500-48Y4C", Os = Os.IosXe, IsSwitch = true, Family = "Catalyst 9500", CdpPlatform = "C9500-48Y4C",
            Image = "CAT9K_IOSXE", SwVersion = "17.15.3", SwLabel = "17.15.03", RomVersion = "17.12.1r", MemKb = 1863083,
            Cpu = "cisco C9500-48Y4C (X86) processor with 1863083K/6147K bytes of memory.", SerialPrefix = "CAT",
            LicenseLevel = "network-advantage", SysImage = "flash:packages.conf",
            Types = iosSwitchTypes.Where(t => t != IfTypes.IosAp && t != IfTypes.IosBt && t != IfTypes.IosFo).ToArray(),
            Description = "ディストリビューション・スイッチ(25G×48、100G×4)",
            Ports =
            {
                new PortSpec { Type = IfTypes.IosGi, Prefix = "0/", From = 0, To = 0, SpeedMbps = 1000, Media = "10/100/1000BaseTX", Mgmt = true },
                new PortSpec { Type = IfTypes.IosTwe, Prefix = "1/0/", From = 1, To = 48, SpeedMbps = 25000 },
                new PortSpec { Type = IfTypes.IosHu, Prefix = "1/0/", From = 49, To = 52, SpeedMbps = 100000 },
            }
        };
        d["C9500-24Y4C"] = new Platform
        {
            Pid = "C9500-24Y4C", Os = Os.IosXe, IsSwitch = true, Family = "Catalyst 9500", CdpPlatform = "C9500-24Y4C",
            Image = "CAT9K_IOSXE", SwVersion = "17.15.3", SwLabel = "17.15.03", RomVersion = "17.12.1r", MemKb = 1863083,
            Cpu = "cisco C9500-24Y4C (X86) processor with 1863083K/6147K bytes of memory.", SerialPrefix = "CAT",
            LicenseLevel = "network-advantage", SysImage = "flash:packages.conf",
            Types = iosSwitchTypes.Where(t => t != IfTypes.IosAp && t != IfTypes.IosBt && t != IfTypes.IosFo).ToArray(),
            Description = "コア・スイッチ(25G×24、100G×4)",
            Ports =
            {
                new PortSpec { Type = IfTypes.IosGi, Prefix = "0/", From = 0, To = 0, SpeedMbps = 1000, Media = "10/100/1000BaseTX", Mgmt = true },
                new PortSpec { Type = IfTypes.IosTwe, Prefix = "1/0/", From = 1, To = 24, SpeedMbps = 25000 },
                new PortSpec { Type = IfTypes.IosHu, Prefix = "1/0/", From = 25, To = 28, SpeedMbps = 100000 },
            }
        };
        d["C8300-1N1S-4T2X"] = new Platform
        {
            Pid = "C8300-1N1S-4T2X", Os = Os.IosXe, IsSwitch = false, Family = "Catalyst 8300", CdpPlatform = "C8300-1N1S-4T2X",
            Image = "c8000be", SwVersion = "17.15.3", SwLabel = "17.15.03", RomVersion = "17.12(1r)", MemKb = 3753602,
            Cpu = "cisco C8300-1N1S-4T2X (1RU) processor with 3753602K/6147K bytes of memory.", SerialPrefix = "FDO",
            LicenseLevel = "network-advantage", SysImage = "bootflash:packages.conf",
            Types = iosRouterTypes, Description = "WAN ルーター(1G×4、10G SFP+×2)",
            Ports =
            {
                new PortSpec { Type = IfTypes.IosGi, Prefix = "", From = 0, To = 0, SpeedMbps = 1000, Media = "RJ45", Mgmt = true },
                new PortSpec { Type = IfTypes.IosGi, Prefix = "0/0/", From = 0, To = 3, SpeedMbps = 1000, Media = "RJ45" },
                new PortSpec { Type = IfTypes.IosTe, Prefix = "0/0/", From = 4, To = 5, SpeedMbps = 10000 },
            }
        };
        d["C8200-1N-4T"] = new Platform
        {
            Pid = "C8200-1N-4T", Os = Os.IosXe, IsSwitch = false, Family = "Catalyst 8200", CdpPlatform = "C8200-1N-4T",
            Image = "c8000be", SwVersion = "17.15.3", SwLabel = "17.15.03", RomVersion = "17.12(1r)", MemKb = 3753602,
            Cpu = "cisco C8200-1N-4T (1RU) processor with 3753602K/6147K bytes of memory.", SerialPrefix = "FGL",
            LicenseLevel = "network-advantage", SysImage = "bootflash:packages.conf",
            Types = iosRouterTypes.Where(t => t != IfTypes.IosTe).ToArray(), Description = "拠点ルーター(1G×4)",
            Ports =
            {
                new PortSpec { Type = IfTypes.IosGi, Prefix = "0/0/", From = 0, To = 3, SpeedMbps = 1000, Media = "RJ45" },
            }
        };
        d["ASR1001-X"] = new Platform
        {
            Pid = "ASR1001-X", Os = Os.IosXe, IsSwitch = false, Family = "ASR 1000", CdpPlatform = "ASR1001-X",
            Image = "X86_64_LINUX_IOSD-UNIVERSALK9-M", SwVersion = "17.15.3", SwLabel = "17.15.03", RomVersion = "16.9(4r)", MemKb = 3756430,
            Cpu = "cisco ASR1001-X (1NG) processor (revision 1NG) with 3756430K/6147K bytes of memory.", SerialPrefix = "FXS",
            LicenseLevel = "advipservices", SysImage = "bootflash:packages.conf",
            Types = iosRouterTypes, Description = "通信事業者の PE ルーター / ISP ルーター",
            Ports =
            {
                new PortSpec { Type = IfTypes.IosGi, Prefix = "", From = 0, To = 0, SpeedMbps = 1000, Media = "RJ45", Mgmt = true },
                new PortSpec { Type = IfTypes.IosGi, Prefix = "0/0/", From = 0, To = 5, SpeedMbps = 1000 },
                new PortSpec { Type = IfTypes.IosTe, Prefix = "0/1/", From = 0, To = 1, SpeedMbps = 10000 },
            }
        };
        d["N9K-C93180YC-FX3"] = new Platform
        {
            Pid = "N9K-C93180YC-FX3", Os = Os.NxOs, IsSwitch = true, Family = "Nexus 9000", CdpPlatform = "N9K-C93180YC-FX3",
            Image = "nxos64-cs", SwVersion = "10.4(5)", SwLabel = "10.4(5)", RomVersion = "05.51", MemKb = 32810112,
            Cpu = "cisco Nexus9000 C93180YC-FX3 Chassis", SerialPrefix = "FDO",
            LicenseLevel = "NX-OS Essentials", SysImage = "bootflash:///nxos64-cs.10.4.5.M.bin",
            Types = new[] { IfTypes.NxEth, IfTypes.NxMgmt, IfTypes.NxPo, IfTypes.NxLo, IfTypes.NxVlan },
            Description = "データセンター・スイッチ(25G×48、100G×6)",
            Ports =
            {
                new PortSpec { Type = IfTypes.NxMgmt, Prefix = "", From = 0, To = 0, SpeedMbps = 1000, Media = "RJ45", Mgmt = true },
                new PortSpec { Type = IfTypes.NxEth, Prefix = "1/", From = 1, To = 48, SpeedMbps = 25000 },
                new PortSpec { Type = IfTypes.NxEth, Prefix = "1/", From = 49, To = 54, SpeedMbps = 100000 },
            }
        };
        d["FPR-3110"] = new Platform
        {
            Pid = "FPR-3110", Os = Os.Asa, IsSwitch = false, Family = "Secure Firewall 3110", CdpPlatform = "FPR-3110",
            Image = "cisco-asa-fp3k", SwVersion = "9.22(1)2", SwLabel = "9.22(1)2", RomVersion = "1.1.08", MemKb = 32768000,
            Cpu = "Cisco Secure Firewall 3110 Threat Defense, 1 CPU (16 cores)", SerialPrefix = "JMX",
            LicenseLevel = "Essentials", SysImage = "disk0:/installables/switch/fxos-k8-fp3k-lfbff.2.16.1.bin",
            Types = new[] { IfTypes.AsaEth, IfTypes.AsaMgmt },
            Description = "インターネット境界ファイアウォール(ASA ソフトウェア)",
            Ports =
            {
                new PortSpec { Type = IfTypes.AsaEth, Prefix = "1/", From = 1, To = 8, SpeedMbps = 1000, Media = "RJ45" },
                new PortSpec { Type = IfTypes.AsaEth, Prefix = "1/", From = 9, To = 16, SpeedMbps = 10000 },
                new PortSpec { Type = IfTypes.AsaMgmt, Prefix = "1/", From = 1, To = 1, SpeedMbps = 1000, Media = "RJ45", Mgmt = true },
            }
        };
        d["PC"] = new Platform
        {
            Pid = "PC", Os = Os.Windows, IsSwitch = false, IsL3Capable = false, Family = "Windows 11 Enterprise", CdpPlatform = "",
            Types = new[] { IfTypes.HostNic, IfTypes.HostTeam }, Description = "社員用 PC(Windows 11)",
            Ports = { new PortSpec { Type = IfTypes.HostNic, Prefix = "", From = 1, To = 1, SpeedMbps = 1000, Media = "RJ45" } }
        };
        d["SERVER"] = new Platform
        {
            Pid = "SERVER", Os = Os.Windows, IsSwitch = false, IsL3Capable = false, Family = "Windows Server 2025", CdpPlatform = "",
            Types = new[] { IfTypes.HostNic, IfTypes.HostTeam }, Description = "サーバー(Windows Server 2025)",
            Ports = { new PortSpec { Type = IfTypes.HostNic, Prefix = "", From = 1, To = 2, SpeedMbps = 25000 } }
        };
        return d;
    }
}
