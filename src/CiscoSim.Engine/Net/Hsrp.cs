namespace CiscoSim.Engine;

/// <summary>HSRP グループの運用状態(1 台・1 インターフェース・1 グループ)。</summary>
public sealed class HsrpRt
{
    public Iface Iface;
    public HsrpGroupCfg Cfg;
    public int Version;
    public string State = "Init";   // Active / Standby / Listen / Init / Speak
    public int Priority;            // トラッキング反映後
    public Ip? Vip;
    public Iface ActiveIf, StandbyIf;
    public Mac VMac;
    public bool VipConflict;
    public int DownTracks;
}

public sealed partial class Network
{
    readonly Dictionary<string, Iface> _hsrpActive = new();

    public static Mac HsrpMac(int version, int group) => version == 2 ? new Mac(0x00000C9FF000UL | (ulong)group) : new Mac(0x00000C07AC00UL | (ulong)(group & 0xFF));

    void Hsrp()
    {
        foreach (var d in Devices) d.Op.Hsrp.Clear();
        var all = new List<HsrpRt>();
        foreach (var d in Devices.Where(x => x.PoweredOn && !x.IsHost && x.Os != Os.Asa))
        {
            if (d.Os == Os.NxOs && !d.Cfg.Features.Contains("hsrp")) continue;
            foreach (var i in d.Live.Where(i => i.Cfg.Hsrp.Count > 0 && !i.IsSwitchport))
                foreach (var g in i.Cfg.Hsrp.Values)
                {
                    var h = new HsrpRt { Iface = i, Cfg = g, Version = i.Cfg.HsrpVersion, Vip = g.Vip, VMac = HsrpMac(i.Cfg.HsrpVersion, g.Group) };
                    int dec = 0;
                    foreach (var (obj, dv) in g.Tracks)
                        if (!(d.Op.Tracks.TryGetValue(obj, out var up) && up)) { dec += dv; h.DownTracks++; }
                    h.Priority = Math.Max(0, g.Priority - dec);
                    if (!i.Op.Up || i.PrimaryIp == null) h.State = "Init";
                    else h.State = "Listen";
                    d.Op.Hsrp.Add(h);
                    all.Add(h);
                }
        }
        // 同じ L2 セグメント・同じグループ番号・同じバージョン・同じ認証で 1 つのグループになる
        foreach (var grp in all.Where(h => h.State != "Init").GroupBy(h => (SegOf(h.Iface), h.Cfg.Group, h.Version, h.Cfg.AuthMd5 ?? h.Cfg.AuthText ?? "")))
        {
            var members = grp.ToList();
            var key = $"{grp.Key.Item1}|{grp.Key.Group}|{grp.Key.Version}|{grp.Key.Item4}";
            HsrpRt Best(IEnumerable<HsrpRt> xs) => xs.OrderByDescending(h => h.Priority).ThenByDescending(h => h.Iface.PrimaryIp.Value.V).FirstOrDefault();
            _hsrpActive.TryGetValue(key, out var prevIf);
            var active = members.FirstOrDefault(h => h.Iface == prevIf);
            var best = Best(members);
            if (active == null) active = best;
            else if (best != active && best.Cfg.Preempt && (best.Priority > active.Priority || best.Priority == active.Priority && best.Iface.PrimaryIp.Value > active.Iface.PrimaryIp.Value))
                active = best;
            _hsrpActive[key] = active.Iface;
            var standby = Best(members.Where(h => h != active));
            var vip = active.Vip ?? members.FirstOrDefault(h => h.Vip != null)?.Vip;
            foreach (var h in members)
            {
                h.State = h == active ? "Active" : h == standby ? "Standby" : "Listen";
                h.ActiveIf = active.Iface;
                h.StandbyIf = standby?.Iface;
                if (h.Vip != null && vip != null && h.Vip != vip) h.VipConflict = true;
                h.Vip ??= vip;
            }
        }
        // 認証キーの違う HSRP hello を受け取った(同じセグメント・同じグループなのに別グループになった)
        foreach (var seg in all.Where(h => h.State != "Init").GroupBy(h => (SegOf(h.Iface), h.Cfg.Group, h.Version)))
        {
            var keys = seg.Select(h => h.Cfg.AuthMd5 ?? h.Cfg.AuthText ?? "").Distinct().ToList();
            foreach (var h in seg)
            {
                var d = h.Iface.Dev;
                var logKey = $"hsrpauth:{h.Iface.Name}:{h.Cfg.Group}";
                var other = seg.FirstOrDefault(x => (x.Cfg.AuthMd5 ?? x.Cfg.AuthText ?? "") != (h.Cfg.AuthMd5 ?? h.Cfg.AuthText ?? ""));
                if (keys.Count > 1 && other != null)
                {
                    if (d.St.Logged.Add(logKey))
                        Syslog(d, "HSRP-4-BADAUTH", $"Bad authentication from {other.Iface.PrimaryIp}, group {h.Cfg.Group}, remote state {other.State}",
                            $"{d.Hostname} {h.Iface.Short}: HSRP グループ {h.Cfg.Group} の認証キーが相手({other.Iface.Dev.Hostname})と一致しません。互いの hello を無視するので、両方が Active になります", "HSRP");
                }
                else d.St.Logged.Remove(logKey);
            }
        }
        // 相手がいない(1 台だけ)グループは自分が Active
        foreach (var h in all.Where(h => h.State == "Listen" && h.ActiveIf == null))
        {
            if (h.Vip == null) continue;   // 仮想 IP を学習できない
            h.State = "Active"; h.ActiveIf = h.Iface;
        }
    }

    /// <summary>その IP を HSRP の Active として持っているインターフェース。</summary>
    public Iface HsrpOwner(Ip ip, int seg)
    {
        foreach (var d in Devices)
            foreach (var h in d.Op.Hsrp)
                if (h.State == "Active" && (h.Vip == ip || h.Cfg.SecondaryVips.Contains(ip)) && (seg < 0 || SegOf(h.Iface) == seg)) return h.Iface;
        return null;
    }
}
