namespace CiscoSim.Engine;

/// <summary>ASA の転送判断の結果。</summary>
public sealed class AsaDecision
{
    public bool Deliver;
    public string Fail;
    public char Code = '.';
    public Ip? IcmpFrom;
    public Iface Out;
    public Ip Nh;
    public List<(string Phase, string Type, string Subtype, string Result, string Config, string Info)> Phases = new();
    public string DropReason;
}

/// <summary>
/// ASA(Adaptive Security Appliance)のパケット処理。セキュリティ・レベル、アクセス・リスト(access-group)、
/// オブジェクト NAT、ステートフルな接続表(TCP/UDP は常に、ICMP は inspect icmp のときだけ)を模擬する。
/// ASA は既定で TTL を減らさない(traceroute に現れない)。
/// </summary>
public sealed partial class Network
{
    public AsaDecision AsaForward(Device fw, Iface inIf, Packet p, Hop hop, bool side, bool trace = false)
    {
        var r = new AsaDecision();
        var a = fw.Cfg.Asa;
        var notes = new List<string>();
        // ASA 自身が送信元
        if (inIf == null)
        {
            var route = Lookup(fw, "", p.Dst);
            if (route == null) { r.Fail = "経路がない"; return r; }
            var nh0 = route.Nhs.First();
            r.Out = nh0.Out; r.Nh = nh0.Ip.IsZero ? p.Dst : nh0.Ip;
            hop.Note = $"ASA 自身から {r.Out.Cfg.Nameif} へ送信";
            return r;
        }
        var inName = inIf.Cfg.Nameif;
        ExpireConns(fw);
        if (inName == null) { r.Fail = $"{inIf.Name} に nameif がないので破棄"; hop.Note = r.Fail; return r; }
        // 戻りの通信(接続表に一致)
        var conn = fw.St.Conns.Concat(_tmpConn.Where(x => x.Dev == fw).Select(x => x.C)).FirstOrDefault(c => c.Proto == p.Proto && c.OutIf == inName && c.Dst == p.Src && MappedSrcMatch(fw, c, p));
        Ip realDst = p.Dst;
        if (conn != null)
        {
            // 送信元 NAT を元に戻す
            p.Dst = conn.Src;
            if (p.Proto is "tcp" or "udp") p.DPort = conn.SPort;
            else if (p.Proto == "icmp") p.IcmpId = conn.SPort;
            r.Phases.Add(("", "FLOW-LOOKUP", "", "ALLOW", "", "Found flow with id " + (Math.Abs(conn.GetHashCode()) % 100000) + ", using existing flow"));
            notes.Add("接続表に一致(戻りの通信なので許可)");
        }
        else
        {
            // 宛先の静的 NAT(外 → 内)
            foreach (var o in a.Objects.Values.Where(o => o.NatType == "static" && o.NatMapped == inName))
            {
                var mapped = o.NatTarget == "interface" ? inIf.PrimaryIp : Ip.TryParse(o.NatTarget, out var mi) ? mi : a.Objects.TryGetValue(o.NatTarget ?? "", out var mo) ? mo.A : (Ip?)null;
                if (mapped == p.Dst)
                {
                    p.Dst = o.A;
                    if (side) o.UntranslateHits++;
                    var dp = p.Proto == "icmp" ? 0 : p.DPort;
                    r.Phases.Add(("", "UN-NAT", "static", "ALLOW", $"object network {o.Name}\n nat ({o.NatReal},{o.NatMapped}) static {o.NatTarget}", $"NAT divert to egress interface {o.NatReal}\nUntranslate {mapped}/{dp} to {o.A}/{dp}"));
                    notes.Add($"静的 NAT で宛先 {mapped} → {o.A}");
                    break;
                }
            }
        }
        // ASA 宛て
        if (fw.Live.Any(i => i.Op.Up && i.OwnsIp(p.Dst)))
        {
            var target = fw.Live.First(i => i.OwnsIp(p.Dst));
            if (target != inIf)
            {
                r.Fail = $"ASA は入ってきたインターフェース({inName})以外のアドレス({p.Dst})には応答しない";
                hop.Note = r.Fail;
                return r;
            }
            if (p.Proto == "icmp" && a.IcmpRules.Any(x => x.If == inName && x.Rule.StartsWith("deny")))
            {
                r.Fail = $"icmp deny により {inName} での ICMP を拒否"; hop.Note = r.Fail; return r;
            }
            r.Deliver = true; hop.Note = "ASA 自身宛て"; return r;
        }
        // 経路
        var rt = Lookup(fw, "", p.Dst);
        if (rt == null || rt.Nhs.All(n => n.Out == null))
        {
            r.Phases.Add(("", "ROUTE-LOOKUP", "", "DROP", "", "(no-route) No route to host"));
            r.Fail = $"{p.Dst} への経路がない"; r.DropReason = "(no-route) No route to host"; hop.Note = r.Fail; return r;
        }
        var nh = rt.Nhs.First(n => n.Out != null);
        var outIf = nh.Out;
        var outName = outIf.Cfg.Nameif;
        r.Phases.Add(("", "ROUTE-LOOKUP", "Resolve Egress Interface", "ALLOW", "", $"found next-hop {(nh.Ip.IsZero ? p.Dst : nh.Ip)} using egress ifc  {outName}"));
        if (conn == null)
        {
            // ICMP のエラー(time-exceeded / unreachable)は inspect icmp error があれば通す
            bool icmpError = p.Proto == "icmp" && p.IcmpType is 3 or 11;
            bool errOk = icmpError && a.Inspect.Contains("icmp error") && fw.St.Conns.Any(c => c.Src == p.Dst);
            if (!errOk)
            {
                var ag = a.AccessGroups.FirstOrDefault(g => g.If == inName && g.Dir == "in");
                int inLvl = inIf.Cfg.SecurityLevel ?? 0, outLvl = outIf.Cfg.SecurityLevel ?? 0;
                if (ag.Acl != null)
                {
                    var permit = AsaAclPermits(fw, ag.Acl, p, side, out var ace);
                    if (!permit)
                    {
                        r.Phases.Add(("", "ACCESS-LIST", "", "DROP", ace != null && ace != "deny ip any any" ? $"access-group {ag.Acl} in interface {inName}\naccess-list {ag.Acl} {ace}" : "Implicit Rule", ""));
                        r.DropReason = "(acl-drop) Flow is denied by configured rule";
                        if (side) AsaDenyLog(fw, p, inName, outName, ag.Acl);
                        r.Fail = $"ASA: {inName} の access-group「{ag.Acl}」で拒否"; hop.Note = string.Join("、", notes.Append(r.Fail));
                        return r;
                    }
                    r.Phases.Add(("", "ACCESS-LIST", "log", "ALLOW", $"access-group {ag.Acl} in interface {inName}\naccess-list {ag.Acl} {ace}", ""));
                    notes.Add($"access-group「{ag.Acl}」で許可");
                }
                else if (inLvl < outLvl || inLvl == outLvl && !a.SameSecurityInter)
                {
                    r.Phases.Add(("", "ACCESS-LIST", "", "DROP", "Implicit Rule", ""));
                    r.DropReason = "(acl-drop) Flow is denied by configured rule";
                    if (side) AsaDenyLog(fw, p, inName, outName, null);
                    r.Fail = inLvl == outLvl ? $"ASA: 同じセキュリティ・レベル({inLvl})間の通信は既定で拒否" : $"ASA: セキュリティ・レベルの低い {inName}({inLvl})から高い {outName}({outLvl})への新しい通信は、ACL で許可しない限り拒否"
                        + (p.Proto == "icmp" && p.IcmpType == 0 ? "(ICMP の応答は inspect icmp がないと戻りの通信として扱われない)" : "");
                    hop.Note = string.Join("、", notes.Append(r.Fail));
                    return r;
                }
                else
                {
                    r.Phases.Add(("", "ACCESS-LIST", "", "ALLOW", "Implicit Rule", ""));
                    notes.Add($"セキュリティ・レベル {inLvl} → {outLvl} なので許可");
                }
            }
            // 送信元 NAT(オブジェクト NAT)
            var src0 = p.Src; int sport0 = p.Proto == "icmp" ? p.IcmpId : p.SPort;
            foreach (var o in a.Objects.Values.Where(o => o.NatType != null && o.NatReal == inName && (o.NatMapped == outName || o.NatMapped == "any") && o.Matches(p.Src)))
            {
                Ip mapped;
                if (o.NatTarget == "interface") mapped = outIf.PrimaryIp.Value;
                else if (Ip.TryParse(o.NatTarget, out var mi)) mapped = mi;
                else if (a.Objects.TryGetValue(o.NatTarget ?? "", out var mo)) mapped = mo.A;
                else continue;
                p.Src = mapped;
                if (side)
                {
                    o.TranslateHits++;
                    // 変換表(xlate)。PAT は通信が終わっても timeout pat-xlate(30 秒)残る
                    if (o.NatType == "dynamic")
                    {
                        var xp = p.Proto == "icmp" ? p.IcmpId : p.SPort;
                        fw.St.Nat.RemoveAll(x => x.Proto == p.Proto && x.InLocal == src0 && x.InLocalPort == sport0);
                        fw.St.Nat.Add(new NatEntry { Proto = p.Proto, InLocal = src0, InLocalPort = sport0, InGlobal = p.Src, InGlobalPort = xp, OutLocal = p.Dst, OutGlobal = p.Dst, Created = Now, Used = Now });
                    }
                }
                if (o.NatType == "dynamic")
                {
                    int port = sport0;
                    while (fw.St.Conns.Any(c => c.Proto == p.Proto && c.Mapped == mapped + ":" + port && c.Src != src0)) port++;
                    if (p.Proto == "icmp") p.IcmpId = port; else p.SPort = port;
                }
                r.Phases.Add(("", "NAT", "", "ALLOW", $"object network {o.Name}\n nat ({o.NatReal},{o.NatMapped}) {o.NatType} {o.NatTarget}", $"{(o.NatType == "dynamic" ? "Dynamic" : "Static")} translate {src0}/{sport0} to {p.Src}/{(p.Proto == "icmp" ? p.IcmpId : p.SPort)}"));
                notes.Add($"オブジェクト NAT({o.Name})で送信元 {src0} → {p.Src}");
                if (side) Syslog(fw, o.NatType == "dynamic" ? "ASA-6-305011" : "ASA-6-305011", $"Built {(o.NatType == "dynamic" ? "dynamic" : "static")} {p.Proto.ToUpperInvariant()} translation from {inName}:{src0}/{sport0} to {outName}:{p.Src}/{(p.Proto == "icmp" ? p.IcmpId : p.SPort)}");
                break;
            }
            // 接続表(ICMP は inspect icmp のときだけ状態を持つ)
            bool stateful = p.Proto is "tcp" or "udp" || p.Proto == "icmp" && p.IcmpType == 8 && a.Inspect.Contains("icmp");
            if (stateful && !side)
                _tmpConn.Add((fw, new AsaConn { Proto = p.Proto, InIf = inName, OutIf = outName, Src = src0, SPort = sport0, Dst = p.Dst, DPort = p.Proto == "icmp" ? p.IcmpId : p.DPort, Created = Now, Mapped = p.Src + ":" + (p.Proto == "icmp" ? p.IcmpId : p.SPort) }));
            if (stateful && side)
            {
                fw.St.Conns.RemoveAll(c => c.Proto == p.Proto && c.Src == src0 && c.Dst == p.Dst && c.SPort == sport0);
                fw.St.Conns.Add(new AsaConn { Proto = p.Proto, InIf = inName, OutIf = outName, Src = src0, SPort = sport0, Dst = p.Dst, DPort = p.Proto == "icmp" ? p.IcmpId : p.DPort, Created = Now, Mapped = p.Src + ":" + (p.Proto == "icmp" ? p.IcmpId : p.SPort), Bytes = p.Size });
                if (fw.St.Conns.Count > 500) fw.St.Conns.RemoveAt(0);
                Syslog(fw, p.Proto == "tcp" ? "ASA-6-302013" : p.Proto == "udp" ? "ASA-6-302015" : "ASA-6-302020",
                    p.Proto == "icmp" ? $"Built outbound ICMP connection for faddr {p.Dst}/0 gaddr {p.Src}/{p.IcmpId} laddr {src0}/{sport0} type 8 code 0"
                    : $"Built outbound {p.Proto.ToUpperInvariant()} connection {3000 + fw.St.Conns.Count} for {outName}:{p.Dst}/{p.DPort} ({p.Dst}/{p.DPort}) to {inName}:{src0}/{sport0} ({p.Src}/{p.SPort})");
            }
            if (stateful) r.Phases.Add(("", "INSPECT", p.Proto == "icmp" ? "np-inspect" : "", "ALLOW", p.Proto == "icmp" ? "class-map inspection_default\n match default-inspection-traffic\npolicy-map global_policy\n class inspection_default\n  inspect icmp \nservice-policy global_policy global" : "", ""));
            r.Phases.Add(("", "FLOW-CREATION", "", "ALLOW", "", stateful ? "New flow created with id " + (3000 + fw.St.Conns.Count) + ", packet dispatched to next module" : ""));
        }
        else
        {
            // 戻りの送信元 NAT(静的)の逆変換は不要。戻りパケットは conn で処理済み
        }
        // TTL は減らさない(既定)
        r.Out = outIf;
        r.Nh = nh.Ip.IsZero ? p.Dst : nh.Ip;
        hop.Note = string.Join("、", notes.Append($"{outName}({outIf.Name})へ転送。ASA は TTL を減らさない"));
        return r;
    }

    /// <summary>到達確認(Probe)の間だけ使う一時的な接続表。</summary>
    readonly List<(Device Dev, AsaConn C)> _tmpConn = new();

    /// <summary>接続表の期限切れを消す(ICMP 2 秒、UDP 2 分、TCP 1 時間 — 既定の timeout)。</summary>
    public void ExpireConns(Device fw)
    {
        var now = Now;
        fw.St.Conns.RemoveAll(c => (now - c.Created).TotalSeconds > (c.Proto == "icmp" ? 2 : c.Proto == "udp" ? 120 : 3600));
        fw.St.Nat.RemoveAll(x => !x.Static && (now - x.Used).TotalSeconds > 30 && !fw.St.Conns.Any(c => c.Src == x.InLocal && c.SPort == x.InLocalPort && c.Proto == x.Proto));
    }

    bool MappedSrcMatch(Device fw, AsaConn c, Packet p)
    {
        // 戻りの宛先 = NAT 後の送信元(Flags に mapped:port を保存)
        var parts = c.Mapped?.Split(':');
        if (parts == null || parts.Length != 2) return c.Src == p.Dst;
        var mip = Ip.Parse(parts[0]);
        int mport = int.Parse(parts[1]);
        if (p.Proto == "icmp") return mip == p.Dst && p.IcmpId == mport && p.IcmpType == 0;
        return mip == p.Dst && p.DPort == mport && c.DPort == p.SPort;
    }

    /// <summary>ASA が ARP に代理応答するアドレス(NAT の mapped アドレス)。</summary>
    bool AsaProxyArp(Iface i, Ip ip)
    {
        var a = i.Dev.Cfg.Asa;
        if (a == null) return false;
        foreach (var o in a.Objects.Values.Where(o => o.NatType != null && o.NatMapped == i.Cfg.Nameif))
        {
            if (Ip.TryParse(o.NatTarget, out var mi) && mi == ip) return true;
            if (a.Objects.TryGetValue(o.NatTarget ?? "", out var mo) && mo.Matches(ip)) return true;
        }
        return false;
    }

    /// <summary>ASA の ACL(実 IP で評価、object / object-group も使える)。</summary>
    public bool AsaAclPermits(Device fw, string name, Packet p, bool count, out string aceText)
    {
        aceText = null;
        if (!fw.Cfg.Acls.TryGetValue(name, out var acl)) return false;
        foreach (var e in acl.Entries)
        {
            if (e.Action == "remark" || e.Inactive) continue;
            if (!AsaAddrMatch(fw, e.Src, e.SrcObj, p.Src) || !AsaAddrMatch(fw, e.Dst, e.DstObj, p.Dst)) continue;
            if (e.Proto != "ip" && e.Proto != p.Proto) continue;
            if (e.DstPort != null && (p.Proto is not ("tcp" or "udp") || !e.DstPort.Matches(p.DPort))) continue;
            if (e.IcmpType != null && (p.Proto != "icmp" || p.IcmpType != e.IcmpType)) continue;
            if (count) e.Hits++;
            aceText = AsaCli.AceText(e, fw.Cfg.Asa);
            return e.Action == "permit";
        }
        aceText = "deny ip any any";
        return false;
    }

    static bool AsaAddrMatch(Device fw, WildAddr w, string obj, Ip ip)
    {
        if (obj == null) return w.Matches(ip);
        var a = fw.Cfg.Asa;
        if (a.Objects.TryGetValue(obj, out var o)) return o.Matches(ip);
        if (a.Groups.TryGetValue(obj, out var g))
            return g.Lines.Any(l =>
            {
                var t = l.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (t.Length >= 2 && t[0] == "network-object" && t[1] == "object" && t.Length >= 3) return a.Objects.TryGetValue(t[2], out var oo) && oo.Matches(ip);
                if (t.Length >= 3 && t[0] == "network-object" && t[1] == "host") return Ip.TryParse(t[2], out var h) && h == ip;
                if (t.Length >= 3 && t[0] == "network-object" && Ip.TryParse(t[1], out var n) && Ip.TryParse(t[2], out var m)) return Pfx.FromMask(n, m).Contains(ip);
                return false;
            });
        return false;
    }

    void AsaDenyLog(Device fw, Packet p, string inName, string outName, string acl)
    {
        if (acl != null)
            Syslog(fw, "ASA-4-106023", p.Proto is "tcp" or "udp"
                ? $"Deny {p.Proto} src {inName}:{p.Src}/{p.SPort} dst {outName}:{p.Dst}/{p.DPort} by access-group \"{acl}\" [0x0, 0x0]"
                : $"Deny {p.Proto} src {inName}:{p.Src} dst {outName}:{p.Dst} (type {p.IcmpType}, code {p.IcmpCode}) by access-group \"{acl}\" [0x0, 0x0]",
                $"{fw.Hostname}: {inName} の ACL「{acl}」で拒否しました({p})", "SEC");
        else if (p.Proto == "icmp")
            Syslog(fw, "ASA-3-106014", $"Deny inbound icmp src {inName}:{p.Src} dst {outName}:{p.Dst} (type {p.IcmpType}, code {p.IcmpCode})", $"{fw.Hostname}: セキュリティ・レベルにより {inName} からの ICMP(タイプ {p.IcmpType})を拒否しました", "SEC");
        else if (p.Proto == "tcp")
            Syslog(fw, "ASA-2-106001", $"Inbound TCP connection denied from {p.Src}/{p.SPort} to {p.Dst}/{p.DPort} flags SYN  on interface {inName}", $"{fw.Hostname}: {inName} からの TCP 接続を拒否しました({p})", "SEC");
        else
            Syslog(fw, "ASA-2-106006", $"Deny inbound UDP from {p.Src}/{p.SPort} to {p.Dst}/{p.DPort} on interface {inName}", $"{fw.Hostname}: {inName} からの UDP を拒否しました({p})", "SEC");
    }
}
