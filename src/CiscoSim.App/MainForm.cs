using CiscoSim.Engine;

namespace CiscoSim.App;

/// <summary>メイン画面。左に学習コース、右に構成図とコンソール、ログ、パケットの旅など。</summary>
sealed class MainForm : Form
{
    readonly LabContext _lab = new();
    readonly ProgressStore _store;

    readonly LessonPanel _lesson = new() { Dock = DockStyle.Fill };
    readonly TabControl _tabs = new() { Dock = DockStyle.Fill, Font = Theme.Ui(10f) };
    readonly TopologyPanel _topo = new() { Dock = DockStyle.Fill };
    readonly ConsolesPanel _consoles = new() { Dock = DockStyle.Fill };
    readonly ListView _events = new() { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, Font = Theme.Ui(9.5f), HeaderStyle = ColumnHeaderStyle.Nonclickable };
    readonly TextBox _eventDetail = new() { Dock = DockStyle.Bottom, Height = 46, Multiline = true, ReadOnly = true, Font = Theme.Mono(9.5f), BackColor = Color.White };
    readonly PacketPanel _packet = new() { Dock = DockStyle.Fill };
    readonly ListView _devices = new() { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, Font = Theme.Ui(9.5f), HeaderStyle = ColumnHeaderStyle.Nonclickable };
    readonly RichTextBox _reference = new() { Dock = DockStyle.Fill, ReadOnly = true, Font = Theme.Mono(10f), BorderStyle = BorderStyle.None, BackColor = Color.White, WordWrap = false };
    readonly StatusStrip _status = new() { Font = Theme.Ui(9.5f) };
    readonly ToolStripStatusLabel _stHealth = new() { Font = Theme.Ui(9.5f, FontStyle.Bold) };
    readonly ToolStripStatusLabel _stConsole = new();
    readonly ToolStripStatusLabel _stDirty = new();
    readonly ToolStripMenuItem _faultCables = new("ケーブルを抜く・挿す");
    readonly ToolStripMenuItem _faultPower = new("電源を切る・入れる");
    readonly ToolStripMenuItem _faultRogue = new("持ち込みスイッチをつなぐ");
    readonly ToolStripMenuItem _faultRenew = new("PC で DHCP を取り直す");
    readonly System.Windows.Forms.Timer _refresh = new() { Interval = 500 };
    readonly System.Windows.Forms.Timer _tick = new() { Interval = 5000 };
    SplitContainer _netSplit;
    bool _dirty = true;

    public MainForm(string progressPath = null)
    {
        _store = new ProgressStore(progressPath);
        Text = "Cisco ネットワーク学習シミュレーター(IOS XE / NX-OS / ASA)";
        Width = 1680; Height = 1000;
        StartPosition = FormStartPosition.CenterScreen;
        Font = Theme.Ui(9.5f);
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? Theme.AppIcon(); } catch { Icon = Theme.AppIcon(); }
        BuildMenu();
        BuildLayout();
        WireLab();
        _lesson.RunChunk = RunChunk;
        _lesson.OpenDevice = name => { var d = _lab[name]; if (d != null) { ShowPanel("NET"); _consoles.Open(d); _topo.Selected = d; _topo.Invalidate(); } };
        _lesson.ShowPanel = ShowPanel;
        _lesson.Attach(_lab, _store);
        _refresh.Tick += (_, _) => { if (_dirty) { _dirty = false; RefreshViews(); } };
        _refresh.Start();
        _tick.Tick += (_, _) => { try { _lab.Net.Tick(); } catch { } };
        _tick.Start();
    }

    // ===================== 画面の組立て =====================
    void BuildMenu()
    {
        var menu = new MenuStrip { Font = Theme.Ui(9.5f) };
        var file = new ToolStripMenuItem("ファイル(&F)");
        file.DropDownItems.Add("学習の進み具合をリセット", null, (_, _) =>
        {
            if (MessageBox.Show(this, "合格した手順の記録をすべて消します。よろしいですか?", "確認", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) == DialogResult.OK)
                _lesson.ProgressReset();
        });
        file.DropDownItems.Add(new ToolStripSeparator());
        file.DropDownItems.Add("終了(&X)", null, (_, _) => Close());

        var env = new ToolStripMenuItem("環境(&E)");
        env.DropDownItems.Add("ネットワークを初期状態に戻す", null, (_, _) =>
        {
            if (MessageBox.Show(this, "すべての機器の設定と状態を、最初の状態(保存済みの設定で起動した直後)に戻します。\n(学習の進み具合は残ります)", "初期状態に戻す", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            ResetLab();
        });
        env.DropDownItems.Add("構成図にポート名を表示する", null, (s, _) => { _topo.ShowPortNames = !_topo.ShowPortNames; ((ToolStripMenuItem)s).Checked = _topo.ShowPortNames; _topo.Invalidate(); });
        ((ToolStripMenuItem)env.DropDownItems[1]).Checked = true;

        var fault = new ToolStripMenuItem("障害を起こす(&D)");
        fault.DropDownItems.AddRange(new ToolStripItem[] { _faultCables, _faultPower, _faultRogue, new ToolStripMenuItem("持ち込みスイッチを外す", null, (_, _) => RunChunk("!UNROGUE")), new ToolStripSeparator(), _faultRenew });
        fault.DropDownOpening += (_, _) => BuildFaultMenus();

        var view = new ToolStripMenuItem("表示(&V)");
        foreach (var (name, key) in new[] { ("ネットワーク(構成図とコンソール)", "NET"), ("いま起きたこと", "EVENTS"), ("パケットの旅", "PACKET"), ("機器一覧", "DEVICES"), ("リファレンス", "REF") })
            view.DropDownItems.Add(name, null, (_, _) => ShowPanel(key));

        var help = new ToolStripMenuItem("ヘルプ(&H)");
        help.DropDownItems.Add("使い方とリファレンス", null, (_, _) => ShowPanel("REF"));
        help.DropDownItems.Add("このアプリについて", null, (_, _) => MessageBox.Show(this,
            "Cisco ネットワーク学習シミュレーター\n\n架空の企業ネットワーク(Cisco 機器 17 台＋PC・サーバー)を、実機と同じ CLI で操作して学ぶアプリです。\n" +
            "IOS XE 17.15(Catalyst 9000・Catalyst 8000・ASR 1000)、NX-OS 10.4(Nexus 9300)、ASA 9.22(Secure Firewall 3110)、Windows を模擬します。\n\n" +
            "出力の書式は Cisco の公式ドキュメントとテクニカル ノートの実機出力に合わせています。確認できなかった細部は近い版の実例から推測しています(リファレンスの末尾を参照)。",
            "このアプリについて", MessageBoxButtons.OK, MessageBoxIcon.Information));

        menu.Items.AddRange(new ToolStripItem[] { file, env, fault, view, help });
        MainMenuStrip = menu;
        Controls.Add(menu);
    }

    void BuildFaultMenus()
    {
        var net = _lab.Net;
        _faultCables.DropDownItems.Clear();
        foreach (var grp in net.Links.Where(l => !l.A.Dev.Hidden && !l.B.Dev.Hidden).GroupBy(l => l.A.Dev.Site))
        {
            var sub = new ToolStripMenuItem(grp.Key);
            foreach (var l in grp)
            {
                string N(Iface i) => $"{(i.Dev.IsHost ? i.Dev.Name : i.Dev.Hostname)} {i.Short}";
                var item = new ToolStripMenuItem($"{N(l.A)} ⇔ {N(l.B)}{(l.Cut ? "  ※抜けている" : "")}") { Checked = !l.Cut };
                var spec = $"{(l.Cut ? "RESTORE" : "CUT")} {l.A.Dev.Name} {l.A.Name}";
                item.Click += (_, _) => RunChunk("!" + spec);
                sub.DropDownItems.Add(item);
            }
            _faultCables.DropDownItems.Add(sub);
        }
        _faultPower.DropDownItems.Clear();
        foreach (var d in net.Devices.Where(d => !d.Hidden))
        {
            var item = new ToolStripMenuItem($"{d.Name}{(d.PoweredOn ? "" : "  ※電源断")}") { Checked = d.PoweredOn };
            var spec = $"POWER {d.Name} {(d.PoweredOn ? "off" : "on")}";
            item.Click += (_, _) => RunChunk("!" + spec);
            _faultPower.DropDownItems.Add(item);
        }
        _faultRogue.DropDownItems.Clear();
        foreach (var (sw, port) in new[] { ("HQ-ACC-01", "GigabitEthernet1/0/1"), ("HQ-ACC-01", "GigabitEthernet1/0/2"), ("HQ-ACC-02", "GigabitEthernet1/0/1"), ("HQ-ACC-02", "GigabitEthernet1/0/2"), ("BR1-SW", "GigabitEthernet1/0/1") })
        {
            var p = net[sw].Find(port);
            var who = p.PeerIface?.Dev.Name;
            _faultRogue.DropDownItems.Add($"{sw} {p.Short}(いまは {who ?? "何もつながっていない"})", null, (_, _) => RunChunk($"!ROGUE {sw} {port}"));
        }
        _faultRenew.DropDownItems.Clear();
        foreach (var d in net.Devices.Where(d => d.IsHost && d.Host.Dhcp))
            _faultRenew.DropDownItems.Add(d.Name, null, (_, _) => RunChunk($"!RENEW {d.Name}"));
    }

    void BuildLayout()
    {
        var split = new SplitContainer { Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel1 };
        split.Panel1.Controls.Add(_lesson);
        split.Panel2.Controls.Add(_tabs);

        _netSplit = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal };
        _netSplit.Panel1.Controls.Add(_topo);
        _netSplit.Panel2.Controls.Add(_consoles);
        AddTab("ネットワーク", _netSplit, "NET");

        var evPanel = new Panel { Dock = DockStyle.Fill };
        var evHead = new Label { Text = "いま起きたこと(新しい順)― ログ(syslog)と、それが何を意味するかの説明。行を選ぶと元のログが下に出ます", Dock = DockStyle.Top, Height = 24, Font = Theme.Ui(9.5f, FontStyle.Bold), ForeColor = Theme.AccentDark, Padding = new Padding(4, 4, 0, 0) };
        evPanel.Controls.Add(_events);
        evPanel.Controls.Add(_eventDetail);
        evPanel.Controls.Add(evHead);
        _events.Columns.Add("時刻", 80);
        _events.Columns.Add("機器", 110);
        _events.Columns.Add("種類", 70);
        _events.Columns.Add("内容", 1200);
        _events.SelectedIndexChanged += (_, _) => { if (_events.SelectedItems.Count > 0) _eventDetail.Text = _events.SelectedItems[0].Tag as string ?? ""; };
        AddTab("いま起きたこと", evPanel, "EVENTS");
        AddTab("パケットの旅", _packet, "PACKET");

        _devices.Columns.Add("機器", 120);
        _devices.Columns.Add("機種", 150);
        _devices.Columns.Add("OS", 110);
        _devices.Columns.Add("サイト", 100);
        _devices.Columns.Add("役割", 220);
        _devices.Columns.Add("管理アドレス", 120);
        _devices.Columns.Add("状態", 400);
        _devices.DoubleClick += (_, _) => { if (_devices.SelectedItems.Count > 0 && _devices.SelectedItems[0].Tag is Device d) { ShowPanel("NET"); _consoles.Open(d); } };
        AddTab("機器一覧", _devices, "DEVICES");

        _reference.Text = ReferenceText.Body.Replace("\r", "");
        AddTab("リファレンス", _reference, "REF");

        _status.Items.AddRange(new ToolStripItem[] { _stHealth, new ToolStripSeparator(), _stConsole, new ToolStripSeparator(), _stDirty });
        Controls.Add(split);
        Controls.Add(_status);
        split.BringToFront();
        Load += (_, _) =>
        {
            try { split.SplitterDistance = 470; } catch { }
            try { _netSplit.SplitterDistance = (int)(_netSplit.Height * 0.52); } catch { }
        };
        _tabs.SelectedIndexChanged += (_, _) => _dirty = true;
        _topo.DeviceActivated += d => { _consoles.Open(d); };
        _topo.FaultRequested += spec => RunChunk("!" + spec);
        _consoles.Executed += AfterCommand;
        _consoles.Activated += d => { _topo.Selected = d; _topo.Invalidate(); _dirty = true; };
    }

    void AddTab(string title, Control body, string key)
    {
        var page = new TabPage(title) { Tag = key };
        page.Controls.Add(body);
        _tabs.TabPages.Add(page);
    }

    // ===================== 実行とイベント =====================
    void WireLab()
    {
        var net = _lab.Net;
        net.Activity += e => { if (IsHandleCreated) BeginInvoke(() => OnActivity(e)); else OnActivity(e); };
        net.ConsoleOut += (d, text) => { if (IsHandleCreated) BeginInvoke(() => RouteLog(d, text)); };
        net.Changed += () => _dirty = true;
        _topo.Attach(_lab);
        _consoles.Attach(_lab);
        _packet.Attach(_lab);
    }

    /// <summary>機器のログ(非同期のメッセージ)を、その機器のコンソール(と terminal monitor の SSH 元)に出す。</summary>
    void RouteLog(Device d, string text)
    {
        foreach (var t in _consoles.All)
            if (_lab.HasConsole(t.Device) && _lab.Console(t.Device).WantsLogFrom(d)) t.AppendAsync(text);
    }

    void OnActivity(NetEvent e)
    {
        var item = new ListViewItem(e.Time.ToString("HH:mm:ss"));
        item.SubItems.Add(e.Device ?? "");
        item.SubItems.Add(e.Kind ?? "");
        item.SubItems.Add(e.Message ?? "");
        item.Tag = e.Syslog;
        item.ForeColor = e.Kind switch
        {
            "ERROR" or "FAULT" => Theme.Bad,
            "SEC" => Color.FromArgb(160, 60, 160),
            "LINK" => Color.FromArgb(30, 90, 170),
            "OSPF" or "BGP" or "HSRP" or "STP" => Color.FromArgb(0, 120, 90),
            "DHCP" or "NAT" => Color.FromArgb(160, 100, 0),
            "CONFIG" => Color.FromArgb(90, 90, 90),
            _ => Color.Black
        };
        _events.BeginUpdate();
        _events.Items.Insert(0, item);
        while (_events.Items.Count > 600) _events.Items.RemoveAt(_events.Items.Count - 1);
        _events.EndUpdate();
        _dirty = true;
    }

    void AfterCommand()
    {
        _dirty = true;
        RefreshViews();
        _lesson.AutoCheck();
    }

    /// <summary>模範解答の 1 行を実行する(「機器名: コマンド」→ その機器のコンソールで、「!…」→ 障害の注入)。</summary>
    void RunChunk(string line)
    {
        line = line.TrimEnd();
        if (line.TrimStart().StartsWith("!"))
        {
            var o = _lab.Fault(line.TrimStart()[1..].Trim());
            var cur = _consoles.Current;
            if (cur != null && o.Length > 0) cur.AppendNote(o.TrimEnd());
            if (o.Length > 0) OnActivity(new NetEvent { Time = _lab.Net.Now, Kind = "FAULT", Message = o.Trim() });
            AfterCommand();
            _topo.Invalidate();
            return;
        }
        var (dev, cmd) = LabContext.Split(line);
        var d = dev != null ? _lab[dev] : _consoles.Current?.Device;
        if (d == null) return;
        if (_tabs.SelectedTab?.Tag as string != "NET") ShowPanel("NET");
        var term = _consoles.Open(d);
        term.Submit(cmd);
    }

    void ShowPanel(string key)
    {
        foreach (TabPage p in _tabs.TabPages)
            if (p.Tag as string == key) { _tabs.SelectedTab = p; break; }
        if (key == "NET") _consoles.Current?.FocusInput();
    }

    void ResetLab()
    {
        _lab.Reset();
        WireLab();
        _lesson.Rebind(_lab);
        _events.Items.Clear();
        _eventDetail.Clear();
        _dirty = true;
        RefreshViews();
    }

    void RefreshViews()
    {
        var net = _lab.Net;
        var off = net.Devices.Where(d => !d.PoweredOn && !d.Hidden).ToList();
        var cut = net.Links.Count(l => l.Cut);
        var errd = net.Devices.SelectMany(d => d.Live).Count(i => i.ErrDisabled != null);
        var storms = net.Devices.Count(d => d.Op.StormVlans.Count > 0);
        var problems = new List<string>();
        if (off.Count > 0) problems.Add($"電源断 {off.Count} 台");
        if (cut > 0) problems.Add($"ケーブル断 {cut} 本");
        if (errd > 0) problems.Add($"err-disabled {errd} ポート");
        if (storms > 0) problems.Add("L2 ループ発生中");
        _stHealth.Text = problems.Count == 0 ? "● ネットワークは正常(障害の注入なし)" : "● " + string.Join("、", problems);
        _stHealth.ForeColor = problems.Count == 0 ? Theme.Good : Theme.Bad;
        var cur = _consoles.Current;
        _stConsole.Text = cur == null ? "コンソール: なし" : $"コンソール: {cur.Device.Name}" + (_lab.HasConsole(cur.Device) && _lab.Console(cur.Device).Active.Dev != cur.Device ? $"(SSH で {_lab.Console(cur.Device).Active.Dev.Hostname} を操作中)" : "");
        var dirty = net.Devices.Where(d => d.ConfigDirty && !d.IsHost).Select(d => d.Hostname).ToList();
        _stDirty.Text = dirty.Count == 0 ? "未保存の設定変更: なし" : "未保存の設定変更: " + string.Join(", ", dirty);
        _consoles.RefreshTitles();
        _topo.Invalidate();
        if (_tabs.SelectedTab?.Tag as string == "DEVICES") RefreshDevices();
    }

    void RefreshDevices()
    {
        _devices.BeginUpdate();
        _devices.Items.Clear();
        foreach (var d in _lab.Net.Devices.Where(d => !d.Hidden || d.Ifaces.Any(i => i.Link != null)))
        {
            var item = new ListViewItem(d.IsHost ? d.Name : d.Hostname) { Tag = d };
            item.SubItems.Add(d.IsHost ? d.P.Family : d.P.Pid);
            item.SubItems.Add(d.Os switch { Os.IosXe => "IOS XE " + d.P.SwVersion, Os.NxOs => "NX-OS " + d.P.SwVersion, Os.Asa => "ASA " + d.P.SwVersion, _ => "Windows" });
            item.SubItems.Add(d.Site);
            item.SubItems.Add(d.Role);
            var mgmt = d.IsHost ? Network.HostAddr(d).Ip : d.Live.Where(i => i.Kind == IfKind.Loopback && i.PrimaryIp != null).Select(i => i.PrimaryIp).FirstOrDefault() ?? d.Live.Where(i => i.PrimaryIp != null && i.Op.Up).Select(i => i.PrimaryIp).FirstOrDefault();
            item.SubItems.Add(mgmt?.ToString() ?? "");
            var st = new List<string>();
            if (!d.PoweredOn) st.Add("電源断");
            if (d.ConfigDirty && !d.IsHost) st.Add("未保存の変更あり");
            var ed = d.Live.Where(i => i.ErrDisabled != null).Select(i => $"{i.Short}(err-disabled: {i.ErrDisabled})").ToList();
            st.AddRange(ed);
            if (d.CarrierOwned) st.Add("通信事業者・ISP の機器");
            item.SubItems.Add(st.Count == 0 ? "正常" : string.Join("、", st));
            if (!d.PoweredOn || ed.Count > 0) item.ForeColor = Theme.Bad;
            _devices.Items.Add(item);
        }
        _devices.EndUpdate();
    }

    // ===================== 画面確認ツアー用(--tour) =====================
    public void TourRun(string line) => RunChunk(line);
    public void TourShow(string key) => ShowPanel(key);
    public void TourOpen(string device) { ShowPanel("NET"); _consoles.Open(_lab[device]); }
    public void TourHelp(string device, string before) { ShowPanel("NET"); _consoles.Open(_lab[device]).ShowHelp(before); }
    public void TourSelectLesson(string id) => _lesson.TourSelect(id);
    public void TourRunLessonAnswers(int from, int count) => _lesson.TourRunAnswers(from, count);
    public void TourShowNote() => _lesson.TourShowNote();
    public void TourSplit(double ratio) { try { _netSplit.SplitterDistance = (int)(_netSplit.Height * ratio); } catch { } }
    public void TourReset() => ResetLab();
}
