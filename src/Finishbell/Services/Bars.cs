using System.Runtime.InteropServices;

namespace Finishbell.Services;

/// <summary>
/// Some programs show how far they are only as a bar they draw themselves, with nothing Windows or a screen reader can ask for.
/// Windows keeps a picture of every window, covered or not, so the bar is measured in that: how much of it is filled.
/// Only windows of the program being watched are looked at, and the picture is gone as soon as it is measured.
/// </summary>
static class Bars
{
    /// <summary>How full the bar in one of this program's small windows is, from 0 to 1, or null when there is none to see.</summary>
    public static double? InDialog(uint pid)
    {
        double? found = null;
        Win.EnumWindows((h, _) =>
        {
            Win.GetWindowThreadProcessId(h, out uint p); if (p != pid || !Win.IsWindowVisible(h) || IsHungAppWindow(h)) return true;
            Win.GetWindowRect(h, out var r); if (r.W is < 200 or > 1400 || r.H is < 60 or > 700) return true;
            if (Shot(h, r.W, r.H) is { } px && Measure(px, r.W, r.H, 0, r.H, 0.45) is { } v) { found = v; return false; }
            return true;
        }, 0);
        return found;
    }

    static uint[]? Shot(nint h, int w, int hh)
    {
        nint dc = CreateCompatibleDC(0); if (dc == 0) return null;
        var head = new Head { Size = 40, W = w, H = -hh, Planes = 1, Bits = 32 }; nint bmp = CreateDIBSection(dc, ref head, 0, out nint bits, 0, 0); if (bmp == 0) { DeleteDC(dc); return null; }
        nint old = SelectObject(dc, bmp);
        try { if (!PrintWindow(h, dc, 2)) return null; var px = new uint[w * hh]; unsafe { new ReadOnlySpan<uint>((void*)bits, px.Length).CopyTo(px); } return px; }
        finally { SelectObject(dc, old); DeleteObject(bmp); DeleteDC(dc); }
    }

    /// <summary>A bar is a few rows high: a coloured stretch, then a grey one, together much wider than anything else on those rows.</summary>
    public static double? Measure(uint[] px, int w, int h, int from, int to, double wide)
    {
        int same = 0, lastEdge = -1, lastL = -1, lastR = -1; double? best = null; int bestRows = 0;
        for (int y = Math.Max(2, from); y < Math.Min(h - 2, to); y++)
        {
            int row = y * w, l = -1, edge = -1, r = -1; bool hit = false;
            for (int x = 2; x < w - 2 && !hit;)
            {
                uint c = px[row + x]; int e = x + 1; while (e < w - 2 && Near(px[row + e], c)) e++;
                bool fill = Colour(c); if (!fill && !Track(c)) { x = e; continue; }
                if (!fill) { if (e - x >= w * wide && e - x < w * 0.97 && Edge(px, row, x, c) && Edge(px, row, e, c)) { (l, edge, r, hit) = (x, x, e, true); } x = e; continue; }
                // The two halves may have a few blended pixels between them.
                int s = e, end = e; while (s < Math.Min(w - 2, e + 5) && !(Track(px[row + s]) && Near(px[row + s], px[row + Math.Min(w - 3, s + 4)]))) s++;
                if (s < e + 5 && s < w - 2) { uint t = px[row + s]; end = s; while (end < w - 2 && Near(px[row + end], t)) end++; if (end - s < 5) end = e; }
                if (end - x >= w * wide && end - x < w * 0.97) (l, edge, r, hit) = (x, end == e ? e : (e + s) / 2, end, true);
                x = Math.Max(end, e);
            }
            if (hit && Math.Abs(edge - lastEdge) <= 3 && Math.Abs(l - lastL) <= 4 && Math.Abs(r - lastR) <= 4) same++; else same = hit ? 1 : 0;
            (lastEdge, lastL, lastR) = (edge, l, r);
            if (same is >= 3 and <= 24 && same > bestRows) { bestRows = same; best = (edge - l) / (double)(r - l); } else if (same > 24) { best = null; bestRows = 0; }
        }
        return best;
    }
    static bool Near(uint a, uint b) => Math.Abs((int)(a & 255) - (int)(b & 255)) < 14 && Math.Abs((int)(a >> 8 & 255) - (int)(b >> 8 & 255)) < 14 && Math.Abs((int)(a >> 16 & 255) - (int)(b >> 16 & 255)) < 14;
    static (int Max, int Min) Span(uint c) { int r = (int)(c >> 16 & 255), g = (int)(c >> 8 & 255), b = (int)(c & 255); return (Math.Max(r, Math.Max(g, b)), Math.Min(r, Math.Min(g, b))); }
    static bool Colour(uint c) { var (hi, lo) = Span(c); return hi > 110 && hi - lo > 60; }
    static bool Track(uint c) { var (hi, lo) = Span(c); return hi - lo < 16 && hi is > 45 and < 215; }
    static bool Edge(uint[] px, int row, int x, uint c) => !Near(px[row + Math.Max(0, x - 6)], c) || !Near(px[row + x + 5 < px.Length ? row + x + 5 : row + x], c);

    [StructLayout(LayoutKind.Sequential)] struct Head { public int Size, W, H; public short Planes, Bits; public int Compression, Image, X, Y, Used, Important; }
    [DllImport("user32.dll")] static extern bool PrintWindow(nint h, nint dc, uint flags);
    [DllImport("user32.dll")] static extern bool IsHungAppWindow(nint h);
    [DllImport("gdi32.dll")] static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] static extern nint CreateDIBSection(nint dc, ref Head h, uint usage, out nint bits, nint section, uint offset);
    [DllImport("gdi32.dll")] static extern nint SelectObject(nint dc, nint o);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(nint o);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(nint dc);
}
