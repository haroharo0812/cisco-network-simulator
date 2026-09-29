using CiscoSim.Engine;

namespace CiscoSim.App;

/// <summary>学習コースの一覧と、選んだレッスンの解説・手順・採点。</summary>
sealed class LessonPanel : UserControl
{
    readonly TreeView _tree = new() { Dock = DockStyle.Fill, Font = Theme.Ui(10f), HideSelection = false, FullRowSelect = true, ShowLines = false, ItemHeight = 24 };
    readonly Label _title = new() { Dock = DockStyle.Top, Height = 34, Font = Theme.Ui(13f, FontStyle.Bold), ForeColor = Theme.AccentDark, Padding = new Padding(6, 6, 0, 0) };
    readonly TabControl _docTabs = new() { Dock = DockStyle.Fill };
    readonly RichTextBox _intro = Rtb();
    readonly RichTextBox _note = Rtb();
    readonly ListBox _steps = new() { Dock = DockStyle.Fill, Font = Theme.Ui(9.5f), IntegralHeight = false, DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 22 };
    readonly Label _stepHead = new() { Dock = DockStyle.Top, Height = 24, Font = Theme.Ui(10.5f, FontStyle.Bold), ForeColor = Color.Black, Padding = new Padding(4, 4, 0, 0) };
    readonly Label _instruction = new() { Dock = DockStyle.Top, Font = Theme.Ui(10.5f), ForeColor = Color.Black, Padding = new Padding(6, 2, 6, 4), AutoSize = false, Height = 66 };
    readonly TextBox _answer = new() { Dock = DockStyle.Top, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, Height = 110, Font = Theme.Mono(9.5f), BackColor = Color.FromArgb(250, 250, 240), Visible = false };
    readonly RichTextBox _result = Rtb();
    readonly Button _btnHint = Btn("ヒント");
    readonly Button _btnShow = Btn("模範解答を見る");
    readonly Button _btnRun = Btn("模範解答を実行");
    readonly Button _btnCheck = Btn("採点する");
    readonly Button _btnNext = Btn("次の手順へ ▶");
    readonly Button _btnPrepare = Btn("準備を実行");
    readonly LinkLabel _panelLink = new() { Dock = DockStyle.Bottom, Height = 22, Font = Theme.Ui(9.5f), Visible = false };
    readonly ProgressBar _progress = new() { Dock = DockStyle.Bottom, Height = 8 };

    LabContext _lab;
    ProgressStore _store;
    Lesson _lesson;
    int _cur;

    /// <summary>模範解答の 1 行(「機器名: コマンド」または「!障害」)を画面で実行してもらう。</summary>
    public Action<string> RunChunk;
    /// <summary>機器のコンソールを開いてもらう。</summary>
    public Action<string> OpenDevice;
    /// <summary>右側のタブを切り替えてもらう(TOPO / EVENTS / PACKET)。</summary>
    public Action<string> ShowPanel;

    static RichTextBox Rtb() => new() { Dock = DockStyle.Fill, ReadOnly = true, BorderStyle = BorderStyle.None, BackColor = Color.White, Font = Theme.Ui(10f), DetectUrls = false };
    static Button Btn(string t) => new() { Text = t, AutoSize = true, Font = Theme.Ui(9.5f), Margin = new Padding(2), Padding = new Padding(4, 1, 4, 1) };

    public LessonPanel()
    {
        BackColor = Theme.PanelBack;
        var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal };
        var treeHead = new Label { Text = "学習コース", Dock = DockStyle.Top, Height = 26, Font = Theme.Ui(11f, FontStyle.Bold), BackColor = Theme.AccentDark, ForeColor = Color.White, Padding = new Padding(6, 4, 0, 0) };
        split.Panel1.Controls.Add(_tree);
        split.Panel1.Controls.Add(_progress);
        split.Panel1.Controls.Add(treeHead);

        _docTabs.TabPages.Add(new TabPage("解説") { Controls = { _intro } });
        _docTabs.TabPages.Add(new TabPage("補足・実機との違い") { Controls = { _note } });

        var stepsBox = new Panel { Dock = DockStyle.Fill };
        stepsBox.Controls.Add(_steps);
        stepsBox.Controls.Add(new Label { Text = "手順", Dock = DockStyle.Top, Height = 20, Font = Theme.Ui(9.5f, FontStyle.Bold), ForeColor = Theme.Muted });

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 64, WrapContents = true };
        buttons.Controls.AddRange(new Control[] { _btnCheck, _btnNext, _btnHint, _btnShow, _btnRun, _btnPrepare });

        var resultBox = new Panel { Dock = DockStyle.Fill, Padding = new Padding(4) };
        resultBox.Controls.Add(_result);
        resultBox.Controls.Add(_panelLink);

        var stepPanel = new Panel { Dock = DockStyle.Fill, BackColor = Color.White };
        stepPanel.Controls.Add(resultBox);
        stepPanel.Controls.Add(_answer);
        stepPanel.Controls.Add(buttons);
        stepPanel.Controls.Add(_instruction);
        stepPanel.Controls.Add(_stepHead);

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3, ColumnCount = 1 };
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 38));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 18));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 44));
        layout.Controls.Add(_docTabs, 0, 0);
        layout.Controls.Add(stepsBox, 0, 1);
        layout.Controls.Add(stepPanel, 0, 2);
        split.Panel2.Controls.Add(layout);
        split.Panel2.Controls.Add(_title);
        Controls.Add(split);
        split.HandleCreated += (_, _) => BeginInvoke(() => { try { split.SplitterDistance = 250; } catch { } });

        _tree.AfterSelect += (_, e) => { if (e.Node.Tag is Lesson l) OpenLesson(l); };
        _steps.DrawItem += DrawStep;
        _steps.SelectedIndexChanged += (_, _) => { if (_steps.SelectedIndex >= 0 && _steps.SelectedIndex != _cur) ShowStep(_steps.SelectedIndex); };
        _btnHint.Click += (_, _) => ShowResult(CurStep?.Hint ?? "この手順にヒントはありません。解説タブをもう一度読むか、「模範解答を見る」を押してください。", Theme.Muted);
        _btnShow.Click += (_, _) => { _answer.Visible = !_answer.Visible; _btnShow.Text = _answer.Visible ? "模範解答を隠す" : "模範解答を見る"; };
        _btnRun.Click += (_, _) => RunAnswer();
        _btnCheck.Click += (_, _) => Check(manual: true);
        _btnNext.Click += (_, _) => { if (_lesson != null && _cur + 1 < _lesson.Steps.Count) ShowStep(_cur + 1); else NextLesson(); };
        _btnPrepare.Click += (_, _) => Prepare();
        _panelLink.LinkClicked += (_, _) => { if (_panelLink.Tag is string p) ShowPanel?.Invoke(p); };
    }

    LessonStep CurStep => _lesson != null && _cur < _lesson.Steps.Count ? _lesson.Steps[_cur] : null;

    public void Attach(LabContext lab, ProgressStore store)
    {
        _lab = lab;
        _store = store;
        BuildTree();
        var last = Curriculum.AllLessons.FirstOrDefault(l => l.Id == store.LastLesson) ?? Curriculum.AllLessons.First();
        SelectLesson(last);
    }

    public void Rebind(LabContext lab) => _lab = lab;

    void BuildTree()
    {
        _tree.BeginUpdate();
        _tree.Nodes.Clear();
        foreach (var c in Curriculum.All)
        {
            var cn = _tree.Nodes.Add(c.Title);
            cn.NodeFont = Theme.Ui(10f, FontStyle.Bold);
            cn.ToolTipText = c.Summary;
            foreach (var l in c.Lessons) cn.Nodes.Add(LessonLabel(l)).Tag = l;
            cn.Expand();
        }
        _tree.EndUpdate();
        UpdateOverall();
    }

    string LessonLabel(Lesson l)
    {
        int done = _store.CountDone(l.Id);
        var mark = done >= l.Steps.Count ? "✔" : done > 0 ? "◐" : "・";
        return $"{mark} {int.Parse(l.Id[1..])}. {l.Title}  ({done}/{l.Steps.Count})";
    }

    void UpdateOverall()
    {
        int total = Curriculum.AllLessons.Sum(l => l.Steps.Count);
        int done = Curriculum.AllLessons.Sum(l => Math.Min(l.Steps.Count, _store.CountDone(l.Id)));
        _progress.Maximum = total;
        _progress.Value = Math.Min(total, done);
    }

    void RefreshTreeLabels()
    {
        foreach (TreeNode cn in _tree.Nodes)
            foreach (TreeNode ln in cn.Nodes)
                if (ln.Tag is Lesson l) ln.Text = LessonLabel(l);
        UpdateOverall();
    }

    void SelectLesson(Lesson l)
    {
        foreach (TreeNode cn in _tree.Nodes)
            foreach (TreeNode ln in cn.Nodes)
                if (ln.Tag == l) { _tree.SelectedNode = ln; return; }
    }

    void OpenLesson(Lesson l)
    {
        _lesson = l;
        _store.LastLesson = l.Id;
        _store.Save();
        _title.Text = l.Title;
        SetRich(_intro, l.Intro);
        SetRich(_note, l.Note);
        _btnPrepare.Visible = l.Prepare != null;
        _steps.Items.Clear();
        for (int i = 0; i < l.Steps.Count; i++) _steps.Items.Add(i);
        int first = Enumerable.Range(0, l.Steps.Count).FirstOrDefault(i => !_store.IsDone(l.Id, i), l.Steps.Count - 1);
        ShowStep(first);
    }

    static void SetRich(RichTextBox rtb, string text)
    {
        rtb.Clear();
        rtb.SelectionFont = Theme.Ui(10f);
        rtb.AppendText((text ?? "").Replace("\r", "").Trim() + "\n");
        rtb.SelectionStart = 0;
        rtb.ScrollToCaret();
    }

    void ShowStep(int i)
    {
        if (_lesson == null) return;
        _cur = Math.Clamp(i, 0, _lesson.Steps.Count - 1);
        var s = _lesson.Steps[_cur];
        _stepHead.Text = $"手順 {_cur + 1} / {_lesson.Steps.Count}{(_store.IsDone(_lesson.Id, _cur) ? "  ✔ 合格済み" : "")}";
        _instruction.Text = s.Instruction;
        _answer.Text = s.Answer.Replace("\n", "\r\n");
        _answer.Visible = false;
        _btnShow.Text = "模範解答を見る";
        _result.Clear();
        _panelLink.Visible = false;
        if (_store.IsDone(_lesson.Id, _cur)) ShowExplanation(s);
        else ShowResult($"「{s.Device}」のコンソールで操作すると、自動で採点します。うまくいかないときは「ヒント」や「模範解答を見る」を使ってください。", Theme.Muted);
        _steps.SelectedIndex = _cur;
        _steps.Invalidate();
        if (s.Device != null && !s.Answer.TrimStart().StartsWith("!")) OpenDevice?.Invoke(s.Device);
    }

    void DrawStep(object sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || _lesson == null) return;
        e.DrawBackground();
        bool done = _store.IsDone(_lesson.Id, e.Index);
        var s = _lesson.Steps[e.Index];
        var mark = done ? "✔" : e.Index == _cur ? "▶" : "・";
        var color = (e.State & DrawItemState.Selected) != 0 ? SystemColors.HighlightText : done ? Theme.Good : Color.Black;
        TextRenderer.DrawText(e.Graphics, $"{mark} {e.Index + 1}. {s.Instruction}", _steps.Font, e.Bounds, color, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
    }

    void ShowResult(string text, Color color)
    {
        _result.Clear();
        _result.SelectionColor = color;
        _result.SelectionFont = Theme.Ui(10f);
        _result.AppendText(text);
    }

    void ShowExplanation(LessonStep s)
    {
        _result.Clear();
        _result.SelectionFont = Theme.Ui(10.5f, FontStyle.Bold);
        _result.SelectionColor = Theme.Good;
        _result.AppendText("✔ 正解です!\n");
        _result.SelectionFont = Theme.Ui(10f);
        _result.SelectionColor = Color.Black;
        _result.AppendText(s.Explanation + "\n");
        if (s.Panel is "EVENTS" or "PACKET" or "TOPO")
        {
            _panelLink.Text = s.Panel switch
            {
                "EVENTS" => "👉 「いま起きたこと」タブで、ログと出来事を見る",
                "PACKET" => "👉 「パケットの旅」タブで、パケットがどこを通ったかを見る",
                _ => "👉 「ネットワーク」タブの構成図で状態を見る"
            };
            _panelLink.Tag = s.Panel;
            _panelLink.Visible = true;
        }
    }

    /// <summary>コマンドが実行されるたびに呼ばれ、現在の手順が達成されたかを判定する。</summary>
    public void AutoCheck()
    {
        if (_lesson == null || _lab == null) return;
        if (_store.IsDone(_lesson.Id, _cur) && _cur + 1 < _lesson.Steps.Count && !_store.IsDone(_lesson.Id, _cur + 1))
        {
            CheckResult r;
            try { r = _lesson.Steps[_cur + 1].Check(_lab); } catch { r = CheckResult.Fail(""); }
            if (r.Ok) { ShowStep(_cur + 1); Check(manual: false); }
            return;
        }
        Check(manual: false);
    }

    void Check(bool manual)
    {
        var s = CurStep;
        if (s == null || _lab == null) return;
        CheckResult r;
        try { r = s.Check(_lab); }
        catch (Exception ex) { r = CheckResult.Fail("採点中にエラー: " + ex.Message); }
        if (r.Ok)
        {
            bool first = !_store.IsDone(_lesson.Id, _cur);
            _store.Mark(_lesson.Id, _cur);
            _stepHead.Text = $"手順 {_cur + 1} / {_lesson.Steps.Count}  ✔ 合格済み";
            if (first || manual) ShowExplanation(s);
            _steps.Invalidate();
            RefreshTreeLabels();
        }
        else if (manual) ShowResult("まだ達成できていません: " + r.Message, Theme.Bad);
    }

    void RunAnswer()
    {
        var s = CurStep;
        if (s == null) return;
        foreach (var line in s.Answer.Replace("\r", "").Split('\n')) if (line.Trim().Length > 0) RunChunk?.Invoke(line);
        Check(manual: true);
    }

    void Prepare()
    {
        if (_lesson?.Prepare == null) return;
        foreach (var line in _lesson.Prepare.Replace("\r", "").Split('\n')) if (line.Trim().Length > 0) RunChunk?.Invoke(line);
        ShowResult("準備を実行しました(前のレッスンを飛ばして始めるときに使います)。", Theme.Muted);
    }

    void NextLesson()
    {
        var all = Curriculum.AllLessons.ToList();
        int i = all.IndexOf(_lesson);
        if (i >= 0 && i + 1 < all.Count) SelectLesson(all[i + 1]);
    }

    public void ProgressReset()
    {
        _store.Reset();
        RefreshTreeLabels();
        if (_lesson != null) OpenLesson(_lesson);
    }

    // ===================== 画面確認ツアー用 =====================
    public void TourSelect(string id) => SelectLesson(Curriculum.AllLessons.First(l => l.Id == id));
    public void TourShowNote() => _docTabs.SelectedIndex = 1;
    public void TourRunAnswers(int from, int count)
    {
        for (int i = from; i < from + count && _lesson != null && i < _lesson.Steps.Count; i++) { ShowStep(i); RunAnswer(); }
    }
}
