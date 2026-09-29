namespace CiscoSim.App;

/// <summary>「リファレンス」タブの本文(使い方・ネットワーク設計・コマンド早見表・シミュレーターの注意)。</summary>
static class ReferenceText
{
    public const string Body = """
■ 画面の使い方
  ・左: 学習コース。レッスンを選ぶと解説と手順が出ます。操作するたびに自動で採点します。
  ・右「ネットワーク」タブ: 上が構成図、下が機器のコンソール。構成図の機器をクリックするとコンソールが開きます。
    右クリックで「電源を切る」「ケーブルを抜く」などの障害を起こせます(メニュー「障害を起こす」でも同じ)。
  ・「いま起きたこと」: ログ(syslog)と、その意味の日本語の説明が新しい順に並びます。
  ・「パケットの旅」: 直前の ping / tracert などが、どの機器でどう処理されたか(経路・ACL・NAT・ARP)。
  ・「機器一覧」: 全機器の機種・OS・役割・管理アドレス。ダブルクリックでコンソールを開きます。

■ コンソールのキー操作(実機と同じ)
  Enter        実行            ?          その位置で入力できる語の一覧(Enter 不要)
  Tab          語を補完        ↑ / ↓     入力の履歴
  Ctrl+Z       設定モードを抜ける(end と同じ)
  --More--     Space で次の画面、Enter で 1 行、ほかのキーで中断(terminal length 0 で止まらなくなる)
  Ctrl+L       画面の消去(シミュレーター独自)
  ログインは全機器 ユーザー netadmin / パスワード Cisco123!(enable のパスワードも同じ)

■ ネットワークの全体像(架空の企業。Cisco 機器だけで構成)
  東京本社 … 3 階層のキャンパス LAN(アクセス → ディストリビューション → コア)
             データセンター(Nexus 9000 の vPC ペア)、インターネット境界(ASA)、閉域網(IP-VPN)の WAN ルーター 2 台
  大阪支店 … 拠点ルーター(閉域網＋インターネット回線のローカル・ブレイクアウト)と拠点スイッチ
  名古屋支店 … 拠点ルーターのみ(閉域網だけ。インターネットは本社経由)

  機器                 機種                     OS               役割
  HQ-CORE-01/02        C9500-24Y4C              IOS XE 17.15.3   コア(OSPF エリア 0/10 の ABR)
  HQ-DIST-01/02        C9500-48Y4C              IOS XE 17.15.3   ディストリビューション(SVI・HSRP・DHCP リレー)
  HQ-ACC-01/02         C9300-48P                IOS XE 17.15.3   アクセス(PC・IP 電話)
  HQ-WAN-01/02         C8300-1N1S-4T2X          IOS XE 17.15.3   閉域網の WAN ルーター(eBGP、主/副)
  HQ-INET-01           C8300-1N1S-4T2X          IOS XE 17.15.3   インターネット境界ルーター(ISP と eBGP)
  HQ-FW-01             FPR-3110(ASA 9.22)       ASA 9.22(1)2     インターネット境界ファイアウォール
  DC-NX-01/02          N9K-C93180YC-FX3         NX-OS 10.4(5)    DC スイッチ(vPC、SVI、HSRP、OSPF エリア 10)
  BR1-RTR / BR1-SW     C8200-1N-4T / C9200L     IOS XE 17.15.3   大阪支店
  BR2-RTR              C8200-1N-4T              IOS XE 17.15.3   名古屋支店
  CARRIER-PE01         ASR1001-X                IOS XE           通信事業者の PE(AS 64600)
  ISP-A-EDGE01         ASR1001-X                IOS XE           ISP のルーター(AS 64500)

■ アドレス計画
  10.1.0.0/16    本社キャンパス   VLAN10 営業 10.1.10.0/24、VLAN20 技術 10.1.20.0/24、VLAN30 音声 10.1.30.0/24、VLAN99 管理 10.1.99.0/24
                                   ゲートウェイは HSRP の仮想 IP .1(HQ-DIST-01 が .2、HQ-DIST-02 が .3)
  10.2.0.0/16    データセンター   VLAN100 サーバー 10.2.100.0/24、VLAN110 ファイル 10.2.110.0/24(DC-NX-01 .2 / DC-NX-02 .3、仮想 IP .1)
                                   SRV-AD-01 10.2.100.10(AD・DNS・DHCP・NTP)、SRV-MGMT-01 10.2.100.20(syslog・SNMP)、SRV-FILE-01 10.2.110.20
  10.0.0.0/24    機器間のリンク(/30)   例: HQ-CORE-01 Hu1/0/25 10.0.0.5 ⇔ HQ-DIST-01 Hu1/0/51 10.0.0.6
                 HQ-CORE-01 Twe1/0/5 10.0.0.53 ⇔ HQ-FW-01 inside 10.0.0.54
  10.255.0.0/24  ループバック(ルーター ID・管理)  CORE .1/.2、DIST .3/.4、WAN .11/.12、BR1 .21、BR2 .22
  10.255.2.0/24  DC のループバック  DC-NX-01 .1 / DC-NX-02 .2
  10.11.0.0/16   大阪支店     VLAN10 10.11.10.0/24、VLAN20 10.11.20.0/24、VLAN99 10.11.99.0/24(BR1-RTR のサブインターフェース)
  10.12.0.0/16   名古屋支店   10.12.10.0/24
  172.16.x.0/30  閉域網   HQ-WAN-01 172.16.1.1、HQ-WAN-02 172.16.2.1、BR1 172.16.11.1、BR2 172.16.12.1(PE は各 .2)
  203.0.113.0/28 本社のインターネット側   HQ-INET-01 .1、HQ-FW-01 outside .2、公開 Web(静的 NAT)203.0.113.10
  192.168.100.0/24 DMZ   HQ-FW-01 dmz .1、DMZ-WEB-01 .10
  192.168.254.0/24 vPC のピア キープアライブ(mgmt0)
  198.51.100.0/30, .4/30  ISP との接続(本社・大阪支店)   192.0.2.0/24 インターネットの外部サーバー(INET-SRV 192.0.2.100)

■ ルーティングの設計
  ・本社: OSPF プロセス 1。エリア 0(キャンパス・WAN)とエリア 10(DC)。コアで area 10 range 10.2.0.0/16 に集約。
    auto-cost reference-bandwidth 100000(100G)。機器間は point-to-point、ループバックと SVI は passive。
  ・既定経路: HQ-CORE-01 の静的経路(→ HQ-FW-01)を default-information originate で OSPF に配布。
  ・閉域網: 各拠点が CARRIER-PE01 と eBGP。本社は HQ-WAN-01(local-preference 200)を主、HQ-WAN-02(AS パス prepend)を副。
    本社 WAN ルーターは支店の経路を OSPF に再配布し、OSPF の既定経路を BGP で支店へ広告。
  ・大阪支店: インターネットは IP SLA＋track 付きの静的経路で直接(NAT/PAT)、回線断時は閉域網経由の既定経路(BGP)へ。
  ・インターネット: HQ-INET-01 が ISP と eBGP(AS 64501 → 64500)。HQ-FW-01 は静的経路。

■ 冗長化の設計
  ・ゲートウェイ: HSRP v2(VLAN10/30/99 は HQ-DIST-01、VLAN20 は HQ-DIST-02 が Active。preempt・上りを track)
  ・L2: Rapid PVST+。ルート・ブリッジを HSRP の Active と合わせる。アクセス・ポートは PortFast＋BPDU ガード。
  ・DIST 間: LACP の Port-channel1(100G×2)。コア間: Port-channel1(L3)。
  ・DC: vPC(ドメイン 10、ピアリンク Po1、キープアライブ mgmt0)。サーバーは LACP のチーミングで両方の Nexus へ。

■ IOS XE のよく使うコマンド
  show running-config [| include 文字列 | section 文字列 | begin 文字列]     show startup-config
  show version / show inventory / show clock / show users / show logging
  show ip interface brief / show interfaces [名前] [status | trunk | switchport | counters]
  show vlan brief / show spanning-tree [vlan N | summary | root] / show etherchannel summary / show lacp neighbor
  show mac address-table / show ip arp / show cdp neighbors [detail] / show lldp neighbors
  show standby brief / show ip route [宛先 | ospf | bgp | static] / show ip protocols
  show ip ospf [neighbor | interface brief | database] / show ip bgp [summary | 宛先 | neighbors X advertised-routes]
  show access-lists / show ip nat translations / show ip dhcp snooping / show track / show ip sla statistics
  ping / traceroute / ssh -l ユーザー 宛先 / copy running-config startup-config / write memory / reload
  configure terminal → interface 名前 / router ospf 1 / router bgp AS / ip route / vlan N ... → end

■ NX-OS(DC-NX-01/02)の違い
  ・feature で機能を有効にする(show feature)。無効の機能のコマンドは「% Invalid command at '^' marker.」
  ・show interface brief / show ip interface brief / show vpc [brief] / show vpc consistency-parameters vpc N
  ・show port-channel summary / show hsrp brief / show ip ospf neighbors(複数形)/ show ip route(ubest/mbest 形式)
  ・設定モードのまま show が使える。ip address 10.2.100.2/24、ip router ospf 1 area 0.0.0.10 のように書く
  ・copy running-config startup-config は「[########################################] 100%」と表示

■ ASA(HQ-FW-01)の違い
  ・nameif(inside / outside / dmz)とセキュリティ・レベル。低 → 高 の通信は ACL がないと拒否
  ・show nameif / show interface ip brief / show route / show nat [detail] / show xlate / show conn / show access-list
  ・packet-tracer input 入力nameif tcp 送信元 送信元ポート 宛先 宛先ポート [detailed]
  ・オブジェクト NAT: object network 名前 → nat (inside,outside) dynamic interface / static 公開アドレス
  ・ACL は実アドレス(NAT 前)で書く。line N で挿入位置を指定
  ・エラーは「ERROR: % Invalid input detected at '^' marker.」

■ Windows(PC・サーバー)
  ipconfig [/all | /release | /renew] / ping [-n 回数] 宛先 / tracert [-d] 宛先 / arp -a / nslookup 名前 / route print
  powershell → Test-NetConnection 宛先 -Port 番号 / Get-NetIPAddress / Get-DhcpServerv4Lease -ScopeId 10.1.10.0(SRV-AD-01)

■ シミュレーターについての注意(実機との違い)
  ・時間の経過は模擬しません。OSPF・BGP・HSRP・STP・vPC は、設定や障害が変わった瞬間に収束後の状態になります
    (実機では hello/dead、BGP のホールド・タイム、STP の提案・合意などで数秒〜数分かかります)。
  ・パケットは 1 つずつ経路を計算して届けます(帯域・遅延・輻輳は模擬しません。応答時間は距離に応じた目安の値です)。
  ・show interfaces の入出力の件数・レートや、プロセス ID・メモリ量などは、それらしく作った値です。
  ・出力の書式とエラー・メッセージは、Cisco の公式ドキュメント・テクニカル ノートに載っている実機の出力例に合わせています。
    公式の資料で確認できなかった一部の書式(NX-OS の show interface brief の Speed 列の表記、ASA 9.22 の show running-config の細部、
    Catalyst の show users の回線番号など)は、近い版の実例から合理的に推測しています。
  ・設定できるのは学習に必要な範囲のコマンドです。受け付けないコマンドは実機と同じ形式のエラーになります。
  ・パスワードは実機と同じ方式でハッシュにしています(IOS: type 9 scrypt、NX-OS: SHA-256 crypt、ASA: PBKDF2-SHA512)。
""";
}
