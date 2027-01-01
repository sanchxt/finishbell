using Vortice.Direct2D1;
using Finishbell.Render;

namespace Finishbell.Services;

/// <summary>The pictures next to what was found: small views of photos, the icons of apps and files. Fetched beside the drawing, and let go after the search.</summary>
sealed class Icons(Hub hub, Func<Gpu?> gpu)
{
    readonly Dictionary<string, ID2D1Bitmap?> _have = []; readonly List<(string Key, string What, int Size, bool Icon)> _want = []; readonly HashSet<string> _asked = []; int _busy, _round;

    /// <returns>None: there is no picture for it. Neither: it is on its way.</returns>
    public (ID2D1Bitmap? Picture, bool None) Get(Found f, int size)
    {
        bool picture = f.Sort != Sort.App && FileList.IsPicture(f.Title); string ext = Path.GetExtension(f.What).ToLowerInvariant(); int px = (int)MathF.Ceiling(size * (gpu()?.Scale ?? 1));
        // All text files look alike, but every program has an icon of its own.
        string key = f.Sort switch { Sort.App => f.What, Sort.Folder => "folder", _ when picture || ext is ".exe" or ".lnk" or ".ico" or ".url" or ".scr" or ".cur" or "" => f.What, _ => ext } + "|" + px; if (_have.TryGetValue(key, out var b)) return (b, b == null);
        lock (_want) { if (_asked.Add(key)) _want.Add((key, f.Sort == Sort.Folder ? Environment.GetFolderPath(Environment.SpecialFolder.System) : f.What, px, !picture)); else return default; if (_busy >= 2) return default; _busy++; } int round = _round; Task.Run(() => Work(round)); return default;
    }
    void Work(int round)
    {
        while (true)
        {
            (string Key, string What, int Size, bool Icon) w; lock (_want) { if (_want.Count == 0) { _busy--; return; } w = _want[^1]; _want.RemoveAt(_want.Count - 1); } // what was asked for last is what is on screen
            (byte[] Pixels, int W, int H)? p = null; try { for (int i = 0; i < 4 && (p = Apps.Picture(w.What, w.Size, w.Icon)) == null; i++) Thread.Sleep(150 * i); } catch (Exception e) { Log.Write("icon: " + e.Message); }
            bool gone = p == null && w.What.Length > 2 && w.What[1] == ':' && !Path.Exists(w.What); hub.Post(() => { if (round != _round) return; if (gone) { lock (_want) _asked.Remove(w.Key); return; } // the next file of its kind may still be there
                ID2D1Bitmap? b = null; if (p is { } x && gpu() is { } g) b = Make(g, x.Pixels, x.W, x.H); _have[w.Key] = b; hub.Touch(); });
        }
    }
    static unsafe ID2D1Bitmap Make(Gpu g, byte[] px, int w, int h)
    {
        for (int i = 0; i < px.Length; i += 4) { byte a = px[i + 3]; if (px[i] > a) px[i] = a; if (px[i + 1] > a) px[i + 1] = a; if (px[i + 2] > a) px[i + 2] = a; }
        fixed (byte* p = px) return g.D2D.CreateBitmap(new Vortice.Mathematics.SizeI(w, h), (nint)p, (uint)w * 4, new BitmapProperties1(new Vortice.DCommon.PixelFormat(Vortice.DXGI.Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied), 96, 96, BitmapOptions.None));
    }
    public void Drop() { _round++; foreach (var b in _have.Values) b?.Dispose(); _have.Clear(); lock (_want) { _want.Clear(); _asked.Clear(); } }
}
