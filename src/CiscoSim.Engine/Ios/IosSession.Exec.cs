using System.Globalization;
using System.Text;

namespace CiscoSim.Engine;

public sealed partial class IosSession
{
    int _enableTries;

    public void DoEnable(CmdCtx c)
    {
        int lvl = c.A.IntOpt("lvl") ?? 15;
        var cfg = Dev.Cfg;
        bool needPw = cfg.EnableSecretHash != null || cfg.EnablePassword != null;
        // aaa new-model で aaa authentication enable default none 等があれば別だが、ここではローカルの enable secret を使う
        if (!needPw)
        {
            if (IsConsole) { Priv = lvl; Mode = lvl >= 15 ? "priv" : "user"; return; }
            c.Wl("% No password set");
            return;
        }
        _enableTries = 0;
        Ask("Password: ", pw => EnablePw(pw, lvl), mask: true);
    }

    string EnablePw(string pw, int lvl)
    {
        var cfg = Dev.Cfg;
        bool ok = cfg.EnableSecretHash != null ? CiscoPassword.Verify(cfg.EnableSecretType, cfg.EnableSecretHash, pw) : cfg.EnablePassword == pw;
        if (ok) { Priv = lvl; Mode = lvl >= 15 ? "priv" : "user"; return ""; }
        _enableTries++;
        if (_enableTries >= 3) { _enableTries = 0; return "% Bad secrets\n\n"; }
        Ask("Password: ", p => EnablePw(p, lvl), mask: true);
        return "";
    }

    public void Logout(CmdCtx c)
    {
        Closed = true;
        LoggedIn = false;
        Mode = "user";
        if (Origin != null) CloseMessage = $"\n[Connection to {FromTarget} closed by foreign host]\n";
        else CloseMessage = "\n";
    }

    public string FromTarget;   // 接続先として指定されたアドレス(切断メッセージ用)

    // ---------- 拡張 ping(対話形式)----------
    public void ExtendedPing(CmdCtx c)
    {
        var o = new PingOpts();
        bool ext = false;
        string Next(string prompt, Func<string, string> h) { Ask(prompt, h); return ""; }
        Ask("Protocol [ip]: ", proto =>
        {
            if (proto.Trim().Length > 0 && !proto.Trim().Equals("ip", StringComparison.OrdinalIgnoreCase)) return "% Unknown protocol - \"" + proto.Trim() + "\", type \"ping ?\" for help\n";
            return Next("Target IP address: ", tgt =>
            {
                if (!Ip.TryParse(tgt.Trim(), out var ip))
                {
                    var r = Net.ResolveName(Dev, tgt.Trim());
                    if (r == null) return "% Bad IP address\n";
                    ip = r.Value;
                }
                o.Dst = ip;
                return Next("Repeat count [5]: ", rep =>
                {
                    if (int.TryParse(rep.Trim(), out var n) && n > 0) o.Count = n;
                    return Next("Datagram size [100]: ", size =>
                    {
                        if (int.TryParse(size.Trim(), out var s) && s >= 36) o.Size = s;
                        return Next("Timeout in seconds [2]: ", to =>
                        {
                            if (int.TryParse(to.Trim(), out var t)) o.Timeout = t;
                            return Next("Extended commands [n]: ", e =>
                            {
                                ext = e.Trim().StartsWith("y", StringComparison.OrdinalIgnoreCase);
                                if (!ext) return Next("Sweep range of sizes [n]: ", _ => IosExec.PingText(Net, Dev, o, this));
                                return Next("Ingress ping [n]: ", _ => Next("Source address or interface: ", src =>
                                {
                                    var sv = src.Trim();
                                    if (sv.Length > 0)
                                    {
                                        if (Ip.TryParse(sv, out var sip)) o.Src = sip;
                                        else
                                        {
                                            var toks = Grammar.Lex(sv);
                                            var ir = ParseIface(toks, 0, out int consumedTok);
                                            var si = ir == null ? null : IosCli.IfOf(Dev, ir);
                                            if (si == null) return "% Invalid source\n";
                                            o.SrcIf = si;
                                        }
                                    }
                                    return Next("DSCP Value [0]: ", _ => Next("Type of service [0]: ", _ => Next("Set DF bit in IP header? [no]: ", df =>
                                    {
                                        o.Df = df.Trim().StartsWith("y", StringComparison.OrdinalIgnoreCase);
                                        return Next("Validate reply data? [no]: ", _ => Next("Data pattern [0x0000ABCD]: ", _ => Next("Loose, Strict, Record, Timestamp, Verbose[none]: ", _ => Next("Sweep range of sizes [n]: ", _ => IosExec.PingText(Net, Dev, o, this)))));
                                    })));
                                }));
                            });
                        });
                    });
                });
            });
        });
    }

    // ---------- 保存・消去・再起動 ----------
    public void CopyRunStart(CmdCtx c)
    {
        Ask("Destination filename [startup-config]? ", _ =>
        {
            Save();
            return "Building configuration...\n[OK]\n";
        });
    }

    public void SaveConfig(CmdCtx c)
    {
        Save();
        c.Wl("Building configuration...");
        c.Wl("[OK]");
    }

    void Save()
    {
        Dev.StartupText = IosRun.Render(Dev, forStartup: true);
        Dev.StartupSavedAt = Net.Now;
        Dev.StartupSavedBy = User ?? "console";
        Dev.ConfigDirty = false;
        Net.Explain(Dev, "CONFIG", $"{Dev.Hostname}: running-config を startup-config(NVRAM)に保存しました。再起動してもこの設定で起動します。");
    }

    public void CopyStartRun(CmdCtx c)
    {
        Ask("Destination filename [running-config]? ", _ =>
        {
            if (Dev.StartupText == null) return "%Error opening nvram:/startup-config (No such file or directory)\n";
            var errs = Net.ApplyConfigText(Dev, Dev.StartupText, merge: true);
            var bytes = Dev.StartupText.Length;
            return $"{bytes} bytes copied in 0.{bytes % 900 + 100:D3} secs ({bytes * 3} bytes/sec)\n" + errs;
        });
    }

    public void EraseStartup(CmdCtx c)
    {
        Ask("Erasing the nvram filesystem will remove all configuration files! Continue? [confirm]", ans =>
        {
            if (ans.Trim().Length > 0 && !ans.Trim().StartsWith("y", StringComparison.OrdinalIgnoreCase)) return "";
            Dev.StartupText = null;
            Net.Explain(Dev, "CONFIG", $"{Dev.Hostname}: startup-config を消去しました。この状態で再起動すると工場出荷時の設定で起動します。");
            return "[OK]\nErase of nvram: complete\n" + Net.FormatLog(Dev, "SYS-7-NV_BLOCK_INIT", "Initialized the geometry of nvram") + "\n";
        }, confirm: true);
    }

    public void Reload(CmdCtx c)
    {
        Func<string, string> proceed = ans =>
        {
            if (ans.Trim().Length > 0 && !ans.Trim().StartsWith("y", StringComparison.OrdinalIgnoreCase) && !ans.Trim().StartsWith("c", StringComparison.OrdinalIgnoreCase)) return "";
            var o = Net.Reload(Dev, "Reload Command");
            AfterReload();
            return o;
        };
        if (Dev.ConfigDirty)
        {
            Ask("\nSystem configuration has been modified. Save? [yes/no]: ", ans =>
            {
                var a = ans.Trim().ToLowerInvariant();
                if (a.StartsWith("y")) { Save(); }
                else if (!a.StartsWith("n")) return "% Please answer 'yes' or 'no'.\n";
                var pre = a.StartsWith("y") ? "Building configuration...\n[OK]\n" : "";
                Ask("Proceed with reload? [confirm]", proceed, confirm: true);
                return pre;
            });
            return;
        }
        Ask("Proceed with reload? [confirm]", proceed, confirm: true);
    }

    /// <summary>再起動した後: コンソールはログインからやり直し、SSH は切断される。</summary>
    void AfterReload()
    {
        LoggedIn = false;
        Mode = Nx ? "priv" : "user";
        Ifs.Clear();
        if (!IsConsole)
        {
            Closed = true;
            CloseMessage = Origin != null ? $"\nConnection to {FromTarget} closed by remote host.\n" : "\n";
            return;
        }
        if (!Nx) Ask("", _ => StartLogin(), confirm: true);
    }

    public void ClearCounters(CmdCtx c)
    {
        var target = c.A.If("if");
        Ask(target == null ? "Clear \"show interface\" counters on all interfaces [confirm]" : $"Clear \"show interface\" counters on this interface [confirm]", _ =>
        {
            foreach (var i in Dev.Live)
            {
                if (target != null && i.Name != target.Canonical) continue;
                i.InPkts = i.OutPkts = i.InBytes = i.OutBytes = i.InBcast = i.OutBcast = i.InMcast = i.OutMcast = i.InErrors = i.Crc = 0;
                i.CountersCleared = Net.Now;
            }
            Net.Syslog(Dev, "CLEAR-5-COUNTERS", $"Clear counter on {(target == null ? "all interfaces" : "interface " + target.Canonical)} by {User ?? "console"} on {(IsConsole ? "console" : LineName)}");
            return "";
        }, confirm: true);
    }

    public void ClearOspf(CmdCtx c)
    {
        Ask("Reset ALL OSPF processes? [no]: ", ans =>
        {
            if (!ans.Trim().StartsWith("y", StringComparison.OrdinalIgnoreCase)) return "";
            Net.ClearOspf(Dev, c.A.IntOpt("pid"));
            return "";
        });
    }
}
