using System.Text;

namespace CiscoSim.Engine;

/// <summary>ASA の端末としての動作(ログイン・enable・SSH)。文法は IosCli.AsaGrammars。</summary>
public sealed partial class IosSession
{
    bool AsaAaa(string kind) => Dev.Cfg.AaaLines.Any(l => l.StartsWith($"aaa authentication {kind} console LOCAL"));
    bool AsaAutoEnable => Dev.Cfg.AaaLines.Any(l => l.StartsWith("aaa authorization exec LOCAL auto-enable"));

    string AsaGreeting()
    {
        var sb = new StringBuilder("\n");
        if (Dev.Cfg.BannerMotd != null) sb.Append(Nl(Dev.Cfg.BannerMotd));
        if (AsaAaa("serial"))
        {
            sb.Append("User Access Verification\n\n");
            Ask("Username: ", u => { _loginUser = u.Trim(); Ask("Password: ", AsaLocalLogin, mask: true); return ""; });
            return sb.ToString();
        }
        sb.Append("Type help or '?' for a list of available commands.\n");
        LoggedIn = true; User = null; Priv = 1; Mode = "user"; LoginTime = Net.Now;
        return sb.ToString();
    }

    string AsaLocalLogin(string pw)
    {
        var u = Dev.Cfg.Users.GetValueOrDefault(_loginUser ?? "");
        bool ok = u != null && CiscoPassword.Verify(u.SecretType, u.Hash, pw);
        if (!ok)
        {
            _loginTries++;
            Net.Syslog(Dev, "ASA-6-113015", $"AAA user authentication Rejected : reason = Invalid password : local database : user = {_loginUser}");
            if (_loginTries >= 3) { _loginTries = 0; return "Login failed\n" + AsaGreeting(); }
            Ask("Username: ", uu => { _loginUser = uu.Trim(); Ask("Password: ", AsaLocalLogin, mask: true); return ""; });
            return "Login failed\n";
        }
        _loginTries = 0;
        AsaEnter(u, "console");
        return "Type help or '?' for a list of available commands.\n";
    }

    void AsaEnter(UserCfg u, string from)
    {
        LoggedIn = true;
        User = u.Name;
        Priv = AsaAutoEnable ? u.Privilege : 1;
        Mode = Priv >= 15 ? "priv" : "user";
        LoginTime = Net.Now;
        Net.Syslog(Dev, "ASA-6-113012", $"AAA user authentication Successful : local database : user = {u.Name}");
        Net.Syslog(Dev, "ASA-6-605005", $"Login permitted from {from} to {(from == "console" ? "console" : "inside:" + Dev.Live.FirstOrDefault(i => i.Cfg.Nameif == "inside")?.PrimaryIp + "/ssh")} for user \"{u.Name}\"");
    }

    public string AsaStartVty(string user, string fromIp, int vty)
    {
        IsConsole = false;
        LineName = "ssh" + vty;
        VtyNo = vty;
        FromIp = fromIp;
        var u = Dev.Cfg.Users.GetValueOrDefault(user ?? "") ?? new UserCfg { Name = user, Privilege = 1 };
        AsaEnter(u, fromIp);
        var sb = new StringBuilder();
        if (Dev.Cfg.BannerMotd != null) sb.Append(Nl(Dev.Cfg.BannerMotd));
        sb.Append("Type help or '?' for a list of available commands.\n");
        return sb.ToString();
    }

    public void AsaEnable(CmdCtx c)
    {
        var a = Dev.Cfg.Asa;
        int tries = 0;
        string Try(string pw)
        {
            bool ok = a.EnablePasswordHash == null ? pw.Length == 0 : CiscoPassword.VerifyAsaPbkdf2(a.EnablePasswordHash, pw);
            if (ok) { Priv = 15; Mode = "priv"; Net.Syslog(Dev, "ASA-5-502103", $"User priv level changed: Uname: {User ?? "enable_1"} From: 1 To: 15"); return ""; }
            if (++tries >= 3) return "Invalid password\n";
            Ask("Password: ", Try, mask: true);
            return "Invalid password\n";
        }
        if (a.EnablePasswordHash == null)
        {
            // enable パスワード未設定: 初回は新しいパスワードの設定を求められる(9.x)
            Ask("The enable password is not set.  Please set it now.\nEnter  Password: ", p1 =>
            {
                Ask("Repeat Password: ", p2 =>
                {
                    if (p1 != p2) return "Passwords do not match.\n";
                    a.EnablePasswordHash = CiscoPassword.AsaPbkdf2(p1);
                    Priv = 15; Mode = "priv";
                    Dev.ConfigDirty = true;
                    return "Note: Save your configuration so that the password persists across reboots\n(\"write memory\" or \"copy running-config startup-config\").\n";
                }, mask: true);
                return "";
            }, mask: true);
            return;
        }
        Ask("Password: ", Try, mask: true);
    }

    public void AsaLogout(CmdCtx c)
    {
        Closed = true;
        LoggedIn = false;
        Mode = "user";
        CloseMessage = Origin != null ? $"\n[Connection to {FromTarget} closed by foreign host]\n" : "\nLogoff\n\n";
        if (Origin == null) Net.Syslog(Dev, "ASA-5-611103", $"User logged out: Uname: {User ?? "enable_15"}");
    }
}
