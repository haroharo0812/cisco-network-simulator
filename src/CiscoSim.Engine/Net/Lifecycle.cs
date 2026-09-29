using System.Text;

namespace CiscoSim.Engine;

/// <summary>機器の起動・再起動、設定テキストの読み込み、端末の接続(コンソール・SSH・Telnet)。</summary>
public sealed partial class Network
{
    /// <summary>機器のコンソールにつないだ端末を作る。</summary>
    public Terminal NewConsole(Device d) => d.Os switch
    {
        Os.IosXe => new IosSession(d, console: true),
        Os.NxOs => new IosSession(d, console: true),
        Os.Asa => new IosSession(d, console: true),
        _ => new HostShell(d)
    };

    Terminal NewVty(Device d) => d.Os switch
    {
        Os.IosXe => new IosSession(d, console: false),
        Os.NxOs => new IosSession(d, console: false),
        Os.Asa => new IosSession(d, console: false),
        _ => null
    };

    /// <summary>設定テキスト(startup-config など)を設定モードで 1 行ずつ適用する。エラーの行を返す。</summary>
    public string ApplyConfigText(Device d, string text, bool merge)
    {
        var errs = new StringBuilder();
        var wasLoading = Loading;
        using (Batch())
        {
            Terminal t = new IosSession(d, true);
            switch (t)
            {
                case IosSession s: s.LoggedIn = true; s.Priv = 15; s.Mode = "config"; s.LoadingConfig = true; break;
            }
            int lineNo = 0;
            foreach (var raw in text.Replace("\r", "").Split('\n'))
            {
                lineNo++;
                var line = raw.TrimEnd();
                if (t.Waiting) { t.Submit(line); continue; }
                var trimmed = line.Trim();
                if (trimmed.Length == 0 || trimmed.StartsWith('!') || trimmed.StartsWith(':') || trimmed.StartsWith("Building configuration") || trimmed.StartsWith("Current configuration")
                    || trimmed.StartsWith("version ") || trimmed == "end" || trimmed is "boot-start-marker" or "boot-end-marker" || trimmed.StartsWith("ASA Version") || trimmed.StartsWith("Cryptochecksum"))
                    continue;
                var o = t.Submit(line);
                if (o.Contains("% Invalid") || o.Contains("% Incomplete") || o.Contains("% Ambiguous") || o.Contains("ERROR:") || o.Contains("% Unknown"))
                    errs.Append($"行 {lineNo}: {line}\n{o}");
            }
            // 設定モードの抜け方は通常の end と同じ(ログは出さない)
        }
        return errs.ToString();
    }

    /// <summary>工場出荷状態から startup-config を読み込んだ状態にする(起動時・再起動時)。</summary>
    public void LoadStartup(Device d)
    {
        // RSA 鍵(private-config)と VLAN データベース(vlan.dat)は running-config の外にあるので引き継ぐ
        var rsa = d.Cfg.RsaModulus;
        var vlanDat = d.Cfg.Vlans.ToDictionary(kv => kv.Key, kv => kv.Value);
        ApplyFactoryDefaults(d);
        if (d.StartupText != null)
        {
            var e = ApplyConfigText(d, d.StartupText, merge: false);
            if (e.Length > 0) StartupErrors[d] = e;
        }
        d.Cfg.RsaModulus ??= rsa;
        if (d.Os == Os.IosXe && d.P.IsSwitch && d.Cfg.VtpMode is "server" or "client")
            foreach (var kv in vlanDat) d.Cfg.Vlans.TryAdd(kv.Key, kv.Value);
        d.ConfigDirty = false;
    }

    public readonly Dictionary<Device, string> StartupErrors = new();

    /// <summary>reload。running-config は捨てられ、startup-config で起動し直す。</summary>
    public string Reload(Device d, string reason)
    {
        var sb = new StringBuilder();
        sb.Append('\n');
        if (d.Os == Os.IosXe)
        {
            sb.Append(FormatLog(d, "SYS-5-RELOAD", $"Reload requested by {"netadmin"} on console. Reload Reason: {reason}.")).Append('\n');
            sb.Append("Chassis 1 reloading, reason - Reload command\n\n");
        }
        Explain(d, "FAULT", $"{d.Hostname} を再起動しました。保存していない設定(running-config)は失われ、startup-config の内容で起動します");
        // 電源断 → 周りの機器でリンク・ダウン等のログ
        d.PoweredOn = false;
        Touch();
        // 起動
        d.PoweredOn = true;
        d.BootTime = Now;
        d.LastReloadReason = reason;
        d.St = new DevState { Log = new List<LogLine>(), VtpRevision = d.St.VtpRevision };
        foreach (var i in d.Ifaces) { i.ErrDisabled = null; i.PsLearned.Clear(); i.InPkts = i.OutPkts = i.InBytes = i.OutBytes = 0; i.LastChange = Now; }
        foreach (var k in _drState.Keys.Where(k => k.Dev == d).ToList()) _drState.Remove(k);
        foreach (var k in _bgpSince.Keys.Where(k => k.StartsWith(d.Name + "|")).ToList()) _bgpSince.Remove(k);
        foreach (var k in _hsrpActive.Where(kv => kv.Value.Dev == d).Select(kv => kv.Key).ToList()) _hsrpActive.Remove(k);
        foreach (var k in _nbrSince.Keys.Where(k => k.StartsWith(d.Name + "|") || k.Contains("|" + d.Name + "|")).ToList()) _nbrSince.Remove(k);
        d.LastConfigChange = default;
        LoadStartup(d);
        sb.Append(BootText(d));
        Touch();
        return sb.ToString();
    }

    string BootText(Device d)
    {
        var sb = new StringBuilder();
        switch (d.Os)
        {
            case Os.IosXe:
                sb.Append($"\nInitializing Hardware...\n\nSystem Bootstrap, Version {d.P.RomVersion}, RELEASE SOFTWARE (P)\nCopyright (c) 1994-2025 by cisco Systems, Inc.\n\n");
                sb.Append($"Current image running: Boot ROM0\n\nLast reset cause: SoftwareReload\n{d.P.Pid} platform with {d.P.MemKb * 6} Kbytes of main memory\n\n");
                sb.Append($"boot: attempting to boot from [{d.P.SysImage}]\nboot: reading file packages.conf\n#\n###########################################################################################################\n\n");
                sb.Append("              Restricted Rights Legend\n\nUse, duplication, or disclosure by the Government is\nsubject to restrictions as set forth in subparagraph\n(c) of the Commercial Computer Software - Restricted\nRights clause at FAR sec. 52.227-19 and subparagraph\n(c) (1) (ii) of the Rights in Technical Data and Computer\nSoftware clause at DFARS sec. 252.227-7013.\n\n           Cisco Systems, Inc.\n           170 West Tasman Drive\n           San Jose, California 95134-1706\n\n\n\n");
                sb.Append($"Cisco IOS Software [IOSXE], {IosShow.ImageLine(d)}\nTechnical Support: http://www.cisco.com/techsupport\nCopyright (c) 1986-2025 by Cisco Systems, Inc.\nCompiled Thu 10-Jul-25 04:12 by mcpre\n\n\n");
                sb.Append($"{d.P.Cpu}\nProcessor board ID {d.Serial}\n\n");
                if (d.StartupText == null)
                    sb.Append("\n         --- System Configuration Dialog ---\n\nWould you like to enter the initial configuration dialog? [yes/no]: no\n\n");
                sb.Append($"\nPress RETURN to get started!\n\n");
                break;
            case Os.NxOs:
                sb.Append($"\n[ 1234.567890] Restarting system.\n\n\nBios Version : {d.P.RomVersion}\n\nBooting {d.P.SysImage}\nTrying to load NX-OS image...\nImage valid\n\nLoading the system software...\n\n");
                sb.Append("System is coming up ... Please wait ...\nStarting Nexus9000 Platform ...\n\n");
                break;
            case Os.Asa:
                sb.Append($"\nRebooting....\n\nCisco Adaptive Security Appliance Software Version {d.P.SwVersion}\n\nType help or '?' for a list of available commands.\n{d.Hostname}> ");
                break;
        }
        return sb.ToString();
    }

    // ======================= SSH / Telnet =======================
    /// <summary>IOS の ssh コマンド。つながれば接続元の端末に Remote を設定する。</summary>
    public string SshFrom(Terminal from, Ip dst, string user, int port, string vrf)
    {
        var d = from.Dev;
        var src = SourceFor(d, vrf ?? "", dst);
        // ip ssh source-interface があれば、そのインターフェースのアドレスから接続する
        if (d.Os == Os.IosXe && d.Cfg.SshSourceIface != null && d.Find(d.Cfg.SshSourceIface) is Iface si && si.Op.Up && si.PrimaryIp != null) src = si.PrimaryIp;
        var target = OwnerOf(dst, vrf ?? "");
        if (src == null || target == null || target.IsHost && port == 22 || !ProbeTcp(d, src.Value, dst, port) || !ProbeTcp(target, dst, src.Value, port, fromPort: port))
            return "% Connection timed out; remote host not responding\n";
        if (target.IsHost) return "% Connection refused by remote host\n";
        var why = VtyRefusal(target, "ssh", src.Value);
        if (why != null) return "% Connection refused by remote host\n";
        int tries = 0;
        string Attempt(string pw)
        {
            if (!VtyAuth(target, user, pw, out var priv))
            {
                tries++;
                int max = target.Cfg.SshRetries ?? 3;
                if (tries >= max)
                {
                    if (target.Cfg.LoginOnFailureLog) Syslog(target, "SEC_LOGIN-4-LOGIN_FAILED", $"Login failed [user: {user}] [Source: {src}] [localport: 22] [Reason: Login Authentication Failed] at {DeviceTime(target):HH:mm:ss} {TzLabel(target)}");
                    return "% Authentication failed.\n";
                }
                from.Ask(d.Os == Os.NxOs ? $"{user}@{dst}'s password: " : "Password: ", Attempt, mask: true);
                return d.Os == Os.NxOs ? "Permission denied, please try again.\n" : "";
            }
            return Attach(from, target, user, src.Value, dst, "ssh");
        }
        from.Ask(d.Os == Os.NxOs ? $"{user}@{dst}'s password: " : "Password: ", Attempt, mask: true);
        return "";
    }

    public string TelnetFrom(Terminal from, Ip dst, int port)
    {
        var d = from.Dev;
        var src = SourceFor(d, "", dst);
        var target = OwnerOf(dst, "");
        var sb = new StringBuilder($"Trying {dst} ... ");
        if (src == null || target == null || !ProbeTcp(d, src.Value, dst, port) || !ProbeTcp(target, dst, src.Value, port, fromPort: port))
            return sb.Append("\n% Connection timed out; remote host not responding\n").ToString();
        if (target.IsHost || port != 23) return sb.Append("\n% Connection refused by remote host\n").ToString();
        var why = VtyRefusal(target, "telnet", src.Value);
        if (why != null) return sb.Append("\n% Connection refused by remote host\n").ToString();
        sb.Append("Open\n");
        if (target.Cfg.BannerMotd != null) sb.Append('\n').Append(Terminal.Nl(target.Cfg.BannerMotd));
        var vty = target.Cfg.Lines.FirstOrDefault(l => l.Kind == "vty");
        bool aaa = target.Cfg.AaaNewModel;
        if (!aaa && vty?.Login == "login")
        {
            if (vty.Password == null) return sb.Append("\nPassword required, but none set\n\n[Connection to " + dst + " closed by foreign host]\n").ToString();
            sb.Append("\n\nUser Access Verification\n\n");
            from.Ask("Password: ", pw => pw == vty.Password ? Attach(from, target, null, src.Value, dst, "telnet", vty.Privilege ?? 1) : "% Bad passwords\n\n[Connection to " + dst + " closed by foreign host]\n", mask: true);
            return sb.ToString();
        }
        sb.Append("\n\nUser Access Verification\n\n");
        from.Ask("Username: ", u =>
        {
            var user = u.Trim();
            from.Ask("Password: ", pw => VtyAuth(target, user, pw, out _) ? Attach(from, target, user, src.Value, dst, "telnet") : "% Authentication failed\n\n[Connection to " + dst + " closed by foreign host]\n", mask: true);
            return "";
        });
        return sb.ToString();
    }

    /// <summary>VTY で接続を拒否する理由(許可なら null)。</summary>
    string VtyRefusal(Device t, string proto, Ip src)
    {
        switch (t.Os)
        {
            case Os.IosXe:
            {
                if (proto == "ssh" && t.Cfg.RsaModulus == null) return "SSH が無効(RSA 鍵がない)";
                var vtys = t.Cfg.Lines.Where(l => l.Kind == "vty").OrderBy(l => l.From).ToList();
                if (vtys.Count == 0) return "VTY 回線がない";
                var line = vtys[0];
                var ti = line.TransportInput ?? "ssh";
                if (!(ti.Contains(proto) || ti == "all")) return $"transport input に {proto} が含まれない";
                if (line.AccessClassIn != null && !AclPermits(t, line.AccessClassIn, new Packet { Src = src, Dst = src, Proto = "tcp" }, count: true)) return "access-class で拒否";
                if (!t.Cfg.AaaNewModel && line.Login == null) return null;
                return null;
            }
            case Os.NxOs:
                if (proto == "telnet" && !t.Cfg.Features.Contains("telnet")) return "feature telnet が無効";
                if (proto == "ssh" && !t.Cfg.Features.Contains("ssh")) return "feature ssh が無効";
                return null;
            case Os.Asa:
            {
                var list = proto == "ssh" ? t.Cfg.Asa.SshAllow : new List<(Ip, Ip, string)>();
                var ing = t.Live.FirstOrDefault(i => i.Op.Up && i.OnSubnet(src)) ?? t.Live.FirstOrDefault(i => i.Cfg.Nameif != null);
                if (!list.Any(a => Pfx.FromMask(a.Item1, a.Item2).Contains(src))) return "ssh の許可(ssh <ネットワーク> <マスク> <nameif>)がない";
                return null;
            }
        }
        return "非対応";
    }

    bool VtyAuth(Device t, string user, string pw, out int priv)
    {
        priv = 1;
        if (t.Os == Os.Asa)
        {
            var u = t.Cfg.Users.GetValueOrDefault(user ?? "");
            if (u == null) return false;
            priv = u.Privilege;
            return u.Hash == "asa:" + pw || CiscoPassword.Verify(u.SecretType, u.Hash, pw);
        }
        var uc = t.Cfg.Users.GetValueOrDefault(user ?? "");
        if (uc == null) return false;
        priv = uc.Privilege;
        return CiscoPassword.Verify(uc.SecretType, uc.Hash, pw) || uc.SecretType == "0" && uc.Hash == pw;
    }

    string Attach(Terminal from, Device target, string user, Ip src, Ip dst, string proto, int? privOverride = null)
    {
        var vt = NewVty(target);
        int vtyNo = from.Net.Devices.SelectMany(x => new[] { x }).Count() % 1;   // 空いている最初の VTY(0)
        string greet = vt switch
        {
            IosSession s when s.Nx => s.NxStartVty(user, src.ToString(), vtyNo),
            IosSession s when s.Asa => s.AsaStartVty(user, src.ToString(), vtyNo),
            IosSession s => s.StartVty(user, null, src.ToString(), vtyNo),
            _ => ""
        };
        if (privOverride != null) vt.Priv = privOverride.Value;
        vt.Origin = from;
        from.Remote = vt;
        if (vt is IosSession ios) ios.FromTarget = dst.ToString();
        Explain(target, "SEC", $"{from.Dev.Hostname} から {target.Hostname}({dst})へ {proto.ToUpperInvariant()} で接続しました(ユーザー {user ?? "(回線パスワード)"})");
        return "\n" + greet;
    }
}
