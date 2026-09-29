using System.Text;
using System.Text.RegularExpressions;

namespace CiscoSim.Engine;

/// <summary>コマンド・ハンドラーに渡す文脈。</summary>
public sealed class CmdCtx
{
    public Terminal T;
    public IosSession S => T as IosSession;
    public Device Dev;
    public Network Net => Dev.Net;
    public Args A;
    public bool No, Default;
    public string Line;
    public readonly StringBuilder Out = new();
    public bool ConfigChanged = true;       // 設定を変えたか(false なら running-config の更新扱いにしない)
    public void W(string s) => Out.Append(s);
    public void Wl(string s = "") => Out.Append(s).Append('\n');
    public DeviceConfig Cfg => Dev.Cfg;
}

/// <summary>IOS XE の端末(コンソールまたは VTY)。</summary>
public sealed partial class IosSession : Terminal, IParseEnv
{
    public string Mode = "user";
    // 設定モードの対象
    public List<Iface> Ifs = new();
    public string IfRangeText;
    public List<int> VlanCtx = new();
    public List<LineCfg> LineCtx = new();
    public OspfCfg OspfCtx;
    public BgpCfg BgpCtx;
    public Acl AclCtx;
    public RouteMapEntry RmCtx;
    public DhcpPool PoolCtx;
    public TrackCfg TrackCtx;
    public IpSlaCfg SlaCtx;
    public ClassMapCfg CmapCtx;
    public PolicyMapCfg PmapCtx;
    public PolicyClassCfg PclassCtx;
    public VrfCfg VrfCtx;
    public TacacsServerCfg TacCtx;
    public AaaGroupCfg AaaGrpCtx;
    bool _configured;              // この設定セッションで何か変えたか(CONFIG_I の出力)
    public HashSet<string> Debugs = new();
    public bool LoggedIn;
    /// <summary>設定ファイル(startup-config など)を読み込み中。interface ブロックに shutdown がなければ no shutdown とみなす。</summary>
    public bool LoadingConfig;
    string _loginUser;
    int _loginTries;

    static readonly Dictionary<string, (string Prompt, string Parent)> ModeInfo = new()
    {
        ["user"] = (">", null),
        ["priv"] = ("#", null),
        ["config"] = ("(config)#", "priv"),
        ["if"] = ("(config-if)#", "config"),
        ["if-range"] = ("(config-if-range)#", "config"),
        ["subif"] = ("(config-subif)#", "config"),
        ["line"] = ("(config-line)#", "config"),
        ["vlan"] = ("(config-vlan)#", "config"),
        ["ospf"] = ("(config-router)#", "config"),
        ["bgp"] = ("(config-router)#", "config"),
        ["bgp-af"] = ("(config-router-af)#", "bgp"),
        ["std-nacl"] = ("(config-std-nacl)#", "config"),
        ["ext-nacl"] = ("(config-ext-nacl)#", "config"),
        ["route-map"] = ("(config-route-map)#", "config"),
        ["dhcp"] = ("(dhcp-config)#", "config"),
        ["track"] = ("(config-track)#", "config"),
        ["ip-sla"] = ("(config-ip-sla)#", "config"),
        ["ip-sla-echo"] = ("(config-ip-sla-echo)#", "config"),
        ["cmap"] = ("(config-cmap)#", "config"),
        ["pmap"] = ("(config-pmap)#", "config"),
        ["pmap-c"] = ("(config-pmap-c)#", "pmap"),
        ["vrf"] = ("(config-vrf)#", "config"),
        ["vrf-af"] = ("(config-vrf-af)#", "vrf"),
        ["tacacs"] = ("(config-server-tacacs)#", "config"),
        ["aaa-grp"] = ("(config-sg-tacacs+)#", "config"),
    };

    /// <summary>NX-OS のモード(プロンプトと親モード)。</summary>
    static readonly Dictionary<string, (string Prompt, string Parent)> NxModeInfo = new()
    {
        ["priv"] = ("#", null),
        ["config"] = ("(config)#", "priv"),
        ["if"] = ("(config-if)#", "config"),
        ["if-range"] = ("(config-if-range)#", "config"),
        ["vlan"] = ("(config-vlan)#", "config"),
        ["ospf"] = ("(config-router)#", "config"),
        ["ospf-area"] = ("(config-router)#", "config"),
        ["bgp"] = ("(config-router)#", "config"),
        ["bgp-af"] = ("(config-router-af)#", "bgp"),
        ["bgp-nbr"] = ("(config-router-neighbor)#", "bgp"),
        ["bgp-nbr-af"] = ("(config-router-neighbor-af)#", "bgp-nbr"),
        ["vpc"] = ("(config-vpc-domain)#", "config"),
        ["hsrp"] = ("(config-if-hsrp)#", "if"),
        ["acl"] = ("(config-acl)#", "config"),
        ["route-map"] = ("(config-route-map)#", "config"),
        ["line"] = ("(config-line)#", "config"),
        ["console"] = ("(config-console)#", "config"),
        ["vrf"] = ("(config-vrf)#", "config"),
    };

    /// <summary>NX-OS の端末か(同じクラスで IOS XE と NX-OS の両方を扱い、文法・表示だけを切り替える)。</summary>
    public bool Nx => Dev.Os == Os.NxOs;
    /// <summary>ASA の端末か。</summary>
    public bool Asa => Dev.Os == Os.Asa;
    Dictionary<string, (string Prompt, string Parent)> MI => Asa ? AsaModeInfo : Nx ? NxModeInfo : ModeInfo;

    /// <summary>ASA のモード。</summary>
    static readonly Dictionary<string, (string Prompt, string Parent)> AsaModeInfo = new()
    {
        ["user"] = (">", null),
        ["priv"] = ("#", null),
        ["config"] = ("(config)#", "priv"),
        ["if"] = ("(config-if)#", "config"),
        ["obj"] = ("(config-network-object)#", "config"),
        ["objgrp"] = ("(config-network-object-group)#", "config"),
        ["svcgrp"] = ("(config-service-object-group)#", "config"),
        ["cmap"] = ("(config-cmap)#", "config"),
        ["pmap"] = ("(config-pmap)#", "config"),
        ["pmap-c"] = ("(config-pmap-c)#", "pmap"),
        ["dnsgrp"] = ("(config-dns-server-group)#", "config"),
    };
    public AsaNetObject ObjCtx;
    public AsaObjectGroup GrpCtx;
    public HsrpGroupCfg HsrpCtx;
    public BgpNbrCfg NbrCtx;
    public bool NxOperator;          // network-operator(読み取り専用)

    public IosSession(Device d, bool console = true)
    {
        Dev = d;
        IsConsole = console;
        LineName = console ? "con0" : "vty0";
    }

    public bool InConfig => Mode != "user" && Mode != "priv";

    public override string BasePrompt
    {
        get
        {
            var host = Dev.Hostname;
            return host + MI[Mode].Prompt + (Nx || Asa ? " " : "");
        }
    }

    public override int PageLength => TermLength;

    // ======================= 接続とログイン =======================

    public override string Greeting()
    {
        if (Nx) return NxGreeting();
        if (Asa) return AsaGreeting();
        var sb = new StringBuilder();
        sb.Append($"\n{Dev.Hostname} con0 is now available\n\n\n\n\n\nPress RETURN to get started.\n\n");
        Ask("", _ => StartLogin(), confirm: true);
        return sb.ToString();
    }

    /// <summary>VTY(SSH)でつないだとき。ユーザー名はすでに確定している。</summary>
    public string StartVty(string user, string password, string fromIp, int vty)
    {
        IsConsole = false;
        LineName = "vty" + vty;
        VtyNo = vty;
        FromIp = fromIp;
        TermLength = 24;
        var sb = new StringBuilder();
        if (Dev.Cfg.BannerMotd != null) sb.Append(Nl(Dev.Cfg.BannerMotd.Replace("$(hostname)", Dev.Hostname)));
        var u = Dev.Cfg.Users.GetValueOrDefault(user);
        LoggedIn = true;
        User = user;
        Priv = u?.Privilege ?? 1;
        var line = Dev.Cfg.Lines.FirstOrDefault(l => l.Kind == "vty" && l.Covers(vty));
        if (line?.Privilege != null && !Dev.Cfg.AaaNewModel) Priv = line.Privilege.Value;
        Mode = Priv >= 15 ? "priv" : "user";
        LoginTime = Net.Now;
        if (Dev.Cfg.BannerExec != null) sb.Append(Nl(Dev.Cfg.BannerExec));
        if (Dev.Cfg.LoginOnSuccessLog)
            Net.Syslog(Dev, "SEC_LOGIN-5-LOGIN_SUCCESS", $"Login Success [user: {user}] [Source: {fromIp}] [localport: 22] at {Net.DeviceTime(Dev):HH:mm:ss} {Net.TzLabel(Dev)} {Net.DeviceTime(Dev).ToString("ddd MMM d yyyy", System.Globalization.CultureInfo.InvariantCulture)}");
        return sb.ToString();
    }

    string StartLogin()
    {
        var sb = new StringBuilder();
        if (Dev.Cfg.BannerMotd != null) sb.Append('\n').Append(Nl(Dev.Cfg.BannerMotd.Replace("$(hostname)", Dev.Hostname)));
        var con = Dev.Cfg.Lines.FirstOrDefault(l => l.Kind == "con");
        var method = ConsoleLoginMethod(con);
        if (method == "none")
        {
            LoggedIn = true; User = null; Priv = con?.Privilege ?? 1; Mode = Priv >= 15 ? "priv" : "user";
            LoginTime = Net.Now;
            if (Dev.Cfg.BannerExec != null) sb.Append(Nl(Dev.Cfg.BannerExec));
            return sb.ToString();
        }
        if (Dev.Cfg.BannerLogin != null) sb.Append(Nl(Dev.Cfg.BannerLogin));
        sb.Append("\nUser Access Verification\n\n");
        if (method == "line")
        {
            Ask("Password: ", pw => LinePassword(con, pw), mask: true);
            return sb.ToString();
        }
        Ask("Username: ", u => { _loginUser = u.Trim(); Ask("Password: ", pw => LocalLogin(pw), mask: true); return ""; });
        return sb.ToString();
    }

    /// <summary>コンソールのログイン方式: none / line / local。</summary>
    string ConsoleLoginMethod(LineCfg con)
    {
        if (Dev.Cfg.AaaNewModel)
        {
            if (con?.Login != null && con.Login.StartsWith("auth:"))
            {
                var list = con.Login[5..];
                if (list == "NOAUTH" || AaaMethods(list).FirstOrDefault() == "none") return "none";
            }
            var m = AaaMethods(con?.Login?.StartsWith("auth:") == true ? con.Login[5..] : "default");
            if (m.Count == 0) return "local";
            if (m[0] == "none") return "none";
            return "local";
        }
        if (con == null || con.Login == null) return "none";
        if (con.Login == "local") return "local";
        if (con.Login == "login") return con.Password != null || con.PasswordHash != null ? "line" : "none";
        return "none";
    }

    /// <summary>aaa authentication login の方式リスト(group tacacs+ は到達できないので local に落ちる)。</summary>
    List<string> AaaMethods(string list)
    {
        var line = Dev.Cfg.AaaLines.FirstOrDefault(l => Regex.IsMatch(l, $@"^aaa authentication login {Regex.Escape(list)} "));
        if (line == null) return new List<string>();
        var rest = line.Split(' ').Skip(4).ToList();
        var res = new List<string>();
        for (int i = 0; i < rest.Count; i++)
        {
            if (rest[i] == "group" && i + 1 < rest.Count) { res.Add("group:" + rest[i + 1]); i++; }
            else res.Add(rest[i]);
        }
        return res.Where(m => !m.StartsWith("group:")).Concat(res.Where(m => m.StartsWith("group:"))).Where(m => m is "local" or "none" or "enable" or "line").ToList();
    }

    string LinePassword(LineCfg con, string pw)
    {
        bool ok = con.PasswordHash != null ? CiscoPassword.Verify(con.PasswordType.ToString(), con.PasswordHash, pw) : con.Password == pw;
        if (!ok)
        {
            _loginTries++;
            if (_loginTries >= 3) { _loginTries = 0; return "% Bad passwords\n" + Greeting(); }
            Ask("Password: ", p => LinePassword(con, p), mask: true);
            return "";
        }
        _loginTries = 0;
        LoggedIn = true; Priv = con.Privilege ?? 1; Mode = Priv >= 15 ? "priv" : "user"; LoginTime = Net.Now;
        return Dev.Cfg.BannerExec != null ? Nl(Dev.Cfg.BannerExec) : "";
    }

    string LocalLogin(string pw)
    {
        var u = Dev.Cfg.Users.GetValueOrDefault(_loginUser ?? "");
        bool ok = u != null && CiscoPassword.Verify(u.SecretType, u.Hash, pw);
        if (!ok)
        {
            _loginTries++;
            if (Dev.Cfg.LoginOnFailureLog)
                Net.Syslog(Dev, "SEC_LOGIN-4-LOGIN_FAILED", $"Login failed [user: {_loginUser}] [Source: LOCAL] [localport: 0] [Reason: Login Authentication Failed] at {Net.DeviceTime(Dev):HH:mm:ss} {Net.TzLabel(Dev)}");
            var msg = Dev.Cfg.AaaNewModel ? "% Authentication failed\n\n" : "% Login invalid\n\n";
            if (_loginTries >= 3) { _loginTries = 0; return msg + Greeting(); }
            Ask("Username: ", uu => { _loginUser = uu.Trim(); Ask("Password: ", p => LocalLogin(p), mask: true); return ""; });
            return msg;
        }
        _loginTries = 0;
        LoggedIn = true; User = u.Name; Priv = u.Privilege; Mode = Priv >= 15 ? "priv" : "user"; LoginTime = Net.Now;
        if (Dev.Cfg.LoginOnSuccessLog)
            Net.Syslog(Dev, "SEC_LOGIN-5-LOGIN_SUCCESS", $"Login Success [user: {u.Name}] [Source: LOCAL] [localport: 0] at {Net.DeviceTime(Dev):HH:mm:ss} {Net.TzLabel(Dev)} {Net.DeviceTime(Dev).ToString("ddd MMM d yyyy", System.Globalization.CultureInfo.InvariantCulture)}");
        return Dev.Cfg.BannerExec != null ? Nl(Dev.Cfg.BannerExec) : "";
    }

    // ======================= 実行 =======================

    protected override string Execute(string line)
    {
        if (!LoggedIn) return Greeting();
        if (!Dev.PoweredOn) return "";
        var raw = line.TrimEnd();
        if (raw.Trim().Length == 0) return "";
        if (raw.TrimStart().StartsWith('!')) return "";
        try
        {
            return InConfig ? ExecConfig(raw) : ExecExec(raw, Mode);
        }
        catch (Exception ex)
        {
            return $"% (シミュレーター内部エラー) {ex.Message}\n";
        }
    }

    Grammar G(string mode) => Asa ? IosCli.AsaGrammars[mode] : Nx ? IosCli.NxGrammars[mode] : IosCli.Grammars[mode];

    /// <summary>EXEC コマンド(show など)。パイプ(| include など)も扱う。</summary>
    public string ExecExec(string raw, string mode)
    {
        string pipe = null;
        var first = Grammar.Lex(raw).FirstOrDefault().Text ?? "";
        if (Regex.IsMatch(first, "^(sh|sho|show|more)$", RegexOptions.IgnoreCase) || first.Equals("do", StringComparison.OrdinalIgnoreCase))
        {
            int bar = raw.IndexOf('|');
            if (bar > 0) { pipe = raw[(bar + 1)..].Trim(); raw = raw[..bar].TrimEnd(); }
        }
        var g = G(mode);
        var r = g.Parse(raw, this);
        if (r.Err != ParseErr.None) return ErrorText(raw, r, execMode: true);
        var ctx = new CmdCtx { T = this, Dev = Dev, A = r.Args, Line = raw };
        LastCanonical = Canonical(r) + (pipe != null ? " | " + pipe : "");
        r.Cmd.Run(ctx);
        var output = ctx.Out.ToString();
        if (pipe != null)
        {
            var p = Nx ? NxPipe(output, pipe) : ApplyPipe(output, pipe);
            if (p == null) return PipeError(raw, pipe);
            output = p;
        }
        return output;
    }

    string ExecConfig(string raw)
    {
        if (Nx && NxOperator && !Grammar.Lex(raw)[0].Text.Equals("end", StringComparison.OrdinalIgnoreCase) && !Grammar.Lex(raw)[0].Text.Equals("exit", StringComparison.OrdinalIgnoreCase) && !Grammar.Lex(raw)[0].Text.StartsWith("do", StringComparison.OrdinalIgnoreCase))
            return "% Permission denied for the role\n";
        // do コマンド
        var toks = Grammar.Lex(raw);
        if (toks.Count > 0 && "do".Equals(toks[0].Text, StringComparison.OrdinalIgnoreCase))
        {
            if (toks.Count == 1) return "% Incomplete command.\n\n";
            var rest = raw[toks[1].Start..];
            return ExecExec(rest, "priv");
        }
        // 現在のモードから親のモードへ順に試す
        // IOS はいまのモードで解釈できないとき、上位のモードのコマンドとして解釈し直す(その場合はモードも移る)
        string mode = Mode;
        ParseResult best = null;
        while (mode != null && mode != "priv")
        {
            var r = G(mode).Parse(raw, this);
            if (r.Err == ParseErr.None)
            {
                if (mode != Mode) LeaveTo(mode);
                return RunConfig(r, raw);
            }
            if (best == null || Rank(r) > Rank(best)) best = r;
            mode = MI[mode].Parent;
        }
        // NX-OS と ASA は設定モードでも show / ping などの EXEC コマンドをそのまま受け付ける
        if (Nx || Asa)
        {
            var first = Grammar.Lex(raw)[0].Text.ToLowerInvariant();
            var bar = raw.IndexOf('|');
            var er = G("priv").Parse(bar > 0 ? raw[..bar].TrimEnd() : raw, this);
            if (er.Err == ParseErr.None && first is not ("exit" or "end" or "configure" or "conf"))
                return ExecExec(raw, "priv");
            if (first.Length >= 2 && "show".StartsWith(first) && er.Err != ParseErr.None && Rank(er) > Rank(best)) best = er;
        }
        return ErrorText(raw, best, execMode: false);
    }

    /// <summary>解析結果を省略なしのコマンド文字列にする。</summary>
    static string Canonical(ParseResult r) => string.Join(" ", r.Args.Toks.Select(t => t.Node.Kind == TK.Kw ? t.Node.Text : t.Value is IfRef ir ? ir.Canonical : t.Raw));

    string RunConfig(ParseResult r, string raw)
    {
        LastCanonical = Canonical(r);
        var ctx = new CmdCtx { T = this, Dev = Dev, A = r.Args, No = r.Cmd.No, Default = r.Cmd.Default, Line = raw };
        r.Cmd.Run(ctx);
        if (Asa && !LoadingConfig && ctx.ConfigChanged)
            Net.Syslog(Dev, "ASA-5-111010", $"User '{User ?? "enable_15"}', running 'CLI' from IP {(IsConsole ? "0.0.0.0" : FromIp)}, executed '{raw.Trim()}'");
        if (ctx.ConfigChanged && InConfigOrJustLeft(ctx))
        {
            _configured = true;
            Dev.LastConfigChange = Net.Now;
            Dev.LastConfigBy = User ?? "console";
            Dev.ConfigDirty = true;
        }
        Net.Touch();
        return ctx.Out.ToString();
    }

    static bool InConfigOrJustLeft(CmdCtx ctx) => true;

    /// <summary>どのモードの解釈が「一番先まで進んだか」(エラー表示に使う)。</summary>
    static int Rank(ParseResult r) => r.Err switch
    {
        ParseErr.Incomplete => 100000,
        ParseErr.Ambiguous => 90000 + r.Caret,
        _ => r.Caret
    };

    /// <summary>エラー表示(IOS と同じ形式)。</summary>
    string ErrorText(string raw, ParseResult r, bool execMode)
    {
        if (Asa) return r.Err switch
        {
            ParseErr.Ambiguous => $"ERROR: % Ambiguous command:  \"{raw.Trim()}\"\n",
            ParseErr.Incomplete => "ERROR: % Incomplete command\n",
            _ => Caret(r.Caret) + "ERROR: % Invalid input detected at '^' marker.\n"
        };
        if (Nx) return r.Err switch
        {
            ParseErr.Ambiguous => Caret(r.Caret) + "% Ambiguous command at '^' marker.\n",
            ParseErr.Incomplete => Caret(r.Caret) + "% Incomplete command at '^' marker.\n",
            _ => Caret(r.Caret) + "% Invalid command at '^' marker.\n"
        };
        switch (r.Err)
        {
            case ParseErr.Ambiguous:
                return $"% Ambiguous command:  \"{raw.Trim()}\"\n";
            case ParseErr.Incomplete:
                return "% Incomplete command.\n\n";
            case ParseErr.Unknown when execMode:
            {
                // EXEC の先頭語が不明 → ホスト名として telnet しようとする(IOS の動作)
                var word = Grammar.Lex(raw)[0].Text;
                if (Grammar.Lex(raw).Count == 1 && Regex.IsMatch(word, @"^[A-Za-z0-9\.\-_]+$"))
                {
                    if (Dev.Cfg.DomainLookup)
                        return $"Translating \"{word}\"...domain server (255.255.255.255)\n% Unknown command or computer name, or unable to find computer address\n";
                    return $"Translating \"{word}\"\n% Unknown command or computer name, or unable to find computer address\n";
                }
                return Caret(r.Caret) + "% Invalid input detected at '^' marker.\n\n";
            }
            default:
                return Caret(r.Caret) + "% Invalid input detected at '^' marker.\n\n";
        }
    }

    string Caret(int pos) => new string(' ', BasePrompt.Length + pos) + "^\n";

    // ======================= モード遷移 =======================

    public void Enter(string mode) { Mode = mode; }

    /// <summary>親モードへ(サブモードのコマンドから上位のコマンドに移ったとき)。</summary>
    void LeaveTo(string mode)
    {
        while (Mode != mode && Mode != "priv")
        {
            OnLeave(Mode);
            Mode = MI[Mode].Parent ?? "priv";
        }
    }

    void OnLeave(string mode)
    {
        if (mode is "ip-sla" or "ip-sla-echo") SlaCtx = null;
        if (mode == "vlan") VlanCtx.Clear();
    }

    public void Exit()
    {
        if (Mode == "config") { EndConfig(); return; }
        if (!InConfig) return;
        OnLeave(Mode);
        Mode = MI[Mode].Parent;
    }

    public void EndConfig()
    {
        if (!InConfig) return;
        OnLeave(Mode);
        Mode = "priv";
        if (_configured)
        {
            var by = User ?? "console";
            var src = IsConsole ? "console" : $"{LineName} ({FromIp})";
            if (Asa) { _configured = false; return; }
            if (Nx)
            {
                Net.Syslog(Dev, "VSHD-5-VSHD_SYSLOG_CONFIG_I", $"Configured from vty by {by} on {(IsConsole ? "console0" : FromIp + "@pts/" + VtyNo)}", $"{Dev.Hostname} の設定が変更されました(running-config)", "CONFIG");
                _configured = false;
                return;
            }
            Net.Syslog(Dev, "SYS-5-CONFIG_I", $"Configured from console by {by} on {src}", $"{Dev.Hostname} の設定が変更されました(running-config)", "CONFIG");
            _configured = false;
        }
    }

    public override string CtrlZ()
    {
        if (!InConfig) return "";
        EndConfig();
        return "";
    }

    // ======================= ヘルプと補完 =======================

    public override string Help(string lineBefore)
    {
        if (!LoggedIn || Waiting) return "";
        if (Nx || Asa)
        {
            var h0 = HelpCore(lineBefore);
            if (!h0.StartsWith("% Unrecognized") && h0.Length > 0) return h0;
            var head = lineBefore.TrimEnd();
            var pr = G(InConfig || Nx ? Mode : Mode).Parse(head.Length == 0 ? "x" : head, this);
            return Caret(pr.Err == ParseErr.None ? lineBefore.Length : pr.Caret) + (Asa ? "ERROR: % Invalid input detected at '^' marker.\n" : "% Invalid command at '^' marker.\n");
        }
        return HelpCore(lineBefore);
    }

    string HelpCore(string lineBefore)
    {
        var line = lineBefore;
        // パイプ
        int bar = line.IndexOf('|');
        if (bar > 0 && !InConfig || (bar > 0 && Regex.IsMatch(line, @"^\s*do\s+sh", RegexOptions.IgnoreCase)))
        {
            var after = line[(bar + 1)..];
            return (Nx ? IosCli.NxPipeGrammar : IosCli.PipeGrammar).Help(after, this);
        }
        if (InConfig)
        {
            var toks = Grammar.Lex(line);
            if (toks.Count > 0 && "do".StartsWith(toks[0].Text, StringComparison.OrdinalIgnoreCase) && toks[0].Text.Length >= 2 && (toks.Count > 1 || line.EndsWith(' ')))
                return G("priv").Help(line[(toks.Count > 1 ? toks[1].Start : line.Length)..], this);
            var h = G(Mode).Help(line, this);
            if (Nx && Grammar.Lex(line).Count > 0 && Grammar.Lex(line)[0].Text.Length >= 2 && "show".StartsWith(Grammar.Lex(line)[0].Text.ToLowerInvariant()) && (line.EndsWith(' ') || Grammar.Lex(line).Count > 1))
                return G("priv").Help(line, this);
            if (h.StartsWith("% Unrecognized") && Grammar.Lex(line).Count > 0)
            {
                // 親モードのコマンドとして解釈できるか
                var m = MI[Mode].Parent;
                while (m != null && m != "priv")
                {
                    var hh = G(m).Help(line, this);
                    if (!hh.StartsWith("% Unrecognized")) return hh;
                    m = MI[m].Parent;
                }
            }
            return h;
        }
        return G(Mode).Help(line, this);
    }

    public override string Complete(string line)
    {
        if (!LoggedIn || Waiting) return null;
        if (InConfig)
        {
            var c = G(Mode).Complete(line, this);
            if (c != null) return c;
            var m = MI[Mode].Parent;
            while (m != null && m != "priv")
            {
                c = G(m).Complete(line, this);
                if (c != null) return c;
                m = MI[m].Parent;
            }
            return null;
        }
        return G(Mode).Complete(line, this);
    }

    // ======================= パイプ =======================

    public static string ApplyPipe(string output, string pipe)
    {
        var toks = Grammar.Lex(pipe);
        if (toks.Count == 0) return null;
        var kw = toks[0].Text.ToLowerInvariant();
        string[] names = { "append", "begin", "count", "exclude", "format", "include", "redirect", "section", "tee" };
        var matches = names.Where(n => n.StartsWith(kw)).ToList();
        if (matches.Count != 1) return null;
        var cmd = matches[0];
        var regex = toks.Count > 1 ? pipe[toks[1].Start..] : null;
        if (regex == null && cmd is not ("count")) return null;
        Regex re;
        try { re = new Regex(IosRegex(regex ?? ".*"), RegexOptions.None); }
        catch { return null; }
        var lines = output.Replace("\r", "").Split('\n').ToList();
        if (lines.Count > 0 && lines[^1] == "") lines.RemoveAt(lines.Count - 1);
        var sb = new StringBuilder();
        switch (cmd)
        {
            case "include":
                foreach (var l in lines) if (re.IsMatch(l)) sb.Append(l).Append('\n');
                break;
            case "exclude":
                foreach (var l in lines) if (!re.IsMatch(l)) sb.Append(l).Append('\n');
                break;
            case "begin":
            {
                bool on = false;
                foreach (var l in lines) { if (!on && re.IsMatch(l)) on = true; if (on) sb.Append(l).Append('\n'); }
                break;
            }
            case "count":
                sb.Append($"Number of lines which match regexp = {lines.Count(l => re.IsMatch(l))}\n");
                break;
            case "section":
            {
                bool inSec = false;
                foreach (var l in lines)
                {
                    bool top = l.Length > 0 && !char.IsWhiteSpace(l[0]);
                    if (top) inSec = re.IsMatch(l);
                    else if (!inSec && re.IsMatch(l)) { sb.Append(l).Append('\n'); continue; }
                    if (inSec && l.Length > 0) sb.Append(l).Append('\n');
                }
                break;
            }
            default:
                return "%Error opening " + regex + " (Permission denied)\n";
        }
        return sb.ToString();
    }

    /// <summary>IOS の正規表現(_ は区切り文字)を .NET の形に。</summary>
    static string IosRegex(string s) => s.Replace("_", @"(?:^|$|[,{}() ]|\s)");

    string PipeError(string raw, string pipe) => Caret(raw.Length + 3) + "% Invalid input detected at '^' marker.\n\n";

    // ======================= インターフェース名の解釈(IParseEnv) =======================

    public IEnumerable<IfType> UsableTypes()
    {
        foreach (var t in Dev.P.Types)
        {
            if (Nx)
            {
                if (t.Kind == IfKind.Svi && !Dev.Cfg.Features.Contains("interface-vlan")) continue;
                yield return t;
                continue;
            }
            if (t.Creatable) { if (t.Kind == IfKind.Svi && !Dev.P.IsSwitch) continue; yield return t; }
            else if (Dev.Ifaces.Any(i => i.Type == t && i.Exists)) yield return t;
        }
    }

    public IfRef ParseIface(List<Grammar.Tok> toks, int ti, out int consumed)
    {
        consumed = 1;
        var (type, num) = IfTypes.Split(toks[ti].Text);
        if (type.Length == 0) return null;
        var types = UsableTypes().ToList();
        var cands = types.Where(t => t.Full.StartsWith(type, StringComparison.OrdinalIgnoreCase)).ToList();
        var exact = cands.FirstOrDefault(t => t.Full.Equals(type, StringComparison.OrdinalIgnoreCase));
        if (exact != null) cands = new List<IfType> { exact };
        if (cands.Count != 1) return null;
        var it = cands[0];
        if (num.Length == 0)
        {
            if (ti + 1 >= toks.Count) return null;
            num = toks[ti + 1].Text;
            if (num.Length == 0 || !char.IsAsciiDigit(num[0])) return null;
            consumed = 2;
        }
        return ResolveIface(it, num);
    }

    public IfRef ResolveIface(IfType it, string num)
    {
        if (!Regex.IsMatch(num, @"^\d+(/\d+)*(\.\d+)?$")) return null;
        int? sub = null;
        string baseNum = num;
        int dot = num.IndexOf('.');
        if (dot >= 0)
        {
            if (!int.TryParse(num[(dot + 1)..], out var s) || s < 1 || s > 2147483647) return null;
            sub = s; baseNum = num[..dot];
        }
        if (it.Creatable && it.Kind != IfKind.PortChannel || it.Kind == IfKind.PortChannel && sub == null)
        {
            if (!long.TryParse(baseNum, out var n) || n < it.Min || n > it.Max) return null;
            if (sub != null) return null;
            var canon = it.Full + n;
            return new IfRef { Type = it, Num = n.ToString(), Existing = Dev.Find(canon) };
        }
        if (it.Kind == IfKind.Null) return baseNum == "0" && sub == null ? new IfRef { Type = it, Num = "0", Existing = Dev.Find("Null0") } : null;
        var phys = Dev.Ifaces.FirstOrDefault(i => i.Type == it && !i.IsSub && i.Num == baseNum);
        if (phys == null)
        {
            if (it.Kind == IfKind.PortChannel && sub != null)
            {
                var po = Dev.Find(it.Full + baseNum);
                if (po == null) return null;
                phys = po;
            }
            else return null;
        }
        if (sub != null)
        {
            if (Dev.P.IsSwitch && Dev.Os == Os.IosXe && phys.Kind != IfKind.PortChannel) return null;
            var ex = Dev.Ifaces.FirstOrDefault(i => i.IsSub && i.Parent == phys && i.Num == num && i.Exists);
            return new IfRef { Type = it, Num = num, Existing = ex, Sub = sub, BaseNum = baseNum };
        }
        return new IfRef { Type = it, Num = baseNum, Existing = phys };
    }

    public int IfacePrefix(string text)
    {
        var (type, num) = IfTypes.Split(text);
        int best = 0;
        foreach (var t in UsableTypes())
        {
            int n = 0;
            while (n < t.Full.Length && n < type.Length && char.ToLowerInvariant(t.Full[n]) == char.ToLowerInvariant(type[n])) n++;
            if (n == type.Length && num.Length > 0)
            {
                // 番号の部分: 実在する番号との共通部分
                int m = 0;
                foreach (var i in Dev.Ifaces.Where(x => x.Type == t && x.Exists))
                {
                    int k = 0;
                    while (k < i.Num.Length && k < num.Length && i.Num[k] == num[k]) k++;
                    m = Math.Max(m, k);
                }
                if (t.Creatable) m = num.TakeWhile(char.IsAsciiDigit).Count();
                n += m;
            }
            best = Math.Max(best, n);
        }
        return best;
    }

    public IEnumerable<string> IfaceTypeNames() => UsableTypes().Select(t => Nx ? t.Full.ToLowerInvariant() : t.Full);

    public IEnumerable<(string Name, string Help)> IfaceTypeHelp() => UsableTypes().OrderBy(t => t.Full, StringComparer.OrdinalIgnoreCase).Select(t => (Nx ? t.Full.ToLowerInvariant() : t.Full, t.Help));

    public bool Visible(GNode n) => n.Feature == null || !Nx || Dev.Cfg.Features.Contains(n.Feature);
    public bool NxStyle => Nx;
}
