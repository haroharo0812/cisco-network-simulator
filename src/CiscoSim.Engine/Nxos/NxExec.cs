using System.Globalization;
using System.Text;

namespace CiscoSim.Engine;

/// <summary>NX-OS の EXEC コマンド(ping / traceroute は Linux 形式の出力)。</summary>
public static class NxExec
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static Ip? Resolve(CmdCtx c)
    {
        if (c.A.IpOpt("dst") is Ip ip) return ip;
        var host = c.A.Str("host");
        var r = c.Net.ResolveName(c.Dev, host);
        if (r == null) c.Wl($"ping: unknown host {host}");
        return r;
    }

    static string Ms(double v) => v < 10 ? v.ToString("0.###", Inv) : v.ToString("0.##", Inv);

    static bool Source(CmdCtx c, PingOpts o)
    {
        if (c.A.If("srcif") is IfRef sr)
        {
            var si = IosCli.IfOf(c.Dev, sr);
            if (si == null || si.PrimaryIp == null) { c.Wl("ping: can't find source interface"); return false; }
            o.SrcIf = si;
        }
        if (c.A.IpOpt("srcip") is Ip sip)
        {
            if (!c.Dev.Live.Any(i => i.OwnsIp(sip))) { c.Wl($"ping: bind: Cannot assign requested address"); return false; }
            o.Src = sip;
        }
        return true;
    }

    static string Vrf(CmdCtx c) => c.A.Str("vrf") is string v && v != "default" ? v : "";

    public static void Ping(CmdCtx c)
    {
        var dst = Resolve(c);
        if (dst == null) return;
        var vrf = Vrf(c);
        if (vrf != "" && !c.Cfg.Vrfs.ContainsKey(vrf)) { c.Wl($"% VRF {vrf} is not configured"); return; }
        int size = c.A.IntOpt("size") ?? 56;
        var o = new PingOpts { Dst = dst.Value, Vrf = vrf, Count = c.A.IntOpt("cnt") ?? 5, Size = size + 28, Df = c.A.Has("df-bit") };
        if (!Source(c, o)) return;
        var sb = new StringBuilder();
        sb.Append($"PING {dst} ({dst}): {size} data bytes\n");
        var r = c.Net.Ping(c.Dev, o);
        var ok = new List<double>();
        for (int k = 0; k < r.Sent; k++)
        {
            var rtt = k < r.Rtts.Count ? r.Rtts[k] : -1;
            if (rtt >= 0)
            {
                int ttl = 255 - Math.Max(0, (r.Last?.Hops.Count ?? 2) - 1);
                if (c.Net.OwnerOf(dst.Value, vrf) is Device dd && dd.IsHost) ttl = 128 - Math.Max(0, (r.Last?.Hops.Count ?? 2) - 1);
                sb.Append($"{size + 8} bytes from {dst}: icmp_seq={k} ttl={ttl} time={Ms(rtt)} ms\n");
                ok.Add(rtt);
            }
            else sb.Append($"Request {k} timed out\n");
        }
        sb.Append($"\n--- {dst} ping statistics ---\n");
        double loss = r.Sent == 0 ? 0 : (r.Sent - ok.Count) * 100.0 / r.Sent;
        sb.Append($"{r.Sent} packets transmitted, {ok.Count} packets received, {loss.ToString("0.00", Inv)}% packet loss\n");
        if (ok.Count > 0) sb.Append($"round-trip min/avg/max = {Ms(ok.Min())}/{Ms(ok.Average())}/{Ms(ok.Max())} ms\n");
        c.W(sb.ToString());
    }

    public static void Trace(CmdCtx c)
    {
        var dst = Resolve(c);
        if (dst == null) return;
        var o = new PingOpts { Dst = dst.Value, Vrf = Vrf(c), Count = 3 };
        if (!Source(c, o)) return;
        var sb = new StringBuilder();
        sb.Append($"traceroute to {dst} ({dst}), 30 hops max, 40 byte packets\n");
        var hops = c.Net.Traceroute(c.Dev, o, 1, 30);
        foreach (var h in hops)
        {
            sb.Append($"{h.Ttl,2}  ");
            if (h.Ip == null) { sb.Append("* * *\n"); continue; }
            sb.Append($"{h.Ip} ({h.Ip}) ");
            sb.Append(string.Join(" ", h.Rtts.Select(v => v < 0 ? "*" : $" {Ms(v + 0.1 + (h.Ttl % 3) * 0.137)} ms")));
            if (h.Flag != null) sb.Append(' ').Append(h.Flag);
            sb.Append('\n');
        }
        c.W(sb.ToString());
    }

    /// <summary>ssh [ユーザー@]ホスト [vrf 名前]</summary>
    public static void Ssh(CmdCtx c)
    {
        var target = c.A.Str("target");
        string user = c.S.User ?? "admin";
        int at = target.IndexOf('@');
        if (at >= 0) { user = target[..at]; target = target[(at + 1)..]; }
        if (!Ip.TryParse(target, out var ip))
        {
            var r = c.Net.ResolveName(c.Dev, target);
            if (r == null) { c.Wl($"ssh: Could not resolve hostname {target}: Name or service not known"); return; }
            ip = r.Value;
        }
        c.W(c.Net.SshFrom(c.S, ip, user, 22, Vrf(c)));
    }

    public static void Dir(CmdCtx c)
    {
        var d = c.Dev;
        var t = c.Net.DeviceTime(d).AddDays(-30);
        string ts(DateTime x) => x.ToString("MMM dd HH:mm:ss yyyy", Inv);
        var img = d.P.SysImage.Replace("bootflash:///", "");
        var sb = new StringBuilder();
        sb.Append($"       4096    {ts(t)}  .rpmstore/\n");
        sb.Append($"       4096    {ts(t)}  .swtam/\n");
        sb.Append($"      {(d.StartupText?.Length ?? 0),5}    {ts(d.StartupSavedAt == default ? t : c.Net.DeviceTime(d) - (c.Net.Now - d.StartupSavedAt))}  startup-cfg\n");
        sb.Append($" 2084654592    {ts(t)}  {img}\n");
        sb.Append($"       4096    {ts(t)}  scripts/\n\n");
        sb.Append("Usage for bootflash://sup-local\n 3254534144 bytes used\n112573128704 bytes free\n115827662848 bytes total\n");
        c.W(sb.ToString());
    }
}
