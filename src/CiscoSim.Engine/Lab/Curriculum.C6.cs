namespace CiscoSim.Engine;

public static partial class Curriculum
{
    // =====================================================================
    // コース 6: データセンター(NX-OS)
    // =====================================================================
    static Lesson L20() => new()
    {
        Id = "L20", Title = "NX-OS の基本と feature",
        Intro = """
            データセンターの DC-NX-01/02 は Nexus 9300(N9K-C93180YC-FX3)で、OS は NX-OS です。
            IOS XE と似ていますが、次の点が違います。
              ・ログインすると最初から特権モード(DC-NX-01#)。enable はない
              ・機能は「feature ospf」「feature vpc」のように有効にしてから使う。有効にしていない機能のコマンドは存在しない扱い
              ・running-config の字下げは 2 文字、ブロックの区切りは空行(! は使わない)
              ・IP アドレスは「ip address 10.2.100.2/24」のようにプレフィックス長で書く
              ・設定モードのまま show や ping を実行できる(do が不要)
              ・インターフェースは Ethernet1/1(省略形 e1/1)、Port-channel は port-channel10(Po10)
              ・エラーは「% Invalid command at '^' marker.」
            """,
        Note = """
            ・NX-OS の ping / traceroute は Linux 風の出力です(64 bytes from ...: icmp_seq=0 ttl=... time=... ms)。
            ・NX-OS の OSPF の参照帯域幅の既定は 40G です。このネットワークでは IOS 側に合わせて 100 Gbps にしています。
            """,
        Steps =
        {
            Step("DC-NX-01", "DC-NX-01 でバージョンを表示してください。",
                "DC-NX-01: show version",
                c => Ok(c.Ran("DC-NX-01", @"^show version"), "DC-NX-01 で show version を実行してください。"),
                "NXOS: version 10.4(5)、ハードウェアは cisco Nexus9000 C93180YC-FX3 Chassis です。"),
            Step("DC-NX-01", "有効になっている feature を一覧表示してください。",
                "DC-NX-01: show feature",
                c => Ok(c.Ran("DC-NX-01", @"^show feature"), "show feature を実行してください。"),
                "ospf、interface-vlan、hsrp、lacp、vpc、lldp が enabled です。bgp は disabled です。"),
            Step("DC-NX-01", "設定モードに入り、有効になっていない BGP の設定(router bgp 65000)を試してください(エラーになります)。",
                "DC-NX-01: configure terminal\nDC-NX-01: router bgp 65000",
                c => Ok(c.Saw("DC-NX-01", @"^router bgp", @"Invalid command") || c.Journal.Any(j => j.Dev?.Name == "DC-NX-01" && j.Cmd.Trim().StartsWith("router bgp") && j.Output.Contains("Invalid command")), "configure terminal のあと router bgp 65000 を実行してください。"),
                "feature bgp を有効にしていないので、router bgp というコマンド自体が存在しません。^ の位置が「ここから先が分からない」ことを示しています。"),
            Step("DC-NX-01", "設定モードのまま、インターフェースの状態を一覧表示してください(do は不要です)。",
                "DC-NX-01: show interface brief\nDC-NX-01: end",
                c => Ok(c.Ran("DC-NX-01", @"^show interface brief"), "show interface brief を実行してください。"),
                "Ethernet、Port-channel、mgmt0、Vlan、loopback の種類ごとに表が分かれて表示されます。使っていないポートは Administratively down(NX-OS の物理ポートは既定で shutdown)です。"),
            Step("DC-NX-01", "OSPF に関係する設定だけを表示してください。",
                "DC-NX-01: show running-config ospf",
                c => Ok(c.Ran("DC-NX-01", @"^show running-config ospf"), "show running-config ospf を実行してください。"),
                "NX-OS では OSPF をインターフェースで「ip router ospf 1 area 0.0.0.10」のように有効にします(network コマンドは使いません)。エリア番号はドット区切りで表示されます。"),
        }
    };

    static Lesson L21() => new()
    {
        Id = "L21", Title = "vPC(2 台で 1 つの EtherChannel)",
        Intro = """
            サーバー SRV-AD-01 は 2 枚の NIC を LACP でチーミングし、DC-NX-01 と DC-NX-02 の「別々のスイッチ」につないでいます。
            普通の EtherChannel は 1 台のスイッチでしか組めませんが、vPC(virtual Port Channel)は 2 台の Nexus を
            相手から見て 1 台に見せることで、スイッチをまたいだ EtherChannel を実現します。STP でのブロックも起きません。

            vPC の部品
              ・vPC ドメイン(vpc domain 10)… 2 台で同じ番号
              ・ピアリンク(port-channel1、Eth1/53-54)… 2 台の間の制御情報と、片側にしかつながっていない通信を運ぶ
              ・ピア キープアライブ(mgmt0 同士、vrf management)… 相手が生きているかの確認(ピアリンクとは別の経路)
              ・vPC(port-channel10 に vpc 10)… サーバー向けの Port-channel。両方の Nexus で同じ番号
            役割は role priority の小さい DC-NX-01 が primary、DC-NX-02 が secondary です。

            ピアリンクが切れたのにキープアライブで相手が生きていると分かったら、secondary は自分の vPC と SVI を止めます。
            両方が勝手に動いて通信が二重になる「デュアル・アクティブ」を防ぐためです。
            """,
        Note = """
            ・vPC の整合性チェック(Type 1)は、ポートのモード・速度・ネイティブ VLAN などが両方の Nexus でそろっているかを見ます。そろっていないと secondary 側の vPC が止まります。
            ・SRV-MGMT-01 は DC-NX-01 にだけつながった「オーファン・ポート」です。
            """,
        Steps =
        {
            Step("DC-NX-01", "DC-NX-01 で vPC の状態を表示してください。",
                "DC-NX-01: show vpc",
                c => Ok(c.Ran("DC-NX-01", @"^show vpc$"), "show vpc を実行してください。"),
                "Peer status: peer adjacency formed ok、keep-alive: peer is alive、role: primary、vPC 10/11 が up / success です。"),
            Step("DC-NX-01", "Port-channel の一覧を表示してください。",
                "DC-NX-01: show port-channel summary",
                c => Ok(c.Ran("DC-NX-01", @"^show port-channel summary"), "show port-channel summary を実行してください。"),
                "Po1(ピアリンク、Eth1/53-54)、Po10(SRV-AD-01、Eth1/1)、Po11(SRV-FILE-01、Eth1/2)が SU(L2 で up)です。1 台あたりのメンバーは 1 本でも、2 台合わせてサーバーから見ると 2 本の束です。"),
            Step("DC-NX-01", "vPC 10 の整合性パラメーターを、相手の値と並べて表示してください。",
                "DC-NX-01: show vpc consistency-parameters vpc 10",
                c => Ok(c.Ran("DC-NX-01", @"^show vpc consistency-parameters vpc 10"), "show vpc consistency-parameters vpc 10 を実行してください。"),
                "Local Value と Peer Value がすべて同じです。Type 1 の値が 1 つでも違えば vPC は止まります。"),
            Step("DC-NX-01", "障害: ピアリンクのケーブルが 2 本とも切れます(DC-NX-01 の Eth1/53 と Eth1/54)。",
                "!CUT DC-NX-01 Ethernet1/53\n!CUT DC-NX-01 Ethernet1/54",
                c => Ok(If(c, "DC-NX-01", "Ethernet1/53").Link?.Cut == true && If(c, "DC-NX-01", "Ethernet1/54").Link?.Cut == true, "DC-NX-01 の Ethernet1/53 と Ethernet1/54 のケーブルを抜いてください。"),
                "%VPC-2-VPC_SUSP_ALL_VPC: Peer-link going down, suspending all vPCs on secondary が DC-NX-02 に出ます。",
                null, "EVENTS"),
            Step("DC-NX-02", "DC-NX-02(secondary)で vPC の要約を表示してください。",
                "DC-NX-02: show vpc brief",
                c => Ok(c.Saw("DC-NX-02", @"^show vpc brief", @"peer link is down") && c.Saw("DC-NX-02", @"^show vpc brief", @"down\*"), "DC-NX-02 で show vpc brief を実行してください。"),
                "Peer status: peer link is down、キープアライブは peer is alive、vPC 10/11 は down*(ピアリンク経由で相手が転送)です。secondary の SVI も止まり、HSRP は DC-NX-01 だけが Active になります。"),
            Step("SRV-AD-01", "SRV-AD-01 から本社の PC(10.1.10.101)へ ping して、通信が続いていることを確認し、ピアリンクを戻してください。",
                "SRV-AD-01: ping 10.1.10.101\n!RESTORE DC-NX-01 Ethernet1/53\n!RESTORE DC-NX-01 Ethernet1/54",
                c => Ok(c.Ran("SRV-AD-01", @"^ping") && If(c, "DC-NX-01", "Ethernet1/53").Link?.Cut == false && If(c, "DC-NX-01", "Ethernet1/54").Link?.Cut == false, "SRV-AD-01 で ping 10.1.10.101 を実行してから、2 本のケーブルを挿し直してください。"),
                "サーバーの NIC チームは DC-NX-01 側だけで通信を続けました。ピアリンクが戻ると、DC-NX-02 の vPC と SVI も復帰します。"),
        }
    };

    static Lesson L22() => new()
    {
        Id = "L22", Title = "DC の L3(OSPF と HSRP)",
        Intro = """
            DC のサーバーのゲートウェイは DC-NX-01/02 の SVI(interface Vlan100 / Vlan110)で、HSRP の仮想 IP .1 を使います。
              VLAN 100 DC-SERVER 10.2.100.0/24 … DC-NX-01 が Active
              VLAN 110 DC-FILE   10.2.110.0/24 … DC-NX-02 が Active
            vPC の環境では peer-gateway を設定し、Standby 側でも仮想 MAC 宛てのフレームを転送します(両方がゲートウェイとして動く)。

            Nexus から本社のコアへは、Eth1/47-48 のルーテッド・ポート(no switchport)で OSPF エリア 10 の隣接を張ります。
            """,
        Note = """
            ・NX-OS の show ip route は「ubest/mbest」の形式で、経路ごとに *via の行が並びます。
            ・HSRP の Active の機器には、仮想 IP の /32 が「hsrp」という種類の経路として入ります。
            """,
        Steps =
        {
            Step("DC-NX-01", "DC-NX-01 で OSPF の隣接を表示してください。",
                "DC-NX-01: show ip ospf neighbors",
                c => Ok(c.Ran("DC-NX-01", @"^show ip ospf neighbors"), "show ip ospf neighbors を実行してください(NX-OS は neighbors と複数形)。"),
                "HQ-CORE-01(10.255.0.1)と HQ-CORE-02(10.255.0.2)が FULL/ - です。"),
            Step("DC-NX-01", "HSRP の一覧を表示してください。",
                "DC-NX-01: show hsrp brief",
                c => Ok(c.Ran("DC-NX-01", @"^show hsrp brief"), "show hsrp brief を実行してください。"),
                "Vlan100 は Active(local)、Vlan110 は Standby です。VLAN ごとに Active を分けて負荷を分散しています。"),
            Step("DC-NX-01", "経路表を表示して、キャンパスへの経路と既定経路を確認してください。",
                "DC-NX-01: show ip route",
                c => Ok(c.Ran("DC-NX-01", @"^show ip route$"), "show ip route を実行してください。"),
                "0.0.0.0/0 は ospf-1, type-2(HQ-CORE-01 が配った既定経路)、キャンパスの 10.1.x.0/24 は inter(エリア間)、10.2.100.1/32 は hsrp です。"),
            Step("DC-NX-01", "DC-NX-01 から本社の PC-ENG-01 のゲートウェイ(10.1.20.1)へ ping してください。",
                "DC-NX-01: ping 10.1.20.1",
                c => Ok(c.Ran("DC-NX-01", @"^ping 10\.1\.20\.1"), "ping 10.1.20.1 を実行してください。"),
                "NX-OS の ping は 5 回送り、最後に「0.00% packet loss」と round-trip の min/avg/max を表示します。"),
        }
    };
}
