namespace CiscoSim.Engine;

/// <summary>IOS の NAT(inside source: 静的 NAT・動的 NAT・PAT)。</summary>
public sealed partial class Network
{
    static int PortOf(Packet p) => p.Proto == "icmp" ? p.IcmpId : p.SPort;

    /// <summary>到達確認(Probe)の間だけ使う一時的な NAT 変換(状態を残さずに往復を確かめるため)。</summary>
    readonly List<(Device Dev, NatEntry E)> _tmpNat = new();
    IEnumerable<NatEntry> NatTable(Device d) => d.St.Nat.Concat(_tmpNat.Where(x => x.Dev == d).Select(x => x.E));
    static int DPortOf(Packet p) => p.Proto == "icmp" ? p.IcmpId : p.DPort;

    /// <summary>内側から外側へ: 送信元を変換する。説明文を返す(変換しなければ null)。</summary>
    string NatInsideOut(Device d, Packet p, Iface outIf, bool sideEffects)
    {
        var st = d.St;
        var proto = p.Proto is "tcp" or "udp" or "icmp" ? p.Proto : null;
        // 既存の変換
        var ex = NatTable(d).FirstOrDefault(e => e.InLocal == p.Src && (e.Proto == null || e.Proto == proto && e.InLocalPort == PortOf(p)) && (e.Static || e.OutLocal == p.Dst));
        foreach (var r in d.Cfg.NatRules.Where(r => r.Static))
        {
            if (r.Local != p.Src) continue;
            if (r.Proto != null && (r.Proto != proto || r.LocalPort != p.SPort)) continue;
            var global = r.GlobalIface != null ? d.Find(r.GlobalIface)?.PrimaryIp ?? r.Global : r.Global;
            var old = p.Src;
            p.Src = global;
            if (r.Proto != null) p.SPort = r.GlobalPort;
            if (sideEffects)
            {
                st.NatHits++;
                if (r.Proto == null && !st.Nat.Any(e => e.Static && e.InLocal == old && e.Proto == null))
                    st.Nat.Add(new NatEntry { Static = true, InLocal = old, InGlobal = global, Created = Now, Used = Now });
                if (proto != null && !st.Nat.Any(e => !e.Static && e.InLocal == old && e.Proto == proto && e.InLocalPort == PortOf(p) && e.OutLocal == p.Dst))
                    st.Nat.Add(new NatEntry { Proto = proto, InLocal = old, InLocalPort = PortOf(p), InGlobal = global, InGlobalPort = PortOf(p), OutLocal = p.Dst, OutGlobal = p.Dst, OutPort = DPortOf(p), Created = Now, Used = Now });
            }
            else if (proto != null) _tmpNat.Add((d, new NatEntry { Proto = proto, InLocal = old, InLocalPort = PortOf(p), InGlobal = global, InGlobalPort = PortOf(p), OutLocal = p.Dst, OutGlobal = p.Dst, OutPort = DPortOf(p), Created = Now, Used = Now }));
            return $"静的 NAT で送信元 {old} → {global} に変換";
        }
        if (ex != null && !ex.Static)
        {
            var old = p.Src;
            p.Src = ex.InGlobal;
            if (proto == "icmp") p.IcmpId = ex.InGlobalPort; else if (proto != null) p.SPort = ex.InGlobalPort;
            if (sideEffects) { ex.Used = Now; st.NatHits++; }
            return $"NAT 変換表の既存エントリで送信元 {old} → {ex.InGlobal} に変換";
        }
        foreach (var r in d.Cfg.NatRules.Where(r => !r.Static))
        {
            if (!d.Cfg.Acls.ContainsKey(r.Acl)) continue;
            if (!AclPermits(d, r.Acl, new Packet { Src = p.Src, Dst = p.Dst, Proto = p.Proto, ProtoNum = p.ProtoNum, SPort = p.SPort, DPort = p.DPort }, count: false)) continue;
            Ip global;
            if (r.Iface != null)
            {
                var gi = d.Find(r.Iface);
                if (gi?.PrimaryIp == null) { if (sideEffects) st.NatMisses++; return null; }
                global = gi.PrimaryIp.Value;
            }
            else if (r.Pool != null && d.Cfg.NatPools.TryGetValue(r.Pool, out var pool))
            {
                // プールから未使用のアドレス(overload なら先頭を共有)
                global = pool.Start;
                if (!r.Overload)
                {
                    var used = st.Nat.Where(e => !e.Static).Select(e => e.InGlobal).ToHashSet();
                    var free = Enumerable.Range(0, (int)(pool.End.V - pool.Start.V + 1)).Select(k => pool.Start.Add(k)).FirstOrDefault(a => !used.Contains(a));
                    if (free == default) { if (sideEffects) st.NatMisses++; return "NAT プールのアドレスが足りず変換できない"; }
                    global = free;
                }
            }
            else continue;
            int lport = PortOf(p);
            int gport = lport;
            if (r.Overload || r.Iface != null)
                while (st.Nat.Any(e => e.InGlobal == global && e.Proto == proto && e.InGlobalPort == gport && e.InLocal != p.Src)) gport++;
            var old = p.Src;
            p.Src = global;
            if (proto == "icmp") p.IcmpId = gport; else if (proto != null) p.SPort = gport;
            var ne = new NatEntry { Proto = proto, InLocal = old, InLocalPort = lport, InGlobal = global, InGlobalPort = gport, OutLocal = p.Dst, OutGlobal = p.Dst, OutPort = DPortOf(p), Created = Now, Used = Now };
            if (sideEffects) { st.NatMisses++; st.Nat.Add(ne); }
            else _tmpNat.Add((d, ne));
            return $"{(r.Overload || r.Iface != null ? "PAT(overload)" : "動的 NAT")} で送信元 {old} → {global} に変換";
        }
        return null;
    }

    /// <summary>外側から内側へ: 宛先を元に戻す(戻りのパケット、静的 NAT 宛て)。</summary>
    string NatOutsideIn(Device d, Packet p, bool sideEffects)
    {
        var st = d.St;
        var proto = p.Proto is "tcp" or "udp" or "icmp" ? p.Proto : null;
        // ICMP エラー(時間超過・到達不能)は、中に入っている元のパケットで変換表を探す
        if (p.Proto == "icmp" && p.IcmpType is 3 or 11 && p.Embedded is Packet em)
        {
            var eproto = em.Proto is "tcp" or "udp" or "icmp" ? em.Proto : null;
            var ee = NatTable(d).FirstOrDefault(x => x.InGlobal == em.Src && (x.Proto == null || x.Proto == eproto && x.InGlobalPort == PortOf(em)));
            if (ee != null)
            {
                var old0 = p.Dst;
                p.Dst = ee.InLocal;
                em.Src = ee.InLocal;
                if (ee.Proto == "icmp") em.IcmpId = ee.InLocalPort; else if (ee.Proto != null) em.SPort = ee.InLocalPort;
                if (sideEffects) st.NatHits++;
                return $"ICMP エラーの中の元パケットで NAT 変換表を引き、宛先 {old0} → {ee.InLocal} に戻す";
            }
            return null;   // ICMP エラーは ID で照合しない
        }
        var e = NatTable(d).FirstOrDefault(x => !x.Static && x.InGlobal == p.Dst && x.Proto == proto && x.InGlobalPort == DPortOf(p) && x.OutGlobal == p.Src);
        if (e != null)
        {
            var old = p.Dst;
            p.Dst = e.InLocal;
            if (proto == "icmp") p.IcmpId = e.InLocalPort; else if (proto != null) p.DPort = e.InLocalPort;
            if (sideEffects) { e.Used = Now; st.NatHits++; }
            return $"NAT 変換表により宛先 {old} → {e.InLocal} に戻す";
        }
        foreach (var r in d.Cfg.NatRules.Where(r => r.Static))
        {
            var global = r.GlobalIface != null ? d.Find(r.GlobalIface)?.PrimaryIp ?? r.Global : r.Global;
            if (global != p.Dst) continue;
            if (r.Proto != null && (r.Proto != proto || r.GlobalPort != p.DPort)) continue;
            var old = p.Dst;
            p.Dst = r.Local;
            if (r.Proto != null) p.DPort = r.LocalPort;
            if (sideEffects)
            {
                st.NatHits++;
                if (proto != null && r.Proto == null && !st.Nat.Any(x => !x.Static && x.InLocal == r.Local && x.OutLocal == p.Src && x.Proto == proto))
                    st.Nat.Add(new NatEntry { Proto = proto, InLocal = r.Local, InLocalPort = DPortOf(p), InGlobal = global, InGlobalPort = DPortOf(p), OutLocal = p.Src, OutGlobal = p.Src, OutPort = PortOf(p), Created = Now, Used = Now });
            }
            return $"静的 NAT により宛先 {old} → {r.Local} に変換";
        }
        return null;
    }
}
