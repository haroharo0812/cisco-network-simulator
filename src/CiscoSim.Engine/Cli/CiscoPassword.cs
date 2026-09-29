using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace CiscoSim.Engine;

/// <summary>
/// Cisco のパスワード形式。type 7(可逆な難読化)、type 5(MD5-crypt)、type 8(PBKDF2-SHA256)、type 9(scrypt)。
/// 実機と同じアルゴリズムで計算するので、実機の設定に書かれたハッシュでもログインを確かめられる。
/// </summary>
public static class CiscoPassword
{
    const string Type7Key = "dsfd;kfoA,.iyewrkldJKDHSUBsgvca69834ncxv9873254k;fg87";
    const string Itoa64 = "./0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz";
    static readonly Random Rng = new();

    // ----- type 7 -----
    public static string Encode7(string plain, int? seed = null)
    {
        int s = seed ?? Rng.Next(0, 16);
        var sb = new StringBuilder(s.ToString("D2"));
        for (int i = 0; i < plain.Length; i++) sb.Append(((byte)(plain[i] ^ Type7Key[(s + i) % Type7Key.Length])).ToString("X2"));
        return sb.ToString();
    }

    public static string Decode7(string enc)
    {
        if (enc.Length < 4 || enc.Length % 2 != 0 || !int.TryParse(enc[..2], out var s)) return null;
        var sb = new StringBuilder();
        for (int i = 2, k = 0; i < enc.Length; i += 2, k++)
        {
            if (!byte.TryParse(enc.AsSpan(i, 2), System.Globalization.NumberStyles.HexNumber, null, out var b)) return null;
            sb.Append((char)(b ^ Type7Key[(s + k) % Type7Key.Length]));
        }
        return sb.ToString();
    }

    // ----- 共通 -----
    static string RandomSalt(int n)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < n; i++) sb.Append(Itoa64[Rng.Next(64)]);
        return sb.ToString();
    }

    /// <summary>Cisco 流の base64(./0-9A-Za-z、標準のビット順、パディングなし)。</summary>
    static string B64(byte[] data)
    {
        var sb = new StringBuilder();
        int i = 0;
        for (; i + 2 < data.Length; i += 3)
        {
            int v = data[i] << 16 | data[i + 1] << 8 | data[i + 2];
            sb.Append(Itoa64[v >> 18 & 63]).Append(Itoa64[v >> 12 & 63]).Append(Itoa64[v >> 6 & 63]).Append(Itoa64[v & 63]);
        }
        int rem = data.Length - i;
        if (rem == 1) { int v = data[i] << 16; sb.Append(Itoa64[v >> 18 & 63]).Append(Itoa64[v >> 12 & 63]); }
        else if (rem == 2) { int v = data[i] << 16 | data[i + 1] << 8; sb.Append(Itoa64[v >> 18 & 63]).Append(Itoa64[v >> 12 & 63]).Append(Itoa64[v >> 6 & 63]); }
        return sb.ToString();
    }

    // ----- type 8 -----
    public static string Hash8(string plain, string salt = null)
    {
        salt ??= RandomSalt(14);
        var dk = Rfc2898DeriveBytes.Pbkdf2(Encoding.ASCII.GetBytes(plain), Encoding.ASCII.GetBytes(salt), 20000, HashAlgorithmName.SHA256, 32);
        return "$8$" + salt + "$" + B64(dk);
    }

    // ----- type 9 -----
    public static string Hash9(string plain, string salt = null)
    {
        salt ??= RandomSalt(14);
        var dk = Scrypt(Encoding.ASCII.GetBytes(plain), Encoding.ASCII.GetBytes(salt), 16384, 1, 1, 32);
        return "$9$" + salt + "$" + B64(dk);
    }

    // ----- type 5 -----
    public static string Hash5(string plain, string salt = null)
    {
        salt ??= RandomSalt(4);
        return Md5Crypt(plain, salt);
    }

    // ----- ASA の pbkdf2($sha512$反復回数$ソルト$値、Base64)-----
    /// <summary>ASA 9.7 以降のパスワード形式(PBKDF2-HMAC-SHA512、5000 回、ソルト 16 バイト、値 16 バイト)。</summary>
    public static string AsaPbkdf2(string plain, byte[] salt = null, int iter = 5000)
    {
        salt ??= RandomNumberGenerator.GetBytes(16);
        var dk = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(plain), salt, iter, HashAlgorithmName.SHA512, 16);
        return $"$sha512${iter}${Convert.ToBase64String(salt)}${Convert.ToBase64String(dk)}";
    }

    public static bool VerifyAsaPbkdf2(string stored, string plain)
    {
        var p = stored.Split('$');
        if (p.Length != 5 || p[1] != "sha512" || !int.TryParse(p[2], out var iter)) return false;
        return AsaPbkdf2(plain, Convert.FromBase64String(p[3]), iter) == stored;
    }

    /// <summary>入力された平文が、保存されている値(種類つき)と一致するか。</summary>
    public static bool Verify(string type, string stored, string plain)
    {
        if (stored == null) return false;
        try
        {
            switch (type)
            {
                case "0": case null: return stored == plain;
                case "7": return Decode7(stored) == plain;
                case "5":
                {
                    var parts = stored.Split('$');
                    if (stored.StartsWith("$5$")) return VerifySha256Crypt(stored, plain);   // NX-OS の password 5(SHA-256 crypt)
                    return parts.Length >= 4 && Md5Crypt(plain, parts[2]) == stored;
                }
                case "pbkdf2": return VerifyAsaPbkdf2(stored, plain);
                case "8": return Hash8(plain, stored.Split('$')[2]) == stored;
                case "9": return Hash9(plain, stored.Split('$')[2]) == stored;
            }
        }
        catch { }
        return false;
    }

    // ===== scrypt(RFC 7914)=====
    public static byte[] Scrypt(byte[] password, byte[] salt, int n, int r, int p, int dkLen)
    {
        int blockSize = 128 * r;
        var b = Rfc2898DeriveBytes.Pbkdf2(password, salt, 1, HashAlgorithmName.SHA256, p * blockSize);
        var xy = new uint[64 * r];
        var v = new uint[32 * r * n];
        for (int i = 0; i < p; i++) RoMix(b, i * blockSize, r, n, v, xy);
        return Rfc2898DeriveBytes.Pbkdf2(password, b, 1, HashAlgorithmName.SHA256, dkLen);
    }

    static void RoMix(byte[] b, int off, int r, int n, uint[] v, uint[] xy)
    {
        int words = 32 * r;
        var x = new uint[words];
        for (int i = 0; i < words; i++) x[i] = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(off + i * 4));
        for (int i = 0; i < n; i++)
        {
            Array.Copy(x, 0, v, i * words, words);
            BlockMix(x, r, xy);
        }
        for (int i = 0; i < n; i++)
        {
            int j = (int)(x[(2 * r - 1) * 16] & (uint)(n - 1));
            for (int k = 0; k < words; k++) x[k] ^= v[j * words + k];
            BlockMix(x, r, xy);
        }
        for (int i = 0; i < words; i++) BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(off + i * 4), x[i]);
    }

    static void BlockMix(uint[] b, int r, uint[] y)
    {
        var x = new uint[16];
        Array.Copy(b, (2 * r - 1) * 16, x, 0, 16);
        for (int i = 0; i < 2 * r; i++)
        {
            for (int k = 0; k < 16; k++) x[k] ^= b[i * 16 + k];
            Salsa208(x);
            Array.Copy(x, 0, y, i * 16, 16);
        }
        for (int i = 0; i < r; i++) Array.Copy(y, (2 * i) * 16, b, i * 16, 16);
        for (int i = 0; i < r; i++) Array.Copy(y, (2 * i + 1) * 16, b, (r + i) * 16, 16);
    }

    static uint R(uint a, int b) => (a << b) | (a >> (32 - b));

    static void Salsa208(uint[] b)
    {
        var x = (uint[])b.Clone();
        for (int i = 0; i < 8; i += 2)
        {
            x[4] ^= R(x[0] + x[12], 7); x[8] ^= R(x[4] + x[0], 9);
            x[12] ^= R(x[8] + x[4], 13); x[0] ^= R(x[12] + x[8], 18);
            x[9] ^= R(x[5] + x[1], 7); x[13] ^= R(x[9] + x[5], 9);
            x[1] ^= R(x[13] + x[9], 13); x[5] ^= R(x[1] + x[13], 18);
            x[14] ^= R(x[10] + x[6], 7); x[2] ^= R(x[14] + x[10], 9);
            x[6] ^= R(x[2] + x[14], 13); x[10] ^= R(x[6] + x[2], 18);
            x[3] ^= R(x[15] + x[11], 7); x[7] ^= R(x[3] + x[15], 9);
            x[11] ^= R(x[7] + x[3], 13); x[15] ^= R(x[11] + x[7], 18);
            x[1] ^= R(x[0] + x[3], 7); x[2] ^= R(x[1] + x[0], 9);
            x[3] ^= R(x[2] + x[1], 13); x[0] ^= R(x[3] + x[2], 18);
            x[6] ^= R(x[5] + x[4], 7); x[7] ^= R(x[6] + x[5], 9);
            x[4] ^= R(x[7] + x[6], 13); x[5] ^= R(x[4] + x[7], 18);
            x[11] ^= R(x[10] + x[9], 7); x[8] ^= R(x[11] + x[10], 9);
            x[9] ^= R(x[8] + x[11], 13); x[10] ^= R(x[9] + x[8], 18);
            x[12] ^= R(x[15] + x[14], 7); x[13] ^= R(x[12] + x[15], 9);
            x[14] ^= R(x[13] + x[12], 13); x[15] ^= R(x[14] + x[13], 18);
        }
        for (int i = 0; i < 16; i++) b[i] += x[i];
    }

    // ===== SHA-256-crypt($5$、NX-OS の password 5)=====
    public static string Sha256Crypt(string pw, string salt, int rounds = 5000)
    {
        var p = Encoding.UTF8.GetBytes(pw);
        var s = Encoding.UTF8.GetBytes(salt.Length > 16 ? salt[..16] : salt);
        byte[] H(IEnumerable<byte> data) => SHA256.HashData(data.ToArray());
        var b = H(p.Concat(s).Concat(p));
        var a = new List<byte>(); a.AddRange(p); a.AddRange(s);
        int n;
        for (n = p.Length; n > 32; n -= 32) a.AddRange(b);
        a.AddRange(b.Take(n));
        for (n = p.Length; n > 0; n >>= 1) a.AddRange((n & 1) != 0 ? b : p);
        var aDig = H(a);
        var dp = H(Enumerable.Repeat(p, p.Length).SelectMany(x => x));
        var pSeq = new List<byte>();
        for (n = p.Length; n > 32; n -= 32) pSeq.AddRange(dp);
        pSeq.AddRange(dp.Take(n));
        var ds = H(Enumerable.Repeat(s, 16 + aDig[0]).SelectMany(x => x));
        var sSeq = ds.Take(s.Length).ToArray();
        var c = aDig;
        var pArr = pSeq.ToArray();
        for (int i = 0; i < rounds; i++)
        {
            var ctx = new List<byte>();
            ctx.AddRange((i & 1) != 0 ? pArr : c);
            if (i % 3 != 0) ctx.AddRange(sSeq);
            if (i % 7 != 0) ctx.AddRange(pArr);
            ctx.AddRange((i & 1) != 0 ? c : pArr);
            c = H(ctx);
        }
        var sb = new StringBuilder("$5$");
        if (rounds != 5000) sb.Append($"rounds={rounds}$");
        sb.Append(Encoding.UTF8.GetString(s)).Append('$');
        void B64(int b2, int b1, int b0, int cnt) { int w = (b2 << 16) | (b1 << 8) | b0; while (cnt-- > 0) { sb.Append(Itoa64[w & 0x3f]); w >>= 6; } }
        B64(c[0], c[10], c[20], 4); B64(c[21], c[1], c[11], 4); B64(c[12], c[22], c[2], 4); B64(c[3], c[13], c[23], 4);
        B64(c[24], c[4], c[14], 4); B64(c[15], c[25], c[5], 4); B64(c[6], c[16], c[26], 4); B64(c[27], c[7], c[17], 4);
        B64(c[18], c[28], c[8], 4); B64(c[9], c[19], c[29], 4); B64(0, c[31], c[30], 3);
        return sb.ToString();
    }

    public static bool VerifySha256Crypt(string stored, string pw)
    {
        var parts = stored.Split('$');
        if (parts.Length < 4 || parts[1] != "5") return false;
        return Sha256Crypt(pw, parts[2]) == stored;
    }

    // ===== MD5-crypt($1$)=====
    public static string Md5Crypt(string pw, string salt)
    {
        var p = Encoding.UTF8.GetBytes(pw);
        var s = Encoding.ASCII.GetBytes(salt.Length > 8 ? salt[..8] : salt);
        var magic = Encoding.ASCII.GetBytes("$1$");
        byte[] alt;
        using (var md = MD5.Create()) alt = md.ComputeHash(p.Concat(s).Concat(p).ToArray());
        var ctx = new List<byte>();
        ctx.AddRange(p); ctx.AddRange(magic); ctx.AddRange(s);
        for (int pl = p.Length; pl > 0; pl -= 16) ctx.AddRange(alt.Take(Math.Min(16, pl)));
        for (int i = p.Length; i != 0; i >>= 1) ctx.Add((i & 1) != 0 ? (byte)0 : p.Length > 0 ? p[0] : (byte)0);
        byte[] fin = MD5.HashData(ctx.ToArray());
        for (int i = 0; i < 1000; i++)
        {
            var c = new List<byte>();
            if ((i & 1) != 0) c.AddRange(p); else c.AddRange(fin);
            if (i % 3 != 0) c.AddRange(s);
            if (i % 7 != 0) c.AddRange(p);
            if ((i & 1) != 0) c.AddRange(fin); else c.AddRange(p);
            fin = MD5.HashData(c.ToArray());
        }
        var sb = new StringBuilder("$1$").Append(Encoding.ASCII.GetString(s)).Append('$');
        void To64(int v, int n) { while (n-- > 0) { sb.Append(Itoa64[v & 0x3f]); v >>= 6; } }
        To64(fin[0] << 16 | fin[6] << 8 | fin[12], 4);
        To64(fin[1] << 16 | fin[7] << 8 | fin[13], 4);
        To64(fin[2] << 16 | fin[8] << 8 | fin[14], 4);
        To64(fin[3] << 16 | fin[9] << 8 | fin[15], 4);
        To64(fin[4] << 16 | fin[10] << 8 | fin[5], 4);
        To64(fin[11], 2);
        return sb.ToString();
    }
}
