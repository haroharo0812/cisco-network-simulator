using System.Security.Cryptography;
using System.Text;

namespace CiscoSim.Engine;

/// <summary>ASA の EXEC コマンド(ping / traceroute / packet-tracer / write memory)。</summary>
public static class AsaExec
{
    static Ip? Resolve(CmdCtx c)
    {
        if (c.A.IpOpt("dst") is Ip ip) return ip;
        var h = c.A.Str("host");
        var r = c.Net.ResolveName(c.Dev, h);
        if (r == null) c.Wl($"ERROR: % Invalid Hostname");
        return r;
    }

    public static void Ping(CmdCtx c)
    {
        var dst = Resolve(c);
        if (dst == null) return;
        var d = c.Dev;
        var o = new PingOpts { Dst = dst.Value, Count = c.A.IntOpt("rep") ?? 5, Size = c.A.IntOpt("size") ?? 100, Timeout = c.A.IntOpt("to") ?? 2 };
        var ifn = c.A.Str("ifn");
        if (ifn != null)
        {
            var i = d.Live.FirstOrDefault(x => x.Cfg.Nameif == ifn);
            if (i == null) { c.Wl($"ERROR: % Invalid interface name {ifn}"); return; }
            o.SrcIf = i;
        }
        var sb = new StringBuilder("Type escape sequence to abort.\n");
        sb.Append($"Sending {o.Count}, {o.Size}-byte ICMP Echos to {dst}, timeout is {o.Timeout} seconds:\n");
        var route = c.Net.Lookup(d, "", dst.Value);
        if (route == null && !d.Live.Any(i => i.OnSubnet(dst.Value)))
        {
            sb.Append(new string('?', o.Count)).Append('\n');
            sb.Append($"Success rate is 0 percent (0/{o.Count})\n");
            c.W(sb.ToString());
            return;
        }
        var r = c.Net.Ping(d, o);
        sb.Append(r.Chars).Append('\n');
        if (r.Ok > 0) sb.Append($"Success rate is {r.Ok * 100 / r.Sent} percent ({r.Ok}/{r.Sent}), round-trip min/avg/max = {Math.Max(1, r.Min)}/{Math.Max(1, r.Avg)}/{Math.Max(1, r.Max)} ms\n");
        else sb.Append($"Success rate is 0 percent (0/{r.Sent})\n");
        c.W(sb.ToString());
    }

    public static void PingTcp(CmdCtx c)
    {
        var d = c.Dev;
        var dst = c.A.Ip("dst");
        int port = c.A.Int("port");
        var src = c.A.IpOpt("src") ?? c.Net.SourceFor(d, "", dst) ?? Ip.Zero;
        var sb = new StringBuilder("Type escape sequence to abort.\n");
        sb.Append($"No source specified. Pinging from identity interface.\nSending 5 TCP SYN requests to {dst} port {port}\nfrom {src}, timeout is 2 seconds:\n");
        var target = c.Net.OwnerOf(dst, "");
        bool reach = c.Net.ProbeTcp(d, src, dst, port);
        bool listening = target != null && (target.IsHost ? port is 80 or 443 or 445 or 3389 or 53 : port is 22 or 23 or 443);
        var ch = reach ? (listening ? '!' : 'R') : '?';
        sb.Append(new string(ch, 5)).Append('\n');
        sb.Append(ch == '!' ? "Success rate is 100 percent (5/5), round-trip min/avg/max = 1/1/1 ms\n" : "Success rate is 0 percent (0/5)\n");
        c.W(sb.ToString());
    }

    public static void Trace(CmdCtx c)
    {
        var dst = Resolve(c);
        if (dst == null) return;
        var sb = new StringBuilder("\nType escape sequence to abort.\n");
        sb.Append($"Tracing the route to {dst}\n\n");
        var hops = c.Net.Traceroute(c.Dev, new PingOpts { Dst = dst.Value, Count = 3 }, 1, 30);
        foreach (var h in hops)
        {
            sb.Append($"{h.Ttl,2} ");
            if (h.Ip == null) { sb.Append("* * *\n"); continue; }
            sb.Append(h.Ip).Append(' ');
            sb.Append(string.Join(" ", h.Rtts.Select(r => r < 0 ? "*" : $"{Math.Max(0, r)} msec")));
            sb.Append('\n');
        }
        c.W(sb.ToString());
    }

    public static string WriteMem(CmdCtx c)
    {
        var d = c.Dev;
        d.StartupText = AsaRun.Render(d, forStartup: true);
        d.StartupSavedAt = c.Net.Now;
        d.ConfigDirty = false;
        c.Net.Explain(d, "CONFIG", $"{d.Hostname}: running-config を startup-config に保存しました(write memory)");
        var sum = Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(d.StartupText))).ToLowerInvariant();
        var s = $"{sum[..8]} {sum[8..16]} {sum[16..24]} {sum[24..]}";
        return $"Building configuration...\nCryptochecksum: {s} \n\n{Encoding.UTF8.GetByteCount(d.StartupText)} bytes copied in 0.{d.StartupText.Length % 900 + 100} secs\n[OK]\n";
    }

    /// <summary>packet-tracer input: 仮想のパケットを ASA の処理にかけ、段階(Phase)ごとの判定を表示する。</summary>
    public static void PacketTracer(CmdCtx c)
    {
        var d = c.Dev; var net = c.Net;
        var ifn = c.A.Str("ifn");
        var inIf = d.Live.FirstOrDefault(i => i.Cfg.Nameif == ifn);
        if (inIf == null) { c.Wl($"ERROR: % Invalid interface name"); return; }
        var p = new Packet { Src = c.A.Ip("src"), Dst = c.A.Ip("dst"), Ttl = 64 };
        var proto = c.A.Str("proto") ?? "icmp";
        p.Proto = proto; p.ProtoNum = proto == "tcp" ? 6 : proto == "udp" ? 17 : 1;
        if (proto == "icmp") { p.IcmpType = c.A.Int("type"); p.IcmpCode = c.A.Int("code"); p.IcmpId = 1; }
        else
        {
            p.SPort = c.A.Int("sport");
            p.DPort = c.A.IntOpt("dport") ?? (IosCli.AsaPortNames.TryGetValue(c.A.Str("dportn") ?? "", out var pn) ? pn : 0);
        }
        var hop = new Hop { Dev = d, In = inIf };
        var dec = net.AsaForward(d, inIf, p, hop, side: false, trace: true);
        var sb = new StringBuilder();
        int n = 1;
        foreach (var ph in dec.Phases)
        {
            sb.Append($"\nPhase: {n++}\nType: {ph.Type}\nSubtype: {ph.Subtype}\nResult: {ph.Result}\nConfig:\n");
            if (!string.IsNullOrEmpty(ph.Config)) sb.Append(ph.Config).Append('\n');
            sb.Append("Additional Information:\n");
            if (!string.IsNullOrEmpty(ph.Info)) sb.Append(ph.Info).Append('\n');
        }
        var outName = dec.Out?.Cfg.Nameif ?? (dec.Deliver ? "NP Identity Ifc" : dec.Phases.Any(x => x.Type == "ROUTE-LOOKUP" && x.Result == "ALLOW") ? RouteOut(d, p) : null);
        sb.Append($"\nResult:\ninput-interface: {ifn}\ninput-status: {(inIf.Op.Up ? "up" : "down")}\ninput-line-status: {(inIf.Op.Up ? "up" : "down")}\n");
        if (outName != null)
        {
            var oi = d.Live.FirstOrDefault(i => i.Cfg.Nameif == outName);
            sb.Append($"output-interface: {outName}\noutput-status: {(oi == null || oi.Op.Up ? "up" : "down")}\noutput-line-status: {(oi == null || oi.Op.Up ? "up" : "down")}\n");
        }
        bool allow = dec.Out != null || dec.Deliver;
        sb.Append($"Action: {(allow ? "allow" : "drop")}\n");
        if (!allow) sb.Append($"Drop-reason: {dec.DropReason ?? "(no-route) No route to host"}\n");
        sb.Append('\n');
        c.W(sb.ToString());
        net.Explain(d, "PACKET", $"packet-tracer: {p} は {(allow ? "許可" : "拒否")}。{hop.Note}");
    }

    static string RouteOut(Device d, Packet p) => d.Net.Lookup(d, "", p.Dst)?.Nhs.FirstOrDefault()?.Out?.Cfg.Nameif;
}
