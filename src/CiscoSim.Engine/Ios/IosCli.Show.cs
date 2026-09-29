namespace CiscoSim.Engine;

public static partial class IosCli
{
    /// <summary>show コマンドの登録(ユーザー・モードと特権モード)。</summary>
    static void BuildShow()
    {
        void S(string pattern, Action<CmdCtx> run, bool privOnly = false, bool hidden = false)
        {
            G("priv").Add("show " + pattern, run, hidden);
            if (!privOnly) G("user").Add("show " + pattern, run, hidden);
        }
        void Hs(string path, string help) { H("priv", "show " + path, help); H("user", "show " + path, help); }
        Hs("", "Show running system information");

        S("version", IosShow.Version);
        Hs("version", "System hardware and software status");
        S("running-config [all]", c => c.W(IosRun.Render(c.Dev)), privOnly: true);
        S("running-config interface IFACE:if", IosShow.RunIf, privOnly: true);
        S("running-config {view full|partition}", c => c.W(IosRun.Render(c.Dev)), privOnly: true, hidden: true);
        Hs("running-config", "Current operating configuration");
        Hs("running-config interface", "Show interface configuration");
        Hs("running-config all", "Configuration with defaults");
        S("startup-config", IosShow.Startup, privOnly: true);
        Hs("startup-config", "Contents of startup configuration");

        // インターフェース
        S("interfaces [IFACE:if]", IosShow.Interfaces);
        S("interfaces status [err-disabled]", IosShow.IfStatus);
        S("interfaces IFACE:if status", IosShow.IfStatus);
        S("interfaces description", IosShow.IfDescr);
        S("interfaces [IFACE:if] trunk", IosShow.Trunk);
        S("interfaces [IFACE:if] switchport", IosShow.Switchport);
        S("interfaces [IFACE:if] counters [errors]", IosShow.IfCounters);
        S("interfaces [IFACE:if] etherchannel", IosShow.IfEtherchannel);
        S("interfaces transceiver", IosShow.Transceiver);
        Hs("interfaces", "Interface status and configuration");
        Hs("interfaces status", "Show interface line status");
        Hs("interfaces status err-disabled", "Show interfaces in err-disabled state");
        Hs("interfaces description", "Show interface description");
        Hs("interfaces trunk", "Show interface trunk information");
        Hs("interfaces switchport", "Show interface switchport information");
        Hs("interfaces counters", "Show interface counters");
        Hs("interfaces transceiver", "Show interface transceiver");
        S("ip interface brief", IosShow.IpIntBrief);
        S("ip interface [IFACE:if]", IosShow.IpInt);
        S("ip interface brief IFACE:if", IosShow.IpIntBrief);
        Hs("ip", "IP information");
        Hs("ip interface", "IP interface status and configuration");
        Hs("ip interface brief", "Brief summary of IP status and configuration");

        // VLAN・VTP・STP
        S("vlan [brief]", IosShow.Vlan);
        S("vlan id <1-4094>:v", IosShow.Vlan);
        S("vlan summary", IosShow.VlanSummary);
        Hs("vlan", "VTP VLAN status");
        Hs("vlan brief", "VTP all VLAN status in brief");
        Hs("vlan id", "VTP VLAN status by VLAN id");
        Hs("vlan summary", "VLAN summary information");
        S("vtp status", IosShow.VtpStatus);
        S("vtp password", IosShow.VtpPassword, privOnly: true);
        Hs("vtp", "VTP information");
        Hs("vtp status", "VTP domain status");
        S("spanning-tree [vlan VLANS:v] [brief]", IosShow.Stp);
        S("spanning-tree vlan VLANS:v detail", IosShow.StpDetail);
        S("spanning-tree detail", IosShow.StpDetail);
        S("spanning-tree summary [totals]", IosShow.StpSummary);
        S("spanning-tree root", IosShow.StpRoot);
        S("spanning-tree bridge", IosShow.StpBridge);
        S("spanning-tree interface IFACE:if [detail]", IosShow.StpIf);
        S("spanning-tree blockedports", IosShow.StpBlocked);
        S("spanning-tree inconsistentports", IosShow.StpInconsistent);
        Hs("spanning-tree", "Spanning tree topology");
        Hs("spanning-tree vlan", "VLAN Switch Spanning Trees");
        Hs("spanning-tree summary", "Summary of port states");
        Hs("spanning-tree root", "Root bridge information");
        Hs("spanning-tree interface", "Spanning Tree interface status and configuration");
        Hs("spanning-tree blockedports", "Show blocked ports");
        Hs("spanning-tree detail", "Detailed information");

        // EtherChannel・近隣
        S("etherchannel [<1-128>:n] summary", IosShow.EcSummary);
        S("etherchannel [<1-128>:n] detail", IosShow.EcDetail);
        S("etherchannel port-channel", IosShow.EcDetail);
        S("etherchannel load-balance", IosShow.EcLoadBalance);
        S("lacp [<1-128>:n] neighbor [detail]", IosShow.LacpNeighbor);
        S("lacp sys-id", IosShow.LacpSysId);
        S("lacp [<1-128>:n] internal", IosShow.LacpInternal);
        S("pagp [<1-128>:n] neighbor", IosShow.PagpNeighbor);
        Hs("etherchannel", "EtherChannel information");
        Hs("etherchannel summary", "One-line summary per channel-group");
        Hs("lacp", "LACP information");
        Hs("lacp neighbor", "Display LACP neighbor information");
        S("cdp", IosShow.Cdp);
        S("cdp neighbors [IFACE:if] [detail]", IosShow.CdpNeighbors);
        S("cdp entry {*|WORD:name}", IosShow.CdpEntry);
        S("cdp interface [IFACE:if]", IosShow.CdpInterface);
        Hs("cdp", "CDP information");
        Hs("cdp neighbors", "CDP neighbor entries");
        Hs("cdp neighbors detail", "Show detailed information");
        Hs("cdp entry", "Information for specific neighbor entry");
        S("lldp", IosShow.Lldp);
        S("lldp neighbors [IFACE:if] [detail]", IosShow.LldpNeighbors);
        S("lldp entry {*|WORD:name}", IosShow.LldpNeighbors);
        Hs("lldp", "LLDP information");
        Hs("lldp neighbors", "LLDP neighbor entries");

        // MAC・ARP
        S("mac address-table [{dynamic|static|secure}] [vlan <1-4094>:v] [interface IFACE:if] [address H.H.H:mac]", IosShow.MacTable);
        S("mac address-table [{dynamic|static}] [address H.H.H:mac] [interface IFACE:if] [vlan <1-4094>:v]", IosShow.MacTable, hidden: true);
        S("mac address-table [{dynamic|static}] [interface IFACE:if] [vlan <1-4094>:v]", IosShow.MacTable, hidden: true);
        S("mac address-table count [vlan <1-4094>:v]", IosShow.MacCount);
        S("mac address-table aging-time [vlan <1-4094>:v]", IosShow.MacAging);
        Hs("mac", "MAC configuration");
        Hs("mac address-table", "MAC forwarding table");
        Hs("mac address-table dynamic", "dynamic entry type");
        Hs("mac address-table address", "address keyword");
        Hs("mac address-table interface", "interface keyword");
        Hs("mac address-table vlan", "VLAN keyword");
        Hs("mac address-table count", "Count of MAC addresses");
        S("ip arp [vrf WORD:vrf] [{IFACE:if|A.B.C.D:ip}]", IosShow.Arp);
        S("arp [vrf WORD:vrf]", IosShow.Arp);
        Hs("ip arp", "IP ARP table");
        Hs("arp", "ARP table");

        // ルーティング
        S("ip route [vrf WORD:vrf] [{connected|static|ospf [<1-65535>]|bgp|summary|local}:proto]", IosShow.IpRoute);
        S("ip route [vrf WORD:vrf] A.B.C.D:ip [A.B.C.D:mask] [longer-prefixes]", IosShow.IpRouteOne);
        Hs("ip route", "IP routing table");
        Hs("ip route connected", "Connected");
        Hs("ip route static", "Static routes");
        Hs("ip route ospf", "Open Shortest Path First (OSPF)");
        Hs("ip route bgp", "Border Gateway Protocol (BGP)");
        Hs("ip route summary", "Summary of all routes");
        Hs("ip route A.B.C.D", "Network to display information about or hostname");
        Hs("ip route vrf", "Display routes from a VPN Routing/Forwarding instance");
        S("ip cef [A.B.C.D:ip] [detail]", IosShow.Cef);
        S("ip protocols [summary]", IosShow.IpProtocols);
        Hs("ip protocols", "IP routing protocol process parameters and statistics");
        Hs("ip cef", "Cisco Express Forwarding");
        S("ip ospf [<1-65535>:pid]", IosShow.Ospf);
        S("ip ospf neighbor [detail] [IFACE:if]", IosShow.OspfNeighbor);
        S("ip ospf neighbor [IFACE:if] [detail]", IosShow.OspfNeighbor, hidden: true);
        S("ip ospf interface [brief]", IosShow.OspfInterface);
        S("ip ospf interface IFACE:if", IosShow.OspfInterface);
        S("ip ospf database [{router|network|summary|asbr-summary|external|nssa-external}:type]", IosShow.OspfDatabase);
        S("ip ospf database {router|network|summary|asbr-summary|external|nssa-external}:type A.B.C.D:lsid", IosShow.OspfDatabase);
        S("ip ospf border-routers", IosShow.OspfBorder);
        S("ip ospf rib", IosShow.OspfRib, hidden: true);
        Hs("ip ospf", "OSPF information");
        Hs("ip ospf neighbor", "Neighbor list");
        Hs("ip ospf interface", "Interface information");
        Hs("ip ospf interface brief", "Brief summary of OSPF interfaces");
        Hs("ip ospf database", "Database summary");
        Hs("ip ospf database router", "Router link states");
        Hs("ip ospf database network", "Network link states");
        Hs("ip ospf database summary", "Network summary link states");
        Hs("ip ospf database external", "External link states");
        Hs("ip ospf border-routers", "Border and Boundary Router Information");
        S("ip bgp", IosShow.Bgp);
        S("ip bgp summary", IosShow.BgpSummary);
        S("ip bgp all summary", IosShow.BgpSummary, hidden: true);
        S("bgp [ipv4 unicast] summary", IosShow.BgpSummary);
        S("bgp [ipv4 unicast]", IosShow.Bgp);
        S("ip bgp A.B.C.D:ip [A.B.C.D:mask]", IosShow.BgpPrefix);
        S("ip bgp A.B.C.D/nn:pfx", IosShow.BgpPrefix);
        S("ip bgp neighbors [A.B.C.D:n]", IosShow.BgpNeighbors);
        S("ip bgp neighbors A.B.C.D:n {advertised-routes|received-routes|routes}:what", IosShow.BgpNeighborRoutes);
        Hs("ip bgp", "BGP information");
        Hs("ip bgp summary", "Summary of BGP neighbor status");
        Hs("ip bgp neighbors", "Detailed information on TCP and BGP neighbor connections");
        Hs("ip bgp neighbors A.B.C.D advertised-routes", "Display the routes advertised to a BGP neighbor");
        Hs("ip bgp neighbors A.B.C.D received-routes", "Display the received routes from neighbor");
        Hs("ip bgp neighbors A.B.C.D routes", "Display routes learned from neighbor");
        S("standby [brief]", IosShow.Standby);
        S("standby IFACE:if [<0-4095>:g] [brief]", IosShow.Standby);
        S("vrrp [brief]", IosShow.Vrrp);
        Hs("standby", "HSRP information");
        Hs("standby brief", "Brief output");
        S("track [<1-1000>:id] [brief]", IosShow.Track);
        Hs("track", "Tracking information");
        S("ip sla summary", IosShow.SlaSummary);
        S("ip sla statistics [<1-2147483647>:id]", IosShow.SlaStats);
        S("ip sla configuration [<1-2147483647>:id]", IosShow.SlaConfig);
        Hs("ip sla", "IP Service Level Agreement");

        // セキュリティ・サービス
        S("access-lists [{<1-2699>:acl|WORD:acl}]", IosShow.AccessLists);
        S("ip access-lists [{<1-2699>:acl|WORD:acl}]", IosShow.AccessLists);
        Hs("access-lists", "List access lists");
        Hs("ip access-lists", "List IP access lists");
        S("ip prefix-list [WORD:name] [detail]", IosShow.PrefixList);
        S("ip prefix-list detail [WORD:name]", IosShow.PrefixList);
        S("route-map [WORD:name]", IosShow.RouteMap);
        Hs("ip prefix-list", "List IP prefix lists");
        Hs("route-map", "route-map information");
        S("ip nat translations [{icmp|tcp|udp}] [verbose]", IosShow.NatTranslations);
        S("ip nat statistics", IosShow.NatStatistics);
        Hs("ip nat", "IP NAT information");
        Hs("ip nat translations", "Translation entries");
        Hs("ip nat statistics", "Translation statistics");
        S("ip dhcp binding [A.B.C.D:ip]", IosShow.DhcpBinding);
        S("ip dhcp pool [WORD:name]", IosShow.DhcpPool);
        S("ip dhcp conflict", IosShow.DhcpConflict);
        S("ip dhcp server statistics", IosShow.DhcpStats);
        S("ip dhcp snooping", IosShow.DhcpSnooping);
        S("ip dhcp snooping binding", IosShow.DhcpSnoopingBinding);
        S("ip dhcp snooping statistics", IosShow.DhcpSnoopingStats);
        Hs("ip dhcp", "Show items in the DHCP database");
        Hs("ip dhcp binding", "DHCP address bindings");
        Hs("ip dhcp pool", "DHCP pools information");
        Hs("ip dhcp snooping", "DHCP snooping");
        S("port-security [interface IFACE:if] [address]", IosShow.PortSecurity);
        S("port-security address", IosShow.PortSecurityAddr);
        Hs("port-security", "Show secure port information");
        S("errdisable recovery", IosShow.ErrRecovery);
        S("errdisable detect", IosShow.ErrDetect);
        Hs("errdisable", "Error disable");
        Hs("errdisable recovery", "Error disable recovery");
        S("ip ssh", IosShow.IpSsh);
        S("ssh", IosShow.Ssh);
        S("crypto key mypubkey rsa", IosShow.RsaKey, privOnly: true);
        Hs("ip ssh", "Information on SSH");
        Hs("ssh", "Status of SSH server connections");
        S("aaa servers", IosShow.AaaServers, privOnly: true);
        S("tacacs", IosShow.Tacacs, privOnly: true);

        // 管理・システム
        S("logging", IosShow.Logging, privOnly: true);
        Hs("logging", "Show the contents of logging buffers");
        S("clock [detail]", IosShow.Clock);
        Hs("clock", "Display the system clock");
        S("ntp status", IosShow.NtpStatus);
        S("ntp associations [detail]", IosShow.NtpAssoc);
        Hs("ntp", "Network time protocol");
        S("users [all]", IosShow.Users);
        S("line [<0-1869>]", IosShow.Line);
        S("sessions", IosShow.Sessions);
        S("privilege", IosShow.Privilege);
        S("terminal", IosShow.TerminalInfo);
        S("history", IosShow.History);
        S("debugging", IosShow.Debugging, privOnly: true);
        Hs("users", "Display information about terminal lines");
        Hs("privilege", "Show current privilege level");
        Hs("history", "Display the session command history");
        S("inventory", IosShow.Inventory);
        S("switch [detail]", IosShow.Switch);
        S("environment [all]", IosShow.Environment);
        S("processes cpu [sorted] [history]", IosShow.Cpu);
        S("memory statistics", IosShow.Memory);
        S("license summary", IosShow.License);
        S("boot", IosShow.Boot);
        S("redundancy", IosShow.Redundancy);
        S("power inline [IFACE:if]", IosShow.PowerInline);
        S("vrf [detail] [WORD]", IosShow.Vrf);
        S("ip vrf", IosShow.Vrf);
        S("policy-map [interface IFACE:if] [WORD]", IosShow.PolicyMap);
        S("class-map [WORD]", IosShow.ClassMap);
        S("hosts", IosShow.Hosts);
        S("flash:", c => IosExec.Dir(c), hidden: true);
        S("platform", IosShow.Platform, hidden: true);
        S("snmp [community]", IosShow.Snmp, privOnly: true);
        Hs("inventory", "Show the physical inventory");
        Hs("environment", "Environmental monitoring");
        Hs("processes", "Active process statistics");
        Hs("license", "Show license information");
        Hs("vrf", "VPN Routing/Forwarding instance information");
        Hs("policy-map", "Show QoS Policy Map");
    }
}
