using System.Text.RegularExpressions;

namespace CiscoSim.Engine;

/// <summary>ASA のコマンド定義(モードごとの構文木)。</summary>
public static partial class IosCli
{
    public static readonly Dictionary<string, Grammar> AsaGrammars = new();
    static Grammar A(string m) => AsaGrammars[m];
    static readonly string[] AsaCfgModes = { "config", "if", "obj", "objgrp", "svcgrp", "cmap", "pmap", "pmap-c", "dnsgrp" };

    static void BuildAsa()
    {
        foreach (var m in new[] { "user", "priv" }.Concat(AsaCfgModes)) AsaGrammars[m] = new Grammar("asa-" + m);
        BuildAsaExec();
        AsaShow.Register(A("priv"), A("user"));
        BuildAsaGlobal();
        BuildAsaIface();
        BuildAsaObjects();
        foreach (var m in AsaCfgModes)
        {
            var g = A(m);
            g.Add("exit", c => { c.S.Exit(); c.ConfigChanged = false; });
            g.Add("end", c => { c.S.EndConfig(); c.ConfigChanged = false; });
            g.H("exit", "Exit from the current mode");
            g.H("end", "Exit from configure mode");
            g.H("no", "Negate a command or set its defaults");
        }
    }

    // ============================ EXEC ============================
    static void BuildAsaExec()
    {
        var u = A("user"); var p = A("priv");
        u.Add("enable [<0-15>]", c => c.S.AsaEnable(c));
        u.H("enable", "Turn on privileged commands");
        p.Add("disable", c => { c.S.Priv = 1; c.S.Mode = "user"; });
        p.H("disable", "Exit from privileged mode");
        foreach (var g in new[] { u, p })
        {
            g.Add("exit", c => c.S.AsaLogout(c));
            g.Add("quit", c => c.S.AsaLogout(c));
            g.Add("logout", c => c.S.AsaLogout(c));
            g.H("exit", "Exit from the EXEC");
            g.H("quit", "Exit from the EXEC");
            g.H("logout", "Exit from the EXEC");
            g.Add("terminal pager [lines] <0-2147483647>:n", c => c.T.TermLength = c.A.Int("n"));
            g.H("terminal", "Set terminal line parameters");
            g.Add("ping [WORD:ifn] {A.B.C.D:dst|WORD:host} [repeat <1-2147483647>:rep] [size <28-65535>:size] [timeout <0-3600>:to]", AsaExec.Ping);
            g.Add("ping tcp [WORD:ifn] A.B.C.D:dst <1-65535>:port [source A.B.C.D:src [<1-65535>:sport]]", AsaExec.PingTcp);
            g.H("ping", "Send echo messages");
            g.H("ping tcp", "TCP ping");
            g.Add("traceroute {A.B.C.D:dst|WORD:host}", AsaExec.Trace);
            g.H("traceroute", "Trace route to destination");
        }
        p.Add("configure terminal", c =>
        {
            c.S.Mode = "config";
            c.ConfigChanged = false;
        });
        p.H("configure", "Configure using various methods");
        p.H("configure terminal", "Configure using terminal/console");
        p.Add("copy [/noconfirm] running-config startup-config", c =>
        {
            if (c.A.Has("/noconfirm")) { c.W(AsaExec.WriteMem(c)); return; }
            c.S.Ask("\nSource filename [running-config]? ", _ => { c.S.Ask("Destination filename [startup-config]? ", _ => AsaExec.WriteMem(c)); return ""; });
        });
        p.Add("write memory", c => c.W(AsaExec.WriteMem(c)));
        p.Add("write terminal", c => c.W(AsaRun.Render(c.Dev)));
        p.Add("write erase", c => c.S.Ask("Erase configuration in flash memory? [confirm]", _ => { c.Dev.StartupText = null; return "[OK]\n"; }, confirm: true));
        p.H("copy", "Copy from one file to another");
        p.H("write", "Write config to net, flash, or terminal, or erase flash");
        p.H("write memory", "Save active configuration to the flash");
        p.Add("reload [noconfirm]", c =>
        {
            Func<string, string> go = a =>
            {
                if (a.Trim().Length > 0 && !a.Trim().StartsWith("y", StringComparison.OrdinalIgnoreCase) && !a.Trim().StartsWith("c", StringComparison.OrdinalIgnoreCase)) return "";
                return c.Net.Reload(c.Dev, "Reload Command");
            };
            if (c.A.Has("noconfirm")) { c.W(go("")); return; }
            if (c.Dev.ConfigDirty)
                c.S.Ask("System config has been modified. Save? [Y]es/[N]o: ", a =>
                {
                    var pre = a.Trim().StartsWith("y", StringComparison.OrdinalIgnoreCase) || a.Trim().Length == 0 ? AsaExec.WriteMem(c) : "";
                    c.S.Ask("Proceed with reload? [confirm]", go, confirm: true);
                    return pre;
                });
            else c.S.Ask("Proceed with reload? [confirm]", go, confirm: true);
        });
        p.H("reload", "Halt and reload system");
        p.Add("clear xlate", c => { c.Dev.St.Conns.Clear(); c.Dev.St.Nat.Clear(); });
        p.Add("clear conn [address A.B.C.D:ip]", c => c.Dev.St.Conns.RemoveAll(x => !c.A.HasArg("ip") || x.Src == c.A.Ip("ip") || x.Dst == c.A.Ip("ip")));
        p.Add("clear access-list [WORD:name] counters", c =>
        {
            foreach (var a in c.Cfg.Acls.Values.Where(a => !c.A.HasArg("name") || a.Name == c.A.Str("name")))
                foreach (var e in a.Entries) e.Hits = 0;
        });
        p.Add("clear logging buffer", c => c.Dev.St.Log.Clear());
        p.H("clear", "Reset functions");
        p.H("clear xlate", "Clear current translation objects");
        p.H("clear conn", "Clear connections");
        p.H("clear access-list", "Clear access list counters");
        p.Add("packet-tracer input WORD:ifn icmp A.B.C.D:src <0-255>:type <0-255>:code A.B.C.D:dst [detailed]", AsaExec.PacketTracer);
        p.Add("packet-tracer input WORD:ifn {tcp|udp}:proto A.B.C.D:src <0-65535>:sport A.B.C.D:dst {<0-65535>:dport|WORD:dportn} [detailed]", AsaExec.PacketTracer);
        p.H("packet-tracer", "Trace packets in data path");
        p.H("packet-tracer input", "Input interface");
        p.H("packet-tracer input WORD", "Input interface name");
        p.H("packet-tracer input WORD icmp", "Enter this keyword for ICMP");
        p.H("packet-tracer input WORD tcp", "Enter this keyword for TCP");
        p.H("packet-tracer input WORD udp", "Enter this keyword for UDP");
    }

    // ============================ グローバル設定 ============================
    static void BuildAsaGlobal()
    {
        var g = A("config");
        g.Cfg("hostname WORD:h", c => c.Cfg.Hostname = c.No ? null : c.A.Str("h"), noPattern: "hostname");
        g.H("hostname", "Change host name of the system");
        g.Cfg("domain-name WORD:d", c => c.Cfg.DomainName = c.No ? null : c.A.Str("d"), noPattern: "domain-name");
        g.H("domain-name", "Change domain name of the system");
        g.Cfg("enable password WORD:pw [level <0-15>] [{pbkdf2|encrypted}:enc]", c =>
        {
            var asa = c.Cfg.Asa;
            if (c.No) { asa.EnablePasswordHash = null; return; }
            var pw = c.A.Str("pw");
            asa.EnablePasswordHash = c.A.Str("enc") == "pbkdf2" ? pw : CiscoPassword.AsaPbkdf2(pw);
        }, noPattern: "enable password");
        g.H("enable", "Configure password for the enable command");
        g.Cfg("username WORD:u password WORD:pw [{pbkdf2|encrypted|nt-encrypted}:enc] [privilege <0-15>:priv]", c =>
        {
            var n = c.A.Str("u");
            if (c.No) { c.Cfg.Users.Remove(n); return; }
            var pw = c.A.Str("pw");
            if (!c.Cfg.Users.TryGetValue(n, out var usr)) c.Cfg.Users[n] = usr = new UserCfg { Name = n };
            usr.SecretType = "pbkdf2";
            usr.Hash = c.A.Str("enc") == "pbkdf2" ? pw : CiscoPassword.AsaPbkdf2(pw);
            usr.Privilege = c.A.IntOpt("priv") ?? 2;
        }, noPattern: "username WORD:u");
        g.H("username", "Configure user authentication local database");
        g.Cfg("aaa authentication {ssh|serial|telnet|http}:kind console LOCAL", c => AsaAaaLine(c, $"aaa authentication {c.A.Str("kind")} console LOCAL"));
        g.Cfg("aaa authorization exec LOCAL [auto-enable]", c => AsaAaaLine(c, "aaa authorization exec LOCAL" + (c.A.Has("auto-enable") ? " auto-enable" : "")), noPattern: "aaa authorization exec");
        g.Cfg("aaa authentication login-history", c => AsaAaaLine(c, "aaa authentication login-history"));
        g.H("aaa", "Enable, disable, or view user authentication, authorization and accounting");

        // 管理アクセス
        g.Cfg("ssh A.B.C.D:net A.B.C.D:mask WORD:ifn", c =>
        {
            var asa = c.Cfg.Asa;
            asa.SshAllow.RemoveAll(x => x.Net == c.A.Ip("net") && x.Mask == c.A.Ip("mask") && x.If == c.A.Str("ifn"));
            if (!c.No) asa.SshAllow.Add((c.A.Ip("net"), c.A.Ip("mask"), c.A.Str("ifn")));
        });
        g.Cfg("ssh timeout <1-60>:t", c => c.Cfg.Asa.SshTimeout = c.No ? 5 : c.A.Int("t"), noPattern: "ssh timeout");
        g.Cfg("ssh version 2", c => c.Cfg.Asa.SshV2 = true);
        g.Add("ssh key-exchange group LINE", c => c.ConfigChanged = false, hidden: true);
        g.Add("ssh stricthostkeycheck", c => c.ConfigChanged = false, hidden: true);
        g.H("ssh", "Configure SSH options");
        g.Cfg("http server enable", c => c.Cfg.Asa.HttpServer = !c.No);
        g.Cfg("http A.B.C.D:net A.B.C.D:mask WORD:ifn", c =>
        {
            var asa = c.Cfg.Asa;
            asa.HttpAllow.RemoveAll(x => x.Net == c.A.Ip("net") && x.Mask == c.A.Ip("mask") && x.If == c.A.Str("ifn"));
            if (!c.No) asa.HttpAllow.Add((c.A.Ip("net"), c.A.Ip("mask"), c.A.Str("ifn")));
        });
        g.H("http", "Configure http server and https related commands");
        g.Cfg("icmp {permit|deny}:act {any|A.B.C.D:net A.B.C.D:mask} [WORD:type] WORD:ifn", c =>
        {
            var line = c.Line.Trim();
            if (line.StartsWith("no ")) line = line[3..];
            var rule = line["icmp ".Length..];
            var ifn = rule.Split(' ').Last();
            rule = rule[..rule.LastIndexOf(' ')];
            var list = c.Cfg.Asa.IcmpRules;
            list.RemoveAll(x => x.Rule == rule && x.If == ifn);
            if (!c.No) list.Add((rule, ifn));
        });
        g.Add("icmp unreachable rate-limit <1-100> burst-size <1-10>", c => c.ConfigChanged = false, hidden: true);
        g.H("icmp", "Configure access rules for ICMP traffic to ASA interfaces");
        g.Cfg("same-security-traffic permit {inter-interface|intra-interface}", c =>
        {
            if (c.A.Has("inter-interface")) c.Cfg.Asa.SameSecurityInter = !c.No; else c.Cfg.Asa.SameSecurityIntra = !c.No;
        });
        g.H("same-security-traffic", "Enable same security level interfaces to communicate");
        g.Cfg("mtu WORD:ifn <64-9198>:m", c => { if (c.No) c.Cfg.Asa.Mtu.Remove(c.A.Str("ifn")); else c.Cfg.Asa.Mtu[c.A.Str("ifn")] = c.A.Int("m"); });
        g.H("mtu", "Specify MTU(Maximum Transmission Unit) for an interface");

        // 経路
        g.Cfg("route WORD:ifn A.B.C.D:net A.B.C.D:mask A.B.C.D:gw [<1-255>:metric] [track <1-1000>:tr]", c =>
        {
            var ifn = c.A.Str("ifn");
            if (!c.No && !c.Dev.Live.Any(i => i.Cfg.Nameif == ifn)) { c.Wl($"ERROR: % Invalid interface name"); c.ConfigChanged = false; return; }
            var p = Pfx.FromMask(c.A.Ip("net"), c.A.Ip("mask"));
            var r = new StaticRoute { P = p, Nh = c.A.Ip("gw"), Ad = c.A.IntOpt("metric") ?? 1, AsaIfName = ifn, Track = c.A.IntOpt("tr") };
            c.Cfg.StaticRoutes.RemoveAll(x => x.AsaIfName == ifn && x.P == p && x.Nh == r.Nh);
            if (!c.No) c.Cfg.StaticRoutes.Add(r);
        }, noPattern: "route WORD:ifn A.B.C.D:net A.B.C.D:mask A.B.C.D:gw [<1-255>:metric]");
        g.H("route", "Configure a static route for an interface");
        g.H("route WORD", "Name of the interface");

        // ACL
        g.Add("access-list WORD:name [line <1-99999>:line] extended {permit|deny}:act LINE:rest", AsaAce);
        g.Add("no access-list WORD:name [line <1-99999>:line] extended {permit|deny}:act LINE:rest", AsaAce);
        g.Add("access-list WORD:name [line <1-99999>:line] remark LINE:rem", c =>
        {
            if (!c.Cfg.Acls.TryGetValue(c.A.Str("name"), out var acl)) c.Cfg.Acls[c.A.Str("name")] = acl = new Acl { Name = c.A.Str("name"), Extended = true, AsaType = "extended" };
            var e = new Ace { Action = "remark", Remark = c.A.Str("rem") };
            if (c.A.IntOpt("line") is int ln && ln <= acl.Entries.Count) acl.Entries.Insert(ln - 1, e); else acl.Entries.Add(e);
            AsaRenumber(acl);
        });
        g.Add("no access-list WORD:name", c => { c.Cfg.Acls.Remove(c.A.Str("name")); c.Cfg.Asa.AccessGroups.RemoveAll(x => x.Acl == c.A.Str("name")); });
        g.H("access-list", "Configure an access control element");
        g.H("access-list WORD", "Access list identifier");
        g.H("access-list WORD extended", "Configure access policy for IP traffic through the system");
        g.H("access-list WORD remark", "Specify a comment (remark) for the access-list after this keyword");
        g.H("access-list WORD line", "Use this to specify line number at which ACE should be entered");
        g.Cfg("access-group WORD:acl {in|out}:dir interface WORD:ifn", c =>
        {
            var list = c.Cfg.Asa.AccessGroups;
            list.RemoveAll(x => x.If == c.A.Str("ifn") && x.Dir == c.A.Str("dir"));
            if (c.No) return;
            if (!c.Cfg.Acls.ContainsKey(c.A.Str("acl"))) { c.Wl($"ERROR: access-list <{c.A.Str("acl")}> does not exist"); c.ConfigChanged = false; return; }
            list.Add((c.A.Str("acl"), c.A.Str("dir"), c.A.Str("ifn")));
        }, noPattern: "access-group WORD:acl {in|out}:dir interface WORD:ifn");
        g.Cfg("access-group WORD:acl global", c =>
        {
            var list = c.Cfg.Asa.AccessGroups;
            list.RemoveAll(x => x.If == "global");
            if (!c.No) list.Add((c.A.Str("acl"), "in", "global"));
        });
        g.H("access-group", "Bind an access-list to an interface to filter traffic");

        // ロギング・DNS・NTP・時刻
        g.Cfg("logging enable", c => c.Cfg.Asa.LoggingEnable = !c.No);
        g.Cfg("logging timestamp", c => c.Cfg.Asa.LoggingTimestamp = !c.No);
        g.Cfg("logging buffered WORD:lvl", c => c.Cfg.Asa.LoggingBuffered = c.No ? null : c.A.Str("lvl"), noPattern: "logging buffered");
        g.Cfg("logging console WORD:lvl", c => c.Cfg.Asa.LoggingConsole = c.No ? null : c.A.Str("lvl"), noPattern: "logging console");
        g.Cfg("logging trap WORD:lvl", c => c.Cfg.LoggingTrapLevel = c.No ? null : c.A.Str("lvl"), noPattern: "logging trap");
        g.Cfg("logging host WORD:ifn A.B.C.D:h", c =>
        {
            var list = c.Cfg.Asa.LoggingHosts;
            list.RemoveAll(x => x.Ip == c.A.Ip("h"));
            if (!c.No) list.Add((c.A.Str("ifn"), c.A.Ip("h")));
        });
        g.H("logging", "Configure logging levels, recipients and other options");
        g.Cfg("dns domain-lookup WORD:ifn", c => c.Cfg.Asa.DnsLookupInside = !c.No);
        g.Add("dns server-group WORD", c => { c.S.Mode = "dnsgrp"; c.ConfigChanged = false; });
        A("dnsgrp").Cfg("name-server A.B.C.D:s [WORD]", c => { c.Cfg.NameServers.Remove(c.A.Ip("s")); if (!c.No) c.Cfg.NameServers.Add(c.A.Ip("s")); });
        A("dnsgrp").Cfg("domain-name WORD:d", c => c.Cfg.Asa.DomainName = c.No ? null : c.A.Str("d"), noPattern: "domain-name");
        g.H("dns", "Configure DNS (Domain Name System)");
        g.Cfg("ntp server A.B.C.D:s [source WORD:ifn] [prefer]", c =>
        {
            c.Cfg.NtpServers.RemoveAll(x => x.Ip == c.A.Ip("s"));
            if (!c.No) c.Cfg.NtpServers.Add((c.A.Ip("s"), c.A.Has("prefer"), c.A.Str("ifn")));
        }, noPattern: "ntp server A.B.C.D:s");
        g.H("ntp", "Configure NTP");
        g.Cfg("clock timezone WORD:tz <-23-23>:h [<0-59>:m]", c => { c.Cfg.TzName = c.No ? null : c.A.Str("tz"); c.Cfg.TzHours = c.No ? 0 : c.A.Int("h"); c.Cfg.TzMins = c.No ? 0 : c.A.IntOpt("m") ?? 0; }, noPattern: "clock timezone");
        g.Cfg("pager lines <0-2147483647>:n", c => c.Cfg.Asa.PagerLines = c.No ? 24 : c.A.Int("n"), noPattern: "pager");
        g.Cfg("crypto key generate rsa [general-keys] [modulus <512-4096>:m] [noconfirm]", c => c.Cfg.RsaModulus = c.A.IntOpt("m") ?? 2048);

        // モジュラー・ポリシー(inspect)
        g.Add("class-map WORD:n", c => { c.S.Mode = "cmap"; c.ConfigChanged = false; });
        A("cmap").Add("match {default-inspection-traffic|any}", c => c.ConfigChanged = false);
        g.Add("policy-map WORD:n", c => { c.S.Mode = "pmap"; c.ConfigChanged = false; });
        g.Add("policy-map type inspect dns WORD", c => c.ConfigChanged = false, hidden: true);
        A("pmap").Add("class WORD:n", c => { c.S.Mode = "pmap-c"; c.ConfigChanged = false; });
        A("pmap-c").Cfg("inspect LINE:what", c =>
        {
            var w = c.A.Str("what").Trim();
            var key = Regex.Replace(w, @"\s+_default_\S+$", "").Replace(" preset_dns_map", " preset_dns_map");
            var list = c.Cfg.Asa.Inspect;
            list.RemoveAll(x => x == key || x.Split(' ')[0] == key.Split(' ')[0] && key.Split(' ').Length == 1 && x.Split(' ').Length == 1);
            if (!c.No) list.Add(key);
        }, noPattern: "inspect LINE:what");
        A("pmap-c").H("inspect", "Protocol inspection services");
        g.Add("service-policy WORD global", c => c.ConfigChanged = false);
        g.H("class-map", "Configure MPF traffic class");
        g.H("policy-map", "Configure MPF policy");
        g.H("service-policy", "Configure MPF service policy");

        // 表示されるが模擬しない行
        foreach (var pat in new[] { "names", "ftp mode passive", "arp timeout <60-4294967>", "arp rate-limit <1-32768>", "timeout LINE", "user-identity LINE", "crypto ipsec LINE", "crypto ca LINE",
                                    "telnet timeout <1-1440>", "console timeout <0-60>", "threat-detection LINE", "dynamic-access-policy-record LINE", "prompt LINE", "call-home",
                                    "service-module LINE", "boot system LINE", "license LINE", "parameters", "message-length LINE", "profile LINE", "destination LINE", "snmp-server LINE", "firewall transparent", "asdm LINE" })
            g.Add(pat, c => c.ConfigChanged = false, hidden: true);
        foreach (var pat in new[] { "no mac-address auto", "no arp permit-nonconnected", "no failover", "no failover wait-disable", "no monitor-interface LINE", "no asdm history enable", "no snmp-server LINE",
                                    "no threat-detection LINE", "no call-home LINE", "no tcp-inspection", "no firewall transparent" })
            g.Add(pat, c => c.ConfigChanged = false, hidden: true);

        // インターフェース
        g.Add("interface IFACE:if", c =>
        {
            var i = c.A.If("if").Existing;
            if (i == null) { c.Wl("ERROR: % Invalid interface"); c.ConfigChanged = false; return; }
            c.S.Ifs = new List<Iface> { i };
            c.S.Mode = "if";
            if (c.S.LoadingConfig) i.Cfg.Shutdown = false;
            c.ConfigChanged = false;
        });
        g.H("interface", "Select an interface to configure");
    }

    static void AsaAaaLine(CmdCtx c, string line)
    {
        c.Cfg.AaaLines.RemoveAll(x => x == line || line.StartsWith("aaa authorization exec") && x.StartsWith("aaa authorization exec"));
        if (!c.No) c.Cfg.AaaLines.Add(line);
    }

    static void AsaRenumber(Acl acl)
    {
        int n = 1;
        foreach (var e in acl.Entries) e.Seq = n++;
    }

    /// <summary>ASA の ACE(permit/deny の後ろを手で解釈する)。</summary>
    static void AsaAce(CmdCtx c)
    {
        var name = c.A.Str("name");
        var toks = c.A.Str("rest").Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        int k = 0;
        string Next() => k < toks.Count ? toks[k++] : null;
        string Peek() => k < toks.Count ? toks[k] : null;
        var e = new Ace { Action = c.A.Str("act") };
        var asa = c.Cfg.Asa;
        void Bad() { c.Wl(new string(' ', c.S.BasePrompt.Length + c.Line.Length) + "^\nERROR: % Invalid input detected at '^' marker."); c.ConfigChanged = false; }
        var proto = Next();
        if (proto == null) { c.Wl("ERROR: % Incomplete command"); c.ConfigChanged = false; return; }
        if (proto is "object-group" or "object") { var svc = Next(); e.SvcObj = svc; e.Proto = "ip"; }
        else
        {
            e.Proto = proto.ToLowerInvariant();
            if (e.Proto is not ("ip" or "tcp" or "udp" or "icmp" or "esp" or "gre" or "ospf" or "ah" or "sctp") && !int.TryParse(e.Proto, out _)) { Bad(); return; }
        }
        bool Addr(out WildAddr w, out string obj)
        {
            w = WildAddr.Any; obj = null;
            var t = Next();
            switch (t)
            {
                case null: return false;
                case "any": case "any4": return true;
                case "host": { var h = Next(); if (h == null || !Ip.TryParse(h, out var hi)) return false; w = WildAddr.Host(hi); return true; }
                case "object": case "object-group":
                {
                    var o = Next();
                    if (o == null) return false;
                    if (!asa.Objects.ContainsKey(o) && !asa.Groups.ContainsKey(o)) { c.Wl($"ERROR: specified object {(t == "object" ? "" : "group ")}<{o}> not found"); return false; }
                    obj = o; return true;
                }
                case "interface": { var n = Next(); var i = c.Dev.Live.FirstOrDefault(x => x.Cfg.Nameif == n); if (i?.PrimaryIp == null) return false; w = WildAddr.Host(i.PrimaryIp.Value); return true; }
            }
            if (Ip.TryParse(t, out var ip) && Peek() != null && Ip.TryParse(Peek(), out var m)) { k++; w = new WildAddr(new Ip(ip.V & m.V), new Ip(~m.V)); return true; }
            return false;
        }
        PortOp Port()
        {
            if (Peek() is not ("eq" or "neq" or "lt" or "gt" or "range")) return null;
            var op = Next();
            int P(string s) => int.TryParse(s, out var n) ? n : (e.Proto == "udp" ? AclSyntax.UdpPorts : AclSyntax.TcpPorts).TryGetValue(s ?? "", out var pn) ? pn : AsaPortNames.TryGetValue(s ?? "", out var an) ? an : -1;
            var po = new PortOp { Op = op, P1 = P(Next()) };
            if (op == "range") po.P2 = P(Next());
            return po;
        }
        if (!Addr(out var src, out var so)) { if (!c.Out.ToString().Contains("ERROR")) Bad(); c.ConfigChanged = false; return; }
        e.Src = src; e.SrcObj = so;
        e.SrcPort = e.Proto is "tcp" or "udp" ? Port() : null;
        if (!Addr(out var dst, out var dobj)) { if (!c.Out.ToString().Contains("ERROR")) c.Wl("ERROR: % Incomplete command"); c.ConfigChanged = false; return; }
        e.Dst = dst; e.DstObj = dobj;
        if (e.Proto is "tcp" or "udp") e.DstPort = Port();
        while (k < toks.Count)
        {
            var t = Next();
            if (t == "log") { e.Log = true; while (k < toks.Count) k++; }
            else if (t == "inactive") e.Inactive = true;
            else if (e.Proto == "icmp" && e.IcmpName == null)
            {
                e.IcmpName = t;
                e.IcmpType = t switch { "echo" => 8, "echo-reply" => 0, "unreachable" => 3, "time-exceeded" => 11, _ => int.TryParse(t, out var it) ? it : null };
            }
            else { Bad(); return; }
        }
        if (!c.Cfg.Acls.TryGetValue(name, out var acl)) c.Cfg.Acls[name] = acl = new Acl { Name = name, Extended = true, AsaType = "extended" };
        var text = AsaCli.AceText(e);
        if (c.No)
        {
            acl.Entries.RemoveAll(x => x.Action != "remark" && AsaCli.AceText(x) == text);
            if (acl.Entries.Count == 0) c.Cfg.Acls.Remove(name);
            AsaRenumber(acl);
            return;
        }
        if (acl.Entries.Any(x => x.Action != "remark" && AsaCli.AceText(x) == text)) { c.Wl($"WARNING: <{name}> found duplicate element"); c.ConfigChanged = false; return; }
        if (c.A.IntOpt("line") is int ln && ln <= acl.Entries.Count) acl.Entries.Insert(ln - 1, e); else acl.Entries.Add(e);
        AsaRenumber(acl);
    }

    public static readonly Dictionary<string, int> AsaPortNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["www"] = 80, ["http"] = 80, ["https"] = 443, ["ssh"] = 22, ["telnet"] = 23, ["domain"] = 53, ["ftp"] = 21, ["smtp"] = 25, ["ntp"] = 123, ["snmp"] = 161, ["syslog"] = 514, ["ldap"] = 389, ["ldaps"] = 636, ["rdp"] = 3389, ["bootps"] = 67, ["bootpc"] = 68, ["tftp"] = 69, ["pop3"] = 110, ["imap4"] = 143
    };

    // ============================ インターフェース ============================
    static void BuildAsaIface()
    {
        var g = A("if");
        g.Cfg("nameif WORD:n", c => ForIfs(c, i =>
        {
            if (c.No) { i.Cfg.Nameif = null; i.Cfg.SecurityLevel = null; return; }
            var n = c.A.Str("n");
            var dup = c.Dev.Live.FirstOrDefault(x => x != i && x.Cfg.Nameif == n);
            if (dup != null) { c.Wl($"ERROR: Name \"{n}\" is already in use by {dup.Name}"); return; }
            i.Cfg.Nameif = n;
            if (i.Cfg.SecurityLevel == null)
            {
                i.Cfg.SecurityLevel = n == "inside" ? 100 : 0;
                if (!c.S.LoadingConfig) c.Wl($"INFO: Security level for \"{n}\" set to {i.Cfg.SecurityLevel} by default.");
            }
        }), noPattern: "nameif");
        g.H("nameif", "Assign name to interface");
        g.Cfg("security-level <0-100>:l", c => ForIfs(c, i => i.Cfg.SecurityLevel = c.No ? null : c.A.Int("l")), noPattern: "security-level");
        g.H("security-level", "Specify security level of this interface after this keyword");
        g.Cfg("ip address A.B.C.D:ip A.B.C.D:mask [standby A.B.C.D]", c => ForIfs(c, i =>
        {
            if (c.No) { i.Cfg.IpAddr = null; i.Cfg.IpMask = null; return; }
            var ip = c.A.Ip("ip"); var m = c.A.Ip("mask");
            var ov = c.Dev.Live.FirstOrDefault(x => x != i && x.OnSubnet(ip));
            if (ov != null) { c.Wl($"ERROR: This address conflicts with another interface address"); return; }
            i.Cfg.IpAddr = ip; i.Cfg.IpMask = m;
        }), noPattern: "ip address");
        g.H("ip", "Configure the IP address");
        g.H("ip address", "Configure the IP address");
        g.Cfg("shutdown", c => ForIfs(c, i => i.Cfg.Shutdown = !c.No));
        g.H("shutdown", "Shutdown the selected interface");
        g.Cfg("description LINE:d", c => ForIfs(c, i => i.Cfg.Description = c.No ? null : c.A.Str("d")), noPattern: "description");
        g.H("description", "Interface specific description");
        g.Cfg("management-only", c => ForIfs(c, i => i.Cfg.AsaManagementOnly = !c.No));
        g.Cfg("speed {10|100|1000|10000|auto}", c => ForIfs(c, i => i.Cfg.Speed = c.No ? null : c.A.Keywords.Last()), noPattern: "speed");
        g.Cfg("duplex {full|half|auto}", c => ForIfs(c, i => i.Cfg.Duplex = c.No ? null : c.A.Keywords.Last()), noPattern: "duplex");
    }

    // ============================ オブジェクト ============================
    static void BuildAsaObjects()
    {
        var g = A("config");
        g.Add("object network WORD:n", c =>
        {
            var a = c.Cfg.Asa; var n = c.A.Str("n");
            if (a.Groups.ContainsKey(n)) { c.Wl($"ERROR: {n} is an object-group"); c.ConfigChanged = false; return; }
            if (!a.Objects.TryGetValue(n, out var o)) a.Objects[n] = o = new AsaNetObject { Name = n };
            c.S.ObjCtx = o;
            c.S.Mode = "obj";
            c.ConfigChanged = false;
        });
        g.Add("no object network WORD:n", c =>
        {
            var a = c.Cfg.Asa; var n = c.A.Str("n");
            if (c.Cfg.Acls.Values.Any(acl => acl.Entries.Any(e => e.SrcObj == n || e.DstObj == n))) { c.Wl($"ERROR: unable to delete object ({n}). object is being used."); c.ConfigChanged = false; return; }
            a.Objects.Remove(n);
        });
        g.H("object", "Configure an object");
        g.H("object network", "Specifies a host, subnet or range IP addresses");
        var o = A("obj");
        o.Cfg("host A.B.C.D:h", c => { var x = c.S.ObjCtx; x.Kind = "host"; x.A = c.A.Ip("h"); });
        o.Cfg("subnet A.B.C.D:n A.B.C.D:m", c => { var x = c.S.ObjCtx; x.Kind = "subnet"; x.A = new Ip(c.A.Ip("n").V & c.A.Ip("m").V); x.B = c.A.Ip("m"); });
        o.Cfg("range A.B.C.D:a A.B.C.D:b", c => { var x = c.S.ObjCtx; x.Kind = "range"; x.A = c.A.Ip("a"); x.B = c.A.Ip("b"); });
        o.Cfg("fqdn WORD:f", c => { var x = c.S.ObjCtx; x.Kind = "fqdn"; x.Fqdn = c.A.Str("f"); });
        o.Cfg("description LINE:d", c => c.S.ObjCtx.Description = c.No ? null : c.A.Str("d"), noPattern: "description");
        o.Cfg("nat WORD:ifs {static|dynamic}:type WORD:target [dns]", c =>
        {
            var x = c.S.ObjCtx;
            if (c.No) { x.NatType = null; x.NatReal = x.NatMapped = x.NatTarget = null; return; }
            var m = Regex.Match(c.A.Str("ifs"), @"^\(([^,()]+),([^,()]+)\)$");
            if (!m.Success) { c.Wl(new string(' ', c.S.BasePrompt.Length + 4) + "^\nERROR: % Invalid input detected at '^' marker."); c.ConfigChanged = false; return; }
            x.NatReal = m.Groups[1].Value; x.NatMapped = m.Groups[2].Value;
            x.NatType = c.A.Str("type"); x.NatTarget = c.A.Str("target"); x.NatDns = c.A.Has("dns");
        }, noPattern: "nat [WORD:ifs] [{static|dynamic}:type] [WORD:target]");
        o.H("host", "Enter this keyword to specify a single host object");
        o.H("subnet", "Enter this keyword to specify a subnet");
        o.H("range", "Enter this keyword to specify a range");
        o.H("nat", "Enable NAT on a singleton object");
        o.H("description", "Specify description text");

        g.Add("object-group network WORD:n", c =>
        {
            var a = c.Cfg.Asa; var n = c.A.Str("n");
            if (!a.Groups.TryGetValue(n, out var grp)) a.Groups[n] = grp = new AsaObjectGroup { Name = n, Kind = "network" };
            c.S.GrpCtx = grp; c.S.Mode = "objgrp"; c.ConfigChanged = false;
        });
        g.Add("object-group service WORD:n [{tcp|udp|tcp-udp}:p]", c =>
        {
            var a = c.Cfg.Asa; var n = c.A.Str("n");
            if (!a.Groups.TryGetValue(n, out var grp)) a.Groups[n] = grp = new AsaObjectGroup { Name = n, Kind = "service", Proto = c.A.Str("p") };
            c.S.GrpCtx = grp; c.S.Mode = "svcgrp"; c.ConfigChanged = false;
        });
        g.Add("no object-group {network|service} WORD:n", c => c.Cfg.Asa.Groups.Remove(c.A.Str("n")));
        g.H("object-group", "Create an object group for use in 'access-list', etc");
        var og = A("objgrp");
        og.Cfg("network-object {host A.B.C.D|A.B.C.D A.B.C.D|object WORD}", c =>
        {
            var line = Regex.Replace(c.Line.Trim(), @"^no\s+", "");
            var list = c.S.GrpCtx.Lines;
            list.Remove(line);
            if (!c.No) list.Add(line);
        });
        og.Cfg("group-object WORD:g", c => { var line = "group-object " + c.A.Str("g"); c.S.GrpCtx.Lines.Remove(line); if (!c.No) c.S.GrpCtx.Lines.Add(line); });
        og.Cfg("description LINE:d", c => c.S.GrpCtx.Description = c.No ? null : c.A.Str("d"), noPattern: "description");
        og.H("network-object", "Configure a network object");
        var sg = A("svcgrp");
        sg.Cfg("port-object {eq WORD|range WORD WORD}", c =>
        {
            var line = Regex.Replace(c.Line.Trim(), @"^no\s+", "");
            c.S.GrpCtx.Lines.Remove(line);
            if (!c.No) c.S.GrpCtx.Lines.Add(line);
        });
        sg.Cfg("description LINE:d", c => c.S.GrpCtx.Description = c.No ? null : c.A.Str("d"), noPattern: "description");
    }
}
