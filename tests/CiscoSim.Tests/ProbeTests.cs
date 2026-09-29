using System.Text;
using CiscoSim.Engine;

namespace CiscoSim.Tests;

/// <summary>開発中の確認用(出力をファイルに書き出す)。PROBE_SCRIPT の「\n」区切りの各行を「機器名: コマンド」として実行する。</summary>
public class ProbeTests
{
    [Fact(Skip = "手動確認用")]
    public void Dump()
    {
        var sb = new StringBuilder();
        var lab = new LabContext();
        foreach (var kv in lab.Net.StartupErrors) sb.Append($"### STARTUP ERRORS {kv.Key.Name}\n{kv.Value}\n");
        var script = (Environment.GetEnvironmentVariable("PROBE_SCRIPT") ?? "").Replace("\\n", "\n");
        string cur = null;
        foreach (var line in script.Split('\n'))
        {
            if (line.Trim().Length == 0) continue;
            if (line.StartsWith("!")) { sb.Append(lab.Fault(line[1..])); continue; }
            if (line.StartsWith("?"))
            {
                // ?機器 宛先 → 1 発ずつの経路と失敗理由
                var t = line[1..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var r = lab.Net.Ping(lab[t[0]], new PingOpts { Dst = Ip.Parse(t[1]), Count = 2 });
                foreach (var w in r.All)
                {
                    sb.AppendLine($"### {t[0]} -> {t[1]} delivered={w.Delivered} fail={w.Fail} at={w.FailAt?.Name}");
                    foreach (var h in w.Hops) sb.AppendLine($"    {h.Dev?.Name} in={h.In?.Name} out={h.Out?.Name} {h.Note}");
                }
                continue;
            }
            if (line.StartsWith("#"))
            {
                // #機器 宛先 ポート → TCP 接続の行きと帰り
                var t = line[1..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                lab.Net.PacketTraced += (f, b, _, _) =>
                {
                    foreach (var w in new[] { f, b }.Where(x => x != null))
                    {
                        sb.AppendLine($"### tcp delivered={w.Delivered} to={w.To?.Name} fail={w.Fail} at={w.FailAt?.Name}");
                        foreach (var h in w.Hops) sb.AppendLine($"    {h.Dev?.Name} in={h.In?.Name} out={h.Out?.Name} {h.Note}");
                    }
                };
                sb.AppendLine($"result={lab.Net.TcpConnect(lab[t[0]], Ip.Parse(t[1]), int.Parse(t[2]))}");
                continue;
            }
            var (dv, cmd) = LabContext.Split(line);
            if (dv != null) cur = dv;
            if (cur == null) continue;
            var cl = lab.Console(lab[cur]);
            sb.Append($"{cl.Prompt}{cmd}\n");
            sb.Append(lab.Run(cur, cmd));
        }
        File.WriteAllText(Environment.GetEnvironmentVariable("PROBE_OUT") ?? "probe.txt", sb.ToString());
    }
}
