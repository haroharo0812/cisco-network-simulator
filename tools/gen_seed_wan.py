# -*- coding: utf-8 -*-
"""WAN・インターネット境界・拠点・通信事業者のルーターの startup-config を生成する。"""
import os

OUT = os.path.join(os.path.dirname(__file__), "..", "src", "CiscoSim.Engine", "Seed")


def top(name, mgmt_vrf=True, carrier=False):
    s = f"service timestamps debug datetime msec localtime show-timezone\nservice timestamps log datetime msec localtime show-timezone\nhostname {name}\n!\n"
    if mgmt_vrf:
        s += "vrf definition Mgmt-intf\n !\n address-family ipv4\n exit-address-family\n !\n address-family ipv6\n exit-address-family\n!\n"
    s += "logging buffered 64000 informational\n"
    s += "enable secret 9 {{ENABLE}}\n!\n"
    if not carrier:
        s += "aaa new-model\n!\naaa authentication login default local\naaa authorization exec default local\n!\naaa session-id common\n"
    s += "clock timezone JST 9 0\n!\n"
    s += "no ip domain lookup\n"
    if not carrier:
        s += "ip domain name corp.example.com\nip name-server 10.2.100.10\n!\n"
        s += "login block-for 120 attempts 5 within 60\nlogin on-failure log\nlogin on-success log\n"
    else:
        s += "ip domain name carrier.example.net\n!\n"
    s += "!\nusername netadmin privilege 15 secret 9 {{SECRET}}\n!\nredundancy\n mode none\n!\n"
    return s


def bottom(src, loc, carrier=False, ntp=True):
    s = "no ip http server\nno ip http secure-server\nip ssh version 2\n!\n"
    if not carrier:
        s += "ip access-list standard MGMT-ACCESS\n 10 permit 10.1.99.0 0.0.0.255\n 20 permit 10.2.100.0 0.0.0.255\n 30 permit 10.255.0.0 0.0.0.255\n 40 deny   any log\n"
        s += "ip access-list standard SNMP-ACCESS\n 10 permit 10.2.100.20\n!\n"
        s += f"logging trap informational\nlogging source-interface {src}\nlogging host 10.2.100.20\n!\n"
        s += f"snmp-server community N3tM0n-RO RO SNMP-ACCESS\nsnmp-server location {loc}\nsnmp-server contact netops@corp.example.com\n!\n"
    s += "control-plane\n!\n"
    s += "banner motd ^C\n*** Authorized access only. All activity is logged. ***\n^C\n!\n" if not carrier else "banner motd ^C\n*** CARRIER EQUIPMENT - AUTHORIZED PERSONNEL ONLY ***\n^C\n!\n"
    s += "line con 0\n exec-timeout 15 0\n logging synchronous\n stopbits 1\n"
    if carrier:
        s += "line vty 0 4\n exec-timeout 15 0\n logging synchronous\n transport input ssh\n"
    else:
        s += "line vty 0 4\n access-class MGMT-ACCESS in\n exec-timeout 15 0\n logging synchronous\n transport input ssh\n"
    s += "!\n"
    if ntp:
        s += f"ntp source {src}\nntp server 10.2.100.10\n!\n"
    s += "end\n"
    return s


def gi(n, desc=None, ip=None, extra="", shut=False, prefix="0/0/"):
    s = f"interface GigabitEthernet{prefix}{n}\n"
    if desc:
        s += f" description {desc}\n"
    s += f" ip address {ip}\n" if ip else " no ip address\n"
    s += extra
    if shut:
        s += " shutdown\n"
    s += " negotiation auto\n!\n"
    return s


def mgmt0():
    return "interface GigabitEthernet0\n vrf forwarding Mgmt-intf\n no ip address\n shutdown\n negotiation auto\n!\n"


def wan(n):
    me = 11 if n == 1 else 12
    peer = 12 if n == 1 else 11
    lo = f"10.255.0.{me}"
    pe = f"172.16.{n}.2"
    s = top(f"HQ-WAN-0{n}")
    s += f"interface Loopback0\n description ROUTER-ID\n ip address {lo} 255.255.255.255\n!\n"
    s += gi(0, f"WAN_CARRIER-PE01 Gi0/0/{n - 1} (IP-VPN) CID:IPVPN-{400100 + n}", f"172.16.{n}.1 255.255.255.252")
    for k in (1, 2, 3):
        s += gi(k, shut=True)
    c1 = ("TO_HQ-CORE-01 Twe1/0/1", "10.0.0.22") if n == 1 else ("TO_HQ-CORE-02 Twe1/0/1", "10.0.0.26")
    c2 = ("TO_HQ-CORE-02 Twe1/0/2", "10.0.0.34") if n == 1 else ("TO_HQ-CORE-01 Twe1/0/2", "10.0.0.30")
    s += f"interface TenGigabitEthernet0/0/4\n description {c1[0]}\n ip address {c1[1]} 255.255.255.252\n ip ospf network point-to-point\n!\n"
    s += f"interface TenGigabitEthernet0/0/5\n description {c2[0]}\n ip address {c2[1]} 255.255.255.252\n ip ospf network point-to-point\n!\n"
    s += mgmt0()
    net1 = "10.0.0.20" if n == 1 else "10.0.0.24"
    net2 = "10.0.0.32" if n == 1 else "10.0.0.28"
    s += f"""router ospf 1
 router-id {lo}
 auto-cost reference-bandwidth 100000
 redistribute bgp 65001 subnets route-map RM-BGP-TO-OSPF
 passive-interface default
 no passive-interface TenGigabitEthernet0/0/4
 no passive-interface TenGigabitEthernet0/0/5
 network {net1} 0.0.0.3 area 0
 network {net2} 0.0.0.3 area 0
 network {lo} 0.0.0.0 area 0
!
router bgp 65001
 bgp router-id {lo}
 bgp log-neighbor-changes
 neighbor 10.255.0.{peer} remote-as 65001
 neighbor 10.255.0.{peer} description iBGP_HQ-WAN-0{2 if n == 1 else 1}
 neighbor 10.255.0.{peer} update-source Loopback0
 neighbor {pe} remote-as 64600
 neighbor {pe} description eBGP_CARRIER-PE01 (IP-VPN)
 neighbor {pe} password Bgp#Carrier1
 !
 address-family ipv4
  network 0.0.0.0
  network 10.0.0.0 mask 255.255.255.0
  network 10.1.0.0 mask 255.255.0.0
  network 10.2.0.0 mask 255.255.0.0
  network 10.255.0.0 mask 255.255.255.0
  neighbor 10.255.0.{peer} activate
  neighbor 10.255.0.{peer} next-hop-self
  neighbor {pe} activate
  neighbor {pe} soft-reconfiguration inbound
  neighbor {pe} prefix-list PL-HQ-OUT out
"""
    if n == 1:
        s += f"  neighbor {pe} route-map RM-MPLS-IN in\n"
    else:
        s += f"  neighbor {pe} route-map RM-MPLS-OUT out\n"
    s += " exit-address-family\n!\nip forward-protocol nd\n"
    for net, mask in [("10.0.0.0", "255.255.255.0"), ("10.1.0.0", "255.255.0.0"), ("10.2.0.0", "255.255.0.0"), ("10.255.0.0", "255.255.255.0")]:
        s += f"ip route {net} {mask} Null0 250 name BGP-AGGREGATE\n"
    s += "!\n"
    s += "ip prefix-list PL-BRANCHES seq 5 permit 10.11.0.0/16\nip prefix-list PL-BRANCHES seq 10 permit 10.12.0.0/16\nip prefix-list PL-BRANCHES seq 15 permit 10.255.0.16/28 le 32\n!\n"
    s += "ip prefix-list PL-HQ-OUT seq 5 permit 0.0.0.0/0\nip prefix-list PL-HQ-OUT seq 10 permit 10.0.0.0/24\nip prefix-list PL-HQ-OUT seq 15 permit 10.1.0.0/16\nip prefix-list PL-HQ-OUT seq 20 permit 10.2.0.0/16\nip prefix-list PL-HQ-OUT seq 25 permit 10.255.0.0/24\n!\n"
    if n == 1:
        s += "route-map RM-MPLS-IN permit 10\n description PREFER-HQ-WAN-01\n set local-preference 200\n!\n"
    else:
        s += "route-map RM-MPLS-OUT permit 10\n description MAKE-HQ-WAN-02-BACKUP\n set as-path prepend 65001 65001\n!\n"
    s += "route-map RM-BGP-TO-OSPF permit 10\n match ip address prefix-list PL-BRANCHES\n!\n"
    s += bottom("Loopback0", "TOKYO-HQ 1F SERVER-ROOM")
    return s


def inet():
    s = top("HQ-INET-01")
    s += gi(0, "ISP-A_UPLINK (INTERNET) CID:ISPA-7788-001", "198.51.100.2 255.255.255.252", " ip access-group ACL-INTERNET-IN in\n")
    s += gi(1, "TO_HQ-FW-01 Eth1/10 (outside)", "203.0.113.1 255.255.255.240")
    for k in (2, 3):
        s += gi(k, shut=True)
    s += "interface TenGigabitEthernet0/0/4\n no ip address\n shutdown\n!\ninterface TenGigabitEthernet0/0/5\n no ip address\n shutdown\n!\n"
    s += mgmt0()
    s += """router bgp 64501
 bgp router-id 203.0.113.1
 bgp log-neighbor-changes
 neighbor 198.51.100.1 remote-as 64500
 neighbor 198.51.100.1 description eBGP_ISP-A
 !
 address-family ipv4
  network 203.0.113.0
  neighbor 198.51.100.1 activate
  neighbor 198.51.100.1 prefix-list PL-PUBLIC-OUT out
 exit-address-family
!
ip forward-protocol nd
ip route 203.0.113.0 255.255.255.0 Null0 name BGP-AGGREGATE
!
ip access-list extended ACL-INTERNET-IN
 10 deny   ip 10.0.0.0 0.255.255.255 any
 20 deny   ip 172.16.0.0 0.15.255.255 any
 30 deny   ip 192.168.0.0 0.0.255.255 any
 40 deny   ip 203.0.113.0 0.0.0.255 any
 50 permit ip any any
!
ip prefix-list PL-PUBLIC-OUT seq 5 permit 203.0.113.0/24
!
"""
    s += bottom("GigabitEthernet0/0/1", "TOKYO-HQ 1F SERVER-ROOM", ntp=False)
    return s


def carrier_pe():
    s = top("CARRIER-PE01", carrier=True)
    s += gi(0, "CUST:CORP HQ-WAN-01 (AS65001)", "172.16.1.2 255.255.255.252")
    s += gi(1, "CUST:CORP HQ-WAN-02 (AS65001)", "172.16.2.2 255.255.255.252")
    s += gi(2, "CUST:CORP BR1-OSAKA (AS65011)", "172.16.11.2 255.255.255.252")
    s += gi(3, "CUST:CORP BR2-NAGOYA (AS65012)", "172.16.12.2 255.255.255.252")
    s += gi(4, shut=True) + gi(5, shut=True)
    s += "interface TenGigabitEthernet0/1/0\n no ip address\n shutdown\n!\ninterface TenGigabitEthernet0/1/1\n no ip address\n shutdown\n!\n"
    s += mgmt0()
    s += """router bgp 64600
 bgp router-id 172.16.255.1
 bgp log-neighbor-changes
 neighbor 172.16.1.1 remote-as 65001
 neighbor 172.16.1.1 description CORP-HQ-WAN-01
 neighbor 172.16.1.1 password Bgp#Carrier1
 neighbor 172.16.2.1 remote-as 65001
 neighbor 172.16.2.1 description CORP-HQ-WAN-02
 neighbor 172.16.2.1 password Bgp#Carrier1
 neighbor 172.16.11.1 remote-as 65011
 neighbor 172.16.11.1 description CORP-BR1-OSAKA
 neighbor 172.16.12.1 remote-as 65012
 neighbor 172.16.12.1 description CORP-BR2-NAGOYA
 !
 address-family ipv4
  neighbor 172.16.1.1 activate
  neighbor 172.16.2.1 activate
  neighbor 172.16.11.1 activate
  neighbor 172.16.12.1 activate
 exit-address-family
!
ip forward-protocol nd
!
"""
    s += bottom("GigabitEthernet0/0/0", "CARRIER POP TOKYO-01", carrier=True, ntp=False)
    return s


def isp():
    s = top("ISP-A-EDGE01", carrier=True)
    s += gi(0, "CUST:CORP HQ (AS64501)", "198.51.100.1 255.255.255.252")
    s += gi(1, "INTERNET-SEGMENT (TEST-NET-1)", "192.0.2.1 255.255.255.0")
    s += gi(2, "CUST:CORP BR1-OSAKA LOCAL-BREAKOUT", "198.51.100.5 255.255.255.252")
    s += gi(3, shut=True) + gi(4, shut=True) + gi(5, shut=True)
    s += "interface TenGigabitEthernet0/1/0\n no ip address\n shutdown\n!\ninterface TenGigabitEthernet0/1/1\n no ip address\n shutdown\n!\n"
    s += mgmt0()
    s += """router bgp 64500
 bgp router-id 192.0.2.1
 bgp log-neighbor-changes
 neighbor 198.51.100.2 remote-as 64501
 neighbor 198.51.100.2 description CORP-HQ-INET
 !
 address-family ipv4
  network 192.0.2.0
  neighbor 198.51.100.2 activate
  neighbor 198.51.100.2 default-originate
 exit-address-family
!
ip forward-protocol nd
!
"""
    s += bottom("GigabitEthernet0/0/1", "ISP-A POP TOKYO", carrier=True, ntp=False)
    return s


def br1():
    s = top("BR1-RTR", mgmt_vrf=False)
    s += """ip dhcp excluded-address 10.11.10.1 10.11.10.20
ip dhcp excluded-address 10.11.20.1 10.11.20.20
!
ip dhcp pool BR1-VLAN10
 network 10.11.10.0 255.255.255.0
 default-router 10.11.10.1
 dns-server 10.2.100.10
 domain-name corp.example.com
 lease 8
!
ip dhcp pool BR1-VLAN20
 network 10.11.20.0 255.255.255.0
 default-router 10.11.20.1
 dns-server 10.2.100.10
 domain-name corp.example.com
 lease 8
!
track 10 ip sla 1 reachability
 delay down 10 up 30
!
"""
    s += "interface Loopback0\n description ROUTER-ID\n ip address 10.255.0.21 255.255.255.255\n!\n"
    s += gi(0, "WAN_CARRIER-PE01 Gi0/0/2 (IP-VPN) CID:IPVPN-400111", "172.16.11.1 255.255.255.252")
    s += gi(1, "TO_BR1-SW Gi1/1/1 (TRUNK)")
    s += "interface GigabitEthernet0/0/1.10\n description SALES\n encapsulation dot1Q 10\n ip address 10.11.10.1 255.255.255.0\n ip nat inside\n!\n"
    s += "interface GigabitEthernet0/0/1.20\n description ENGINEERING\n encapsulation dot1Q 20\n ip address 10.11.20.1 255.255.255.0\n ip nat inside\n!\n"
    s += "interface GigabitEthernet0/0/1.99\n description MGMT\n encapsulation dot1Q 99\n ip address 10.11.99.1 255.255.255.0\n!\n"
    s += gi(2, "ISP-A_LOCAL-BREAKOUT CID:ISPA-7788-021", "198.51.100.6 255.255.255.252", " ip access-group ACL-INTERNET-IN in\n ip nat outside\n")
    s += gi(3, shut=True)
    s += """router bgp 65011
 bgp router-id 10.255.0.21
 bgp log-neighbor-changes
 neighbor 172.16.11.2 remote-as 64600
 neighbor 172.16.11.2 description eBGP_CARRIER-PE01 (IP-VPN)
 !
 address-family ipv4
  network 10.11.0.0 mask 255.255.0.0
  network 10.255.0.21 mask 255.255.255.255
  neighbor 172.16.11.2 activate
  neighbor 172.16.11.2 prefix-list PL-BR1-OUT out
 exit-address-family
!
ip forward-protocol nd
ip nat inside source list NAT-INSIDE interface GigabitEthernet0/0/2 overload
ip route 0.0.0.0 0.0.0.0 198.51.100.5 name LOCAL-INTERNET track 10
ip route 10.11.0.0 255.255.0.0 Null0 name BGP-AGGREGATE
!
ip access-list standard NAT-INSIDE
 10 permit 10.11.0.0 0.0.255.255
ip access-list extended ACL-INTERNET-IN
 10 deny   ip 10.0.0.0 0.255.255.255 any
 20 deny   ip 172.16.0.0 0.15.255.255 any
 30 deny   ip 192.168.0.0 0.0.255.255 any
 40 permit ip any any
!
ip prefix-list PL-BR1-OUT seq 5 permit 10.11.0.0/16
ip prefix-list PL-BR1-OUT seq 10 permit 10.255.0.21/32
ip sla 1
 icmp-echo 198.51.100.5 source-interface GigabitEthernet0/0/2
 frequency 10
ip sla schedule 1 life forever start-time now
!
"""
    s += bottom("Loopback0", "OSAKA-BRANCH 5F")
    return s


def br2():
    s = top("BR2-RTR", mgmt_vrf=False)
    s += "interface Loopback0\n description ROUTER-ID\n ip address 10.255.0.22 255.255.255.255\n!\n"
    s += gi(0, "WAN_CARRIER-PE01 Gi0/0/3 (IP-VPN) CID:IPVPN-400112", "172.16.12.1 255.255.255.252")
    s += gi(1, "LAN_PC-BR2-01", "10.12.10.1 255.255.255.0", " ip helper-address 10.2.100.10\n")
    s += gi(2, shut=True) + gi(3, shut=True)
    s += """router bgp 65012
 bgp router-id 10.255.0.22
 bgp log-neighbor-changes
 neighbor 172.16.12.2 remote-as 64600
 neighbor 172.16.12.2 description eBGP_CARRIER-PE01 (IP-VPN)
 !
 address-family ipv4
  network 10.12.0.0 mask 255.255.0.0
  network 10.255.0.22 mask 255.255.255.255
  neighbor 172.16.12.2 activate
  neighbor 172.16.12.2 prefix-list PL-BR2-OUT out
 exit-address-family
!
ip forward-protocol nd
ip route 10.12.0.0 255.255.0.0 Null0 name BGP-AGGREGATE
!
ip prefix-list PL-BR2-OUT seq 5 permit 10.12.0.0/16
ip prefix-list PL-BR2-OUT seq 10 permit 10.255.0.22/32
!
"""
    s += bottom("Loopback0", "NAGOYA-BRANCH 2F")
    return s


def br1sw():
    s = "service timestamps debug datetime msec localtime show-timezone\nservice timestamps log datetime msec localtime show-timezone\nhostname BR1-SW\n!\nlogging buffered 64000 informational\nenable secret 9 {{ENABLE}}\n!\n"
    s += "aaa new-model\n!\naaa authentication login default local\naaa authorization exec default local\n!\naaa session-id common\n"
    s += "clock timezone JST 9 0\nswitch 1 provision c9200l-24p-4g\n!\nno ip domain lookup\nip domain name corp.example.com\nip name-server 10.2.100.10\n!\n"
    s += "login block-for 120 attempts 5 within 60\nlogin on-failure log\nlogin on-success log\nvtp domain CORP\nvtp mode transparent\n!\n"
    s += "license boot level network-essentials\nmemory free low-watermark processor 134344\ndiagnostic bootup level minimal\n!\n"
    s += "spanning-tree mode rapid-pvst\nspanning-tree extend system-id\n!\nusername netadmin privilege 15 secret 9 {{SECRET}}\n!\nredundancy\n mode sso\n!\ntransceiver type all\n monitoring\n!\n"
    for vid, vn in [(10, "SALES"), (20, "ENGINEERING"), (99, "MGMT"), (998, "UNUSED"), (999, "NATIVE-UNUSED")]:
        s += f"vlan {vid}\n name {vn}\n!\n"
    for p in range(1, 25):
        s += f"interface GigabitEthernet1/0/{p}\n"
        if p == 1:
            s += " description PC-BR1-01\n switchport access vlan 10\n switchport mode access\n switchport port-security maximum 3\n switchport port-security violation restrict\n switchport port-security\n spanning-tree portfast\n spanning-tree bpduguard enable\n"
        else:
            s += " description UNUSED\n switchport access vlan 998\n switchport mode access\n shutdown\n spanning-tree portfast\n spanning-tree bpduguard enable\n"
        s += "!\n"
    s += "interface GigabitEthernet1/1/1\n description UPLINK_BR1-RTR Gi0/0/1\n switchport trunk native vlan 999\n switchport trunk allowed vlan 10,20,99\n switchport mode trunk\n switchport nonegotiate\n!\n"
    for p in (2, 3, 4):
        s += f"interface GigabitEthernet1/1/{p}\n shutdown\n!\n"
    s += "interface Vlan1\n no ip address\n shutdown\n!\ninterface Vlan99\n description MGMT\n ip address 10.11.99.11 255.255.255.0\n!\n"
    s += "ip default-gateway 10.11.99.1\n"
    s += bottom("Vlan99", "OSAKA-BRANCH 5F")
    return s


def write(name, text):
    with open(os.path.join(OUT, name + ".cfg"), "w", encoding="utf-8", newline="\n") as f:
        f.write(text)


write("HQ-WAN-01", wan(1))
write("HQ-WAN-02", wan(2))
write("HQ-INET-01", inet())
write("CARRIER-PE01", carrier_pe())
write("ISP-A-EDGE01", isp())
write("BR1-RTR", br1())
write("BR1-SW", br1sw())
write("BR2-RTR", br2())
print("ok")
