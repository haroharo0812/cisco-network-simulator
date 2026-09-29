using System.Text;

namespace CiscoSim.Engine;

/// <summary>VLAN 番号の集合(1-4094)。「10,20-30」形式の入出力を扱う。</summary>
public sealed class VlanSet
{
    readonly bool[] _b = new bool[4095];
    public VlanSet() { }
    public static VlanSet All() { var s = new VlanSet(); for (int i = 1; i <= 4094; i++) s._b[i] = true; return s; }
    public static VlanSet None() => new();
    public static VlanSet Of(params int[] vs) { var s = new VlanSet(); foreach (var v in vs) s.Add(v); return s; }
    public VlanSet Clone() { var s = new VlanSet(); Array.Copy(_b, s._b, _b.Length); return s; }

    public bool Contains(int v) => v >= 1 && v <= 4094 && _b[v];
    public void Add(int v) { if (v >= 1 && v <= 4094) _b[v] = true; }
    public void Remove(int v) { if (v >= 1 && v <= 4094) _b[v] = false; }
    public void AddAll(VlanSet o) { for (int i = 1; i <= 4094; i++) if (o._b[i]) _b[i] = true; }
    public void RemoveAll(VlanSet o) { for (int i = 1; i <= 4094; i++) if (o._b[i]) _b[i] = false; }
    public bool IsAll => Enumerable.Range(1, 4094).All(i => _b[i]);
    public bool IsEmpty => !Enumerable.Range(1, 4094).Any(i => _b[i]);
    public IEnumerable<int> Items() { for (int i = 1; i <= 4094; i++) if (_b[i]) yield return i; }
    public int Count => Items().Count();
    public bool SameAs(VlanSet o) { for (int i = 1; i <= 4094; i++) if (_b[i] != o._b[i]) return false; return true; }
    public VlanSet Intersect(VlanSet o) { var s = new VlanSet(); for (int i = 1; i <= 4094; i++) s._b[i] = _b[i] && o._b[i]; return s; }

    /// <summary>「10,20-30」の形式を解釈する。誤りなら null。</summary>
    public static VlanSet Parse(string text, int min = 1, int max = 4094)
    {
        var s = new VlanSet();
        if (string.IsNullOrWhiteSpace(text)) return null;
        foreach (var part in text.Split(','))
        {
            var p = part.Trim();
            if (p.Length == 0) return null;
            int dash = p.IndexOf('-');
            if (dash < 0)
            {
                if (!int.TryParse(p, out var v) || v < min || v > max) return null;
                s.Add(v);
            }
            else
            {
                if (!int.TryParse(p[..dash].Trim(), out var a) || !int.TryParse(p[(dash + 1)..].Trim(), out var b)) return null;
                if (a < min || b > max || a > b) return null;
                for (int v = a; v <= b; v++) s.Add(v);
            }
        }
        return s;
    }

    /// <summary>範囲表記(IOS の show 系と同じ「1-9,11-4094」)。</summary>
    public override string ToString()
    {
        var sb = new StringBuilder();
        int i = 1;
        while (i <= 4094)
        {
            if (!_b[i]) { i++; continue; }
            int j = i;
            while (j + 1 <= 4094 && _b[j + 1]) j++;
            if (sb.Length > 0) sb.Append(',');
            sb.Append(i);
            if (j > i) sb.Append('-').Append(j);
            i = j + 1;
        }
        return sb.Length == 0 ? "none" : sb.ToString();
    }

    /// <summary>行幅で分割した範囲表記(show interfaces trunk などで長いときに折り返す)。</summary>
    public List<string> ToChunks(int width)
    {
        var all = ToString();
        var res = new List<string>();
        if (all.Length <= width) { res.Add(all); return res; }
        var sb = new StringBuilder();
        foreach (var tok in all.Split(','))
        {
            if (sb.Length > 0 && sb.Length + 1 + tok.Length > width) { res.Add(sb.ToString() + ","); sb.Clear(); }
            if (sb.Length > 0) sb.Append(',');
            sb.Append(tok);
        }
        if (sb.Length > 0) res.Add(sb.ToString());
        return res;
    }
}
