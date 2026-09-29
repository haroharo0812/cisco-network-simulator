namespace CiscoSim.Engine;

public static partial class Curriculum
{
    // =====================================================================
    // コース 2: L2 スイッチング
    // =====================================================================
    static Lesson L05() => new()
    {
        Id = "L05", Title = "VLAN を作ってポートに割り当てる",
        Intro = """
            VLAN は 1 台のスイッチを論理的に分けて、別々のネットワーク(ブロードキャスト・ドメイン)にする仕組みです。
            本社のアクセス・スイッチでは次の VLAN を使っています。
              VLAN 10 SALES(営業)10.1.10.0/24 / VLAN 20 ENGINEERING(技術)10.1.20.0/24
              VLAN 30 VOICE(IP 電話)/ VLAN 99 MGMT(機器の管理)/ VLAN 998 UNUSED(使わないポートの置き場)
              VLAN 999 NATIVE-UNUSED(トランクのネイティブ VLAN 専用)

            このレッスンでは、来客用の VLAN 40「GUEST」を作り、HQ-ACC-01 の GigabitEthernet1/0/5 を来客用ポートにします。
            アクセス・ポート(端末をつなぐポート)の基本設定は次の 3 つです。
              switchport mode access       … 常にアクセス・ポート(DTP のネゴシエーションをしない)
              switchport access vlan 40    … 所属する VLAN
              no shutdown                  … 使わないポートは shutdown しておくのが定石
            """,
        Note = """
            ・HQ-ACC-01 は VTP transparent モードです。VLAN はスイッチごとに手で作ります(VTP の server/client による自動配布は事故の元なので使わない設計)。
            ・存在しない VLAN をポートに割り当てると「% Access VLAN does not exist. Creating vlan 40」と表示され、自動で作られます。
            """,
        Steps =
        {
            Step("HQ-ACC-01", "HQ-ACC-01 の VLAN と、所属するアクセス・ポートの一覧を表示してください。",
                "HQ-ACC-01: show vlan brief",
                c => Ok(c.Ran("HQ-ACC-01", @"^show vlan brief"), "show vlan brief を実行してください。"),
                "トランク・ポートはここには出ません(トランクは複数の VLAN を運ぶので、show interfaces trunk で見ます)。"),
            Step("HQ-ACC-01", "VLAN 40 を作り、名前を GUEST にしてください。",
                "HQ-ACC-01: configure terminal\nHQ-ACC-01: vlan 40\nHQ-ACC-01: name GUEST\nHQ-ACC-01: end",
                c => Ok(c["HQ-ACC-01"].Cfg.Vlans.TryGetValue(40, out var v) && v.Name == "GUEST", "vlan 40 → name GUEST を設定してください。"),
                "vlan 40 と入力すると (config-vlan)# モードになり、name で名前を付けます。",
                "conf t → vlan 40 → name GUEST → end"),
            Step("HQ-ACC-01", "GigabitEthernet1/0/5 を VLAN 40 のアクセス・ポートにして、有効(no shutdown)にしてください。",
                "HQ-ACC-01: configure terminal\nHQ-ACC-01: interface GigabitEthernet1/0/5\nHQ-ACC-01: description GUEST-ROOM\nHQ-ACC-01: switchport mode access\nHQ-ACC-01: switchport access vlan 40\nHQ-ACC-01: no shutdown\nHQ-ACC-01: end",
                c =>
                {
                    var i = If(c, "HQ-ACC-01", "GigabitEthernet1/0/5");
                    return Ok(i.Cfg.Mode == SwMode.Access && i.Cfg.AccessVlan == 40 && !i.AdminDown, "Gi1/0/5 に switchport mode access / switchport access vlan 40 / no shutdown を設定してください。");
                },
                "ケーブルがつながっていないので、状態は notconnect(リンク・ダウン)です。shutdown のままなら disabled と表示されます。"),
            Step("HQ-ACC-01", "Gi1/0/5 の switchport の設定と動作状態を表示してください。",
                "HQ-ACC-01: show interfaces GigabitEthernet1/0/5 switchport",
                c => Ok(c.Ran("HQ-ACC-01", @"^show interfaces GigabitEthernet1/0/5 switchport"), "show interfaces GigabitEthernet1/0/5 switchport を実行してください。"),
                "Administrative Mode: static access、Access Mode VLAN: 40 (GUEST) になっています。Negotiation of Trunking: Off は DTP を話さないという意味です。"),
            Step("HQ-ACC-01", "もう一度 VLAN の一覧を表示して、VLAN 40 に Gi1/0/5 が入ったことを確認してください。",
                "HQ-ACC-01: show vlan brief",
                c => Ok(c.Saw("HQ-ACC-01", @"^show vlan brief", @"40\s+GUEST\s+active\s+.*Gi1/0/5"), "show vlan brief で VLAN 40 に Gi1/0/5 が表示されることを確認してください。"),
                "リンクがダウンしていても、アクセス VLAN に割り当てたポートは show vlan brief に出ます。"),
        }
    };

    static Lesson L06() => new()
    {
        Id = "L06", Title = "トランクとネイティブ VLAN",
        Intro = """
            スイッチ同士をつなぐポートは「トランク」にして、1 本のケーブルで複数の VLAN を運びます。
            フレームには 802.1Q のタグ(VLAN 番号)が付きます。タグを付けずに送る VLAN を「ネイティブ VLAN」と呼びます。

            HQ-ACC-01 の上り(TenGigabitEthernet1/1/1-2)は、通す VLAN を 10,20,30,99 に限定しています(allowed vlan)。
            前のレッスンで作った VLAN 40 をディストリビューション・スイッチまで届けるには、
              ・上りのトランクで VLAN 40 を許可する(switchport trunk allowed vlan add 40)
              ・相手の HQ-DIST-01 にも VLAN 40 を作り、下りのトランクで許可する
            の両方が必要です。

            add を付けずに「switchport trunk allowed vlan 40」と入力すると、許可リストが 40 だけに置き換わり、
            業務 VLAN が全部止まります(実務で本当によくある大事故です)。
            """,
        Note = """
            ・ネイティブ VLAN が両端で違うと、CDP が %CDP-4-NATIVE_VLAN_MISMATCH を出し、タグなしフレームが別の VLAN に漏れます。
            ・このレッスンの最後で、わざとネイティブ VLAN を食い違わせてログを確かめ、元に戻します。
            """,
        Prepare = "HQ-ACC-01: configure terminal\nHQ-ACC-01: vlan 40\nHQ-ACC-01: name GUEST\nHQ-ACC-01: end",
        Steps =
        {
            Step("HQ-ACC-01", "HQ-ACC-01 のトランクの状態を表示してください。",
                "HQ-ACC-01: show interfaces trunk",
                c => Ok(c.Ran("HQ-ACC-01", @"^show interfaces trunk"), "show interfaces trunk を実行してください。"),
                "Vlans allowed on trunk が 10,20,30,99 です。VLAN 40 はまだ通りません。"),
            Step("HQ-ACC-01", "上りの 2 本(Te1/1/1 と Te1/1/2)で VLAN 40 を「追加で」許可してください(interface range が便利です)。",
                "HQ-ACC-01: configure terminal\nHQ-ACC-01: interface range TenGigabitEthernet1/1/1 - 2\nHQ-ACC-01: switchport trunk allowed vlan add 40\nHQ-ACC-01: end",
                c =>
                {
                    var a = If(c, "HQ-ACC-01", "TenGigabitEthernet1/1/1").Cfg.Allowed; var b = If(c, "HQ-ACC-01", "TenGigabitEthernet1/1/2").Cfg.Allowed;
                    if (!a.Contains(10) || !b.Contains(10)) return CheckResult.Fail("業務 VLAN(10 など)が許可リストから消えています。add を付け忘れていませんか? switchport trunk allowed vlan 10,20,30,40,99 で戻してください。");
                    return Ok(a.Contains(40) && b.Contains(40), "Te1/1/1 と Te1/1/2 で switchport trunk allowed vlan add 40 を設定してください。");
                },
                "interface range は複数のポートに同じ設定をまとめて入れるコマンドです。プロンプトは (config-if-range)# になります。",
                "interface range te1/1/1 - 2 → switchport trunk allowed vlan add 40"),
            Step("HQ-DIST-01", "HQ-DIST-01 にも VLAN 40(名前 GUEST)を作り、HQ-ACC-01 へのトランク(TwentyFiveGigE1/0/1)で VLAN 40 を追加で許可してください。",
                "HQ-DIST-01: configure terminal\nHQ-DIST-01: vlan 40\nHQ-DIST-01: name GUEST\nHQ-DIST-01: interface TwentyFiveGigE1/0/1\nHQ-DIST-01: switchport trunk allowed vlan add 40\nHQ-DIST-01: end",
                c =>
                {
                    var d = c["HQ-DIST-01"];
                    var a = d.Find("TwentyFiveGigE1/0/1").Cfg.Allowed;
                    if (!a.Contains(10)) return CheckResult.Fail("HQ-DIST-01 Twe1/0/1 から業務 VLAN が消えています。add を付けて設定し直してください。");
                    return Ok(d.Cfg.Vlans.ContainsKey(40) && a.Contains(40), "HQ-DIST-01 で vlan 40 を作り、Twe1/0/1 に switchport trunk allowed vlan add 40 を設定してください。");
                },
                "これで HQ-ACC-01 と HQ-DIST-01 の間で VLAN 40 のフレームが運ばれます。"),
            Step("HQ-ACC-01", "HQ-ACC-01 でもう一度トランクを表示し、VLAN 40 が「フォワーディング」になったことを確認してください。",
                "HQ-ACC-01: show interfaces trunk",
                c => Ok(c.Saw("HQ-ACC-01", @"^show interfaces trunk", @"Te1/1/1\s+10,20,30,40,99"), "show interfaces trunk で Te1/1/1 の VLAN に 40 が含まれることを確認してください。"),
                "「Vlans in spanning tree forwarding state and not pruned」に 40 が出れば、そのトランクで VLAN 40 が実際に流れます。Te1/1/2 側は HQ-DIST-02 に VLAN 40 がないので流れません。"),
            Step("HQ-ACC-01", "実験: HQ-ACC-01 の Te1/1/1 だけ、ネイティブ VLAN を 1 に変えてください。CDP のログを確認します。",
                "HQ-ACC-01: configure terminal\nHQ-ACC-01: interface TenGigabitEthernet1/1/1\nHQ-ACC-01: switchport trunk native vlan 1\nHQ-ACC-01: end",
                c => Ok(If(c, "HQ-ACC-01", "TenGigabitEthernet1/1/1").Cfg.NativeVlan == 1, "Te1/1/1 に switchport trunk native vlan 1 を設定してください。"),
                "%CDP-4-NATIVE_VLAN_MISMATCH が表示されます。さらに、スパニングツリーが食い違いを検出して、そのポートを *PVID_Inc(ブロック)にします。",
                null, "EVENTS"),
            Step("HQ-ACC-01", "Te1/1/1 のネイティブ VLAN を 999 に戻してください。",
                "HQ-ACC-01: configure terminal\nHQ-ACC-01: interface TenGigabitEthernet1/1/1\nHQ-ACC-01: switchport trunk native vlan 999\nHQ-ACC-01: end",
                c => Ok(If(c, "HQ-ACC-01", "TenGigabitEthernet1/1/1").Cfg.NativeVlan == 999, "Te1/1/1 に switchport trunk native vlan 999 を設定してください。"),
                "両端のネイティブ VLAN がそろい、ブロックが解除されました。"),
        }
    };

    static Lesson L07() => new()
    {
        Id = "L07", Title = "スパニングツリー(Rapid PVST+)",
        Intro = """
            HQ-ACC-01 は HQ-DIST-01 と HQ-DIST-02 の両方につながっています。冗長化のための経路ですが、
            L2 で輪(ループ)ができるとブロードキャストが無限に回り続け、ネットワークが止まります。
            スパニングツリー(STP)は、ループにならないように一部のポートを「ブロック」する仕組みです。

            Rapid PVST+ は VLAN ごとに別々の STP を動かします。
              ・ルート・ブリッジ … ブリッジ ID(優先度＋MAC)が最小のスイッチ。ここを根に木を作る
              ・ルート・ポート(Root) … ルートへ一番近いポート
              ・代表ポート(Desg) … その区間でフレームを送る役のポート
              ・代替ポート(Altn) … 予備。BLK(ブロック)で待機し、ルート・ポートが切れたらすぐ代わる
            この設計では、VLAN 10/30/99 は HQ-DIST-01、VLAN 20 は HQ-DIST-02 がルートです(HSRP の Active と合わせています)。

            Catalyst 9000 の既定のパス・コストは long 方式(1G=20000、10G=2000、100G=200)です。
            """,
        Note = """
            ・実機ではリンク障害からの切り替えに 1 秒未満かかります(Rapid PVST+ の提案・合意)。シミュレーターは瞬時に切り替えます。
            ・show spanning-tree の Type 列の「P2p Edge」は PortFast のポート、「P2p」はスイッチ間です。
            """,
        Steps =
        {
            Step("HQ-ACC-01", "HQ-ACC-01 で VLAN 10 のスパニングツリーを表示してください。",
                "HQ-ACC-01: show spanning-tree vlan 10",
                c => Ok(c.Ran("HQ-ACC-01", @"^show spanning-tree vlan 10$"), "show spanning-tree vlan 10 を実行してください。"),
                "Root ID の Address が HQ-DIST-01 の MAC、Te1/1/1 が Root FWD、Te1/1/2 が Altn BLK です。HQ-DIST-02 への上りはブロックされて待機しています。"),
            Step("HQ-DIST-01", "HQ-DIST-01 がどの VLAN のルート・ブリッジかを確認してください。",
                "HQ-DIST-01: show spanning-tree root",
                c => Ok(c.Ran("HQ-DIST-01", @"^show spanning-tree (root|vlan|summary|$)") || c.Ran("HQ-DIST-01", @"^show spanning-tree$"), "HQ-DIST-01 で show spanning-tree root(または show spanning-tree vlan 10)を実行してください。"),
                "VLAN 10/30/99 は Root Port が空欄(自分がルート)で、ルートまでのコストが 0 です。VLAN 20 は HQ-DIST-02 がルートです。"),
            Step("HQ-ACC-01", "障害: HQ-ACC-01 の Te1/1/1(HQ-DIST-01 への上り)のケーブルを抜きます。「障害を起こす」メニューか、模範解答の実行で抜いてください。",
                "!CUT HQ-ACC-01 TenGigabitEthernet1/1/1",
                c => Ok(If(c, "HQ-ACC-01", "TenGigabitEthernet1/1/1").Link?.Cut == true, "HQ-ACC-01 Te1/1/1 のケーブルを抜いてください(メニュー「障害を起こす」→「ケーブルを抜く」)。"),
                "「いま起きたこと」に、リンク・ダウンと STP の切り替えが出ます。",
                null, "EVENTS"),
            Step("HQ-ACC-01", "もう一度 VLAN 10 のスパニングツリーを表示して、Te1/1/2 がルート・ポートに変わったことを確認してください。",
                "HQ-ACC-01: show spanning-tree vlan 10",
                c => Ok(If(c, "HQ-ACC-01", "TenGigabitEthernet1/1/2").Op.Stp.TryGetValue(10, out var s) && s.Role == "Root" && c.Saw("HQ-ACC-01", @"^show spanning-tree vlan 10$", @"Te1/1/2\s+Root FWD"), "ケーブルを抜いた後で show spanning-tree vlan 10 を実行してください。"),
                "待機していた代替ポートがすぐにルート・ポート(FWD)になりました。PC からの通信は HQ-DIST-02 経由で続きます。"),
            Step("HQ-ACC-01", "ケーブルを挿し直してください。",
                "!RESTORE HQ-ACC-01 TenGigabitEthernet1/1/1",
                c => Ok(If(c, "HQ-ACC-01", "TenGigabitEthernet1/1/1").Link?.Cut == false, "HQ-ACC-01 Te1/1/1 のケーブルを挿し直してください。"),
                "Te1/1/1 が再びルート・ポートになり、Te1/1/2 は Altn BLK に戻ります(ルートまでのコストが同じなら、送信側のポート ID が小さい方が選ばれます)。"),
            Step("HQ-ACC-01", "VLAN 20 のスパニングツリーを表示して、どちらの上りがルート・ポートかを確認してください。",
                "HQ-ACC-01: show spanning-tree vlan 20",
                c => Ok(c.Saw("HQ-ACC-01", @"^show spanning-tree vlan 20$", @"Te1/1/2\s+Root FWD"), "show spanning-tree vlan 20 を実行してください。"),
                "VLAN 20 はルートが HQ-DIST-02 なので Te1/1/2 がルート・ポートです。VLAN ごとにルートを分けることで、上り 2 本の両方を使えます(負荷分散)。"),
        }
    };

    static Lesson L08() => new()
    {
        Id = "L08", Title = "EtherChannel(LACP)",
        Intro = """
            HQ-DIST-01 と HQ-DIST-02 は 100G のケーブル 2 本で結ばれ、LACP で 1 本の論理リンク Port-channel1 にまとめています。
            EtherChannel にすると、STP から見て 1 本のリンクになるので両方の物理リンクを同時に使え、1 本切れても通信は続きます。

            LACP のモード
              active  … 自分から LACPDU を送ってネゴシエーションする
              passive … 相手から来たら応答する(両端 passive だとまとまらない)
              on      … LACP を使わず無条件にまとめる(相手の設定ミスを検出できないので非推奨)

            メンバー・ポートの設定(トランクの許可 VLAN・ネイティブ VLAN・速度など)がそろっていないと、
            そのポートは束ねられず「s(Suspended)」になります。
            """,
        Note = """
            ・show etherchannel summary のフラグ: P=束ねられている、s=中断、I=単独、D=ダウン、SU=L2 で up の Port-channel、RU=L3。
            ・Port-channel の設定を変えると、IOS はメンバーにも同じ設定を入れます。メンバーだけを変えると食い違いが起きます。
            """,
        Steps =
        {
            Step("HQ-DIST-01", "HQ-DIST-01 で EtherChannel の一覧を表示してください。",
                "HQ-DIST-01: show etherchannel summary",
                c => Ok(c.Ran("HQ-DIST-01", @"^show etherchannel summary"), "show etherchannel summary を実行してください。"),
                "Po1(SU) LACP Hu1/0/49(P) Hu1/0/50(P) と表示されます。2 本とも束ねられています。"),
            Step("HQ-DIST-01", "LACP の相手(HQ-DIST-02)の情報を表示してください。",
                "HQ-DIST-01: show lacp neighbor",
                c => Ok(c.Ran("HQ-DIST-01", @"^show lacp neighbor"), "show lacp neighbor を実行してください。"),
                "Partner の System ID(相手の MAC)と Flags(SA = Slow の LACPDU・Active)が見えます。"),
            Step("HQ-DIST-02", "実験: HQ-DIST-02 のメンバー・ポート Hu1/0/50 だけで、トランクの許可 VLAN から 30 を外してください。",
                "HQ-DIST-02: configure terminal\nHQ-DIST-02: interface HundredGigE1/0/50\nHQ-DIST-02: switchport trunk allowed vlan remove 30\nHQ-DIST-02: end",
                c => Ok(c["HQ-DIST-02"].Find("HundredGigE1/0/50").Op.ChFlag == 's', "HQ-DIST-02 の Hu1/0/50 で switchport trunk allowed vlan remove 30 を設定してください。"),
                "%EC-5-CANNOT_BUNDLE2 が出て、Hu1/0/50 は Port-channel1 から外されました(s)。通信は残りの Hu1/0/49 で続きます。",
                null, "EVENTS"),
            Step("HQ-DIST-02", "HQ-DIST-02 で EtherChannel の一覧を表示して、Hu1/0/50 のフラグを確認してください。",
                "HQ-DIST-02: show etherchannel summary",
                c => Ok(c.Saw("HQ-DIST-02", @"^show etherchannel summary", @"Hu1/0/50\(s\)"), "HQ-DIST-02 で show etherchannel summary を実行してください。"),
                "Hu1/0/50(s) … Suspended(設定の食い違いで中断)です。"),
            Step("HQ-DIST-02", "Hu1/0/50 に VLAN 30 を戻して、再び束ねられるようにしてください。",
                "HQ-DIST-02: configure terminal\nHQ-DIST-02: interface HundredGigE1/0/50\nHQ-DIST-02: switchport trunk allowed vlan add 30\nHQ-DIST-02: end",
                c => Ok(c["HQ-DIST-02"].Find("HundredGigE1/0/50").Op.ChFlag == 'P', "Hu1/0/50 で switchport trunk allowed vlan add 30 を設定してください。"),
                "設定がそろったので、Hu1/0/50 は再び P(束ねられた状態)に戻りました。"),
        }
    };

    static Lesson L09() => new()
    {
        Id = "L09", Title = "持ち込みスイッチと BPDU ガード",
        Intro = """
            端末用のポート(アクセス・ポート)には、次の 2 つを設定するのが定石です。
              spanning-tree portfast           … STP の待ち時間なしで、すぐにフォワーディングにする(エッジ・ポート)
              spanning-tree bpduguard enable   … BPDU(スイッチが出す STP の制御フレーム)を受け取ったら、ポートを止める

            社員が机の下に家庭用のスイッチを持ち込んで、2 本のケーブルで壁のポートにつなぐと L2 ループができます。
            BPDU ガードは「スイッチがつながれた瞬間」にポートを err-disabled にして、ループを未然に防ぎます。

            err-disabled になったポートは、原因を取り除いてから shutdown → no shutdown で復旧させます。
            errdisable recovery を設定すると、一定時間後に自動で復旧を試みます。
            """,
        Note = """
            ・「障害を起こす」→「持ち込みスイッチをつなぐ」で、PC-SALES-01 の代わりに工場出荷状態のスイッチが Gi1/0/1 につながります。
            ・自動復旧(errdisable recovery)を設定していても、原因(持ち込みスイッチ)が残っていれば、また err-disabled になります。
            """,
        Steps =
        {
            Step("HQ-ACC-01", "HQ-ACC-01 の Gi1/0/1(PC-SALES-01 のポート)の設定を表示して、PortFast と BPDU ガードを確認してください。",
                "HQ-ACC-01: show running-config interface GigabitEthernet1/0/1",
                c => Ok(c.Ran("HQ-ACC-01", @"^show running-config interface GigabitEthernet1/0/1$"), "show running-config interface GigabitEthernet1/0/1 を実行してください。"),
                "spanning-tree portfast と spanning-tree bpduguard enable が入っています。ポート・セキュリティ(MAC 3 個まで)も設定されています。"),
            Step("HQ-ACC-01", "障害: Gi1/0/1 に持ち込みスイッチがつながれます(メニューまたは模範解答の実行)。",
                "!ROGUE HQ-ACC-01 GigabitEthernet1/0/1",
                c => Ok(If(c, "HQ-ACC-01", "GigabitEthernet1/0/1").ErrDisabled == "bpduguard", "持ち込みスイッチを Gi1/0/1 につないでください(メニュー「障害を起こす」→「持ち込みスイッチをつなぐ」)。"),
                "%SPANTREE-2-BLOCK_BPDUGUARD と %PM-4-ERR_DISABLE が出て、ポートが止まりました。",
                null, "EVENTS"),
            Step("HQ-ACC-01", "err-disabled のポートの一覧と原因を表示してください。",
                "HQ-ACC-01: show interfaces status err-disabled",
                c => Ok(c.Ran("HQ-ACC-01", @"^show interfaces status err-disabled"), "show interfaces status err-disabled を実行してください。"),
                "Reason が bpduguard です。原因が分かったら、まず持ち込みスイッチを外してもらいます。"),
            Step("HQ-ACC-01", "持ち込みスイッチを外し(メニューまたは模範解答)、Gi1/0/1 を shutdown → no shutdown で復旧させてください。",
                "!UNROGUE\nHQ-ACC-01: configure terminal\nHQ-ACC-01: interface GigabitEthernet1/0/1\nHQ-ACC-01: shutdown\nHQ-ACC-01: no shutdown\nHQ-ACC-01: end",
                c =>
                {
                    var i = If(c, "HQ-ACC-01", "GigabitEthernet1/0/1");
                    if (i.PeerIface?.Dev.Name == "ROGUE-SW") return CheckResult.Fail("まだ持ち込みスイッチがつながっています。先に外してください(メニュー「障害を起こす」→「持ち込みスイッチを外す」)。");
                    return Ok(i.ErrDisabled == null && i.Op.PhyUp, "Gi1/0/1 で shutdown → no shutdown を実行してください。");
                },
                "ポートが up に戻り、PC-SALES-01 がまた通信できます。"),
            Step("HQ-ACC-01", "BPDU ガードで止まったポートが 5 分(300 秒)後に自動で復旧するように設定してください。",
                "HQ-ACC-01: configure terminal\nHQ-ACC-01: errdisable recovery cause bpduguard\nHQ-ACC-01: errdisable recovery interval 300\nHQ-ACC-01: end",
                c => Ok(c["HQ-ACC-01"].Cfg.ErrdisableCauses.Contains("bpduguard"), "errdisable recovery cause bpduguard を設定してください。"),
                "show errdisable recovery で、自動復旧の対象と間隔を確認できます。"),
        }
    };
}
