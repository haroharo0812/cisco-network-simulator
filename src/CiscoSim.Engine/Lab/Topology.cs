using System.Reflection;

namespace CiscoSim.Engine;

/// <summary>
/// 学習用の架空の大企業ネットワーク(Cisco 機器のみ)。
/// 東京本社(3 階層キャンパス＋データセンター＋インターネット境界)、大阪支店(閉域網＋ローカル・ブレイクアウト)、名古屋支店(閉域網のみ)。
/// </summary>
public static class Topology
{
    public const string Password = "Cisco123!";
    public const string User = "netadmin";

    public static Network Build(bool loadConfigs = true)
    {
        var n = new Network();
        n.Loading = true;
        // ---------------- 機器 ----------------
        // 座標はトポロジー図の位置(0-1)
        n.AddDevice("HQ-CORE-01", "C9500-24Y4C", "東京本社", "コア", 0.32f, 0.49f);
        n.AddDevice("HQ-CORE-02", "C9500-24Y4C", "東京本社", "コア", 0.5f, 0.49f);
        n.AddDevice("HQ-DIST-01", "C9500-48Y4C", "東京本社", "ディストリビューション", 0.27f, 0.665f);
        n.AddDevice("HQ-DIST-02", "C9500-48Y4C", "東京本社", "ディストリビューション", 0.54f, 0.665f);
        n.AddDevice("HQ-ACC-01", "C9300-48P", "東京本社", "アクセス(3F 東)", 0.23f, 0.82f);
        n.AddDevice("HQ-ACC-02", "C9300-48P", "東京本社", "アクセス(3F 西)", 0.57f, 0.82f);
        n.AddDevice("HQ-WAN-01", "C8300-1N1S-4T2X", "東京本社", "WAN(閉域網・主)", 0.24f, 0.33f);
        n.AddDevice("HQ-WAN-02", "C8300-1N1S-4T2X", "東京本社", "WAN(閉域網・副)", 0.4f, 0.33f);
        n.AddDevice("HQ-FW-01", "FPR-3110", "東京本社 境界", "インターネット境界 FW(ASA)", 0.7f, 0.33f);
        n.AddDevice("HQ-INET-01", "C8300-1N1S-4T2X", "東京本社 境界", "インターネット境界ルーター", 0.7f, 0.08f);
        n.AddDevice("DC-NX-01", "N9K-C93180YC-FX3", "東京本社 DC", "DC スイッチ(vPC)", 0.79f, 0.53f);
        n.AddDevice("DC-NX-02", "N9K-C93180YC-FX3", "東京本社 DC", "DC スイッチ(vPC)", 0.93f, 0.53f);
        n.AddDevice("CARRIER-PE01", "ASR1001-X", "通信事業者", "閉域網(IP-VPN)PE", 0.31f, 0.08f).CarrierOwned = true;
        n.AddDevice("ISP-A-EDGE01", "ASR1001-X", "ISP", "インターネット接続(ISP-A)", 0.84f, 0.08f).CarrierOwned = true;
        n.AddDevice("BR1-RTR", "C8200-1N-4T", "大阪支店", "拠点ルーター", 0.05f, 0.42f);
        n.AddDevice("BR1-SW", "C9200L-24P-4G", "大阪支店", "拠点スイッチ", 0.05f, 0.64f);
        n.AddDevice("BR2-RTR", "C8200-1N-4T", "名古屋支店", "拠点ルーター", 0.05f, 0.08f);
        // ホスト
        n.AddDevice("PC-SALES-01", "PC", "東京本社", "営業 PC(VLAN 10)", 0.17f, 0.965f);
        n.AddDevice("PC-ENG-01", "PC", "東京本社", "技術 PC(VLAN 20)", 0.29f, 0.965f);
        n.AddDevice("PC-SALES-02", "PC", "東京本社", "営業 PC(VLAN 10)", 0.51f, 0.965f);
        n.AddDevice("PC-ENG-02", "PC", "東京本社", "技術 PC(VLAN 20)", 0.63f, 0.965f);
        n.AddDevice("SRV-AD-01", "SERVER", "東京本社 DC", "AD/DNS/DHCP/NTP", 0.77f, 0.79f);
        n.AddDevice("SRV-FILE-01", "SERVER", "東京本社 DC", "ファイル・サーバー", 0.88f, 0.79f);
        n.AddDevice("SRV-MGMT-01", "SERVER", "東京本社 DC", "監視(syslog/SNMP)", 0.97f, 0.79f);
        n.AddDevice("DMZ-WEB-01", "SERVER", "東京本社 DMZ", "公開 Web サーバー", 0.84f, 0.33f);
        n.AddDevice("PC-BR1-01", "PC", "大阪支店", "支店 PC(VLAN 10)", 0.05f, 0.86f);
        n.AddDevice("PC-BR2-01", "PC", "名古屋支店", "支店 PC", 0.15f, 0.08f);
        n.AddDevice("INET-SRV", "SERVER", "インターネット", "外部の Web サーバー", 0.97f, 0.08f);
        // 障害注入用: 社員が持ち込んだ家庭用スイッチ(工場出荷時の設定のまま STP を動かしている)
        var rogue = n.AddDevice("ROGUE-SW", "C9200L-24P-4G", "東京本社", "持ち込みスイッチ(無許可)", 0.4f, 0.965f);
        rogue.Hidden = true;

        // ---------------- 配線 ----------------
        void C(string a, string ia, string b, string ib, string cable = null) => n.Connect(n[a], ia, n[b], ib, cable);
        C("HQ-CORE-01", "HundredGigE1/0/27", "HQ-CORE-02", "HundredGigE1/0/27");
        C("HQ-CORE-01", "HundredGigE1/0/28", "HQ-CORE-02", "HundredGigE1/0/28");
        C("HQ-CORE-01", "HundredGigE1/0/25", "HQ-DIST-01", "HundredGigE1/0/51");
        C("HQ-CORE-01", "HundredGigE1/0/26", "HQ-DIST-02", "HundredGigE1/0/51");
        C("HQ-CORE-02", "HundredGigE1/0/25", "HQ-DIST-01", "HundredGigE1/0/52");
        C("HQ-CORE-02", "HundredGigE1/0/26", "HQ-DIST-02", "HundredGigE1/0/52");
        C("HQ-DIST-01", "HundredGigE1/0/49", "HQ-DIST-02", "HundredGigE1/0/49");
        C("HQ-DIST-01", "HundredGigE1/0/50", "HQ-DIST-02", "HundredGigE1/0/50");
        n.Connect(n["HQ-DIST-01"], "TwentyFiveGigE1/0/1", n["HQ-ACC-01"], "TenGigabitEthernet1/1/1", null, "SFP-10G-SR", "SFP-10G-SR");
        n.Connect(n["HQ-DIST-02"], "TwentyFiveGigE1/0/1", n["HQ-ACC-01"], "TenGigabitEthernet1/1/2", null, "SFP-10G-SR", "SFP-10G-SR");
        n.Connect(n["HQ-DIST-01"], "TwentyFiveGigE1/0/2", n["HQ-ACC-02"], "TenGigabitEthernet1/1/1", null, "SFP-10G-SR", "SFP-10G-SR");
        n.Connect(n["HQ-DIST-02"], "TwentyFiveGigE1/0/2", n["HQ-ACC-02"], "TenGigabitEthernet1/1/2", null, "SFP-10G-SR", "SFP-10G-SR");
        n.Connect(n["HQ-CORE-01"], "TwentyFiveGigE1/0/1", n["HQ-WAN-01"], "TenGigabitEthernet0/0/4", null, "SFP-10G-SR", "SFP-10G-SR");
        n.Connect(n["HQ-CORE-02"], "TwentyFiveGigE1/0/2", n["HQ-WAN-01"], "TenGigabitEthernet0/0/5", null, "SFP-10G-SR", "SFP-10G-SR");
        n.Connect(n["HQ-CORE-02"], "TwentyFiveGigE1/0/1", n["HQ-WAN-02"], "TenGigabitEthernet0/0/4", null, "SFP-10G-SR", "SFP-10G-SR");
        n.Connect(n["HQ-CORE-01"], "TwentyFiveGigE1/0/2", n["HQ-WAN-02"], "TenGigabitEthernet0/0/5", null, "SFP-10G-SR", "SFP-10G-SR");
        C("HQ-CORE-01", "TwentyFiveGigE1/0/3", "DC-NX-01", "Ethernet1/47");
        C("HQ-CORE-02", "TwentyFiveGigE1/0/3", "DC-NX-01", "Ethernet1/48");
        C("HQ-CORE-01", "TwentyFiveGigE1/0/4", "DC-NX-02", "Ethernet1/47");
        C("HQ-CORE-02", "TwentyFiveGigE1/0/4", "DC-NX-02", "Ethernet1/48");
        n.Connect(n["HQ-CORE-01"], "TwentyFiveGigE1/0/5", n["HQ-FW-01"], "Ethernet1/9", null, "SFP-10G-SR", "SFP-10G-SR");
        C("HQ-FW-01", "Ethernet1/10", "HQ-INET-01", "GigabitEthernet0/0/1");
        C("HQ-FW-01", "Ethernet1/11", "DMZ-WEB-01", "NIC1");
        C("HQ-INET-01", "GigabitEthernet0/0/0", "ISP-A-EDGE01", "GigabitEthernet0/0/0", "INET 光回線(ISP-A)");
        C("ISP-A-EDGE01", "GigabitEthernet0/0/1", "INET-SRV", "NIC1", "INET インターネット");
        C("ISP-A-EDGE01", "GigabitEthernet0/0/2", "BR1-RTR", "GigabitEthernet0/0/2", "INET 光回線(ISP-A)");
        C("HQ-WAN-01", "GigabitEthernet0/0/0", "CARRIER-PE01", "GigabitEthernet0/0/0", "WAN 閉域網(IP-VPN)");
        C("HQ-WAN-02", "GigabitEthernet0/0/0", "CARRIER-PE01", "GigabitEthernet0/0/1", "WAN 閉域網(IP-VPN)");
        C("BR1-RTR", "GigabitEthernet0/0/0", "CARRIER-PE01", "GigabitEthernet0/0/2", "WAN 閉域網(IP-VPN)");
        C("BR2-RTR", "GigabitEthernet0/0/0", "CARRIER-PE01", "GigabitEthernet0/0/3", "WAN 閉域網(IP-VPN)");
        C("BR1-RTR", "GigabitEthernet0/0/1", "BR1-SW", "GigabitEthernet1/1/1");
        C("BR1-SW", "GigabitEthernet1/0/1", "PC-BR1-01", "NIC1");
        C("BR2-RTR", "GigabitEthernet0/0/1", "PC-BR2-01", "NIC1");
        C("HQ-ACC-01", "GigabitEthernet1/0/1", "PC-SALES-01", "NIC1");
        C("HQ-ACC-01", "GigabitEthernet1/0/2", "PC-ENG-01", "NIC1");
        C("HQ-ACC-02", "GigabitEthernet1/0/1", "PC-SALES-02", "NIC1");
        C("HQ-ACC-02", "GigabitEthernet1/0/2", "PC-ENG-02", "NIC1");
        C("DC-NX-01", "Ethernet1/53", "DC-NX-02", "Ethernet1/53");
        C("DC-NX-01", "Ethernet1/54", "DC-NX-02", "Ethernet1/54");
        C("DC-NX-01", "mgmt0", "DC-NX-02", "mgmt0");
        C("DC-NX-01", "Ethernet1/1", "SRV-AD-01", "NIC1");
        C("DC-NX-02", "Ethernet1/1", "SRV-AD-01", "NIC2");
        C("DC-NX-01", "Ethernet1/2", "SRV-FILE-01", "NIC1");
        C("DC-NX-02", "Ethernet1/2", "SRV-FILE-01", "NIC2");
        C("DC-NX-01", "Ethernet1/3", "SRV-MGMT-01", "NIC1");

        // ---------------- ホストの設定 ----------------
        foreach (var name in new[] { "PC-SALES-01", "PC-ENG-01", "PC-SALES-02", "PC-ENG-02", "PC-BR1-01", "PC-BR2-01" })
            n[name].Host.Dhcp = true;
        Static(n["SRV-AD-01"], "10.2.100.10", "255.255.255.0", "10.2.100.1", team: true);
        Static(n["SRV-FILE-01"], "10.2.110.20", "255.255.255.0", "10.2.110.1", team: true);
        Static(n["SRV-MGMT-01"], "10.2.100.20", "255.255.255.0", "10.2.100.1");
        Static(n["DMZ-WEB-01"], "192.168.100.10", "255.255.255.0", "192.168.100.1");
        Static(n["INET-SRV"], "192.0.2.100", "255.255.255.0", "192.0.2.1");
        n["INET-SRV"].Host.Dns.Clear();
        n["DMZ-WEB-01"].Host.Dns.Clear();
        n["INET-SRV"].Host.DnsSuffix = "example.net";
        var ad = n["SRV-AD-01"].Host;
        ad.DnsServer = true; ad.NtpServer = true;
        ad.Roles = "Active Directory ドメイン サービス / DNS / DHCP / NTP(w32time)";
        n["SRV-MGMT-01"].Host.Roles = "syslog / SNMP マネージャー";
        n["SRV-FILE-01"].Host.Roles = "ファイル サーバー";
        n["DMZ-WEB-01"].Host.Roles = "Web サーバー(IIS)。公開アドレス 203.0.113.10(ASA の静的 NAT)";
        n["INET-SRV"].Host.Roles = "インターネット上の Web サーバー(TEST-NET-1)";
        ad.Scopes.Add(Scope("本社 VLAN10 営業", "10.1.10.0/24", "10.1.10.101", "10.1.10.200", "10.1.10.1"));
        ad.Scopes.Add(Scope("本社 VLAN20 技術", "10.1.20.0/24", "10.1.20.101", "10.1.20.200", "10.1.20.1"));
        ad.Scopes.Add(Scope("本社 VLAN30 音声", "10.1.30.0/24", "10.1.30.101", "10.1.30.250", "10.1.30.1"));
        ad.Scopes.Add(Scope("名古屋支店 LAN", "10.12.10.0/24", "10.12.10.101", "10.12.10.200", "10.12.10.1"));

        // ---------------- 設定の読み込み ----------------
        if (loadConfigs)
        {
            foreach (var d in n.Devices.Where(d => !d.IsHost))
            {
                var text = LoadSeed(d.Name);
                if (text == null) continue;
                d.StartupText = Substitute(text, d.Name);
                n.LoadStartup(d);
                d.Cfg.RsaModulus = d.Os == Os.IosXe ? 2048 : null;
                d.StartupSavedAt = d.BootTime.AddHours(-3);
                d.StartupText = d.Os switch
                {
                    Os.IosXe => IosRun.Render(d, forStartup: true),
                    Os.NxOs => NxRun.Render(d, forStartup: true),
                    Os.Asa => AsaRun.Render(d, forStartup: true),
                    _ => d.StartupText
                };
                d.LastConfigChange = d.BootTime.AddHours(-3);
                d.StartupSavedAt = d.BootTime.AddHours(-3);
                d.StartupSavedBy = User;
                d.LastConfigBy = User;
                d.ConfigDirty = false;
            }
        }
        n.Loading = false;
        n.Initial = true;
        n.Converge();
        n.Converge();
        n.Initial = false;
        return n;
    }

    static void Static(Device d, string ip, string mask, string gw, bool team = false)
    {
        var h = d.Host;
        h.Dhcp = false;
        h.Ip = Ip.Parse(ip); h.Mask = Ip.Parse(mask); h.Gateway = Ip.Parse(gw);
        h.Dns = new List<Ip> { Ip.Parse("10.2.100.10") };
        h.DnsSuffix = "corp.example.com";
        h.AdapterDescr = d.P.Pid == "SERVER" ? "Mellanox ConnectX-5 Adapter" : h.AdapterDescr;
        if (team)
        {
            h.Team = true;
            d.GetOrCreate(IfTypes.HostTeam, "1").Mac = d.Ifaces.First(i => i.Kind == IfKind.Nic).Mac;
        }
    }

    static WinDhcpScope Scope(string name, string net, string start, string end, string router)
    {
        Pfx.TryParse(net, out var p);
        return new WinDhcpScope { Name = name, Net = p, Start = Ip.Parse(start), End = Ip.Parse(end), Router = Ip.Parse(router), Dns = { Ip.Parse("10.2.100.10") }, Domain = "corp.example.com", LeaseDays = 8 };
    }

    public static string LoadSeed(string name)
    {
        var asm = Assembly.GetExecutingAssembly();
        using var s = asm.GetManifestResourceStream("Seed." + name + ".cfg");
        if (s == null) return null;
        using var r = new StreamReader(s);
        return r.ReadToEnd();
    }

    static readonly Dictionary<string, string> HashCache = new();

    /// <summary>{{SECRET}} などをハッシュに置き換える(機器ごとに決まったソルト)。</summary>
    public static string Substitute(string text, string device)
    {
        string H(string pw, string saltSeed)
        {
            var key = pw + "|" + saltSeed;
            lock (HashCache)
                if (HashCache.TryGetValue(key, out var h)) return h;
            const string itoa = "./0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz";
            var salt = new char[14];
            int x = Math.Abs(saltSeed.GetHashCode(StringComparison.Ordinal)) | 1;
            uint v = 2166136261;
            foreach (var ch in saltSeed) { v ^= ch; v *= 16777619; }
            for (int i = 0; i < 14; i++) { v ^= v << 13; v ^= v >> 17; v ^= v << 5; salt[i] = itoa[(int)(v % 64)]; }
            var hash = CiscoPassword.Hash9(pw, new string(salt));
            lock (HashCache) HashCache[key] = hash;
            return hash;
        }
        string Nx(string pw, string saltSeed)
        {
            const string itoa = "./0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz";
            uint v = 2166136261;
            foreach (var ch in saltSeed) { v ^= ch; v *= 16777619; }
            var salt = new char[6];
            for (int i = 0; i < 6; i++) { v ^= v << 13; v ^= v >> 17; v ^= v << 5; salt[i] = itoa[(int)(v % 64)]; }
            return CiscoPassword.Sha256Crypt(pw, new string(salt));
        }
        if (text.Contains("{{ASASECRET}}"))
        {
            var salt = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(device + ":asa"))[..16];
            text = text.Replace("{{ASASECRET}}", CiscoPassword.AsaPbkdf2(Password, salt));
        }
        if (text.Contains("{{NXSECRET}}")) text = text.Replace("{{NXSECRET}}", Nx(Password, device + ":nx"));
        return text.Replace("{{SECRET}}", H(Password, device + ":user")).Replace("{{ENABLE}}", H(Password, device + ":enable"));
    }
}
