using System.Globalization;
using System.Text;

namespace CiscoSim.Engine;

public enum TK { Kw, Int, Word, Line, Ip, Pfx, Mac, Iface, IfRange, VlanList, Hex, Asn, Time }

/// <summary>構文木の節(キーワードまたは引数)。</summary>
public sealed class GNode
{
    public TK Kind;
    public string Text;            // キーワード文字列、または引数の表示名(<1-4094>, WORD, A.B.C.D ...)
    public long Min, Max;
    public string Name;            // 引数名(ハンドラーから参照)
    public List<GNode> Kids = new();
    public CmdDef Cmd;
    public GNode Parent;
    public string Path = "";
    public string HelpText;
    public bool Hidden;
    public string Feature;         // NX-OS: この feature が有効なときだけ現れる
    public override string ToString() => Text;
}

public sealed class CmdDef
{
    public Action<CmdCtx> Run;
    public string Pattern;
    public bool No;
    public bool Default;
    public bool Hidden;
}

/// <summary>解析結果の 1 語。</summary>
public sealed class ArgTok
{
    public GNode Node;
    public string Raw;
    public int Start;
    public object Value;           // 解釈済みの値(Ip / long / IfRef / VlanSet など)
}

public sealed class Args
{
    public readonly List<ArgTok> Toks = new();
    public bool Has(string kw) => Toks.Any(t => t.Node.Kind == TK.Kw && t.Node.Text.Equals(kw, StringComparison.OrdinalIgnoreCase));
    /// <summary>キーワード kw の直後の語(例: Next("priority") → "110")。</summary>
    public string After(string kw)
    {
        for (int i = 0; i < Toks.Count - 1; i++)
            if (Toks[i].Node.Kind == TK.Kw && Toks[i].Node.Text.Equals(kw, StringComparison.OrdinalIgnoreCase)) return Toks[i + 1].Raw;
        return null;
    }
    public ArgTok Find(string name) => Toks.FirstOrDefault(t => t.Node.Name == name);
    public bool HasArg(string name) => Find(name) != null;
    public string Str(string name) => Find(name)?.Raw;
    public object Val(string name) => Find(name)?.Value;
    public long Long(string name) => Find(name)?.Value is long l ? l : 0;
    public int Int(string name) => (int)Long(name);
    public int? IntOpt(string name) => Find(name)?.Value is long l ? (int)l : null;
    public Ip Ip(string name) => Find(name)?.Value is Ip ip ? ip : Engine.Ip.Zero;
    public Ip? IpOpt(string name) => Find(name)?.Value is Ip ip ? ip : null;
    public IfRef If(string name) => Find(name)?.Value as IfRef;
    public VlanSet Vlans(string name) => Find(name)?.Value as VlanSet;
    public Pfx Pfx(string name) => Find(name)?.Value is Pfx p ? p : default;
    public Mac Mac(string name) => Find(name)?.Value is Mac m ? m : Engine.Mac.Zero;
    /// <summary>n 番目の引数(キーワード以外)。</summary>
    public ArgTok P(int n) => Toks.Where(t => t.Node.Kind != TK.Kw).ElementAtOrDefault(n);
    public List<string> Keywords => Toks.Where(t => t.Node.Kind == TK.Kw).Select(t => t.Node.Text).ToList();
    public string Line => string.Join(" ", Toks.Select(t => t.Raw));
}

/// <summary>インターフェースの指定を解釈した結果。</summary>
public sealed class IfRef
{
    public IfType Type;
    public string Num;
    public Iface Existing;
    public string Canonical => Type.Full + Num;
    public int? Sub;               // サブインターフェース番号
    public string BaseNum;         // サブインターフェースの親番号
}

public enum ParseErr { None, Invalid, Incomplete, Ambiguous, Unknown }

public sealed class ParseResult
{
    public ParseErr Err;
    public int Caret;              // 入力行の中の位置(文字)
    public CmdDef Cmd;
    public Args Args = new();
    public GNode Last;
    public int FailToken;
}

/// <summary>
/// IOS 流の構文定義と解析。パターン文字列(例: "switchport mode {access|trunk}")から木を作り、
/// 省略入力(一意な前方一致)・? ヘルプ・Tab 補完・^ マーカーの位置を IOS と同じ規則で扱う。
/// </summary>
public sealed class Grammar
{
    public readonly GNode Root = new() { Kind = TK.Kw, Text = "" };
    public readonly string Mode;
    readonly Dictionary<string, string> _help = new(StringComparer.OrdinalIgnoreCase);
    public static readonly Dictionary<string, string> KwHelp = new(StringComparer.OrdinalIgnoreCase);

    public Grammar(string mode) { Mode = mode; }

    // ======================= 登録 =======================

    /// <summary>コマンドを登録する。</summary>
    public void Add(string pattern, Action<CmdCtx> run, bool hidden = false)
    {
        var def = new CmdDef { Run = run, Pattern = pattern, Hidden = hidden };
        foreach (var seq in Expand(pattern)) Insert(seq, def, hidden);
    }

    /// <summary>設定コマンドを登録し、no 形(末尾の引数は省略可)と default 形も登録する。</summary>
    public void Cfg(string pattern, Action<CmdCtx> run, string noPattern = null, bool noForm = true, bool hidden = false)
    {
        Add(pattern, run, hidden);
        if (!noForm) return;
        var np = noPattern ?? pattern;
        var noDef = new CmdDef { Run = run, Pattern = "no " + np, No = true, Hidden = hidden };
        var dfDef = new CmdDef { Run = run, Pattern = "default " + np, No = true, Default = true, Hidden = hidden };
        foreach (var seq in Expand(np))
        {
            foreach (var variant in noPattern != null ? new List<List<string>> { seq } : NoVariants(seq))
            {
                Insert(new List<string> { "no" }.Concat(variant).ToList(), noDef, hidden);
                Insert(new List<string> { "default" }.Concat(variant).ToList(), dfDef, true);
            }
        }
    }

    /// <summary>no 形: 最後のキーワードより後ろの引数は省略できる。</summary>
    static List<List<string>> NoVariants(List<string> seq)
    {
        int lastKw = -1;
        for (int i = 0; i < seq.Count; i++) if (IsKeywordToken(seq[i])) lastKw = i;
        var res = new List<List<string>>();
        for (int k = Math.Max(lastKw + 1, 1); k <= seq.Count; k++) res.Add(seq.Take(k).ToList());
        return res;
    }

    static bool IsKeywordToken(string t) => ParamKind(t) == null;

    public void H(string path, string help) => _help[path.Trim()] = help;

    /// <summary>節 path(キーワード列)の子として、別の文法の木をそのままつなぐ(ACL の後半など共通部分の共有)。</summary>
    public void Graft(string pattern, Grammar tail)
    {
        foreach (var seq in Expand(pattern))
        {
            var cur = Root;
            var path = new StringBuilder();
            foreach (var tok in seq)
            {
                var (kind, text, min, max, name) = Describe(tok);
                if (path.Length > 0) path.Append(' ');
                path.Append(text);
                var kid = cur.Kids.FirstOrDefault(k => k.Kind == kind && string.Equals(k.Text, text, StringComparison.OrdinalIgnoreCase) && (kind != TK.Int || (k.Min == min && k.Max == max)));
                if (kid == null)
                {
                    kid = new GNode { Kind = kind, Text = text, Min = min, Max = max, Name = name, Parent = cur, Path = path.ToString() };
                    cur.Kids.Add(kid);
                }
                cur = kid;
            }
            cur.Kids = tail.Root.Kids;
        }
    }

    /// <summary>NX-OS: 節 path(と no / default 形)を feature が有効なときだけ見えるようにする。</summary>
    public void Gate(string path, string feature)
    {
        foreach (var prefix in new[] { "", "no ", "default " })
            foreach (var seq in Expand(prefix + path))
            {
                var cur = Root;
                foreach (var tok in seq)
                {
                    var (kind, t, _, _, _) = Describe(tok);
                    cur = cur?.Kids.FirstOrDefault(k => k.Kind == kind && string.Equals(k.Text, t, StringComparison.OrdinalIgnoreCase));
                }
                if (cur != null && cur != Root) cur.Feature = feature;
            }
    }

    /// <summary>節に直接ヘルプ文を付ける(共有した木の中の節など)。</summary>
    public void NodeHelp(string path, string text)
    {
        foreach (var seq in Expand(path))
        {
            var cur = Root;
            foreach (var tok in seq)
            {
                var (kind, t, _, _, _) = Describe(tok);
                cur = cur?.Kids.FirstOrDefault(k => k.Kind == kind && string.Equals(k.Text, t, StringComparison.OrdinalIgnoreCase));
            }
            if (cur != null) cur.HelpText = text;
        }
    }

    public string HelpFor(GNode n)
    {
        if (n.HelpText != null) return n.HelpText;
        if (_help.TryGetValue(n.Path, out var h)) return h;
        var p = n.Path;
        if (p.StartsWith("no ", StringComparison.OrdinalIgnoreCase) && _help.TryGetValue(p[3..], out h)) return h;
        if (p.StartsWith("default ", StringComparison.OrdinalIgnoreCase) && _help.TryGetValue(p[8..], out h)) return h;
        if (n.Kind == TK.Kw && KwHelp.TryGetValue(n.Text, out h)) return h;
        return n.Kind switch
        {
            TK.Word => "",
            TK.Line => "",
            _ => ""
        };
    }

    void Insert(List<string> seq, CmdDef def, bool hidden)
    {
        var cur = Root;
        var path = new StringBuilder();
        foreach (var tok in seq)
        {
            var (kind, text, min, max, name) = Describe(tok);
            if (path.Length > 0) path.Append(' ');
            path.Append(text);
            var kid = cur.Kids.FirstOrDefault(k => k.Kind == kind && string.Equals(k.Text, text, StringComparison.OrdinalIgnoreCase) && (kind != TK.Int || (k.Min == min && k.Max == max)));
            if (kid == null)
            {
                kid = new GNode { Kind = kind, Text = text, Min = min, Max = max, Name = name, Parent = cur, Path = path.ToString(), Hidden = hidden };
                cur.Kids.Add(kid);
            }
            else if (!hidden) kid.Hidden = false;
            if (kid.Name == null && name != null) kid.Name = name;
            cur = kid;
        }
        if (cur.Cmd == null || (!def.No && cur.Cmd.No)) cur.Cmd = def;
    }

    static (TK Kind, string Text, long Min, long Max, string Name) Describe(string tok)
    {
        string name = null;
        int colon = tok.LastIndexOf(':');
        if (colon > 0 && colon < tok.Length - 1) { name = tok[(colon + 1)..]; tok = tok[..colon]; }
        var k = ParamKind(tok);
        if (k == null) return (TK.Kw, tok, 0, 0, name);
        if (k == TK.Int)
        {
            var inner = tok[1..^1];
            int dash = inner.IndexOf('-', 1);
            long min = long.Parse(inner[..dash], CultureInfo.InvariantCulture), max = long.Parse(inner[(dash + 1)..], CultureInfo.InvariantCulture);
            return (TK.Int, tok, min, max, name);
        }
        return (k.Value, tok, 0, 0, name);
    }

    static TK? ParamKind(string tok)
    {
        int colon = tok.LastIndexOf(':');
        var t = colon > 0 && colon < tok.Length - 1 ? tok[..colon] : tok;
        if (t.StartsWith('<') && t.EndsWith('>') && t.Contains('-')) return TK.Int;
        return t switch
        {
            "WORD" => TK.Word,
            "LINE" => TK.Line,
            "A.B.C.D" => TK.Ip,
            "A.B.C.D/nn" => TK.Pfx,
            "H.H.H" => TK.Mac,
            "IFACE" => TK.Iface,
            "IFRANGE" => TK.IfRange,
            "VLANS" => TK.VlanList,
            "HEX" => TK.Hex,
            "ASN" => TK.Asn,
            "TIME" => TK.Time,
            _ => null
        };
    }

    /// <summary>パターンを展開する([] 省略可・{a|b} 選択)。</summary>
    public static List<List<string>> Expand(string pattern)
    {
        var toks = LexPattern(pattern);
        int pos = 0;
        var res = ParseAlt(toks, ref pos, null);
        return res;
    }

    static List<string> LexPattern(string p)
    {
        var res = new List<string>();
        var sb = new StringBuilder();
        foreach (var c in p)
        {
            if (c is '[' or ']' or '{' or '}' or '|')
            {
                if (sb.Length > 0) { res.Add(sb.ToString()); sb.Clear(); }
                res.Add(c.ToString());
            }
            else if (char.IsWhiteSpace(c))
            {
                if (sb.Length > 0) { res.Add(sb.ToString()); sb.Clear(); }
            }
            else sb.Append(c);
        }
        if (sb.Length > 0) res.Add(sb.ToString());
        return res;
    }

    static List<List<string>> ParseAlt(List<string> toks, ref int pos, string close)
    {
        var alts = new List<List<string>>();
        var cur = ParseSeq(toks, ref pos);
        alts.AddRange(cur);
        while (pos < toks.Count && toks[pos] == "|")
        {
            pos++;
            alts.AddRange(ParseSeq(toks, ref pos));
        }
        if (close != null)
        {
            if (pos >= toks.Count || toks[pos] != close) throw new InvalidOperationException("pattern: missing " + close);
            pos++;
        }
        return alts;
    }

    static List<List<string>> ParseSeq(List<string> toks, ref int pos)
    {
        var acc = new List<List<string>> { new() };
        while (pos < toks.Count && toks[pos] != "|" && toks[pos] != "]" && toks[pos] != "}")
        {
            var t = toks[pos];
            List<List<string>> part;
            if (t == "[") { pos++; part = ParseAlt(toks, ref pos, "]"); part.Add(new List<string>()); }
            else if (t == "{")
            {
                pos++;
                part = ParseAlt(toks, ref pos, "}");
                // {a|b}:name → 選択肢それぞれに名前を付ける
                if (pos < toks.Count && toks[pos].StartsWith(':'))
                {
                    var name = toks[pos][1..];
                    pos++;
                    part = part.Select(alt => alt.Count >= 1 && !alt[0].Contains(':', StringComparison.Ordinal) ? new List<string> { alt[0] + ":" + name }.Concat(alt.Skip(1)).ToList() : alt).ToList();
                }
            }
            else { pos++; part = new List<List<string>> { new() { t } }; }
            var next = new List<List<string>>();
            foreach (var a in acc) foreach (var b in part) next.Add(a.Concat(b).ToList());
            acc = next;
        }
        return acc;
    }

    // ======================= 解析 =======================

    public readonly record struct Tok(string Text, int Start);

    public static List<Tok> Lex(string line)
    {
        var res = new List<Tok>();
        int i = 0;
        while (i < line.Length)
        {
            while (i < line.Length && char.IsWhiteSpace(line[i])) i++;
            if (i >= line.Length) break;
            int s = i;
            while (i < line.Length && !char.IsWhiteSpace(line[i])) i++;
            res.Add(new Tok(line[s..i], s));
        }
        return res;
    }

    /// <summary>1 行を解析する。ctx はインターフェースの存在確認などに使う。</summary>
    public ParseResult Parse(string line, IParseEnv env)
    {
        var toks = Lex(line);
        var r = new ParseResult();
        var cur = Root;
        int ti = 0;
        while (ti < toks.Count)
        {
            var t = toks[ti];
            var cands = env == null ? cur.Kids : cur.Kids.Where(env.Visible).ToList();
            // 1) 完全一致のキーワード
            var exact = cands.FirstOrDefault(k => k.Kind == TK.Kw && k.Text.Equals(t.Text, StringComparison.OrdinalIgnoreCase));
            GNode chosen = exact;
            int consumed = 1;
            object value = null;
            string raw = t.Text;
            if (chosen == null)
            {
                // 2) 型付きの引数(数値・アドレスなど)
                foreach (var k in cands.Where(k => k.Kind is not (TK.Kw or TK.Word or TK.Line or TK.IfRange)))
                {
                    if (TryMatchParam(k, toks, ti, env, out consumed, out value, out raw)) { chosen = k; break; }
                }
            }
            if (chosen == null)
            {
                // 3) キーワードの前方一致(一意であること)
                var pre = cands.Where(k => k.Kind == TK.Kw && k.Text.StartsWith(t.Text, StringComparison.OrdinalIgnoreCase)).ToList();
                if (pre.Count > 1)
                {
                    // 同じ文字列の重複登録は 1 つとみなす
                    var distinct = pre.Select(p => p.Text.ToLowerInvariant()).Distinct().Count();
                    if (distinct > 1 && !cands.Any(k => k.Kind is TK.Word or TK.Line))
                    {
                        r.Err = ParseErr.Ambiguous; r.FailToken = ti; r.Caret = t.Start; return r;
                    }
                    if (distinct == 1) chosen = pre[0];
                }
                else if (pre.Count == 1) chosen = pre[0];
                consumed = 1; raw = t.Text;
            }
            if (chosen == null)
            {
                // 4) 任意の文字列
                var w = cands.FirstOrDefault(k => k.Kind is TK.Word or TK.Line or TK.IfRange);
                if (w != null)
                {
                    chosen = w;
                    if (w.Kind is TK.Line or TK.IfRange)
                    {
                        raw = line[t.Start..].TrimEnd();
                        consumed = toks.Count - ti;
                        if (w.Kind == TK.IfRange) value = raw;
                    }
                    else { raw = t.Text; consumed = 1; }
                }
            }
            if (chosen == null)
            {
                r.Err = cur == Root ? ParseErr.Unknown : ParseErr.Invalid;
                r.FailToken = ti;
                r.Caret = t.Start + BestPrefix(cands, t.Text, env);
                return r;
            }
            if (chosen.Kind == TK.Kw) raw = chosen.Text;
            r.Args.Toks.Add(new ArgTok { Node = chosen, Raw = chosen.Kind == TK.Kw ? chosen.Text : raw, Start = t.Start, Value = value });
            cur = chosen;
            ti += consumed;
        }
        r.Last = cur;
        if (cur.Cmd == null)
        {
            r.Err = ParseErr.Incomplete;
            r.Caret = line.Length;
            return r;
        }
        r.Cmd = cur.Cmd;
        return r;
    }

    static int BestPrefix(List<GNode> cands, string text, IParseEnv env)
    {
        int best = 0;
        foreach (var k in cands)
        {
            int n = k.Kind switch
            {
                TK.Kw => CommonPrefix(k.Text, text),
                TK.Int => IntPrefix(text, k.Max),
                TK.Ip => Engine.Ip.ValidPrefixLength(text),
                TK.Pfx => PfxPrefix(text),
                TK.Iface => env?.IfacePrefix(text) ?? 0,
                TK.Asn => IntPrefix(text, 4294967295),
                TK.VlanList => text.TakeWhile(c => char.IsAsciiDigit(c) || c == ',' || c == '-').Count(),
                TK.Mac => text.TakeWhile(c => Uri.IsHexDigit(c) || c == '.').Count(),
                TK.Hex => text.TakeWhile(Uri.IsHexDigit).Count(),
                _ => text.Length
            };
            best = Math.Max(best, n);
        }
        return Math.Min(best, text.Length);
    }

    static int CommonPrefix(string a, string b)
    {
        int n = 0;
        while (n < a.Length && n < b.Length && char.ToLowerInvariant(a[n]) == char.ToLowerInvariant(b[n])) n++;
        return n;
    }

    static int IntPrefix(string s, long max)
    {
        long v = 0; int i = 0;
        for (; i < s.Length; i++)
        {
            if (!char.IsAsciiDigit(s[i])) return i;
            v = v * 10 + (s[i] - '0');
            if (v > max) return i;
        }
        return i;
    }

    static int PfxPrefix(string s)
    {
        int slash = s.IndexOf('/');
        if (slash < 0) return Engine.Ip.ValidPrefixLength(s);
        int ipLen = Engine.Ip.ValidPrefixLength(s[..slash]);
        if (ipLen < slash) return ipLen;
        return slash + 1 + IntPrefix(s[(slash + 1)..], 32);
    }

    static bool TryMatchParam(GNode k, List<Tok> toks, int ti, IParseEnv env, out int consumed, out object value, out string raw)
    {
        consumed = 1; value = null;
        var s = toks[ti].Text;
        raw = s;
        switch (k.Kind)
        {
            case TK.Int:
                if (s.Length > 0 && s.All(char.IsAsciiDigit) && s.Length <= 19 && long.TryParse(s, out var n) && n >= k.Min && n <= k.Max) { value = n; return true; }
                return false;
            case TK.Asn:
                if (long.TryParse(s, out var a) && a >= 1 && a <= 4294967295) { value = a; return true; }
                var dot = s.Split('.');
                if (dot.Length == 2 && ushort.TryParse(dot[0], out var hi) && ushort.TryParse(dot[1], out var lo)) { value = (long)hi * 65536 + lo; return true; }
                return false;
            case TK.Ip:
                if (Engine.Ip.TryParse(s, out var ip)) { value = ip; return true; }
                return false;
            case TK.Pfx:
                if (s.Contains('/') && Engine.Pfx.TryParse(s, out var p)) { value = p; return true; }
                return false;
            case TK.Mac:
                if (s.Length == 14 && s[4] == '.' && s[9] == '.' && Engine.Mac.TryParse(s, out var m)) { value = m; return true; }
                return false;
            case TK.Hex:
                if (s.Length > 0 && s.All(Uri.IsHexDigit)) { value = s; return true; }
                return false;
            case TK.VlanList:
                var vs = VlanSet.Parse(s);
                if (vs != null && s.All(c => char.IsAsciiDigit(c) || c == ',' || c == '-')) { value = vs; return true; }
                return false;
            case TK.Time:
                if (TimeSpan.TryParseExact(s, @"hh\:mm\:ss", CultureInfo.InvariantCulture, out var ts)) { value = ts; return true; }
                return false;
            case TK.Iface:
                if (env == null) return false;
                var r = env.ParseIface(toks, ti, out consumed);
                if (r == null) return false;
                value = r;
                raw = consumed == 1 ? s : s + " " + toks[ti + 1].Text;
                return true;
        }
        return false;
    }

    // ======================= ヘルプ(?) =======================

    /// <summary>? を押したときの出力。line は ? の手前までの入力。</summary>
    public string Help(string line, IParseEnv env, bool privileged = true)
    {
        bool partial = line.Length > 0 && !char.IsWhiteSpace(line[^1]);
        var toks = Lex(line);
        string prefix = partial ? toks[^1].Text : "";
        var head = partial ? line[..toks[^1].Start] : line;
        GNode node;
        if (head.Trim().Length == 0) node = Root;
        else
        {
            var pr = ParseForHelp(head, env);
            if (pr == null) return "% Unrecognized command\n";
            node = pr;
        }
        var sb = new StringBuilder();
        if (partial)
        {
            // 語の補完候補を横に並べる
            if (env != null && env.NxStyle)
            {
                var its = new List<(string Name, string Help)>();
                foreach (var k in node.Kids.Where(k => !k.Hidden && env.Visible(k)))
                {
                    if (k.Kind == TK.Kw && k.Text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) its.Add((k.Text, HelpFor(k)));
                    else if (k.Kind == TK.Iface) its.AddRange(env.IfaceTypeHelp().Where(n => n.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)));
                }
                its = its.GroupBy(x => x.Name.ToLowerInvariant()).Select(g => g.First()).OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToList();
                if (its.Count == 0)
                {
                    var param = node.Kids.FirstOrDefault(k => k.Kind != TK.Kw && !k.Hidden && env.Visible(k));
                    if (param != null) return FormatList(new List<(string, string)> { (param.Text, HelpFor(param)) });
                    return "";
                }
                return FormatList(its);
            }
            var names = new List<string>();
            foreach (var k in node.Kids.Where(k => !k.Hidden && (env == null || env.Visible(k))))
            {
                if (k.Kind == TK.Kw && k.Text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) names.Add(k.Text);
                else if (k.Kind == TK.Iface && env != null) names.AddRange(env.IfaceTypeNames().Where(n => n.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)));
            }
            names = names.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
            if (names.Count == 0)
            {
                // 数値などの引数を途中まで入力している場合
                var param = node.Kids.FirstOrDefault(k => k.Kind != TK.Kw && !k.Hidden);
                if (param != null) return FormatList(new List<(string, string)> { (param.Text, HelpFor(param)) });
                return "% Unrecognized command\n";
            }
            var line1 = new StringBuilder();
            foreach (var n in names)
            {
                if (line1.Length + n.Length + 2 > 79) { sb.Append(line1.ToString().TrimEnd()).Append('\n'); line1.Clear(); }
                line1.Append(n).Append("  ");
            }
            if (line1.Length > 0) sb.Append(line1.ToString().TrimEnd()).Append('\n');
            sb.Append('\n');
            return sb.ToString();
        }
        var items = new List<(string Name, string Help)>();
        foreach (var k in node.Kids.Where(k => !k.Hidden && k.Kind != TK.Kw && (env == null || env.Visible(k))))
        {
            if (k.Kind == TK.Iface && env != null)
            {
                foreach (var (n, h) in env.IfaceTypeHelp()) items.Add((n, h));
                continue;
            }
            items.Add((k.Text == "VLANS" ? "WORD" : k.Text == "IFRANGE" ? "WORD" : k.Kind == TK.Asn ? "<1-4294967295>" : k.Text, HelpFor(k)));
        }
        foreach (var k in node.Kids.Where(k => !k.Hidden && k.Kind == TK.Kw && (env == null || env.Visible(k))).OrderBy(k => k.Text, StringComparer.OrdinalIgnoreCase))
        {
            if (items.Any(i => i.Name.Equals(k.Text, StringComparison.OrdinalIgnoreCase))) continue;
            items.Add((k.Text, HelpFor(k)));
        }
        if (node.Cmd != null && node != Root) items.Add(env != null && env.NxStyle ? ("<CR>", "") : ("<cr>", "<cr>"));
        if (items.Count == 0) return "% Unrecognized command\n";
        return FormatList(items);
    }

    GNode ParseForHelp(string head, IParseEnv env)
    {
        var r = Parse(head, env);
        if (r.Err is ParseErr.None or ParseErr.Incomplete) return r.Last ?? Root;
        return null;
    }

    public static string FormatList(List<(string Name, string Help)> items)
    {
        int w = Math.Max(items.Max(i => i.Name.Length), 1);
        var sb = new StringBuilder();
        foreach (var (n, h) in items)
        {
            if (string.IsNullOrEmpty(h)) sb.Append("  ").Append(n).Append('\n');
            else sb.Append("  ").Append(n.PadRight(w)).Append("  ").Append(h).Append('\n');
        }
        sb.Append('\n');
        return sb.ToString();
    }

    // ======================= Tab 補完 =======================

    /// <summary>Tab 補完。補完できなければ null。</summary>
    public string Complete(string line, IParseEnv env)
    {
        if (line.Length == 0 || char.IsWhiteSpace(line[^1])) return null;
        var toks = Lex(line);
        var last = toks[^1];
        var head = line[..last.Start];
        GNode node = head.Trim().Length == 0 ? Root : ParseForHelp(head, env);
        if (node == null) return null;
        var kws = node.Kids.Where(k => k.Kind == TK.Kw && !k.Hidden && (env == null || env.Visible(k)) && k.Text.StartsWith(last.Text, StringComparison.OrdinalIgnoreCase)).Select(k => k.Text).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (node.Kids.Any(k => k.Kind == TK.Iface) && env != null)
        {
            var (type, num) = IfTypes.Split(last.Text);
            var tn = env.IfaceTypeNames().Where(n => n.StartsWith(type, StringComparison.OrdinalIgnoreCase)).ToList();
            if (tn.Count == 1) return head + tn[0] + num + (num.Length > 0 ? " " : "");
        }
        if (kws.Count == 1) return head + kws[0] + " ";
        return null;
    }
}

/// <summary>解析時に機器の情報(インターフェースの一覧)を参照するための口。</summary>
public interface IParseEnv
{
    IfRef ParseIface(List<Grammar.Tok> toks, int ti, out int consumed);
    int IfacePrefix(string text);
    IEnumerable<string> IfaceTypeNames();
    IEnumerable<(string Name, string Help)> IfaceTypeHelp();
    /// <summary>この節が見えるか(NX-OS の feature で隠れるコマンド)。</summary>
    bool Visible(GNode n) => true;
    /// <summary>NX-OS の ? の書式(部分入力でも説明付きの縦の一覧、&lt;CR&gt;)。</summary>
    bool NxStyle => false;
}
