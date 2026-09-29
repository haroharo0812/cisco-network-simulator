namespace CiscoSim.Engine;

public static partial class IosCli
{
    static void BuildServices()
    {
        var g = G("config");

        // ---------- NAT ----------
        g.Cfg("ip nat inside source list {<1-199>:acl|WORD:acl} {interface IFACE:if overload|pool WORD:pool [overload]}", c =>
        {
            var acl = c.A.Str("acl");
            c.Cfg.NatRules.RemoveAll(r => !r.Static && r.Acl == acl);
            if (c.No) return;
            if (c.A.HasArg("pool") && !c.Cfg.NatPools.ContainsKey(c.A.Str("pool"))) { c.Wl($"%Pool {c.A.Str("pool")} not found"); }
            c.Cfg.NatRules.Add(new NatRule { Acl = acl, Iface = c.A.If("if")?.Canonical, Pool = c.A.Str("pool"), Overload = c.A.Has("overload") });
        }, noPattern: "ip nat inside source list {<1-199>:acl|WORD:acl} [{interface IFACE:if overload|pool WORD:pool [overload]}]");
        g.Cfg("ip nat inside source static A.B.C.D:local A.B.C.D:global [extendable] [no-alias]", c =>
        {
            var l = c.A.Ip("local");
            if (c.No) { c.Cfg.NatRules.RemoveAll(r => r.Static && r.Proto == null && r.Local == l); c.Dev.St.Nat.RemoveAll(e => e.Static && e.InLocal == l); return; }
            if (c.Cfg.NatRules.Any(r => r.Static && r.Proto == null && r.Global == c.A.Ip("global") && r.Local != l)) { c.Wl($"% similar static entry ({c.A.Ip("global")}) already exists"); c.ConfigChanged = false; return; }
            c.Cfg.NatRules.RemoveAll(r => r.Static && r.Proto == null && r.Local == l);
            c.Cfg.NatRules.Add(new NatRule { Static = true, Local = l, Global = c.A.Ip("global"), Extendable = c.A.Has("extendable") });
        }, noPattern: "ip nat inside source static A.B.C.D:local A.B.C.D:global");
        g.Cfg("ip nat inside source static {tcp|udp}:proto A.B.C.D:local <1-65535>:lport {A.B.C.D:global|interface IFACE:gif} <1-65535>:gport [extendable]", c =>
        {
            var proto = c.A.Str("proto");
            var r = new NatRule { Static = true, Proto = proto, Local = c.A.Ip("local"), LocalPort = c.A.Int("lport"), Global = c.A.Ip("global"), GlobalIface = c.A.If("gif")?.Canonical, GlobalPort = c.A.Int("gport"), Extendable = true };
            c.Cfg.NatRules.RemoveAll(x => x.Static && x.Proto == proto && x.Local == r.Local && x.LocalPort == r.LocalPort);
            if (!c.No) c.Cfg.NatRules.Add(r);
        }, noPattern: "ip nat inside source static {tcp|udp}:proto A.B.C.D:local <1-65535>:lport {A.B.C.D:global|interface IFACE:gif} <1-65535>:gport");
        g.Cfg("ip nat pool WORD:name A.B.C.D:start A.B.C.D:end {netmask A.B.C.D:mask|prefix-length <1-32>:len}", c =>
        {
            var n = c.A.Str("name");
            if (c.No) { c.Cfg.NatPools.Remove(n); return; }
            c.Cfg.NatPools[n] = new NatPool { Name = n, Start = c.A.Ip("start"), End = c.A.Ip("end"), Mask = c.A.IpOpt("mask") ?? Ip.MaskFromLen(c.A.Int("len")), PrefixLen = c.A.IntOpt("len") };
        }, noPattern: "ip nat pool WORD:name");
        g.Cfg("ip nat translation timeout <0-2147483>:t", c => SetExtra(c, "ip nat translation timeout " + c.A.Str("t"), "ip nat translation timeout"), noPattern: "ip nat translation timeout");
        g.H("ip nat", "NAT configuration commands");
        g.H("ip nat inside", "Inside address translation");
        g.H("ip nat inside source", "Source address translation");
        g.H("ip nat inside source list", "Specify access list describing local addresses");
        g.H("ip nat inside source static", "Specify static local->global mapping");
        g.H("ip nat pool", "Define pool of addresses");
        g.H("ip nat inside source list WORD interface", "Specify interface for global address");
        g.H("ip nat inside source list WORD interface IFACE overload", "Overload an address translation");
        g.H("ip nat inside source list WORD pool", "Name pool of global addresses");

        // ---------- DHCP ----------
        g.Cfg("ip dhcp excluded-address A.B.C.D:lo [A.B.C.D:hi]", c =>
        {
            var lo = c.A.Ip("lo"); var hi = c.A.IpOpt("hi") ?? lo;
            if (hi < lo) { c.Wl("% Invalid range"); c.ConfigChanged = false; return; }
            c.Cfg.DhcpExcluded.RemoveAll(x => x.Lo == lo && x.Hi == hi);
            if (!c.No) c.Cfg.DhcpExcluded.Add((lo, hi));
        });
        g.Add("ip dhcp pool WORD:name", c =>
        {
            var n = c.A.Str("name");
            if (!c.Cfg.DhcpPools.TryGetValue(n, out var p)) c.Cfg.DhcpPools[n] = p = new DhcpPool { Name = n };
            c.S.PoolCtx = p; c.S.Mode = "dhcp";
        });
        g.Add("no ip dhcp pool WORD:name", c => c.Cfg.DhcpPools.Remove(c.A.Str("name")));
        g.Cfg("ip dhcp snooping", c => c.Cfg.DhcpSnooping = !c.No);
        g.Cfg("ip dhcp snooping vlan VLANS:v", c => { if (c.No) c.Cfg.DhcpSnoopVlans.RemoveAll(c.A.Vlans("v")); else c.Cfg.DhcpSnoopVlans.AddAll(c.A.Vlans("v")); }, noPattern: "ip dhcp snooping vlan VLANS:v");
        g.Cfg("ip dhcp snooping information option", c => c.Cfg.DhcpSnoopInfoOption = !c.No);
        g.Cfg("ip dhcp relay information trust-all", c => c.Cfg.DhcpRelayInfoTrustAll = !c.No);
        g.Cfg("ip dhcp conflict logging", c => { });
        g.H("ip dhcp", "Configure DHCP server and relay parameters");
        g.H("ip dhcp excluded-address", "Prevent DHCP from assigning certain addresses");
        g.H("ip dhcp pool", "Configure DHCP address pools");
        g.H("ip dhcp snooping", "DHCP Snooping");
        g.H("ip dhcp snooping vlan", "DHCP Snooping vlan");
        g.H("ip dhcp snooping information", "DHCP Snooping information");
        g.H("ip dhcp snooping information option", "DHCP Snooping information option");
        g.H("ip dhcp relay", "DHCP relay agent parameters");
        var d = G("dhcp");
        d.Cfg("network A.B.C.D:net [A.B.C.D:mask]", c =>
        {
            if (c.No) { c.S.PoolCtx.Network = null; return; }
            var ip = c.A.Ip("net");
            var mask = c.A.IpOpt("mask") ?? Ip.MaskFromLen(ip.ClassfulLen());
            c.S.PoolCtx.Network = Pfx.FromMask(ip, mask);
        }, noPattern: "network");
        d.Cfg("network A.B.C.D/nn:p", c => c.S.PoolCtx.Network = c.No ? null : c.A.Pfx("p"), noPattern: "network");
        d.Cfg("default-router A.B.C.D:a [A.B.C.D:b] [A.B.C.D:c]", c => { var p = c.S.PoolCtx; p.DefaultRouters.Clear(); if (!c.No) foreach (var n in new[] { "a", "b", "c" }) if (c.A.HasArg(n)) p.DefaultRouters.Add(c.A.Ip(n)); }, noPattern: "default-router");
        d.Cfg("dns-server A.B.C.D:a [A.B.C.D:b] [A.B.C.D:c]", c => { var p = c.S.PoolCtx; p.DnsServers.Clear(); if (!c.No) foreach (var n in new[] { "a", "b", "c" }) if (c.A.HasArg(n)) p.DnsServers.Add(c.A.Ip(n)); }, noPattern: "dns-server");
        d.Cfg("domain-name WORD:d", c => c.S.PoolCtx.DomainName = c.No ? null : c.A.Str("d"), noPattern: "domain-name");
        d.Cfg("lease {infinite|<0-365>:days [<0-23>:hours [<0-59>:mins]]}", c =>
        {
            var p = c.S.PoolCtx;
            if (c.No) { p.LeaseSet = false; p.LeaseInfinite = false; p.LeaseDays = 1; p.LeaseHours = 0; p.LeaseMins = 0; return; }
            p.LeaseSet = true;
            p.LeaseInfinite = c.A.Has("infinite");
            p.LeaseDays = c.A.IntOpt("days") ?? 0; p.LeaseHours = c.A.IntOpt("hours") ?? 0; p.LeaseMins = c.A.IntOpt("mins") ?? 0;
        }, noPattern: "lease");
        d.Cfg("option <0-254>:code {ip A.B.C.D:ip|ascii LINE:txt|hex HEX:hex}", c =>
        {
            var p = c.S.PoolCtx;
            var code = c.A.Str("code");
            p.Options.RemoveAll(o => o.StartsWith(code + " "));
            if (!c.No) p.Options.Add(string.Join(" ", c.A.Toks.Skip(1).Select(t => t.Raw)));
        }, noPattern: "option <0-254>:code");
        d.Cfg("host A.B.C.D:ip [A.B.C.D:mask]", c => { c.S.PoolCtx.HostAddr = c.No ? null : c.A.Ip("ip"); c.S.PoolCtx.HostMask = c.No ? null : c.A.IpOpt("mask"); }, noPattern: "host");
        d.Cfg("client-identifier HEX:id", c => c.S.PoolCtx.ClientId = c.No ? null : c.A.Str("id"), noPattern: "client-identifier");
        d.H("network", "Network number and mask");
        d.H("network A.B.C.D", "Network number in dotted-decimal notation");
        d.H("network A.B.C.D A.B.C.D", "Network mask");
        d.H("default-router", "Default routers");
        d.H("dns-server", "DNS servers");
        d.H("domain-name", "Domain name");
        d.H("lease", "Address lease time");
        d.H("lease infinite", "Infinite lease");
        d.H("lease <0-365>", "Days");
        d.H("option", "Raw DHCP options");
        d.H("host", "Client IP address and mask");

        // ---------- QoS(MQC)----------
        g.Add("class-map [{match-any|match-all}] WORD:name", c =>
        {
            var n = c.A.Str("name");
            if (!c.Cfg.ClassMaps.TryGetValue(n, out var cm)) c.Cfg.ClassMaps[n] = cm = new ClassMapCfg { Name = n };
            if (c.A.Has("match-any")) cm.MatchType = "match-any"; else if (c.A.Has("match-all")) cm.MatchType = "match-all";
            c.S.CmapCtx = cm; c.S.Mode = "cmap";
        });
        g.Add("no class-map WORD:name", c => c.Cfg.ClassMaps.Remove(c.A.Str("name")));
        g.H("class-map", "Configure CPL Class Map");
        var cmap = G("cmap");
        cmap.Cfg("match {dscp LINE:v|ip dscp LINE:v|access-group name WORD:v|access-group <1-2799>:v|protocol WORD:v|any|cos LINE:v|ip precedence LINE:v}", c =>
        {
            var line = string.Join(" ", c.A.Toks.Where(t => t.Node.Text != "no").Select(t => t.Raw));
            c.S.CmapCtx.Lines.Remove(line);
            if (!c.No) c.S.CmapCtx.Lines.Add(line);
        });
        cmap.H("match", "classification criteria");
        cmap.H("match dscp", "Match DSCP in IPv4 and IPv6 packets");
        cmap.H("match access-group", "Access group");
        g.Add("policy-map WORD:name", c =>
        {
            var n = c.A.Str("name");
            if (!c.Cfg.PolicyMaps.TryGetValue(n, out var pm)) c.Cfg.PolicyMaps[n] = pm = new PolicyMapCfg { Name = n };
            c.S.PmapCtx = pm; c.S.Mode = "pmap";
        });
        g.Add("no policy-map WORD:name", c => c.Cfg.PolicyMaps.Remove(c.A.Str("name")));
        g.H("policy-map", "Configure QoS Policy Map");
        var pmap = G("pmap");
        pmap.Add("class WORD:name", c =>
        {
            var n = c.A.Str("name");
            if (n != "class-default" && !c.Cfg.ClassMaps.ContainsKey(n)) { c.Wl($"class-map {n} not configured"); c.ConfigChanged = false; return; }
            var pc = c.S.PmapCtx.Classes.FirstOrDefault(x => x.Name == n);
            if (pc == null) { pc = new PolicyClassCfg { Name = n }; if (n == "class-default") c.S.PmapCtx.Classes.Add(pc); else c.S.PmapCtx.Classes.Insert(c.S.PmapCtx.Classes.FindIndex(x => x.Name == "class-default") is var ix && ix >= 0 ? ix : c.S.PmapCtx.Classes.Count, pc); }
            c.S.PclassCtx = pc; c.S.Mode = "pmap-c";
        });
        pmap.Add("no class WORD:name", c => c.S.PmapCtx.Classes.RemoveAll(x => x.Name == c.A.Str("name")));
        pmap.H("class", "policy criteria");
        var pc = G("pmap-c");
        pc.Cfg("{priority|bandwidth|set|police|shape|queue-limit|fair-queue|random-detect|queue-buffers}:k [LINE:rest]", c =>
        {
            var k = c.A.Str("k");
            var line = k + (c.A.Str("rest") != null ? " " + c.A.Str("rest") : "");
            c.S.PclassCtx.Lines.RemoveAll(x => x.Split(' ')[0] == k);
            if (!c.No) c.S.PclassCtx.Lines.Add(line);
        }, noPattern: "{priority|bandwidth|set|police|shape|queue-limit|fair-queue|random-detect|queue-buffers}:k");
        pc.H("priority", "Strict Scheduling Priority for this Class");
        pc.H("bandwidth", "Bandwidth");
        pc.H("set", "Set QoS values");
        pc.H("police", "Police");
        pc.H("shape", "Traffic Shaping");

        // ---------- VRF ----------
        g.Add("vrf definition WORD:name", c =>
        {
            var n = c.A.Str("name");
            if (!c.Cfg.Vrfs.TryGetValue(n, out var v)) c.Cfg.Vrfs[n] = v = new VrfCfg { Name = n };
            c.S.VrfCtx = v; c.S.Mode = "vrf";
        });
        g.Add("no vrf definition WORD:name", c =>
        {
            var n = c.A.Str("name");
            if (n is "Mgmt-vrf" or "Mgmt-intf") { c.Wl($"% {n} is a management VRF and cannot be removed"); c.ConfigChanged = false; return; }
            c.Cfg.Vrfs.Remove(n);
            foreach (var i in c.Dev.Live.Where(x => x.Cfg.Vrf == n)) { i.Cfg.Vrf = null; i.Cfg.IpAddr = null; i.Cfg.IpMask = null; }
        });
        g.H("vrf", "Configure a VRF");
        g.H("vrf definition", "VRF definition");
        var vrf = G("vrf");
        vrf.Cfg("rd WORD:rd", c => c.S.VrfCtx.Rd = c.No ? null : c.A.Str("rd"), noPattern: "rd");
        vrf.Cfg("description LINE:d", c => c.S.VrfCtx.Description = c.No ? null : c.A.Str("d"), noPattern: "description");
        vrf.Add("address-family {ipv4|ipv6} [unicast]", c => { if (c.A.Has("ipv4")) c.S.VrfCtx.Ipv4Af = true; else c.S.VrfCtx.Ipv6Af = true; c.S.Mode = "vrf-af"; });
        vrf.Add("no address-family {ipv4|ipv6}", c => { if (c.A.Has("ipv4")) c.S.VrfCtx.Ipv4Af = false; else c.S.VrfCtx.Ipv6Af = false; });
        vrf.H("rd", "Specify Route Distinguisher");
        vrf.H("address-family", "Enter Address Family command mode");

        // ---------- VLAN モード ----------
        var v = G("vlan");
        v.Cfg("name WORD:n", c =>
        {
            foreach (var id in c.S.VlanCtx)
            {
                if (id is 1 or >= 1002 and <= 1005) { c.Wl($"%Default VLAN {id} may not have its name changed."); continue; }
                if (c.Cfg.Vlans.TryGetValue(id, out var vc)) vc.Name = c.No ? null : c.A.Str("n");
            }
            c.Net.BumpVtp(c.Dev);
        }, noPattern: "name");
        v.Cfg("state {active|suspend}", c => { foreach (var id in c.S.VlanCtx) if (c.Cfg.Vlans.TryGetValue(id, out var vc)) vc.Suspended = !c.No && c.A.Has("suspend"); }, noPattern: "state");
        v.Cfg("shutdown", c => { foreach (var id in c.S.VlanCtx) if (c.Cfg.Vlans.TryGetValue(id, out var vc)) vc.Shutdown = !c.No; });
        v.H("name", "Ascii name of the VLAN");
        v.H("name WORD", "The ascii name for the VLAN");
        v.H("state", "Operational state of the VLAN");
        v.H("shutdown", "Shutdown VLAN switching");

        // ---------- redundancy / control-plane などのサブモード(受け付けるだけ)----------
        // 実機の既定の running-config に出てくる行を読み込めるよう、config モードの下位で受け付ける
        g.Cfg("mode {sso|none|rpr}", c => { }, hidden: true);
        g.Cfg("monitoring", c => { }, hidden: true);
        g.Cfg("service-policy input system-cpp-policy", c => { }, hidden: true);
        g.Cfg("address-family {ipv4|ipv6}", c => { }, hidden: true);
        g.Cfg("exit-address-family", c => { }, hidden: true);
    }
}
