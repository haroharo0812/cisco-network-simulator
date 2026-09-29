namespace CiscoSim.Engine;

/// <summary>Windows Server の DHCP スコープ。</summary>
public sealed class WinDhcpScope
{
    public string Name;
    public Pfx Net;
    public Ip Start, End;
    public List<(Ip Lo, Ip Hi)> Exclusions = new();
    public Ip? Router;
    public List<Ip> Dns = new();
    public string Domain;
    public int LeaseDays = 8;
    public Dictionary<Ip, (Mac Mac, string Host, DateTime Expires)> Leases = new();
}

public sealed partial class Network
{
    /// <summary>ホストの DHCP(必要なときだけ DORA をやり直す)。</summary>
    void HostsDhcp()
    {
        foreach (var d in Devices.Where(x => x.IsHost && x.PoweredOn && x.Host.Dhcp))
        {
            var h = d.Host;
            if (h.Released) continue;
            var nic = HostNic(d);
            if (nic == null || !nic.Op.Up)
            {
                if (h.LeaseIp != null || h.Apipa) { h.LeaseIp = null; h.Apipa = false; }
                continue;
            }
            var segKey = SegKey(SegOf(nic));
            if (h.LeaseIp != null && d.St.History.LastOrDefault() == "seg:" + segKey && h.LeaseExpires > Now) continue;
            if (h.Apipa && d.St.History.LastOrDefault() == "seg:" + segKey) continue;
            Dora(d, explain: !Loading);
            d.St.History.Add("seg:" + segKey);
            if (d.St.History.Count > 10) d.St.History.RemoveAt(0);
        }
    }

    /// <summary>セグメントの識別(そこにあるルーターのサブネットの組)。</summary>
    string SegKey(int seg)
    {
        var nets = L2Nodes.Where(n => n.Seg == seg && !n.IsBridge && !n.Ep.Dev.IsHost && n.Ep.PrimaryNet != null).Select(n => n.Ep.PrimaryNet.ToString()).Distinct().OrderBy(x => x);
        return string.Join(",", nets);   // セグメント番号は収束計算のたびに振り直されるので使わない
    }

    /// <summary>ipconfig /renew。結果の説明を返す(失敗なら理由)。</summary>
    public string Dora(Device host, bool explain = true)
    {
        var h = host.Host;
        var nic = HostNic(host);
        _prevLease = h.LeaseIp;
        h.LeaseIp = null; h.LeaseGw = null; h.LeaseMask = null; h.LeaseDns.Clear(); h.Apipa = false;
        if (nic == null || !nic.Op.Up) return "メディアが接続されていません";
        var seg = SegOf(nic);
        var clientNode = EpNode(nic);
        var reasons = new List<string>();
        if (StormSegs.Contains(seg)) reasons.Add("ループ(ブロードキャスト・ストーム)でセグメントが使えない");
        else
        {
            foreach (var n in L2Nodes.Where(n => n.Seg == seg && !n.IsBridge && !n.Ep.Dev.IsHost && n.Ep.Op.Up && n.Ep.PrimaryIp != null).ToList())
            {
                var agent = n.Ep;
                var d = agent.Dev;
                // DHCP スヌーピング: クライアントからのパケットに Option 82 を入れるスイッチが途中にあるか
                var toAgent = L2Path(clientNode, n);
                bool opt82 = toAgent != null && toAgent.Any(e => e.To.IsBridge && SnoopingOn(e.To.Dev, e.To.Vlan) && e.To.Dev.Cfg.DhcpSnoopInfoOption);
                // 応答(エージェント → クライアント)が信頼されていないポートから入るスヌーピング・スイッチ
                var back = L2Path(n, clientNode);
                var blocker = back?.FirstOrDefault(e => e.To.IsBridge && SnoopingOn(e.To.Dev, e.To.Vlan) && !Trusted(e.In) && e != back.Last());
                // (1) ルーター自身が DHCP サーバー
                if (d.Os == Os.IosXe && d.Cfg.DhcpService)
                {
                    var pool = d.Cfg.DhcpPools.Values.FirstOrDefault(p => p.Network is Pfx pn && pn.Contains(agent.PrimaryIp.Value));
                    if (pool != null)
                    {
                        if (opt82 && !agent.Cfg.DhcpRelayInfoTrusted && !d.Cfg.DhcpRelayInfoTrustAll)
                        {
                            reasons.Add($"{d.Hostname} {agent.Short}: Option 82 付き(giaddr 0)の DHCP 要求を信頼していないインターフェースで受信したため破棄(ip dhcp relay information trusted が必要)");
                            continue;
                        }
                        if (blocker != null) { reasons.Add($"{blocker.To.Dev.Hostname} {blocker.In.Short}: DHCP スヌーピングで信頼されていないポートから DHCP OFFER が入ったため破棄"); continue; }
                        var got = AllocateIos(d, pool, host, agent);
                        if (got != null) return Leased(host, got.Value, pool.Network.Value.Mask, pool.DefaultRouters.FirstOrDefault(), pool.DnsServers, pool.DomainName, agent.PrimaryIp.Value, pool.LeaseInfinite ? 3650 : Math.Max(1, pool.LeaseDays), null, explain, n);
                        reasons.Add($"{d.Hostname} のプール {pool.Name} に空きアドレスがない");
                        continue;
                    }
                }
                // (2) リレー(ip helper-address / NX-OS は ip dhcp relay address、feature dhcp が必要)
                if (d.Os == Os.NxOs && !d.Cfg.Features.Contains("dhcp")) { if (agent.Cfg.Helpers.Count > 0) reasons.Add($"{d.Hostname}: feature dhcp が無効のため DHCP リレーが動かない"); continue; }
                foreach (var helper in agent.Cfg.Helpers)
                {
                    if (opt82 && !agent.Cfg.DhcpRelayInfoTrusted && !d.Cfg.DhcpRelayInfoTrustAll)
                    {
                        reasons.Add($"{d.Hostname} {agent.Short}: DHCP スヌーピングが入れた Option 82(giaddr 0)付きの要求を、信頼していない SVI で受信したため破棄(%DHCPD: inconsistent relay information)");
                        if (d.St.Logged.Add("opt82:" + agent.Name))
                            Explain(d, "DHCP", $"{d.Hostname} {agent.Short}: Option 82 付きの DHCP 要求を破棄しました。アクセス・スイッチで no ip dhcp snooping information option とするか、この SVI に ip dhcp relay information trusted が必要です");
                        break;
                    }
                    if (blocker != null) { reasons.Add($"{blocker.To.Dev.Hostname} {blocker.In.Short}: DHCP スヌーピングで信頼されていないポート(アップリンク)から DHCP OFFER が入ったため破棄(ip dhcp snooping trust が必要)"); break; }
                    var giaddr = agent.PrimaryIp.Value;
                    var srv = OwnerOf(helper, "");
                    if (srv == null) { reasons.Add($"ip helper-address {helper} の機器が見つからない"); continue; }
                    if (!ProbeUdp(d, giaddr, helper, 67) || !ProbeUdp(srv, helper, giaddr, 67, 67)) { reasons.Add($"リレー {giaddr} とサーバー {helper} の間の UDP 67 が通らない"); continue; }
                    if (srv.IsHost)
                    {
                        var scope = srv.Host.Scopes.FirstOrDefault(s => s.Net.Contains(giaddr));
                        if (scope == null) { reasons.Add($"DHCP サーバー {srv.Name} に {giaddr} のサブネットのスコープがない"); continue; }
                        var ip = AllocateWin(scope, host);
                        if (ip == null) { reasons.Add($"スコープ {scope.Name} に空きアドレスがない"); continue; }
                        return Leased(host, ip.Value, scope.Net.Mask, scope.Router, scope.Dns, scope.Domain, helper, scope.LeaseDays, giaddr, explain, n);
                    }
                    if (srv.Os == Os.IosXe)
                    {
                        var pool = srv.Cfg.DhcpPools.Values.FirstOrDefault(p => p.Network is Pfx pn && pn.Contains(giaddr));
                        if (pool == null) { reasons.Add($"{srv.Hostname} に {giaddr} のサブネットのプールがない"); continue; }
                        var got = AllocateIos(srv, pool, host, agent);
                        if (got == null) { reasons.Add($"{srv.Hostname} のプール {pool.Name} に空きアドレスがない"); continue; }
                        return Leased(host, got.Value, pool.Network.Value.Mask, pool.DefaultRouters.FirstOrDefault(), pool.DnsServers, pool.DomainName, helper, Math.Max(1, pool.LeaseDays), giaddr, explain, n);
                    }
                }
            }
            if (reasons.Count == 0) reasons.Add("セグメント上に DHCP サーバーも DHCP リレー(ip helper-address)もない");
        }
        // APIPA
        h.Apipa = true;
        h.ApipaIp = new Ip(0xA9FE0000u | (uint)(((nic.Mac.V >> 8) & 0xFF) % 254 + 1) << 8 | (uint)((nic.Mac.V & 0xFF) % 254 + 1));   // 169.254.1.1 - 169.254.254.254
        var why = string.Join(" / ", reasons.Distinct());
        if (explain) Explain(host, "DHCP", $"{host.Name}: DHCP でアドレスを取得できず APIPA({h.ApipaIp})になりました。理由: {why}");
        return why;
    }

    /// <summary>IOS の show ip dhcp binding に出る Client-ID(01 + MAC を 4 桁ずつ区切る)。</summary>
    public static string ClientIdOf(Mac m)
    {
        var hex = "01" + m.ToString().Replace(".", "");
        var parts = new List<string>();
        for (int i = 0; i < hex.Length; i += 4) parts.Add(hex.Substring(i, Math.Min(4, hex.Length - i)));
        return string.Join(".", parts);
    }

    bool SnoopingOn(Device sw, int vlan) => sw.Os == Os.IosXe && sw.Cfg.DhcpSnooping && sw.Cfg.DhcpSnoopVlans.Contains(vlan);
    static bool Trusted(Iface p) => p != null && (p.Cfg.DhcpSnoopTrust || p.Op.BundledIn?.Cfg.DhcpSnoopTrust == true);

    bool ProbeUdp(Device from, Ip src, Ip dst, int dport, int sport = 67)
    {
        var p = new Packet { Src = src, Dst = dst, Proto = "udp", ProtoNum = 17, SPort = sport, DPort = dport };
        return Walk(from, p, sideEffects: false).Delivered;
    }

    Ip? AllocateIos(Device srv, DhcpPool pool, Device host, Iface agent)
    {
        var nic = HostNic(host);
        var existing = srv.St.DhcpBindings.Values.FirstOrDefault(b => b.Mac == nic.Mac);
        if (existing != null && pool.Network.Value.Contains(existing.Ip)) return existing.Ip;
        var net = pool.Network.Value;
        for (uint a = net.Net.V + 1; a < net.BroadcastAddr.V; a++)
        {
            var ip = new Ip(a);
            if (srv.Cfg.DhcpExcluded.Any(x => ip >= x.Lo && ip <= x.Hi)) continue;
            if (srv.St.DhcpBindings.ContainsKey(ip)) continue;
            if (srv.Live.Any(i => i.OwnsIp(ip))) continue;
            if (OwnerOf(ip, "") is Device o && o != host) continue;   // 使用中(ping で確認して衝突を避ける)
            srv.St.DhcpBindings[ip] = new DhcpBinding { Ip = ip, Mac = nic.Mac, ClientId = ClientIdOf(nic.Mac), Expires = pool.LeaseInfinite ? DateTime.MaxValue : Now.AddDays(Math.Max(1, pool.LeaseDays)).AddHours(pool.LeaseHours).AddMinutes(pool.LeaseMins), Infinite = pool.LeaseInfinite, Iface = agent.Name, Pool = pool.Name };
            srv.St.DhcpServerMsgs += 4;
            return ip;
        }
        return null;
    }

    Ip? AllocateWin(WinDhcpScope s, Device host)
    {
        var nic = HostNic(host);
        var ex = s.Leases.FirstOrDefault(kv => kv.Value.Mac == nic.Mac);
        if (ex.Value.Host != null) return ex.Key;
        for (uint a = s.Start.V; a <= s.End.V; a++)
        {
            var ip = new Ip(a);
            if (s.Exclusions.Any(x => ip >= x.Lo && ip <= x.Hi) || s.Leases.ContainsKey(ip)) continue;
            if (OwnerOf(ip, "") is Device o && o != host) continue;
            s.Leases[ip] = (nic.Mac, host.Name + "." + (s.Domain ?? ""), Now.AddDays(s.LeaseDays));
            return ip;
        }
        return null;
    }

    Ip? _prevLease;

    string Leased(Device host, Ip ip, Ip mask, Ip? gw, List<Ip> dns, string domain, Ip server, int leaseDays, Ip? relay, bool explain, L2Node agentNode)
    {
        if (_prevLease == ip) explain = false;   // 同じアドレスの更新は知らせない
        var h = host.Host;
        h.LeaseIp = ip; h.LeaseMask = mask; h.LeaseGw = gw; h.LeaseDns = new List<Ip>(dns); h.LeaseDomain = domain; h.LeaseServer = server;
        h.LeaseObtained = Now; h.LeaseExpires = Now.AddDays(leaseDays); h.Apipa = false;
        // スヌーピングの束縛表
        var nic = HostNic(host);
        var path = L2Path(EpNode(nic), agentNode);
        var first = path?.FirstOrDefault(e => e.To.IsBridge && SnoopingOn(e.To.Dev, e.To.Vlan));
        if (first != null)
        {
            var sw = first.To.Dev;
            sw.St.SnoopBindings.RemoveAll(b => b.Mac == nic.Mac);
            sw.St.SnoopBindings.Add(new DhcpSnoopBinding { Mac = nic.Mac, Ip = ip, Lease = leaseDays * 86400, Vlan = first.To.Vlan, Port = first.In });
        }
        if (explain) Explain(host, "DHCP", $"{host.Name}: DHCP で {ip} を取得しました(サーバー {server}{(relay != null ? $"、リレー {relay}" : "")}、既定ゲートウェイ {gw?.ToString() ?? "なし"})");
        return null;
    }

    public void DhcpRelease(Device host)
    {
        var h = host.Host;
        var nic = HostNic(host);
        foreach (var d in Devices)
        {
            foreach (var k in d.St.DhcpBindings.Where(kv => kv.Value.Mac == nic.Mac).Select(kv => kv.Key).ToList()) d.St.DhcpBindings.Remove(k);
            if (d.IsHost) foreach (var s in d.Host.Scopes) foreach (var k in s.Leases.Where(kv => kv.Value.Mac == nic.Mac).Select(kv => kv.Key).ToList()) s.Leases.Remove(k);
            d.St.SnoopBindings.RemoveAll(b => b.Mac == nic.Mac);
        }
        h.LeaseIp = null; h.LeaseGw = null; h.LeaseMask = null; h.LeaseDns.Clear(); h.Apipa = false;
        h.Released = true;
        Touch();
    }
}
