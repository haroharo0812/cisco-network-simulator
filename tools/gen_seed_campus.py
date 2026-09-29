# -*- coding: utf-8 -*-
"""本社キャンパス(ディストリビューション・コア)の startup-config を生成する。
出力先: src/CiscoSim.Engine/Seed/*.cfg
{{SECRET}} / {{ENABLE}} は読み込み時に type 9(scrypt)のハッシュへ置き換える。"""
import os

OUT = os.path.join(os.path.dirname(__file__), "..", "src", "CiscoSim.Engine", "Seed")

COMMON_TOP = """!
vrf definition Mgmt-vrf
 !
 address-family ipv4
 exit-address-family
 !
 address-family ipv6
 exit-address-family
!
logging buffered 64000 informational
enable secret 9 {{ENABLE}}
!
aaa new-model
!
aaa authentication login default local
aaa authorization exec default local
!
aaa session-id common
clock timezone JST 9 0
!
ip routing
!
no ip domain lookup
ip domain name corp.example.com
ip name-server 10.2.100.10
!
login block-for 120 attempts 5 within 60
login on-failure log
login on-success log
"""


def tail(mgmt_src, loc):
    return f"""no ip http server
no ip http secure-server
ip ssh version 2
!
ip access-list standard MGMT-ACCESS
 10 permit 10.1.99.0 0.0.0.255
 20 permit 10.2.100.0 0.0.0.255
 30 permit 10.255.0.0 0.0.0.255
 40 deny   any log
ip access-list standard SNMP-ACCESS
 10 permit 10.2.100.20
!
logging trap informational
logging source-interface {mgmt_src}
logging host 10.2.100.20
!
snmp-server community N3tM0n-RO RO SNMP-ACCESS
snmp-server location {loc}
snmp-server contact netops@corp.example.com
!
control-plane
 service-policy input system-cpp-policy
!
banner motd ^C
*** Authorized access only. All activity is logged. ***
^C
!
line con 0
 exec-timeout 15 0
 logging synchronous
 stopbits 1
line vty 0 4
 access-class MGMT-ACCESS in
 exec-timeout 15 0
 logging synchronous
 transport input ssh
line vty 5 15
 access-class MGMT-ACCESS in
 exec-timeout 15 0
 logging synchronous
 transport input ssh
!
ntp source {mgmt_src}
ntp server 10.2.100.10
!
end
"""


def p2p(ifname, desc, ip):
    return f"""interface {ifname}
 description {desc}
 no switchport
 ip address {ip} 255.255.255.252
 ip ospf network point-to-point
!
"""


VLANS = [(10, "SALES"), (20, "ENGINEERING"), (30, "VOICE"), (99, "MGMT"), (998, "UNUSED"), (999, "NATIVE-UNUSED")]


def dist(name, n, lo, core1ip, core2ip, prim, sec):
    me = 2 if n == 1 else 3
    other = "HQ-DIST-02" if n == 1 else "HQ-DIST-01"
    primset = [int(x) for x in prim.split(",")]
    s = "service timestamps debug datetime msec localtime show-timezone\nservice timestamps log datetime msec localtime show-timezone\nhostname " + name + "\n" + COMMON_TOP
    s += "vtp domain CORP\nvtp mode transparent\n!\n"
    s += "license boot level network-advantage addon dna-advantage\nmemory free low-watermark processor 176448\ndiagnostic bootup level minimal\n!\n"
    s += "spanning-tree mode rapid-pvst\nspanning-tree extend system-id\n"
    s += f"spanning-tree vlan {prim} priority 24576\nspanning-tree vlan {sec} priority 28672\n!\n"
    s += "username netadmin privilege 15 secret 9 {{SECRET}}\n!\nredundancy\n mode sso\n!\n"
    s += "track 1 interface HundredGigE1/0/51 line-protocol\n!\ntrack 2 interface HundredGigE1/0/52 line-protocol\n!\n"
    s += "transceiver type all\n monitoring\n!\n"
    for vid, vn in VLANS:
        s += f"vlan {vid}\n name {vn}\n!\n"
    s += f"interface Loopback0\n description ROUTER-ID\n ip address {lo} 255.255.255.255\n!\n"
    s += f"interface Port-channel1\n description TO_{other}_L2-TRUNK\n switchport trunk native vlan 999\n switchport trunk allowed vlan 10,20,30,99\n switchport mode trunk\n switchport nonegotiate\n!\n"
    s += "interface GigabitEthernet0/0\n vrf forwarding Mgmt-vrf\n no ip address\n shutdown\n negotiation auto\n!\n"
    upl = 1 if n == 1 else 2
    for p in range(1, 49):
        s += f"interface TwentyFiveGigE1/0/{p}\n"
        if p in (1, 2):
            acc = "HQ-ACC-01" if p == 1 else "HQ-ACC-02"
            s += f" description DOWNLINK_{acc} Te1/1/{upl}\n switchport trunk native vlan 999\n switchport trunk allowed vlan 10,20,30,99\n switchport mode trunk\n switchport nonegotiate\n"
        else:
            s += " shutdown\n"
        s += "!\n"
    for p in (49, 50):
        s += f"interface HundredGigE1/0/{p}\n description TO_{other} Hu1/0/{p}\n switchport trunk native vlan 999\n switchport trunk allowed vlan 10,20,30,99\n switchport mode trunk\n switchport nonegotiate\n channel-group 1 mode active\n!\n"
    s += p2p("HundredGigE1/0/51", "TO_HQ-CORE-01 Hu1/0/%d" % (25 if n == 1 else 26), core1ip)
    s += p2p("HundredGigE1/0/52", "TO_HQ-CORE-02 Hu1/0/%d" % (25 if n == 1 else 26), core2ip)
    s += "interface Vlan1\n no ip address\n shutdown\n!\n"
    for vid, vn in [(10, "SALES"), (20, "ENGINEERING"), (30, "VOICE"), (99, "MGMT")]:
        act = vid in primset
        s += f"interface Vlan{vid}\n description {vn}\n ip address 10.1.{vid}.{me} 255.255.255.0\n"
        if vid != 99:
            s += " ip helper-address 10.2.100.10\n"
        s += " no ip redirects\n"
        s += f" standby version 2\n standby {vid} ip 10.1.{vid}.1\n"
        if act:
            s += f" standby {vid} priority 110\n"
        s += f" standby {vid} preempt\n"
        s += f" standby {vid} authentication md5 key-string Hsrp#Key1\n"
        s += f" standby {vid} name HSRP-VL{vid}\n"
        if act:
            s += f" standby {vid} track 1 decrement 10\n standby {vid} track 2 decrement 10\n"
        s += "!\n"
    s += f"""router ospf 1
 router-id {lo}
 auto-cost reference-bandwidth 100000
 passive-interface default
 no passive-interface HundredGigE1/0/51
 no passive-interface HundredGigE1/0/52
 network 10.0.0.0 0.0.0.255 area 0
 network 10.1.0.0 0.0.255.255 area 0
 network {lo} 0.0.0.0 area 0
!
"""
    s += "ip forward-protocol nd\n" + tail("Loopback0", "TOKYO-HQ 3F MDF")
    return s


def core(name, n, lo, links):
    other = "HQ-CORE-02" if n == 1 else "HQ-CORE-01"
    s = "service timestamps debug datetime msec localtime show-timezone\nservice timestamps log datetime msec localtime show-timezone\nhostname " + name + "\n" + COMMON_TOP
    s += "license boot level network-advantage addon dna-advantage\nmemory free low-watermark processor 176448\ndiagnostic bootup level minimal\n!\n"
    s += "spanning-tree mode rapid-pvst\nspanning-tree extend system-id\n!\n"
    s += "username netadmin privilege 15 secret 9 {{SECRET}}\n!\nredundancy\n mode sso\n!\ntransceiver type all\n monitoring\n!\n"
    s += f"interface Loopback0\n description ROUTER-ID\n ip address {lo} 255.255.255.255\n!\n"
    s += f"interface Port-channel1\n description TO_{other}_L3\n no switchport\n ip address 10.0.0.{1 if n == 1 else 2} 255.255.255.252\n ip ospf network point-to-point\n!\n"
    s += "interface GigabitEthernet0/0\n vrf forwarding Mgmt-vrf\n no ip address\n shutdown\n negotiation auto\n!\n"
    for p in range(1, 25):
        if p in links:
            d, ip, extra = links[p]
            s += f"interface TwentyFiveGigE1/0/{p}\n description {d}\n no switchport\n ip address {ip} 255.255.255.252\n"
            if "noospf" not in extra:
                s += " ip ospf network point-to-point\n"
            s += "!\n"
        else:
            s += f"interface TwentyFiveGigE1/0/{p}\n shutdown\n!\n"
    for p in (25, 26):
        d, ip, extra = links[p]
        s += p2p(f"HundredGigE1/0/{p}", d, ip)
    for p in (27, 28):
        s += f"interface HundredGigE1/0/{p}\n description TO_{other} Hu1/0/{p}\n no switchport\n no ip address\n channel-group 1 mode active\n!\n"
    s += "interface Vlan1\n no ip address\n shutdown\n!\n"
    s += f"router ospf 1\n router-id {lo}\n auto-cost reference-bandwidth 100000\n area 10 range 10.2.0.0 255.255.0.0\n passive-interface default\n no passive-interface Port-channel1\n"
    for p in sorted(links):
        if "noospf" in links[p][2]:
            continue
        s += f" no passive-interface {'TwentyFiveGigE' if p < 25 else 'HundredGigE'}1/0/{p}\n"
    for p in sorted(links):
        d, ip, extra = links[p]
        if "noospf" in extra:
            continue
        area = "10" if "area10" in extra else "0"
        last = int(ip.rsplit(".", 1)[1]) & ~3
        net = ip.rsplit(".", 1)[0] + "." + str(last)
        s += f" network {net} 0.0.0.3 area {area}\n"
    s += f" network 10.0.0.0 0.0.0.3 area 0\n network {lo} 0.0.0.0 area 0\n"
    if n == 1:
        s += " default-information originate\n"
    s += "!\nip forward-protocol nd\n"
    if n == 1:
        s += "ip route 0.0.0.0 0.0.0.0 10.0.0.54 name DEFAULT_TO_HQ-FW-01\n"
    s += tail("Loopback0", "TOKYO-HQ 1F SERVER-ROOM")
    return s


def write(name, text):
    with open(os.path.join(OUT, name + ".cfg"), "w", encoding="utf-8", newline="\n") as f:
        f.write(text)


write("HQ-DIST-01", dist("HQ-DIST-01", 1, "10.255.0.3", "10.0.0.6", "10.0.0.14", "10,30,99", "20"))
write("HQ-DIST-02", dist("HQ-DIST-02", 2, "10.255.0.4", "10.0.0.10", "10.0.0.18", "20", "10,30,99"))
write("HQ-CORE-01", core("HQ-CORE-01", 1, "10.255.0.1", {
    1: ("TO_HQ-WAN-01 Te0/0/4", "10.0.0.21", ""),
    2: ("TO_HQ-WAN-02 Te0/0/5", "10.0.0.29", ""),
    3: ("TO_DC-NX-01 Eth1/47", "10.0.0.37", "area10"),
    4: ("TO_DC-NX-02 Eth1/47", "10.0.0.45", "area10"),
    5: ("TO_HQ-FW-01 Eth1/9 (inside)", "10.0.0.53", "noospf"),
    25: ("TO_HQ-DIST-01 Hu1/0/51", "10.0.0.5", ""),
    26: ("TO_HQ-DIST-02 Hu1/0/51", "10.0.0.9", ""),
}))
write("HQ-CORE-02", core("HQ-CORE-02", 2, "10.255.0.2", {
    1: ("TO_HQ-WAN-02 Te0/0/4", "10.0.0.25", ""),
    2: ("TO_HQ-WAN-01 Te0/0/5", "10.0.0.33", ""),
    3: ("TO_DC-NX-01 Eth1/48", "10.0.0.41", "area10"),
    4: ("TO_DC-NX-02 Eth1/48", "10.0.0.49", "area10"),
    25: ("TO_HQ-DIST-01 Hu1/0/52", "10.0.0.13", ""),
    26: ("TO_HQ-DIST-02 Hu1/0/52", "10.0.0.17", ""),
}))
print("ok")
