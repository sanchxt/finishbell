using System.Text;

namespace Finishbell.Render;

/// <summary>QR codes, made here so that a secret link is never handed to anyone. The same maker as in Settings: bytes, error correction M, versions 1 to 10.</summary>
static class Qr
{
    static readonly int[] Ecc = [0, 10, 16, 26, 18, 24, 16, 18, 22, 22, 26], Blocks = [0, 1, 1, 1, 2, 2, 4, 4, 4, 5, 5], Raw = [0, 26, 44, 70, 100, 134, 172, 196, 242, 292, 346], Align = [0, 0, 18, 22, 26, 30, 34, 22, 24, 26, 28];

    /// <summary>Which squares are dark, by row and column and without the white edge, or null when the text is too long.</summary>
    public static bool[,]? Make(string text)
    {
        var data = Encoding.UTF8.GetBytes(text); int Room(int v) => Raw[v] - Ecc[v] * Blocks[v]; int v = 1; while (v <= 10 && data.Length + (v < 10 ? 2 : 3) > Room(v)) v++; if (v > 10) return null; int n = 17 + 4 * v, ecc = Ecc[v], blocks = Blocks[v], raw = Raw[v];
        var bits = new List<int>(); void Put(int x, int c) { for (int i = c - 1; i >= 0; i--) bits.Add(x >> i & 1); } Put(4, 4); Put(data.Length, v < 10 ? 8 : 16); foreach (var b in data) Put(b, 8); Put(0, Math.Min(4, Room(v) * 8 - bits.Count)); while (bits.Count % 8 != 0) bits.Add(0); for (int p = 0xEC; bits.Count < Room(v) * 8; p ^= 0xEC ^ 0x11) Put(p, 8);
        var bytes = bits.Chunk(8).Select(c => c.Aggregate(0, (a, b) => a << 1 | b)).ToArray(); static int Mul(int a, int b) { int r = 0; for (int i = 7; i >= 0; i--) { r = r << 1 ^ (r >> 7) * 0x11D; r ^= (b >> i & 1) * a; } return r; }
        var gen = new int[ecc]; gen[ecc - 1] = 1; for (int i = 0, root = 1; i < ecc; i++, root = Mul(root, 2)) for (int j = 0; j < ecc; j++) { gen[j] = Mul(gen[j], root); if (j + 1 < ecc) gen[j] ^= gen[j + 1]; }
        int small = blocks - raw % blocks, len = raw / blocks - ecc; var parts = new List<(int[] D, int[] E)>(); for (int i = 0, k = 0; i < blocks; i++) { int take = len + (i >= small ? 1 : 0); var d = bytes[k..(k + take)]; k += take; var e = new int[ecc]; foreach (int b in d) { int f = b ^ e[0]; Array.Copy(e, 1, e, 0, ecc - 1); e[ecc - 1] = 0; for (int j = 0; j < ecc; j++) e[j] ^= Mul(gen[j], f); } parts.Add((d, e)); }
        var o = new List<int>(); for (int i = 0; i <= len; i++) foreach (var (d, _) in parts) if (i < d.Length) o.Add(d[i]); for (int i = 0; i < ecc; i++) foreach (var (_, e) in parts) o.Add(e[i]);

        var m = new bool[n, n]; var held = new bool[n, n]; void Set(int x, int y, bool on) { if (x >= 0 && y >= 0 && x < n && y < n) { m[y, x] = on; held[y, x] = true; } }
        for (int i = 0; i < n; i++) { Set(6, i, i % 2 == 0); Set(i, 6, i % 2 == 0); }
        foreach (var (cx, cy) in new[] { (3, 3), (n - 4, 3), (3, n - 4) }) for (int y = -4; y <= 4; y++) for (int x = -4; x <= 4; x++) { int d = Math.Max(Math.Abs(x), Math.Abs(y)); Set(cx + x, cy + y, d != 2 && d != 4); }
        int[] at = v == 1 ? [] : v < 7 ? [6, Align[v]] : [6, Align[v], n - 7]; foreach (int a in at) foreach (int b in at) if (!(a == 6 && b == 6 || a == 6 && b == n - 7 || a == n - 7 && b == 6)) for (int y = -2; y <= 2; y++) for (int x = -2; x <= 2; x++) Set(a + x, b + y, Math.Max(Math.Abs(x), Math.Abs(y)) != 1);
        void Format(int mask) { int r = mask; for (int i = 0; i < 10; i++) r = r << 1 ^ (r >> 9) * 0x537; int f = (mask << 10 | r) ^ 0x5412; bool B(int i) => (f >> i & 1) != 0; for (int i = 0; i < 6; i++) Set(8, i, B(i)); Set(8, 7, B(6)); Set(8, 8, B(7)); Set(7, 8, B(8)); for (int i = 9; i < 15; i++) Set(14 - i, 8, B(i)); for (int i = 0; i < 8; i++) Set(n - 1 - i, 8, B(i)); for (int i = 8; i < 15; i++) Set(8, n - 15 + i, B(i)); Set(8, n - 8, true); }
        Format(0); if (v > 6) { int r = v; for (int i = 0; i < 12; i++) r = r << 1 ^ (r >> 11) * 0x1F25; int f = v << 12 | r; for (int i = 0; i < 18; i++) { int a = n - 11 + i % 3, b = i / 3; Set(a, b, (f >> i & 1) != 0); Set(b, a, (f >> i & 1) != 0); } }
        int q = 0; for (int right = n - 1; right > 0; right -= 2) { if (right == 6) right = 5; for (int t = 0; t < n; t++) for (int j = 0; j < 2; j++) { int x = right - j, y = (right + 1 & 2) == 0 ? n - 1 - t : t; if (!held[y, x] && q < o.Count * 8) { m[y, x] = (o[q >> 3] >> 7 - (q & 7) & 1) != 0; q++; } } }

        bool Masks(int k, int x, int y) => k switch { 0 => (x + y) % 2, 1 => y % 2, 2 => x % 3, 3 => (x + y) % 3, 4 => (x / 3 + y / 2) % 2, 5 => x * y % 2 + x * y % 3, 6 => (x * y % 2 + x * y % 3) % 2, _ => ((x + y) % 2 + x * y % 3) % 2 } == 0;
        void Flip(int k) { for (int y = 0; y < n; y++) for (int x = 0; x < n; x++) if (!held[y, x] && Masks(k, x, y)) m[y, x] = !m[y, x]; }
        int Ugly()
        {
            int s = 0, dark = 0; void Line(Func<int, bool> get) { int run = 0, h = 0; bool? last = null; for (int i = 0; i < n; i++) { bool c = get(i); if (c == last) run++; else { last = c; run = 1; } if (run == 5) s += 3; else if (run > 5) s++; h = (h << 1 | (c ? 1 : 0)) & 0x7FF; if (i >= 10 && h is 0x5D0 or 0x05D) s += 40; } }
            for (int a = 0; a < n; a++) { Line(i => m[a, i]); Line(i => m[i, a]); } for (int y = 0; y < n; y++) for (int x = 0; x < n; x++) { if (m[y, x]) dark++; if (x + 1 < n && y + 1 < n && m[y, x] == m[y, x + 1] && m[y, x] == m[y + 1, x] && m[y, x] == m[y + 1, x + 1]) s += 3; } return s + (int)(Math.Abs(dark / (double)(n * n) - .5) * 20) * 10;
        }
        int best = 0, low = int.MaxValue; for (int k = 0; k < 8; k++) { Flip(k); Format(k); int s = Ugly(); if (s < low) { low = s; best = k; } Flip(k); } Flip(best); Format(best); return m;
    }
}
