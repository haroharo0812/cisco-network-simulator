using System.Drawing.Drawing2D;
using CiscoSim.Engine;

namespace CiscoSim.App;

/// <summary>
/// ネットワーク構成図。機器をクリックするとコンソールが開き、右クリックで障害を起こせる。
/// リンクの色: 緑=up、橙の破線=STP でブロック中、赤=ダウン(ケーブル断・err-disable)、灰色の破線=shutdown。
/// 直前の ping / tracert などのパケットの経路を青(届いた)・赤(止まった)の矢印で重ねて表示する。
/// </summary>
sealed class TopologyPanel : Control
{
    LabContext _lab;
    Network Net => _lab.Net;
    readonly ToolTip _tip = new() { InitialDelay = 300, ReshowDelay = 100, AutoPopDelay = 15000 };
    readonly ContextMenuStrip _menu = new();
    string _tipText;
    Device _hover;
    public Device Selected;
    public bool ShowPortNames = true;

    WalkResult _traceFwd, _traceBack;
    DateTime _traceAt;
    readonly System.Windows.Forms.Timer _fade = new() { Interval = 500 };

    /// <summary>機器をクリックした(コンソールを開く)。</summary>
    public event Action<Device> DeviceActivated;
    /// <summary>障害の注入を頼む(LabContext.Fault の書式)。</summary>
    public event Action<string> FaultRequested;

    public TopologyPanel()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        BackColor = Color.White;
        Font = Theme.Ui(8.5f);
        _fade.Tick += (_, _) => { if (_traceFwd != null && (DateTime.Now - _traceAt).TotalSeconds > 20) { _traceFwd = null; _traceBack = null; Invalidate(); } };
        _fade.Start();
    }

    public void Attach(LabContext lab)
    {
        _lab = lab;
        Net.PacketTraced += (f, b, _, _) => { _traceFwd = f; _traceBack = b; _traceAt = DateTime.Now; BeginInvokeSafe(Invalidate); };
        Invalidate();
    }

    void BeginInvokeSafe(Action a) { if (IsHandleCreated) BeginInvoke(a); }

    // ======================= 座標 =======================
    const int Margin_ = 46;
    SizeF IconSize => new(Math.Clamp(Width / 26f, 30f, 52f), Math.Clamp(Width / 26f, 30f, 52f) * 0.72f);

    PointF Center(Device d) => new(Margin_ + d.X * (Width - 2 * Margin_), Margin_ / 2f + d.Y * (Height - 1.6f * Margin_));

    RectangleF IconRect(Device d)
    {
        var c = Center(d); var s = IconSize;
        return new RectangleF(c.X - s.Width / 2, c.Y - s.Height / 2, s.Width, s.Height);
    }

    IEnumerable<Device> Visible => Net.Devices.Where(d => !d.Hidden || d.Ifaces.Any(i => i.Link != null));

    // ======================= 描画 =======================
    static readonly Dictionary<string, Color> SiteColors = new()
    {
        ["東京本社"] = Color.FromArgb(236, 244, 252),
        ["東京本社 DC"] = Color.FromArgb(240, 236, 250),
        ["東京本社 DMZ"] = Color.FromArgb(252, 240, 232),
        ["東京本社 境界"] = Color.FromArgb(253, 246, 236),
        ["大阪支店"] = Color.FromArgb(236, 248, 238),
        ["名古屋支店"] = Color.FromArgb(246, 248, 230),
        ["通信事業者"] = Color.FromArgb(242, 242, 242),
        ["ISP"] = Color.FromArgb(242, 242, 242),
        ["インターネット"] = Color.FromArgb(242, 242, 242),
    };

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (_lab == null) return;
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        DrawSites(g);
        DrawLinks(g);
        DrawTrace(g);
        foreach (var d in Visible) DrawDevice(g, d);
        DrawLegend(g);
    }

    void DrawSites(Graphics g)
    {
        using var f = Theme.Ui(9f, FontStyle.Bold);
        foreach (var grp in Visible.GroupBy(d => d.Site))
        {
            var rs = grp.Select(IconRect).ToList();
            float x0 = rs.Min(r => r.X) - 26, y0 = rs.Min(r => r.Y) - 22, x1 = rs.Max(r => r.Right) + 26, y1 = rs.Max(r => r.Bottom) + 30;
            var rect = new RectangleF(x0, y0, x1 - x0, y1 - y0);
            using var path = Rounded(rect, 10);
            using var b = new SolidBrush(SiteColors.GetValueOrDefault(grp.Key, Color.FromArgb(245, 245, 245)));
            using var p = new Pen(Color.FromArgb(205, 212, 222));
            g.FillPath(b, path);
            g.DrawPath(p, path);
            g.DrawString(grp.Key, f, Brushes.DimGray, rect.X + 6, rect.Y + 3);
        }
    }

    static GraphicsPath Rounded(RectangleF r, float rad)
    {
        var p = new GraphicsPath();
        p.AddArc(r.X, r.Y, rad * 2, rad * 2, 180, 90);
        p.AddArc(r.Right - rad * 2, r.Y, rad * 2, rad * 2, 270, 90);
        p.AddArc(r.Right - rad * 2, r.Bottom - rad * 2, rad * 2, rad * 2, 0, 90);
        p.AddArc(r.X, r.Bottom - rad * 2, rad * 2, rad * 2, 90, 90);
        p.CloseFigure();
        return p;
    }

    /// <summary>リンクの描画位置(同じ機器の組の間に複数あるときは少しずらす)。</summary>
    (PointF A, PointF B) LinkLine(Link l)
    {
        var a = Center(l.A.Dev); var b = Center(l.B.Dev);
        var same = Net.Links.Where(x => x.A.Dev == l.A.Dev && x.B.Dev == l.B.Dev || x.A.Dev == l.B.Dev && x.B.Dev == l.A.Dev).ToList();
        if (same.Count > 1)
        {
            int k = same.IndexOf(l);
            float off = (k - (same.Count - 1) / 2f) * 7f;
            var dx = b.X - a.X; var dy = b.Y - a.Y; var len = (float)Math.Sqrt(dx * dx + dy * dy);
            if (len > 0) { var nx = -dy / len * off; var ny = dx / len * off; a = new PointF(a.X + nx, a.Y + ny); b = new PointF(b.X + nx, b.Y + ny); }
        }
        return (a, b);
    }

    enum LinkState { Up, Blocked, Down, Shut }

    static LinkState StateOf(Link l)
    {
        if (l.A.AdminDown || l.B.AdminDown) return LinkState.Shut;
        if (l.Cut || !l.A.Op.PhyUp || !l.B.Op.PhyUp || l.A.ErrDisabled != null || l.B.ErrDisabled != null) return LinkState.Down;
        bool blk(Iface i) { var lp = i.Op.BundledIn ?? i; return lp.Op.Stp.Count > 0 && lp.Op.Stp.Values.All(s => !s.Forwarding) || i.Op.ChFlag == 's' || i.Op.VpcSuspended; }
        if (blk(l.A) || blk(l.B)) return LinkState.Blocked;
        return LinkState.Up;
    }

    void DrawLinks(Graphics g)
    {
        using var f = Theme.Ui(7f);
        foreach (var l in Net.Links)
        {
            if (l.A.Dev.Hidden && l.A.Link == null) continue;
            var (a, b) = LinkLine(l);
            var st = StateOf(l);
            bool bundle = l.A.Op.Bundled || l.B.Op.Bundled;
            var color = st switch { LinkState.Up => Color.FromArgb(46, 160, 80), LinkState.Blocked => Color.FromArgb(230, 140, 20), LinkState.Down => Color.FromArgb(215, 50, 50), _ => Color.FromArgb(170, 170, 170) };
            using var pen = new Pen(color, bundle ? 3.2f : 2f);
            if (st is LinkState.Blocked or LinkState.Shut) pen.DashStyle = DashStyle.Dash;
            if (l.Cable?.Contains("WAN") == true || l.Cable?.Contains("INET") == true) pen.DashPattern = st == LinkState.Up ? new[] { 1f } : pen.DashPattern;
            g.DrawLine(pen, a, b);
            if (st == LinkState.Down && l.Cut)
            {
                var m = new PointF((a.X + b.X) / 2, (a.Y + b.Y) / 2);
                using var xp = new Pen(Color.FromArgb(215, 50, 50), 3f);
                g.DrawLine(xp, m.X - 6, m.Y - 6, m.X + 6, m.Y + 6);
                g.DrawLine(xp, m.X - 6, m.Y + 6, m.X + 6, m.Y - 6);
            }
            // ポート名は、選んでいる機器(とマウスを乗せている機器)のリンクだけに出す(全部出すと読めないため)
            bool focus = l.A.Dev == Selected || l.B.Dev == Selected || l.A.Dev == _hover || l.B.Dev == _hover;
            if (ShowPortNames && focus)
            {
                DrawPortLabel(g, f, l.A, a, b);
                DrawPortLabel(g, f, l.B, b, a);
            }
        }
    }

    void DrawPortLabel(Graphics g, Font f, Iface i, PointF from, PointF to)
    {
        if (i.Dev.IsHost) return;
        var dx = to.X - from.X; var dy = to.Y - from.Y; var len = (float)Math.Sqrt(dx * dx + dy * dy);
        if (len < 60) return;
        float t = Math.Min(0.4f, 40f / len);
        var p = new PointF(from.X + dx * t, from.Y + dy * t);
        var text = i.Short;
        var sz = g.MeasureString(text, f);
        var r = new RectangleF(p.X - sz.Width / 2, p.Y - sz.Height / 2, sz.Width, sz.Height);
        using var bg = new SolidBrush(Color.FromArgb(215, 255, 255, 255));
        g.FillRectangle(bg, r);
        g.DrawString(text, f, i.ErrDisabled != null ? Brushes.Red : Brushes.DimGray, r.Location);
    }

    void DrawDevice(Graphics g, Device d)
    {
        var r = IconRect(d);
        var c = !d.PoweredOn ? Color.FromArgb(160, 160, 160) : d.CarrierOwned ? Color.FromArgb(120, 130, 145) : Theme.Accent;
        if (d == Selected)
        {
            using var sel = new Pen(Color.FromArgb(255, 180, 0), 3f);
            g.DrawRectangle(sel, r.X - 5, r.Y - 5, r.Width + 10, r.Height + 10);
        }
        switch (d.Os)
        {
            case Os.Windows:
                if (d.P.Pid == "SERVER") Icons.Server(g, r, d.PoweredOn ? Color.FromArgb(70, 80, 95) : c); else Icons.Pc(g, r, d.PoweredOn ? Color.FromArgb(70, 80, 95) : c);
                break;
            case Os.Asa:
                Icons.Firewall(g, r, d.PoweredOn ? Color.FromArgb(200, 70, 40) : c);
                break;
            case Os.NxOs:
                Icons.Switch(g, r, d.PoweredOn ? Color.FromArgb(20, 70, 130) : c, true, "N9K");
                break;
            default:
                if (d.CarrierOwned) { Icons.Cloud(g, new RectangleF(r.X - 6, r.Y - 4, r.Width + 12, r.Height + 8), Color.FromArgb(200, 205, 212)); Icons.Router(g, new RectangleF(r.X + r.Width * 0.2f, r.Y + r.Height * 0.15f, r.Width * 0.6f, r.Height * 0.7f), c); }
                else if (d.P.IsSwitch) Icons.Switch(g, r, c, d.Routing);
                else Icons.Router(g, r, c);
                break;
        }
        if (!d.PoweredOn)
        {
            using var xp = new Pen(Color.FromArgb(215, 50, 50), 3f);
            g.DrawLine(xp, r.X, r.Y, r.Right, r.Bottom);
            g.DrawLine(xp, r.X, r.Bottom, r.Right, r.Y);
        }
        // 警告の印(err-disable・ストーム・vPC の問題)
        bool warn = d.PoweredOn && (d.Live.Any(i => i.ErrDisabled != null) || d.Op.StormVlans.Count > 0 || d.Os == Os.NxOs && d.Cfg.VpcDomain != null && !d.Op.VpcPeerOk);
        if (warn)
        {
            g.FillEllipse(Brushes.Red, r.Right - 6, r.Y - 8, 14, 14);
            using var wf = Theme.Ui(8f, FontStyle.Bold);
            g.DrawString("!", wf, Brushes.White, r.Right - 2, r.Y - 9);
        }
        using var nf = Theme.Ui(8.5f, FontStyle.Bold);
        using var rf = Theme.Ui(7.5f);
        var name = d.IsHost ? d.Name : d.Hostname;
        var ns = g.MeasureString(name, nf);
        g.DrawString(name, nf, d.PoweredOn ? Brushes.Black : Brushes.Gray, r.X + r.Width / 2 - ns.Width / 2, r.Bottom + 1);
        string sub = d.IsHost ? (Network.HostAddr(d).Ip?.ToString() ?? "(アドレスなし)") : d.Role;
        if (!string.IsNullOrEmpty(sub))
        {
            var ss = g.MeasureString(sub, rf);
            var col = d.IsHost && Network.HostAddr(d).Ip?.ToString().StartsWith("169.254.") == true ? Brushes.Red : Brushes.DimGray;
            g.DrawString(sub, rf, col, r.X + r.Width / 2 - ss.Width / 2, r.Bottom + ns.Height - 1);
        }
    }

    void DrawTrace(Graphics g)
    {
        if (_traceFwd == null) return;
        void Path(WalkResult w, Color col, float off)
        {
            var devs = w.Hops.Select(h => h.Dev).Where(d => d != null).ToList();
            if (!w.Delivered && w.FailAt != null && devs.LastOrDefault() != w.FailAt) devs.Add(w.FailAt);
            if (w.Delivered && w.To != null && devs.LastOrDefault() != w.To) devs.Add(w.To);
            using var pen = new Pen(Color.FromArgb(200, col), 4f) { CustomEndCap = new AdjustableArrowCap(4, 5) };
            for (int k = 0; k + 1 < devs.Count; k++)
            {
                var a = Center(devs[k]); var b = Center(devs[k + 1]);
                g.DrawLine(pen, a.X + off, a.Y + off, b.X + off, b.Y + off);
            }
            if (!w.Delivered && devs.Count > 0)
            {
                var r = IconRect(devs[^1]);
                using var xp = new Pen(Color.Red, 4f);
                g.DrawEllipse(xp, r.X - 8, r.Y - 8, r.Width + 16, r.Height + 16);
            }
        }
        Path(_traceFwd, _traceFwd.Delivered ? Color.FromArgb(30, 110, 230) : Color.FromArgb(220, 40, 40), -3);
        if (_traceBack != null) Path(_traceBack, _traceBack.Delivered ? Color.FromArgb(120, 70, 200) : Color.FromArgb(220, 40, 40), 3);
    }

    void DrawLegend(Graphics g)
    {
        using var f = Theme.Ui(8f);
        float x = 8, y = Height - 20;
        void Item(Color c, string text, bool dash)
        {
            using var p = new Pen(c, 2.5f) { DashStyle = dash ? DashStyle.Dash : DashStyle.Solid };
            g.DrawLine(p, x, y + 7, x + 22, y + 7);
            g.DrawString(text, f, Brushes.DimGray, x + 26, y);
            x += 30 + g.MeasureString(text, f).Width + 8;
        }
        Item(Color.FromArgb(46, 160, 80), "up", false);
        Item(Color.FromArgb(230, 140, 20), "STP でブロック/中断", true);
        Item(Color.FromArgb(215, 50, 50), "ダウン", false);
        Item(Color.FromArgb(170, 170, 170), "shutdown", true);
        Item(Color.FromArgb(30, 110, 230), "直前のパケット(行き)", false);
        Item(Color.FromArgb(120, 70, 200), "(帰り)", false);
        g.DrawString("機器をクリック → コンソール / 右クリック → 障害を起こす", f, Brushes.DimGray, x + 10, y);
    }

    // ======================= マウス =======================
    Device HitDevice(Point p) => Visible.LastOrDefault(d => { var r = IconRect(d); r.Inflate(8, 10); return r.Contains(p); });

    Link HitLink(Point p)
    {
        foreach (var l in Net.Links)
        {
            var (a, b) = LinkLine(l);
            if (DistToSeg(p, a, b) < 5) return l;
        }
        return null;
    }

    static float DistToSeg(PointF p, PointF a, PointF b)
    {
        float dx = b.X - a.X, dy = b.Y - a.Y;
        float t = Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / Math.Max(1e-3f, dx * dx + dy * dy), 0, 1);
        float x = a.X + t * dx - p.X, y = a.Y + t * dy - p.Y;
        return (float)Math.Sqrt(x * x + y * y);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_lab == null) return;
        var d = HitDevice(e.Location);
        string tip = null;
        if (d != null) tip = DeviceTip(d);
        else if (HitLink(e.Location) is Link l) tip = LinkTip(l);
        Cursor = d != null ? Cursors.Hand : Cursors.Default;
        if (tip != _tipText) { _tipText = tip; _tip.SetToolTip(this, tip ?? ""); }
        if (d != _hover) { _hover = d; Invalidate(); }
    }

    string DeviceTip(Device d)
    {
        if (d.IsHost)
        {
            var (ip, mask, gw) = Network.HostAddr(d);
            return $"{d.Name}({d.P.Family})\n{d.Role}\nIP: {ip?.ToString() ?? "なし"} / {mask}\nゲートウェイ: {gw?.ToString() ?? "なし"}\n{(d.Host.Dhcp ? "DHCP" : "固定アドレス")}{(d.Host.Team ? "・NIC チーミング(LACP)" : "")}";
        }
        var mgmt = d.Live.Where(i => i.Kind == IfKind.Loopback && i.PrimaryIp != null).Select(i => i.PrimaryIp).FirstOrDefault() ?? d.Live.Where(i => i.PrimaryIp != null && i.Op.Up).Select(i => i.PrimaryIp).FirstOrDefault();
        return $"{d.Hostname}  {d.P.Pid}\n{d.P.Description}\n{d.Role}(サイト: {d.Site})\n管理アドレス: {mgmt?.ToString() ?? "-"}\n{(d.PoweredOn ? "稼働中" : "電源断")}{(d.ConfigDirty ? "  ※未保存の設定変更あり" : "")}{(d.CarrierOwned ? "\n(通信事業者・ISP の機器)" : "")}";
    }

    static string LinkTip(Link l)
    {
        string End(Iface i) => $"{(i.Dev.IsHost ? i.Dev.Name : i.Dev.Hostname)} {i.Short}";
        var st = StateOf(l) switch { LinkState.Up => "up", LinkState.Blocked => "up(STP でブロック/中断)", LinkState.Down => l.Cut ? "ケーブル断" : "ダウン", _ => "shutdown" };
        var sp = l.A.Op.PhyUp ? $"{Math.Min(l.A.SpeedMbps, l.B.SpeedMbps) / 1000.0:0.#}G" : "";
        return $"{End(l.A)} ⇔ {End(l.B)}\n状態: {st} {sp}{(l.Cable != null ? "\n回線: " + l.Cable : "")}{(l.A.Op.BundledIn != null ? $"\n{l.A.Dev.Hostname} {l.A.Op.BundledIn.Short} のメンバー" : "")}";
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (_lab == null) return;
        var d = HitDevice(e.Location);
        if (e.Button == MouseButtons.Left && d != null) { Selected = d; Invalidate(); DeviceActivated?.Invoke(d); return; }
        if (e.Button != MouseButtons.Right) return;
        _menu.Items.Clear();
        if (d != null)
        {
            _menu.Items.Add($"{d.Name} のコンソールを開く", null, (_, _) => DeviceActivated?.Invoke(d));
            _menu.Items.Add(new ToolStripSeparator());
            if (d.PoweredOn) _menu.Items.Add("電源を切る(障害)", null, (_, _) => FaultRequested?.Invoke($"POWER {d.Name} off"));
            else _menu.Items.Add("電源を入れる", null, (_, _) => FaultRequested?.Invoke($"POWER {d.Name} on"));
            if (d.IsHost && d.Host.Dhcp) _menu.Items.Add("DHCP でアドレスを取り直す(ipconfig /renew)", null, (_, _) => FaultRequested?.Invoke($"RENEW {d.Name}"));
            var cables = new ToolStripMenuItem("ケーブル");
            foreach (var i in d.Ifaces.Where(i => i.Link != null && !(i.PeerIface.Dev.Hidden && false)).OrderBy(IosRun.SortKey))
            {
                var peer = i.PeerIface;
                var item = new ToolStripMenuItem($"{i.Short} ⇔ {(peer.Dev.IsHost ? peer.Dev.Name : peer.Dev.Hostname)} {peer.Short}{(i.Link.Cut ? "  (抜けている)" : "")}");
                var spec = $"{(i.Link.Cut ? "RESTORE" : "CUT")} {d.Name} {i.Name}";
                item.Click += (_, _) => FaultRequested?.Invoke(spec);
                item.Checked = !i.Link.Cut;
                cables.DropDownItems.Add(item);
            }
            if (cables.DropDownItems.Count > 0) _menu.Items.Add(cables);
            _menu.Show(this, e.Location);
            return;
        }
        if (HitLink(e.Location) is Link l)
        {
            var spec = $"{(l.Cut ? "RESTORE" : "CUT")} {l.A.Dev.Name} {l.A.Name}";
            _menu.Items.Add(l.Cut ? "ケーブルを挿す" : "ケーブルを抜く(障害)", null, (_, _) => FaultRequested?.Invoke(spec));
            _menu.Show(this, e.Location);
        }
    }
}
