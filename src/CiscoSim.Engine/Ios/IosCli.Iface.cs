using System.Globalization;

namespace CiscoSim.Engine;

public static partial class IosCli
{
    static void BuildIface()
    {
        var modes = IfModes;
        void Cf(string pattern, Action<CmdCtx> run, string noPattern = null) => ManyCfg(modes, pattern, run, noPattern);
        void Hh(string path, string help) => HMany(modes, path, help);

        Cf("description LINE:d", c => ForIfs(c, i => i.Cfg.Description = c.No ? null : c.A.Str("d")), noPattern: "description");
        Hh("description", "Interface specific description");
        Hh("description LINE", "Up to 200 characters describing this interface");

        Cf("shutdown", c => ForIfsAndMembers(c, i =>
        {
            if (c.Default) { i.Cfg.Shutdown = null; return; }
            i.Cfg.Shutdown = !c.No;
            if (c.No && i.ErrDisabled != null) i.ErrDisabled = null;   // shutdown → no shutdown で err-disable から戻る
        }));
        Hh("shutdown", "Shutdown the selected interface");

        // ---------- switchport ----------
        Cf("switchport", c => ForIfsAndMembers(c, i =>
        {
            if (!i.Dev.P.IsSwitch || i.IsSub || i.Kind is not (IfKind.Physical or IfKind.PortChannel)) { c.Wl("% Invalid input detected"); return; }
            if (!c.No && i.IsSwitchport) return;
            i.Cfg.Switchport = !c.No;
            if (c.No)
            {
                // L3 ポートにする: L2 の設定は消える
                var keep = i.Cfg;
                var n = new IfCfg { Switchport = false, Description = keep.Description, Shutdown = keep.Shutdown, ChannelGroup = keep.ChannelGroup, ChannelMode = keep.ChannelMode, Speed = keep.Speed, Duplex = keep.Duplex, CdpEnable = keep.CdpEnable };
                i.Cfg = n;
            }
            else { i.Cfg.IpAddr = null; i.Cfg.IpMask = null; i.Cfg.Secondaries.Clear(); i.Cfg.Hsrp.Clear(); }
        }));
        Hh("switchport", "Set switching mode characteristics");

        Cf("switchport mode {access|trunk|dynamic {auto|desirable}|private-vlan {host|promiscuous}}", c => ForIfsAndMembers(c, i =>
        {
            if (!L2Check(c, i)) return;
            if (c.No) { i.Cfg.Mode = SwMode.DynamicAuto; i.Cfg.ModeSet = false; return; }
            i.Cfg.Mode = c.A.Has("access") ? SwMode.Access : c.A.Has("trunk") ? SwMode.Trunk : c.A.Has("desirable") ? SwMode.DynamicDesirable : c.A.Has("private-vlan") ? SwMode.PrivateVlan : SwMode.DynamicAuto;
            i.Cfg.ModeSet = true;
            if (i.Cfg.Mode is SwMode.Access && i.Cfg.Nonegotiate) { }
        }), noPattern: "switchport mode");
        Hh("switchport mode", "Set trunking mode of the interface");
        Hh("switchport mode access", "Set trunking mode to ACCESS unconditionally");
        Hh("switchport mode dynamic", "Set trunking mode to dynamically negotiate access or trunk mode");
        Hh("switchport mode dynamic auto", "Set trunking mode dynamic negotiation parameter to AUTO");
        Hh("switchport mode dynamic desirable", "Set trunking mode dynamic negotiation parameter to DESIRABLE");
        Hh("switchport mode trunk", "Set trunking mode to TRUNK unconditionally");
        Hh("switchport mode private-vlan", "Set private-vlan mode");

        Cf("switchport access vlan <1-4094>:v", c => ForIfsAndMembers(c, i =>
        {
            if (!L2Check(c, i)) return;
            if (c.No) { i.Cfg.AccessVlan = 1; return; }
            var v = c.A.Int("v");
            if (!i.Dev.Cfg.Vlans.ContainsKey(v) && i == c.S.Ifs[0])
            {
                if (i.Dev.Cfg.VtpMode == "client") { c.Wl($"% Access VLAN does not exist. Creating vlan {v} is not allowed in VTP CLIENT mode"); }
                else
                {
                    c.Wl($"% Access VLAN does not exist. Creating vlan {v}");
                    i.Dev.Cfg.Vlans[v] = new VlanCfg { Id = v };
                    c.Net.BumpVtp(i.Dev);
                }
            }
            i.Cfg.AccessVlan = v;
        }), noPattern: "switchport access vlan");
        Hh("switchport access", "Set access mode characteristics of the interface");
        Hh("switchport access vlan", "Set VLAN when interface is in access mode");
        Hh("switchport access vlan <1-4094>", "VLAN ID of the VLAN when this port is in access mode");

        Cf("switchport voice vlan {<1-4094>:v|dot1p|none|untagged}", c => ForIfsAndMembers(c, i =>
        {
            if (!L2Check(c, i)) return;
            if (c.No || c.A.Has("none")) { i.Cfg.VoiceVlan = null; return; }
            var v = c.A.IntOpt("v");
            if (v != null && !i.Dev.Cfg.Vlans.ContainsKey(v.Value) && i == c.S.Ifs[0])
            {
                c.Wl($"% Voice VLAN does not exist. Creating vlan {v}");
                i.Dev.Cfg.Vlans[v.Value] = new VlanCfg { Id = v.Value };
            }
            i.Cfg.VoiceVlan = v ?? 0;
        }), noPattern: "switchport voice vlan");
        Hh("switchport voice", "Voice appliance attributes");
        Hh("switchport voice vlan", "Vlan for voice traffic");
        Hh("switchport voice vlan <1-4094>", "Vlan for voice traffic");

        Cf("switchport trunk native vlan <1-4094>:v", c => ForIfsAndMembers(c, i =>
        {
            if (!L2Check(c, i)) return;
            i.Cfg.NativeVlan = c.No ? 1 : c.A.Int("v");
        }), noPattern: "switchport trunk native vlan");
        Cf("switchport trunk allowed vlan {VLANS:v|all|none|add VLANS:add|remove VLANS:rem|except VLANS:exc}", c => ForIfsAndMembers(c, i =>
        {
            if (!L2Check(c, i)) return;
            if (c.No || c.A.Has("all")) { i.Cfg.Allowed = VlanSet.All(); return; }
            if (c.A.Has("none")) { i.Cfg.Allowed = VlanSet.None(); return; }
            if (c.A.Vlans("add") is VlanSet a) { i.Cfg.Allowed.AddAll(a); return; }
            if (c.A.Vlans("rem") is VlanSet r) { i.Cfg.Allowed.RemoveAll(r); return; }
            if (c.A.Vlans("exc") is VlanSet e) { var s = VlanSet.All(); s.RemoveAll(e); i.Cfg.Allowed = s; return; }
            i.Cfg.Allowed = c.A.Vlans("v").Clone();
        }), noPattern: "switchport trunk allowed vlan");
        Hh("switchport trunk", "Set trunking characteristics of the interface");
        Hh("switchport trunk allowed", "Set allowed VLAN characteristics when interface is in trunking mode");
        Hh("switchport trunk allowed vlan", "Set allowed VLANs when interface is in trunking mode");
        Hh("switchport trunk allowed vlan VLANS", "VLAN IDs of the allowed VLANs when this port is in trunking mode");
        Hh("switchport trunk allowed vlan add", "add VLANs to the current list");
        Hh("switchport trunk allowed vlan all", "all VLANs");
        Hh("switchport trunk allowed vlan except", "all VLANs except the following");
        Hh("switchport trunk allowed vlan none", "no VLANs");
        Hh("switchport trunk allowed vlan remove", "remove VLANs from the current list");
        Hh("switchport trunk native", "Set trunking native characteristics when interface is in trunking mode");
        Hh("switchport trunk native vlan", "Set native VLAN when interface is in trunking mode");
        Hh("switchport trunk native vlan <1-4094>", "VLAN ID of the native VLAN when this port is in trunking mode");

        Cf("switchport nonegotiate", c => ForIfsAndMembers(c, i =>
        {
            if (!L2Check(c, i)) return;
            if (!c.No && i.Cfg.Mode is SwMode.DynamicAuto or SwMode.DynamicDesirable)
            {
                c.Wl("Command rejected: Conflict between 'nonegotiate' and 'dynamic' status.");
                return;
            }
            i.Cfg.Nonegotiate = !c.No;
        }));
        Hh("switchport nonegotiate", "Device will not engage in negotiation protocol on this interface");

        Cf("switchport port-security", c => ForIfs(c, i =>
        {
            if (!L2Check(c, i)) return;
            if (!c.No && i.Cfg.Mode is SwMode.DynamicAuto or SwMode.DynamicDesirable)
            {
                c.Wl("Command rejected: " + i.Name + " is a dynamic port.");
                return;
            }
            i.Cfg.PortSecurity = !c.No;
        }));
        Cf("switchport port-security maximum <1-4097>:n [vlan [access|voice]]", c => ForIfs(c, i => { i.Cfg.PsMax = c.No ? 1 : c.A.Int("n"); i.Cfg.PsMaxSet = !c.No; }), noPattern: "switchport port-security maximum");
        Cf("switchport port-security violation {protect|restrict|shutdown}", c => ForIfs(c, i => i.Cfg.PsViolation = c.No ? "shutdown" : c.A.Keywords.Last()), noPattern: "switchport port-security violation");
        Cf("switchport port-security mac-address sticky", c => ForIfs(c, i =>
        {
            i.Cfg.PsSticky = !c.No;
            if (!c.No)
            {
                // すでに学習済みの MAC はスティッキーに変わる
                foreach (var m in i.PsLearned) if (!i.Cfg.PsMacs.Any(x => x.Mac == m)) i.Cfg.PsMacs.Add((m, i.Cfg.AccessVlan, true));
                i.PsLearned.Clear();
            }
            else i.Cfg.PsMacs.RemoveAll(x => x.Sticky);
        }));
        Cf("switchport port-security mac-address sticky H.H.H:mac [vlan <1-4094>:vl]", c => ForIfs(c, i =>
        {
            var m = c.A.Mac("mac");
            i.Cfg.PsMacs.RemoveAll(x => x.Mac == m);
            if (!c.No) i.Cfg.PsMacs.Add((m, c.A.IntOpt("vl") ?? i.Cfg.AccessVlan, true));
        }), noPattern: "switchport port-security mac-address sticky H.H.H:mac");
        Cf("switchport port-security mac-address H.H.H:mac [vlan <1-4094>:vl]", c => ForIfs(c, i =>
        {
            var m = c.A.Mac("mac");
            i.Cfg.PsMacs.RemoveAll(x => x.Mac == m);
            if (!c.No) i.Cfg.PsMacs.Add((m, c.A.IntOpt("vl") ?? i.Cfg.AccessVlan, false));
        }), noPattern: "switchport port-security mac-address H.H.H:mac");
        Cf("switchport port-security aging {time <1-1440>:t|type {absolute|inactivity}}", c => ForIfs(c, i =>
        {
            if (c.A.HasArg("t")) i.Cfg.PsAgingTime = c.No ? null : c.A.Int("t");
            else i.Cfg.PsAgingType = c.No ? null : c.A.Keywords.Last();
        }), noPattern: "switchport port-security aging {time|type}");
        Hh("switchport port-security", "Security related command");
        Hh("switchport port-security maximum", "Max secure addresses");
        Hh("switchport port-security maximum <1-4097>", "Maximum addresses");
        Hh("switchport port-security violation", "Security violation mode");
        Hh("switchport port-security violation protect", "Security violation protect mode");
        Hh("switchport port-security violation restrict", "Security violation restrict mode");
        Hh("switchport port-security violation shutdown", "Security violation shutdown mode");
        Hh("switchport port-security mac-address", "Secure mac address");
        Hh("switchport port-security mac-address sticky", "Configure dynamic secure addresses as sticky");
        Hh("switchport port-security aging", "Port-security aging commands");

        // ---------- EtherChannel ----------
        Cf("channel-group <1-128>:n mode {active|passive|on|auto [non-silent]|desirable [non-silent]}", c => ChannelGroup(c), noPattern: "channel-group");
        Hh("channel-group", "Etherchannel/port bundling configuration");
        Hh("channel-group <1-128>", "Channel group number");
        Hh("channel-group <1-128> mode", "Etherchannel Mode of the interface");
        Hh("channel-group <1-128> mode active", "Enable LACP unconditionally");
        Hh("channel-group <1-128> mode auto", "Enable PAgP only if a PAgP device is detected");
        Hh("channel-group <1-128> mode desirable", "Enable PAgP unconditionally");
        Hh("channel-group <1-128> mode on", "Enable Etherchannel only");
        Hh("channel-group <1-128> mode passive", "Enable LACP only if a LACP device is detected");
        Cf("channel-protocol {lacp|pagp}", c => ForIfs(c, i => i.Cfg.ChannelProtocol = c.No ? null : c.A.Keywords.Last()), noPattern: "channel-protocol");
        Cf("lacp port-priority <1-65535>:p", c => ForIfs(c, i => i.Cfg.LacpPortPriority = c.No ? null : c.A.Int("p")), noPattern: "lacp port-priority");
        Cf("lacp rate {fast|normal}", c => ForIfs(c, i => i.Cfg.LacpRateFast = !c.No && c.A.Has("fast")), noPattern: "lacp rate");
        Hh("lacp", "LACP interface subcommands");

        // ---------- スパニングツリー(ポート) ----------
        Cf("spanning-tree portfast [{trunk|disable|edge [trunk]|network}]", c => ForIfsAndMembers(c, i =>
        {
            if (c.No) { i.Cfg.Portfast = null; return; }
            i.Cfg.Portfast = c.A.Has("disable") ? "disable" : c.A.Has("network") ? "network" : c.A.Has("trunk") ? "trunk" : "";
            if (i.Cfg.Portfast == "" && i == c.S.Ifs[0])
                c.W("%Warning: portfast should only be enabled on ports connected to a single\n host. Connecting hubs, concentrators, switches, bridges, etc... to this\n interface  when portfast is enabled, can cause temporary bridging loops.\n Use with CAUTION\n\n" +
                    (i.Cfg.Mode == SwMode.Access ? "" : $"%Portfast has been configured on {i.Name} but will only\n have effect when the interface is in a non-trunking mode.\n"));
        }), noPattern: "spanning-tree portfast");
        Cf("spanning-tree bpduguard {enable|disable}", c => ForIfsAndMembers(c, i => i.Cfg.BpduGuard = c.No ? null : c.A.Keywords.Last()), noPattern: "spanning-tree bpduguard");
        Cf("spanning-tree bpdufilter {enable|disable}", c => ForIfsAndMembers(c, i => i.Cfg.BpduFilter = c.No ? null : c.A.Keywords.Last()), noPattern: "spanning-tree bpdufilter");
        Cf("spanning-tree guard {root|loop|none}", c => ForIfsAndMembers(c, i => i.Cfg.StpGuard = c.No ? null : c.A.Keywords.Last()), noPattern: "spanning-tree guard");
        Cf("spanning-tree cost <1-200000000>:cost", c => ForIfs(c, i => i.Cfg.StpCost = c.No ? null : c.A.Int("cost")), noPattern: "spanning-tree cost");
        Cf("spanning-tree port-priority <0-240>:p", c => ForIfs(c, i =>
        {
            if (!c.No && c.A.Int("p") % 16 != 0) { c.Wl("% Port Priority in increments of 16 is required"); return; }
            i.Cfg.StpPortPriority = c.No ? null : c.A.Int("p");
        }), noPattern: "spanning-tree port-priority");
        Cf("spanning-tree vlan VLANS:v cost <1-200000000>:cost", c => ForIfs(c, i => { foreach (var v in c.A.Vlans("v").Items()) { if (c.No) i.Cfg.StpVlanCost.Remove(v); else i.Cfg.StpVlanCost[v] = c.A.Int("cost"); } }), noPattern: "spanning-tree vlan VLANS:v cost");
        Cf("spanning-tree link-type {point-to-point|shared}", c => ForIfs(c, i => i.Cfg.StpLinkType = c.No ? null : c.A.Keywords.Last()), noPattern: "spanning-tree link-type");
        Hh("spanning-tree", "Spanning Tree Subsystem");
        Hh("spanning-tree portfast", "Portfast options for the interface");
        Hh("spanning-tree portfast disable", "Disable portfast for this interface");
        Hh("spanning-tree portfast edge", "Enable portfast edge on the interface");
        Hh("spanning-tree portfast network", "Enable portfast network on the interface");
        Hh("spanning-tree portfast trunk", "Enable portfast on the interface even in trunk mode");
        Hh("spanning-tree bpduguard", "Don't accept BPDUs on this interface");
        Hh("spanning-tree bpduguard enable", "Enable BPDU guard for this interface");
        Hh("spanning-tree bpduguard disable", "Disable BPDU guard for this interface");
        Hh("spanning-tree bpdufilter", "Don't send or receive BPDUs on this interface");
        Hh("spanning-tree guard", "Change an interface's spanning tree guard mode");
        Hh("spanning-tree guard root", "Set guard mode to root guard on interface");
        Hh("spanning-tree guard loop", "Set guard mode to loop guard on interface");
        Hh("spanning-tree cost", "Change an interface's spanning tree port path cost");
        Hh("spanning-tree port-priority", "Change an interface's spanning tree port priority");
        Hh("spanning-tree link-type", "Specify a link type for spanning tree protocol use");

        // ---------- IP ----------
        Cf("ip address A.B.C.D:ip A.B.C.D:mask [secondary]", c => SetIpAddr(c), noPattern: "ip address [A.B.C.D:ip A.B.C.D:mask [secondary]]");
        Cf("ip address dhcp", c => ForIfs(c, i => { i.Cfg.IpDhcp = !c.No; if (!c.No) { i.Cfg.IpAddr = null; i.Cfg.IpMask = null; } }));
        Hh("ip", "Interface Internet Protocol config commands");
        Hh("ip address", "Set the IP address of an interface");
        Hh("ip address A.B.C.D", "IP address");
        Hh("ip address A.B.C.D A.B.C.D", "IP subnet mask");
        Hh("ip address dhcp", "IP Address negotiated via DHCP");
        Cf("ip helper-address A.B.C.D:ip", c => ForIfs(c, i =>
        {
            var ip = c.A.Ip("ip");
            if (c.No) { i.Cfg.Helpers.Remove(ip); return; }
            if (!i.Cfg.Helpers.Contains(ip)) i.Cfg.Helpers.Add(ip);
        }), noPattern: "ip helper-address A.B.C.D:ip");
        Hh("ip helper-address", "Specify a destination address for UDP broadcasts");
        Cf("ip access-group {<1-199>:acl|<1300-2699>:acl|WORD:acl} {in|out}", c => ForIfs(c, i =>
        {
            bool inb = c.A.Has("in");
            if (c.No) { if (inb) i.Cfg.AclIn = null; else i.Cfg.AclOut = null; return; }
            if (inb) i.Cfg.AclIn = c.A.Str("acl"); else i.Cfg.AclOut = c.A.Str("acl");
        }), noPattern: "ip access-group [{<1-199>:acl|<1300-2699>:acl|WORD:acl}] {in|out}");
        Hh("ip access-group", "Specify access control for packets");
        Hh("ip access-group <1-199>", "IP access list (standard or extended)");
        Hh("ip access-group WORD", "Access-list name");
        Cf("ip nat {inside|outside}", c => ForIfs(c, i => { if (c.A.Has("inside")) i.Cfg.NatInside = !c.No; else i.Cfg.NatOutside = !c.No; }));
        Hh("ip nat", "NAT interface commands");
        Hh("ip nat inside", "Inside interface for address translation");
        Hh("ip nat outside", "Outside interface for address translation");
        Cf("ip redirects", c => ForIfs(c, i => i.Cfg.IpRedirects = !c.No));
        Cf("ip unreachables", c => ForIfs(c, i => i.Cfg.IpUnreachables = !c.No));
        Cf("ip proxy-arp", c => ForIfs(c, i => i.Cfg.IpProxyArp = !c.No));
        Hh("ip unreachables", "Enable sending ICMP Unreachable messages");
        Hh("ip redirects", "Enable sending ICMP Redirect messages");
        Hh("ip proxy-arp", "Enable proxy ARP");
        Cf("ip mtu <68-9216>:m", c => ForIfs(c, i => i.Cfg.IpMtu = c.No ? null : c.A.Int("m")), noPattern: "ip mtu");
        Cf("mtu <1500-9216>:m", c => ForIfs(c, i => i.Cfg.Mtu = c.No ? null : c.A.Int("m")), noPattern: "mtu");
        Hh("ip mtu", "Set IP Maximum Transmission Unit");
        Hh("mtu", "Set the interface Maximum Transmission Unit (MTU)");
        Cf("ip dhcp snooping trust", c => ForIfsAndMembers(c, i => i.Cfg.DhcpSnoopTrust = !c.No));
        Cf("ip dhcp snooping limit rate <1-2048>:r", c => ForIfs(c, i => i.Cfg.DhcpSnoopRate = c.No ? null : c.A.Int("r")), noPattern: "ip dhcp snooping limit rate");
        Cf("ip dhcp relay information trusted", c => ForIfs(c, i => i.Cfg.DhcpRelayInfoTrusted = !c.No));
        Cf("ip arp inspection trust", c => ForIfsAndMembers(c, i => i.Cfg.ArpInspectionTrust = !c.No));
        Hh("ip dhcp", "Configure DHCP parameters for this interface");
        Hh("ip dhcp snooping", "DHCP Snooping configuration");
        Hh("ip dhcp snooping trust", "DHCP Snooping trust config");
        Cf("vrf forwarding WORD:v", c => ForIfs(c, i =>
        {
            if (!c.No && !c.Cfg.Vrfs.ContainsKey(c.A.Str("v"))) { c.Wl($"% VRF {c.A.Str("v")} not configured."); return; }
            var old = i.Cfg.Vrf;
            i.Cfg.Vrf = c.No ? null : c.A.Str("v");
            if (old != i.Cfg.Vrf && (i.Cfg.IpAddr != null))
            {
                c.Wl($"% Interface {i.Name} IPv4 disabled and address(es) removed due to {(c.No ? "disabling" : "enabling")} VRF {old ?? c.A.Str("v")}");
                i.Cfg.IpAddr = null; i.Cfg.IpMask = null; i.Cfg.Secondaries.Clear();
            }
        }), noPattern: "vrf forwarding [WORD:v]");
        Hh("vrf", "VPN Routing/Forwarding parameters on the interface");
        Hh("vrf forwarding", "Configure forwarding table");

        // ---------- OSPF(インターフェース) ----------
        Cf("ip ospf <1-65535>:pid area {<0-4294967295>:area|A.B.C.D:area}", c => ForIfs(c, i =>
        {
            if (c.No) { i.Cfg.OspfPid = null; i.Cfg.OspfArea = null; return; }
            AreaId.TryParse(c.A.Str("area"), out var a);
            i.Cfg.OspfPid = c.A.Int("pid"); i.Cfg.OspfArea = a;
            if (!c.Cfg.Ospf.ContainsKey(c.A.Int("pid"))) c.Cfg.Ospf[c.A.Int("pid")] = new OspfCfg { Pid = c.A.Int("pid") };
        }), noPattern: "ip ospf <1-65535>:pid area [{<0-4294967295>:area|A.B.C.D:area}]");
        Cf("ip ospf cost <1-65535>:v", c => ForIfs(c, i => i.Cfg.OspfCost = c.No ? null : c.A.Int("v")), noPattern: "ip ospf cost");
        Cf("ip ospf hello-interval <1-65535>:v", c => ForIfs(c, i => i.Cfg.OspfHello = c.No ? null : c.A.Int("v")), noPattern: "ip ospf hello-interval");
        Cf("ip ospf dead-interval <1-65535>:v", c => ForIfs(c, i => i.Cfg.OspfDead = c.No ? null : c.A.Int("v")), noPattern: "ip ospf dead-interval");
        Cf("ip ospf priority <0-255>:v", c => ForIfs(c, i => i.Cfg.OspfPriority = c.No ? null : c.A.Int("v")), noPattern: "ip ospf priority");
        Cf("ip ospf network {broadcast|non-broadcast|point-to-multipoint|point-to-point}", c => ForIfs(c, i => i.Cfg.OspfNetType = c.No ? null : c.A.Keywords.Last()), noPattern: "ip ospf network");
        Cf("ip ospf authentication [{message-digest|null}]", c => ForIfs(c, i => i.Cfg.OspfAuth = c.No ? null : c.A.Has("message-digest") ? "message-digest" : c.A.Has("null") ? "null" : ""), noPattern: "ip ospf authentication");
        Cf("ip ospf authentication-key [{0|7}:t] WORD:k", c => ForIfs(c, i => i.Cfg.OspfAuthKey = c.No ? null : c.A.Str("t") == "7" ? CiscoPassword.Decode7(c.A.Str("k")) : c.A.Str("k")), noPattern: "ip ospf authentication-key");
        Cf("ip ospf message-digest-key <1-255>:id md5 [{0|7}:t] WORD:k", c => ForIfs(c, i =>
        {
            if (c.No) { i.Cfg.OspfMd5Keys.Remove(c.A.Int("id")); return; }
            i.Cfg.OspfMd5Keys[c.A.Int("id")] = c.A.Str("t") == "7" ? CiscoPassword.Decode7(c.A.Str("k")) : c.A.Str("k");
        }), noPattern: "ip ospf message-digest-key <1-255>:id");
        Cf("ip ospf mtu-ignore", c => ForIfs(c, i => i.Cfg.OspfMtuIgnore = !c.No));
        Cf("ip ospf bfd", c => ForIfs(c, i => i.Cfg.OspfBfd = !c.No));
        Hh("ip ospf", "OSPF interface commands");
        Hh("ip ospf <1-65535>", "Process ID");
        Hh("ip ospf <1-65535> area", "Set the OSPF area ID");
        Hh("ip ospf <1-65535> area <0-4294967295>", "OSPF area ID as a decimal value");
        Hh("ip ospf <1-65535> area A.B.C.D", "OSPF area ID in IP address format");
        Hh("ip ospf cost", "Interface cost");
        Hh("ip ospf cost <1-65535>", "Cost");
        Hh("ip ospf hello-interval", "Time between HELLO packets");
        Hh("ip ospf hello-interval <1-65535>", "Seconds");
        Hh("ip ospf dead-interval", "Interval after which a neighbor is declared dead");
        Hh("ip ospf dead-interval <1-65535>", "Seconds");
        Hh("ip ospf priority", "Router priority");
        Hh("ip ospf network", "Network type");
        Hh("ip ospf network point-to-point", "Specify OSPF point-to-point network");
        Hh("ip ospf network broadcast", "Specify OSPF broadcast multi-access network");
        Hh("ip ospf authentication", "Enable authentication");
        Hh("ip ospf authentication message-digest", "Use message-digest authentication");
        Hh("ip ospf message-digest-key", "Message digest authentication password (key)");
        Hh("ip ospf mtu-ignore", "Ignores the MTU in DBD packets");

        // ---------- 物理層 ----------
        Cf("bandwidth <1-100000000>:bw", c => ForIfs(c, i => i.Cfg.BandwidthKbps = c.No ? null : c.A.Long("bw")), noPattern: "bandwidth");
        Cf("delay <1-16777215>:d", c => ForIfs(c, i => i.Cfg.DelayTensUs = c.No ? null : c.A.Int("d")), noPattern: "delay");
        Cf("speed {10|100|1000|2500|5000|10000|25000|auto}:s", c => ForIfs(c, i =>
        {
            var s = c.No ? null : c.A.Str("s");
            if (s != null && s != "auto" && int.Parse(s) > (i.Spec?.SpeedMbps ?? 1000)) { c.Wl($"% Speed {s} is not supported on {i.Name}"); return; }
            i.Cfg.Speed = s;
        }), noPattern: "speed");
        Cf("duplex {auto|full|half}:d", c => ForIfs(c, i => i.Cfg.Duplex = c.No ? null : c.A.Str("d")), noPattern: "duplex");
        Cf("negotiation auto", c => ForIfs(c, i => i.Cfg.Negotiation = c.No ? false : null));
        Cf("load-interval <30-600>:t", c => ForIfs(c, i => i.Cfg.LoadInterval = c.No ? null : c.A.Int("t")), noPattern: "load-interval");
        Cf("cdp enable", c => ForIfs(c, i => i.Cfg.CdpEnable = !c.No));
        Cf("lldp {transmit|receive}", c => ForIfs(c, i => { if (c.A.Has("transmit")) i.Cfg.LldpTx = !c.No; else i.Cfg.LldpRx = !c.No; }));
        Cf("power inline {auto|never}", c => ForIfs(c, i => i.Cfg.PowerInlineNever = c.No ? null : c.A.Has("never") ? true : null), noPattern: "power inline");
        Cf("udld port [aggressive]", c => ForIfs(c, i => i.Cfg.UdldAggressive = !c.No));
        Cf("storm-control {broadcast|multicast} level WORD:lvl", c => ForIfs(c, i => { if (c.A.Has("broadcast")) i.Cfg.StormBcastLevel = c.No ? null : c.A.Str("lvl"); else i.Cfg.StormMcastLevel = c.No ? null : c.A.Str("lvl"); }), noPattern: "storm-control {broadcast|multicast} level");
        Cf("storm-control action {shutdown|trap}", c => ForIfs(c, i => i.Cfg.StormAction = c.No ? null : c.A.Keywords.Last()), noPattern: "storm-control action");
        Cf("service-policy {input|output} WORD:pm", c => ForIfs(c, i =>
        {
            bool inb = c.A.Has("input");
            if (!c.No && !c.Cfg.PolicyMaps.ContainsKey(c.A.Str("pm"))) { c.Wl($"policy map {c.A.Str("pm")} not configured"); return; }
            if (inb) i.Cfg.SvcPolicyIn = c.No ? null : c.A.Str("pm"); else i.Cfg.SvcPolicyOut = c.No ? null : c.A.Str("pm");
        }), noPattern: "service-policy {input|output} [WORD:pm]");
        Hh("bandwidth", "Set bandwidth informational parameter");
        Hh("bandwidth <1-100000000>", "Bandwidth in kilobits");
        Hh("delay", "Specify interface throughput delay");
        Hh("speed", "Configure speed operation.");
        Hh("duplex", "Configure duplex operation.");
        Hh("cdp", "CDP interface subcommands");
        Hh("cdp enable", "Enable CDP on interface");
        Hh("lldp", "LLDP interface subcommands");
        Hh("negotiation", "Select Autonegotiation mode");
        Hh("load-interval", "Specify interval for load calculation for an interface");
        Hh("service-policy", "Configure CPL Service Policy");
        Hh("power", "Power configuration");
        Hh("storm-control", "storm configuration");

        // ---------- HSRP ----------
        Cf("standby version {1|2}:v", c => ForIfs(c, i =>
        {
            var v = c.No ? 1 : int.Parse(c.A.Str("v"));
            if (v == 1 && i.Cfg.Hsrp.Keys.Any(k => k > 255)) { c.Wl("% Group number must be 0-255 for version 1"); return; }
            i.Cfg.HsrpVersion = v;
        }), noPattern: "standby version");
        Cf("standby [<0-4095>:g] ip [A.B.C.D:vip [secondary]]", c => ForIfs(c, i => Hsrp(c, i, (g, i2) =>
        {
            var vip = c.A.IpOpt("vip");
            if (c.No)
            {
                if (vip != null && c.A.Has("secondary")) { g.SecondaryVips.Remove(vip.Value); return; }
                i2.Cfg.Hsrp.Remove(g.Group);
                return;
            }
            if (vip != null && !i2.OnSubnet(vip.Value)) { c.Wl($"% Address {vip} in group {g.Group} is not on interface subnet"); }
            if (vip != null && c.A.Has("secondary")) { if (!g.SecondaryVips.Contains(vip.Value)) g.SecondaryVips.Add(vip.Value); return; }
            g.Vip = vip; g.VipLearn = vip == null;
        })), noPattern: "standby [<0-4095>:g] ip [A.B.C.D:vip [secondary]]");
        Cf("standby [<0-4095>:g] priority <0-255>:p", c => ForIfs(c, i => Hsrp(c, i, (g, _) => g.Priority = c.No ? 100 : c.A.Int("p"))), noPattern: "standby [<0-4095>:g] priority");
        Cf("standby [<0-4095>:g] preempt [delay {minimum <0-3600>:min|reload <0-3600>|sync <0-3600>}]", c => ForIfs(c, i => Hsrp(c, i, (g, _) => { g.Preempt = !c.No; g.PreemptDelayMin = c.No ? null : c.A.IntOpt("min"); })), noPattern: "standby [<0-4095>:g] preempt");
        Cf("standby [<0-4095>:g] timers [msec] <1-999>:hello [msec] <1-3000>:hold", c => ForIfs(c, i => Hsrp(c, i, (g, _) =>
        {
            if (c.No) { g.Hello = 3; g.Hold = 10; g.TimersSet = false; return; }
            g.Hello = c.A.Int("hello"); g.Hold = c.A.Int("hold"); g.TimersSet = true;
            if (g.Hold <= g.Hello) c.Wl("% Hold time must be greater than hello time");
        })), noPattern: "standby [<0-4095>:g] timers");
        Cf("standby [<0-4095>:g] track <1-1000>:obj [decrement <1-255>:dec] [shutdown]", c => ForIfs(c, i => Hsrp(c, i, (g, _) =>
        {
            var obj = c.A.Int("obj");
            g.Tracks.RemoveAll(t => t.Obj == obj);
            if (!c.No) g.Tracks.Add((obj, c.A.IntOpt("dec") ?? 10));
        })), noPattern: "standby [<0-4095>:g] track <1-1000>:obj");
        Cf("standby [<0-4095>:g] authentication md5 key-string [{0|7}:t] WORD:k", c => ForIfs(c, i => Hsrp(c, i, (g, _) => g.AuthMd5 = c.No ? null : c.A.Str("t") == "7" ? CiscoPassword.Decode7(c.A.Str("k")) : c.A.Str("k"))), noPattern: "standby [<0-4095>:g] authentication");
        Cf("standby [<0-4095>:g] authentication [text] WORD:k", c => ForIfs(c, i => Hsrp(c, i, (g, _) => g.AuthText = c.No ? null : c.A.Str("k"))), noPattern: "standby [<0-4095>:g] authentication");
        Cf("standby [<0-4095>:g] name WORD:n", c => ForIfs(c, i => Hsrp(c, i, (g, _) => g.Name = c.No ? null : c.A.Str("n"))), noPattern: "standby [<0-4095>:g] name");
        Hh("standby", "HSRP interface configuration commands");
        Hh("standby <0-4095>", "group number");
        Hh("standby version", "HSRP version");
        Hh("standby version 1", "Version 1");
        Hh("standby version 2", "Version 2");
        Hh("standby ip", "Enable HSRP IPv4 and set the virtual IP address");
        Hh("standby <0-4095> ip", "Enable HSRP IPv4 and set the virtual IP address");
        Hh("standby <0-4095> ip A.B.C.D", "Virtual IP address");
        Hh("standby <0-4095> priority", "Priority level");
        Hh("standby <0-4095> priority <0-255>", "Priority value");
        Hh("standby <0-4095> preempt", "Overthrow lower priority Active routers");
        Hh("standby <0-4095> timers", "Hello and hold timers");
        Hh("standby <0-4095> track", "Priority tracking");
        Hh("standby <0-4095> authentication", "Authentication");
        Hh("standby <0-4095> name", "Redundancy name string");

        Cf("vrrp <1-255>:g ip A.B.C.D:vip", c => ForIfs(c, i =>
        {
            var gid = c.A.Int("g");
            if (c.No) { i.Cfg.Vrrp.Remove(gid); return; }
            if (!i.Cfg.Vrrp.TryGetValue(gid, out var g)) i.Cfg.Vrrp[gid] = g = new VrrpGroupCfg { Group = gid };
            g.Vip = c.A.Ip("vip");
        }), noPattern: "vrrp <1-255>:g [ip [A.B.C.D:vip]]");
        Cf("vrrp <1-255>:g priority <1-254>:p", c => ForIfs(c, i => { if (i.Cfg.Vrrp.TryGetValue(c.A.Int("g"), out var g)) g.Priority = c.No ? 100 : c.A.Int("p"); }), noPattern: "vrrp <1-255>:g priority");
        Cf("vrrp <1-255>:g preempt", c => ForIfs(c, i => { if (i.Cfg.Vrrp.TryGetValue(c.A.Int("g"), out var g)) g.Preempt = !c.No; }));

        // ---------- サブインターフェース・トンネル ----------
        Cf("encapsulation dot1Q <1-4094>:v [native]", c => ForIfs(c, i =>
        {
            if (!i.IsSub) { c.Wl("% Configuring IEEE 802.1Q encapsulation on the main interface is not permitted"); return; }
            if (c.No) { i.Cfg.Dot1qVlan = null; i.Cfg.Dot1qNative = false; return; }
            var v = c.A.Int("v");
            var clash = i.Dev.Live.FirstOrDefault(x => x != i && x.IsSub && x.Parent == i.Parent && x.Cfg.Dot1qVlan == v);
            if (clash != null) { c.Wl($"Configuration of multiple subinterfaces of the same main\ninterface with the same VID ({v}) is not permitted.\nThis VID is already configured on {clash.Name}."); return; }
            i.Cfg.Dot1qVlan = v; i.Cfg.Dot1qNative = c.A.Has("native");
        }), noPattern: "encapsulation dot1Q");
        Hh("encapsulation", "Set encapsulation type for an interface");
        Hh("encapsulation dot1Q", "IEEE 802.1Q Virtual LAN");
        Cf("tunnel source IFACE:if", c => ForIfs(c, i => i.Cfg.TunnelSource = c.No ? null : c.A.If("if").Canonical), noPattern: "tunnel source");
        Cf("tunnel destination A.B.C.D:d", c => ForIfs(c, i => i.Cfg.TunnelDest = c.No ? null : c.A.Ip("d")), noPattern: "tunnel destination");
        Cf("tunnel mode gre ip", c => ForIfs(c, i => i.Cfg.TunnelMode = c.No ? null : "gre ip"), noPattern: "tunnel mode");
        Cf("keepalive [<0-32767>]", c => ForIfs(c, i => i.Cfg.KeepaliveOff = c.No ? true : null));
    }

    static bool L2Check(CmdCtx c, Iface i)
    {
        if (!i.Dev.P.IsSwitch || i.IsSub) { if (i == c.S.Ifs[0]) c.Wl("% Invalid input detected"); return false; }
        if (!i.IsSwitchport)
        {
            if (i == c.S.Ifs[0]) c.Wl($"Command rejected: {i.Name} is not a switching port.");
            return false;
        }
        return true;
    }

    static void SetIpAddr(CmdCtx c)
    {
        foreach (var i in c.S.Ifs)
        {
            if (i.IsSwitchport) { c.Wl("% IP addresses may not be configured on L2 links."); continue; }
            if (c.No)
            {
                var ipn = c.A.IpOpt("ip");
                if (ipn != null && c.A.Has("secondary")) { i.Cfg.Secondaries.RemoveAll(s => s.Addr == ipn.Value); continue; }
                if (ipn != null && i.Cfg.IpAddr != ipn) { c.Wl("Invalid address"); continue; }
                i.Cfg.IpAddr = null; i.Cfg.IpMask = null; i.Cfg.Secondaries.Clear(); i.Cfg.IpDhcp = false;
                continue;
            }
            var ip = c.A.Ip("ip"); var mask = c.A.Ip("mask");
            int len = mask.MaskLen();
            if (len < 0 || (len < 31 && ((ip.V & ~mask.V) == 0 || (ip.V | mask.V) == 0xFFFFFFFF)) && len != 32)
            {
                if (len < 0) c.Wl($"Bad mask 0x{mask.V:X} for address {ip}");
                else c.Wl($"Bad mask /{len} for address {ip}");
                continue;
            }
            var ov = OverlapCheck(i, ip, mask);
            if (ov != null && !(i.Cfg.IpAddr == ip)) { c.Wl(ov); continue; }
            if (c.A.Has("secondary"))
            {
                if (i.Cfg.IpAddr == null) { c.Wl("% Must configure a primary address first"); continue; }
                i.Cfg.Secondaries.RemoveAll(s => s.Addr == ip);
                i.Cfg.Secondaries.Add((ip, mask));
            }
            else { i.Cfg.IpAddr = ip; i.Cfg.IpMask = mask; i.Cfg.IpDhcp = false; }
        }
    }

    static void ChannelGroup(CmdCtx c)
    {
        foreach (var i in c.S.Ifs)
        {
            if (i.Kind != IfKind.Physical) { c.Wl("% Invalid input detected"); continue; }
            if (c.No)
            {
                i.Cfg.ChannelGroup = null; i.Cfg.ChannelMode = ChMode.None;
                continue;
            }
            int n = c.A.Int("n");
            var mode = c.A.Has("active") ? ChMode.Active : c.A.Has("passive") ? ChMode.Passive : c.A.Has("on") ? ChMode.On : c.A.Has("desirable") ? ChMode.Desirable : ChMode.Auto;
            // 同じ Port-channel の他のメンバーとプロトコルが食い違うと拒否される
            var other = i.Dev.Live.FirstOrDefault(x => x != i && x.Cfg.ChannelGroup == n);
            if (other != null)
            {
                bool lacp(ChMode m) => m is ChMode.Active or ChMode.Passive;
                bool pagp(ChMode m) => m is ChMode.Desirable or ChMode.Auto;
                if (lacp(other.Cfg.ChannelMode) && !lacp(mode) || pagp(other.Cfg.ChannelMode) && !pagp(mode) || other.Cfg.ChannelMode == ChMode.On && mode != ChMode.On)
                {
                    c.Wl($"Command rejected (Port-channel{n}, {i.Name}): Invalid etherchnl mode");
                    continue;
                }
            }
            var po = i.Dev.Find("Port-channel" + n) ?? i.Dev.Find("port-channel" + n);
            if (po == null)
            {
                po = i.Dev.GetOrCreate(i.Dev.P.Types.First(t => t.Kind == IfKind.PortChannel), n.ToString());
                // Port-channel はメンバーの L2/L3 設定を引き継いで作られる
                po.Cfg.Switchport = i.IsSwitchport ? null : false;
                if (i.IsSwitchport)
                {
                    po.Cfg.Mode = i.Cfg.Mode; po.Cfg.ModeSet = i.Cfg.ModeSet; po.Cfg.AccessVlan = i.Cfg.AccessVlan; po.Cfg.NativeVlan = i.Cfg.NativeVlan;
                    po.Cfg.Allowed = i.Cfg.Allowed.Clone(); po.Cfg.Nonegotiate = i.Cfg.Nonegotiate;
                }
                if (i == c.S.Ifs[0]) c.Wl($"Creating a port-channel interface Port-channel {n}");
            }
            i.Cfg.ChannelGroup = n;
            i.Cfg.ChannelMode = mode;
        }
    }

    static void Hsrp(CmdCtx c, Iface i, Action<HsrpGroupCfg, Iface> act)
    {
        if (i.IsSwitchport) { c.Wl("% HSRP: Interface is not a routed interface"); return; }
        int gid = c.A.IntOpt("g") ?? 0;
        if (i.Cfg.HsrpVersion == 1 && gid > 255) { c.Wl("% Group number must be 0-255 for version 1"); return; }
        if (!i.Cfg.Hsrp.TryGetValue(gid, out var g))
        {
            if (c.No) return;
            i.Cfg.Hsrp[gid] = g = new HsrpGroupCfg { Group = gid };
        }
        act(g, i);
    }
}
