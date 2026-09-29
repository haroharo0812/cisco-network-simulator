namespace CiscoSim.Engine;

/// <summary>模擬するパケット(L3 以上のヘッダーだけ)。</summary>
public sealed class Packet
{
    public Ip Src, Dst;
    public string Proto = "icmp";
    public int ProtoNum = 1;
    public int SPort, DPort;
    public int IcmpType = 8, IcmpCode;
    public int IcmpId = 1;
    public bool TcpAckOrRst;
    public int Ttl = 255;
    public int Size = 100;
    public bool Df;
    public string Vrf = "";
    public Packet Embedded;          // ICMP エラーに入っている元のパケット(NAT の逆変換に使う)
    public Packet Clone() { var c = (Packet)MemberwiseClone(); c.Embedded = Embedded?.Clone(); return c; }
    public override string ToString() => Proto is "tcp" or "udp" ? $"{Proto} {Src}:{SPort} → {Dst}:{DPort}" : $"{Proto} {Src} → {Dst}";
}

/// <summary>パケットが通った L3 の 1 ホップ(画面の「パケットの旅」に使う)。</summary>
public sealed class Hop
{
    public Device Dev;
    public Iface In, Out;
    public string Note;                                    // この機器で何をしたか(日本語)
    public List<(Device Sw, Iface In, Iface Out, int Vlan)> L2 = new();
    public Ip? NextHop;
}

public sealed class WalkResult
{
    public bool Delivered;
    public Device To;
    public Iface ToIf;
    public char Code = '.';                               // ! . U & M
    public string Fail;                                   // 失敗の説明(日本語)
    public Device FailAt;
    public Ip? IcmpFrom;
    public string TraceFlag;                               // !A !H !N
    public List<Hop> Hops = new();
    public double Latency;
    public Packet Final;
    public bool ArpDrop;
}

public sealed class PingOpts
{
    public Ip Dst;
    public string Vrf = "";
    public Ip? Src;
    public Iface SrcIf;
    public int Count = 5, Size = 100, Timeout = 2;
    public bool Df;
    public string Proto = "icmp";
    public int DPort;
}

public sealed class PingResult
{
    public string Chars = "";
    public int Ok, Sent;
    public int Min, Avg, Max;
    public string Error;
    public Ip SrcUsed;
    public WalkResult Last;
    public List<WalkResult> All = new();
    public List<double> Rtts = new();     // 1 発ごとの往復時間(ms)。失敗は -1
}

public sealed class TraceHop
{
    public int Ttl;
    public Ip? Ip;
    public long? As;
    public List<int> Rtts = new();
    public string Flag;
    public Device Dev;
}

public sealed partial class Network
{
    readonly Random _rng = new(20260929);
    Packet _cur;
    int _icmpId = 1;

    /// <summary>パケットの経路を最後に計算した結果(画面表示用)。</summary>
    public WalkResult LastTrace;
    public event Action<WalkResult, WalkResult, Device, Ip> PacketTraced;

    // ======================= 所有者の検索 =======================
    /// <summary>その IP アドレスを持つ機器(VRF 単位)。</summary>
    public Device OwnerOf(Ip ip, string vrf)
    {
        foreach (var d in Devices.Where(x => x.PoweredOn))
        {
            if (d.IsHost) { var (hip, _, _) = HostAddr(d); if (hip == ip && HostNic(d)?.Op.Up == true) return d; continue; }
            if (d.Live.Any(i => i.Op.Up && i.Vrf == (vrf ?? "") && i.OwnsIp(ip))) return d;
        }
        return null;
    }

    public bool Reachable(Device from, Ip dst) => Probe(from, new PingOpts { Dst = dst, Count = 1 });

    /// <summary>副作用なしで 1 回だけ往復できるか調べる(IP SLA・NTP・BGP の確認など)。</summary>
    public bool Probe(Device from, PingOpts o)
    {
        var src = o.Src ?? o.SrcIf?.PrimaryIp ?? SourceFor(from, o.Vrf, o.Dst);
        if (src == null) return false;
        var p = new Packet { Src = src.Value, Dst = o.Dst, Vrf = o.Vrf, Proto = o.Proto, ProtoNum = o.Proto == "tcp" ? 6 : o.Proto == "udp" ? 17 : 1, DPort = o.DPort, SPort = 40000 };
        _tmpNat.Clear(); _tmpConn.Clear();
        try
        {
            var r = Walk(from, p, sideEffects: false);
            if (!r.Delivered) return false;
            var back = Reply(r, p, sideEffects: false);
            return back.Delivered && back.To == from;
        }
        finally { _tmpNat.Clear(); _tmpConn.Clear(); }
    }

    /// <summary>TCP の接続を実際に行う(ファイアウォールの接続表・NAT の変換表に記録が残る)。</summary>
    public bool TcpConnect(Device from, Ip dst, int dport)
    {
        var src = SourceFor(from, "", dst);
        if (src == null) return false;
        int sport = 49152 + _rng.Next(0, 16000);
        // SYN は応答がなければ再送される。途中の機器が ARP 解決中で 1 つ目を捨てても、再送で接続できる
        for (int attempt = 0; ; attempt++)
        {
            var p = new Packet { Src = src.Value, Dst = dst, Proto = "tcp", ProtoNum = 6, SPort = sport, DPort = dport, Size = 60, Ttl = from.IsHost ? 128 : 255 };
            var fwd = Walk(from, p, sideEffects: true);
            LastTrace = fwd;
            WalkResult back = fwd.Delivered ? Reply(fwd, p, sideEffects: true) : null;
            bool ok = back != null && back.Delivered && back.To == from;
            bool arp = !fwd.Delivered ? fwd.ArpDrop : !ok && back.ArpDrop;
            if (ok || !arp || attempt == 2)
            {
                PacketTraced?.Invoke(fwd, back, from, dst);
                Changed?.Invoke();
                return ok;
            }
        }
    }

    public bool ProbeTcp(Device from, Ip src, Ip dst, int dport, int fromPort = 0)
    {
        var p = new Packet { Src = src, Dst = dst, Proto = "tcp", ProtoNum = 6, SPort = fromPort == 0 ? 40000 : fromPort, DPort = fromPort == 0 ? dport : 40000, TcpAckOrRst = fromPort != 0 };
        var r = Walk(from, p, sideEffects: false);
        return r.Delivered;
    }

    /// <summary>送信元アドレス(出力インターフェースのアドレス)。</summary>
    public Ip? SourceFor(Device d, string vrf, Ip dst)
    {
        if (d.IsHost) return HostAddr(d).Ip;
        var r = Lookup(d, vrf, dst);
        if (r == null)
        {
            if (d.Os == Os.IosXe && d.P.IsSwitch && !d.Cfg.IpRouting && d.Cfg.DefaultGateway is Ip gw)
                return d.Live.FirstOrDefault(i => i.Op.Up && i.OnSubnet(gw))?.PrimaryIp;
            return null;
        }
        var nh = r.Nhs.FirstOrDefault(n => n.Out != null && !n.Null0);
        return nh?.Out?.PrimaryIp ?? d.Live.FirstOrDefault(i => i.Op.Up && i.PrimaryIp != null)?.PrimaryIp;
    }

    // ======================= ping / traceroute =======================
    public PingResult Ping(Device d, PingOpts o)
    {
        var res = new PingResult();
        var src = o.Src ?? o.SrcIf?.PrimaryIp ?? SourceFor(d, o.Vrf, o.Dst);
        res.Sent = o.Count;
        if (src == null && d.Os == Os.IosXe)
        {
            res.Chars = new string('.', o.Count);
            return res;
        }
        res.SrcUsed = src ?? Ip.Zero;
        var rtts = new List<double>();
        char prev = ' ';
        Device prevUFrom = null;
        for (int k = 0; k < o.Count; k++)
        {
            var p = new Packet { Src = src ?? Ip.Zero, Dst = o.Dst, Vrf = o.Vrf, Size = o.Size, Df = o.Df, IcmpId = _icmpId, Ttl = d.IsHost ? 128 : 255 };
            var fwd = Walk(d, p, sideEffects: true);
            char c;
            WalkResult back = null;
            if (fwd.Delivered)
            {
                back = Reply(fwd, p, sideEffects: true);
                c = back.Delivered && back.To == d ? '!' : '.';
                if (c == '!') rtts.Add(fwd.Latency + back.Latency);
                res.Rtts.Add(c == '!' ? fwd.Latency + back.Latency + _rng.NextDouble() * 0.4 : -1);
            }
            else if (fwd.Code is 'U' or '&' or 'M' && fwd.IcmpFrom != null)
            {
                // ICMP エラーが送信元まで戻れるか
                var em = fwd.Final ?? p;
                var errPkt = new Packet { Src = fwd.IcmpFrom.Value, Dst = em.Src, Proto = "icmp", IcmpType = fwd.Code == '&' ? 11 : 3, IcmpCode = fwd.Code == 'M' ? 4 : 1, Vrf = o.Vrf, Embedded = em.Clone() };
                var err = Walk(fwd.FailAt, errPkt, sideEffects: false);
                c = err.Delivered && err.To == d ? fwd.Code : '.';
                // 到達不能の ICMP は 500ms に 1 回までに制限される → U.U.U
                if (c == 'U' && prev == 'U' && prevUFrom == fwd.FailAt) c = '.';
                if (c == 'U') prevUFrom = fwd.FailAt;
            }
            else c = '.';
            if (res.Rtts.Count <= k) res.Rtts.Add(-1);
            if (c == '!') res.Ok++;
            res.Chars += c;
            prev = c == '.' && prev == 'U' ? '.' : c;
            if (c == '.') prev = '.';
            if (c == 'U') prev = 'U';
            res.Last = back ?? fwd;
            res.All.Add(fwd);
            LastTrace = fwd;
            PacketTraced?.Invoke(fwd, back, d, o.Dst);
        }
        _icmpId++;
        if (rtts.Count > 0)
        {
            res.Min = (int)Math.Round(rtts.Min()); res.Max = (int)Math.Round(rtts.Max()); res.Avg = (int)Math.Round(rtts.Average());
        }
        Changed?.Invoke();
        return res;
    }

    public List<TraceHop> Traceroute(Device d, PingOpts o, int minTtl, int maxTtl)
    {
        var hops = new List<TraceHop>();
        var src = o.Src ?? o.SrcIf?.PrimaryIp ?? SourceFor(d, o.Vrf, o.Dst);
        if (src == null) { for (int t = minTtl; t <= Math.Min(maxTtl, 3); t++) hops.Add(new TraceHop { Ttl = t }); return hops; }
        bool icmp = d.IsHost;   // Windows の tracert は ICMP、IOS は UDP
        for (int ttl = minTtl; ttl <= maxTtl; ttl++)
        {
            var h = new TraceHop { Ttl = ttl };
            bool done = false;
            for (int k = 0; k < o.Count; k++)
            {
                var p = icmp ? new Packet { Src = src.Value, Dst = o.Dst, Vrf = o.Vrf, Ttl = ttl, IcmpId = _icmpId }
                             : new Packet { Src = src.Value, Dst = o.Dst, Vrf = o.Vrf, Ttl = ttl, Proto = "udp", ProtoNum = 17, SPort = 49152 + ttl, DPort = 33434 + ttl * 3 + k };
                var fwd = Walk(d, p, sideEffects: true);
                if (fwd.Delivered)
                {
                    // 宛先: UDP ならポート到達不能、ICMP ならエコー応答
                    var rep = icmp ? Reply(fwd, p, sideEffects: true) : IcmpError(fwd.To, fwd.Final ?? p, 3, 3, fwd.ToIf);
                    if (rep != null && rep.Delivered && rep.To == d) { h.Ip = fwd.Final?.Dst ?? o.Dst; h.Dev = fwd.To; h.Rtts.Add(Rtt(fwd, rep)); done = true; }
                    else h.Rtts.Add(-1);
                    continue;
                }
                if (fwd.Code == '&' && fwd.IcmpFrom != null)
                {
                    var em = fwd.Final ?? p;
                    var err = Walk(fwd.FailAt, new Packet { Src = fwd.IcmpFrom.Value, Dst = em.Src, Proto = "icmp", IcmpType = 11, IcmpCode = 0, Embedded = em.Clone() }, sideEffects: false);
                    if (err.Delivered && err.To == d) { h.Ip = fwd.IcmpFrom; h.Dev = fwd.FailAt; h.Rtts.Add(Rtt(fwd, err)); }
                    else h.Rtts.Add(-1);
                    continue;
                }
                if (fwd.Code == 'U' && fwd.IcmpFrom != null)
                {
                    var em = fwd.Final ?? p;
                    var err = Walk(fwd.FailAt, new Packet { Src = fwd.IcmpFrom.Value, Dst = em.Src, Proto = "icmp", IcmpType = 3, IcmpCode = 13, Embedded = em.Clone() }, sideEffects: false);
                    if (err.Delivered && err.To == d) { h.Ip = fwd.IcmpFrom; h.Dev = fwd.FailAt; h.Rtts.Add(Rtt(fwd, err)); h.Flag = fwd.TraceFlag ?? "!H"; done = true; }
                    else h.Rtts.Add(-1);
                    continue;
                }
                h.Rtts.Add(-1);
            }
            if (h.Ip != null && d.Op.Bgp != null && !d.IsHost)
            {
                // IOS は BGP の経路で学習したアドレスに AS 番号を付けて表示する
                var r = Lookup(d, o.Vrf, h.Ip.Value);
                if (r?.Src is BgpPath bp && bp.AsPath.Count > 0) h.As = bp.AsPath[^1];
            }
            hops.Add(h);
            if (done) break;
            if (ttl == maxTtl) break;
            if (hops.Count >= 3 && hops.TakeLast(3).All(x => x.Ip == null) && ttl >= 8 && !d.IsHost && maxTtl == 30) { }
        }
        _icmpId++;
        // 画面の「パケットの旅」: 宛先に向けた最後の試行(TTL を十分に大きくしたもの)の経路を見せる
        {
            var p = icmp ? new Packet { Src = src.Value, Dst = o.Dst, Vrf = o.Vrf, Ttl = 64, IcmpId = _icmpId }
                         : new Packet { Src = src.Value, Dst = o.Dst, Vrf = o.Vrf, Ttl = 64, Proto = "udp", ProtoNum = 17, SPort = 49152, DPort = 33434 };
            _tmpNat.Clear(); _tmpConn.Clear();
            var fwd = Walk(d, p, sideEffects: false);
            var back = fwd.Delivered ? (icmp ? Reply(fwd, p, sideEffects: false) : IcmpError(fwd.To, fwd.Final ?? p, 3, 3, fwd.ToIf)) : null;
            _tmpNat.Clear(); _tmpConn.Clear();
            LastTrace = fwd;
            PacketTraced?.Invoke(fwd, back, d, o.Dst);
        }
        Changed?.Invoke();
        return hops;
    }

    int Rtt(WalkResult a, WalkResult b) => (int)Math.Round(a.Latency + (b?.Latency ?? 0) + _rng.NextDouble() * 0.6);

    /// <summary>宛先から送信元への応答(エコー応答や TCP 応答)。</summary>
    WalkResult Reply(WalkResult fwd, Packet orig, bool sideEffects)
    {
        var dst = fwd.To;
        var p = fwd.Final ?? orig;
        // Windows のファイアウォールがエコー要求を拒否している
        if (dst.IsHost && dst.Host.IcmpBlocked && p.Proto == "icmp") return new WalkResult { Fail = $"{dst.Name} の Windows ファイアウォールが ICMP エコー要求を拒否しました" };
        var rp = new Packet
        {
            Src = p.Dst, Dst = p.Src, Vrf = p.Vrf, Proto = p.Proto, ProtoNum = p.ProtoNum, SPort = p.DPort, DPort = p.SPort,
            IcmpType = p.Proto == "icmp" ? 0 : p.IcmpType, IcmpId = p.IcmpId, TcpAckOrRst = p.Proto == "tcp", Size = p.Size,
            Ttl = dst.IsHost ? 128 : dst.Os == Os.Asa ? 255 : 255
        };
        return Walk(dst, rp, sideEffects);
    }

    WalkResult IcmpError(Device from, Packet orig, int type, int code, Iface via)
    {
        var src = via?.PrimaryIp ?? orig.Dst;
        var p = new Packet { Src = orig.Dst, Dst = orig.Src, Proto = "icmp", IcmpType = type, IcmpCode = code, Vrf = orig.Vrf, Embedded = orig.Clone() };
        return Walk(from, p, sideEffects: false);
    }

    // ======================= 1 方向の転送 =======================
    /// <summary>パケットを start から宛先まで転送する(ホップごとの判断を記録)。</summary>
    public WalkResult Walk(Device start, Packet pkt0, bool sideEffects)
    {
        var r = new WalkResult();
        var pkt = pkt0.Clone();
        _cur = pkt;
        var cur = start;
        Iface inIf = null;
        for (int guard = 0; guard < 64; guard++)
        {
            var hop = new Hop { Dev = cur, In = inIf };
            r.Hops.Add(hop);
            if (!cur.PoweredOn) { return Fail(r, cur, "機器の電源が入っていません"); }

            // ---------- ホスト ----------
            if (cur.IsHost)
            {
                var (hip, hmask, hgw) = HostAddr(cur);
                if (inIf != null)
                {
                    if (hip == pkt.Dst) { hop.Note = "宛先に到着"; return Deliver(r, cur, inIf, pkt); }
                    return Fail(r, cur, "ホストは転送しないので破棄");
                }
                var nic = HostNic(cur);
                if (hip == null || nic == null || !nic.Op.Up) return Fail(r, cur, "IP アドレスが設定されていない、またはケーブルが抜けています");
                if (pkt.Dst == hip) return Deliver(r, cur, nic, pkt);
                var net = Pfx.FromMask(hip.Value, hmask.Value);
                Ip nh;
                if (net.Contains(pkt.Dst)) nh = pkt.Dst;
                else if (hgw != null) nh = hgw.Value;
                else return Fail(r, cur, "既定ゲートウェイが設定されていません", code: 'G');
                hop.Out = nic; hop.NextHop = nh;
                hop.Note = net.Contains(pkt.Dst) ? "同じサブネットなので直接送る" : $"別のサブネットなので既定ゲートウェイ {nh} へ送る";
                var nx = NextL2(cur, nic, nh, pkt, hop, sideEffects);
                if (nx.Next == null) return Fail(r, cur, nx.Why ?? $"{nh} の MAC アドレスを ARP で解決できません", arp: true);
                r.Latency += nx.Lat;
                cur = nx.Next.Dev; inIf = nx.Next;
                continue;
            }

            // ---------- ASA ----------
            if (cur.Os == Os.Asa)
            {
                var a = AsaForward(cur, inIf, pkt, hop, sideEffects);
                if (a.Deliver) return Deliver(r, cur, inIf, pkt);
                if (a.Fail != null) return Fail(r, cur, a.Fail, code: a.Code, icmpFrom: a.IcmpFrom);
                var nx2 = NextL2(cur, a.Out, a.Nh, pkt, hop, sideEffects);
                if (nx2.Next == null) return Fail(r, cur, nx2.Why ?? $"{a.Nh} の ARP を解決できません", arp: true);
                hop.Out = a.Out; hop.NextHop = a.Nh;
                r.Latency += nx2.Lat;
                cur = nx2.Next.Dev; inIf = nx2.Next;
                continue;
            }

            // ---------- ルーター / L3 スイッチ ----------
            var notes = new List<string>();
            if (inIf != null)
            {
                if (inIf.Cfg.AclIn != null && !AclPermits(cur, inIf.Cfg.AclIn, pkt, count: sideEffects, iface: inIf, dir: "in"))
                {
                    hop.Note = $"{inIf.Short} の受信 ACL「{inIf.Cfg.AclIn}」で拒否";
                    return Fail(r, cur, hop.Note, code: inIf.Cfg.IpUnreachables ? 'U' : '.', icmpFrom: inIf.Cfg.IpUnreachables ? inIf.PrimaryIp : null, flag: "!A");
                }
                if (inIf.Cfg.NatOutside) { var n = NatOutsideIn(cur, pkt, sideEffects); if (n != null) notes.Add(n); }
            }
            // 自分宛て
            if (OwnsForDelivery(cur, pkt.Dst, pkt.Vrf, inIf))
            {
                hop.Note = string.Join("、", notes.Append("自分宛てなので受信"));
                return Deliver(r, cur, inIf, pkt);
            }
            if (inIf != null && !cur.Routing)
                return Fail(r, cur, $"{cur.Hostname} は IP ルーティングが無効(no ip routing)なので転送しない");
            // TTL(転送する前に減らし、0 なら ICMP 時間超過)
            if (inIf != null)
            {
                pkt.Ttl--;
                if (pkt.Ttl <= 0)
                {
                    hop.Note = "TTL が 0 になったので破棄(ICMP 時間超過を返す)";
                    return Fail(r, cur, hop.Note, code: '&', icmpFrom: inIf.PrimaryIp);
                }
            }
            // 経路の検索
            Route route;
            Ip nhIp; Iface outIf;
            if (!cur.Routing)
            {
                var gw = cur.Cfg.DefaultGateway;
                var direct = cur.Live.FirstOrDefault(i => i.Op.Up && i.OnSubnet(pkt.Dst) && i.Vrf == pkt.Vrf);
                if (direct != null) { outIf = direct; nhIp = pkt.Dst; notes.Add("直結サブネット宛て"); }
                else if (gw != null && cur.Live.FirstOrDefault(i => i.Op.Up && i.OnSubnet(gw.Value)) is Iface gi) { outIf = gi; nhIp = gw.Value; notes.Add($"ip default-gateway {gw} へ"); }
                else return Fail(r, cur, "経路がない(ip default-gateway も未設定)");
                route = null;
            }
            else
            {
                route = Lookup(cur, pkt.Vrf, pkt.Dst);
                if (route == null)
                {
                    hop.Note = $"{pkt.Dst} への経路がないので破棄";
                    return Fail(r, cur, hop.Note, code: inIf != null && inIf.Cfg.IpUnreachables ? 'U' : '.', icmpFrom: inIf?.PrimaryIp, flag: "!N");
                }
                var usable = route.Nhs.Where(n => n.Null0 || n.Out != null && n.Out.Op.Up).ToList();
                if (usable.Count == 0) return Fail(r, cur, "出力インターフェースがダウンしています");
                var choice = usable[(int)((pkt.Src.V ^ pkt.Dst.V ^ (uint)pkt.DPort) % (uint)usable.Count)];
                if (choice.Null0)
                {
                    hop.Note = $"経路 {route.P} の出力先が Null0(集約経路の穴)なので破棄";
                    return Fail(r, cur, hop.Note, code: 'U', icmpFrom: inIf?.PrimaryIp, flag: "!H");
                }
                outIf = choice.Out;
                nhIp = choice.Ip.IsZero ? pkt.Dst : choice.Ip;
                notes.Add($"経路 {route.P} [{route.Code}] により {outIf.Short}{(choice.Ip.IsZero ? "(直結)" : " → " + choice.Ip)} へ" + (usable.Count > 1 ? $"(等コスト {usable.Count} 経路のうち 1 つ)" : ""));
            }
            // NAT(内側 → 外側)
            if (inIf != null && inIf.Cfg.NatInside && outIf.Cfg.NatOutside)
            {
                var n = NatInsideOut(cur, pkt, outIf, sideEffects);
                if (n != null) notes.Add(n);
            }
            // 送信 ACL(自分が出したパケットには適用されない)
            if (inIf != null && outIf.Cfg.AclOut != null && !AclPermits(cur, outIf.Cfg.AclOut, pkt, count: sideEffects, iface: outIf, dir: "out"))
            {
                hop.Note = string.Join("、", notes.Append($"{outIf.Short} の送信 ACL「{outIf.Cfg.AclOut}」で拒否"));
                return Fail(r, cur, hop.Note, code: inIf.Cfg.IpUnreachables ? 'U' : '.', icmpFrom: inIf.PrimaryIp, flag: "!A");
            }
            // MTU
            if (pkt.Size > outIf.IpMtu)
            {
                if (pkt.Df)
                {
                    hop.Note = $"{outIf.Short} の IP MTU {outIf.IpMtu} を超え、DF ビットが立っているので破棄";
                    return Fail(r, cur, hop.Note, code: 'M', icmpFrom: inIf?.PrimaryIp ?? outIf.PrimaryIp);
                }
                notes.Add($"MTU {outIf.IpMtu} を超えるので分割");
            }
            hop.Out = outIf; hop.NextHop = nhIp;
            hop.Note = string.Join("、", notes);
            var nx3 = NextL2(cur, outIf, nhIp, pkt, hop, sideEffects);
            if (nx3.Next == null) return Fail(r, cur, nx3.Why ?? $"次ホップ {nhIp} の ARP が解決できない", arp: nx3.ArpPending, code: '.');
            r.Latency += nx3.Lat;
            cur = nx3.Next.Dev; inIf = nx3.Next;
        }
        return Fail(r, cur, "ホップ数が多すぎる(ルーティング・ループ)");
    }

    WalkResult Deliver(WalkResult r, Device d, Iface i, Packet p)
    {
        r.Delivered = true; r.To = d; r.ToIf = i; r.Code = '!'; r.Final = p;
        return r;
    }

    WalkResult Fail(WalkResult r, Device d, string why, char code = '.', Ip? icmpFrom = null, string flag = null, bool arp = false)
    {
        r.Final ??= _cur;
        r.Delivered = false; r.Fail = why; r.FailAt = d; r.Code = code; r.IcmpFrom = icmpFrom; r.TraceFlag = flag; r.ArpDrop = arp;
        if (r.Hops.Count > 0 && r.Hops[^1].Note == null) r.Hops[^1].Note = why;
        return r;
    }

    /// <summary>自分宛てとして受け取るアドレスか(インターフェースのアドレス・HSRP の仮想 IP)。</summary>
    bool OwnsForDelivery(Device d, Ip dst, string vrf, Iface inIf)
    {
        if (d.Live.Any(i => i.Op.Up && i.Vrf == (vrf ?? "") && i.OwnsIp(dst))) return true;
        if (d.Op.Hsrp.Any(h => h.State == "Active" && h.Vip == dst)) return true;
        return false;
    }

    // ======================= L2(ARP と経路上のスイッチ)=======================
    (Iface Next, double Lat, string Why, bool ArpPending) NextL2(Device cur, Iface outIf, Ip nh, Packet pkt, Hop hop, bool sideEffects)
    {
        var node = EpNode(outIf);
        if (node == null) return (null, 0, $"{outIf.Short} が L2 のどこにもつながっていません", false);
        if (StormSegs.Contains(node.Seg)) return (null, 0, "ループ(ブロードキャスト・ストーム)で転送できません", false);
        var target = FindOnSegment(node.Seg, nh, outIf);
        // ARP キャッシュ(IOS / NX-OS は未解決の最初のパケットを捨てる)
        var key = (outIf.Vrf, nh);
        bool had = cur.St.Arp.ContainsKey(key);
        if (target == null)
        {
            if (sideEffects && !cur.IsHost && !had) cur.St.Arp[key] = new ArpEntry { Ip = nh, Mac = Mac.Zero, Iface = outIf, Time = Now };
            return (null, 0, $"{nh} が {outIf.Short} のセグメントに見つからない(ARP が解決できない)", false);
        }
        var mac = MacOf(target, nh);
        if (!had || cur.St.Arp[key].Mac == Mac.Zero)
        {
            if (sideEffects)
            {
                cur.St.Arp[key] = new ArpEntry { Ip = nh, Mac = mac, Iface = outIf, Time = Now };
                // 相手も要求元を学習する
                var tk = (target.Vrf, outIf.PrimaryIp ?? pkt.Src);
                if (!target.Dev.St.Arp.ContainsKey(tk) && outIf.PrimaryIp != null) target.Dev.St.Arp[tk] = new ArpEntry { Ip = outIf.PrimaryIp.Value, Mac = outIf.Mac, Iface = target, Time = Now };
                LearnPath(node, EpNode(target), outIf.Mac);
                LearnPath(EpNode(target), node, mac);
                if (!cur.IsHost && cur.Os != Os.Asa) return (null, 0, $"{nh} の ARP を解決中のため最初のパケットを破棄(IOS の動作)", true);
            }
        }
        else if (sideEffects) cur.St.Arp[key].Time = Now;
        // 経路上のスイッチ
        var path = L2Path(node, EpNode(target));
        if (path == null) return (null, 0, "L2 の経路が見つからない", false);
        double lat = 0.05;
        for (int k = 0; k < path.Count; k++)
        {
            var e = path[k];
            if (e.To.IsBridge) hop.L2.Add((e.To.Dev, e.In, k + 1 < path.Count ? path[k + 1].Out : null, e.To.Vlan));
            lat += 0.04;
            var cable = e.Wire?.Link?.Cable ?? "";
            if (cable.StartsWith("WAN")) lat += 4.2;
            else if (cable.StartsWith("INET")) lat += 7.5;
        }
        if (sideEffects)
        {
            outIf.OutPkts++; outIf.OutBytes += pkt.Size + 18;
            target.InPkts++; target.InBytes += pkt.Size + 18;
            LearnPath(node, EpNode(target), outIf.Mac);
        }
        return (target, lat, null, false);
    }

    /// <summary>セグメント上で IP を持つ端点(HSRP の Active、NAT のプロキシ ARP を含む)。</summary>
    Iface FindOnSegment(int seg, Ip ip, Iface exclude)
    {
        foreach (var n in L2Nodes)
        {
            if (n.Seg != seg || n.IsBridge || n.Ep == exclude) continue;
            var i = n.Ep;
            if (!i.Dev.PoweredOn) continue;
            if (i.Dev.IsHost) { if (HostAddr(i.Dev).Ip == ip && i.Op.Up) return i; continue; }
            if (i.Op.Up && i.OwnsIp(ip)) return i;
        }
        var h = HsrpOwner(ip, seg);
        if (h != null && h != exclude) return h;
        // NAT の inside global(静的 NAT)はルーターがプロキシ ARP で応答する
        foreach (var n in L2Nodes.Where(n => n.Seg == seg && !n.IsBridge && n.Ep != exclude))
        {
            var i = n.Ep;
            if (i.Dev.Os == Os.IosXe && i.Cfg.NatOutside && i.OnSubnet(ip) && i.Dev.Cfg.NatRules.Any(rr => rr.Static && rr.Global == ip)) return i;
            if (i.Dev.Os == Os.Asa && i.Cfg.Nameif != null && i.OnSubnet(ip) && AsaProxyArp(i, ip)) return i;
        }
        return null;
    }

    static Mac MacOf(Iface target, Ip ip)
    {
        foreach (var h in target.Dev.Op.Hsrp)
            if (h.Iface == target && h.State == "Active" && h.Vip == ip) return h.VMac;
        return target.Mac;
    }

    /// <summary>L2 グラフ上の最短経路(辺の列)。</summary>
    public List<L2Edge> L2Path(L2Node from, L2Node to)
    {
        if (from == null || to == null) return null;
        if (from == to) return new List<L2Edge>();
        var prev = new Dictionary<L2Node, (L2Node From, L2Edge Edge)>();
        var q = new Queue<L2Node>(); q.Enqueue(from);
        var seen = new HashSet<L2Node> { from };
        while (q.Count > 0)
        {
            var x = q.Dequeue();
            if (x == to) break;
            // 端点は通り抜けない(ホストや L3 ポートはブリッジしない)
            if (!x.IsBridge && x != from) continue;
            foreach (var e in x.Adj)
            {
                if (!seen.Add(e.To)) continue;
                prev[e.To] = (x, e);
                q.Enqueue(e.To);
            }
        }
        if (!prev.ContainsKey(to)) return null;
        var path = new List<L2Edge>();
        var cur = to;
        while (cur != from)
        {
            var (f, e) = prev[cur];
            path.Add(e);
            cur = f;
        }
        path.Reverse();
        return path;
    }

    /// <summary>フレームの送信元 MAC を、通過したスイッチで学習する。</summary>
    void LearnPath(L2Node from, L2Node to, Mac mac)
    {
        var path = L2Path(from, to);
        if (path == null) return;
        foreach (var e in path)
        {
            if (!e.To.IsBridge) continue;
            var sw = e.To.Dev;
            var port = e.In;
            if (port == null) continue;
            var key = (e.To.Vlan, mac);
            if (sw.St.MacTable.TryGetValue(key, out var ex) && ex.Type != "DYNAMIC") continue;
            sw.St.MacTable[key] = new MacEntry { Vlan = e.To.Vlan, Mac = mac, Port = port, Time = Now };
        }
    }

    // ======================= ACL =======================
    /// <summary>ACL で許可されるか(一致したエントリのヒット数を数え、log 付きならログを出す)。</summary>
    public bool AclPermits(Device d, string name, Packet p, bool count, Iface iface = null, string dir = null)
    {
        if (!d.Cfg.Acls.TryGetValue(name, out var acl)) return true;   // 存在しない ACL は全許可(IOS の動作)
        foreach (var e in acl.Entries)
        {
            if (!AclSyntax.Match(e, !acl.Extended, p)) continue;
            if (count)
            {
                e.Hits++;
                if (e.Log || e.LogInput)
                {
                    var verb = e.Action == "permit" ? "permitted" : "denied";
                    var body = acl.Extended
                        ? (p.Proto is "tcp" or "udp" ? $"list {name} {verb} {p.Proto} {p.Src}({p.SPort}){(e.LogInput && iface != null ? $" {iface.Name} " : " ")}-> {p.Dst}({p.DPort}), 1 packet" : p.Proto == "icmp" ? $"list {name} {verb} icmp {p.Src}{(e.LogInput && iface != null ? $" ({iface.Name} )" : "")} -> {p.Dst} ({p.IcmpType}/{p.IcmpCode}), 1 packet" : $"list {name} {verb} {p.ProtoNum} {p.Src} -> {p.Dst}, 1 packet")
                        : $"list {name} {verb} {p.Src} 1 packet";
                    Syslog(d, acl.Extended ? (p.Proto is "tcp" or "udp" ? "SEC-6-IPACCESSLOGP" : p.Proto == "icmp" ? "SEC-6-IPACCESSLOGDP" : "SEC-6-IPACCESSLOGNP") : "SEC-6-IPACCESSLOGS", body,
                        $"{d.Hostname}: ACL「{name}」のエントリ {e.Seq}({e.Action})に一致しました({p})", "SEC");
                }
            }
            return e.Action == "permit";
        }
        return false;   // 暗黙の deny
    }

    // ======================= 名前解決 =======================
    public Ip? ResolveName(Device from, string name)
    {
        if (Ip.TryParse(name, out var ip)) return ip;
        var d = Devices.FirstOrDefault(x => x.Hostname.Equals(name, StringComparison.OrdinalIgnoreCase) || x.Fqdn.Equals(name, StringComparison.OrdinalIgnoreCase) || x.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (d == null) return null;
        // DNS サーバーに到達できる場合だけ解決する(ルーターは ip domain lookup と name-server が必要)
        if (!from.IsHost)
        {
            if (!from.Cfg.DomainLookup || from.Cfg.NameServers.Count == 0) return null;
            if (!from.Cfg.NameServers.Any(ns => OwnerOf(ns, "") is Device s && s.IsHost && Reachable(from, ns))) return null;
        }
        else
        {
            var dns = from.Host.Dhcp ? from.Host.LeaseDns : from.Host.Dns;
            if (!dns.Any(ns => OwnerOf(ns, "") is Device s && s.IsHost && Reachable(from, ns))) return null;
        }
        if (d.IsHost) return HostAddr(d).Ip;
        return d.Live.Where(i => i.Kind == IfKind.Loopback && i.PrimaryIp != null).Select(i => i.PrimaryIp).FirstOrDefault()
            ?? d.Live.Where(i => i.Op.Up && i.PrimaryIp != null && i.Vrf == "").Select(i => i.PrimaryIp).FirstOrDefault();
    }
}
