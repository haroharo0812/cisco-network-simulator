namespace CiscoSim.Engine;

public static partial class Curriculum
{
    // =====================================================================
    // コース 7: インターネット境界(ASA)
    // =====================================================================
    static Lesson L23() => new()
    {
        Id = "L23", Title = "ASA の基本(nameif とセキュリティ・レベル)",
        Intro = """
            インターネットとの境界には、Cisco Secure Firewall 3110 を ASA ソフトウェア(9.22)で動かした HQ-FW-01 を置いています。
            ASA はインターフェースに「名前(nameif)」と「セキュリティ・レベル(0〜100)」を付けます。
              inside  Ethernet1/9  10.0.0.54/30   security-level 100(社内)
              outside Ethernet1/10 203.0.113.2/28 security-level 0(インターネット)
              dmz     Ethernet1/11 192.168.100.1/24 security-level 50(公開サーバー)
            ACL(access-group)を付けていないインターフェースでは、
              ・レベルの高い側 → 低い側 への新しい通信は許可
              ・低い側 → 高い側 は拒否
            そして ASA はステートフル(接続を覚える)なので、許可した通信の戻りのパケットは自動で通します。
            """,
        Note = """
            ・ASA のプロンプトは「HQ-FW-01#」の後ろに空白が入ります。エラーは「ERROR: % Invalid input detected at '^' marker.」です。
            ・ASA は既定で TTL を減らさないため、traceroute に現れません(見えない FW)。
            ・show running-config ではパスワードが ***** で隠されます。
            """,
        Steps =
        {
            Step("HQ-FW-01", "HQ-FW-01 でインターフェースの名前とセキュリティ・レベルを表示してください。",
                "HQ-FW-01: show nameif",
                c => Ok(c.Ran("HQ-FW-01", @"^show nameif"), "show nameif を実行してください。"),
                "inside 100、outside 0、dmz 50 です。名前はほかのコマンド(route、access-group、nat)で使います。"),
            Step("HQ-FW-01", "インターフェースの IP アドレスと状態を表示してください。",
                "HQ-FW-01: show interface ip brief",
                c => Ok(c.Ran("HQ-FW-01", @"^show interface ip brief"), "show interface ip brief を実行してください。"),
                "Ethernet1/9-11 が up、使っていないポートは administratively down です。"),
            Step("HQ-FW-01", "経路表を表示してください。",
                "HQ-FW-01: show route",
                c => Ok(c.Ran("HQ-FW-01", @"^show route"), "show route を実行してください。"),
                "S* 0.0.0.0 0.0.0.0 [1/0] via 203.0.113.1, outside(インターネットへ)、S 10.0.0.0 255.0.0.0 via 10.0.0.53, inside(社内へ)。ASA の経路表はマスクをドット表記で、出口を nameif で表示します。"),
            Step("HQ-FW-01", "インターフェースに適用している ACL(access-group)を表示してください。",
                "HQ-FW-01: show running-config access-group",
                c => Ok(c.Ran("HQ-FW-01", @"^show running-config access-group"), "show running-config access-group を実行してください。"),
                "outside と dmz に ACL があり、inside にはありません。inside(100)からの通信は、セキュリティ・レベルの規則だけで外へ出られます。"),
        }
    };

    static Lesson L24() => new()
    {
        Id = "L24", Title = "NAT(PAT と静的 NAT)",
        Intro = """
            社内のアドレス(10.0.0.0/8)はインターネットでは使えないので、ASA で NAT します。ASA 8.3 以降は「オブジェクト NAT」で書きます。
              object network OBJ-INSIDE-NET
               subnet 10.0.0.0 255.0.0.0
               nat (inside,outside) dynamic interface   … 社内全体を outside のアドレス 1 つに PAT(ポート変換)
              object network OBJ-DMZ-WEB
               host 192.168.100.10
               nat (dmz,outside) static 203.0.113.10    … 公開 Web サーバーを 1 対 1 で変換

            変換の状態は次で確認します。
              show nat detail … NAT の規則と、使われた回数(translate_hits / untranslate_hits)
              show xlate      … いまの変換表(PAT は 30 秒使われないと消える)
              show conn       … いまの接続表(ICMP は 2 秒、TCP は 1 時間の無通信で消える)
            """,
        Note = """
            ・ACL を書くときは、NAT 後ではなく「実アドレス(real IP)」で書きます(8.3 以降)。outside の ACL でも宛先は 192.168.100.10 です。
            ・xlate は時間が経つと消えます。ping の直後(30 秒以内)に show xlate を実行してください。
            """,
        Steps =
        {
            Step("PC-SALES-01", "PC-SALES-01 からインターネットのサーバー 192.0.2.100 へ ping してください。",
                "PC-SALES-01: ping 192.0.2.100",
                c => Ok(c.Ran("PC-SALES-01", @"^ping .*192\.0\.2\.100"), "PC-SALES-01 で ping 192.0.2.100 を実行してください。"),
                "応答が返ってきます。ASA は inspect icmp で ICMP の状態を覚えているので、エコー応答が戻れます。"),
            Step("HQ-FW-01", "すぐに HQ-FW-01 で NAT の変換表を表示してください。",
                "HQ-FW-01: show xlate",
                c => Ok(c.Ran("HQ-FW-01", @"^show xlate"), "show xlate を実行してください。"),
                "ICMP PAT from inside:10.1.10.101/… to outside:203.0.113.2/… … 送信元が ASA の outside のアドレスに変わっています。NAT from dmz:192.168.100.10 to outside:203.0.113.10 は静的 NAT の常設の変換です。"),
            Step("HQ-FW-01", "NAT の規則と使用回数を表示してください。",
                "HQ-FW-01: show nat detail",
                c => Ok(c.Ran("HQ-FW-01", @"^show nat detail"), "show nat detail を実行してください。"),
                "Auto NAT Policies (Section 2) に 2 つの規則があり、OBJ-INSIDE-NET の translate_hits が増えています。"),
            Step("PC-SALES-01", "PC-SALES-01 で PowerShell を起動し、192.0.2.100 の Web(TCP 80)へ接続を試してください。",
                "PC-SALES-01: powershell\nPC-SALES-01: Test-NetConnection 192.0.2.100 -Port 80",
                c => Ok(c.Saw("PC-SALES-01", @"^test-netconnection", @"TcpTestSucceeded : True"), "PC-SALES-01 で powershell → Test-NetConnection 192.0.2.100 -Port 80 を実行してください。"),
                "TcpTestSucceeded : True … TCP の 3 ウェイ・ハンドシェイクが成功しました。"),
            Step("HQ-FW-01", "HQ-FW-01 で接続表を表示してください。",
                "HQ-FW-01: show conn",
                c => Ok(c.Saw("HQ-FW-01", @"^show conn", @"TCP outside\s+192\.0\.2\.100:80"), "show conn を実行してください。"),
                "TCP outside 192.0.2.100:80 inside 10.1.10.101:…, flags UIO … U=確立済み、I=内から外へのデータ、O=外から内へのデータ です。"),
        }
    };

    static Lesson L25() => new()
    {
        Id = "L25", Title = "ACL と packet-tracer",
        Intro = """
            outside(インターネット)から DMZ の Web サーバーへの通信は、outside の ACL「OUTSIDE-IN」で許可しています。
              access-list OUTSIDE-IN extended permit tcp any object OBJ-DMZ-WEB eq www
              access-list OUTSIDE-IN extended permit tcp any object OBJ-DMZ-WEB eq https
              access-list OUTSIDE-IN extended deny ip any any log
            ACL は上から順に評価し、最初に一致した行で決まります。最後に書かれていなくても「deny ip any any」があります(暗黙の拒否)。

            packet-tracer は「こういうパケットが来たら ASA はどう処理するか」を、実際にパケットを流さずに段階(Phase)ごとに表示するコマンドです。
            UN-NAT → ROUTE-LOOKUP → ACCESS-LIST → NAT → INSPECT → FLOW-CREATION の順に、どこで許可・拒否されるかが分かります。
            """,
        Note = """
            ・ACL に行を追加するとき、line 番号を付けると指定の位置に挿入できます(付けないと末尾。deny any の後ろでは意味がない)。
            ・show access-list の (hitcnt=…) で、その行に何回一致したかが分かります。
            """,
        Steps =
        {
            Step("HQ-FW-01", "インターネットの 192.0.2.100 から公開 Web(203.0.113.10)の TCP 80 へのパケットを packet-tracer で調べてください。",
                "HQ-FW-01: packet-tracer input outside tcp 192.0.2.100 40000 203.0.113.10 80",
                c => Ok(c.Saw("HQ-FW-01", @"^packet-tracer", @"Action: allow"), "packet-tracer input outside tcp 192.0.2.100 40000 203.0.113.10 80 を実行してください。"),
                "Phase 1 UN-NAT で 203.0.113.10 → 192.168.100.10 に戻され、ACCESS-LIST で OUTSIDE-IN の 1 行目に一致して allow です。"),
            Step("HQ-FW-01", "同じ宛先への ping(ICMP エコー: タイプ 8 コード 0)を packet-tracer で調べてください。",
                "HQ-FW-01: packet-tracer input outside icmp 192.0.2.100 8 0 203.0.113.10",
                c => Ok(c.Saw("HQ-FW-01", @"^packet-tracer .*icmp", @"Action: drop"), "packet-tracer input outside icmp 192.0.2.100 8 0 203.0.113.10 を実行してください。"),
                "ACCESS-LIST で deny ip any any log に一致して drop(acl-drop)です。"),
            Step("HQ-FW-01", "監視のため、インターネットから公開 Web への ping(echo)だけを許可してください。ACL の先頭(line 1)に追加します。",
                "HQ-FW-01: configure terminal\nHQ-FW-01: access-list OUTSIDE-IN line 1 extended permit icmp any object OBJ-DMZ-WEB echo\nHQ-FW-01: end",
                c =>
                {
                    var acl = c["HQ-FW-01"].Cfg.Acls.GetValueOrDefault("OUTSIDE-IN");
                    var i = acl?.Entries.FindIndex(e => e.Action == "permit" && e.Proto == "icmp" && e.DstObj == "OBJ-DMZ-WEB") ?? -1;
                    var deny = acl?.Entries.FindIndex(e => e.Action == "deny") ?? -1;
                    return Ok(i >= 0 && (deny < 0 || i < deny), "access-list OUTSIDE-IN line 1 extended permit icmp any object OBJ-DMZ-WEB echo を設定してください(deny の行より前に入れる)。");
                },
                "line 1 を指定したので、remark の前(先頭)に入りました。"),
            Step("INET-SRV", "インターネットの INET-SRV から公開 Web(203.0.113.10)へ ping してください。",
                "INET-SRV: ping 203.0.113.10",
                c => Ok(c.Saw("INET-SRV", @"^ping .*203\.0\.113\.10", @"203\.0\.113\.10 からの応答: バイト数"), "INET-SRV で ping 203.0.113.10 を実行してください。"),
                "応答が返りました。戻りのエコー応答は、inspect icmp で覚えた接続として自動で通ります。"),
            Step("HQ-FW-01", "OUTSIDE-IN の一致件数を表示してください。",
                "HQ-FW-01: show access-list OUTSIDE-IN",
                c => Ok(c.Ran("HQ-FW-01", @"^show access-list OUTSIDE-IN"), "show access-list OUTSIDE-IN を実行してください。"),
                "追加した行の hitcnt が増えています。オブジェクトを使った行は、その下に実アドレスに展開した行も表示されます。"),
        }
    };
}
