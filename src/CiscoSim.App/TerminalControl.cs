using System.Text.RegularExpressions;
using CiscoSim.Engine;

namespace CiscoSim.App;

/// <summary>
/// 機器のコンソール 1 本分の端末。上が出力、下が入力。
/// Enter で実行、? でヘルプ、Tab で補完、↑↓ で履歴、Ctrl+Z で設定モードを抜ける。長い出力は --More-- で止まる。
/// </summary>
sealed class TerminalControl : UserControl
{
    readonly RichTextBox _out = new();
    readonly TextBox _in = new();
    readonly Label _prompt = new();
    readonly Label _title = new();
    readonly Panel _inputPanel = new();
    readonly List<string> _history = new();
    int _histPos = -1;

    // --More-- で止めている残りの出力
    readonly Queue<string> _pending = new();
    int _moreStart = -1;
    bool Paging => _moreStart >= 0;

    public readonly Device Device;
    readonly LabContext _lab;
    ConsoleLine Line => _lab.Console(Device);

    /// <summary>コマンドを実行した後(採点・画面更新のきっかけ)。</summary>
    public event Action Executed;

    public TerminalControl(LabContext lab, Device device)
    {
        _lab = lab;
        Device = device;
        BackColor = Theme.TermBack;
        _title.Dock = DockStyle.Top;
        _title.Height = 26;
        _title.Font = Theme.Ui(9.5f, FontStyle.Bold);
        _title.ForeColor = Color.White;
        _title.BackColor = Theme.AccentDark;
        _title.TextAlign = ContentAlignment.MiddleLeft;
        _title.Padding = new Padding(8, 0, 0, 0);
        _title.Text = device.IsHost
            ? $"{device.Name}  ― {device.P.Family}  {device.Role}"
            : $"{device.Name}  ― {device.P.Pid}({OsName(device.Os)} {device.P.SwVersion})  {device.Role}";

        _out.Dock = DockStyle.Fill;
        _out.ReadOnly = true;
        _out.BackColor = Theme.TermBack;
        _out.ForeColor = Theme.TermText;
        _out.BorderStyle = BorderStyle.None;
        _out.Font = Theme.Mono(10.5f);
        _out.WordWrap = true;
        _out.DetectUrls = false;
        _out.ScrollBars = RichTextBoxScrollBars.Vertical;
        _out.HideSelection = false;
        _out.Click += (_, _) => { if (_out.SelectionLength == 0) _in.Focus(); };

        _inputPanel.Dock = DockStyle.Bottom;
        _inputPanel.Height = 32;
        _inputPanel.BackColor = Color.FromArgb(28, 33, 40);
        _inputPanel.Padding = new Padding(4, 5, 4, 3);

        _prompt.Dock = DockStyle.Left;
        _prompt.AutoSize = true;
        _prompt.Font = Theme.Mono(10.5f, FontStyle.Bold);
        _prompt.ForeColor = Theme.TermPrompt;
        _prompt.Padding = new Padding(0, 2, 2, 0);

        _in.Dock = DockStyle.Fill;
        _in.BackColor = Color.FromArgb(28, 33, 40);
        _in.ForeColor = Color.White;
        _in.BorderStyle = BorderStyle.None;
        _in.Font = Theme.Mono(10.5f);
        _in.KeyDown += OnKeyDown;
        _in.KeyPress += OnKeyPress;

        _inputPanel.Controls.Add(_in);
        _inputPanel.Controls.Add(_prompt);
        Controls.Add(_out);
        Controls.Add(_inputPanel);
        Controls.Add(_title);
        // 接続の案内とログインのやり取り(自動ログイン)を最初に表示する
        var intro = _lab.IntroText(device);
        if (!device.IsHost) AppendNote($"(コンソール・ケーブルで {device.Name} に接続しました。ユーザー netadmin / パスワード Cisco123! で自動ログインしています)");
        AppendOutput(intro);
        SyncPrompt();
    }

    static string OsName(Os os) => os switch { Os.IosXe => "IOS XE", Os.NxOs => "NX-OS", Os.Asa => "ASA", _ => "Windows" };

    public void FocusInput() => _in.Focus();

    /// <summary>プロンプトとパスワードの伏せ字を、端末の今の状態に合わせる。</summary>
    public void SyncPrompt()
    {
        if (Paging) { _prompt.Text = ""; return; }
        var p = Line.Prompt ?? "";
        _prompt.Text = p.Replace("\n", " ");
        _in.UseSystemPasswordChar = Line.MaskInput;
    }

    // ======================= キー操作 =======================
    void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (Paging)
        {
            e.SuppressKeyPress = true;
            if (e.KeyCode == Keys.Space) ContinuePaging(page: true);
            else if (e.KeyCode == Keys.Enter) ContinuePaging(page: false);
            else if (e.KeyCode is not (Keys.ShiftKey or Keys.ControlKey or Keys.Menu)) StopPaging();
            return;
        }
        switch (e.KeyCode)
        {
            case Keys.Enter:
                e.SuppressKeyPress = true;
                Submit(_in.Text);
                return;
            case Keys.Tab:
                e.SuppressKeyPress = true;
                if (Line.MaskInput) return;
                var c = Line.Complete(_in.Text);
                if (c != null) { _in.Text = c; _in.SelectionStart = _in.TextLength; }
                else System.Media.SystemSounds.Beep.Play();
                return;
            case Keys.Up when _history.Count > 0:
                e.SuppressKeyPress = true;
                _histPos = _histPos < 0 ? _history.Count - 1 : Math.Max(0, _histPos - 1);
                SetInput(_history[_histPos]);
                return;
            case Keys.Down when _histPos >= 0:
                e.SuppressKeyPress = true;
                _histPos++;
                if (_histPos >= _history.Count) { _histPos = -1; SetInput(""); }
                else SetInput(_history[_histPos]);
                return;
            case Keys.Z when e.Control:
            case Keys.C when e.Control && _in.SelectionLength == 0:
                e.SuppressKeyPress = true;
                AppendEcho(Line.Prompt, _in.Text + "^Z");
                AppendOutput(Line.CtrlZ());
                _in.Clear();
                SyncPrompt();
                Executed?.Invoke();
                return;
            case Keys.L when e.Control:
                e.SuppressKeyPress = true;
                _out.Clear();
                return;
        }
    }

    /// <summary>? は押した瞬間にヘルプを出す(Enter は不要。入力中の文字は残る)。</summary>
    void OnKeyPress(object sender, KeyPressEventArgs e)
    {
        if (Paging) { e.Handled = true; return; }
        if (e.KeyChar == '?' && !Line.MaskInput && !(Line.Active is IosSession s && s.Waiting) && Device.Os != Os.Windows)
        {
            e.Handled = true;
            ShowHelp(_in.Text[.._in.SelectionStart]);
        }
    }

    /// <summary>? を押したときと同じ表示(入力中の文字列 + ? と、その位置で入力できる語の一覧)。</summary>
    public void ShowHelp(string before)
    {
        AppendEcho(Line.Prompt, before + "?");
        AppendOutput(Line.Help(before));
        if (_in.Text.Length == 0 && before.Length > 0) { _in.Text = before; _in.SelectionStart = _in.TextLength; }
        SyncPrompt();
    }

    void SetInput(string text)
    {
        _in.Text = text;
        _in.SelectionStart = _in.TextLength;
        _in.Focus();
    }

    /// <summary>1 行を実行する(画面の操作・模範解答の実行の両方から呼ぶ)。</summary>
    public void Submit(string text)
    {
        if (Paging) StopPaging();
        text ??= "";
        bool masked = Line.MaskInput;
        if (!masked && !string.IsNullOrWhiteSpace(text) && !(Line.Active.Waiting))
        {
            _history.Add(text.TrimEnd());
            if (_history.Count > 50) _history.RemoveAt(0);
        }
        _histPos = -1;
        AppendEcho(Line.Prompt, masked ? "" : text);
        _in.Clear();
        string output;
        int page;
        try
        {
            output = _lab.Run(Device.Name, text);
            page = Line.PageLength;
        }
        catch (Exception ex) { output = "(シミュレーター内部エラー) " + ex.Message + "\n"; page = 0; }
        ShowPaged(output, page);
        SyncPrompt();
        Executed?.Invoke();
    }

    // ======================= --More-- =======================
    void ShowPaged(string output, int page)
    {
        if (string.IsNullOrEmpty(output)) return;
        if (output.Contains('\u000C')) { _out.Clear(); output = output.Replace("\u000C", ""); }
        var lines = Regex.Split(output, "(?<=\n)").Where(l => l.Length > 0).ToList();
        if (page <= 1 || lines.Count < page) { AppendOutput(output); return; }
        foreach (var l in lines.Take(page - 1)) AppendOutput(l);
        foreach (var l in lines.Skip(page - 1)) _pending.Enqueue(l);
        ShowMore();
    }

    string MoreText => Device.Os switch { Os.Asa => "<--- More --->", Os.NxOs => "--More--", _ => " --More-- " };

    void ShowMore()
    {
        _moreStart = _out.TextLength;
        Append(MoreText, Theme.TermMore);
        _prompt.Text = "";
        _in.Clear();
    }

    void RemoveMore()
    {
        if (_moreStart < 0) return;
        _out.ReadOnly = false;
        _out.Select(_moreStart, _out.TextLength - _moreStart);
        _out.SelectedText = "";
        _out.ReadOnly = true;
        _moreStart = -1;
    }

    void ContinuePaging(bool page)
    {
        RemoveMore();
        int n = page ? Math.Max(1, Line.PageLength - 1) : 1;
        for (int i = 0; i < n && _pending.Count > 0; i++) AppendOutput(_pending.Dequeue());
        if (_pending.Count > 0) ShowMore();
        else SyncPrompt();
    }

    void StopPaging()
    {
        RemoveMore();
        _pending.Clear();
        AppendOutput("\n");
        SyncPrompt();
    }

    // ======================= 出力 =======================
    static readonly Regex ErrRe = new(@"^\s*(% ?(Invalid|Incomplete|Ambiguous|Unknown|Unrecognized|Bad|Connection|Authentication|Login invalid|Permission|Access VLAN|Error)|ERROR:|%Error|Command rejected|要求がタイムアウト|転送に失敗|到達できません)", RegexOptions.Compiled);
    static readonly Regex CaretRe = new(@"^\s+\^\s*$", RegexOptions.Compiled);
    static readonly Regex LogRe = new(@"%[A-Z][A-Z0-9_]+-\d-[A-Z0-9_]+:", RegexOptions.Compiled);

    public void AppendEcho(string prompt, string text)
    {
        Append(prompt ?? "", Theme.TermPrompt);
        Append((text ?? "") + "\n", Theme.TermEcho);
    }

    public void AppendOutput(string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        foreach (var line in Regex.Split(text, "(?<=\n)"))
        {
            if (line.Length == 0) continue;
            var color = Theme.TermText;
            if (ErrRe.IsMatch(line) || CaretRe.IsMatch(line)) color = Theme.TermError;
            else if (LogRe.IsMatch(line)) color = Theme.TermLog;
            else if (line.StartsWith("(障害注入") || line.StartsWith("(操作") || line.StartsWith("(シミュレーター")) color = Theme.Warn;
            Append(line, color);
        }
    }

    /// <summary>非同期の出力(ログのメッセージなど)。入力中の行はそのまま残る。</summary>
    public void AppendAsync(string text)
    {
        if (Paging) { foreach (var l in Regex.Split(text, "(?<=\n)").Where(l => l.Length > 0)) _pending.Enqueue(l); return; }
        AppendOutput(text);
    }

    public void AppendNote(string text) => Append(text.EndsWith("\n") ? text : text + "\n", Theme.TermNote);

    void Append(string text, Color color)
    {
        if (_out.TextLength > 400_000)
        {
            _out.ReadOnly = false;
            _out.Select(0, 150_000);
            _out.SelectedText = "";
            _out.ReadOnly = true;
            if (_moreStart >= 0) _moreStart = Math.Max(0, _moreStart - 150_000);
        }
        _out.SelectionStart = _out.TextLength;
        _out.SelectionLength = 0;
        _out.SelectionColor = color;
        _out.AppendText(text);
        _out.SelectionColor = _out.ForeColor;
        _out.ScrollToCaret();
    }

    public void ClearOutput() => _out.Clear();
}
