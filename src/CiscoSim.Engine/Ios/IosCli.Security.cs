namespace CiscoSim.Engine;

public static partial class IosCli
{
    static readonly string[] OtherProtos = { "ip", "ospf", "gre", "esp", "ahp", "eigrp", "pim" };

    static void BuildSecurity()
    {
        var g = G("config");
        AclSyntax.OnEntry = AclEntry;

        // ---------- 番号付き ACL ----------
        g.Graft("access-list {<1-99>:num|<1300-1999>:num} {permit|deny}:act", AclSyntax.Std);
        foreach (var p in OtherProtos) g.Graft($"access-list {{<100-199>:num|<2000-2699>:num}} {{permit|deny}}:act {p}:proto", AclSyntax.Ip);
        g.Graft("access-list {<100-199>:num|<2000-2699>:num} {permit|deny}:act <0-255>:protonum", AclSyntax.Ip);
        g.Graft("access-list {<100-199>:num|<2000-2699>:num} {permit|deny}:act tcp:proto", AclSyntax.Tcp);
        g.Graft("access-list {<100-199>:num|<2000-2699>:num} {permit|deny}:act udp:proto", AclSyntax.Udp);
        g.Graft("access-list {<100-199>:num|<2000-2699>:num} {permit|deny}:act icmp:proto", AclSyntax.Icmp);
        g.Add("access-list {<1-99>:num|<1300-1999>:num|<100-199>:num|<2000-2699>:num} remark LINE:rm", c =>
        {
            var acl = GetAcl(c.Cfg, c.A.Str("num"), IsExtNum(c.A.Int("num")), numbered: true);
            acl.Entries.Add(new Ace { Seq = acl.NextSeq, Action = "remark", Remark = c.A.Str("rm") });
        });
        g.Add("no access-list {<1-99>:num|<1300-1999>:num|<100-199>:num|<2000-2699>:num}", c => { c.Cfg.Acls.Remove(c.A.Str("num")); c.Net.Touch(); });
        // no access-list 101 permit ... は IOS ではリスト全体を消す
        g.Graft("no access-list {<1-99>:num|<1300-1999>:num} {permit|deny}:act", AclSyntax.Std);
        g.Graft("no access-list {<100-199>:num|<2000-2699>:num} {permit|deny}:act ip:proto", AclSyntax.Ip);
        g.Graft("no access-list {<100-199>:num|<2000-2699>:num} {permit|deny}:act tcp:proto", AclSyntax.Tcp);
        g.Graft("no access-list {<100-199>:num|<2000-2699>:num} {permit|deny}:act udp:proto", AclSyntax.Udp);
        g.Graft("no access-list {<100-199>:num|<2000-2699>:num} {permit|deny}:act icmp:proto", AclSyntax.Icmp);
        g.H("access-list", "Add an access list entry");
        g.H("access-list <1-99>", "IP standard access list");
        g.H("access-list <100-199>", "IP extended access list");
        g.H("access-list <1300-1999>", "IP standard access list (expanded range)");
        g.H("access-list <2000-2699>", "IP extended access list (expanded range)");
        g.H("access-list <1-99> permit", "Specify packets to forward");
        g.H("access-list <1-99> deny", "Specify packets to reject");
        g.H("access-list <1-99> remark", "Access list entry comment");
        g.H("access-list <100-199> permit", "Specify packets to forward");
        g.H("access-list <100-199> deny", "Specify packets to reject");
        foreach (var p in new[] { "permit", "deny" })
        {
            g.H($"access-list <100-199> {p} <0-255>", "An IP protocol number");
            g.H($"access-list <100-199> {p} ip", "Any Internet Protocol");
            g.H($"access-list <100-199> {p} tcp", "Transmission Control Protocol");
            g.H($"access-list <100-199> {p} udp", "User Datagram Protocol");
            g.H($"access-list <100-199> {p} icmp", "Internet Control Message Protocol");
            g.H($"access-list <100-199> {p} ospf", "OSPF routing protocol");
            g.H($"access-list <100-199> {p} gre", "Cisco's GRE tunneling");
            g.H($"access-list <100-199> {p} esp", "Encapsulation Security Payload");
            g.H($"access-list <100-199> {p} ahp", "Authentication Header Protocol");
            g.H($"access-list <100-199> {p} eigrp", "Cisco's EIGRP routing protocol");
            g.H($"access-list <100-199> {p} pim", "Protocol Independent Multicast");
        }

        // ---------- 名前付き ACL ----------
        g.Add("ip access-list {standard|extended}:kind {<1-199>:name|<1300-2699>:name|WORD:name}", c =>
        {
            bool ext = c.A.Has("extended");
            var name = c.A.Str("name");
            if (int.TryParse(name, out var n) && IsExtNum(n) != ext) { c.Wl($"% {name} is not a valid {(ext ? "extended" : "standard")} access-list number"); c.ConfigChanged = false; return; }
            if (c.Cfg.Acls.TryGetValue(name, out var ex) && ex.Extended != ext) { c.Wl($"% A named {(ex.Extended ? "extended" : "standard")} IP access list with this name already exists"); c.ConfigChanged = false; return; }
            c.S.AclCtx = GetAcl(c.Cfg, name, ext, numbered: false);
            c.S.Mode = ext ? "ext-nacl" : "std-nacl";
        });
        g.Add("no ip access-list {standard|extended} {<1-199>:name|<1300-2699>:name|WORD:name}", c => { c.Cfg.Acls.Remove(c.A.Str("name")); c.Net.Touch(); });
        g.H("ip access-list", "Named access list");
        g.H("ip access-list standard", "Standard Access List");
        g.H("ip access-list extended", "Extended Access List");
        g.H("ip access-list standard WORD", "Access-list name");
        g.H("ip access-list extended WORD", "Access-list name");

        var s = G("std-nacl");
        s.Graft("[<1-2147483647>:seq] {permit|deny}:act", AclSyntax.Std);
        s.Add("remark LINE:rm", c => c.S.AclCtx.Entries.Add(new Ace { Seq = c.S.AclCtx.NextSeq, Action = "remark", Remark = c.A.Str("rm") }));
        s.Add("no <1-2147483647>:seq", c => { c.S.AclCtx.Entries.RemoveAll(e => e.Seq == c.A.Int("seq")); c.Net.Touch(); });
        s.Graft("no {permit|deny}:act", AclSyntax.Std);
        s.H("<1-2147483647>", "Sequence Number");
        s.H("permit", "Specify packets to forward");
        s.H("deny", "Specify packets to reject");
        s.H("remark", "Access list entry comment");
        var x = G("ext-nacl");
        foreach (var p in OtherProtos) { x.Graft($"[<1-2147483647>:seq] {{permit|deny}}:act {p}:proto", AclSyntax.Ip); x.Graft($"no {{permit|deny}}:act {p}:proto", AclSyntax.Ip); }
        x.Graft("[<1-2147483647>:seq] {permit|deny}:act <0-255>:protonum", AclSyntax.Ip);
        x.Graft("[<1-2147483647>:seq] {permit|deny}:act tcp:proto", AclSyntax.Tcp);
        x.Graft("[<1-2147483647>:seq] {permit|deny}:act udp:proto", AclSyntax.Udp);
        x.Graft("[<1-2147483647>:seq] {permit|deny}:act icmp:proto", AclSyntax.Icmp);
        x.Graft("no {permit|deny}:act tcp:proto", AclSyntax.Tcp);
        x.Graft("no {permit|deny}:act udp:proto", AclSyntax.Udp);
        x.Graft("no {permit|deny}:act icmp:proto", AclSyntax.Icmp);
        x.Add("remark LINE:rm", c => c.S.AclCtx.Entries.Add(new Ace { Seq = c.S.AclCtx.NextSeq, Action = "remark", Remark = c.A.Str("rm") }));
        x.Add("no <1-2147483647>:seq", c => { c.S.AclCtx.Entries.RemoveAll(e => e.Seq == c.A.Int("seq")); c.Net.Touch(); });
        x.H("<1-2147483647>", "Sequence Number");
        x.H("permit", "Specify packets to forward");
        x.H("deny", "Specify packets to reject");
        x.H("remark", "Access list entry comment");
        foreach (var p in new[] { "permit", "deny" })
        {
            x.H($"{p} ip", "Any Internet Protocol");
            x.H($"{p} tcp", "Transmission Control Protocol");
            x.H($"{p} udp", "User Datagram Protocol");
            x.H($"{p} icmp", "Internet Control Message Protocol");
            x.H($"{p} <0-255>", "An IP protocol number");
            x.H($"{p} ospf", "OSPF routing protocol");
        }

        // ---------- line ----------
        g.Add("line {con|console} 0", c => SelectLines(c, "con", 0, 0));
        g.Add("line vty <0-1869>:a [<1-1869>:b]", c => SelectLines(c, "vty", c.A.Int("a"), c.A.IntOpt("b") ?? c.A.Int("a")));
        g.Add("line aux 0", c => SelectLines(c, "aux", 0, 0));
        g.H("line", "Configure a terminal line");
        g.H("line console", "Primary terminal line");
        g.H("line vty", "Virtual terminal");
        g.H("line vty <0-1869>", "First Line number");
        var l = G("line");
        void LC(string pattern, Action<CmdCtx, LineCfg> a, string noPat = null) => l.Cfg(pattern, c => { foreach (var x in c.S.LineCtx) a(c, x); }, noPat);
        LC("exec-timeout <0-35791>:m [<0-2147483>:s]", (c, x) => { x.ExecTimeoutMin = c.No ? 10 : c.A.Int("m"); x.ExecTimeoutSec = c.No ? 0 : c.A.IntOpt("s") ?? 0; x.ExecTimeoutSet = !c.No; }, "exec-timeout");
        LC("password [{0|7}:t] LINE:pw", (c, x) =>
        {
            if (c.No) { x.Password = null; x.PasswordHash = null; return; }
            if (c.A.Str("t") == "7") { x.Password = CiscoPassword.Decode7(c.A.Str("pw")); }
            else x.Password = c.A.Str("pw");
            x.PasswordHash = null; x.PasswordType = 0;
        }, "password");
        LC("login [{local|authentication WORD:list}]", (c, x) =>
        {
            if (c.No) { x.Login = c.Dev.Cfg.AaaNewModel ? null : "no"; return; }
            if (c.A.Has("local")) { if (c.Dev.Cfg.AaaNewModel) { c.Wl("% Invalid input detected"); return; } x.Login = "local"; }
            else if (c.A.HasArg("list")) { if (!c.Dev.Cfg.AaaNewModel) { c.Wl("% Invalid input detected"); return; } x.Login = "auth:" + c.A.Str("list"); }
            else x.Login = "login";
            if (x.Login == "login" && x.Password == null && x.Kind == "vty" && c.S.LineCtx[0] == x) c.Wl("% Login disabled on line " + (x.From + 2) + ", until 'password' is set");
        }, "login [{local|authentication WORD}]");
        LC("transport input {all|none|ssh|telnet|ssh telnet|telnet ssh}", (c, x) =>
        {
            if (c.No) { x.TransportInput = null; return; }
            var kws = c.A.Keywords.Skip(2).ToList();
            x.TransportInput = kws.Contains("ssh") && kws.Contains("telnet") ? "ssh telnet" : string.Join(" ", kws);
        }, "transport input");
        LC("transport output {all|none|ssh|telnet|ssh telnet}", (c, x) => x.TransportOutput = c.No ? null : string.Join(" ", c.A.Keywords.Skip(2)), "transport output");
        LC("transport preferred none", (c, x) => { });
        LC("access-class {<1-199>:acl|<1300-2699>:acl|WORD:acl} in [vrf-also]", (c, x) => { x.AccessClassIn = c.No ? null : c.A.Str("acl"); x.AccessClassVrfAlso = !c.No && c.A.Has("vrf-also"); }, "access-class [{<1-199>:acl|<1300-2699>:acl|WORD:acl}] in");
        LC("logging synchronous", (c, x) => x.LoggingSync = !c.No);
        LC("privilege level <0-15>:p", (c, x) => x.Privilege = c.No ? null : c.A.Int("p"), "privilege level");
        LC("stopbits {1|1.5|2}", (c, x) => x.Stopbits1 = !c.No && c.A.Has("1"), "stopbits");
        LC("length <0-512>:n", (c, x) => x.Length = c.No ? null : c.A.Int("n"), "length");
        LC("authorization exec WORD:list", (c, x) => x.AuthorizationExec = c.No ? null : c.A.Str("list"), "authorization exec");
        l.H("exec-timeout", "Set the EXEC timeout");
        l.H("exec-timeout <0-35791>", "Timeout in minutes");
        l.H("password", "Set a password");
        l.H("login", "Enable password checking");
        l.H("login local", "Local password checking");
        l.H("login authentication", "Authentication parameters.");
        l.H("transport", "Define transport protocols for line");
        l.H("transport input", "Define which protocols to use when connecting to the terminal server");
        l.H("transport input all", "All protocols");
        l.H("transport input none", "No protocols");
        l.H("transport input ssh", "TCP/IP SSH protocol");
        l.H("transport input telnet", "TCP/IP Telnet protocol");
        l.H("access-class", "Filter connections based on an IP access list");
        l.H("logging", "Modify message logging facilities");
        l.H("logging synchronous", "Synchronized message output");
        l.H("privilege", "Change privilege level for line");

        // ---------- AAA ----------
        g.Cfg("aaa new-model", c =>
        {
            c.Cfg.AaaNewModel = !c.No;
            if (!c.No) foreach (var x in c.Cfg.Lines) if (x.Login is "login" or "local") x.Login = null;
        });
        g.Cfg("aaa authentication login {default|WORD}:list LINE:methods", c => AaaLine(c, "aaa authentication login " + c.A.Str("list")), noPattern: "aaa authentication login {default|WORD}:list");
        g.Cfg("aaa authentication enable default LINE:methods", c => AaaLine(c, "aaa authentication enable default"), noPattern: "aaa authentication enable default");
        g.Cfg("aaa authorization {exec|console|config-commands|network} {default|WORD}:list LINE:methods", c => AaaLine(c, $"aaa authorization {c.A.Keywords[2]} {c.A.Str("list")}"), noPattern: "aaa authorization {exec|console|config-commands|network} {default|WORD}:list");
        g.Cfg("aaa authorization commands <0-15>:lvl {default|WORD}:list LINE:methods", c => AaaLine(c, $"aaa authorization commands {c.A.Str("lvl")} {c.A.Str("list")}"), noPattern: "aaa authorization commands <0-15>:lvl {default|WORD}:list");
        g.Cfg("aaa accounting {exec|commands <0-15>|connection|system|network} {default|WORD}:list LINE:methods", c => AaaLine(c, string.Join(" ", c.A.Toks.TakeWhile(t => t.Node.Name != "methods").Select(t => t.Raw))), noPattern: "aaa accounting {exec|commands <0-15>|connection|system|network} {default|WORD}:list");
        g.Cfg("aaa session-id {common|unique}", c => c.Cfg.AaaSessionIdCommon = c.No || c.A.Has("common"));
        g.H("aaa", "Authentication, Authorization and Accounting.");
        g.H("aaa new-model", "Enable NEW access control commands and functions.(Disables OLD commands.)");
        g.H("aaa authentication", "Authentication configurations parameters.");
        g.H("aaa authentication login", "Set authentication lists for logins.");
        g.H("aaa authorization", "Authorization configurations parameters.");
        g.H("aaa accounting", "Accounting configurations parameters.");
        g.Add("tacacs server WORD:n", c =>
        {
            var n = c.A.Str("n");
            if (!c.Cfg.TacacsServers.TryGetValue(n, out var t)) c.Cfg.TacacsServers[n] = t = new TacacsServerCfg { Name = n };
            c.S.TacCtx = t; c.S.Mode = "tacacs";
        });
        g.Add("no tacacs server WORD:n", c => c.Cfg.TacacsServers.Remove(c.A.Str("n")));
        g.H("tacacs", "Modify TACACS query parameters");
        g.H("tacacs server", "Server configuration");
        var tac = G("tacacs");
        tac.Cfg("address ipv4 A.B.C.D:ip", c => c.S.TacCtx.Address = c.No ? null : c.A.Ip("ip"), noPattern: "address ipv4");
        tac.Cfg("key [{0|7}:t] LINE:k", c => c.S.TacCtx.Key = c.No ? null : c.A.Str("t") == "7" ? CiscoPassword.Decode7(c.A.Str("k")) : c.A.Str("k"), noPattern: "key");
        tac.Cfg("timeout <1-1000>:t", c => c.S.TacCtx.Timeout = c.No ? null : c.A.Int("t"), noPattern: "timeout");
        tac.H("address", "IPv4/IPv6 address for TACACS+ server");
        tac.H("key", "Per-server encryption key");
        g.Add("aaa group server tacacs+ WORD:n", c =>
        {
            var n = c.A.Str("n");
            if (!c.Cfg.AaaGroups.TryGetValue(n, out var t)) c.Cfg.AaaGroups[n] = t = new AaaGroupCfg { Name = n };
            c.S.AaaGrpCtx = t; c.S.Mode = "aaa-grp";
        });
        g.Add("no aaa group server tacacs+ WORD:n", c => c.Cfg.AaaGroups.Remove(c.A.Str("n")));
        var ag = G("aaa-grp");
        ag.Cfg("server name WORD:n", c => { if (c.No) c.S.AaaGrpCtx.Servers.Remove(c.A.Str("n")); else if (!c.S.AaaGrpCtx.Servers.Contains(c.A.Str("n"))) c.S.AaaGrpCtx.Servers.Add(c.A.Str("n")); });
        ag.Cfg("ip tacacs source-interface IFACE:if", c => c.S.AaaGrpCtx.SourceIface = c.No ? null : c.A.If("if").Canonical, noPattern: "ip tacacs source-interface");
        ag.Cfg("ip vrf forwarding WORD", c => { });
        ag.H("server", "Specify a TACACS+ server");
        g.Cfg("ip tacacs source-interface IFACE:if", c => SetExtra(c, "ip tacacs source-interface " + c.A.If("if").Canonical, "ip tacacs source-interface"), noPattern: "ip tacacs source-interface");
    }

    static bool IsExtNum(int n) => n is >= 100 and <= 199 or >= 2000 and <= 2699;

    static Acl GetAcl(DeviceConfig cfg, string name, bool ext, bool numbered)
    {
        if (!cfg.Acls.TryGetValue(name, out var acl))
            cfg.Acls[name] = acl = new Acl { Name = name, Extended = ext, Numbered = int.TryParse(name, out _) };
        return acl;
    }

    /// <summary>ACL のエントリ(番号付き・名前付き共通)。</summary>
    static void AclEntry(CmdCtx c)
    {
        bool neg = c.A.Toks.Count > 0 && c.A.Toks[0].Node.Kind == TK.Kw && c.A.Toks[0].Node.Text == "no";
        var act = c.A.Str("act");
        var proto = c.A.Str("proto") ?? c.A.Str("protonum") ?? "ip";
        Acl acl;
        bool numberedCmd = c.A.Has("access-list");
        if (numberedCmd)
        {
            var num = c.A.Str("num");
            if (neg) { c.Cfg.Acls.Remove(num); c.Net.Touch(); return; }
            acl = GetAcl(c.Cfg, num, IsExtNum(int.Parse(num)), true);
        }
        else acl = c.S.AclCtx;
        if (acl == null) return;
        var e = AclSyntax.ToAce(c.A, act, acl.Extended ? proto : "ip");
        if (neg)
        {
            var txt = AclSyntax.Text(e, !acl.Extended);
            acl.Entries.RemoveAll(x => AclSyntax.Text(x, !acl.Extended) == txt);
            c.Net.Touch();
            return;
        }
        int? seq = c.A.IntOpt("seq");
        var txt2 = AclSyntax.Text(e, !acl.Extended);
        if (acl.Entries.Any(x => x.Action != "remark" && AclSyntax.Text(x, !acl.Extended) == txt2))
            return;   // IOS は同じエントリを重ねて追加しない
        if (seq != null && acl.Entries.Any(x => x.Seq == seq)) { c.Wl("% Duplicate sequence number"); c.ConfigChanged = false; return; }
        e.Seq = seq ?? acl.NextSeq;
        acl.Entries.Add(e);
        acl.Entries.Sort((a, b) => a.Seq.CompareTo(b.Seq));
    }

    static void SelectLines(CmdCtx c, string kind, int a, int b)
    {
        if (b < a) { c.Wl("% Invalid input detected"); return; }
        var list = new List<LineCfg>();
        for (int n = a; n <= b; n++)
        {
            var x = c.Cfg.Lines.FirstOrDefault(l => l.Kind == kind && l.From == n);
            if (x == null)
            {
                if (kind != "vty" || n > 1869) continue;
                // 新しい VTY 行を作る(既定値)
                x = new LineCfg { Kind = "vty", From = n, To = n, Login = c.Cfg.AaaNewModel ? null : "login" };
                c.Cfg.Lines.Add(x);
            }
            list.Add(x);
        }
        c.S.LineCtx = list;
        c.S.Mode = "line";
        c.ConfigChanged = false;
    }

    static void AaaLine(CmdCtx c, string head)
    {
        if (!c.Cfg.AaaNewModel) { c.Wl("% Invalid input detected"); c.ConfigChanged = false; return; }
        c.Cfg.AaaLines.RemoveAll(x => x.StartsWith(head + " ") || x == head);
        if (!c.No) c.Cfg.AaaLines.Add(head + " " + c.A.Str("methods"));
    }
}
