using Vortice.Direct2D1;
using Vortice.Mathematics;
using Vortice.WIC;
using Finishbell.Render;
using BitmapInterpolationMode = Vortice.WIC.BitmapInterpolationMode;
using PixelFormat = Vortice.WIC.PixelFormat;

namespace Finishbell.Services;

/// <summary>Album art and render previews, decoded at display size so a 4K frame costs almost nothing to keep.</summary>
sealed class Images(Func<Gpu?> gpu)
{
    ID2D1Bitmap? _art; int _artV = -1; public Color4 Tint = Ui.White;
    readonly Dictionary<string, (ID2D1Bitmap? B, DateTime Stamp)> _files = [];

    public void Drop() { _art?.Dispose(); _art = null; _artV = -1; foreach (var f in _files.Values) f.B?.Dispose(); _files.Clear(); }

    public ID2D1Bitmap? Art(MediaState m)
    {
        if (m.ArtVersion == _artV) return _art;
        _artV = m.ArtVersion; _art?.Dispose(); _art = null; Tint = Ui.White;
        if (m.Art is { } b) try { using var ms = new MemoryStream(b); (_art, var px) = Decode(ms, 160, true); if (px != null) Tint = Dominant(px); } catch (Exception e) { Log.Write("art: " + e.Message); }
        return _art;
    }

    public ID2D1Bitmap? File(string path)
    {
        try
        {
            var stamp = System.IO.File.GetLastWriteTimeUtc(path);
            if (_files.TryGetValue(path, out var f) && f.Stamp == stamp) return f.B;
            if (!System.IO.File.Exists(path)) return null;
            ID2D1Bitmap? bmp;
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            { var mem = new MemoryStream(); fs.CopyTo(mem); mem.Position = 0; (bmp, _) = Decode(mem, 720, false); }
            foreach (var o in _files.Values) o.B?.Dispose(); _files.Clear(); // only the latest frame is ever shown
            _files[path] = (bmp, stamp); return bmp;
        }
        catch (Exception e)
        {
            if (!_files.ContainsKey(path)) { Log.Write("preview: " + e.Message); _files[path] = (null, System.IO.File.GetLastWriteTimeUtc(path)); }
            return _files[path].B;
        }
    }

    (ID2D1Bitmap?, byte[]?) Decode(Stream s, uint max, bool pixels)
    {
        if (gpu() is not { } g) return (null, null);
        using var dec = g.Wic.CreateDecoderFromStream(s, DecodeOptions.CacheOnLoad); using var frame = dec.GetFrame(0);
        var size = frame.Size; double k = Math.Min(1, Math.Max(max / (double)size.Width, max / (double)size.Height));
        using var sc = g.Wic.CreateBitmapScaler(); sc.Initialize(frame, (uint)Math.Max(1, size.Width * k), (uint)Math.Max(1, size.Height * k), BitmapInterpolationMode.Fant);
        using var conv = g.Wic.CreateFormatConverter(); conv.Initialize(sc, PixelFormat.Format32bppPBGRA, BitmapDitherType.None, null, 0, BitmapPaletteType.Custom);
        var bmp = g.D2D.CreateBitmapFromWicBitmap(conv); byte[]? px = null;
        if (pixels)
        {
            using var tiny = g.Wic.CreateBitmapScaler(); tiny.Initialize(conv, 20, 20, BitmapInterpolationMode.Fant);
            px = new byte[20 * 20 * 4]; tiny.CopyPixels(80, px);
        }
        return (bmp, px);
    }

    /// <summary>The most colourful tone in the artwork, lifted until it reads on black.</summary>
    static Color4 Dominant(byte[] px)
    {
        double r = 0, g = 0, b = 0, w = 0;
        for (int i = 0; i < px.Length; i += 4)
        {
            double B = px[i] / 255.0, G = px[i + 1] / 255.0, R = px[i + 2] / 255.0, mx = Math.Max(R, Math.Max(G, B)), mn = Math.Min(R, Math.Min(G, B));
            double sat = mx <= 0 ? 0 : (mx - mn) / mx, k = sat * sat * mx + 0.002; r += R * k; g += G * k; b += B * k; w += k;
        }
        r /= w; g /= w; b /= w; double m = Math.Max(r, Math.Max(g, b)); if (m < 0.04) return Ui.White;
        r /= m; g /= m; b /= m; double lum = 0.3 * r + 0.59 * g + 0.11 * b, t = Math.Clamp((0.62 - lum) / 0.62, 0, 0.6);
        return new((float)(r + (1 - r) * t), (float)(g + (1 - g) * t), (float)(b + (1 - b) * t), 1);
    }
}
