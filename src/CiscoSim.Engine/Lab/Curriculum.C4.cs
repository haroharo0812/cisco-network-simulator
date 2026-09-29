namespace CiscoSim.Engine;

public static partial class Curriculum
{
    // =====================================================================
    // コース 4: OSPF
    // =====================================================================
    static Lesson L13() => new()
    {
        Id = "L13", Title = "OSPF の隣接関係と経路",
        Intro = """
            本社の L3(ディストリビューション・コア・WAN ルーター・DC スイッチ)は OSPF(プロセス 1)で経路を交換しています。
              ・エリア 0(バックボーン)… キャンパスのディストリビューション、コア、WAN ルーター
              ・エリア 10 … データセンター(DC-NX-01/02)。コアが ABR(エリアの境界ルーター)
            スイッチ間のリンクは /30 のルーテッド・ポートで、ip ospf network point-to-point にしています
            (2 台しかいない区間では DR/BDR の選出が不要で、隣接がすぐに FULL になるため)。

            OSPF の確認の基本は次の 3 つです。
              show ip ospf neighbor         … 隣接ルーターと状態(FULL が正常)
              show ip ospf interface brief  … どのインターフェースで OSPF が動いているか・コスト
              show ip route ospf            … OSPF で学習した経路
            参照帯域幅は auto-cost reference-bandwidth 100000(100G)にそろえています。既定の 100M のままだと、
            1G も 100G も同じコスト 1 になり、速いリンクを選べないためです。
            """,
        Note = """
            ・OSPF の経路の「O」はエリア内、「O IA」はエリア間、「O E2/E1」は外部(再配布)、「O*E2」は既定経路です。
            ・passive-interface default で全インターフェースを受動(hello を出さない)にして、ルーターのいるリンクだけ no passive-interface にしています。
            """,
        Steps =
        {
            Step("HQ-DIST-01", "HQ-DIST-01 で OSPF の隣接ルーターを表示してください。",
                "HQ-DIST-01: show ip ospf neighbor",
                c => Ok(c.Ran("HQ-DIST-01", @"^show ip ospf neighbor$"), "show ip ospf neighbor を実行してください。"),
                "HQ-CORE-01(10.255.0.1)と HQ-CORE-02(10.255.0.2)が FULL/ - です。point-to-point なので DR/BDR の表示は「-」になります。"),
            Step("HQ-DIST-01", "OSPF が動いているインターフェースとコストを表示してください。",
                "HQ-DIST-01: show ip ospf interface brief",
                c => Ok(c.Ran("HQ-DIST-01", @"^show ip ospf interface brief"), "show ip ospf interface brief を実行してください。"),
                "100G のリンクはコスト 1(100000÷100000)、SVI(Vlan10 など)は 1G 扱いでコスト 100 です。SVI は passive なので隣接は作りません。"),
            Step("HQ-DIST-01", "OSPF で学習した経路を表示してください。",
                "HQ-DIST-01: show ip route ospf",
                c => Ok(c.Ran("HQ-DIST-01", @"^show ip route ospf"), "show ip route ospf を実行してください。"),
                "[110/2] の 110 は OSPF の管理距離(AD)、2 はメトリック(コストの合計)です。等コストの経路は 2 行並び、両方に分散して送ります(ECMP)。"),
            Step("HQ-DIST-01", "OSPF のデータベース(LSA の一覧)を表示してください。",
                "HQ-DIST-01: show ip ospf database",
                c => Ok(c.Ran("HQ-DIST-01", @"^show ip ospf database"), "show ip ospf database を実行してください。"),
                "Router Link States(タイプ 1)はルーターごとの自己紹介、Summary Net Link States(タイプ 3)は ABR がエリアの外から持ち込んだ経路、Type-5 は外部経路です。全ルーターが同じデータベースを持ち、それぞれが自分を根に最短経路(SPF)を計算します。"),
        }
    };

    static Lesson L14() => new()
    {
        Id = "L14", Title = "OSPF の隣接が張れない(タイマーの不一致)",
        Intro = """
            OSPF の隣接関係は、次の値が両端でそろっていないと成立しません。
              ・エリア番号 ・サブネット(マスク)・hello / dead の間隔 ・認証 ・エリアの種類(stub など)
              ・MTU(そろっていないと EXSTART/EXCHANGE で止まる)
            このレッスンでは、HQ-DIST-02 のコア向けポートの hello 間隔を 5 秒に変えて、隣接が切れる様子を確かめます。
            片側だけ変えると、hello を受け取っても「自分と値が違う」ので無視され、dead 間隔が過ぎると隣接が落ちます。
            """,
        Note = """
            ・hello-interval を変えると、dead-interval は自動的に hello の 4 倍になります(5 秒なら 20 秒)。
            ・debug ip ospf hello を有効にすると「Mismatched hello parameters from ...」が表示されます(実機と同じ文言)。
            """,
        Steps =
        {
            Step("HQ-DIST-02", "障害の準備: HQ-DIST-02 の HundredGigE1/0/51(HQ-CORE-01 向け)で、OSPF の hello 間隔を 5 秒にしてください。",
                "HQ-DIST-02: configure terminal\nHQ-DIST-02: interface HundredGigE1/0/51\nHQ-DIST-02: ip ospf hello-interval 5\nHQ-DIST-02: end",
                c => Ok(c["HQ-DIST-02"].Find("HundredGigE1/0/51").Cfg.OspfHello == 5, "HQ-DIST-02 の Hu1/0/51 に ip ospf hello-interval 5 を設定してください。"),
                "%OSPF-5-ADJCHG: ... from FULL to DOWN が出ます。",
                null, "EVENTS"),
            Step("HQ-DIST-02", "HQ-DIST-02 で OSPF の隣接を表示し、HQ-CORE-01(10.255.0.1)がいないことを確認してください。",
                "HQ-DIST-02: show ip ospf neighbor",
                c => Ok(c.Ran("HQ-DIST-02", @"^show ip ospf neighbor$"), "HQ-DIST-02 で show ip ospf neighbor を実行してください。"),
                "HQ-CORE-02 だけが FULL で、HQ-CORE-01 が消えています。経路は HQ-CORE-02 側に寄りますが、冗長性が失われた状態です。"),
            Step("HQ-DIST-02", "HQ-DIST-02 の Hu1/0/51 の OSPF の設定値(タイマー)を表示してください。",
                "HQ-DIST-02: show ip ospf interface HundredGigE1/0/51",
                c => Ok(c.Ran("HQ-DIST-02", @"^show ip ospf interface HundredGigE1/0/51"), "show ip ospf interface HundredGigE1/0/51 を実行してください。"),
                "Timer intervals configured, Hello 5, Dead 20 です。"),
            Step("HQ-CORE-01", "相手側(HQ-CORE-01 の HundredGigE1/0/26)のタイマーと比べてください。",
                "HQ-CORE-01: show ip ospf interface HundredGigE1/0/26",
                c => Ok(c.Ran("HQ-CORE-01", @"^show ip ospf interface HundredGigE1/0/26"), "HQ-CORE-01 で show ip ospf interface HundredGigE1/0/26 を実行してください。"),
                "こちらは Hello 10, Dead 40(既定値)です。値が違うので隣接できません。"),
            Step("HQ-DIST-02", "HQ-DIST-02 の hello 間隔を既定値に戻して、隣接を回復させてください。",
                "HQ-DIST-02: configure terminal\nHQ-DIST-02: interface HundredGigE1/0/51\nHQ-DIST-02: no ip ospf hello-interval\nHQ-DIST-02: end",
                c => Ok(c["HQ-DIST-02"].Op.OspfNbrs.Any(n => n.Rid.ToString() == "10.255.0.1" && n.State == "FULL"), "HQ-DIST-02 の Hu1/0/51 で no ip ospf hello-interval を実行してください。"),
                "%OSPF-5-ADJCHG: ... from LOADING to FULL, Loading Done が出て、隣接が戻りました。"),
            Step("HQ-DIST-02", "もう一度 OSPF の隣接を表示して、2 台とも FULL であることを確認してください。",
                "HQ-DIST-02: show ip ospf neighbor",
                c => Ok(c.Saw("HQ-DIST-02", @"^show ip ospf neighbor$", @"10\.255\.0\.1\s+\d+\s+FULL"), "show ip ospf neighbor を実行してください。"),
                "設定の「元に戻す」は no コマンドで行います。既定値に戻るので、両端がそろいました。"),
        }
    };

    static Lesson L15() => new()
    {
        Id = "L15", Title = "エリアと経路集約",
        Intro = """
            データセンター(エリア 10)には VLAN ごとのサブネット 10.2.100.0/24(サーバー)、10.2.110.0/24(ファイル)などがあります。
            これを 1 本ずつエリア 0 に広告すると、DC の中でリンクが上下するたびにキャンパスの全ルーターが計算し直すことになります。

            ABR であるコア・スイッチで「area 10 range 10.2.0.0 255.255.0.0」と設定すると、
            エリア 10 の経路を 10.2.0.0/16 の 1 本にまとめてエリア 0 へ広告します(経路集約)。
            ABR 自身は 10.2.0.0/16 を Null0 に向けた経路(「is a summary, Null0」)を持ち、
            集約範囲に入るけれど存在しない宛先のパケットを捨てて、ループを防ぎます。
            """,
        Note = """
            ・集約した経路のメトリックは、範囲に入る経路のうち最小のコストです(RFC 1583 互換の動作)。
            ・このレッスンでは集約をいったん外し、キャンパス側の経路表がどう増えるかを確かめてから戻します。
            """,
        Steps =
        {
            Step("HQ-CORE-01", "HQ-CORE-01 で OSPF プロセスの情報を表示し、ABR であることを確認してください。",
                "HQ-CORE-01: show ip ospf",
                c => Ok(c.Ran("HQ-CORE-01", @"^show ip ospf$"), "show ip ospf を実行してください。"),
                "「It is an area border router」と、エリア 0 とエリア 10 の 2 つのエリアに参加していることが分かります。"),
            Step("HQ-DIST-01", "HQ-DIST-01 で 10.2.100.10(AD サーバー)への経路を調べてください。",
                "HQ-DIST-01: show ip route 10.2.100.10",
                c => Ok(c.Ran("HQ-DIST-01", @"^show ip route 10\.2\.100\.10"), "show ip route 10.2.100.10 を実行してください。"),
                "Routing entry for 10.2.0.0/16 … 集約された 1 本の経路(O IA)で届いています。"),
            Step("HQ-CORE-01", "実験: HQ-CORE-01 と HQ-CORE-02 の両方で、エリア 10 の集約(area 10 range)を外してください。",
                "HQ-CORE-01: configure terminal\nHQ-CORE-01: router ospf 1\nHQ-CORE-01: no area 10 range 10.2.0.0 255.255.0.0\nHQ-CORE-01: end\nHQ-CORE-02: configure terminal\nHQ-CORE-02: router ospf 1\nHQ-CORE-02: no area 10 range 10.2.0.0 255.255.0.0\nHQ-CORE-02: end",
                c => Ok(c["HQ-CORE-01"].Cfg.Ospf[1].Areas.Values.All(a => a.Ranges.Count == 0) && c["HQ-CORE-02"].Cfg.Ospf[1].Areas.Values.All(a => a.Ranges.Count == 0), "両方のコアで router ospf 1 → no area 10 range 10.2.0.0 255.255.0.0 を実行してください。"),
                "片方だけ外すと、外した側から /24 が広告されて、そちらばかり使われます(長いプレフィックスが優先)。集約は ABR の全台でそろえるのが原則です。"),
            Step("HQ-DIST-01", "HQ-DIST-01 の OSPF の経路を表示して、DC のサブネットが個別に見えることを確認してください。",
                "HQ-DIST-01: show ip route ospf",
                c => Ok(c["HQ-DIST-01"].Op.RibOf("").Any(r => r.P.ToString() == "10.2.100.0/24") && c.Saw("HQ-DIST-01", @"^show ip route ospf", @"10\.2\.100\.0/24"), "集約を外した後で show ip route ospf を実行してください。"),
                "O IA 10.2.100.0/24、10.2.110.0/24 と DC のループバックなどが個別に並びました。"),
            Step("HQ-CORE-01", "両方のコアに集約を戻してください。",
                "HQ-CORE-01: configure terminal\nHQ-CORE-01: router ospf 1\nHQ-CORE-01: area 10 range 10.2.0.0 255.255.0.0\nHQ-CORE-01: end\nHQ-CORE-02: configure terminal\nHQ-CORE-02: router ospf 1\nHQ-CORE-02: area 10 range 10.2.0.0 255.255.0.0\nHQ-CORE-02: end",
                c => Ok(!c["HQ-DIST-01"].Op.RibOf("").Any(r => r.P.ToString() == "10.2.100.0/24") && c["HQ-DIST-01"].Op.RibOf("").Any(r => r.P.ToString() == "10.2.0.0/16"), "両方のコアで area 10 range 10.2.0.0 255.255.0.0 を設定してください。"),
                "キャンパスからは再び 10.2.0.0/16 の 1 本に見えるようになりました。"),
            Step("HQ-CORE-01", "HQ-CORE-01 で、集約のために作られた Null0 の経路を確認してください。",
                "HQ-CORE-01: show ip route 10.2.0.0 255.255.0.0",
                c => Ok(c.Ran("HQ-CORE-01", @"^show ip route 10\.2\.0\.0"), "show ip route 10.2.0.0 255.255.0.0 を実行してください。"),
                "「directly connected, via Null0」… 集約範囲の中で、実在しない宛先に来たパケットはここで捨てられます(ループ防止)。"),
        }
    };

    static Lesson L16() => new()
    {
        Id = "L16", Title = "既定経路の配布(default-information originate)",
        Intro = """
            インターネット宛て(どこにも一致しない宛先)の出口は、コアの HQ-CORE-01 につながった ASA(HQ-FW-01)です。
            HQ-CORE-01 は静的経路「ip route 0.0.0.0 0.0.0.0 10.0.0.54」で ASA を向き、
            router ospf の「default-information originate」で、その既定経路を OSPF の外部経路(タイプ 5、O*E2)として全体へ配ります。

            default-information originate は、自分の経路表に既定経路があるときだけ配ります(always を付けると常に配る)。
            ASA へのリンクが切れて静的経路が消えると、配布も止まり、ほかのルーターから既定経路が消えます。
            """,
        Note = """
            ・既定経路は「Gateway of last resort」として経路表の先頭に表示されます。
            ・E2 は、外部経路のメトリックを OSPF 内の距離に関係なく一定(既定 1)にする方式です。
            """,
        Steps =
        {
            Step("HQ-DIST-01", "HQ-DIST-01 で既定経路(0.0.0.0/0)を調べてください。",
                "HQ-DIST-01: show ip route 0.0.0.0",
                c => Ok(c.Ran("HQ-DIST-01", @"^show ip route 0\.0\.0\.0"), "show ip route 0.0.0.0 を実行してください。"),
                "Known via \"ospf 1\", type extern 2 … HQ-CORE-01(10.255.0.1)が配った既定経路です。"),
            Step("HQ-CORE-01", "HQ-CORE-01 の OSPF の設定を、section で絞り込んで表示してください。",
                "HQ-CORE-01: show running-config | section router ospf",
                c => Ok(c.Ran("HQ-CORE-01", @"^show running-config \| section"), "show running-config | section router ospf を実行してください。"),
                "default-information originate が入っています。| section は、一致した行とその下の字下げされた行をまとめて表示します。"),
            Step("HQ-CORE-01", "実験: HQ-CORE-01 で default-information originate を外してください。",
                "HQ-CORE-01: configure terminal\nHQ-CORE-01: router ospf 1\nHQ-CORE-01: no default-information originate\nHQ-CORE-01: end",
                c => Ok(!c["HQ-CORE-01"].Cfg.Ospf[1].DefaultInfo, "router ospf 1 で no default-information originate を実行してください。"),
                "HQ-CORE-01 が既定経路の配布をやめました。"),
            Step("PC-SALES-01", "PC-SALES-01 からインターネットのサーバー 192.0.2.100 へ ping して、届かないことを確認してください。",
                "PC-SALES-01: ping 192.0.2.100",
                c => Ok(!c["HQ-DIST-01"].Op.RibOf("").Any(r => r.P.Len == 0) && c.Ran("PC-SALES-01", @"^ping .*192\.0\.2\.100"), "PC-SALES-01 で ping 192.0.2.100 を実行してください。"),
                "HQ-DIST-01 に既定経路がないので、「宛先ホストに到達できません」(ICMP Unreachable)が返ってきます。「パケットの旅」タブで止まった場所を確認できます。",
                null, "PACKET"),
            Step("HQ-CORE-01", "default-information originate を戻して、インターネットに届くことを確認してください。",
                "HQ-CORE-01: configure terminal\nHQ-CORE-01: router ospf 1\nHQ-CORE-01: default-information originate\nHQ-CORE-01: end\nPC-SALES-01: ping 192.0.2.100",
                c => Ok(c["HQ-DIST-01"].Op.RibOf("").Any(r => r.P.Len == 0) && Reach(c, "PC-SALES-01", "192.0.2.100"), "default-information originate を戻してください。"),
                "既定経路が戻り、インターネットに届くようになりました。"),
        }
    };
}
