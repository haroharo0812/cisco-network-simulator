using CiscoSim.Engine;

namespace CiscoSim.App;

/// <summary>直前のパケット(ping / tracert / Test-NetConnection など)が、どの機器でどう処理されたかを一覧にする。</summary>
sealed class PacketPanel : UserControl
{
    readonly Label _head = new() { Dock = DockStyle.Top, Height = 54, Font = Theme.Ui(10.5f, FontStyle.Bold), Padding = new Padding(8, 6, 8, 0) };
    readonly ListView _list = new() { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, Font = Theme.Ui(9.5f), HeaderStyle = ColumnHeaderStyle.Nonclickable };
    WalkResult _fwd, _back;
    Device _from;
    Ip _dst;

    public PacketPanel()
    {
        BackColor = Color.White;
        _list.Columns.Add("", 34);
        _list.Columns.Add("機器", 120);
        _list.Columns.Add("入力", 120);
        _list.Columns.Add("出力", 120);
        _list.Columns.Add("途中のスイッチ(L2)", 300);
        _list.Columns.Add("この機器での処理", 900);
        Controls.Add(_list);
        Controls.Add(_head);
        _head.Text = "PC やルーターで ping / tracert を実行すると、パケットが通った経路と、各機器での判断(経路・ACL・NAT など)がここに表示されます。";
        _head.ForeColor = Theme.Muted;
    }

    public void Attach(LabContext lab)
    {
        lab.Net.PacketTraced += (f, b, from, dst) => { _fwd = f; _back = b; _from = from; _dst = dst; _stale = true; if (IsHandleCreated && Visible) BeginInvoke(Render); };
    }

    bool _stale;

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible && _stale) Render();
    }

    static string DevName(Device d) => d == null ? "" : d.IsHost ? d.Name : d.Hostname;

    void Render()
    {
        if (_fwd == null) return;
        _stale = false;
        _list.BeginUpdate();
        _list.Items.Clear();
        void Add(WalkResult w, string dir)
        {
            var g = new ListViewItem(dir) { ForeColor = Theme.Muted };
            g.SubItems.Add(dir == "行き" ? $"{DevName(_from)} → {_dst}" : $"{_dst} → {DevName(_from)}");
            _list.Items.Add(g);
            int n = 1;
            foreach (var h in w.Hops)
            {
                var it = new ListViewItem(n++.ToString());
                it.SubItems.Add(DevName(h.Dev));
                it.SubItems.Add(h.In?.Short ?? "");
                it.SubItems.Add(h.Out?.Short ?? "");
                it.SubItems.Add(string.Join(" → ", h.L2.Select(x => $"{DevName(x.Sw)}({x.In?.Short}→{x.Out?.Short} VLAN{x.Vlan})")));
                it.SubItems.Add(h.Note ?? "");
                _list.Items.Add(it);
            }
            if (!w.Delivered)
            {
                var it = new ListViewItem("✕") { ForeColor = Theme.Bad };
                it.SubItems.Add(DevName(w.FailAt));
                it.SubItems.Add(""); it.SubItems.Add(""); it.SubItems.Add("");
                it.SubItems.Add(w.Fail ?? "届かなかった");
                _list.Items.Add(it);
            }
        }
        Add(_fwd, "行き");
        if (_back != null) Add(_back, "帰り");
        _list.EndUpdate();
        bool ok = _fwd.Delivered && (_back == null || _back.Delivered);
        _head.ForeColor = ok ? Theme.Good : Theme.Bad;
        _head.Text = ok
            ? $"✔ {DevName(_from)} → {_dst}: 相手に届き、応答も戻ってきました(ホップ数 {_fwd.Hops.Count}、往復 約 {(_fwd.Latency + (_back?.Latency ?? 0)):0.#} ms)"
            : $"✕ {DevName(_from)} → {_dst}: {(!_fwd.Delivered ? $"行きのパケットが {DevName(_fwd.FailAt)} で止まりました。{_fwd.Fail}" : $"相手には届きましたが、応答が {DevName(_back?.FailAt)} で止まりました。{_back?.Fail}")}";
    }
}
