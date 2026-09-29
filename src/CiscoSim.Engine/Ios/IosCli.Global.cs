using System.Text.RegularExpressions;

namespace CiscoSim.Engine;

public static partial class IosCli
{
    static void BuildGlobal()
    {
        var g = G("config");

        // ---------- 基本 ----------
        g.Cfg("hostname WORD:name", c =>
        {
            if (c.No) { c.Cfg.Hostname = null; return; }
            var n = c.A.Str("name");
            if (!Regex.IsMatch(n, @"^[A-Za-z]([A-Za-z0-9\-]*[A-Za-z0-9])?$")) { c.Wl("% Hostname contains one or more illegal characters."); c.ConfigChanged = false; return; }
            if (n.Length > 63) n = n[..63];
            c.Cfg.Hostname = n;
        });
        g.H("hostname", "Set system's network name");
        g.H("hostname WORD", "This system's network name");

        g.Cfg("enable secret [{0|5|8|9}:type] WORD:pw", c => SetEnableSecret(c), noPattern: "enable secret");
        g.Cfg("enable algorithm-type {md5|scrypt|sha256}:alg secret WORD:pw", c => SetEnableSecret(c), noPattern: "enable algorithm-type");
        g.Cfg("enable password [{0|7}:type] WORD:pw", c =>
        {
            if (c.No) { c.Cfg.EnablePassword = null; return; }
            var t = c.A.Str("type");
            c.Cfg.EnablePassword = t == "7" ? CiscoPassword.Decode7(c.A.Str("pw")) ?? c.A.Str("pw") : c.A.Str("pw");
            if (c.Cfg.EnableSecretHash != null && CiscoPassword.Verify(c.Cfg.EnableSecretType, c.Cfg.EnableSecretHash, c.Cfg.EnablePassword))
                c.Wl("The enable password you have chosen is the same as your enable secret.\nThis is not recommended.  Re-enter the enable password.");
        }, noPattern: "enable password");
        g.H("enable", "Modify enable password parameters");
        g.H("enable secret", "Assign the privileged level secret (MAX of 25 characters)");
        g.H("enable password", "Assign the privileged level password (MAX of 25 characters)");
        g.H("enable algorithm-type", "Algorithm to use for hashing the plaintext 'enable' secret");
        g.H("enable secret 0", "Specifies an UNENCRYPTED password will follow");
        g.H("enable secret 5", "Specifies a MD5 HASHED secret will follow");
        g.H("enable secret 8", "Specifies a PBKDF2 HASHED secret will follow");
        g.H("enable secret 9", "Specifies a SCRYPT HASHED secret will follow");
        g.H("enable secret WORD", "The UNENCRYPTED (cleartext) 'enable' secret");

        g.Cfg("username WORD:name [privilege <0-15>:priv] {secret [{0|5|8|9}:type] WORD:pw|password [{0|7}:ptype] WORD:ppw|algorithm-type {md5|scrypt|sha256}:alg secret WORD:apw}", c => SetUser(c), noPattern: "username WORD:name");
        g.Cfg("username WORD:name privilege <0-15>:priv", c => { var u = c.Cfg.Users.GetValueOrDefault(c.A.Str("name")); if (u == null) { u = new UserCfg { Name = c.A.Str("name"), SecretType = null }; c.Cfg.Users[u.Name] = u; } u.Privilege = c.A.Int("priv"); u.PrivSet = true; }, noForm: false);
        g.H("username", "Establish User Name Authentication");
        g.H("username WORD", "User name");
        g.H("username WORD privilege", "Set user privilege level");
        g.H("username WORD privilege <0-15>", "User privilege level");
        g.H("username WORD secret", "Specify the secret for the user");
        g.H("username WORD password", "Specify the password for the user");
        g.H("username WORD algorithm-type", "Algorithm to use for hashing the plaintext secret for the user");

        g.Cfg("service password-encryption", c => c.Cfg.ServicePasswordEncryption = !c.No);
        g.Cfg("service timestamps {log|debug}:what [datetime [msec] [localtime] [show-timezone] [year]|uptime]", c =>
        {
            bool log = c.A.Has("log");
            if (c.No) { if (log) c.Cfg.TimestampsLog = false; else c.Cfg.TimestampsDebug = false; return; }
            if (log)
            {
                c.Cfg.TimestampsLog = true;
                c.Cfg.TimestampsMsec = c.A.Has("msec");
                c.Cfg.TimestampsLocalTime = c.A.Has("localtime");
                c.Cfg.TimestampsShowTz = c.A.Has("show-timezone");
            }
            else c.Cfg.TimestampsDebug = true;
        }, noPattern: "service timestamps [{log|debug}:what]");
        g.Cfg("service call-home", c => c.Cfg.ServiceCallHome = !c.No);
        g.Cfg("service {sequence-numbers|tcp-keepalives-in|tcp-keepalives-out|internal|compress-config|pad|config|dhcp}:svc", c =>
        {
            var s = c.A.Keywords.Last();
            if (s == "dhcp") { c.Cfg.DhcpService = !c.No; return; }
            var line = "service " + s;
            c.Cfg.ExtraGlobal.Remove(line); c.Cfg.ExtraGlobal.Remove("no " + line);
            if (!c.No) c.Cfg.ExtraGlobal.Add(line);
        });
        g.H("service", "Modify use of network based services");
        g.H("service password-encryption", "Encrypt system passwords");
        g.H("service timestamps", "Timestamp debug/log messages");

        // ---------- IP 全般 ----------
        g.Cfg("ip domain lookup", c => c.Cfg.DomainLookup = !c.No);
        g.Cfg("ip domain-lookup", c => c.Cfg.DomainLookup = !c.No, hidden: true);
        g.Cfg("ip domain name WORD:d", c => c.Cfg.DomainName = c.No ? null : c.A.Str("d"), noPattern: "ip domain name");
        g.Cfg("ip domain-name WORD:d", c => c.Cfg.DomainName = c.No ? null : c.A.Str("d"), noPattern: "ip domain-name", hidden: true);
        g.Cfg("ip name-server A.B.C.D:a [A.B.C.D:b] [A.B.C.D:c]", c =>
        {
            var list = new[] { c.A.IpOpt("a"), c.A.IpOpt("b"), c.A.IpOpt("c") }.Where(x => x != null).Select(x => x.Value).ToList();
            if (c.No) { if (list.Count == 0) c.Cfg.NameServers.Clear(); else c.Cfg.NameServers.RemoveAll(list.Contains); return; }
            foreach (var x in list) if (!c.Cfg.NameServers.Contains(x)) c.Cfg.NameServers.Add(x);
        });
        g.H("ip domain", "IP DNS Resolver");
        g.H("ip domain lookup", "Enable IP Domain Name System hostname translation");
        g.H("ip domain name", "Define the default domain name");
        g.H("ip name-server", "Specify address of name server to use");

        g.Cfg("ip routing", c =>
        {
            c.Cfg.IpRouting = !c.No;
            if (c.No && c.Dev.P.IsSwitch) c.Net.Explain(c.Dev, "CONFIG", $"{c.Dev.Hostname}: IP ルーティングを無効にしました。SVI 間のルーティングは止まり、ip default-gateway が使われます。");
        });
        g.H("ip routing", "Enable IP routing");
        g.Cfg("ip default-gateway A.B.C.D:gw", c => c.Cfg.DefaultGateway = c.No ? null : c.A.Ip("gw"));
        g.H("ip default-gateway", "Specify default gateway (if not routing IP)");
        g.Cfg("ip cef", c => c.Cfg.IpCef = !c.No);
        g.Cfg("ip forward-protocol nd", c => { }, hidden: true);
        g.Cfg("ip http server", c => c.Cfg.HttpServer = !c.No);
        g.Cfg("ip http secure-server", c => c.Cfg.HttpSecureServer = !c.No);
        g.Cfg("ip http authentication {local|aaa|enable}:m", c => c.Cfg.HttpAuth = c.No ? null : c.A.Keywords.Last(), noPattern: "ip http authentication");
        g.Cfg("ip http client source-interface IFACE:if", c => SetExtra(c, "ip http client source-interface " + c.A.If("if")?.Canonical, "ip http client source-interface"));
        g.H("ip http", "HTTP server configuration");
        g.H("ip http server", "Enable HTTP server");
        g.H("ip http secure-server", "Enable HTTP secure server");

        g.Cfg("ip route [vrf WORD:vrf] A.B.C.D:net A.B.C.D:mask {A.B.C.D:nh|IFACE:if [A.B.C.D:nh2]} [<1-255>:ad] [name WORD:name] [{permanent|track <1-1000>:track}] [tag <1-4294967295>:tag]", c => SetStatic(c));
        g.H("ip route", "Establish static routes");
        g.H("ip route vrf", "Configure static route for a VPN Routing/Forwarding instance");
        g.H("ip route A.B.C.D", "Destination prefix");
        g.H("ip route A.B.C.D A.B.C.D", "Destination prefix mask");
        g.H("ip route A.B.C.D A.B.C.D A.B.C.D", "Forwarding router's address");
        g.H("ip route A.B.C.D A.B.C.D A.B.C.D <1-255>", "Distance metric for this route");
        g.H("ip route A.B.C.D A.B.C.D A.B.C.D name", "Specify name of the next hop");
        g.H("ip route A.B.C.D A.B.C.D A.B.C.D permanent", "permanent route");
        g.H("ip route A.B.C.D A.B.C.D A.B.C.D tag", "Set tag for this route");
        g.H("ip route A.B.C.D A.B.C.D A.B.C.D track", "Install route depending on tracked item");

        g.Cfg("ip ssh version {1|2}:v", c => c.Cfg.SshV2 = !c.No && c.A.Str("v") == "2", noPattern: "ip ssh version");
        g.Cfg("ip ssh time-out <1-120>:t", c => c.Cfg.SshTimeout = c.No ? null : c.A.Int("t"), noPattern: "ip ssh time-out");
        g.Cfg("ip ssh authentication-retries <0-5>:n", c => c.Cfg.SshRetries = c.No ? null : c.A.Int("n"), noPattern: "ip ssh authentication-retries");
        g.Cfg("ip ssh source-interface IFACE:if", c => c.Cfg.SshSourceIface = c.No ? null : c.A.If("if").Canonical, noPattern: "ip ssh source-interface");
        g.H("ip ssh", "Configure ssh options");
        g.H("ip ssh version", "Specify protocol version to be supported");
        g.H("ip ssh time-out", "Specify SSH time-out interval");
        g.H("ip ssh authentication-retries", "Specify number of authentication retries");

        g.Add("crypto key generate rsa [general-keys] [modulus <512-4096>:m] [label WORD]", c => GenRsa(c));
        g.Add("crypto key zeroize rsa [WORD]", c =>
        {
            c.S.Ask("% All keys will be removed.\n% All router certs issued using these keys will also be removed.\nDo you really want to remove these keys? [yes/no]: ", a =>
            {
                if (!a.Trim().StartsWith("y", StringComparison.OrdinalIgnoreCase)) return "";
                c.Cfg.RsaModulus = null;
                c.Net.Syslog(c.Dev, "SSH-5-DISABLED", "SSH 2.0 has been disabled");
                c.Net.Touch();
                return "";
            });
        });
        g.H("crypto", "Encryption module");
        g.H("crypto key", "Long term key operations");
        g.H("crypto key generate", "Generate new keys");
        g.H("crypto key generate rsa", "Generate RSA keys");
        g.H("crypto key generate rsa modulus", "Provide number of modulus bits on the command line");

        // ---------- インターフェース・VLAN ----------
        g.Add("interface IFACE:if", c => EnterIface(c));
        g.Add("interface range IFRANGE:r", c => EnterIfRange(c));
        g.Add("no interface IFACE:if", c => DeleteIface(c));
        g.Add("default interface IFACE:if", c => DefaultIface(c));
        g.H("interface", "Select an interface to configure");
        g.H("interface range", "interface range command");
        g.H("default interface", "Select an interface to configure");

        g.Cfg("vlan VLANS:v", c => VlanCmd(c), noPattern: "vlan VLANS:v");
        g.H("vlan", "Vlan commands");
        g.H("vlan VLANS", "ISL VLAN IDs 1-4094");

        g.Cfg("vtp mode {server|client|transparent|off}:m", c =>
        {
            c.Cfg.VtpMode = c.No ? "server" : c.A.Keywords.Last();
            c.Wl(c.No ? "Setting device to VTP Server mode for VLANS." : $"Setting device to VTP {Cap(c.Cfg.VtpMode)} mode for VLANS.");
        }, noPattern: "vtp mode");
        g.Cfg("vtp domain WORD:d", c =>
        {
            if (c.No) { c.Cfg.VtpDomain = null; return; }
            if (c.Cfg.VtpDomain == c.A.Str("d")) { c.Wl($"Domain name already set to {c.A.Str("d")}."); return; }
            c.Wl($"Changing VTP domain name from {c.Cfg.VtpDomain ?? "NULL"} to {c.A.Str("d")}");
            c.Cfg.VtpDomain = c.A.Str("d");
        }, noPattern: "vtp domain");
        g.Cfg("vtp version <1-3>:v", c => { c.Cfg.VtpVersion = c.No ? 1 : c.A.Int("v"); }, noPattern: "vtp version");
        g.Cfg("vtp password WORD:p", c => { c.Cfg.VtpPassword = c.No ? null : c.A.Str("p"); if (!c.No) c.Wl($"Setting device VTP password to {c.A.Str("p")}"); else c.Wl("Clearing device VTP password."); }, noPattern: "vtp password");
        g.H("vtp", "Configure global VTP state");
        g.H("vtp mode", "Configure VTP device mode");
        g.H("vtp mode client", "Set the device to client mode.");
        g.H("vtp mode off", "Set the device to off mode.");
        g.H("vtp mode server", "Set the device to server mode.");
        g.H("vtp mode transparent", "Set the device to transparent mode.");
        g.H("vtp domain", "Set the name of the VTP administrative domain.");
        g.H("vtp version", "Set the administrative domain to VTP version");
        g.H("vtp password", "Set the password for the VTP administrative domain");

        // ---------- スパニングツリー ----------
        g.Cfg("spanning-tree mode {pvst|rapid-pvst|mst}:m", c => c.Cfg.StpMode = c.No ? "rapid-pvst" : c.A.Keywords.Last(), noPattern: "spanning-tree mode");
        g.Cfg("spanning-tree vlan VLANS:v priority <0-61440>:p", c => StpPriority(c, c.A.Int("p")), noPattern: "spanning-tree vlan VLANS:v priority");
        g.Cfg("spanning-tree vlan VLANS:v root {primary|secondary}", c => StpRoot(c), noPattern: "spanning-tree vlan VLANS:v root");
        g.Add("spanning-tree vlan VLANS:v", c => { foreach (var v in c.A.Vlans("v").Items()) c.Cfg.StpDisabledVlans.Remove(v); });
        g.Add("no spanning-tree vlan VLANS:v", c =>
        {
            foreach (var v in c.A.Vlans("v").Items()) c.Cfg.StpDisabledVlans.Add(v);
            c.Net.Explain(c.Dev, "STP", $"{c.Dev.Hostname}: VLAN {c.A.Vlans("v")} のスパニングツリーを無効にしました。冗長なリンクがあるとループ(ブロードキャスト・ストーム)になります。");
        });
        g.Cfg("spanning-tree vlan VLANS:v {hello-time <1-10>|forward-time <4-30>|max-age <6-40>}", c => { }, noPattern: "spanning-tree vlan VLANS:v {hello-time|forward-time|max-age}");
        g.Cfg("spanning-tree portfast default", c => c.Cfg.StpPortfastDefault = !c.No);
        g.Cfg("spanning-tree portfast edge default", c => c.Cfg.StpPortfastDefault = !c.No, hidden: true);
        g.Cfg("spanning-tree portfast bpduguard default", c => c.Cfg.StpBpduguardDefault = !c.No);
        g.Cfg("spanning-tree portfast edge bpduguard default", c => c.Cfg.StpBpduguardDefault = !c.No, hidden: true);
        g.Cfg("spanning-tree portfast bpdufilter default", c => c.Cfg.StpBpdufilterDefault = !c.No);
        g.Cfg("spanning-tree loopguard default", c => c.Cfg.StpLoopguardDefault = !c.No);
        g.Cfg("spanning-tree pathcost method {long|short}:m", c => c.Cfg.StpPathcostLong = c.No || c.A.Has("long"), noPattern: "spanning-tree pathcost method");
        g.Cfg("spanning-tree extend system-id", c => { if (c.No) c.Wl("% Extended system-id cannot be disabled on this platform"); });
        g.Cfg("spanning-tree etherchannel guard misconfig", c => c.Cfg.StpEtherchannelGuard = !c.No);
        g.H("spanning-tree", "Spanning Tree Subsystem");
        g.H("spanning-tree mode", "Spanning tree operating mode");
        g.H("spanning-tree mode mst", "Multiple spanning tree mode");
        g.H("spanning-tree mode pvst", "Per-Vlan spanning tree mode");
        g.H("spanning-tree mode rapid-pvst", "Per-Vlan rapid spanning tree mode");
        g.H("spanning-tree vlan", "VLAN Switch Spanning Tree");
        g.H("spanning-tree vlan VLANS", "Spanning tree VLAN id(s)");
        g.H("spanning-tree vlan VLANS priority", "Set the bridge priority for the spanning tree");
        g.H("spanning-tree vlan VLANS priority <0-61440>", "bridge priority in increments of 4096");
        g.H("spanning-tree vlan VLANS root", "Configure switch as root");
        g.H("spanning-tree vlan VLANS root primary", "Configure this switch as primary root for this spanning tree");
        g.H("spanning-tree vlan VLANS root secondary", "Configure switch as secondary root");
        g.H("spanning-tree portfast", "Spanning tree portfast options");
        g.H("spanning-tree portfast default", "Enable portfast by default on all access ports");
        g.H("spanning-tree portfast bpduguard", "Enable portfast bpdu guard on this switch");
        g.H("spanning-tree pathcost", "Spanning tree pathcost options");
        g.H("spanning-tree extend", "Spanning Tree 802.1t extensions");
        g.H("spanning-tree loopguard", "Spanning tree loopguard options");
        g.H("spanning-tree etherchannel", "Spanning tree etherchannel specific configuration");

        // ---------- CDP / LLDP / EtherChannel ----------
        g.Cfg("cdp run", c => c.Cfg.CdpRun = !c.No);
        g.Cfg("cdp timer <5-254>:t", c => c.Cfg.CdpTimer = c.No ? 60 : c.A.Int("t"), noPattern: "cdp timer");
        g.Cfg("cdp holdtime <10-255>:t", c => c.Cfg.CdpHoldtime = c.No ? 180 : c.A.Int("t"), noPattern: "cdp holdtime");
        g.Cfg("cdp advertise-v2", c => { }, hidden: true);
        g.Cfg("lldp run", c => c.Cfg.LldpRun = !c.No);
        g.H("cdp", "Global CDP configuration subcommands");
        g.H("cdp run", "Enable CDP");
        g.H("cdp timer", "Specify the rate at which CDP packets are sent (in sec)");
        g.H("cdp holdtime", "Specify the holdtime (in sec) to be sent in packets");
        g.H("lldp", "Global LLDP configuration subcommands");
        g.H("lldp run", "Enable LLDP");
        g.Cfg("port-channel load-balance {dst-ip|dst-mac|src-dst-ip|src-dst-mac|src-ip|src-mac|src-dst-mixed-ip-port|src-port|dst-port|src-dst-port}:m", c => c.Cfg.PortChannelLoadBalance = c.No ? null : c.A.Keywords.Last(), noPattern: "port-channel load-balance");
        g.H("port-channel", "EtherChannel configuration");
        g.H("port-channel load-balance", "EtherChannel load-balancing method");
        g.Cfg("lacp system-priority <0-65535>:p", c => c.Cfg.LacpSystemPriority = c.No ? null : c.A.Int("p"), noPattern: "lacp system-priority");
        g.H("lacp", "LACP configuration");

        g.Cfg("errdisable recovery cause {all|arp-inspection|bpduguard|channel-misconfig|dhcp-rate-limit|link-flap|loopback|psecure-violation|security-violation|udld|storm-control|inline-power|pagp-flap|dtp-flap|l2ptguard|link-monitor-failure|sfp-config-mismatch|gbic-invalid|mac-limit|port-mode-failure|pppoe-ia-rate-limit|psp|vmps}:cause", c =>
        {
            var cause = c.A.Keywords.Last();
            if (cause == "all")
            {
                foreach (var x in ErrCauses) { if (c.No) c.Cfg.ErrdisableCauses.Remove(x); else c.Cfg.ErrdisableCauses.Add(x); }
                return;
            }
            if (c.No) c.Cfg.ErrdisableCauses.Remove(cause); else c.Cfg.ErrdisableCauses.Add(cause);
        }, noPattern: "errdisable recovery cause {all|arp-inspection|bpduguard|channel-misconfig|dhcp-rate-limit|link-flap|loopback|psecure-violation|security-violation|udld|storm-control|inline-power|pagp-flap|dtp-flap|l2ptguard|link-monitor-failure|sfp-config-mismatch|gbic-invalid|mac-limit|port-mode-failure|pppoe-ia-rate-limit|psp|vmps}:cause");
        g.Cfg("errdisable recovery interval <30-86400>:t", c => c.Cfg.ErrdisableInterval = c.No ? null : c.A.Str("t"), noPattern: "errdisable recovery interval");
        g.H("errdisable", "Error disable");
        g.H("errdisable recovery", "Error disable recovery");
        g.H("errdisable recovery cause", "Enable error disable recovery for application");
        g.H("errdisable recovery interval", "Error disable recovery timer value");
        g.H("errdisable recovery cause bpduguard", "Enable timer to recover from BPDU Guard error");
        g.H("errdisable recovery cause psecure-violation", "Enable timer to recover from psecure violation error");
        g.H("errdisable recovery cause channel-misconfig", "Enable timer to recover from channel misconfig error");

        // ---------- 時刻・ログ・NTP・バナー ----------
        g.Cfg("clock timezone WORD:tz <-12-12>:h [<0-59>:m]", c =>
        {
            if (c.No) { c.Cfg.TzName = null; c.Cfg.TzHours = 0; c.Cfg.TzMins = 0; return; }
            c.Cfg.TzName = c.A.Str("tz"); c.Cfg.TzHours = c.A.Int("h"); c.Cfg.TzMins = c.A.IntOpt("m") ?? 0;
        }, noPattern: "clock timezone");
        g.Cfg("clock summer-time WORD:tz LINE", c => c.Cfg.SummerTime = c.No ? null : c.A.Str("tz") + " " + c.A.P(1).Raw, noPattern: "clock summer-time");
        g.H("clock", "Configure time-of-day clock");
        g.H("clock timezone", "Configure time zone");

        g.Cfg("ntp server [vrf WORD] A.B.C.D:ip [prefer] [key <1-4294967295>:key] [source IFACE]", c =>
        {
            var ip = c.A.Ip("ip");
            c.Cfg.NtpServers.RemoveAll(s => s.Ip == ip);
            if (!c.No) c.Cfg.NtpServers.Add((ip, c.A.Has("prefer"), c.A.Str("key")));
        }, noPattern: "ntp server [vrf WORD] A.B.C.D:ip");
        g.Cfg("ntp source IFACE:if", c => c.Cfg.NtpSource = c.No ? null : c.A.If("if").Canonical, noPattern: "ntp source");
        g.Cfg("ntp master [<1-15>:s]", c => { c.Cfg.NtpMaster = !c.No; c.Cfg.NtpMasterStratum = c.No ? null : c.A.IntOpt("s"); });
        g.Cfg("ntp {authenticate|update-calendar}:x", c => SetExtra(c, "ntp " + c.A.Keywords.Last(), "ntp " + c.A.Keywords.Last()));
        g.Cfg("ntp authentication-key <1-4294967295>:k md5 WORD:v [<0-7>]", c => SetExtra(c, $"ntp authentication-key {c.A.Str("k")} md5 {c.A.Str("v")} 7", "ntp authentication-key " + c.A.Str("k")), noPattern: "ntp authentication-key <1-4294967295>:k");
        g.Cfg("ntp trusted-key <1-4294967295>:k", c => SetExtra(c, "ntp trusted-key " + c.A.Str("k"), "ntp trusted-key " + c.A.Str("k")));
        g.H("ntp", "Configure NTP");
        g.H("ntp server", "Configure NTP server");
        g.H("ntp source", "Configure interface for source address");
        g.H("ntp master", "Act as NTP master clock");

        g.Cfg("logging buffered [<4096-2147483647>:size] [{emergencies|alerts|critical|errors|warnings|notifications|informational|debugging|<0-7>}:lvl]", c =>
        {
            if (c.No) { c.Cfg.LoggingBufferedLevel = null; c.Cfg.LoggingBufferedSize = null; return; }
            c.Cfg.LoggingBufferedSize = c.A.IntOpt("size") ?? c.Cfg.LoggingBufferedSize;
            var lvl = c.A.Keywords.Skip(2).FirstOrDefault() ?? c.A.Str("lvl");
            c.Cfg.LoggingBufferedLevel = lvl ?? c.Cfg.LoggingBufferedLevel ?? "debugging";
        }, noPattern: "logging buffered");
        g.Cfg("logging console [{emergencies|alerts|critical|errors|warnings|notifications|informational|debugging|<0-7>}:lvl]", c =>
        {
            if (c.No) { c.Cfg.LoggingConsoleOff = true; c.Cfg.LoggingConsoleLevel = null; return; }
            c.Cfg.LoggingConsoleOff = false;
            c.Cfg.LoggingConsoleLevel = c.A.Keywords.Skip(2).FirstOrDefault() ?? c.A.Str("lvl");
        }, noPattern: "logging console");
        g.Cfg("logging trap {emergencies|alerts|critical|errors|warnings|notifications|informational|debugging|<0-7>}:lvl", c => c.Cfg.LoggingTrapLevel = c.No ? null : c.A.Keywords.Skip(2).FirstOrDefault() ?? c.A.Str("lvl"), noPattern: "logging trap");
        g.Cfg("logging host A.B.C.D:ip [vrf WORD]", c => { c.Cfg.LoggingHosts.Remove(c.A.Ip("ip")); if (!c.No) c.Cfg.LoggingHosts.Add(c.A.Ip("ip")); }, noPattern: "logging host A.B.C.D:ip");
        g.Cfg("logging A.B.C.D:ip", c => { c.Cfg.LoggingHosts.Remove(c.A.Ip("ip")); if (!c.No) c.Cfg.LoggingHosts.Add(c.A.Ip("ip")); }, noPattern: "logging A.B.C.D:ip");
        g.Cfg("logging source-interface IFACE:if", c => c.Cfg.LoggingSourceIface = c.No ? null : c.A.If("if").Canonical, noPattern: "logging source-interface");
        g.H("logging", "Modify message logging facilities");
        g.H("logging buffered", "Set buffered logging parameters");
        g.H("logging console", "Set console logging parameters");
        g.H("logging host", "Set syslog server IP address and parameters");
        g.H("logging trap", "Set syslog server logging level");
        g.H("logging source-interface", "Specify interface for source address in logging transactions");

        g.Add("banner {motd|login|exec}:kind LINE:text", c => Banner(c));
        g.Add("no banner {motd|login|exec}:kind", c =>
        {
            switch (c.A.Keywords[2]) { case "motd": c.Cfg.BannerMotd = null; break; case "login": c.Cfg.BannerLogin = null; break; default: c.Cfg.BannerExec = null; break; }
        });
        g.H("banner", "Define a login banner");
        g.H("banner motd", "Set Message of the Day banner");
        g.H("banner login", "Set login banner");
        g.H("banner exec", "Set EXEC process creation banner");
        g.H("banner motd LINE", "c  banner-text c, where 'c' is a delimiting character");

        g.Cfg("login on-success log", c => c.Cfg.LoginOnSuccessLog = !c.No);
        g.Cfg("login on-failure log", c => c.Cfg.LoginOnFailureLog = !c.No);
        g.Cfg("login block-for <1-65535>:s attempts <1-65535>:a within <1-65535>:w", c => c.Cfg.LoginBlockFor = c.No ? null : $"{c.A.Str("s")} attempts {c.A.Str("a")} within {c.A.Str("w")}", noPattern: "login block-for");
        g.H("login", "Enable secure login checking");

        g.Cfg("snmp-server community WORD:c [{RO|RW}:rw] [WORD:acl]", c =>
        {
            var name = c.A.Str("c");
            c.Cfg.SnmpLines.RemoveAll(l => l.StartsWith($"snmp-server community {name} "));
            if (!c.No) c.Cfg.SnmpLines.Add($"snmp-server community {name} {(c.A.Has("RW") ? "RW" : "RO")}{(c.A.Str("acl") != null ? " " + c.A.Str("acl") : "")}");
        }, noPattern: "snmp-server community WORD:c");
        g.Cfg("snmp-server {location|contact}:k LINE:t", c =>
        {
            var k = c.A.Keywords[1];
            c.Cfg.SnmpLines.RemoveAll(l => l.StartsWith($"snmp-server {k} "));
            if (!c.No) c.Cfg.SnmpLines.Add($"snmp-server {k} {c.A.Str("t")}");
        }, noPattern: "snmp-server {location|contact}:k");
        g.Cfg("snmp-server enable traps [LINE:t]", c =>
        {
            var line = "snmp-server enable traps" + (c.A.Str("t") != null ? " " + c.A.Str("t") : "");
            c.Cfg.SnmpLines.Remove(line);
            if (!c.No) c.Cfg.SnmpLines.Add(line);
        });
        g.Cfg("snmp-server host A.B.C.D:ip [version {1|2c|3}] WORD:c [LINE]", c =>
        {
            var ip = c.A.Ip("ip").ToString();
            c.Cfg.SnmpLines.RemoveAll(l => l.StartsWith($"snmp-server host {ip} "));
            if (!c.No) c.Cfg.SnmpLines.Add(c.Line.Trim());
        }, noPattern: "snmp-server host A.B.C.D:ip");
        g.Cfg("snmp-server trap-source IFACE:if", c =>
        {
            c.Cfg.SnmpLines.RemoveAll(l => l.StartsWith("snmp-server trap-source "));
            if (!c.No) c.Cfg.SnmpLines.Add("snmp-server trap-source " + c.A.If("if").Canonical);
        }, noPattern: "snmp-server trap-source");
        g.H("snmp-server", "Modify SNMP engine parameters");
        g.H("snmp-server community", "Enable SNMP; set community string and access privs");
        g.H("snmp-server location", "Text for mib object sysLocation");
        g.H("snmp-server contact", "Text for mib object sysContact");
        g.H("snmp-server enable", "Enable SNMP Traps or Informs");
        g.H("snmp-server host", "Specify hosts to receive SNMP notifications");

        g.Cfg("ip arp inspection vlan VLANS:v", c => { if (c.No) c.Cfg.ArpInspectionVlans.RemoveAll(c.A.Vlans("v")); else c.Cfg.ArpInspectionVlans.AddAll(c.A.Vlans("v")); }, noPattern: "ip arp inspection vlan VLANS:v");

        // 受け付けるが模擬しない機能(実機の既定設定に現れる行)
        foreach (var x in new[] { "platform punt-keepalive disable-kernel-core", "diagnostic bootup level minimal", "transceiver type all", "memory free low-watermark processor <1-4294967295>", "license boot level {network-advantage|network-essentials} [addon {dna-advantage|dna-essentials}]", "license smart transport off", "redundancy", "system mtu <1500-9198>", "switch <1-16> provision WORD", "boot system LINE", "call-home", "control-plane", "vrf definition WORD", "ip dhcp-client default-router distance <1-255>", "archive", "multilink bundle-name authenticated", "ip igmp snooping", "ip device tracking" })
        { }
        g.Cfg("platform punt-keepalive disable-kernel-core", c => { });
        g.Cfg("diagnostic bootup level {minimal|complete}", c => { });
        g.Cfg("memory free low-watermark processor <1-4294967295>:n", c => { });
        g.Cfg("license boot level {network-advantage|network-essentials}:l [addon {dna-advantage|dna-essentials}]", c => { c.Wl("% use 'write' command to make license boot config take effect on next boot"); });
        g.Cfg("license smart transport {off|smart|callhome}", c => { });
        g.Cfg("platform qfp utilization monitor load <1-100>:n", c => { });
        g.Add("license udi pid WORD sn WORD", c => { c.ConfigChanged = false; }, hidden: true);
        g.Cfg("switch <1-16> provision WORD", c => { });
        g.Cfg("boot system LINE:path", c => SetExtra(c, "boot system " + c.A.Str("path"), "boot system"), noPattern: "boot system");
        g.Cfg("system mtu <1500-9198>:m", c => { if (!c.No) c.Wl($"Global Ethernet MTU is set to {c.A.Str("m")} bytes.\nNote: this is the Ethernet payload size, not the total\nEthernet frame size, which includes the Ethernet\nheader/trailer and possibly other tags, such as ISL or\n802.1q tags."); SetExtra(c, "system mtu " + c.A.Str("m"), "system mtu"); }, noPattern: "system mtu");
        g.Add("redundancy", c => { c.ConfigChanged = false; });
        g.Add("transceiver type all", c => { c.ConfigChanged = false; });
        g.Add("control-plane", c => { c.ConfigChanged = false; });
        g.Add("call-home", c => { c.ConfigChanged = false; });
        g.H("redundancy", "Enter redundancy mode");
        g.H("platform", "platform specific configuration");
        g.H("license", "Configure license features");
    }

    static readonly string[] ErrCauses = { "arp-inspection", "bpduguard", "channel-misconfig", "dhcp-rate-limit", "link-flap", "loopback", "psecure-violation", "security-violation", "udld", "storm-control", "inline-power", "pagp-flap", "dtp-flap", "l2ptguard", "link-monitor-failure", "sfp-config-mismatch", "gbic-invalid", "mac-limit", "port-mode-failure", "pppoe-ia-rate-limit", "psp", "vmps" };

    static string Cap(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    /// <summary>1 行だけで表される設定(模擬しないが running-config には出す)。</summary>
    static void SetExtra(CmdCtx c, string line, string prefix)
    {
        c.Cfg.ExtraGlobal.RemoveAll(l => l.StartsWith(prefix));
        if (!c.No) c.Cfg.ExtraGlobal.Add(line);
    }

    static void SetEnableSecret(CmdCtx c)
    {
        if (c.No) { c.Cfg.EnableSecretHash = null; c.Cfg.EnableSecretType = null; return; }
        var t = c.A.Str("type");
        var pw = c.A.Str("pw");
        var alg = c.A.Keywords.FirstOrDefault(k => k is "md5" or "scrypt" or "sha256");
        if (t is "5" or "8" or "9")
        {
            if (!ValidHash(t, pw)) { c.Wl($"ERROR: The secret you entered is not a valid encrypted secret.\nTo enter an UNENCRYPTED secret, do not specify type {t} encryption.\n\nWhen you properly enter an UNENCRYPTED secret, it will be encrypted."); c.ConfigChanged = false; return; }
            c.Cfg.EnableSecretType = t; c.Cfg.EnableSecretHash = pw; return;
        }
        (c.Cfg.EnableSecretType, c.Cfg.EnableSecretHash) = HashFor(alg, pw);
    }

    static (string Type, string Hash) HashFor(string alg, string pw) => alg switch
    {
        "md5" => ("5", CiscoPassword.Hash5(pw)),
        "sha256" => ("8", CiscoPassword.Hash8(pw)),
        _ => ("9", CiscoPassword.Hash9(pw))
    };

    static bool ValidHash(string t, string h) => t switch
    {
        "5" => Regex.IsMatch(h, @"^\$1\$[^$]{1,8}\$[./0-9A-Za-z]{22}$"),
        "8" => Regex.IsMatch(h, @"^\$8\$[./0-9A-Za-z]{14}\$[./0-9A-Za-z]{43}$"),
        "9" => Regex.IsMatch(h, @"^\$9\$[./0-9A-Za-z]{14}\$[./0-9A-Za-z]{43}$"),
        _ => true
    };

    static void SetUser(CmdCtx c)
    {
        var name = c.A.Str("name");
        if (c.No)
        {
            if (!c.Cfg.Users.ContainsKey(name)) { c.Wl($"% User {name} not found"); c.ConfigChanged = false; return; }
            c.S.Ask("This operation will remove all username related configurations with same name.Do you want to continue? [confirm]", a =>
            {
                if (a.Trim().Length == 0 || a.Trim().StartsWith("y", StringComparison.OrdinalIgnoreCase)) c.Cfg.Users.Remove(name);
                return "";
            }, confirm: true);
            return;
        }
        var u = new UserCfg { Name = name, Privilege = c.A.IntOpt("priv") ?? 1, PrivSet = c.A.HasArg("priv") };
        if (c.A.HasArg("pw"))
        {
            var t = c.A.Str("type");
            if (t is "5" or "8" or "9")
            {
                if (!ValidHash(t, c.A.Str("pw"))) { c.Wl($"ERROR: The secret you entered is not a valid encrypted secret.\nTo enter an UNENCRYPTED secret, do not specify type {t} encryption.\n\nWhen you properly enter an UNENCRYPTED secret, it will be encrypted."); c.ConfigChanged = false; return; }
                u.SecretType = t; u.Hash = c.A.Str("pw");
            }
            else (u.SecretType, u.Hash) = HashFor(null, c.A.Str("pw"));
            u.IsSecret = true;
        }
        else if (c.A.HasArg("apw"))
        {
            (u.SecretType, u.Hash) = HashFor(c.A.Keywords.First(k => k is "md5" or "scrypt" or "sha256"), c.A.Str("apw"));
            u.IsSecret = true;
        }
        else
        {
            var pt = c.A.Str("ptype");
            u.SecretType = pt == "7" ? "7" : "0";
            u.Hash = c.A.Str("ppw");
            if (pt == "7" && CiscoPassword.Decode7(u.Hash) == null) { c.Wl("Invalid encrypted password"); c.ConfigChanged = false; return; }
            u.IsSecret = false;
            c.Wl($"WARNING: Command has been added to the configuration using a type {(pt == "7" ? 7 : 0)} password. However, type {(pt == "7" ? 7 : 0)} passwords will soon be deprecated. Migrate to a supported password type");
        }
        c.Cfg.Users[name] = u;
    }

    static void SetStatic(CmdCtx c)
    {
        var net = c.A.Ip("net"); var mask = c.A.Ip("mask");
        if (mask.MaskLen() < 0) { c.Wl("%Inconsistent address and mask"); c.ConfigChanged = false; return; }
        if ((net.V & ~mask.V) != 0) { c.Wl("%Inconsistent address and mask"); c.ConfigChanged = false; return; }
        var r = new StaticRoute
        {
            P = Pfx.FromMask(net, mask),
            Nh = c.A.IpOpt("nh") ?? c.A.IpOpt("nh2"),
            Iface = c.A.If("if")?.Canonical,
            Ad = c.A.IntOpt("ad") ?? 1,
            Tag = c.A.IntOpt("tag"),
            Name = c.A.Str("name"),
            Permanent = c.A.Has("permanent"),
            Track = c.A.IntOpt("track"),
            Vrf = c.A.Str("vrf")
        };
        if (r.Iface != null && c.A.If("if").Existing == null) { c.Wl("%Invalid interface"); c.ConfigChanged = false; return; }
        if (c.No)
        {
            int n = c.Cfg.StaticRoutes.RemoveAll(s => s.P == r.P && s.Vrf == r.Vrf && (r.Nh == null && r.Iface == null || s.Nh == r.Nh && s.Iface == r.Iface));
            if (n == 0) { c.Wl("%No matching route to delete"); c.ConfigChanged = false; }
            return;
        }
        if (r.Nh != null && c.Dev.Live.Any(i => i.OwnsIp(r.Nh.Value) && i.Vrf == (r.Vrf ?? ""))) { c.Wl("%Invalid next hop address (it's this router)"); c.ConfigChanged = false; return; }
        c.Cfg.StaticRoutes.RemoveAll(s => s.Key == r.Key);
        c.Cfg.StaticRoutes.Add(r);
    }

    static void GenRsa(CmdCtx c)
    {
        if (c.Dev.Cfg.Hostname == null) { c.Wl("% Please define a hostname other than Router."); c.ConfigChanged = false; return; }
        if (c.Cfg.DomainName == null) { c.Wl("% Please define a domain-name first."); c.ConfigChanged = false; return; }
        void Gen(int bits, System.Text.StringBuilder sb)
        {
            sb.Append($"The name for the keys will be: {c.Dev.Fqdn}\n\n");
            sb.Append($"% The key modulus size is {bits} bits\n");
            sb.Append($"% Generating {bits} bit RSA keys, keys will be non-exportable...\n");
            sb.Append($"[OK] (elapsed time was {(bits >= 2048 ? 1 : 0)} seconds)\n\n");
            bool had = c.Cfg.RsaModulus != null;
            c.Cfg.RsaModulus = bits;
            if (!had) c.Net.Syslog(c.Dev, "SSH-5-ENABLED", "SSH 2.0 has been enabled", $"{c.Dev.Hostname}: RSA 鍵を作成したので SSH サーバーが有効になりました", "SEC");
            c.Net.Touch();
        }
        if (c.A.IntOpt("m") is int m)
        {
            if (c.Cfg.RsaModulus != null)
            {
                c.S.Ask($"% You already have RSA keys defined named {c.Dev.Fqdn}.\n% Do you really want to replace them? [yes/no]: ", a =>
                {
                    if (!a.Trim().StartsWith("y", StringComparison.OrdinalIgnoreCase)) return "";
                    var sb = new System.Text.StringBuilder(); Gen(m, sb); return sb.ToString();
                });
                return;
            }
            var s0 = new System.Text.StringBuilder(); Gen(m, s0); c.W(s0.ToString());
            return;
        }
        c.W($"The name for the keys will be: {c.Dev.Fqdn}\nChoose the size of the key modulus in the range of 512 to 4096 for your\n  General Purpose Keys. Choosing a key modulus greater than 512 may take\n  a few minutes.\n\n");
        c.S.Ask("How many bits in the modulus [2048]: ", a =>
        {
            int bits = int.TryParse(a.Trim(), out var b) ? b : 2048;
            if (bits < 512 || bits > 4096) return "% Invalid modulus\n";
            var sb = new System.Text.StringBuilder(); Gen(bits, sb);
            var s = sb.ToString();
            return s[(s.IndexOf("% Generating", StringComparison.Ordinal))..];
        });
    }

    static void Banner(CmdCtx c)
    {
        var kind = c.A.Keywords[1];
        var text = c.A.Str("text");
        char delim = text[0];
        string body;
        // running-config では Ctrl+C の区切り文字が「^C」と表示される。貼り付けた「^C」も区切りとして扱う
        bool caretC = text.StartsWith("^C");
        var rest = caretC ? text[2..] : text[1..];
        if (caretC) delim = '';
        int end = caretC ? rest.IndexOf("^C", StringComparison.Ordinal) : rest.IndexOf(delim);
        void Store(string b)
        {
            switch (kind) { case "motd": c.Cfg.BannerMotd = b; break; case "login": c.Cfg.BannerLogin = b; break; default: c.Cfg.BannerExec = b; break; }
            c.Cfg.BannerDelim = delim == 'c' || delim == 'C' || delim == '' ? '^' : delim;
        }
        if (end >= 0) { body = rest[..end]; Store(body); return; }
        // 複数行: 区切り文字が出るまで入力を受け付ける
        var sb = new System.Text.StringBuilder(rest.Length > 0 ? rest + "\n" : "");
        c.W($"Enter TEXT message.  End with the character '{(caretC ? "^C" : delim.ToString())}'.\n");
        Func<string, string> more = null;
        more = line =>
        {
            int e = caretC ? line.IndexOf("^C", StringComparison.Ordinal) : line.IndexOf(delim);
            if (e >= 0)
            {
                sb.Append(line[..e]);
                var s = sb.ToString();
                if (s.EndsWith("\n")) s = s[..^1];
                Store(s);
                c.Dev.ConfigDirty = true;
                return "";
            }
            sb.Append(line).Append('\n');
            c.S.Ask("", more);
            return "";
        };
        c.S.Ask("", more);
    }

    static void StpPriority(CmdCtx c, int p)
    {
        if (!c.No && p % 4096 != 0)
        {
            c.Wl("% Bridge Priority must be in increments of 4096.\n% Allowed values are:\n  0     4096  8192  12288 16384 20480 24576 28672\n  32768 36864 40960 45056 49152 53248 57344 61440");
            c.ConfigChanged = false;
            return;
        }
        foreach (var v in c.A.Vlans("v").Items())
        {
            if (c.No) c.Cfg.StpPriority.Remove(v); else c.Cfg.StpPriority[v] = p;
        }
    }

    static void StpRoot(CmdCtx c)
    {
        foreach (var v in c.A.Vlans("v").Items())
        {
            if (c.No) { c.Cfg.StpPriority.Remove(v); continue; }
            if (c.A.Has("secondary")) { c.Cfg.StpPriority[v] = 28672; continue; }
            // 現在のルートより小さくする(24576、既に小さいルートがあればそれ未満の 4096 の倍数)
            int cur = c.Net.CurrentRootPriority(c.Dev, v);
            int p = 24576;
            if (cur <= 24576 && !c.Net.IsRootBridge(c.Dev, v)) p = Math.Max(0, (cur - 4096) / 4096 * 4096);
            c.Cfg.StpPriority[v] = p;
        }
    }

    static void VlanCmd(CmdCtx c)
    {
        var vs = c.A.Vlans("v");
        if (c.No)
        {
            foreach (var v in vs.Items())
            {
                if (v == 1) { c.Wl("%Default VLAN 1 may not be deleted."); continue; }
                if (v >= 1002 && v <= 1005) { c.Wl($"%Default VLAN {v} may not be deleted."); continue; }
                if (c.Cfg.VtpMode == "client") { c.Wl("VTP VLAN configuration not allowed when device is in CLIENT mode."); continue; }
                c.Cfg.Vlans.Remove(v);
            }
            c.Net.BumpVtp(c.Dev);
            return;
        }
        if (c.Cfg.VtpMode == "client") { c.Wl("VTP VLAN configuration not allowed when device is in CLIENT mode."); c.ConfigChanged = false; return; }
        if (!c.Dev.P.IsSwitch) { c.Wl("% Invalid input detected"); return; }
        c.S.VlanCtx = vs.Items().ToList();
        foreach (var v in c.S.VlanCtx)
            if (!c.Cfg.Vlans.ContainsKey(v)) c.Cfg.Vlans[v] = new VlanCfg { Id = v };
        c.S.Mode = "vlan";
        c.Net.BumpVtp(c.Dev);
    }

    // ---------- インターフェースの選択 ----------
    static void EnterIface(CmdCtx c)
    {
        var r = c.A.If("if");
        var i = r.Existing;
        if (i == null)
        {
            if (r.Sub != null)
            {
                var parent = c.Dev.Ifaces.First(x => !x.IsSub && x.Type == r.Type && x.Num == r.BaseNum);
                i = c.Dev.CreateSub(parent, r.Sub.Value);
            }
            else if (r.Type.Creatable)
            {
                if (r.Type.Kind == IfKind.Svi && !c.Dev.P.IsSwitch) { c.Wl("% Invalid input detected"); return; }
                i = c.Dev.GetOrCreate(r.Type, r.Num);
                if (r.Type.Kind == IfKind.PortChannel) i.Cfg.Switchport = c.Dev.P.IsSwitch ? null : false;
                if (r.Type.Kind == IfKind.Svi && c.Net.Loading == false) { }
            }
            else { c.Wl("% Invalid input detected"); return; }
            c.Net.Touch();
        }
        c.S.Ifs = new List<Iface> { i };
        c.S.Mode = i.IsSub ? "subif" : "if";
        // 設定ファイルの interface ブロックに shutdown が書かれていなければ有効(IOS の読み込み規則)
        if (c.S.LoadingConfig) i.Cfg.Shutdown = false;
        c.ConfigChanged = i.Kind is IfKind.Loopback or IfKind.Svi or IfKind.PortChannel or IfKind.Tunnel or IfKind.SubIf && r.Existing == null;
    }

    static void EnterIfRange(CmdCtx c)
    {
        var text = c.A.Str("r");
        var list = new List<Iface>();
        foreach (var part in text.Split(','))
        {
            var p = part.Trim();
            if (p.Length == 0) { c.Wl("% Invalid input detected"); return; }
            var m = Regex.Match(p, @"^([A-Za-z\-]+)\s*((?:\d+/)*)(\d+)\s*(?:-\s*(\d+))?$");
            if (!m.Success) { c.Wl("% Invalid input detected"); return; }
            var type = m.Groups[1].Value;
            var types = c.S.UsableTypes().Where(t => t.Full.StartsWith(type, StringComparison.OrdinalIgnoreCase)).ToList();
            if (types.Count != 1) { c.Wl("% Invalid input detected"); return; }
            var t = types[0];
            var prefix = m.Groups[2].Value;
            int from = int.Parse(m.Groups[3].Value);
            int to = m.Groups[4].Success ? int.Parse(m.Groups[4].Value) : from;
            if (to < from) { c.Wl("% Invalid input detected"); return; }
            for (int n = from; n <= to; n++)
            {
                var r = c.S.ResolveIface(t, prefix + n);
                if (r == null) { c.Wl($"% Command rejected: range {p} contains an invalid interface"); return; }
                var i = r.Existing;
                if (i == null)
                {
                    if (t.Kind == IfKind.Svi) i = c.Dev.GetOrCreate(t, (prefix + n));
                    else if (t.Kind is IfKind.Loopback or IfKind.PortChannel) i = c.Dev.GetOrCreate(t, (prefix + n));
                    else { c.Wl("% Invalid input detected"); return; }
                }
                list.Add(i);
            }
        }
        c.S.Ifs = list;
        c.S.IfRangeText = text;
        c.S.Mode = "if-range";
        c.ConfigChanged = false;
    }

    static void DeleteIface(CmdCtx c)
    {
        var r = c.A.If("if");
        var i = r.Existing;
        if (i == null) { c.Wl("% Invalid input detected"); return; }
        if (i.IsPhysical && !i.IsSub) { c.Wl("% Removal of physical interfaces is not permitted"); c.ConfigChanged = false; return; }
        if (i.Kind == IfKind.Svi && i.Num == "1") { c.Wl("% Vlan1 interface can not be deleted"); c.ConfigChanged = false; return; }
        if (i.Kind == IfKind.PortChannel)
            foreach (var m in c.Dev.Live.Where(x => x.Cfg.ChannelGroup?.ToString() == i.Num)) { m.Cfg.ChannelGroup = null; m.Cfg.ChannelMode = ChMode.None; }
        i.Exists = false;
        c.Net.Touch();
    }

    static void DefaultIface(CmdCtx c)
    {
        var i = c.A.If("if").Existing;
        if (i == null) { c.Wl("% Invalid input detected"); return; }
        var keepVrf = i.Kind == IfKind.Mgmt ? i.Cfg.Vrf : null;
        c.Dev.ResetIface(i);
        if (keepVrf != null) { i.Cfg.Vrf = keepVrf; i.Cfg.Switchport = false; }
        c.Wl($"Interface {i.Name} set to default configuration");
    }
}
