namespace CiscoSim.Engine;

public static partial class IosCli
{
    static void BuildRouting()
    {
        var g = G("config");

        // ================= router ospf =================
        g.Cfg("router ospf <1-65535>:pid [vrf WORD]", c =>
        {
            int pid = c.A.Int("pid");
            if (c.No)
            {
                if (!c.Cfg.Ospf.Remove(pid)) { c.Wl("% OSPF: No router process " + pid); c.ConfigChanged = false; }
                foreach (var i in c.Dev.Live.Where(x => x.Cfg.OspfPid == pid)) { i.Cfg.OspfPid = null; i.Cfg.OspfArea = null; }
                return;
            }
            if (!c.Dev.Routing) { c.Wl("%IP routing not enabled"); c.ConfigChanged = false; return; }
            if (!c.Cfg.Ospf.TryGetValue(pid, out var o)) c.Cfg.Ospf[pid] = o = new OspfCfg { Pid = pid };
            c.S.OspfCtx = o;
            c.S.Mode = "ospf";
        }, noPattern: "router ospf <1-65535>:pid");
        g.H("router", "Enable a routing process");
        g.H("router ospf", "Open Shortest Path First (OSPF)");
        g.H("router ospf <1-65535>", "Process ID");
        g.H("router bgp", "Border Gateway Protocol (BGP)");

        var o = G("ospf");
        o.Cfg("router-id A.B.C.D:rid", c =>
        {
            c.S.OspfCtx.RouterId = c.No ? null : c.A.Ip("rid");
            if (c.Net.OspfRunning(c.Dev, c.S.OspfCtx.Pid))
                c.Wl("% OSPF: Reload or use \"clear ip ospf process\" command, for this to take effect");
        }, noPattern: "router-id");
        o.Cfg("network A.B.C.D:net A.B.C.D:wild area {<0-4294967295>:area|A.B.C.D:area}", c =>
        {
            var net = c.A.Ip("net"); var wild = c.A.Ip("wild");
            AreaId.TryParse(c.A.Str("area"), out var a);
            var list = c.S.OspfCtx.Networks;
            if (c.No)
            {
                int n = list.RemoveAll(x => x.Addr.V == (net.V & ~wild.V) && x.Wild == wild);
                if (n == 0) { c.Wl("% OSPF: Specified network statement not found"); c.ConfigChanged = false; }
                return;
            }
            var ex = list.FirstOrDefault(x => x.Addr.V == (net.V & ~wild.V) && x.Wild == wild);
            if (ex != null && ex.Area != a) { c.Wl($"% OSPF: \"network {ex.Addr} {ex.Wild} area {ex.Area}\" is already configured"); c.ConfigChanged = false; return; }
            if (ex == null) list.Add(new OspfNetwork { Addr = new Ip(net.V & ~wild.V), Wild = wild, Area = a });
        });
        o.Cfg("passive-interface {default|IFACE:if}", c =>
        {
            var oc = c.S.OspfCtx;
            if (c.A.Has("default")) { oc.PassiveDefault = !c.No; oc.Passive.Clear(); oc.NoPassive.Clear(); return; }
            var n = c.A.If("if").Canonical;
            if (c.No) { oc.Passive.Remove(n); if (oc.PassiveDefault) oc.NoPassive.Add(n); }
            else { oc.NoPassive.Remove(n); if (!oc.PassiveDefault) oc.Passive.Add(n); }
        }, noPattern: "passive-interface {default|IFACE:if}");
        o.Cfg("auto-cost reference-bandwidth <1-4294967>:bw", c =>
        {
            c.S.OspfCtx.RefBwMbps = c.No ? 100 : c.A.Long("bw");
            if (!c.No) c.Wl("% OSPF: Reference bandwidth is changed.\n        Please ensure reference bandwidth is consistent across all routers.");
        }, noPattern: "auto-cost reference-bandwidth");
        o.Cfg("area {<0-4294967295>:a|A.B.C.D:a} stub [no-summary]", c =>
        {
            var ar = Area(c);
            if (c.No && c.A.Has("no-summary")) { ar.NoSummary = false; return; }
            ar.Stub = !c.No; ar.NoSummary = !c.No && c.A.Has("no-summary");
            if (ar.Id.IsBackbone && !c.No) { c.Wl("% OSPF: Backbone can not be configured as stub area"); ar.Stub = false; ar.NoSummary = false; }
        });
        o.Cfg("area {<0-4294967295>:a|A.B.C.D:a} nssa [default-information-originate] [no-summary] [no-redistribution]", c =>
        {
            var ar = Area(c);
            if (ar.Id.IsBackbone && !c.No) { c.Wl("% OSPF: Backbone can not be configured as NSSA area"); return; }
            ar.Nssa = !c.No; ar.NoSummary = !c.No && c.A.Has("no-summary"); ar.NssaDefaultOriginate = !c.No && c.A.Has("default-information-originate"); ar.NssaNoRedistribution = !c.No && c.A.Has("no-redistribution");
        });
        o.Cfg("area {<0-4294967295>:a|A.B.C.D:a} range A.B.C.D:net A.B.C.D:mask [{advertise|not-advertise}] [cost <0-16777215>:cost]", c =>
        {
            var ar = Area(c);
            var p = Pfx.FromMask(c.A.Ip("net"), c.A.Ip("mask"));
            ar.Ranges.RemoveAll(r => r.P == p);
            if (!c.No) ar.Ranges.Add(new OspfRange { P = p, NotAdvertise = c.A.Has("not-advertise"), Cost = c.A.IntOpt("cost") });
        }, noPattern: "area {<0-4294967295>:a|A.B.C.D:a} range A.B.C.D:net A.B.C.D:mask");
        o.Cfg("area {<0-4294967295>:a|A.B.C.D:a} authentication [message-digest]", c => { var ar = Area(c); ar.Auth = c.No ? null : c.A.Has("message-digest") ? "message-digest" : ""; }, noPattern: "area {<0-4294967295>:a|A.B.C.D:a} authentication");
        o.Cfg("area {<0-4294967295>:a|A.B.C.D:a} default-cost <0-16777215>:cost", c => { Area(c).DefaultCost = c.No ? null : c.A.Int("cost"); }, noPattern: "area {<0-4294967295>:a|A.B.C.D:a} default-cost");
        o.Cfg("default-information originate [always] [metric <0-16777214>:m] [metric-type <1-2>:mt] [route-map WORD:rm]", c =>
        {
            var oc = c.S.OspfCtx;
            oc.DefaultInfo = !c.No; oc.DefaultInfoAlways = !c.No && c.A.Has("always");
            oc.DefaultInfoMetric = c.No ? null : c.A.IntOpt("m"); oc.DefaultInfoMetricType = c.No ? null : c.A.IntOpt("mt"); oc.DefaultInfoRouteMap = c.No ? null : c.A.Str("rm");
        }, noPattern: "default-information originate");
        o.Cfg("redistribute {connected|static}:proto [metric <0-16777214>:m] [metric-type <1-2>:mt] [subnets] [route-map WORD:rm] [tag <0-4294967295>:tag]", c => Redistribute(c, c.S.OspfCtx.Redistribute, true), noPattern: "redistribute {connected|static}:proto");
        o.Cfg("redistribute bgp ASN:asn [metric <0-16777214>:m] [metric-type <1-2>:mt] [subnets] [route-map WORD:rm] [tag <0-4294967295>:tag]", c => Redistribute(c, c.S.OspfCtx.Redistribute, true), noPattern: "redistribute bgp ASN:asn");
        o.Cfg("redistribute ospf <1-65535>:pid [metric <0-16777214>:m] [metric-type <1-2>:mt] [subnets] [route-map WORD:rm]", c => Redistribute(c, c.S.OspfCtx.Redistribute, true), noPattern: "redistribute ospf <1-65535>:pid");
        o.Cfg("distance <1-255>:d", c => c.S.OspfCtx.Distance = c.No ? null : c.A.Int("d"), noPattern: "distance");
        o.Cfg("maximum-paths <1-32>:n", c => { c.S.OspfCtx.MaxPaths = c.No ? 4 : c.A.Int("n"); c.S.OspfCtx.MaxPathsSet = !c.No; }, noPattern: "maximum-paths");
        o.Cfg("log-adjacency-changes [detail]", c => { c.S.OspfCtx.LogAdjOff = c.No; c.S.OspfCtx.LogAdjDetail = !c.No && c.A.Has("detail"); });
        o.Cfg("shutdown", c => c.S.OspfCtx.Shutdown = !c.No);
        o.Cfg("timers throttle spf <1-600000>:a <1-600000>:b <1-600000>:m", c => c.S.OspfCtx.SpfThrottle = c.No ? null : $"{c.A.Str("a")} {c.A.Str("b")} {c.A.Str("m")}", noPattern: "timers throttle spf");
        o.Cfg("bfd all-interfaces", c => { });
        o.H("router-id", "router-id for this OSPF process");
        o.H("router-id A.B.C.D", "OSPF router-id in IP address format");
        o.H("network", "Enable routing on an IP network");
        o.H("network A.B.C.D", "Network number");
        o.H("network A.B.C.D A.B.C.D", "OSPF wild card bits");
        o.H("network A.B.C.D A.B.C.D area", "Set the OSPF area ID");
        o.H("network A.B.C.D A.B.C.D area <0-4294967295>", "OSPF area ID as a decimal value");
        o.H("network A.B.C.D A.B.C.D area A.B.C.D", "OSPF area ID in IP address format");
        o.H("passive-interface", "Suppress routing updates on an interface");
        o.H("passive-interface default", "Suppress routing updates on all interfaces");
        o.H("auto-cost", "Calculate OSPF interface cost according to bandwidth");
        o.H("auto-cost reference-bandwidth", "Use reference bandwidth method to assign OSPF cost");
        o.H("auto-cost reference-bandwidth <1-4294967>", "The reference bandwidth in terms of Mbits per second");
        o.H("area", "OSPF area parameters");
        o.H("area <0-4294967295>", "OSPF area ID as a decimal value");
        o.H("area A.B.C.D", "OSPF area ID in IP address format");
        o.H("area <0-4294967295> stub", "Specify a stub area");
        o.H("area <0-4294967295> stub no-summary", "Do not send summary LSA into stub area");
        o.H("area <0-4294967295> nssa", "Specify a NSSA area");
        o.H("area <0-4294967295> range", "Summarize routes matching address/mask (border routers only)");
        o.H("area <0-4294967295> authentication", "Enable authentication");
        o.H("default-information", "Control distribution of default information");
        o.H("default-information originate", "Distribute a default route");
        o.H("default-information originate always", "Always advertise default route");
        o.H("redistribute", "Redistribute information from another routing protocol");
        o.H("redistribute connected", "Connected");
        o.H("redistribute static", "Static routes");
        o.H("redistribute bgp", "Border Gateway Protocol (BGP)");
        o.H("distance", "Define an administrative distance");
        o.H("maximum-paths", "Forward packets over multiple paths");
        o.H("log-adjacency-changes", "Log changes in adjacency state");
        o.H("shutdown", "Shutdown the OSPF protocol under the current instance");

        // ================= router bgp =================
        g.Cfg("router bgp ASN:asn", c =>
        {
            long asn = c.A.Long("asn");
            if (c.No)
            {
                if (c.Cfg.Bgp == null || c.Cfg.Bgp.Asn != asn) { c.Wl("% BGP: Router bgp " + asn + " not configured"); c.ConfigChanged = false; return; }
                c.Cfg.Bgp = null; return;
            }
            if (c.Cfg.Bgp != null && c.Cfg.Bgp.Asn != asn) { c.Wl($"BGP is already running; AS is {c.Cfg.Bgp.Asn}"); c.ConfigChanged = false; return; }
            if (!c.Dev.Routing) { c.Wl("%IP routing not enabled"); c.ConfigChanged = false; return; }
            c.Cfg.Bgp ??= new BgpCfg { Asn = asn };
            c.S.BgpCtx = c.Cfg.Bgp;
            c.S.Mode = "bgp";
        }, noPattern: "router bgp ASN:asn");

        var b = G("bgp");
        var af = G("bgp-af");
        b.Cfg("bgp router-id A.B.C.D:rid", c =>
        {
            c.S.BgpCtx.RouterId = c.No ? null : c.A.Ip("rid");
            if (c.S.BgpCtx.Neighbors.Count > 0) c.Net.ResetBgpPeers(c.Dev, c.S.BgpCtx.Neighbors.Keys.ToList(), "Router ID changed");
        }, noPattern: "bgp router-id");
        b.Cfg("bgp log-neighbor-changes", c => c.S.BgpCtx.LogNeighborChanges = !c.No);
        b.Cfg("bgp default ipv4-unicast", c => c.S.BgpCtx.DefaultIpv4Unicast = !c.No);
        b.Cfg("bgp bestpath med always", c => c.S.BgpCtx.AlwaysCompareMed = !c.No);
        b.Cfg("bgp always-compare-med", c => c.S.BgpCtx.AlwaysCompareMed = !c.No);
        b.Cfg("bgp cluster-id A.B.C.D:id", c => c.S.BgpCtx.ClusterId = c.No ? null : c.A.Ip("id").ToString(), noPattern: "bgp cluster-id");
        b.Cfg("bgp redistribute-internal", c => c.S.BgpCtx.RedistributeInternal = !c.No);
        b.Cfg("timers bgp <0-65535>:ka <0-65535>:hold [<0-65535>]", c => { var bc = c.S.BgpCtx; bc.Keepalive = c.No ? 60 : c.A.Int("ka"); bc.Hold = c.No ? 180 : c.A.Int("hold"); bc.TimersSet = !c.No; }, noPattern: "timers bgp");
        b.Cfg("neighbor A.B.C.D:n remote-as ASN:asn", c =>
        {
            var ip = c.A.Ip("n");
            if (c.No) { c.S.BgpCtx.Neighbors.Remove(ip); return; }
            if (c.Dev.Live.Any(i => i.OwnsIp(ip))) { c.Wl("% Cannot configure the local system as neighbor"); c.ConfigChanged = false; return; }
            var n = c.S.BgpCtx.Nbr(ip);
            if (n.RemoteAs != 0 && n.RemoteAs != c.A.Long("asn")) c.Net.ResetBgpPeers(c.Dev, new List<Ip> { ip }, "Remote AS changed");
            n.RemoteAs = c.A.Long("asn");
        }, noPattern: "neighbor A.B.C.D:n remote-as");
        b.Add("no neighbor A.B.C.D:n", c => { c.S.BgpCtx.Neighbors.Remove(c.A.Ip("n")); c.Net.Touch(); });
        NbrCmds(b, false);
        NbrCmds(af, true);
        b.Cfg("address-family ipv4 [unicast]", c => { c.S.Mode = "bgp-af"; c.ConfigChanged = false; }, noPattern: "address-family ipv4 [unicast]");
        b.H("address-family", "Enter Address Family command mode");
        b.H("address-family ipv4", "Address family");
        foreach (var m in new[] { b, af })
        {
            m.Cfg("network A.B.C.D:net [mask A.B.C.D:mask] [route-map WORD:rm]", c =>
            {
                var ip = c.A.Ip("net");
                var mask = c.A.IpOpt("mask") ?? Ip.MaskFromLen(ip.ClassfulLen());
                var p = Pfx.FromMask(ip, mask);
                c.S.BgpCtx.Networks.RemoveAll(x => x.P == p);
                if (!c.No) c.S.BgpCtx.Networks.Add((p, c.A.Str("rm")));
            }, noPattern: "network A.B.C.D:net [mask A.B.C.D:mask]");
            m.Cfg("aggregate-address A.B.C.D:net A.B.C.D:mask [as-set] [summary-only]", c =>
            {
                var p = Pfx.FromMask(c.A.Ip("net"), c.A.Ip("mask"));
                c.S.BgpCtx.Aggregates.RemoveAll(x => x.P == p);
                if (!c.No) c.S.BgpCtx.Aggregates.Add(new BgpAggregate { P = p, SummaryOnly = c.A.Has("summary-only"), AsSet = c.A.Has("as-set") });
            }, noPattern: "aggregate-address A.B.C.D:net A.B.C.D:mask");
            m.Cfg("redistribute {connected|static}:proto [metric <0-4294967295>:m] [route-map WORD:rm]", c => Redistribute(c, c.S.BgpCtx.Redistribute, false), noPattern: "redistribute {connected|static}:proto");
            m.Cfg("redistribute ospf <1-65535>:pid [metric <0-4294967295>:m] [match {internal|external}] [route-map WORD:rm]", c => Redistribute(c, c.S.BgpCtx.Redistribute, false), noPattern: "redistribute ospf <1-65535>:pid");
            m.Cfg("maximum-paths [ibgp] <1-32>:n", c => { if (c.A.Has("ibgp")) c.S.BgpCtx.MaxPathsIbgp = c.No ? 1 : c.A.Int("n"); else c.S.BgpCtx.MaxPaths = c.No ? 1 : c.A.Int("n"); }, noPattern: "maximum-paths [ibgp]");
            m.Cfg("distance bgp <1-255>:e <1-255>:i <1-255>:l", c => { var bc = c.S.BgpCtx; bc.DistExt = c.No ? 20 : c.A.Int("e"); bc.DistInt = c.No ? 200 : c.A.Int("i"); bc.DistLocal = c.No ? 200 : c.A.Int("l"); }, noPattern: "distance bgp");
            m.H("network", "Specify a network to announce via BGP");
            m.H("network A.B.C.D", "Network number");
            m.H("network A.B.C.D mask", "Network mask");
            m.H("aggregate-address", "Configure BGP aggregate entries");
            m.H("aggregate-address A.B.C.D A.B.C.D summary-only", "Filter more specific routes from updates");
            m.H("redistribute", "Redistribute information from another routing protocol");
            m.H("maximum-paths", "Forward packets over multiple paths");
            m.H("distance", "Define an administrative distance");
        }
        b.H("bgp", "BGP specific commands");
        b.H("bgp router-id", "Override configured router identifier (peers will reset)");
        b.H("bgp log-neighbor-changes", "Log neighbor up/down and reset reason");
        b.H("bgp default", "Configure BGP defaults");
        b.H("bgp default ipv4-unicast", "Activate ipv4-unicast for a peer by default");
        b.H("timers", "Adjust routing timers");
        b.H("timers bgp", "BGP timers");

        // ================= prefix-list / route-map =================
        g.Cfg("ip prefix-list WORD:name [seq <1-4294967294>:seq] {permit|deny} A.B.C.D/nn:p [ge <1-32>:ge] [le <1-32>:le]", c => PrefixListCmd(c), noPattern: "ip prefix-list WORD:name [seq <1-4294967294>:seq] [{permit|deny} A.B.C.D/nn:p [ge <1-32>:ge] [le <1-32>:le]]");
        g.Cfg("ip prefix-list WORD:name description LINE:d", c =>
        {
            var n = c.A.Str("name");
            if (!c.Cfg.PrefixLists.TryGetValue(n, out var pl)) { if (c.No) return; c.Cfg.PrefixLists[n] = pl = new PrefixList { Name = n }; }
            pl.Description = c.No ? null : c.A.Str("d");
        }, noPattern: "ip prefix-list WORD:name description");
        g.H("ip prefix-list", "Build a prefix list");
        g.H("ip prefix-list WORD", "Name of a prefix list");
        g.H("ip prefix-list WORD seq", "sequence number of an entry");
        g.H("ip prefix-list WORD permit", "Specify packets to forward");
        g.H("ip prefix-list WORD deny", "Specify packets to reject");
        g.H("ip prefix-list WORD permit A.B.C.D/nn", "IP prefix <network>/<length>, e.g., 35.0.0.0/8");
        g.H("ip prefix-list WORD permit A.B.C.D/nn ge", "Minimum prefix length to be matched");
        g.H("ip prefix-list WORD permit A.B.C.D/nn le", "Maximum prefix length to be matched");

        g.Cfg("route-map WORD:name [{permit|deny}] [<0-65535>:seq]", c =>
        {
            var n = c.A.Str("name");
            int seq = c.A.IntOpt("seq") ?? 10;
            if (c.No)
            {
                if (!c.Cfg.RouteMaps.TryGetValue(n, out var rmx)) return;
                if (c.A.HasArg("seq")) { rmx.Entries.Remove(seq); if (rmx.Entries.Count == 0) c.Cfg.RouteMaps.Remove(n); }
                else c.Cfg.RouteMaps.Remove(n);
                return;
            }
            if (!c.Cfg.RouteMaps.TryGetValue(n, out var rm)) c.Cfg.RouteMaps[n] = rm = new RouteMap { Name = n };
            if (!c.A.HasArg("seq") && rm.Entries.Count > 0 && !c.A.Has("permit") && !c.A.Has("deny")) seq = rm.Entries.Keys.First();
            if (!rm.Entries.TryGetValue(seq, out var e)) rm.Entries[seq] = e = new RouteMapEntry { Seq = seq };
            if (c.A.Has("deny")) e.Permit = false; else if (c.A.Has("permit")) e.Permit = true;
            c.S.RmCtx = e;
            c.S.Mode = "route-map";
        }, noPattern: "route-map WORD:name [{permit|deny}] [<0-65535>:seq]");
        g.H("route-map", "Create route-map or enter route-map command mode");
        g.H("route-map WORD", "Route map tag");
        var r = G("route-map");
        r.Cfg("match ip address prefix-list WORD:pl", c => ListToggle(c, c.S.RmCtx.MatchPrefixLists, c.A.Str("pl")), noPattern: "match ip address prefix-list [WORD:pl]");
        r.Cfg("match ip address {<1-199>:acl|WORD:acl}", c => ListToggle(c, c.S.RmCtx.MatchAcls, c.A.Str("acl")), noPattern: "match ip address [{<1-199>:acl|WORD:acl}]");
        r.Cfg("match interface IFACE:if", c => ListToggle(c, c.S.RmCtx.MatchInterfaces, c.A.If("if").Canonical), noPattern: "match interface [IFACE:if]");
        r.Cfg("match as-path <1-500>:ap", c => ListToggle(c, c.S.RmCtx.MatchAsPath, c.A.Str("ap")), noPattern: "match as-path [<1-500>:ap]");
        r.Cfg("match tag <0-4294967295>:t", c => c.S.RmCtx.MatchTag = c.No ? null : c.A.Int("t"), noPattern: "match tag");
        r.Cfg("match route-type {internal|external|local}", c => c.S.RmCtx.MatchRouteType = c.No ? null : c.A.Keywords.Last(), noPattern: "match route-type");
        r.Cfg("set local-preference <0-4294967295>:v", c => c.S.RmCtx.SetLocalPref = c.No ? null : c.A.Long("v"), noPattern: "set local-preference");
        r.Cfg("set as-path prepend ASN:a1 [ASN:a2] [ASN:a3] [ASN:a4]", c =>
        {
            c.S.RmCtx.SetPrepend.Clear();
            if (c.No) return;
            foreach (var n in new[] { "a1", "a2", "a3", "a4" }) if (c.A.HasArg(n)) c.S.RmCtx.SetPrepend.Add(c.A.Long(n));
        }, noPattern: "set as-path prepend");
        r.Cfg("set metric <0-4294967295>:v", c => c.S.RmCtx.SetMetric = c.No ? null : c.A.Long("v"), noPattern: "set metric");
        r.Cfg("set metric-type {type-1|type-2|internal|external}:t", c => c.S.RmCtx.SetMetricType = c.No ? null : c.A.Str("t"), noPattern: "set metric-type");
        r.Cfg("set weight <0-65535>:v", c => c.S.RmCtx.SetWeight = c.No ? null : c.A.Int("v"), noPattern: "set weight");
        r.Cfg("set community LINE:v", c => { c.S.RmCtx.SetCommunity = c.No ? null : c.A.Str("v").Replace(" additive", ""); c.S.RmCtx.SetCommunityAdditive = !c.No && c.A.Str("v").Contains("additive"); }, noPattern: "set community");
        r.Cfg("set ip next-hop A.B.C.D:nh", c => c.S.RmCtx.SetNextHop = c.No ? null : c.A.Ip("nh"), noPattern: "set ip next-hop");
        r.Cfg("set tag <0-4294967295>:t", c => c.S.RmCtx.SetTag = c.No ? null : c.A.Int("t"), noPattern: "set tag");
        r.Cfg("set origin {igp|incomplete}:o", c => c.S.RmCtx.SetOrigin = c.No ? null : c.A.Str("o"), noPattern: "set origin");
        r.Cfg("description LINE:d", c => c.S.RmCtx.Description = c.No ? null : c.A.Str("d"), noPattern: "description");
        r.H("match", "Match values from routing table");
        r.H("match ip", "IP specific information");
        r.H("match ip address", "Match address of route or match packet");
        r.H("match ip address prefix-list", "Match entries of prefix-lists");
        r.H("set", "Set values in destination routing protocol");
        r.H("set local-preference", "BGP local preference path attribute");
        r.H("set as-path", "Prepend string for a BGP AS-path attribute");
        r.H("set as-path prepend", "Prepend to the as-path");
        r.H("set metric", "Metric value for destination routing protocol");
        r.H("set weight", "BGP weight for routing table");
        r.H("set community", "BGP community attribute");

        // ================= track / ip sla =================
        g.Cfg("track <1-1000>:id interface IFACE:if {line-protocol|ip routing}", c =>
        {
            var t = new TrackCfg { Id = c.A.Int("id"), Kind = c.A.Has("line-protocol") ? "interface-line" : "interface-routing", Iface = c.A.If("if").Canonical };
            if (c.No) { c.Cfg.Tracks.Remove(t.Id); return; }
            c.Cfg.Tracks[t.Id] = t; c.S.TrackCtx = t; c.S.Mode = "track";
        }, noPattern: "track <1-1000>:id");
        g.Cfg("track <1-1000>:id ip route A.B.C.D/nn:p reachability", c =>
        {
            var t = new TrackCfg { Id = c.A.Int("id"), Kind = "ip-route", Route = c.A.Pfx("p") };
            c.Cfg.Tracks[t.Id] = t; c.S.TrackCtx = t; c.S.Mode = "track";
        }, noForm: false);
        g.Cfg("track <1-1000>:id ip sla <1-2147483647>:sla [{reachability|state}]", c =>
        {
            var t = new TrackCfg { Id = c.A.Int("id"), Kind = c.A.Has("state") ? "ip-sla-state" : "ip-sla-reach", SlaId = c.A.Int("sla") };
            c.Cfg.Tracks[t.Id] = t; c.S.TrackCtx = t; c.S.Mode = "track";
        }, noForm: false);
        g.H("track", "Object tracking configuration commands");
        g.H("track <1-1000>", "Tracked object");
        g.H("track <1-1000> interface", "Select an interface to track");
        g.H("track <1-1000> interface IFACE line-protocol", "Track interface line-protocol");
        g.H("track <1-1000> ip", "IP protocol");
        g.H("track <1-1000> ip sla", "IP Service Level Agreement");
        var t = G("track");
        t.Cfg("delay {up <0-180>:up [down <0-180>:down]|down <0-180>:down [up <0-180>:up]}", c => { if (c.No) { c.S.TrackCtx.DelayUp = null; c.S.TrackCtx.DelayDown = null; return; } if (c.A.HasArg("up")) c.S.TrackCtx.DelayUp = c.A.Int("up"); if (c.A.HasArg("down")) c.S.TrackCtx.DelayDown = c.A.Int("down"); }, noPattern: "delay");

        g.Add("ip sla <1-2147483647>:id", c =>
        {
            var id = c.A.Int("id");
            if (!c.Cfg.IpSlas.TryGetValue(id, out var s)) c.Cfg.IpSlas[id] = s = new IpSlaCfg { Id = id };
            else if (s.Scheduled) { c.Wl("Entry already running and cannot be modified\n(only can delete (no) and start over)\n(check to see if the probe has finished exiting)"); return; }
            c.S.SlaCtx = s; c.S.Mode = "ip-sla";
        });
        g.Add("no ip sla <1-2147483647>:id", c => c.Cfg.IpSlas.Remove(c.A.Int("id")));
        g.Cfg("ip sla schedule <1-2147483647>:id [life {forever|<0-2147483647>}] [start-time {now|pending|after TIME}]", c =>
        {
            if (!c.Cfg.IpSlas.TryGetValue(c.A.Int("id"), out var s)) { c.Wl("%Entry " + c.A.Int("id") + " does not exist"); c.ConfigChanged = false; return; }
            s.Scheduled = !c.No && (c.A.Has("now") || !c.A.Has("pending"));
        }, noPattern: "ip sla schedule <1-2147483647>:id");
        g.H("ip sla", "IP Service Level Agreement");
        g.H("ip sla schedule", "Schedule an operation");
        var sla = G("ip-sla");
        sla.Add("icmp-echo {A.B.C.D:t|WORD:th} [source-interface IFACE:if] [source-ip A.B.C.D:sip]", c =>
        {
            var s = c.S.SlaCtx;
            s.Target = c.A.IpOpt("t") ?? c.Net.ResolveName(c.Dev, c.A.Str("th")) ?? Ip.Zero;
            s.SourceIface = c.A.If("if")?.Canonical; s.SourceIp = c.A.IpOpt("sip");
            c.S.Mode = "ip-sla-echo";
        });
        sla.H("icmp-echo", "ICMP Echo Operation");
        var echo = G("ip-sla-echo");
        echo.Cfg("frequency <1-604800>:f", c => c.S.SlaCtx.Frequency = c.No ? 60 : c.A.Int("f"), noPattern: "frequency");
        echo.Cfg("threshold <0-2147483647>:t", c => c.S.SlaCtx.Threshold = c.No ? null : c.A.Int("t"), noPattern: "threshold");
        echo.Cfg("timeout <0-604800000>:t", c => c.S.SlaCtx.Timeout = c.No ? null : c.A.Int("t"), noPattern: "timeout");
        echo.Cfg("vrf WORD:v", c => c.S.SlaCtx.Vrf = c.No ? null : c.A.Str("v"), noPattern: "vrf");
        echo.H("frequency", "Frequency of an operation");
        echo.H("threshold", "Operation threshold in milliseconds");
        echo.H("timeout", "Timeout of an operation");
    }

    static OspfAreaCfg Area(CmdCtx c)
    {
        AreaId.TryParse(c.A.Str("a"), out var a);
        return c.S.OspfCtx.Area(a);
    }

    static void Redistribute(CmdCtx c, List<Redist> list, bool ospf)
    {
        var proto = c.A.Has("connected") ? "connected" : c.A.Has("static") ? "static" : c.A.Has("bgp") ? "bgp" : "ospf";
        long id = proto == "bgp" ? c.A.Long("asn") : proto == "ospf" ? c.A.Long("pid") : 0;
        var ex = list.FirstOrDefault(x => x.Proto == proto && x.ProcId == id);
        if (c.No) { list.Remove(ex); return; }
        if (ex == null) list.Add(ex = new Redist { Proto = proto, ProcId = id });
        if (c.A.HasArg("m")) ex.Metric = c.A.Long("m");
        if (c.A.HasArg("mt")) ex.MetricType = c.A.Int("mt");
        if (c.A.HasArg("rm")) ex.RouteMap = c.A.Str("rm");
        if (c.A.HasArg("tag")) ex.Tag = c.A.Int("tag");
        ex.Subnets = true;
    }

    static void ListToggle(CmdCtx c, List<string> list, string v)
    {
        if (c.No) { if (v == null) list.Clear(); else list.Remove(v); return; }
        if (!list.Contains(v)) list.Add(v);
    }

    static void PrefixListCmd(CmdCtx c)
    {
        var n = c.A.Str("name");
        if (c.No)
        {
            if (!c.Cfg.PrefixLists.TryGetValue(n, out var px)) { c.ConfigChanged = false; return; }
            if (c.A.HasArg("seq")) px.Entries.RemoveAll(e => e.Seq == c.A.Int("seq"));
            else if (c.A.HasArg("p")) px.Entries.RemoveAll(e => e.P == c.A.Pfx("p") && e.Permit == c.A.Has("permit"));
            else c.Cfg.PrefixLists.Remove(n);
            return;
        }
        var p = c.A.Pfx("p");   // ホスト部は落として登録される
        int? ge = c.A.IntOpt("ge"), le = c.A.IntOpt("le");
        if (ge != null && ge <= p.Len || le != null && le < p.Len || ge != null && le != null && ge > le)
        {
            c.Wl($"% Invalid prefix range for {p}, make sure: len < ge-value <= le-value");
            c.ConfigChanged = false;
            return;
        }
        if (!c.Cfg.PrefixLists.TryGetValue(n, out var pl)) c.Cfg.PrefixLists[n] = pl = new PrefixList { Name = n };
        int seq = c.A.IntOpt("seq") ?? (pl.Entries.Count == 0 ? 5 : pl.Entries.Max(e => e.Seq) / 5 * 5 + 5);
        pl.Entries.RemoveAll(e => e.Seq == seq);
        if (pl.Entries.Any(e => e.P == p && e.Ge == ge && e.Le == le)) { c.Wl($"% Duplicated prefix list entry"); c.ConfigChanged = false; return; }
        pl.Entries.Add(new PrefixListEntry { Seq = seq, Permit = c.A.Has("permit"), P = p, Ge = ge, Le = le });
        pl.Entries.Sort((a, b2) => a.Seq.CompareTo(b2.Seq));
    }

    /// <summary>BGP の neighbor コマンド(router bgp 直下と address-family の両方で受け付ける)。</summary>
    static void NbrCmds(Grammar m, bool afMode)
    {
        BgpNbrCfg N(CmdCtx c)
        {
            var ip = c.A.Ip("n");
            if (!c.S.BgpCtx.Neighbors.TryGetValue(ip, out var n))
            {
                c.Wl($"% Specify remote-as or peer-group commands first");
                c.ConfigChanged = false;
                return null;
            }
            return n;
        }
        void NC(string pattern, Action<CmdCtx, BgpNbrCfg> a, string noPat = null) => m.Cfg("neighbor A.B.C.D:n " + pattern, c => { var n = N(c); if (n != null) a(c, n); }, noPat == null ? null : "neighbor A.B.C.D:n " + noPat);
        NC("description LINE:d", (c, n) => n.Description = c.No ? null : c.A.Str("d"), "description");
        NC("update-source IFACE:if", (c, n) => n.UpdateSource = c.No ? null : c.A.If("if").Canonical, "update-source");
        NC("ebgp-multihop [<1-255>:ttl]", (c, n) => n.EbgpMultihop = c.No ? null : c.A.IntOpt("ttl") ?? 255, "ebgp-multihop");
        NC("disable-connected-check", (c, n) => n.DisableConnectedCheck = !c.No);
        NC("next-hop-self [all]", (c, n) => n.NextHopSelf = !c.No, "next-hop-self");
        NC("route-map WORD:rm {in|out}", (c, n) => { if (c.A.Has("in")) n.RmIn = c.No ? null : c.A.Str("rm"); else n.RmOut = c.No ? null : c.A.Str("rm"); }, "route-map [WORD:rm] {in|out}");
        NC("prefix-list WORD:pl {in|out}", (c, n) => { if (c.A.Has("in")) n.PlIn = c.No ? null : c.A.Str("pl"); else n.PlOut = c.No ? null : c.A.Str("pl"); }, "prefix-list [WORD:pl] {in|out}");
        NC("password [{0|7}:t] LINE:pw", (c, n) =>
        {
            var pw = c.No ? null : c.A.Str("t") == "7" ? CiscoPassword.Decode7(c.A.Str("pw")) : c.A.Str("pw");
            if (n.Password != pw) { n.Password = pw; c.Net.ResetBgpPeers(c.Dev, new List<Ip> { n.Addr }, "Password change"); }
        }, "password");
        NC("shutdown", (c, n) =>
        {
            n.Shutdown = !c.No;
            if (!c.No) c.Net.ResetBgpPeers(c.Dev, new List<Ip> { n.Addr }, "Admin. shutdown");
        });
        NC("send-community [{both|standard|extended}]", (c, n) => n.SendCommunity = c.No ? null : c.A.Has("both") ? "both" : c.A.Has("extended") ? "extended" : "", "send-community");
        NC("soft-reconfiguration inbound", (c, n) => n.SoftReconfigIn = !c.No);
        NC("default-originate [route-map WORD]", (c, n) => n.DefaultOriginate = !c.No, "default-originate");
        NC("weight <0-65535>:w", (c, n) => n.Weight = c.No ? null : c.A.Int("w"), "weight");
        NC("allowas-in [<1-10>:k]", (c, n) => n.AllowAsIn = c.No ? null : c.A.IntOpt("k") ?? 3, "allowas-in");
        NC("as-override", (c, n) => n.AsOverride = !c.No);
        NC("activate", (c, n) => n.Activate = !c.No);
        NC("maximum-prefix <1-2147483647>:mx [<1-100>] [warning-only]", (c, n) => n.MaxPrefix = c.No ? null : c.A.Int("mx"), "maximum-prefix");
        NC("route-reflector-client", (c, n) => n.RrClient = !c.No);
        NC("remove-private-as", (c, n) => n.RemovePrivateAs = !c.No);
        NC("timers <0-65535>:ka <0-65535>:hold [<0-65535>]", (c, n) => { n.Keepalive = c.No ? null : c.A.Int("ka"); n.Hold = c.No ? null : c.A.Int("hold"); }, "timers");
        NC("fall-over [bfd]", (c, n) => n.FallOver = c.No ? null : c.A.Has("bfd") ? "bfd" : "", "fall-over");
        m.H("neighbor", "Specify a neighbor router");
        m.H("neighbor A.B.C.D", "Neighbor address");
        m.H("neighbor A.B.C.D remote-as", "Specify a BGP neighbor");
        m.H("neighbor A.B.C.D description", "Neighbor specific description");
        m.H("neighbor A.B.C.D update-source", "Source of routing updates");
        m.H("neighbor A.B.C.D ebgp-multihop", "Allow EBGP neighbors not on directly connected networks. For single-hop ebgp peers, delete ebgp-multihop directly.");
        m.H("neighbor A.B.C.D next-hop-self", "Disable the next hop calculation for this neighbor");
        m.H("neighbor A.B.C.D route-map", "Apply route map to neighbor");
        m.H("neighbor A.B.C.D prefix-list", "Filter updates to/from this neighbor");
        m.H("neighbor A.B.C.D password", "Set a password");
        m.H("neighbor A.B.C.D shutdown", "Administratively shut down this neighbor");
        m.H("neighbor A.B.C.D send-community", "Send Community attribute to this neighbor");
        m.H("neighbor A.B.C.D soft-reconfiguration", "Per neighbor soft reconfiguration");
        m.H("neighbor A.B.C.D default-originate", "Originate default route to this neighbor");
        m.H("neighbor A.B.C.D weight", "Set default weight for routes from this neighbor");
        m.H("neighbor A.B.C.D activate", "Enable the Address Family for this Neighbor");
        m.H("neighbor A.B.C.D allowas-in", "Accept as-path with my AS present in it");
    }
}
