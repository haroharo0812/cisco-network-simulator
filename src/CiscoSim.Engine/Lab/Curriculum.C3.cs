namespace CiscoSim.Engine;

public static partial class Curriculum
{
    // =====================================================================
    // コース 3: ゲートウェイと IP サービス
    // =====================================================================
    static Lesson L10() => new()
    {
        Id = "L10", Title = "SVI と HSRP(デフォルト・ゲートウェイの冗長化)",
        Intro = """
            PC のデフォルト・ゲートウェイは HQ-DIST-01/02 の SVI(interface Vlan10 など)です。
            ところが 1 台だけをゲートウェイにすると、その機器が止まったとき PC は外に出られません。
            HSRP(Hot Standby Router Protocol)は、2 台で 1 つの「仮想 IP アドレス」を共有し、
            普段は Active の 1 台が応答、止まったら Standby が引き継ぐ仕組みです。

            VLAN 10 の場合
              HQ-DIST-01 Vlan10 10.1.10.2(priority 110、Active)
              HQ-DIST-02 Vlan10 10.1.10.3(priority 100、Standby)
              仮想 IP 10.1.10.1(PC のゲートウェイ)、仮想 MAC 0000.0c9f.f00a(HSRP v2、グループ 10)
            preempt を設定すると、優先度の高い機器が復帰したときに Active を取り返します。
            さらに track で上り(コア向け)のリンクを監視し、上りが切れたら priority を下げて Active を譲ります。
            """,
        Note = """
            ・実機の切り替えは hold time(既定 10 秒)が経つまでかかります。シミュレーターは即時に切り替えます。
            ・HSRP の hello には MD5 認証(standby 10 authentication md5 key-string ...)を付けています。キーが違うと別グループ扱いになり、両方が Active になります。
            """,
        Steps =
        {
            Step("HQ-DIST-01", "HQ-DIST-01 で HSRP の一覧を表示してください。",
                "HQ-DIST-01: show standby brief",
                c => Ok(c.Ran("HQ-DIST-01", @"^show standby brief"), "show standby brief を実行してください。"),
                "Vl10 は Active(自分)、Standby は 10.1.10.3、Virtual IP は 10.1.10.1 です。P は preempt が有効の印です。"),
            Step("PC-SALES-01", "PC-SALES-01 から DC の AD サーバー(10.2.100.10)へ ping してください。",
                "PC-SALES-01: ping 10.2.100.10",
                c => Ok(c.Ran("PC-SALES-01", @"^ping .*10\.2\.100\.10"), "PC-SALES-01 で ping 10.2.100.10 を実行してください。"),
                "PC はゲートウェイ 10.1.10.1(仮想 IP)にパケットを送り、Active の HQ-DIST-01 がコアへ転送します。「パケットの旅」タブで経路を確認できます。",
                null, "PACKET"),
            Step("HQ-DIST-01", "障害: HQ-DIST-01 の電源が落ちます(メニューまたは模範解答)。",
                "!POWER HQ-DIST-01 off",
                c => Ok(!c["HQ-DIST-01"].PoweredOn, "HQ-DIST-01 の電源を切ってください(メニュー「障害を起こす」→「電源を切る」)。"),
                "HQ-DIST-02 の HSRP が Standby → Active に変わるログが出ます。",
                null, "EVENTS"),
            Step("HQ-DIST-02", "HQ-DIST-02 で HSRP の一覧を表示して、VLAN 10 の Active が HQ-DIST-02 に移ったことを確認してください。",
                "HQ-DIST-02: show standby brief",
                c => Ok(c["HQ-DIST-02"].Op.Hsrp.Any(h => h.Iface.Num == "10" && h.State == "Active") && c.Ran("HQ-DIST-02", @"^show standby brief"), "HQ-DIST-02 で show standby brief を実行してください。"),
                "Vl10 が Active、Standby は unknown(相手がいない)になりました。"),
            Step("PC-SALES-01", "PC-SALES-01 からもう一度 10.2.100.10 へ ping して、通信が続いていることを確認してください。",
                "PC-SALES-01: ping 10.2.100.10",
                c => Ok(Reach(c, "PC-SALES-01", "10.2.100.10") && c.Journal.Count(j => j.Dev?.Name == "PC-SALES-01" && j.Canon?.StartsWith("ping") == true) >= 2, "PC-SALES-01 で ping 10.2.100.10 をもう一度実行してください。"),
                "PC のゲートウェイ設定(10.1.10.1)は変わっていないのに、HQ-DIST-02 が代わりに応答しています。これが HSRP の効果です。",
                null, "PACKET"),
            Step("HQ-DIST-01", "HQ-DIST-01 の電源を入れてください。preempt により Active を取り返すことを確認します。",
                "!POWER HQ-DIST-01 on",
                c => Ok(c["HQ-DIST-01"].PoweredOn && c["HQ-DIST-01"].Op.Hsrp.Any(h => h.Iface.Num == "10" && h.State == "Active"), "HQ-DIST-01 の電源を入れてください。"),
                "起動後、priority 110 の HQ-DIST-01 が preempt で Active に戻りました(実機では preempt delay を設定して、ルーティングが整うまで待たせることもあります)。",
                null, "EVENTS"),
        }
    };

    static Lesson L11() => new()
    {
        Id = "L11", Title = "DHCP リレーと Windows の DHCP サーバー",
        Intro = """
            本社の PC は DHCP で IP アドレスを受け取ります。DHCP サーバーは DC の SRV-AD-01(Windows Server 2025)です。
            ところが DHCP の最初の要求(DHCPDISCOVER)はブロードキャストなので、ルーターを越えられません。
            そこでゲートウェイの SVI に「ip helper-address 10.2.100.10」を設定し、
            ブロードキャストをユニキャストに変えてサーバーへ中継(リレー)させます。

            リレーのとき、ルーターは要求に「giaddr」(受け取った SVI のアドレス、例 10.1.10.2)を入れます。
            サーバーは giaddr を見て「10.1.10.0/24 のスコープ」から貸し出すアドレスを選びます。

            このレッスンでは、わざとリレーを外して PC がアドレスを取れなくなる様子(APIPA 169.254.x.x)を確かめ、元に戻します。
            """,
        Note = """
            ・HSRP の 2 台(HQ-DIST-01/02)の両方に helper-address を入れます。片方だけだと、そちらが止まったときに DHCP が使えなくなります。
            ・Windows の DHCP サーバーのコマンドは PowerShell で実行します(powershell と入力すると切り替わります)。
            ・アクセス・スイッチでは DHCP スヌーピングを有効にしています(上りのトランクだけを trust)。
            """,
        Steps =
        {
            Step("PC-SALES-01", "PC-SALES-01 で、IP アドレスの詳しい設定を表示してください(DHCP サーバーのアドレスとリース期間)。",
                "PC-SALES-01: ipconfig /all",
                c => Ok(c.Ran("PC-SALES-01", @"^ipconfig /all"), "PC-SALES-01 で ipconfig /all を実行してください。"),
                "DHCP サーバー 10.2.100.10、リース期間は 8 日(Windows の DHCP サーバーの既定)です。"),
            Step("HQ-DIST-01", "HQ-DIST-01 の interface Vlan10 の設定を表示して、ip helper-address を確認してください。",
                "HQ-DIST-01: show running-config interface Vlan10",
                c => Ok(c.Ran("HQ-DIST-01", @"^show running-config interface Vlan10"), "show running-config interface Vlan10 を実行してください。"),
                "ip helper-address 10.2.100.10 が DHCP の中継先です。"),
            Step("SRV-AD-01", "SRV-AD-01 で PowerShell を起動し、10.1.10.0 のスコープで貸し出し中のアドレスを表示してください。",
                "SRV-AD-01: powershell\nSRV-AD-01: Get-DhcpServerv4Lease -ScopeId 10.1.10.0",
                c => Ok(c.Ran("SRV-AD-01", @"^get-dhcpserverv4lease"), "SRV-AD-01 で powershell → Get-DhcpServerv4Lease -ScopeId 10.1.10.0 を実行してください。"),
                "PC-SALES-01 と PC-SALES-02 の MAC アドレスと、貸し出したアドレスの対応が分かります。"),
            Step("HQ-DIST-01", "実験: HQ-DIST-01 と HQ-DIST-02 の Vlan10 から ip helper-address を削除してください。",
                "HQ-DIST-01: configure terminal\nHQ-DIST-01: interface Vlan10\nHQ-DIST-01: no ip helper-address 10.2.100.10\nHQ-DIST-01: end\nHQ-DIST-02: configure terminal\nHQ-DIST-02: interface Vlan10\nHQ-DIST-02: no ip helper-address 10.2.100.10\nHQ-DIST-02: end",
                c => Ok(If(c, "HQ-DIST-01", "Vlan10").Cfg.Helpers.Count == 0 && If(c, "HQ-DIST-02", "Vlan10").Cfg.Helpers.Count == 0, "HQ-DIST-01 と HQ-DIST-02 の両方で、interface Vlan10 に no ip helper-address 10.2.100.10 を設定してください。"),
                "すでに貸し出したアドレスはリース期間中そのまま使えるので、すぐには困りません。"),
            Step("PC-SALES-01", "PC-SALES-01 でアドレスを解放して、取り直してください(/release → /renew)。",
                "PC-SALES-01: ipconfig /release\nPC-SALES-01: ipconfig /renew",
                c => Ok(HostIp(c, "PC-SALES-01").Ip is Ip ip && ip.ToString().StartsWith("169.254."), "PC-SALES-01 で ipconfig /release のあと ipconfig /renew を実行してください。"),
                "DHCP サーバーに届かないため、Windows は 169.254.x.x(APIPA、リンクローカル)を自分で付けました。ゲートウェイがないので、ほかのネットワークとは通信できません。"),
            Step("HQ-DIST-01", "両方の Vlan10 に ip helper-address を戻し、PC-SALES-01 でアドレスを取り直してください。",
                "HQ-DIST-01: configure terminal\nHQ-DIST-01: interface Vlan10\nHQ-DIST-01: ip helper-address 10.2.100.10\nHQ-DIST-01: end\nHQ-DIST-02: configure terminal\nHQ-DIST-02: interface Vlan10\nHQ-DIST-02: ip helper-address 10.2.100.10\nHQ-DIST-02: end\nPC-SALES-01: ipconfig /renew",
                c => Ok(HostIp(c, "PC-SALES-01").Ip is Ip ip && Pfx.TryParse("10.1.10.0/24", out var p) && p.Contains(ip), "helper-address を戻してから PC-SALES-01 で ipconfig /renew を実行してください。"),
                "10.1.10.x が付きました。DHCP はネットワーク機器(リレー)とサーバーの両方がそろって初めて動きます。"),
        }
    };

    static Lesson L12() => new()
    {
        Id = "L12", Title = "静的経路と IP SLA(支店のインターネット回線)",
        Intro = """
            大阪支店(BR1-RTR)は、社内向けの閉域網(IP-VPN)とは別に、インターネット回線を持っています(ローカル・ブレイクアウト)。
            インターネット宛て(0.0.0.0/0)は、ISP のルーター 198.51.100.5 へ向けた静的経路で送ります。

            ただし、回線の先で障害が起きても、ルーターのポートは up のままのことがあります(光回線の終端装置の先で切れた場合など)。
            IP SLA は ISP のルーターへ定期的に ping を打ち、応答がなくなったら track で静的経路を取り下げます。
              ip sla 1 / icmp-echo 198.51.100.5 source-interface GigabitEthernet0/0/2 / frequency 10
              track 10 ip sla 1 reachability
              ip route 0.0.0.0 0.0.0.0 198.51.100.5 name LOCAL-INTERNET track 10
            静的経路が消えると、閉域網から BGP で受け取っている既定経路(本社経由のインターネット)が代わりに使われます。
            """,
        Note = """
            ・実機では IP SLA の失敗を検知するまで frequency(10 秒)×回数の時間がかかります。シミュレーターは即時に判定します。
            ・支店からのインターネット通信は、BR1-RTR の NAT(PAT)で送信元をインターネット側のアドレスに変えて出ていきます。
            """,
        Steps =
        {
            Step("BR1-RTR", "BR1-RTR で静的経路を表示してください。",
                "BR1-RTR: show ip route static",
                c => Ok(c.Ran("BR1-RTR", @"^show ip route static"), "BR1-RTR で show ip route static を実行してください。"),
                "S* 0.0.0.0/0 [1/0] via 198.51.100.5 が既定経路(Gateway of last resort)です。"),
            Step("BR1-RTR", "track と IP SLA の状態を表示してください。",
                "BR1-RTR: show track\nBR1-RTR: show ip sla statistics",
                c => Ok(c.Ran("BR1-RTR", @"^show track") && c.Ran("BR1-RTR", @"^show ip sla statistics"), "show track と show ip sla statistics を実行してください。"),
                "Track 10 は Reachability is Up、IP SLA の最後の結果は OK です。"),
            Step("PC-BR1-01", "PC-BR1-01 からインターネットのサーバー(192.0.2.100)への経路を調べてください。",
                "PC-BR1-01: tracert -d 192.0.2.100",
                c => Ok(c.Ran("PC-BR1-01", @"^tracert"), "PC-BR1-01 で tracert -d 192.0.2.100 を実行してください。"),
                "BR1-RTR(10.11.10.1)→ ISP(198.51.100.5)→ 宛先 と、支店から直接インターネットへ出ています。"),
            Step("BR1-RTR", "障害: BR1-RTR のインターネット回線(Gi0/0/2)のケーブルが切れます。",
                "!CUT BR1-RTR GigabitEthernet0/0/2",
                c => Ok(If(c, "BR1-RTR", "GigabitEthernet0/0/2").Link?.Cut == true, "BR1-RTR Gi0/0/2 のケーブルを抜いてください。"),
                "%TRACK-6-STATE: 10 ip sla 1 reachability Up -> Down が出て、静的経路が取り下げられました。",
                null, "EVENTS"),
            Step("BR1-RTR", "既定経路がどこから来ているか確認してください。",
                "BR1-RTR: show ip route 0.0.0.0",
                c => Ok(c.Ran("BR1-RTR", @"^show ip route 0\.0\.0\.0") && c["BR1-RTR"].Op.RibOf("").Any(r => r.P.Len == 0 && r.Code.StartsWith("B")), "ケーブルを抜いた後で show ip route 0.0.0.0 を実行してください。"),
                "Known via \"bgp 65011\"(閉域網から受け取った既定経路)に切り替わりました。インターネット通信は本社の FW 経由になります。"),
            Step("PC-BR1-01", "PC-BR1-01 からもう一度 192.0.2.100 への経路を調べ、本社経由になったことを確認してください。回線は元に戻しておきます。",
                "PC-BR1-01: tracert -d 192.0.2.100\n!RESTORE BR1-RTR GigabitEthernet0/0/2",
                c => Ok(c.Journal.Count(j => j.Dev?.Name == "PC-BR1-01" && j.Canon?.StartsWith("tracert") == true) >= 2 && If(c, "BR1-RTR", "GigabitEthernet0/0/2").Link?.Cut == false, "tracert をもう一度実行し、BR1-RTR Gi0/0/2 のケーブルを挿し直してください。"),
                "閉域網(172.16.x.x)を通って本社へ入り、HQ-FW-01 の NAT でインターネットへ出ています(FW は TTL を減らさないので tracert に現れません)。"),
        }
    };
}
