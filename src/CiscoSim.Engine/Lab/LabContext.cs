using System.Text;
using System.Text.RegularExpressions;

namespace CiscoSim.Engine;

/// <summary>学習用の実行環境(ネットワーク＋各機器のコンソール)。画面とテストで共通に使う。</summary>
public sealed class LabContext
{
    public Network Net { get; private set; }
    readonly Dictionary<Device, ConsoleLine> _consoles = new();
    public bool AutoLogin = true;
    /// <summary>コマンドを実行した記録(採点で「このコマンドを打ったか」を見る)。</summary>
    public readonly List<(Device Dev, string Cmd, string Output, string Prompt)> Journal = new();
    public event Action<Device, string> Output;
    public event Action ResetDone;

    public LabContext(bool loadConfigs = true) { Reset(loadConfigs); }

    public void Reset(bool loadConfigs = true)
    {
        _consoles.Clear();
        Journal.Clear();
        Net = Topology.Build(loadConfigs);
        IosShow.TerminalsProvider = n => _consoles.Values.SelectMany(c => Chain(c.Root));
        ResetDone?.Invoke();
    }

    static IEnumerable<Terminal> Chain(Terminal t)
    {
        while (t != null) { yield return t; t = t.Remote; }
    }

    public Device this[string name] => Net[name];

    /// <summary>機器のコンソール(なければ作って、必要ならログインまで済ませる)。</summary>
    public ConsoleLine Console(Device d, bool login = true)
    {
        if (_consoles.TryGetValue(d, out var c)) return c;
        var t = Net.NewConsole(d);
        c = new ConsoleLine(d, t);
        _consoles[d] = c;
        c.Root.Greeting();
        if (login && AutoLogin) Login(c);
        return c;
    }

    public bool HasConsole(Device d) => _consoles.ContainsKey(d);
    public IEnumerable<ConsoleLine> Consoles => _consoles.Values;

    /// <summary>ログインの問い返しに答える(Press RETURN → ユーザー名 → パスワード)。応答の文字列を返す。</summary>
    public string Login(ConsoleLine c)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < 8; i++)
        {
            var t = c.Active;
            var p = t.Prompt;
            if (!t.Waiting) break;
            if (p.StartsWith("Username", StringComparison.OrdinalIgnoreCase) || p.EndsWith("login: ")) { sb.Append(p).Append(Topology.User).Append('\n'); sb.Append(c.Submit(Topology.User)); }
            else if (p.StartsWith("Password", StringComparison.OrdinalIgnoreCase)) { sb.Append(p).Append('\n'); sb.Append(c.Submit(Topology.Password)); }
            else if (t.ConfirmOnly || p.Length == 0) sb.Append(c.Submit(""));
            else break;
        }
        return sb.ToString();
    }

    /// <summary>機器で 1 行を実行して出力を返す。</summary>
    public string Run(string device, string command)
    {
        var d = Net[device] ?? throw new ArgumentException("機器がありません: " + device);
        var c = Console(d);
        var prompt = c.Prompt;
        var o = c.Submit(command);
        Journal.Add((c.Active.Dev, command, o, prompt));
        Output?.Invoke(d, o);
        return o;
    }

    /// <summary>
    /// 複数行の手順を実行する。各行は「機器名: コマンド」。機器名を省略した行は直前の機器。
    /// 「!」で始まる行は画面操作(障害の注入など)。
    /// </summary>
    public string RunScript(string script, string defaultDevice = null)
    {
        var sb = new StringBuilder();
        var cur = defaultDevice;
        foreach (var raw in script.Replace("\r", "").Split('\n'))
        {
            var line = raw.TrimEnd();
            if (line.Trim().Length == 0) continue;
            if (line.TrimStart().StartsWith("!!")) continue;
            if (line.StartsWith("!")) { sb.Append(Fault(line[1..].Trim())); continue; }
            var m = Regex.Match(line, @"^([A-Z][A-Z0-9\-]+):\s?(.*)$");
            if (m.Success && Net[m.Groups[1].Value] != null) { cur = m.Groups[1].Value; line = m.Groups[2].Value; }
            if (cur == null) continue;
            sb.Append(Run(cur, line));
        }
        return sb.ToString();
    }

    public static (string Device, string Command) Split(string line)
    {
        var m = Regex.Match(line, @"^([A-Z][A-Z0-9\-]+):\s?(.*)$");
        return m.Success ? (m.Groups[1].Value, m.Groups[2].Value) : (null, line);
    }

    // ======================= 障害の注入 =======================
    /// <summary>
    /// 障害・操作の注入。例:
    ///   CUT HQ-DIST-01 HundredGigE1/0/51      ケーブル断
    ///   RESTORE HQ-DIST-01 HundredGigE1/0/51  ケーブル復旧
    ///   POWER HQ-CORE-01 off|on               電源断・復旧
    ///   MOVE PC-SALES-01 HQ-ACC-01 GigabitEthernet1/0/5   PC を別のポートにつなぎ替える
    ///   ROGUE HQ-ACC-01 GigabitEthernet1/0/2  持ち込みスイッチを接続(BPDU を出す機器)
    ///   RENEW PC-SALES-01                     ipconfig /renew 相当
    /// </summary>
    public string Fault(string spec)
    {
        var t = spec.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (t.Length == 0) return "";
        var op = t[0].ToUpperInvariant();
        try
        {
            switch (op)
            {
                case "CUT":
                case "RESTORE":
                {
                    var i = Net[t[1]].Find(string.Join(" ", t.Skip(2)));
                    if (i?.Link == null) return $"(障害注入) {t[1]} {string.Join(" ", t.Skip(2))} にケーブルがありません\n";
                    i.Link.Cut = op == "CUT";
                    var peer = i.PeerIface;
                    Net.Explain(i.Dev, "FAULT", op == "CUT" ? $"ケーブル断: {i.Dev.Hostname} {i.Short} ― {peer.Dev.Hostname} {peer.Short}" : $"ケーブル復旧: {i.Dev.Hostname} {i.Short} ― {peer.Dev.Hostname} {peer.Short}");
                    Net.Touch();
                    return $"(障害注入) {(op == "CUT" ? "ケーブルを抜きました" : "ケーブルを挿しました")}: {i.Dev.Hostname} {i.Name} ― {peer.Dev.Hostname} {peer.Name}\n";
                }
                case "POWER":
                {
                    var d = Net[t[1]];
                    bool on = t.Length > 2 && t[2].Equals("on", StringComparison.OrdinalIgnoreCase);
                    if (on && !d.PoweredOn) return Net.Reload(d, "PowerOn");
                    d.PoweredOn = on;
                    Net.Explain(d, "FAULT", on ? $"{d.Hostname} の電源を入れました" : $"{d.Hostname} の電源が落ちました");
                    Net.Touch();
                    return $"(障害注入) {d.Hostname} の電源を{(on ? "入れました" : "切りました")}\n";
                }
                case "MOVE":
                {
                    var host = Net[t[1]];
                    var nic = host.Ifaces.First(x => x.Kind == IfKind.Nic);
                    var sw = Net[t[2]];
                    var port = sw.Find(t[3]);
                    if (port == null || port.Link != null) return "(障害注入) 移動先のポートが使えません\n";
                    if (nic.Link != null) { var old = nic.Link; old.A.Link = null; old.B.Link = null; Net.Links.Remove(old); }
                    Net.Connect(host, nic.Name, sw, port.Name);
                    Net.Explain(host, "FAULT", $"{host.Name} を {sw.Hostname} {port.Short} につなぎ替えました");
                    Net.Touch();
                    return $"(操作) {host.Name} を {sw.Hostname} {port.Name} につなぎ替えました\n";
                }
                case "RENEW":
                {
                    var host = Net[t[1]];
                    host.Host.Released = false;
                    var why = Net.Dora(host);
                    Net.Touch();
                    return why == null ? "" : $"(操作) DHCP の再取得に失敗: {why}\n";
                }
                case "HOSTMAC":
                {
                    var host = Net[t[1]];
                    var nic = host.Ifaces.First(x => x.Kind == IfKind.Nic);
                    nic.Mac = Mac.TryParse(t[2], out var m) ? m : nic.Mac.Add(0x1111);
                    Net.Explain(host, "FAULT", $"{host.Name} を別の PC({nic.Mac})に入れ替えました");
                    Net.Touch();
                    return $"(操作) {host.Name} の機器を入れ替えました(MAC {nic.Mac})\n";
                }
            }
        }
        catch (Exception ex) { return $"(障害注入の失敗) {ex.Message}\n"; }
        return $"(障害注入) 不明な操作: {spec}\n";
    }
}
