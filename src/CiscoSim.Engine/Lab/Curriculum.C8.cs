namespace CiscoSim.Engine;

public static partial class Curriculum
{
    // =====================================================================
    // コース 8: 総合トラブルシューティング
    // =====================================================================
    static Lesson L26() => new()
    {
        Id = "L26", Title = "PC が IP アドレスを取れない",
        Intro = """
            「3 階西(HQ-ACC-02)の PC がネットワークにつながらない。ipconfig を見ると 169.254 になっている」という問い合わせです。
            DHCP のトラブルは、次の順に切り分けます。
              1. PC のリンクは上がっているか(ポートの状態・VLAN)
              2. DHCP の要求はゲートウェイまで届いているか(DHCP スヌーピング・トランク)
              3. リレー(ip helper-address)とサーバーまでの経路はあるか
              4. サーバーにスコープと空きアドレスがあるか

            DHCP スヌーピングは、アクセス・スイッチで「DHCP サーバーからの応答(OFFER/ACK)は trust にしたポートからしか受け付けない」機能です。
            偽の DHCP サーバー対策ですが、上り(ゲートウェイ側)のポートを trust にし忘れると、正規の応答まで捨ててしまいます。
            """,
        Note = """
            ・最初の手順で障害を仕込みます(模範解答の実行でも構いません)。そのあとは、自分で原因を探してみてください。
            ・show ip dhcp snooping の「Interface / Trusted」の表に、trust にしたポートが出ます。
            """,
        Steps =
        {
            Step("HQ-ACC-02", "障害の準備: HQ-ACC-02 の上り 2 本(Te1/1/1-2)から ip dhcp snooping trust を外し、PC-ENG-02 のアドレスを取り直させます(模範解答を実行してください)。",
                "HQ-ACC-02: configure terminal\nHQ-ACC-02: interface range TenGigabitEthernet1/1/1 - 2\nHQ-ACC-02: no ip dhcp snooping trust\nHQ-ACC-02: end\nPC-ENG-02: ipconfig /release\nPC-ENG-02: ipconfig /renew",
                c => Ok(!If(c, "HQ-ACC-02", "TenGigabitEthernet1/1/1").Cfg.DhcpSnoopTrust && !If(c, "HQ-ACC-02", "TenGigabitEthernet1/1/2").Cfg.DhcpSnoopTrust && HostIp(c, "PC-ENG-02").Ip?.ToString().StartsWith("169.254.") == true,
                    "模範解答を実行して障害を仕込んでください。"),
                "PC-ENG-02 は 169.254.x.x になりました。ここから原因を探します。"),
            Step("PC-ENG-02", "PC-ENG-02 で IP の設定を確認してください。",
                "PC-ENG-02: ipconfig /all",
                c => Ok(c.Journal.Any(j => j.Dev?.Name == "PC-ENG-02" && j.Canon == "ipconfig /all"), "PC-ENG-02 で ipconfig /all を実行してください。"),
                "自動構成 IPv4 アドレス 169.254.x.x、デフォルト ゲートウェイなし … DHCP の応答が 1 つも届いていません。"),
            Step("HQ-ACC-02", "HQ-ACC-02 で PC-ENG-02 のポート(Gi1/0/2)の状態と VLAN を確認してください。",
                "HQ-ACC-02: show interfaces status",
                c => Ok(c.Ran("HQ-ACC-02", @"^show interfaces (GigabitEthernet1/0/2 )?status"), "HQ-ACC-02 で show interfaces status を実行してください。"),
                "Gi1/0/2 は connected、VLAN 20 です。リンクと VLAN は正常なので、原因はもっと上流にあります。"),
            Step("HQ-ACC-02", "DHCP スヌーピングの設定と、trust のポートを確認してください。",
                "HQ-ACC-02: show ip dhcp snooping",
                c => Ok(c.Ran("HQ-ACC-02", @"^show ip dhcp snooping$"), "HQ-ACC-02 で show ip dhcp snooping を実行してください。"),
                "Interface / Trusted の表に上りのポートがありません。DHCP サーバーの応答(上りから来る)が「信頼できないポートから来た」として捨てられています。"),
            Step("HQ-ACC-02", "上りの 2 本を trust に戻し、PC-ENG-02 でアドレスを取り直してください。",
                "HQ-ACC-02: configure terminal\nHQ-ACC-02: interface range TenGigabitEthernet1/1/1 - 2\nHQ-ACC-02: ip dhcp snooping trust\nHQ-ACC-02: end\nPC-ENG-02: ipconfig /renew",
                c => Ok(HostIp(c, "PC-ENG-02").Ip is Ip ip && Pfx.TryParse("10.1.20.0/24", out var p) && p.Contains(ip), "Te1/1/1-2 に ip dhcp snooping trust を設定し、PC-ENG-02 で ipconfig /renew を実行してください。"),
                "10.1.20.x が付きました。原因は「スヌーピングの trust の設定漏れ」でした。"),
        }
    };

    static Lesson L27() => new()
    {
        Id = "L27", Title = "支店からデータセンターに届かない",
        Intro = """
            「大阪支店から、本社 DC のファイル・サーバーに届かなくなった。本社の中からは問題ない」という問い合わせです。
            経路のトラブルは、tracert で「どこまで届いて、どこで止まるか」を見て、止まった機器の経路表を調べるのが基本です。

            この障害は、WAN ルーターの設定変更で起きました。BGP で DC の集約経路 10.2.0.0/16 を広告するために、
            「ip route 10.2.0.0 255.255.0.0 Null0」(集約経路を経路表に置くための静的経路)が入っています。
            本来は管理距離 250 の「フローティング・スタティック」にしておくべきところ、既定の 1 で入れ直されてしまいました。

            OSPF がエリア 10 の集約として 10.2.0.0/16(管理距離 110)を運んでいても、同じプレフィックスの静的経路(管理距離 1)が勝つため、
            DC 宛てのパケットが Null0 に捨てられます(ブラックホール)。
            """,
        Note = """
            ・最初の手順で障害を仕込みます。そのあとは tracert → 止まった機器で show ip route と進めてください。
            ・経路表には「一番良い 1 本」しか入りません。OSPF が知っているかどうかは show ip ospf database で確かめます。
            """,
        Steps =
        {
            Step("HQ-WAN-01", "障害の準備: HQ-WAN-01 と HQ-WAN-02 の 10.2.0.0/16 の Null0 経路を、管理距離 1(既定)で入れ直します(模範解答を実行してください)。",
                "HQ-WAN-01: configure terminal\nHQ-WAN-01: ip route 10.2.0.0 255.255.0.0 Null0 name BGP-AGGREGATE\nHQ-WAN-01: end\nHQ-WAN-02: configure terminal\nHQ-WAN-02: ip route 10.2.0.0 255.255.0.0 Null0 name BGP-AGGREGATE\nHQ-WAN-02: end",
                c => Ok(new[] { "HQ-WAN-01", "HQ-WAN-02" }.All(w => c[w].Cfg.StaticRoutes.Any(r => r.P.ToString() == "10.2.0.0/16" && r.Ad == 1)), "模範解答を実行して障害を仕込んでください。"),
                "HQ-WAN-01/02 の経路表で、10.2.0.0/16 が Null0 に向きました。"),
            Step("PC-BR1-01", "PC-BR1-01 から AD サーバー(10.2.100.10)への経路を tracert で調べてください。",
                "PC-BR1-01: tracert -d 10.2.100.10",
                c => Ok(c.Ran("PC-BR1-01", @"^tracert"), "PC-BR1-01 で tracert -d 10.2.100.10 を実行してください。"),
                "BR1-RTR → PE → 172.16.1.1(HQ-WAN-01)まで届き、そこから先に進めません(宛先ホストに到達できません)。"),
            Step("HQ-WAN-01", "止まった HQ-WAN-01 で、10.2.100.10 への経路を調べてください。",
                "HQ-WAN-01: show ip route 10.2.100.10",
                c => Ok(c.Ran("HQ-WAN-01", @"^show ip route 10\.2\.100\.10"), "HQ-WAN-01 で show ip route 10.2.100.10 を実行してください。"),
                "Known via \"static\", distance 1 … directly connected, via Null0。OSPF の経路ではなく、静的経路の Null0 が選ばれています。"),
            Step("HQ-WAN-01", "OSPF が 10.2.0.0/16 を知っていることを、データベースで確かめてください。",
                "HQ-WAN-01: show ip ospf database summary 10.2.0.0",
                c => Ok(c.Ran("HQ-WAN-01", @"^show ip ospf database summary"), "show ip ospf database summary 10.2.0.0 を実行してください。"),
                "HQ-CORE-01/02(ABR)が 10.2.0.0/16 のタイプ 3 LSA を出しています。OSPF は知っているのに、管理距離で負けて経路表に入れないのです。"),
            Step("HQ-WAN-01", "両方の WAN ルーターの Null0 経路を、管理距離 250(フローティング)に直してください。",
                "HQ-WAN-01: configure terminal\nHQ-WAN-01: ip route 10.2.0.0 255.255.0.0 Null0 250 name BGP-AGGREGATE\nHQ-WAN-01: end\nHQ-WAN-02: configure terminal\nHQ-WAN-02: ip route 10.2.0.0 255.255.0.0 Null0 250 name BGP-AGGREGATE\nHQ-WAN-02: end",
                c => Ok(new[] { "HQ-WAN-01", "HQ-WAN-02" }.All(w => c[w].Cfg.StaticRoutes.Where(r => r.P.ToString() == "10.2.0.0/16").All(r => r.Ad >= 111) && c[w].Op.RibOf("").Any(r => r.P.ToString() == "10.2.0.0/16" && r.Code.StartsWith("O"))),
                    "両方の WAN ルーターで ip route 10.2.0.0 255.255.0.0 Null0 250 name BGP-AGGREGATE を設定してください(同じ宛先・次ホップの静的経路は上書きされます)。"),
                "OSPF(110)が静的経路(250)に勝ち、経路表に O IA 10.2.0.0/16 が入りました。静的経路は OSPF の経路が消えたときだけ使われる予備になります。"),
            Step("PC-BR1-01", "PC-BR1-01 から 10.2.100.10 に届くことを確認してください。",
                "PC-BR1-01: ping 10.2.100.10",
                c => Ok(Reach(c, "PC-BR1-01", "10.2.100.10") && c.Ran("PC-BR1-01", @"^ping .*10\.2\.100\.10"), "PC-BR1-01 で ping 10.2.100.10 を実行してください。"),
                "復旧しました。「同じプレフィックスが複数の方法で入るときは、管理距離を意識して設計する」のがこの障害の教訓です。"),
        }
    };

    static Lesson L28() => new()
    {
        Id = "L28", Title = "HSRP が両方 Active になる",
        Intro = """
            「技術部(VLAN 20)の通信がときどき不安定になる。ログに HSRP の警告が出ている」という問い合わせです。
            HSRP の 2 台は hello をやり取りして、どちらが Active かを決めます。
            hello が相手に届かない、または届いても受け取ってもらえないと、両方が「相手はいない」と判断して両方が Active になります。
            仮想 MAC が 2 か所に現れるため、スイッチの MAC アドレス・テーブルが揺れ、通信が不安定になります。

            hello が受け取ってもらえない原因の代表が、認証キーの不一致です。
              standby 20 authentication md5 key-string Hsrp#Key1
            """,
        Note = """
            ・最初の手順で障害を仕込みます。
            ・%HSRP-4-BADAUTH は「認証が合わない hello を受け取った」というログです。
            """,
        Steps =
        {
            Step("HQ-DIST-02", "障害の準備: HQ-DIST-02 の Vlan20 で、HSRP の認証キーを間違った値に変えます(模範解答を実行してください)。",
                "HQ-DIST-02: configure terminal\nHQ-DIST-02: interface Vlan20\nHQ-DIST-02: standby 20 authentication md5 key-string WrongKey\nHQ-DIST-02: end",
                c => Ok(If(c, "HQ-DIST-02", "Vlan20").Cfg.Hsrp.TryGetValue(20, out var g) && g.AuthMd5 == "WrongKey", "模範解答を実行して障害を仕込んでください。"),
                "HSRP の状態が変わるログが出ます。",
                null, "EVENTS"),
            Step("HQ-DIST-01", "HQ-DIST-01 で HSRP の一覧を表示してください。",
                "HQ-DIST-01: show standby brief",
                c => Ok(c.Ran("HQ-DIST-01", @"^show standby brief") && c["HQ-DIST-01"].Op.Hsrp.Any(h => h.Iface.Num == "20" && h.State == "Active"), "HQ-DIST-01 で show standby brief を実行してください。"),
                "Vl20 が Active になっています。本来は HQ-DIST-02 が Active、HQ-DIST-01 は Standby のはずです(HQ-DIST-02 側も Active)。"),
            Step("HQ-DIST-01", "HQ-DIST-01 のログで HSRP の警告を探してください。",
                "HQ-DIST-01: show logging | include HSRP",
                c => Ok(c.Saw("HQ-DIST-01", @"^show logging \| include HSRP", @"BADAUTH"), "show logging | include HSRP を実行してください。"),
                "%HSRP-4-BADAUTH: Bad authentication from 10.1.20.3, group 20 … 認証が合わない hello を受け取っています。"),
            Step("HQ-DIST-02", "HQ-DIST-02 の認証キーを正しい値(Hsrp#Key1)に戻してください。",
                "HQ-DIST-02: configure terminal\nHQ-DIST-02: interface Vlan20\nHQ-DIST-02: standby 20 authentication md5 key-string Hsrp#Key1\nHQ-DIST-02: end",
                c => Ok(c["HQ-DIST-02"].Op.Hsrp.Any(h => h.Iface.Num == "20" && h.State == "Active") && c["HQ-DIST-01"].Op.Hsrp.Any(h => h.Iface.Num == "20" && h.State == "Standby"), "HQ-DIST-02 の Vlan20 で standby 20 authentication md5 key-string Hsrp#Key1 を設定してください。"),
                "HQ-DIST-02 が Active、HQ-DIST-01 が Standby に戻りました。"),
        }
    };
}
