using System.Globalization;

namespace CiscoSim.Engine;

/// <summary>画面の「いま起きたこと」に出す出来事。</summary>
public sealed class NetEvent
{
    public DateTime Time;
    public string Device;
    public string Kind;        // LINK / STP / OSPF / BGP / HSRP / CONFIG / ERROR / PACKET / FAULT / DHCP / NAT / SEC
    public string Message;     // 日本語の説明
    public string Syslog;      // 対応する syslog(あれば)
}

/// <summary>ネットワーク全体(機器・ケーブル・時刻・ログ・収束計算)。</summary>
public sealed partial class Network
{
    public List<Device> Devices = new();
    public List<Link> Links = new();

    static Network()
    {
        // 機器の出力は英語表記(月名・曜日など)。OS の地域設定に左右されないようにする
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
    }
    public TimeSpan ClockOffset;
    public bool Loading;                 // 初期設定の読み込み中(ログ・収束を抑止)
    public bool Initial;                 // 起動直後の収束(経過時間を「ずっと前から動いていた」ことにする)
    int _suspend;
    bool _pending;

    /// <summary>機器のコンソールに出す非同期出力(ログなど)。</summary>
    public event Action<Device, string> ConsoleOut;
    /// <summary>画面の出来事一覧。</summary>
    public event Action<NetEvent> Activity;
    /// <summary>状態が変わった(画面の再描画用)。</summary>
    public event Action Changed;

    public DateTime UtcNow => DateTime.UtcNow + ClockOffset;
    public DateTime Now => DateTime.Now + ClockOffset;

    public Device this[string name] => Devices.FirstOrDefault(d => d.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    // ======================= 構築 =======================

    public Device AddDevice(string name, string pid, string site, string role, float x, float y)
    {
        var p = Platform.All[pid];
        var d = new Device { Name = name, P = p, Net = this, Site = site, Role = role, X = x, Y = y, Index = Devices.Count };
        d.BaseMac = MakeBaseMac(d);
        d.Serial = p.SerialPrefix != null ? p.SerialPrefix + (2400 + (Hash(name) % 400)).ToString("D4") + (char)('A' + Hash(name + "s") % 26) + (Hash(name + "t") % 1000).ToString("D3") : "";
        d.BootTime = Now.AddDays(-(38 + Hash(name) % 90)).AddHours(-(Hash(name + "h") % 23)).AddMinutes(-(Hash(name + "m") % 59));
        if (p.Os == Os.Windows) d.Host = new HostConfig();
        int idx = 1;
        foreach (var spec in p.Ports)
        {
            for (int n = spec.From; n <= spec.To; n++)
            {
                var i = new Iface
                {
                    Dev = d, Type = spec.Type, Num = spec.Type.Kind is IfKind.Nic ? n.ToString() : spec.Prefix + n, Spec = spec,
                    PortIndex = spec.Mgmt ? 0 : idx++,
                    Mac = d.BaseMac.Add(spec.Mgmt ? 0x7F : idx),
                    LastChange = d.BootTime
                };
                if (spec.Type.Kind == IfKind.Nic) i.Mac = d.BaseMac.Add(n - 1);
                d.Ifaces.Add(i);
            }
        }
        // 既定で存在する論理インターフェース
        if (p.Os == Os.IosXe)
        {
            if (p.IsSwitch) { var v1 = d.GetOrCreate(IfTypes.IosVlan, "1"); v1.LastChange = d.BootTime; }
            d.GetOrCreate(IfTypes.IosNull, "0");
        }
        ApplyFactoryDefaults(d);
        Devices.Add(d);
        return d;
    }

    static int Hash(string s)
    {
        unchecked
        {
            int h = 23;
            foreach (var c in s) h = h * 31 + c;
            return Math.Abs(h);
        }
    }

    static Mac MakeBaseMac(Device d)
    {
        // 実在する Cisco の OUI の例から機種ごとに選ぶ(学習用の架空の値)
        ulong oui = d.P.Pid switch
        {
            "C9300-48P" => 0x00A3D1,
            "C9200L-24P-4G" => 0x70B317,
            "C9500-48Y4C" => 0x2C3F0B,
            "C9500-24Y4C" => 0x0C11E7,
            "C8300-1N1S-4T2X" => 0xC4B239,
            "C8200-1N-4T" => 0x6C4136,
            "ASR1001-X" => 0x0035A4,
            "N9K-C93180YC-FX3" => 0x7C21D8,
            "FPR-3110" => 0xB0C53C,
            "SERVER" => 0x00505A,
            _ => 0xD09466
        };
        ulong low = (ulong)((Hash(d.Name) % 0xFF) << 16 | (d.Index + 1) << 8);
        return new Mac((oui << 24) | low);
    }

    /// <summary>工場出荷時の既定設定(ホスト名以外は空)。</summary>
    public void ApplyFactoryDefaults(Device d)
    {
        d.Cfg = new DeviceConfig();
        foreach (var i in d.Ifaces) { d.ResetIface(i); if (!i.IsPhysical && i.Kind is not (IfKind.App or IfKind.Bluetooth or IfKind.Null) && !(i.Kind == IfKind.Svi && i.Num == "1")) i.Exists = false; }
        if (d.Os == Os.IosXe)
        {
            d.Cfg.Lines.Add(new LineCfg { Kind = "con", From = 0, To = 0, Stopbits1 = true });
            // VTY は 1 本ずつ持つ(表示時に同じ設定の連続した行をまとめる)。スイッチは 0-15、ルーターは 0-4
            for (int v = 0; v <= (d.P.IsSwitch ? 15 : 4); v++) d.Cfg.Lines.Add(new LineCfg { Kind = "vty", From = v, To = v, Login = "login" });
            if (d.P.IsSwitch)
            {
                foreach (var v in new[] { 1, 1002, 1003, 1004, 1005 }) d.Cfg.Vlans[v] = new VlanCfg { Id = v };
                d.Cfg.IpRouting = false;
            }
            else d.Cfg.IpRouting = true;
            var mgmt = d.Ifaces.FirstOrDefault(i => i.Spec?.Mgmt == true);
            if (mgmt != null)
            {
                var vrf = d.P.IsSwitch ? "Mgmt-vrf" : "Mgmt-intf";
                d.Cfg.Vrfs[vrf] = new VrfCfg { Name = vrf, Ipv4Af = true, Ipv6Af = true };
                mgmt.Cfg.Vrf = vrf;
                mgmt.Cfg.Switchport = false;
            }
            foreach (var bt in d.Ifaces.Where(i => i.Kind == IfKind.Bluetooth)) { bt.Cfg.Vrf = "Mgmt-vrf"; bt.Cfg.Switchport = false; }
        }
        else if (d.Os == Os.NxOs)
        {
            foreach (var v in new[] { 1 }) d.Cfg.Vlans[v] = new VlanCfg { Id = v };
            d.Cfg.Hostname = "switch";
            d.Cfg.VtpMode = "off";
            d.Cfg.Lines.Add(new LineCfg { Kind = "con", From = 0, To = 0 });
            d.Cfg.Lines.Add(new LineCfg { Kind = "vty", From = 0, To = 0 });
            d.Cfg.IpRouting = true;
            d.Cfg.CdpRun = true;
            d.Cfg.StpPathcostLong = false;
            d.Cfg.Features.Add("ssh");
            d.Cfg.Vrfs["management"] = new VrfCfg { Name = "management" };
            var mg = d.Ifaces.FirstOrDefault(i => i.Kind == IfKind.Mgmt);
            if (mg != null) { mg.Cfg.Vrf = "management"; mg.Cfg.Switchport = false; }
        }
        else if (d.Os == Os.Asa)
        {
            d.Cfg.Asa = new AsaConfig();
            d.Cfg.IpRouting = true;
            d.Cfg.CdpRun = false;
        }
    }

    public Link Connect(Device a, string ia, Device b, string ib, string cable = null, string xcvrA = null, string xcvrB = null)
    {
        var i1 = a.Find(ia) ?? throw new InvalidOperationException($"{a.Name} に {ia} がありません");
        var i2 = b.Find(ib) ?? throw new InvalidOperationException($"{b.Name} に {ib} がありません");
        if (i1.Link != null || i2.Link != null) throw new InvalidOperationException($"{a.Name} {ia} または {b.Name} {ib} は接続済みです");
        var l = new Link { A = i1, B = i2, Cable = cable };
        i1.Link = l; i2.Link = l;
        i1.Transceiver = xcvrA ?? DefaultXcvr(i1, i2);
        i2.Transceiver = xcvrB ?? DefaultXcvr(i2, i1);
        Links.Add(l);
        return l;
    }

    static string DefaultXcvr(Iface me, Iface peer)
    {
        if (me.Spec?.Media != null) return null;   // 銅線ポート
        int sp = Math.Min(me.Spec?.SpeedMbps ?? 1000, peer.Spec?.SpeedMbps ?? 1000);
        if (me.Dev.Os == Os.Windows || peer.Dev.Os == Os.Windows) sp = Math.Min(sp, me.Spec?.SpeedMbps ?? 1000);
        return sp switch
        {
            >= 100000 => "QSFP-100G-SR4-S",
            >= 40000 => "QSFP-40G-SR4",
            >= 25000 => "SFP-25G-SR-S",
            >= 10000 => "SFP-10G-SR",
            _ => "GLC-SX-MMD"
        };
    }

    // ======================= 変更の通知と収束 =======================

    /// <summary>設定・状態が変わったら呼ぶ。収束計算を行い、ログを出す。</summary>
    public void Touch()
    {
        if (Loading || _suspend > 0) { _pending = true; return; }
        Converge();
        Changed?.Invoke();
    }

    /// <summary>まとめて変更する間、収束計算を止める。</summary>
    public IDisposable Batch()
    {
        _suspend++;
        return new ActionOnDispose(() =>
        {
            _suspend--;
            if (_suspend == 0 && _pending) { _pending = false; Touch(); }
        });
    }

    sealed class ActionOnDispose : IDisposable
    {
        readonly Action _a;
        public ActionOnDispose(Action a) { _a = a; }
        public void Dispose() => _a();
    }

    public void RaiseChanged() => Changed?.Invoke();

    // ======================= ログ =======================

    /// <summary>syslog を記録し、コンソールに出す。facility 例 "LINK-3-UPDOWN"。</summary>
    public void Syslog(Device d, string facSevMnem, string text, string jpExplain = null, string kind = null)
    {
        if (Loading || !d.PoweredOn) return;
        int sev = 6;
        var parts = facSevMnem.Split('-');
        if (parts.Length >= 3) int.TryParse(parts[^2], out sev);
        var line = FormatLog(d, facSevMnem, text);
        d.St.LogSeq++;
        d.St.Log.Add(new LogLine { Time = Now, Sev = sev, Text = line, Seq = d.St.LogSeq });
        if (d.St.Log.Count > 2000) d.St.Log.RemoveRange(0, 500);
        if (ConsoleLogEnabled(d, sev)) ConsoleOut?.Invoke(d, line + "\n");
        if (jpExplain != null || kind != null)
            Activity?.Invoke(new NetEvent { Time = Now, Device = d.Name, Kind = kind ?? "LOG", Message = jpExplain ?? text, Syslog = "%" + facSevMnem + ": " + text });
    }

    /// <summary>syslog を伴わない出来事(学習者向けの説明だけ)。</summary>
    public void Explain(Device d, string kind, string jp)
    {
        if (Loading) return;
        Activity?.Invoke(new NetEvent { Time = Now, Device = d?.Name, Kind = kind, Message = jp });
    }

    static readonly Dictionary<string, int> SevByName = new()
    {
        ["emergencies"] = 0, ["alerts"] = 1, ["critical"] = 2, ["errors"] = 3, ["warnings"] = 4, ["notifications"] = 5, ["informational"] = 6, ["debugging"] = 7
    };
    public static int SevLevel(string name) => name == null ? 7 : SevByName.TryGetValue(name, out var v) ? v : int.TryParse(name, out var n) ? n : 7;

    bool ConsoleLogEnabled(Device d, int sev)
    {
        if (d.Os == Os.Asa) return d.Cfg.Asa?.LoggingConsole != null && sev <= SevLevel(d.Cfg.Asa.LoggingConsole);
        if (d.Cfg.LoggingConsoleOff) return false;
        return sev <= SevLevel(d.Cfg.LoggingConsoleLevel ?? "debugging");
    }

    public string FormatLog(Device d, string facSevMnem, string text)
    {
        switch (d.Os)
        {
            case Os.NxOs:
                return $"{DeviceTime(d).ToString("yyyy MMM d HH:mm:ss", CultureInfo.InvariantCulture)} {d.Hostname} %{facSevMnem}: {text}";
            case Os.Asa:
                return (d.Cfg.Asa?.LoggingTimestamp == true ? DeviceTime(d).ToString("MMM dd yyyy HH:mm:ss", CultureInfo.InvariantCulture) + ": " : "") + $"%{facSevMnem}: {text}";
            default:
                if (!d.Cfg.TimestampsLog) return $"%{facSevMnem}: {text}";
                var t = d.Cfg.TimestampsLocalTime ? DeviceTime(d) : UtcNow;
                var star = NtpSynced(d) ? "" : "*";
                var ts = t.ToString(d.Cfg.TimestampsMsec ? "MMM d HH:mm:ss.fff" : "MMM d HH:mm:ss", CultureInfo.InvariantCulture);
                if (d.Cfg.TimestampsShowTz) ts += " " + (d.Cfg.TimestampsLocalTime ? (d.Cfg.TzName ?? "UTC") : "UTC");
                return $"{star}{ts}: %{facSevMnem}: {text}";
        }
    }

    /// <summary>機器の時計(clock timezone を反映)。</summary>
    public DateTime DeviceTime(Device d) => UtcNow.AddHours(d.Cfg.TzHours).AddMinutes(d.Cfg.TzMins);

    public string TzLabel(Device d) => d.Cfg.TzName ?? "UTC";

    /// <summary>NTP で同期しているか(設定された NTP サーバーに到達できるか)。</summary>
    public bool NtpSynced(Device d)
    {
        if (d.Cfg.NtpMaster) return true;
        if (d.Cfg.NtpServers.Count == 0) return false;
        if (_ntpCache.TryGetValue(d, out var v)) return v;
        bool ok = false;
        foreach (var s in d.Cfg.NtpServers)
        {
            var srv = OwnerOf(s.Ip, "");
            if (srv == null || !(srv.IsHost ? srv.Host?.NtpServer == true : srv.Cfg.NtpMaster || srv.Cfg.NtpServers.Count > 0)) continue;
            if (Reachable(d, s.Ip)) { ok = true; break; }
        }
        _ntpCache[d] = ok;
        return ok;
    }
    readonly Dictionary<Device, bool> _ntpCache = new();

    public void Out(Device d, string text) => ConsoleOut?.Invoke(d, text);
}
