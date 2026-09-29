using System.Text;
using System.Text.RegularExpressions;

namespace CiscoSim.Engine;

/// <summary>NX-OS の端末としての動作(ログイン・パイプ・保存・再起動)。文法は IosCli.NxGrammars。</summary>
public sealed partial class IosSession
{
    const string NxLoginBanner =
        "Cisco Nexus Operating System (NX-OS) Software\n" +
        "TAC support: http://www.cisco.com/tac\n" +
        "Copyright (C) 2002-2025, Cisco and/or its affiliates.\n" +
        "All rights reserved.\n" +
        "The copyrights to certain works contained in this software are\n" +
        "owned by other third parties and used and distributed under their own\n" +
        "licenses, such as open source.  This software is provided \"as is,\" and unless\n" +
        "otherwise stated, there is no warranty, express or implied, including but not\n" +
        "limited to warranties of merchantability and fitness for a particular purpose.\n" +
        "Certain components of this software are licensed under\n" +
        "the GNU General Public License (GPL) version 2.0 or \n" +
        "GNU General Public License (GPL) version 3.0  or the GNU\n" +
        "Lesser General Public License (LGPL) Version 2.1 or \n" +
        "Lesser General Public License (LGPL) Version 2.0. \n" +
        "A copy of each such license is available at\n" +
        "http://www.opensource.org/licenses/gpl-2.0.php and\n" +
        "http://opensource.org/licenses/gpl-3.0.html and\n" +
        "http://www.opensource.org/licenses/lgpl-2.1.php and\n" +
        "http://www.gnu.org/licenses/old-licenses/library.txt.\n";

    string NxGreeting()
    {
        var sb = new StringBuilder("\n");
        if (Dev.Cfg.BannerMotd != null) sb.Append(Nl(Dev.Cfg.BannerMotd));
        sb.Append("\nUser Access Verification\n");
        Ask($"{Dev.Hostname} login: ", u => { _loginUser = u.Trim(); Ask("Password: ", NxLogin, mask: true); return ""; });
        return sb.ToString();
    }

    string NxLogin(string pw)
    {
        var u = Dev.Cfg.Users.GetValueOrDefault(_loginUser ?? "");
        bool ok = u != null && (CiscoPassword.Verify(u.SecretType, u.Hash, pw) || u.SecretType == "0" && u.Hash == pw);
        if (!ok)
        {
            Net.Syslog(Dev, "AUTHPRIV-3-SYSTEM_MSG", $"pam_aaa:Authentication failed for user {_loginUser} from console0 - login[{4000 + Net.ConvergeCount % 1000}]");
            Ask($"{Dev.Hostname} login: ", uu => { _loginUser = uu.Trim(); Ask("Password: ", NxLogin, mask: true); return ""; });
            return "Login incorrect\n";
        }
        NxEnter(u);
        return "\n" + NxLoginBanner;
    }

    void NxEnter(UserCfg u)
    {
        LoggedIn = true;
        User = u.Name;
        NxOperator = u.NxRole == "network-operator";
        Priv = NxOperator ? 1 : 15;
        Mode = "priv";
        LoginTime = Net.Now;
    }

    /// <summary>SSH で入ったとき(認証は接続側で済んでいる)。</summary>
    public string NxStartVty(string user, string fromIp, int vty)
    {
        IsConsole = false;
        LineName = "pts/" + vty;
        VtyNo = vty;
        FromIp = fromIp;
        var u = Dev.Cfg.Users.GetValueOrDefault(user ?? "") ?? new UserCfg { Name = user, NxRole = "network-operator" };
        NxEnter(u);
        var sb = new StringBuilder();
        if (Dev.Cfg.BannerMotd != null) sb.Append(Nl(Dev.Cfg.BannerMotd));
        sb.Append(NxLoginBanner);
        return sb.ToString();
    }

    // ======================= パイプ(NX-OS)=======================
    public static string NxPipe(string output, string pipe)
    {
        var toks = Grammar.Lex(pipe);
        if (toks.Count == 0) return null;
        string[] names = { "begin", "count", "egrep", "exclude", "grep", "head", "include", "last", "no-more", "section", "wc" };
        var kw = toks[0].Text.ToLowerInvariant();
        var matches = names.Where(n => n.StartsWith(kw)).ToList();
        if (matches.Count != 1 && !names.Contains(kw)) return null;
        var cmd = names.Contains(kw) ? kw : matches[0];
        var lines = output.Replace("\r", "").Split('\n').ToList();
        if (lines.Count > 0 && lines[^1] == "") lines.RemoveAt(lines.Count - 1);
        var rest = toks.Count > 1 ? pipe[toks[1].Start..].Trim() : null;
        var sb = new StringBuilder();
        Regex Re(string s)
        {
            try { return new Regex(s ?? ".*"); } catch { return null; }
        }
        switch (cmd)
        {
            case "no-more":
                return output;
            case "count":
                return lines.Count + "\n";
            case "wc":
                return $"{lines.Count} {lines.Sum(l => l.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length)} {lines.Sum(l => l.Length + 1)}\n";
            case "head":
            case "last":
            {
                int n = 10;
                var m = Regex.Match(rest ?? "", @"(?:-n\s*)?(\d+)");
                if (m.Success) n = int.Parse(m.Groups[1].Value);
                var sel = cmd == "head" ? lines.Take(n) : lines.Skip(Math.Max(0, lines.Count - n));
                foreach (var l in sel) sb.Append(l).Append('\n');
                return sb.ToString();
            }
        }
        if (rest == null) return null;
        // grep / egrep のオプション(-i, -v, -c)は最小限
        bool inv = false, icase = false, cnt = false;
        if (cmd is "grep" or "egrep")
        {
            var parts = rest.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
            while (parts.Count > 1 && parts[0].StartsWith('-'))
            {
                foreach (var ch in parts[0][1..]) { if (ch == 'v') inv = true; if (ch == 'i') icase = true; if (ch == 'c') cnt = true; }
                parts.RemoveAt(0);
            }
            rest = string.Join(" ", parts);
        }
        rest = rest.Trim('"');
        Regex re;
        try { re = new Regex(rest, icase ? RegexOptions.IgnoreCase : RegexOptions.None); } catch { return null; }
        switch (cmd)
        {
            case "include":
            case "grep":
            case "egrep":
                var hit = lines.Where(l => re.IsMatch(l) != inv).ToList();
                if (cnt) return hit.Count + "\n";
                foreach (var l in hit) sb.Append(l).Append('\n');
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
            case "section":
            {
                // 一致した行と、それより深く字下げされた続きの行
                int depth = -1;
                foreach (var l in lines)
                {
                    int ind = l.Length - l.TrimStart().Length;
                    if (depth >= 0 && l.Trim().Length > 0 && ind > depth) { sb.Append(l).Append('\n'); continue; }
                    depth = -1;
                    if (re.IsMatch(l)) { sb.Append(l).Append('\n'); depth = ind; }
                }
                break;
            }
        }
        return sb.ToString();
    }

    // ======================= 保存・再起動 =======================
    public void NxCopyRunStart(CmdCtx c)
    {
        Dev.StartupText = NxRun.Render(Dev, forStartup: true);
        Dev.StartupSavedAt = Net.Now;
        Dev.StartupSavedBy = User ?? "admin";
        Dev.ConfigDirty = false;
        Net.Explain(Dev, "CONFIG", $"{Dev.Hostname}: running-config を startup-config に保存しました(copy running-config startup-config)。再起動してもこの設定で起動します。");
        c.Wl("[########################################] 100%");
        c.Wl("Copy complete, now saving to disk (please wait)...");
        c.Wl("Copy complete.");
    }

    public void NxReload(CmdCtx c)
    {
        var warn = Dev.ConfigDirty ? "!!!WARNING! there is unsaved configuration!!!\n" : "";
        Ask("This command will reboot the system. (y/n)?  [n] ", ans =>
        {
            if (!ans.Trim().StartsWith("y", StringComparison.OrdinalIgnoreCase)) return "";
            var o = Net.Reload(Dev, "Reset Requested by CLI command reload");
            AfterReload();
            return o + (IsConsole ? Greeting() : "");
        });
        c.W(warn);
    }

    public void NxLogout(CmdCtx c)
    {
        Closed = true;
        LoggedIn = false;
        Mode = "priv";
        CloseMessage = Origin != null ? $"\nConnection to {FromTarget} closed.\n" : "\n";
    }
}
