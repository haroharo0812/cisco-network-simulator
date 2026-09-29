namespace CiscoSim.Engine;

public static partial class Curriculum
{
    // =====================================================================
    // コース 5: WAN と BGP
    // =====================================================================
    static Lesson L17() => new()
    {
        Id = "L17", Title = "閉域網との eBGP",
        Intro = """
            本社と支店は、通信事業者の閉域網(IP-VPN)でつながっています。拠点のルーターは事業者の PE ルーター(CARRIER-PE01、AS 64600)と
            eBGP で経路を交換します。
              本社 HQ-WAN-01/02 … AS 65001(2 台で冗長化。2 台の間は iBGP)
              大阪支店 BR1-RTR  … AS 65011    名古屋支店 BR2-RTR … AS 65012

            BGP は「どの経路を広告するか」を明示する方式です。
              network 10.11.0.0 mask 255.255.0.0 … 経路表に「ぴったり同じ」経路があるときだけ広告する
            そのために、支店では ip route 10.11.0.0 255.255.0.0 Null0 を入れて、集約経路を経路表に置いています。
            本社は受け取った支店の経路を OSPF に再配布し、キャンパスからも支店へ届くようにしています。
            """,
        Note = """
            ・eBGP の管理距離は 20、iBGP は 200 です。
            ・CARRIER-PE01 は事業者の機器という設定です(参照はできますが、本来は利用者が触れない機器です)。
            """,
        Steps =
        {
            Step("HQ-WAN-01", "HQ-WAN-01 で BGP のネイバーの一覧を表示してください。",
                "HQ-WAN-01: show ip bgp summary",
                c => Ok(c.Ran("HQ-WAN-01", @"^show ip bgp summary"), "show ip bgp summary を実行してください。"),
                "172.16.1.2(PE、AS 64600)と 10.255.0.12(HQ-WAN-02、iBGP)が並びます。State/PfxRcd が数字なら Established(受け取った経路の数)です。"),
            Step("HQ-WAN-01", "BGP テーブルを表示してください。",
                "HQ-WAN-01: show ip bgp",
                c => Ok(c.Ran("HQ-WAN-01", @"^show ip bgp$"), "show ip bgp を実行してください。"),
                "*> がベスト・パス、Path 列の「64600 65011 i」は AS の経路(PE → 大阪支店)、i は IGP から生成された経路です。LocPrf 200 は後のレッスンで扱う local-preference です。"),
            Step("HQ-WAN-01", "HQ-WAN-01 が PE に広告している経路を表示してください。",
                "HQ-WAN-01: show ip bgp neighbors 172.16.1.2 advertised-routes",
                c => Ok(c.Ran("HQ-WAN-01", @"^show ip bgp neighbors 172\.16\.1\.2 advertised-routes"), "show ip bgp neighbors 172.16.1.2 advertised-routes を実行してください。"),
                "本社のプレフィックス(10.1.0.0/16、10.2.0.0/16 など)と既定経路を広告しています。prefix-list PL-HQ-OUT で広告する経路を絞っています。"),
            Step("BR1-RTR", "大阪支店の BR1-RTR で、BGP で学習した経路を表示してください。",
                "BR1-RTR: show ip route bgp",
                c => Ok(c.Ran("BR1-RTR", @"^show ip route bgp"), "BR1-RTR で show ip route bgp を実行してください。"),
                "B 10.1.0.0/16 [20/0] via 172.16.11.2 … 本社の経路が PE 経由で届いています。"),
        }
    };

    static Lesson L18() => new()
    {
        Id = "L18", Title = "BGP の経路制御と WAN の冗長化",
        Intro = """
            本社は 2 本の WAN 回線(HQ-WAN-01 = 主、HQ-WAN-02 = 副)を持っています。行きと帰りの両方で主回線を使うため、
            BGP の属性を次のように操作しています。
              ・入ってくる経路(支店 → 本社の経路)… HQ-WAN-01 で local-preference 200 を付ける(大きい方が優先。AS 内の全ルーターに伝わる)
              ・出ていく経路(本社の経路を事業者へ)… HQ-WAN-02 で AS パスを 2 回余分に付ける(as-path prepend。短い方が優先)
            BGP のベスト・パスの選び方(主なもの): weight → local-preference → 自分で生成 → AS パスの長さ → origin → MED → eBGP 優先 → IGP のメトリック → …

            主回線が切れると、HQ-WAN-02 の経路(prepend 付き)しか残らないので、自動的に副回線へ切り替わります。
            """,
        Note = """
            ・実機では BGP の切り替えにホールド・タイム(既定 180 秒)や、事業者網内の再計算の時間がかかります。BFD を併用して短縮するのが一般的です。
            """,
        Steps =
        {
            Step("CARRIER-PE01", "事業者の CARRIER-PE01 で、本社の 10.1.0.0/16 に対する BGP のパスを表示してください。",
                "CARRIER-PE01: show ip bgp 10.1.0.0",
                c => Ok(c.Ran("CARRIER-PE01", @"^show ip bgp 10\.1\.0\.0"), "CARRIER-PE01 で show ip bgp 10.1.0.0 を実行してください。"),
                "2 本のパスのうち、AS パスが「65001」だけの HQ-WAN-01 経由がベスト(best)、HQ-WAN-02 経由は「65001 65001 65001」で長いので選ばれません。"),
            Step("HQ-WAN-01", "HQ-WAN-01 で、大阪支店 10.11.0.0/16 のパスと local-preference を確認してください。",
                "HQ-WAN-01: show ip bgp 10.11.0.0",
                c => Ok(c.Ran("HQ-WAN-01", @"^show ip bgp 10\.11\.0\.0"), "HQ-WAN-01 で show ip bgp 10.11.0.0 を実行してください。"),
                "localpref 200 … HQ-WAN-02 もこのパス(iBGP 経由、localpref 200)を選ぶので、本社から支店への通信はすべて HQ-WAN-01 から出ます。"),
            Step("HQ-WAN-01", "障害: HQ-WAN-01 の WAN 回線(Gi0/0/0)が切れます。",
                "!CUT HQ-WAN-01 GigabitEthernet0/0/0",
                c => Ok(If(c, "HQ-WAN-01", "GigabitEthernet0/0/0").Link?.Cut == true, "HQ-WAN-01 Gi0/0/0 のケーブルを抜いてください。"),
                "%BGP-5-ADJCHANGE: neighbor 172.16.1.2 Down が出ます。",
                null, "EVENTS"),
            Step("CARRIER-PE01", "もう一度 CARRIER-PE01 で 10.1.0.0/16 のパスを表示して、HQ-WAN-02 経由に切り替わったことを確認してください。",
                "CARRIER-PE01: show ip bgp 10.1.0.0",
                c => Ok(c.Journal.Count(j => j.Dev?.Name == "CARRIER-PE01" && j.Canon?.StartsWith("show ip bgp 10.1.0.0") == true) >= 2 && c["CARRIER-PE01"].Op.Bgp.Table.Any(kv => kv.Key.ToString() == "10.1.0.0/16" && kv.Value.Any(p => p.Best && p.AsPath.Count == 3)), "回線が切れた後で、CARRIER-PE01 の show ip bgp 10.1.0.0 をもう一度実行してください。"),
                "残ったのは AS パス 65001 65001 65001 のパスだけですが、ほかにないのでこれがベストになりました。"),
            Step("PC-BR1-01", "大阪支店の PC-BR1-01 から本社の PC(10.1.10.101)への経路を調べ、回線を戻してください。",
                "PC-BR1-01: tracert -d 10.1.10.101\n!RESTORE HQ-WAN-01 GigabitEthernet0/0/0",
                c => Ok(c.Ran("PC-BR1-01", @"^tracert") && If(c, "HQ-WAN-01", "GigabitEthernet0/0/0").Link?.Cut == false, "PC-BR1-01 で tracert -d 10.1.10.101 を実行し、HQ-WAN-01 Gi0/0/0 のケーブルを挿し直してください。"),
                "PE(172.16.11.2)の次が HQ-WAN-02(172.16.2.1)になっていれば、副回線を通っています。回線を戻すと、BGP のセッションが張り直され主回線に戻ります。"),
        }
    };

    static Lesson L19() => new()
    {
        Id = "L19", Title = "BGP のセッションが張れない",
        Intro = """
            BGP は TCP 179 番で相手とセッション(ネイバー関係)を張ってから経路を交換します。
            セッションが張れない主な原因
              ・相手の AS 番号の設定違い(neighbor ... remote-as)… 相手から OPEN を受け取った時点で NOTIFICATION(Bad Peer AS)
              ・相手のアドレスの設定違い、途中の ACL で TCP 179 が止められている … Idle / Active のまま
              ・MD5 パスワードの不一致
            show ip bgp summary の State が Idle / Active / Connect のままなら、セッションが確立していません。
            (「Active」は「活動中」ではなく「接続を試みている最中」という意味です。)
            """,
        Note = """
            ・このレッスンでは、名古屋支店 BR2-RTR の remote-as をわざと間違えます。
            ・remote-as を直すと、BGP はセッションを張り直します(clear ip bgp は不要)。
            """,
        Steps =
        {
            Step("BR2-RTR", "障害の準備: BR2-RTR の BGP で、PE の AS 番号を 64601(誤り)に変えてください。",
                "BR2-RTR: configure terminal\nBR2-RTR: router bgp 65012\nBR2-RTR: neighbor 172.16.12.2 remote-as 64601\nBR2-RTR: end",
                c => Ok(c["BR2-RTR"].Cfg.Bgp.Neighbors.Values.Any(n => n.RemoteAs == 64601), "BR2-RTR の router bgp 65012 で neighbor 172.16.12.2 remote-as 64601 を設定してください。"),
                "セッションが切れ、名古屋支店は本社と通信できなくなりました。",
                null, "EVENTS"),
            Step("BR2-RTR", "BR2-RTR で BGP の状態を確認してください。",
                "BR2-RTR: show ip bgp summary",
                c => Ok(c.Ran("BR2-RTR", @"^show ip bgp summary"), "show ip bgp summary を実行してください。"),
                "State/PfxRcd が Idle(または Active)のままです。"),
            Step("BR2-RTR", "ログから原因を探してください(BGP を含む行)。",
                "BR2-RTR: show logging | include BGP",
                c => Ok(c.Ran("BR2-RTR", @"^show logging \| include BGP"), "show logging | include BGP を実行してください。"),
                "%BGP-3-NOTIFICATION: ... 2/2 (peer in wrong AS) … 相手の AS が設定と違うという通知です。"),
            Step("BR2-RTR", "remote-as を正しい値(64600)に直してください。",
                "BR2-RTR: configure terminal\nBR2-RTR: router bgp 65012\nBR2-RTR: neighbor 172.16.12.2 remote-as 64600\nBR2-RTR: end",
                c => Ok(c["BR2-RTR"].Op.Bgp?.Sessions.Any(s => s.Established) == true, "neighbor 172.16.12.2 remote-as 64600 に直してください。"),
                "%BGP-5-ADJCHANGE: neighbor 172.16.12.2 Up が出て、セッションが戻りました。"),
            Step("PC-BR2-01", "名古屋支店の PC-BR2-01 から DC の AD サーバー(10.2.100.10)に届くことを確認してください。",
                "PC-BR2-01: ping 10.2.100.10",
                c => Ok(Reach(c, "PC-BR2-01", "10.2.100.10") && c.Ran("PC-BR2-01", @"^ping"), "PC-BR2-01 で ping 10.2.100.10 を実行してください。"),
                "閉域網を通って本社の DC まで届きました。"),
        }
    };
}
