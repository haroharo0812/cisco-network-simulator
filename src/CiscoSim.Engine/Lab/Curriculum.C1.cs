namespace CiscoSim.Engine;

public static partial class Curriculum
{
    // =====================================================================
    // コース 1: はじめての Cisco IOS XE
    // =====================================================================
    static Lesson L01() => new()
    {
        Id = "L01", Title = "コンソールで操作してみよう(モードとヘルプ)",
        Intro = """
            このシミュレーターは「東京本社(3 階層のキャンパス LAN・データセンター・インターネット境界)」と
            「大阪支店」「名古屋支店」からなる、Cisco 機器だけで組んだ架空の企業ネットワークです。
            左の「トポロジー」タブで機器をクリックすると、その機器のコンソールが開きます。

            Cisco IOS XE には操作の「モード」があり、プロンプトの形で見分けます。
              ・ユーザー EXEC モード        HQ-ACC-01>          … 状態を見るだけ(一部の show のみ)
              ・特権 EXEC モード           HQ-ACC-01#          … すべての show、保存、再起動など
              ・グローバル・コンフィギュレーション・モード  HQ-ACC-01(config)#  … 設定の変更
            ユーザー EXEC → 特権 EXEC は enable、戻るのは disable。
            特権 EXEC → 設定モードは configure terminal、戻るのは end(または Ctrl+Z)。

            このネットワークでは、コンソールも AAA(aaa new-model)でローカル・ユーザー認証をしており、
            netadmin(特権レベル 15)でログインすると最初から特権 EXEC モードになります。

            便利な機能
              ・? を押すと、その位置で入力できる語の一覧が出ます(Enter は不要)。
              ・Tab を押すと、語を最後まで補完します。
              ・語は、ほかと区別できる長さまで省略できます(show ip interface brief → sh ip int br)。
              ・↑↓ で入力した履歴を呼び出せます。
            """,
        Note = """
            ・実機では、長い出力は 1 画面ごとに --More-- で止まります(Space で次の画面、Enter で 1 行、q で中断)。
              terminal length 0 にすると止まらなくなります(このシミュレーターも同じ動きです)。
            ・enable のパスワードは enable secret(type 9 = scrypt)で保存されています。学習用のパスワードは Cisco123! です。
            ・ログインのたびに表示される「*** Authorized access only ... ***」は banner motd です。
            """,
        Steps =
        {
            Step("HQ-ACC-01", "HQ-ACC-01(アクセス・スイッチ)でソフトウェアのバージョンと機種を確認してください。",
                "HQ-ACC-01: show version",
                c => Ok(c.Ran("HQ-ACC-01", @"^show version"), "show version を実行してください。"),
                "Cisco IOS XE Software, Version 17.15.03 と、機種 C9300-48P、稼働時間(uptime)、ライセンス(network-advantage)などが分かります。",
                "show の後ろで ? を押すと、見られる情報の一覧が出ます。"),
            Step("HQ-ACC-01", "出力が途中で止まらないように、端末の行数を 0(無制限)にしてください。",
                "HQ-ACC-01: terminal length 0",
                c => Ok(c.Ran("HQ-ACC-01", @"^terminal length 0$"), "terminal length 0 を実行してください。"),
                "terminal length は今のセッションだけの設定で、running-config には保存されません。切断すると 24 行に戻ります。"),
            Step("HQ-ACC-01", "ユーザー EXEC モードに下りてください。プロンプトの記号が変わるのを確認します。",
                "HQ-ACC-01: disable",
                c => Ok(ModeOf(c, "HQ-ACC-01") == "user", "disable を実行して、プロンプトを「HQ-ACC-01>」にしてください。"),
                "プロンプトが # から > に変わりました。このモードでは設定を変えたり、running-config を見たりできません。"),
            Step("HQ-ACC-01", "特権 EXEC モードに戻ってください(enable のパスワードは Cisco123!)。",
                "HQ-ACC-01: enable\nHQ-ACC-01: Cisco123!",
                c => Ok(ModeOf(c, "HQ-ACC-01") == "priv" && c.Ran("HQ-ACC-01", @"^enable"), "enable を実行して、パスワード Cisco123! を入力してください。"),
                "パスワードは画面に表示されません。3 回間違えると「% Bad secrets」になります。",
                "enable と入力して Enter、Password: と出たら Cisco123! と入力して Enter。"),
            Step("HQ-ACC-01", "省略形で、インターフェースの一覧(show ip interface brief)を表示してください。例: sh ip int br",
                "HQ-ACC-01: sh ip int br",
                c => Ok(c.Journal.Any(j => j.Dev?.Name == "HQ-ACC-01" && j.Canon == "show ip interface brief" && j.Cmd.Trim().Length < "show ip interface brief".Length),
                    "show ip interface brief を省略した形(例: sh ip int br)で入力してください。"),
                "Status 列が「up / down / administratively down」、Protocol 列が「up / down」です。administratively down は shutdown された(使わない)ポートです。",
                "区別できないほど短くすると「% Ambiguous command」になります(例: sh i)。"),
            Step("HQ-ACC-01", "グローバル・コンフィギュレーション・モードに入ってください。",
                "HQ-ACC-01: configure terminal",
                c => Ok(ModeOf(c, "HQ-ACC-01") == "config", "configure terminal(省略形 conf t)を実行してください。"),
                "プロンプトが HQ-ACC-01(config)# になりました。ここで入力したコマンドはすぐに running-config(動作中の設定)に反映されます。"),
            Step("HQ-ACC-01", "何も変更せずに、特権 EXEC モードに戻ってください。",
                "HQ-ACC-01: end",
                c => Ok(ModeOf(c, "HQ-ACC-01") == "priv", "end(または Ctrl+Z)で特権 EXEC モードに戻ってください。"),
                "end は設定モードのどの階層からでも一気に特権 EXEC に戻ります。exit は 1 階層ずつ戻ります。"),
        }
    };

    static Lesson L02() => new()
    {
        Id = "L02", Title = "インターフェースと隣接機器を確かめる",
        Intro = """
            HQ-DIST-01 はディストリビューション・スイッチ(Catalyst 9500-48Y4C)です。
            下(アクセス・スイッチ)へは 25G ポート(TwentyFiveGigE1/0/1-2)、隣の HQ-DIST-02 へは 100G×2 の Port-channel1、
            上(コア・スイッチ)へは 100G のルーテッド・ポート(HundredGigE1/0/51-52)でつながっています。

            インターフェースの名前は「種類＋スロット/サブスロット/ポート」です。
              TwentyFiveGigE1/0/1 = 25 ギガビット・イーサネットの 1 番目のスイッチ・0 番のモジュール・1 番ポート
            省略形は Twe1/0/1、HundredGigE は Hu、TenGigabitEthernet は Te、GigabitEthernet は Gi です。

            CDP(Cisco Discovery Protocol)は、直接つながっている Cisco 機器の名前・機種・ポートを教え合う仕組みです。
            配線図がなくても、CDP で「どのポートが、どの機器のどのポートにつながっているか」を確かめられます。
            """,
        Note = """
            ・show interfaces の「5 minute input rate」などの値は学習用に作った値です(実トラフィックは流していません)。
            ・CDP は情報漏えいの観点から、インターネット側など信頼できないポートでは no cdp enable にするのが一般的です。
            """,
        Steps =
        {
            Step("HQ-DIST-01", "HQ-DIST-01 で、IP アドレスのあるインターフェースとその状態を一覧表示してください。",
                "HQ-DIST-01: show ip interface brief",
                c => Ok(c.Ran("HQ-DIST-01", @"^show ip interface brief"), "show ip interface brief を実行してください。"),
                "Vlan10/20/30/99(SVI)と HundredGigE1/0/51-52(コアへのルーテッド・ポート)、Loopback0 に IP アドレスがあります。L2 のポート(switchport)は unassigned です。"),
            Step("HQ-DIST-01", "HQ-ACC-01 へつながるポート TwentyFiveGigE1/0/1 の詳しい状態を表示してください。",
                "HQ-DIST-01: show interfaces TwentyFiveGigE1/0/1",
                c => Ok(c.Ran("HQ-DIST-01", @"^show interfaces TwentyFiveGigE1/0/1$"), "show interfaces TwentyFiveGigE1/0/1(省略形 sh int twe1/0/1)を実行してください。"),
                "1 行目の「is up, line protocol is up (connected)」が正常の印です。速度は相手の SFP-10G-SR に合わせて 10Gb/s で動いています(25G ポートに 10G の光モジュール)。",
                "インターフェース名は省略できます: twe1/0/1"),
            Step("HQ-DIST-01", "トランク・ポートの一覧と、通している VLAN を表示してください。",
                "HQ-DIST-01: show interfaces trunk",
                c => Ok(c.Ran("HQ-DIST-01", @"^show interfaces trunk"), "show interfaces trunk を実行してください。"),
                "Native VLAN が 999(使わない VLAN)になっていることに注目してください。タグなしのフレームが業務 VLAN に紛れ込まないようにする定番の対策です。"),
            Step("HQ-DIST-01", "CDP で、隣接する Cisco 機器の一覧を表示してください。",
                "HQ-DIST-01: show cdp neighbors",
                c => Ok(c.Ran("HQ-DIST-01", @"^show cdp neighbors$"), "show cdp neighbors を実行してください。"),
                "Local Intrfce(自分のポート)と Port ID(相手のポート)の組で配線が分かります。HQ-ACC-01/02、HQ-DIST-02、HQ-CORE-01/02 が見えます。"),
            Step("HQ-DIST-01", "CDP の詳しい情報で、隣接機器の管理 IP アドレスと IOS のバージョンを確認してください。",
                "HQ-DIST-01: show cdp neighbors detail",
                c => Ok(c.Ran("HQ-DIST-01", @"^show cdp neighbors detail"), "show cdp neighbors detail を実行してください。"),
                "Management address(es) に相手の管理アドレスが出ます。このアドレスに SSH すれば、配線をたどって次の機器に入れます。"),
        }
    };

    static Lesson L03() => new()
    {
        Id = "L03", Title = "設定を変えて保存する",
        Intro = """
            IOS の設定は 2 つあります。
              ・running-config  … いま動いている設定(メモリ上)。設定モードで入力するとすぐ変わる
              ・startup-config  … 起動時に読み込む設定(NVRAM)。保存しないと再起動で消える
            設定を変えたら「copy running-config startup-config」(または write memory)で保存します。

            インターフェースの設定は、interface コマンドでそのインターフェースを選んでから入力します。
              HQ-ACC-01(config)# interface GigabitEthernet1/0/3
              HQ-ACC-01(config-if)# description PRINTER-3F
            description は「このポートに何がつながっているか」を書く欄で、運用では必ず書きます。
            """,
        Note = """
            ・copy running-config startup-config は保存先の名前を聞いてきます([startup-config]? の問いに Enter)。
            ・reload(再起動)すると、保存していない変更は失われます(このシミュレーターでも同じです)。
            """,
        Steps =
        {
            Step("HQ-ACC-01", "HQ-ACC-01 の GigabitEthernet1/0/3 に description「PRINTER-3F」を設定してください(ポートは shutdown のままで構いません)。",
                "HQ-ACC-01: configure terminal\nHQ-ACC-01: interface GigabitEthernet1/0/3\nHQ-ACC-01: description PRINTER-3F\nHQ-ACC-01: end",
                c => Ok(If(c, "HQ-ACC-01", "GigabitEthernet1/0/3")?.Cfg.Description == "PRINTER-3F", "GigabitEthernet1/0/3 に description PRINTER-3F を設定してください。"),
                "設定モードのプロンプトが (config-if)# に変わり、そのインターフェースの設定を受け付けました。",
                "conf t → int gi1/0/3 → description PRINTER-3F → end"),
            Step("HQ-ACC-01", "そのインターフェースの running-config だけを表示して、設定されたことを確認してください。",
                "HQ-ACC-01: show running-config interface GigabitEthernet1/0/3",
                c => Ok(c.Ran("HQ-ACC-01", @"^show running-config interface GigabitEthernet1/0/3"), "show running-config interface GigabitEthernet1/0/3 を実行してください。"),
                "show running-config 全体は長いので、interface を指定したり、| include(一致する行だけ)や | section(ブロックごと)で絞り込むのが実務の定番です。"),
            Step("HQ-ACC-01", "running-config を startup-config に保存してください。",
                "HQ-ACC-01: copy running-config startup-config\nHQ-ACC-01: ",
                c => Ok(!c["HQ-ACC-01"].ConfigDirty && c.Ran("HQ-ACC-01", @"^(copy running-config startup-config|write)"), "copy running-config startup-config を実行し、Destination filename の問いに Enter で答えてください。"),
                "「[OK]」と出れば保存完了です。これで再起動しても description が残ります。",
                "Destination filename [startup-config]? と聞かれたら、そのまま Enter。"),
            Step("HQ-ACC-01", "startup-config から PRINTER を含む行だけを表示して、保存されたことを確認してください。",
                "HQ-ACC-01: show startup-config | include PRINTER",
                c => Ok(c.Ran("HQ-ACC-01", @"^show startup-config \| include"), "show startup-config | include PRINTER を実行してください。"),
                "| include の後ろは正規表現です。大文字と小文字は区別されます。"),
        }
    };

    static Lesson L04() => new()
    {
        Id = "L04", Title = "SSH でほかの機器に入る",
        Intro = """
            実務ではコンソール・ケーブルではなく、SSH でネットワーク越しに各機器へ入って作業します。
            IOS から別の機器へは「ssh -l ユーザー名 宛先」で接続できます。

            このネットワークの機器は、VTY(SSH の受付)に access-class MGMT-ACCESS を設定し、
            管理用のネットワーク(10.1.99.0/24、10.2.100.0/24、ループバックの 10.255.0.0/24)からの接続だけを許可しています。

            ここで落とし穴があります。ルーターが自分から SSH するとき、送信元アドレスは「出ていくインターフェースのアドレス」です。
            HQ-CORE-01 から HQ-DIST-01 のループバック(10.255.0.3)へ向かうと、送信元は 10.0.0.5(コアとディストリの間の /30)になり、
            MGMT-ACCESS に含まれないため拒否されます。
            """,
        Note = """
            ・ip ssh source-interface で、SSH の送信元をループバックに固定するのが定番です(ループバックは常に up で、アドレスが変わらない)。
            ・「% Connection refused by remote host」は相手が接続を断った(ACL や VTY の設定)、「% Connection timed out」は届かない(経路やフィルター)という違いがあります。
            """,
        Steps =
        {
            Step("HQ-CORE-01", "HQ-CORE-01 から HQ-DIST-01 のループバック 10.255.0.3 に、ユーザー netadmin で SSH してみてください(拒否されます)。",
                "HQ-CORE-01: ssh -l netadmin 10.255.0.3",
                c => Ok(c.Saw("HQ-CORE-01", @"^ssh", @"refused"), "HQ-CORE-01 で ssh -l netadmin 10.255.0.3 を実行してください。"),
                "「% Connection refused by remote host」は、相手(HQ-DIST-01)が接続を拒否したという意味です。経路はあるのに断られています。"),
            Step("HQ-DIST-01", "HQ-DIST-01 で、VTY に適用している ACL「MGMT-ACCESS」の一致件数を確認してください。",
                "HQ-DIST-01: show access-lists MGMT-ACCESS",
                c => Ok(c.Ran("HQ-DIST-01", @"^show (ip )?access-lists MGMT-ACCESS"), "HQ-DIST-01 で show access-lists MGMT-ACCESS を実行してください。"),
                "最後の「deny any」に一致件数(match)が付いています。10.0.0.5 からの接続が暗黙ではなく明示の deny で落とされたことが分かります。"),
            Step("HQ-CORE-01", "HQ-CORE-01 で、SSH の送信元を Loopback0 に固定してください。",
                "HQ-CORE-01: configure terminal\nHQ-CORE-01: ip ssh source-interface Loopback0\nHQ-CORE-01: end",
                c => Ok(c["HQ-CORE-01"].Cfg.SshSourceIface == "Loopback0", "HQ-CORE-01 で ip ssh source-interface Loopback0 を設定してください。"),
                "これで HQ-CORE-01 からの SSH は 10.255.0.1(Loopback0)から出ます。"),
            Step("HQ-CORE-01", "もう一度 HQ-DIST-01(10.255.0.3)に SSH し、パスワード Cisco123! でログインしてください。",
                "HQ-CORE-01: ssh -l netadmin 10.255.0.3\nHQ-CORE-01: Cisco123!",
                c => Ok(c.HasConsole(c["HQ-CORE-01"]) && c.Console(c["HQ-CORE-01"]).Active.Dev.Name == "HQ-DIST-01", "HQ-CORE-01 から ssh -l netadmin 10.255.0.3 で HQ-DIST-01 に入ってください。"),
                "プロンプトが HQ-DIST-01# に変わりました。HQ-CORE-01 のコンソールの中で、HQ-DIST-01 を操作しています。"),
            Step("HQ-CORE-01", "SSH 先の HQ-DIST-01 で、ログイン中のユーザーを表示してください。",
                "HQ-CORE-01: show users",
                c => Ok(c.Ran("HQ-DIST-01", @"^show users"), "SSH したまま show users を実行してください。"),
                "vty 0 に netadmin が 10.255.0.1(HQ-CORE-01 のループバック)から入っています。先頭の * が自分のセッションです。"),
            Step("HQ-CORE-01", "SSH を終了して HQ-CORE-01 に戻ってください。",
                "HQ-CORE-01: exit",
                c => Ok(c.HasConsole(c["HQ-CORE-01"]) && c.Console(c["HQ-CORE-01"]).Active.Dev.Name == "HQ-CORE-01" && c.Ran("HQ-DIST-01", @"^(exit|logout)"), "exit で SSH を切ってください。"),
                "「[Connection to 10.255.0.3 closed by foreign host]」と表示され、HQ-CORE-01# に戻りました。"),
        }
    };
}
