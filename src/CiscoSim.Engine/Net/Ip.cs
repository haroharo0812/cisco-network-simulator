using System.Globalization;

namespace CiscoSim.Engine;

/// <summary>IPv4 アドレス(32 ビット値)。</summary>
public readonly struct Ip : IComparable<Ip>, IEquatable<Ip>
{
    public readonly uint V;
    public Ip(uint v) { V = v; }
    public static readonly Ip Zero = new(0);
    public static readonly Ip Broadcast = new(0xFFFFFFFF);

    public static bool TryParse(string s, out Ip ip)
    {
        ip = Zero;
        if (string.IsNullOrEmpty(s)) return false;
        var parts = s.Split('.');
        if (parts.Length != 4) return false;
        uint v = 0;
        foreach (var p in parts)
        {
            if (p.Length == 0 || p.Length > 3 || !p.All(char.IsAsciiDigit)) return false;
            int n = int.Parse(p, CultureInfo.InvariantCulture);
            if (n > 255) return false;
            v = (v << 8) | (uint)n;
        }
        ip = new Ip(v);
        return true;
    }

    public static Ip Parse(string s) => TryParse(s, out var ip) ? ip : throw new FormatException("bad ip: " + s);

    /// <summary>入力の先頭から、IP アドレスとしてまだ正しい文字数(IOS のキャレット位置の計算用)。</summary>
    public static int ValidPrefixLength(string s)
    {
        int dots = 0, digits = 0, val = 0;
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (char.IsAsciiDigit(c))
            {
                if (digits == 3) return i;
                val = val * 10 + (c - '0');
                if (val > 255) return i;
                digits++;
            }
            else if (c == '.')
            {
                if (digits == 0 || dots == 3) return i;
                dots++; digits = 0; val = 0;
            }
            else return i;
        }
        return s.Length;
    }

    public override string ToString() => $"{V >> 24}.{(V >> 16) & 255}.{(V >> 8) & 255}.{V & 255}";
    public int CompareTo(Ip o) => V.CompareTo(o.V);
    public bool Equals(Ip o) => V == o.V;
    public override bool Equals(object obj) => obj is Ip o && o.V == V;
    public override int GetHashCode() => (int)V;
    public static bool operator ==(Ip a, Ip b) => a.V == b.V;
    public static bool operator !=(Ip a, Ip b) => a.V != b.V;
    public static bool operator <(Ip a, Ip b) => a.V < b.V;
    public static bool operator >(Ip a, Ip b) => a.V > b.V;
    public static bool operator <=(Ip a, Ip b) => a.V <= b.V;
    public static bool operator >=(Ip a, Ip b) => a.V >= b.V;
    public Ip Add(long n) => new((uint)(V + n));
    public bool IsZero => V == 0;
    public bool IsMulticast => (V >> 28) == 0xE;
    public bool IsLoopbackRange => (V >> 24) == 127;

    // ----- マスク -----
    public static Ip MaskFromLen(int len) => new(len <= 0 ? 0u : len >= 32 ? 0xFFFFFFFFu : 0xFFFFFFFFu << (32 - len));
    /// <summary>連続したマスクならビット数、不連続なら -1。</summary>
    public int MaskLen()
    {
        uint m = V;
        int len = 0;
        while (len < 32 && (m & 0x80000000u) != 0) { len++; m <<= 1; }
        return m == 0 ? len : -1;
    }
    public Ip Invert() => new(~V);
    /// <summary>クラスフル境界(A/B/C)のマスク長。</summary>
    public int ClassfulLen() => (V >> 31) == 0 ? 8 : (V >> 30) == 2 ? 16 : (V >> 29) == 6 ? 24 : 32;
}

/// <summary>IPv4 プレフィックス(ネットワーク/長さ)。</summary>
public readonly struct Pfx : IEquatable<Pfx>, IComparable<Pfx>
{
    public readonly Ip Net;
    public readonly int Len;
    public Pfx(Ip ip, int len) { Len = Math.Clamp(len, 0, 32); Net = new Ip(ip.V & Ip.MaskFromLen(Len).V); }
    public static Pfx FromMask(Ip ip, Ip mask) => new(ip, Math.Max(0, mask.MaskLen()));
    public static readonly Pfx Default = new(Ip.Zero, 0);
    public Ip Mask => Ip.MaskFromLen(Len);
    public Ip Wildcard => Mask.Invert();
    public Ip BroadcastAddr => new(Net.V | ~Mask.V);
    public bool Contains(Ip ip) => (ip.V & Mask.V) == Net.V;
    public bool Contains(Pfx p) => p.Len >= Len && Contains(p.Net);
    public bool IsDefault => Len == 0;
    public override string ToString() => $"{Net}/{Len}";
    public bool Equals(Pfx o) => o.Net == Net && o.Len == Len;
    public override bool Equals(object obj) => obj is Pfx o && Equals(o);
    public override int GetHashCode() => HashCode.Combine(Net.V, Len);
    public static bool operator ==(Pfx a, Pfx b) => a.Equals(b);
    public static bool operator !=(Pfx a, Pfx b) => !a.Equals(b);
    public int CompareTo(Pfx o) => Net.V != o.Net.V ? Net.V.CompareTo(o.Net.V) : Len.CompareTo(o.Len);

    public static bool TryParse(string s, out Pfx p)
    {
        p = default;
        int i = s.IndexOf('/');
        if (i < 0) return false;
        if (!Ip.TryParse(s[..i], out var ip)) return false;
        if (!int.TryParse(s[(i + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var len) || len > 32) return false;
        p = new Pfx(ip, len);
        return true;
    }
}

/// <summary>ワイルドカード付きアドレス(ACL・OSPF network 文)。</summary>
public readonly struct WildAddr
{
    public readonly Ip Addr;
    public readonly Ip Wild;
    public WildAddr(Ip addr, Ip wild) { Wild = wild; Addr = new Ip(addr.V & ~wild.V); }
    public static readonly WildAddr Any = new(Ip.Zero, Ip.Broadcast);
    public static WildAddr Host(Ip ip) => new(ip, Ip.Zero);
    public bool Matches(Ip ip) => (ip.V & ~Wild.V) == Addr.V;
    public bool IsAny => Wild.V == 0xFFFFFFFF;
    public bool IsHost => Wild.V == 0;
}

/// <summary>MAC アドレス(48 ビット)。</summary>
public readonly struct Mac : IEquatable<Mac>, IComparable<Mac>
{
    public readonly ulong V;
    public Mac(ulong v) { V = v & 0xFFFFFFFFFFFFUL; }
    public static readonly Mac Zero = new(0);
    public static readonly Mac Bcast = new(0xFFFFFFFFFFFFUL);
    /// <summary>Cisco 形式 aaaa.bbbb.cccc。</summary>
    public override string ToString() => $"{(V >> 32) & 0xFFFF:x4}.{(V >> 16) & 0xFFFF:x4}.{V & 0xFFFF:x4}";
    /// <summary>Windows 形式 AA-BB-CC-DD-EE-FF。</summary>
    public string ToWindows() { var v = V; return string.Join("-", Enumerable.Range(0, 6).Select(i => ((v >> (40 - 8 * i)) & 0xFF).ToString("X2"))); }
    /// <summary>コロン区切り小文字(NX-OS の一部・LLDP)。</summary>
    public string ToColon() { var v = V; return string.Join(":", Enumerable.Range(0, 6).Select(i => ((v >> (40 - 8 * i)) & 0xFF).ToString("x2"))); }
    public Mac Add(long n) => new((ulong)((long)V + n));
    public static bool TryParse(string s, out Mac m)
    {
        m = Zero;
        var t = s.Replace(".", "").Replace(":", "").Replace("-", "");
        if (t.Length != 12 || !t.All(Uri.IsHexDigit)) return false;
        if (s.Contains('.') && !(s.Length == 14 && s[4] == '.' && s[9] == '.')) return false;
        m = new Mac(ulong.Parse(t, NumberStyles.HexNumber, CultureInfo.InvariantCulture));
        return true;
    }
    public bool Equals(Mac o) => o.V == V;
    public override bool Equals(object obj) => obj is Mac o && o.V == V;
    public override int GetHashCode() => V.GetHashCode();
    public int CompareTo(Mac o) => V.CompareTo(o.V);
    public static bool operator ==(Mac a, Mac b) => a.V == b.V;
    public static bool operator !=(Mac a, Mac b) => a.V != b.V;
}
