using CiscoSim.Engine;

namespace CiscoSim.App;

/// <summary>開いた機器のコンソールをタブで並べる。</summary>
sealed class ConsolesPanel : UserControl
{
    readonly TabControl _tabs = new() { Dock = DockStyle.Fill, Font = Theme.Ui(9.5f), Padding = new Point(10, 4) };
    readonly Label _empty = new()
    {
        Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, Font = Theme.Ui(11f), ForeColor = Theme.Muted,
        Text = "上の構成図で機器をクリックすると、その機器のコンソールがここに開きます。\n(コンソール・ケーブルでつないだ状態で、netadmin で自動ログインします)"
    };
    readonly ContextMenuStrip _menu = new();
    LabContext _lab;

    public event Action Executed;
    public event Action<Device> Activated;

    public ConsolesPanel()
    {
        Controls.Add(_tabs);
        Controls.Add(_empty);
        _tabs.Visible = false;
        _menu.Items.Add("このコンソールを閉じる", null, (_, _) => CloseCurrent());
        _menu.Items.Add("出力を消去", null, (_, _) => Current?.ClearOutput());
        _tabs.MouseUp += (_, e) =>
        {
            for (int i = 0; i < _tabs.TabCount; i++)
                if (_tabs.GetTabRect(i).Contains(e.Location))
                {
                    _tabs.SelectedIndex = i;
                    if (e.Button == MouseButtons.Right) _menu.Show(_tabs, e.Location);
                    if (e.Button == MouseButtons.Middle) CloseCurrent();
                }
        };
        _tabs.SelectedIndexChanged += (_, _) => { if (Current != null) { Current.SyncPrompt(); Current.FocusInput(); Activated?.Invoke(Current.Device); } };
    }

    public void Attach(LabContext lab)
    {
        _lab = lab;
        _tabs.TabPages.Clear();
        UpdateEmpty();
    }

    public TerminalControl Current => _tabs.SelectedTab?.Controls.Count > 0 ? _tabs.SelectedTab.Controls[0] as TerminalControl : null;
    public IEnumerable<TerminalControl> All => _tabs.TabPages.Cast<TabPage>().Select(p => p.Controls[0] as TerminalControl);

    /// <summary>機器のコンソールを開いて前面に出す(開いていなければ作る)。</summary>
    public TerminalControl Open(Device d)
    {
        foreach (TabPage p in _tabs.TabPages)
            if (p.Controls[0] is TerminalControl t && t.Device == d)
            {
                _tabs.SelectedTab = p;
                t.SyncPrompt();
                t.FocusInput();
                return t;
            }
        var term = new TerminalControl(_lab, d) { Dock = DockStyle.Fill };
        term.Executed += () => Executed?.Invoke();
        var page = new TabPage(d.IsHost ? d.Name : d.Hostname) { Tag = d };
        page.Controls.Add(term);
        _tabs.TabPages.Add(page);
        _tabs.SelectedTab = page;
        UpdateEmpty();
        term.FocusInput();
        return term;
    }

    void CloseCurrent()
    {
        if (_tabs.SelectedTab == null) return;
        var p = _tabs.SelectedTab;
        _tabs.TabPages.Remove(p);
        p.Dispose();
        UpdateEmpty();
    }

    void UpdateEmpty()
    {
        _tabs.Visible = _tabs.TabCount > 0;
        _empty.Visible = _tabs.TabCount == 0;
    }

    /// <summary>タブの見出しを機器のホスト名に合わせる(hostname を変えたとき)。</summary>
    public void RefreshTitles()
    {
        foreach (TabPage p in _tabs.TabPages)
            if (p.Tag is Device d)
            {
                var t = d.IsHost ? d.Name : d.Hostname;
                if (p.Text != t) p.Text = t;
                (p.Controls[0] as TerminalControl)?.SyncPrompt();
            }
    }
}
