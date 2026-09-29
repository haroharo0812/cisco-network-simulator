using System.Text;

namespace CiscoSim.Engine;

/// <summary>
/// 端末セッションの基底(コンソール接続 1 本、または SSH でつないだ先)。
/// 入力 1 行を受け取り、出力文字列を返す。パスワード入力や [confirm] のような問い返しも扱う。
/// </summary>
public abstract class Terminal
{
    public Device Dev;
    public Network Net => Dev.Net;
    public string User;
    public int Priv = 1;
    public bool IsConsole = true;
    public string LineName = "con0";
    public int VtyNo;
    public string FromIp;               // SSH 元
    public int TermLength = 24, TermWidth = 80;
    public bool Monitor;
    public bool Closed;
    public string CloseMessage;
    public DateTime LoginTime;
    public DateTime LastInput;
    public Terminal Remote;             // この端末から ssh/telnet でつないだ先
    public Terminal Origin;             // つないだ元
    public readonly List<string> History = new();
    /// <summary>直前に実行したコマンドを省略なしの形にしたもの(採点で使う。例: "sh ip int br" → "show ip interface brief")。</summary>
    public string LastCanonical;

    // 問い返し(Password: / [confirm] / Destination filename [..]? など)
    Func<string, string> _pending;
    string _pendingPrompt;
    bool _pendingMask;

    public abstract string BasePrompt { get; }
    public string Prompt => _pending != null ? _pendingPrompt : BasePrompt;
    public bool MaskInput => _pending != null && _pendingMask;
    public bool Waiting => _pending != null;
    /// <summary>問い返しが 1 文字キー(Enter のみでよい)か。</summary>
    public bool ConfirmOnly { get; private set; }

    /// <summary>次の入力を別の処理に回す(パスワードなど)。</summary>
    public void Ask(string prompt, Func<string, string> handler, bool mask = false, bool confirm = false)
    {
        _pendingPrompt = prompt;
        _pending = handler;
        _pendingMask = mask;
        ConfirmOnly = confirm;
    }

    /// <summary>1 行を処理して出力を返す。</summary>
    public string Submit(string line)
    {
        LastInput = Net.Now;
        if (_pending != null)
        {
            var h = _pending;
            _pending = null;
            ConfirmOnly = false;
            return h(line ?? "");
        }
        if (!string.IsNullOrWhiteSpace(line))
        {
            History.Add(line.Trim());
            if (History.Count > 20) History.RemoveAt(0);
        }
        return Execute(line ?? "");
    }

    protected abstract string Execute(string line);
    public abstract string Help(string lineBeforeQuestion);
    public abstract string Complete(string line);
    /// <summary>Ctrl+Z(設定モードを抜ける)。</summary>
    public virtual string CtrlZ() => "";
    /// <summary>接続した直後に表示する文字列。</summary>
    public virtual string Greeting() => "";
    /// <summary>ページ送り(--More--)する行数。0 = しない。</summary>
    public virtual int PageLength => TermLength;

    public static string Nl(string s) => s.EndsWith('\n') ? s : s + "\n";

    protected static string Join(StringBuilder sb) => sb.ToString();
}

/// <summary>
/// 画面のコンソール 1 本分。機器のコンソール・ポートにつながった端末を根に、SSH で入れ子になった端末を順にたどる。
/// </summary>
public sealed class ConsoleLine
{
    public readonly Device Dev;
    public Terminal Root;
    public ConsoleLine(Device d, Terminal root) { Dev = d; Root = root; }

    /// <summary>いま入力を受け付ける端末(一番奥の SSH 先)。</summary>
    public Terminal Active
    {
        get
        {
            var t = Root;
            while (t.Remote != null && !t.Remote.Closed) t = t.Remote;
            return t;
        }
    }

    public string Prompt => Active.Prompt;
    public bool MaskInput => Active.MaskInput;

    public string Submit(string line)
    {
        var t = Active;
        var output = t.Submit(line);
        // 切断された端末を外す
        var sb = new StringBuilder(output);
        while (t.Closed && t.Origin != null)
        {
            var o = t.Origin;
            o.Remote = null;
            if (t.CloseMessage != null) sb.Append(t.CloseMessage);
            t = o;
        }
        if (Root.Closed && Root.Origin == null)
        {
            // コンソールでログアウトした → 再度 Press RETURN から
            sb.Append(Root.CloseMessage ?? "");
            Root = Root.Dev.Net.NewConsole(Root.Dev);
            sb.Append(Root.Greeting());
        }
        return sb.ToString();
    }

    public string Help(string line) => Active.Help(line);
    public string Complete(string line) => Active.Complete(line);
    public string CtrlZ() => Active.CtrlZ();
    public int PageLength => Active.PageLength;

    /// <summary>このコンソールに表示すべきログか(機器のコンソール、または terminal monitor の SSH 先)。</summary>
    public bool WantsLogFrom(Device d)
    {
        if (d == Dev) return true;
        var t = Root.Remote;
        while (t != null && !t.Closed)
        {
            if (t.Dev == d && t.Monitor) return true;
            t = t.Remote;
        }
        return false;
    }
}
