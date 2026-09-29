using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace CiscoSim.Engine;

/// <summary>Windows のコマンド プロンプト(日本語版)。ipconfig / ping / tracert / arp / nslookup / netsh など。</summary>
public sealed class HostShell : Terminal
{
    public HostShell(Device d) { Dev = d; LoggedIn = true; User = d.P.Pid == "SERVER" ? "Administrator" : "user01"; Priv = 15; }
    public bool LoggedIn;
    /// <summary>PowerShell を起動している(powershell → exit で戻る)。</summary>
    public bool Ps;
    public override string BasePrompt => Ps ? $@"PS C:\Users\{User}> " : $@"C:\Users\{User}>";
    public override int PageLength => 0;

    public override string Greeting() => "Microsoft Windows [Version 10.0.26100.4652]\n(c) Microsoft Corporation. All rights reserved.\n\n";

    public override string Help(string line) => "";
    public override string Complete(string line) => null;

    protected override string Execute(string line)
    {
        var raw = line.Trim();
        if (raw.Length == 0) return "";
        LastCanonical = System.Text.RegularExpressions.Regex.Replace(raw.ToLowerInvariant(), @"\s+", " ");
        var args = Tokens(raw);
        var cmd = args[0].ToLowerInvariant();
        if (cmd.EndsWith(".exe")) cmd = cmd[..^4];
        if (cmd == "powershell" && !Ps)
        {
            Ps = true;
            return "Windows PowerShell\nCopyright (C) Microsoft Corporation. All rights reserved.\n\n新機能と改善のために最新の PowerShell をインストールしてください!https://aka.ms/PSWindows\n\n";
        }
        if (cmd == "exit" && Ps) { Ps = false; return "\n"; }
        bool cmdlet = cmd.Contains('-') && Regex.IsMatch(cmd, @"^[a-z]+-[a-z0-9]+$");
        if (cmdlet && !Ps)
            return $"'{args[0]}' は、内部コマンドまたは外部コマンド、\n操作可能なプログラムまたはバッチ ファイルとして認識されていません。\n\n";
        if (Ps && cmdlet && cmd is not ("get-dhcpserverv4scope" or "get-dhcpserverv4lease" or "test-netconnection" or "get-netipaddress" or "resolve-dnsname"))
            return PsNotFound(args[0]);
        try
        {
            return cmd switch
            {
                "ipconfig" => Ipconfig(args),
                "ping" => Ping(args),
                "tracert" => Tracert(args),
                "arp" => Arp(args),
                "nslookup" => Nslookup(args),
                "hostname" => Dev.Name + "\n",
                "netsh" => Netsh(raw, args),
                "cls" => "\u000C",
                "route" => RoutePrint(),
                "getmac" => Getmac(),
                "get-dhcpserverv4scope" => DhcpScopes(),
                "get-dhcpserverv4lease" => DhcpLeases(args),
                "test-netconnection" => TestNet(args),
                "get-netipaddress" => GetNetIp(),
                "resolve-dnsname" => Nslookup(new List<string> { "nslookup", args.Count > 1 ? args[1] : "" }),
                "help" or "/?" => HelpText(),
                "exit" => Exit(),
                _ => $"'{args[0]}' は、内部コマンドまたは外部コマンド、\n操作可能なプログラムまたはバッチ ファイルとして認識されていません。\n"
            } + "\n";
        }
        catch (Exception ex) { return $"(シミュレーター内部エラー) {ex.Message}\n"; }
    }

    string Exit()
    {
        return "";
    }

    static string PsNotFound(string w) =>
        $"{w} : 用語 '{w}' は、コマンドレット、関数、スクリプト ファイル、または操作可能なプログラムの名前として認識されません。名前が正しく記述されていることを確認し、パスが含まれている場合はそのパスが正しいことを確認してから、再試行してください。\n" +
        $"発生場所 行:1 文字:1\n+ {w}\n+ {new string('~', w.Length)}\n    + CategoryInfo          : ObjectNotFound: ({w}:String) [], CommandNotFoundException\n    + FullyQualifiedErrorId : CommandNotFoundException\n \n";

    /// <summary>Test-NetConnection 宛先 [-Port 番号](TCP の到達性、ポートなしは ICMP)。</summary>
    string TestNet(List<string> args)
    {
        if (args.Count < 2) return "";
        var host = args[1];
        int k = args.FindIndex(a => a.Equals("-Port", StringComparison.OrdinalIgnoreCase));
        int port = k >= 0 && k + 1 < args.Count && int.TryParse(args[k + 1], out var pn) ? pn : 0;
        Ip ip;
        if (!Ip.TryParse(host, out ip))
        {
            var r = Net.ResolveName(Dev, host);
            if (r == null) return $"警告: Name resolution of {host} failed\n";
            ip = r.Value;
        }
        var (src, _, _) = Network.HostAddr(Dev);
        var sb = new StringBuilder("\n");
        sb.Append($"ComputerName     : {host}\nRemoteAddress    : {ip}\n");
        if (port > 0)
        {
            bool ok = src != null && Net.TcpConnect(Dev, ip, port);
            // 宛先が NAT の公開アドレスでもよいように、パケットが実際に届いた機器で判定する
            var target = ok ? Net.LastTrace?.To : null;
            bool listening = ok && target != null && (target.IsHost ? port is 80 or 443 or 445 or 3389 or 53 or 88 or 389 : port is 22 or 443);
            if (!listening) sb.Insert(0, $"警告: TCP connect to ({ip} : {port}) failed\n");
            sb.Append($"RemotePort       : {port}\nInterfaceAlias   : {Dev.Host.AdapterName}\nSourceAddress    : {src}\nTcpTestSucceeded : {(listening ? "True" : "False")}\n\n");
        }
        else
        {
            var r = Net.Ping(Dev, new PingOpts { Dst = ip, Count = 1 });
            if (r.Ok == 0) sb.Insert(0, $"警告: Ping to {ip} failed with status: TimedOut\n");
            sb.Append($"InterfaceAlias         : {Dev.Host.AdapterName}\nSourceAddress          : {src}\nPingSucceeded          : {(r.Ok > 0 ? "True" : "False")}\nPingReplyDetails (RTT) : {(r.Ok > 0 ? Math.Max(1, r.Avg) : 0)} ms\n\n");
        }
        return sb.ToString();
    }

    string GetNetIp()
    {
        var (ip, mask, _) = Network.HostAddr(Dev);
        if (ip == null) return "";
        var h = Dev.Host;
        return $"\nIPAddress         : {ip}\nInterfaceIndex    : 12\nInterfaceAlias    : {h.AdapterName}\nAddressFamily     : IPv4\nType              : Unicast\nPrefixLength      : {mask.Value.MaskLen()}\nPrefixOrigin      : {(h.Dhcp ? (h.Apipa && h.LeaseIp == null ? "WellKnown" : "Dhcp") : "Manual")}\nSuffixOrigin      : {(h.Dhcp ? (h.Apipa && h.LeaseIp == null ? "Link" : "Dhcp") : "Manual")}\nAddressState      : Preferred\nValidLifetime     : {(h.Dhcp && h.LeaseIp != null ? "7.23:59:12" : "Infinite ([TimeSpan]::MaxValue)")}\nPreferredLifetime : {(h.Dhcp && h.LeaseIp != null ? "7.23:59:12" : "Infinite ([TimeSpan]::MaxValue)")}\nSkipAsSource      : False\nPolicyStore       : ActiveStore\n\n";
    }

    static List<string> Tokens(string s)
    {
        var res = new List<string>();
        foreach (Match m in Regex.Matches(s, "\"([^\"]*)\"|(\\S+)")) res.Add(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value);
        return res;
    }

    static string HelpText() =>
        "利用できるコマンド(シミュレーター):\n" +
        "  ipconfig [/all | /release | /renew]        IP 構成の表示・DHCP の解放と再取得\n" +
        "  ping [-n 回数] [-l サイズ] [-f] ホスト       疎通確認(ICMP エコー)\n" +
        "  tracert [-d] [-h 最大ホップ] ホスト           経路の確認\n" +
        "  arp -a                                    ARP キャッシュ\n" +
        "  nslookup 名前                              DNS の問い合わせ\n" +
        "  netsh interface ipv4 set address name=\"イーサネット\" static IP マスク ゲートウェイ\n" +
        "  netsh interface ipv4 set address name=\"イーサネット\" source=dhcp\n" +
        "  route print / getmac / hostname / cls\n" +
        "  powershell                                PowerShell を起動(exit でコマンド プロンプトに戻る)\n" +
        "  (PowerShell)Test-NetConnection 宛先 [-Port 番号] / Get-NetIPAddress / Resolve-DnsName 名前\n" +
        "  (PowerShell)Get-DhcpServerv4Scope / Get-DhcpServerv4Lease -ScopeId <ネットワーク>(DHCP サーバーのみ)\n";

    // ======================= ipconfig =======================
    string Ipconfig(List<string> args)
    {
        var h = Dev.Host;
        var opt = args.Count > 1 ? args[1].ToLowerInvariant() : "";
        var nic = Network.HostNic(Dev);
        var sb = new StringBuilder();
        if (opt == "/release")
        {
            if (!h.Dhcp) return "\nWindows IP 構成\n\nアダプター イーサネット は DHCP が有効ではありません。\n";
            Net.DhcpRelease(Dev);
            opt = "";
            sb.Append("\nWindows IP 構成\n\n");
            AdapterBlock(sb, nic, all: false);
            return sb.ToString();
        }
        if (opt == "/renew")
        {
            if (!h.Dhcp) return "\nWindows IP 構成\n\nアダプター イーサネット は DHCP が有効ではありません。\n";
            h.Released = false;
            var why = Net.Dora(Dev);
            Net.Touch();
            sb.Append("\nWindows IP 構成\n\n");
            if (h.LeaseIp == null)
            {
                sb.Append($"イーサネット の操作中にエラーが発生しました: DHCP サーバーに接続できません。要求はタイムアウトしました。\n");
                sb.Append($"(シミュレーター注記: {why})\n\n");
            }
            AdapterBlock(sb, nic, all: false);
            return sb.ToString();
        }
        if (opt is "/flushdns") return "\nWindows IP 構成\n\nDNS リゾルバー キャッシュは正常にフラッシュされました。\n";
        bool all = opt == "/all";
        sb.Append("\nWindows IP 構成\n\n");
        if (all)
        {
            var dom = h.Dhcp ? h.LeaseDomain : h.DnsSuffix;
            sb.Append($"   ホスト名. . . . . . . . . . . . . . .: {Dev.Name}\n");
            sb.Append($"   プライマリ DNS サフィックス . . . . . . .: {(dom ?? "corp.example.com")}\n");
            sb.Append("   ノード タイプ . . . . . . . . . . . .: ハイブリッド\n");
            sb.Append("   IP ルーティング有効 . . . . . . . . .: いいえ\n");
            sb.Append("   WINS プロキシ有効 . . . . . . . . . .: いいえ\n");
            sb.Append($"   DNS サフィックス検索一覧. . . . . . .: {(dom ?? "corp.example.com")}\n\n");
        }
        AdapterBlock(sb, nic, all);
        return sb.ToString();
    }

    void AdapterBlock(StringBuilder sb, Iface nic, bool all)
    {
        var h = Dev.Host;
        var name = h.Team ? h.TeamName : h.AdapterName;
        sb.Append($"イーサネット アダプター {name}:\n\n");
        if (nic == null || !nic.Op.Up)
        {
            sb.Append("   メディアの状態. . . . . . . . . . . .: メディアは接続されていません\n");
            sb.Append("   接続固有の DNS サフィックス . . . . .: \n");
            if (all) { sb.Append($"   説明. . . . . . . . . . . . . . . . .: {(h.Team ? "Microsoft Network Adapter Multiplexor Driver" : h.AdapterDescr)}\n   物理アドレス. . . . . . . . . . . . .: {nic?.Mac.ToWindows()}\n   DHCP 有効 . . . . . . . . . . . . . .: {(h.Dhcp ? "はい" : "いいえ")}\n   自動構成有効. . . . . . . . . . . . .: はい\n"); }
            return;
        }
        var (ip, mask, gw) = Network.HostAddr(Dev);
        var dns = h.Dhcp ? h.LeaseDns : h.Dns;
        var suffix = h.Dhcp ? h.LeaseDomain : h.DnsSuffix;
        var ll = $"fe80::{(nic.Mac.V >> 32) & 0xFFFF:x}:{(nic.Mac.V >> 16) & 0xFFFF:x}:{nic.Mac.V & 0xFFFF:x}%12";
        sb.Append($"   接続固有の DNS サフィックス . . . . .: {suffix}\n");
        if (all)
        {
            sb.Append($"   説明. . . . . . . . . . . . . . . . .: {(h.Team ? "Microsoft Network Adapter Multiplexor Driver" : h.AdapterDescr)}\n");
            sb.Append($"   物理アドレス. . . . . . . . . . . . .: {nic.Mac.ToWindows()}\n");
            sb.Append($"   DHCP 有効 . . . . . . . . . . . . . .: {(h.Dhcp ? "はい" : "いいえ")}\n");
            sb.Append("   自動構成有効. . . . . . . . . . . . .: はい\n");
        }
        sb.Append($"   リンクローカル IPv6 アドレス. . . . .: {ll}{(all ? "(優先) " : "")}\n");
        if (ip == null)
        {
            sb.Append("   デフォルト ゲートウェイ . . . . . . .: \n");
            return;
        }
        if (h.Apipa && h.Dhcp && h.LeaseIp == null)
            sb.Append($"   自動構成 IPv4 アドレス . . . . . . .: {ip}{(all ? "(優先) " : "")}\n");
        else
            sb.Append($"   IPv4 アドレス . . . . . . . . . . . .: {ip}{(all ? "(優先) " : "")}\n");
        sb.Append($"   サブネット マスク . . . . . . . . . .: {mask}\n");
        if (all && h.Dhcp && h.LeaseIp != null)
        {
            sb.Append($"   リース取得. . . . . . . . . . . . . .: {Jp(h.LeaseObtained)}\n");
            sb.Append($"   リースの有効期限. . . . . . . . . . .: {Jp(h.LeaseExpires)}\n");
        }
        sb.Append($"   デフォルト ゲートウェイ . . . . . . .: {gw}\n");
        if (all)
        {
            if (h.Dhcp && h.LeaseServer != null && h.LeaseIp != null) sb.Append($"   DHCP サーバー . . . . . . . . . . . .: {h.LeaseServer}\n");
            sb.Append($"   DHCPv6 IAID . . . . . . . . . . . . .: {100000000 + (int)(nic.Mac.V % 99999999)}\n");
            sb.Append($"   DHCPv6 クライアント DUID. . . . . . . .: 00-01-00-01-2E-{(nic.Mac.V >> 8) % 256:X2}-6C-1A-{nic.Mac.ToWindows()}\n");
            if (dns.Count > 0)
            {
                sb.Append($"   DNS サーバー. . . . . . . . . . . . .: {dns[0]}\n");
                foreach (var x in dns.Skip(1)) sb.Append($"                                        {x}\n");
            }
            sb.Append("   NetBIOS over TCP/IP . . . . . . . . .: 有効\n");
        }
    }

    static string Jp(DateTime t) => $"{t.Year}年{t.Month}月{t.Day}日 {t.Hour}:{t.Minute:D2}:{t.Second:D2}";

    // ======================= ping =======================
    string Ping(List<string> args)
    {
        int count = 4, size = 32;
        bool df = false;
        string target = null;
        for (int i = 1; i < args.Count; i++)
        {
            var a = args[i].ToLowerInvariant();
            if (a is "-n" or "/n" && i + 1 < args.Count && int.TryParse(args[i + 1], out var n)) { count = Math.Clamp(n, 1, 100); i++; }
            else if (a is "-l" or "/l" && i + 1 < args.Count && int.TryParse(args[i + 1], out var l)) { size = Math.Clamp(l, 0, 65500); i++; }
            else if (a is "-f" or "/f") df = true;
            else if (a is "-t" or "/t") count = 8;
            else if (a is "-4") { }
            else if (a.StartsWith('-') || a.StartsWith('/')) return $"オプション {args[i]} は正しくありません。\n";
            else target = args[i];
        }
        if (target == null) return "使用法: ping [-t] [-a] [-n 要求数] [-l サイズ] [-f] [-i TTL] ターゲット名\n";
        var (ip, disp) = Resolve(target);
        if (ip == null) return $"ping 要求ではホスト {target} が見つかりませんでした。ホスト名を確認してもう一度実行してください。\n";
        var sb = new StringBuilder();
        sb.Append($"\n{disp}に ping を送信しています {size} バイトのデータ:\n");
        var (myIp, _, gw) = Network.HostAddr(Dev);
        var nic = Network.HostNic(Dev);
        int ok = 0, recv = 0;
        var rtts = new List<int>();
        if (myIp == null || nic == null || !nic.Op.Up)
        {
            for (int k = 0; k < count; k++) sb.Append("PING: 転送に失敗しました。一般エラーです。\n");
            sb.Append($"\n{ip} の ping 統計:\n    パケット数: 送信 = {count}、受信 = 0、損失 = {count} (100% の損失)、\n");
            return sb.ToString();
        }
        var res = Net.Ping(Dev, new PingOpts { Dst = ip.Value, Count = count, Size = size + 28, Df = df });
        if (res.All.Count == 0 && res.Error == null)
        {
            for (int k = 0; k < count; k++) sb.Append("PING: 転送に失敗しました。一般エラーです。\n");
        }
        for (int k = 0; k < res.All.Count; k++)
        {
            var w = res.All[k];
            var ch = res.Chars[k];
            if (ch == '!')
            {
                int rtt = (int)Math.Round(w.Latency * 2);
                int ttl = TtlFor(w);
                sb.Append($"{ip} からの応答: バイト数 ={size} 時間 {(rtt < 1 ? "<1ms" : "=" + rtt + "ms")} TTL={ttl}\n");
                ok++; recv++; rtts.Add(rtt);
            }
            else if (w.Fail != null && w.FailAt == Dev && w.Code == 'G')
                sb.Append("PING: 転送に失敗しました。一般エラーです。\n");
            else if (w.FailAt == Dev && w.ArpDrop)
            {
                sb.Append($"{myIp} からの応答: 宛先ホストに到達できません。\n");
                recv++;
            }
            else if (ch == 'U' && w.IcmpFrom != null)
            {
                sb.Append($"{w.IcmpFrom} からの応答: 宛先{(w.TraceFlag == "!N" ? "ネットワーク" : "ホスト")}に到達できません。\n");
                recv++;
            }
            else if (ch == '&' && w.IcmpFrom != null)
            {
                sb.Append($"{w.IcmpFrom} からの応答: 転送中に TTL が期限切れになりました。\n");
                recv++;
            }
            else if (ch == 'M' && w.IcmpFrom != null)
            {
                sb.Append("パケットの断片化が必要ですが、DF が設定されています。\n");
            }
            else sb.Append("要求がタイムアウトしました。\n");
        }
        sb.Append($"\n{ip} の ping 統計:\n    パケット数: 送信 = {count}、受信 = {recv}、損失 = {count - recv} ({(count - recv) * 100 / count}% の損失)、\n");
        if (rtts.Count > 0)
            sb.Append($"ラウンド トリップの概算時間 (ミリ秒):\n    最小 = {rtts.Min()}ms、最大 = {rtts.Max()}ms、平均 = {(int)rtts.Average()}ms\n");
        return sb.ToString();
    }

    int TtlFor(WalkResult w)
    {
        // 応答の TTL = 相手の初期値 − 経由したルーター数
        var dst = w.To;
        int initial = dst == null ? 128 : dst.IsHost ? 128 : dst.Os == Os.NxOs ? 255 : 255;
        int routers = Math.Max(0, w.Hops.Count(h => !h.Dev.IsHost && h.Dev.Os != Os.Asa) - (dst != null && !dst.IsHost ? 1 : 0));
        return initial - routers;
    }

    (Ip? Ip, string Disp) Resolve(string target)
    {
        if (Ip.TryParse(target, out var ip)) return (ip, ip.ToString() + " ");
        var r = Net.ResolveName(Dev, target);
        if (r == null) return (null, null);
        var d = Net.Devices.FirstOrDefault(x => x.Hostname.Equals(target, StringComparison.OrdinalIgnoreCase) || x.Fqdn.Equals(target, StringComparison.OrdinalIgnoreCase) || x.Name.Equals(target, StringComparison.OrdinalIgnoreCase));
        var fq = d == null ? target : d.IsHost ? $"{d.Name.ToLowerInvariant()}.corp.example.com" : d.Fqdn.ToLowerInvariant();
        return (r, $"{fq} [{r}]");
    }

    // ======================= tracert =======================
    string Tracert(List<string> args)
    {
        int maxh = 30;
        string target = null;
        for (int i = 1; i < args.Count; i++)
        {
            var a = args[i].ToLowerInvariant();
            if (a is "-h" or "/h" && i + 1 < args.Count && int.TryParse(args[i + 1], out var n)) { maxh = Math.Clamp(n, 1, 255); i++; }
            else if (a is "-d" or "/d") { }
            else target = args[i];
        }
        if (target == null) return "使用法: tracert [-d] [-h 最大ホップ数] ターゲット名\n";
        var (ip, disp) = Resolve(target);
        if (ip == null) return $"ターゲット システム名 {target} を解決できませんでした。\n";
        var sb = new StringBuilder($"\n{disp.Trim()} へのルートをトレースしています。経由するホップ数は最大 {maxh} です\n\n");
        var (myIp, _, _) = Network.HostAddr(Dev);
        if (myIp == null) return sb.Append("トレースを完了しました。\n").ToString();
        var hops = Net.Traceroute(Dev, new PingOpts { Dst = ip.Value, Count = 3 }, 1, maxh);
        int timeouts = 0;
        foreach (var h in hops)
        {
            string R(int r) => r < 0 ? "   *    " : r < 1 ? "  <1 ms " : $"{r,4} ms ";
            var cols = string.Concat(h.Rtts.Take(3).Select(R));
            if (h.Ip == null) { sb.Append($"{h.Ttl,3}  {cols} 要求がタイムアウトしました。\n"); timeouts++; }
            else sb.Append($"{h.Ttl,3}  {cols} {h.Ip}\n");
        }
        sb.Append("\nトレースを完了しました。\n");
        return sb.ToString();
    }

    // ======================= arp / route / getmac =======================
    string Arp(List<string> args)
    {
        if (args.Count > 1 && args[1].ToLowerInvariant() is "-d" or "/d") { Dev.St.Arp.Clear(); return ""; }
        var (ip, mask, _) = Network.HostAddr(Dev);
        if (ip == null) return "ARP エントリが見つかりませんでした。\n";
        var sb = new StringBuilder($"\nインターフェイス: {ip} --- 0xc\n  インターネット アドレス 物理アドレス          種類\n");
        foreach (var e in Dev.St.Arp.Values.OrderBy(e => e.Ip))
            sb.Append($"  {e.Ip,-22}{e.Mac.ToWindows().ToLowerInvariant(),-22}動的      \n");
        var bc = Pfx.FromMask(ip.Value, mask.Value).BroadcastAddr;
        sb.Append($"  {bc,-22}{"ff-ff-ff-ff-ff-ff",-22}静的      \n  {"224.0.0.22",-22}{"01-00-5e-00-00-16",-22}静的      \n  {"224.0.0.251",-22}{"01-00-5e-00-00-fb",-22}静的      \n  {"255.255.255.255",-22}{"ff-ff-ff-ff-ff-ff",-22}静的      \n");
        return sb.ToString();
    }

    string RoutePrint()
    {
        var (ip, mask, gw) = Network.HostAddr(Dev);
        var sb = new StringBuilder("===========================================================================\nインターフェイス一覧\n 12...{0} ......Intel(R) Ethernet Connection\n  1...........................Software Loopback Interface 1\n===========================================================================\n\nIPv4 ルート テーブル\n===========================================================================\nアクティブ ルート:\nネットワーク宛先        ネットマスク          ゲートウェイ       インターフェイス  メトリック\n".Replace("{0}", Network.HostNic(Dev)?.Mac.ToWindows().Replace("-", " ").ToLowerInvariant()));
        if (ip != null)
        {
            if (gw != null) sb.Append($"          0.0.0.0          0.0.0.0{gw,17}{ip,17}     25\n");
            var net = Pfx.FromMask(ip.Value, mask.Value);
            sb.Append($"{net.Net,17}{mask,17}         リンク上{ip,17}    281\n{ip,17}  255.255.255.255         リンク上{ip,17}    281\n");
        }
        sb.Append("        127.0.0.0        255.0.0.0         リンク上         127.0.0.1    331\n===========================================================================\n");
        return sb.ToString();
    }

    string Getmac() =>
        $"\n物理アドレス        トランスポート名\n=================== ==========================================================\n{Network.HostNic(Dev)?.Mac.ToWindows()}   \\Device\\Tcpip_{{{Guid.NewGuid().ToString().ToUpperInvariant()}}}\n";

    // ======================= nslookup =======================
    string Nslookup(List<string> args)
    {
        var h = Dev.Host;
        var dns = h.Dhcp ? h.LeaseDns : h.Dns;
        if (dns.Count == 0) return "*** 既定のサーバーを使用できません。\n";
        var srv = dns[0];
        var srvDev = Net.OwnerOf(srv, "");
        var sb = new StringBuilder();
        bool reach = srvDev != null && srvDev.IsHost && srvDev.Host.DnsServer && Net.Reachable(Dev, srv);
        sb.Append(reach ? $"サーバー:  {srvDev.Name.ToLowerInvariant()}.corp.example.com\nAddress:  {srv}\n\n" : $"DNS request timed out.\n    timeout was 2 seconds.\nサーバー:  UnKnown\nAddress:  {srv}\n\n");
        if (args.Count < 2) return sb.ToString();
        if (!reach) return sb.Append("DNS request timed out.\n    timeout was 2 seconds.\n*** UnKnown が " + args[1] + " を見つけられません: Timed out\n").ToString();
        var r = Net.ResolveName(Dev, args[1]);
        var d = Net.Devices.FirstOrDefault(x => x.Hostname.Equals(args[1], StringComparison.OrdinalIgnoreCase) || x.Fqdn.Equals(args[1], StringComparison.OrdinalIgnoreCase) || x.Name.Equals(args[1], StringComparison.OrdinalIgnoreCase));
        if (r == null || d == null) return sb.Append($"*** {srvDev.Name.ToLowerInvariant()}.corp.example.com が {args[1]} を見つけられません: Non-existent domain\n").ToString();
        var fq = d.IsHost ? $"{d.Name.ToLowerInvariant()}.corp.example.com" : d.Fqdn.ToLowerInvariant();
        return sb.Append($"名前:    {fq}\nAddress:  {r}\n").ToString();
    }

    // ======================= netsh =======================
    string Netsh(string raw, List<string> args)
    {
        var h = Dev.Host;
        var m = Regex.Match(raw, @"^netsh\s+interface\s+(ipv4|ip)\s+set\s+address\s+(?:name=)?""?([^""]+?)""?\s+(static\s+(\S+)\s+(\S+)(?:\s+(\S+))?|source=dhcp|dhcp)\s*$", RegexOptions.IgnoreCase);
        if (m.Success)
        {
            if (m.Groups[3].Value.StartsWith("static", StringComparison.OrdinalIgnoreCase))
            {
                if (!Ip.TryParse(m.Groups[4].Value, out var ip) || !Ip.TryParse(m.Groups[5].Value, out var mask) || mask.MaskLen() < 0) return "指定されたパラメーターが正しくありません。\n";
                Ip? gw = null;
                if (m.Groups[6].Success && Ip.TryParse(m.Groups[6].Value, out var g)) gw = g;
                h.Dhcp = false; h.Ip = ip; h.Mask = mask; h.Gateway = gw;
                if (h.Dns.Count == 0 && h.LeaseDns.Count > 0) h.Dns = new List<Ip>(h.LeaseDns);
                h.LeaseIp = null; h.Apipa = false;
                Net.Explain(Dev, "CONFIG", $"{Dev.Name}: IP アドレスを固定 {ip}/{mask.MaskLen()}(ゲートウェイ {gw?.ToString() ?? "なし"})に変更しました");
            }
            else
            {
                h.Dhcp = true; h.Released = false;
                Net.Dora(Dev);
            }
            Net.Touch();
            return "";
        }
        var d = Regex.Match(raw, @"^netsh\s+interface\s+(ipv4|ip)\s+set\s+dns(?:servers)?\s+(?:name=)?""?([^""]+?)""?\s+static\s+(\S+)", RegexOptions.IgnoreCase);
        if (d.Success && Ip.TryParse(d.Groups[3].Value, out var dip)) { h.Dns = new List<Ip> { dip }; return ""; }
        if (Regex.IsMatch(raw, @"^netsh\s+interface\s+(ipv4|ip)\s+show\s+(config|address)", RegexOptions.IgnoreCase))
        {
            var (ip, mask, gw) = Network.HostAddr(Dev);
            return $"\nインターフェイス \"{(h.Team ? h.TeamName : h.AdapterName)}\" の構成\n    DHCP 有効:                          {(h.Dhcp ? "はい" : "いいえ")}\n    IP アドレス:                           {ip}\n    サブネット プレフィックス:                {(ip != null ? Pfx.FromMask(ip.Value, mask.Value) + $" (マスク {mask})" : "")}\n    デフォルト ゲートウェイ:                 {gw}\n    ゲートウェイ メトリック:                 0\n    インターフェイス メトリック:             25\n";
        }
        return "次のコマンドは見つかりませんでした: " + raw[6..] + "\n";
    }

    // ======================= DHCP サーバー(PowerShell)=======================
    string DhcpScopes()
    {
        if (Dev.Host.Scopes.Count == 0) return "Get-DhcpServerv4Scope : このコンピューターは DHCP サーバーではありません。\n";
        var sb = new StringBuilder("\nScopeId         SubnetMask      Name           State    StartRange      EndRange        LeaseDuration\n-------         ----------      ----           -----    ----------      --------        -------------\n");
        foreach (var s in Dev.Host.Scopes)
            sb.Append($"{s.Net.Net,-16}{s.Net.Mask,-16}{s.Name,-15}{"Active",-9}{s.Start,-16}{s.End,-16}{s.LeaseDays}.00:00:00\n");
        return sb.ToString();
    }

    string DhcpLeases(List<string> args)
    {
        if (Dev.Host.Scopes.Count == 0) return "Get-DhcpServerv4Lease : このコンピューターは DHCP サーバーではありません。\n";
        int k = args.FindIndex(a => a.Equals("-ScopeId", StringComparison.OrdinalIgnoreCase));
        Ip? scope = k >= 0 && k + 1 < args.Count && Ip.TryParse(args[k + 1], out var s) ? s : null;
        var sb = new StringBuilder("\nIPAddress       ScopeId         ClientId             HostName                   AddressState  LeaseExpiryTime\n---------       -------         --------             --------                   ------------  ---------------\n");
        foreach (var sc in Dev.Host.Scopes.Where(x => scope == null || x.Net.Net == scope))
            foreach (var (ip, v) in sc.Leases.OrderBy(kv => kv.Key))
                sb.Append($"{ip,-16}{sc.Net.Net,-16}{v.Mac.ToWindows().ToLowerInvariant(),-21}{v.Host,-27}{"Active",-14}{v.Expires:yyyy/MM/dd H:mm:ss}\n");
        return sb.ToString();
    }
}
