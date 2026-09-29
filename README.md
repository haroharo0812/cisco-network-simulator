# Cisco ネットワーク学習シミュレーター

Cisco 機器だけで組んだ架空の企業ネットワーク(本社キャンパス・データセンター・インターネット境界・閉域網・支店 2 か所)を、
実機と同じコマンドと設定(Config)で操作しながら学ぶ Windows アプリケーションです。
IOS XE・NX-OS・ASA の 3 種類の CLI を再現し、設定を変えるとルーティング・スパニングツリー・冗長化・NAT などの結果が
ネットワーク全体に反映されます。

![起動直後](docs/screens/01_起動直後_構成図とレッスン.png)

## 特徴

- **3 種類の OS の CLI**: IOS XE 17.15(Catalyst 9000 / Catalyst 8000 / ASR 1000)、NX-OS 10.4(Nexus 9000)、ASA 9.22(Secure Firewall 3100)。
  モード遷移・`?` ヘルプ・Tab 補完・略記・`--More--`・パイプ(`| include` / `| section` / `| begin`、NX-OS の `| grep` など)・
  エラー表示(`^` の位置)・syslog を各 OS の書式で出します。
- **ネットワーク全体の計算**: VLAN・トランク・Rapid PVST+・EtherChannel(LACP)・vPC・SVI・HSRP v2・DHCP リレー/スヌーピング・
  OSPF(エリア・集約・既定経路の配布)・eBGP(local-preference・AS パス prepend・再配布)・静的経路と IP SLA/track・
  NAT/PAT・ACL・ASA のセキュリティ・レベル/オブジェクト NAT/接続表。設定変更や障害のたびに収束後の状態を計算し直します。
- **設定の保存と再起動**: `copy running-config startup-config` / `write memory` / `reload` が実機と同じく動きます
  (保存しないで再起動すると変更は消えます)。パスワードは IOS=type 9(scrypt)、NX-OS=SHA-256 crypt、ASA=PBKDF2-SHA512 でハッシュにします。
- **PC・サーバー(Windows)**: `ipconfig /release /renew`、`ping`、`tracert`、`arp -a`、`nslookup`、PowerShell の
  `Test-NetConnection`・`Get-NetIPAddress`・`Get-DhcpServerv4Lease` など。
- **障害を起こす**: ケーブル断・電源断・ケーブルのつなぎ替え・持ち込みスイッチ(ROGUE-SW)の接続など。構成図の右クリックかメニューから。
- **学習コース 8 コース 28 レッスン**: 操作するたびに自動で採点。ヒント・模範解答・模範解答の自動実行つき。
- **見える化**: 構成図(リンク状態・STP のブロック・直前のパケットの経路)、「いま起きたこと」(syslog と日本語の説明)、
  「パケットの旅」(各機器での経路選択・ACL・NAT・ARP の処理)。

## ネットワーク構成(架空の企業)

| 拠点 | 機器 | 機種 / OS | 役割 |
|---|---|---|---|
| 東京本社 | HQ-CORE-01/02 | C9500-24Y4C / IOS XE 17.15.3 | コア(OSPF エリア 0/10 の ABR) |
| | HQ-DIST-01/02 | C9500-48Y4C / IOS XE 17.15.3 | ディストリビューション(SVI・HSRP・DHCP リレー) |
| | HQ-ACC-01/02 | C9300-48P / IOS XE 17.15.3 | アクセス |
| | HQ-WAN-01/02 | C8300-1N1S-4T2X / IOS XE 17.15.3 | 閉域網の WAN ルーター(eBGP、主/副) |
| 東京本社 境界 | HQ-INET-01 | C8300-1N1S-4T2X / IOS XE 17.15.3 | インターネット境界ルーター(ISP と eBGP) |
| | HQ-FW-01 | FPR-3110 / ASA 9.22(1)2 | インターネット境界ファイアウォール(inside / outside / dmz) |
| 東京本社 DC | DC-NX-01/02 | N9K-C93180YC-FX3 / NX-OS 10.4(5) | DC スイッチ(vPC・SVI・HSRP・OSPF エリア 10) |
| 大阪支店 | BR1-RTR / BR1-SW | C8200-1N-4T / C9200L | 閉域網＋インターネット回線(IP SLA で切り替え) |
| 名古屋支店 | BR2-RTR | C8200-1N-4T | 閉域網のみ |
| 事業者 | CARRIER-PE01 / ISP-A-EDGE01 | ASR1001-X | 閉域網の PE(AS 64600)/ ISP(AS 64500) |

PC・サーバーは PC-SALES-01/02、PC-ENG-01/02、PC-BR1-01、PC-BR2-01、SRV-AD-01(AD・DNS・DHCP)、SRV-FILE-01、SRV-MGMT-01、
DMZ-WEB-01、INET-SRV。アドレス計画・ルーティング/冗長化の設計・コマンド早見表はアプリの「リファレンス」タブにまとめています。

全機器のログインは ユーザー `netadmin` / パスワード `Cisco123!`(enable も同じ)です。

## 学習コース

| コース | レッスン |
|---|---|
| 1. はじめての Cisco IOS XE | モードとヘルプ / インターフェースと隣接機器 / 設定の変更と保存 / SSH |
| 2. L2 スイッチング | VLAN / トランクとネイティブ VLAN / Rapid PVST+ / EtherChannel(LACP)/ 持ち込みスイッチと BPDU ガード |
| 3. ゲートウェイと IP サービス | SVI と HSRP / DHCP リレーと Windows の DHCP サーバー / 静的経路と IP SLA |
| 4. OSPF | 隣接関係と経路 / 隣接が張れない(タイマー不一致)/ エリアと経路集約 / default-information originate |
| 5. WAN と BGP | 閉域網との eBGP / 経路制御と WAN の冗長化 / セッションが張れない |
| 6. データセンター(NX-OS) | NX-OS の基本と feature / vPC / DC の L3(OSPF と HSRP) |
| 7. インターネット境界(ASA) | nameif とセキュリティ・レベル / NAT(PAT と静的 NAT)/ ACL と packet-tracer |
| 8. 総合トラブルシューティング | PC が IP アドレスを取れない / 支店から DC に届かない / HSRP が両方 Active |

進捗は `%LOCALAPPDATA%\CiscoNetworkSimulator` に保存します。

## 動かし方

必要なもの: Windows 10/11、.NET 10 SDK

- `起動.cmd` をダブルクリック(初回はビルドしてから起動します)
- またはコマンドで:

```bash
dotnet run --project src/CiscoSim.App -c Release
```

テスト(設定の往復・CLI・ネットワーク計算・全レッスンの模範解答の検証):

```bash
dotnet test
```

画面の自動撮影: `CiscoNetworkSimulator.exe --tour 出力フォルダ`(`docs/screens` の画像はこれで撮ったものです)

## フォルダー構成

| パス | 内容 |
|---|---|
| `src/CiscoSim.Engine` | シミュレーターの本体(画面に依存しない) |
| `  Config/` `Ios/` `Nxos/` `Asa/` | 設定のモデル、各 OS の構文(文法木)・show コマンド・running-config の出力 |
| `  Net/` | 収束計算(STP・LACP・vPC・HSRP・OSPF・BGP・DHCP)とパケットの転送(ARP・ACL・NAT・ASA) |
| `  Hosts/` | Windows のコマンド(cmd と PowerShell) |
| `  Lab/` | 構成(トポロジー)・障害の注入・学習コース |
| `  Seed/` | 各機器の初期設定(startup-config) |
| `src/CiscoSim.App` | WinForms の画面(構成図・コンソール・学習パネル・ログ・パケットの旅) |
| `tests/CiscoSim.Tests` | xUnit のテスト |
| `tools/` | 初期設定の生成スクリプト・アイコンの生成 |
| `docs/screens` | 画面の撮影 |

## 実機との違い(前提と推測)

- **時間の経過は模擬しません。** OSPF・BGP・HSRP・STP・vPC は、設定や障害が変わった瞬間に収束後の状態になります。
- パケットは 1 つずつ経路を計算して届けます。帯域・遅延・輻輳は模擬せず、応答時間は目安の値です。
- カウンター・プロセス ID・メモリ量・シリアル番号などは、それらしく作った値です。
- 出力の書式とエラー・メッセージは、Cisco の公式ドキュメント・コマンド リファレンス・テクニカル ノートの出力例に合わせています。
  公式資料で確認できなかった一部の書式(NX-OS の `show interface brief` の列の細部、ASA 9.22 の `show running-config` の細部、
  Catalyst の `show users` の回線番号など)は、近い版の実例から合理的に推測しています。
- 受け付けるのは学習に必要な範囲のコマンドです。対応していないコマンドは実機と同じ形式のエラーになります。
- 構成・機器名・アドレスはすべて架空です(アドレスは RFC 1918 と文書用アドレス 192.0.2.0/24・198.51.100.0/24・203.0.113.0/24)。

## 画面

| | |
|---|---|
| ![](docs/screens/02_IOSXE_コンソールとヘルプ.png) | ![](docs/screens/05_PCからtracert_構成図に経路.png) |
| ![](docs/screens/06_パケットの旅.png) | ![](docs/screens/09_vPC_ピアリンク断.png) |
| ![](docs/screens/10_ASA_packet-tracer.png) | ![](docs/screens/13_BGP.png) |
