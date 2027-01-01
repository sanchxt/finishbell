using System.Numerics;
using System.Runtime.InteropServices;
using Finishbell.Render;
using Finishbell.Services;
using Vortice.DCommon;
using Vortice.Direct2D1;
using Vortice.DirectWrite;
using Vortice.Mathematics;
using Rect = Vortice.Mathematics.Rect;

namespace Finishbell.Island;

/// <summary>
/// A small card on the desktop with the weather, the time and what comes next. It changes about once a minute, so it has no
/// drawing surface of its own: it is drawn with the island's, and Windows keeps the finished picture.
/// </summary>
sealed class Widget : IDisposable
{
    const string Class = "FinishbellWidget"; const float W = 232, Pad = 18, Round = 24, Near = 14, Gap = 12;
    static readonly Font Big = new(Face.Display, 42, FontWeight.Light), Strong = new(Face.Text, 13.5f, FontWeight.SemiBold), Clock = new(Face.Text, 14.5f, FontWeight.SemiBold), Soft = new(Face.Text, 12.5f), Button = new(Face.Text, 12.5f, FontWeight.SemiBold);
    readonly Host _host; readonly Settings _set; readonly IActions _act; readonly WndProc _proc; readonly nint _inst = Win.GetModuleHandleW(null);
    nint _wnd; Gpu? _g; Ui? _ui; string? _said; bool _shown, _lifted, _ordering, _down, _moved; POINT _from; RECT _at; float _scale = 1;
    readonly List<(Rect Area, string Link)> _links = [];
    public Action? Menu;
    public nint Window => _wnd; public bool Shown => _shown; public RECT At => _at; public string Said => _said ?? "";

    public Widget(Host host, Settings set, IActions act)
    {
        _host = host; _set = set; _act = act; _proc = Proc;
        var c = new WNDCLASSEX { cbSize = Marshal.SizeOf<WNDCLASSEX>(), lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_proc), hInstance = _inst, hCursor = Win.LoadCursorW(0, 32512), lpszClassName = Marshal.StringToHGlobalUni(Class) }; Win.RegisterClassExW(ref c);
    }

    /// <summary>Once a second and after every change of the settings. Draws only when something it says is different.</summary>
    public void Refresh(bool hidden)
    {
        if (!_set.Widget) { Drop(); return; }
        if (hidden) { if (_shown) { _shown = false; Win.ShowWindow(_wnd, 0); } return; }
        if (_down || _host.Gpu is not { } g) return;
        if (_g != g) { _ui?.Dispose(); _ui = new Ui(g); _g = g; _said = null; }
        var (work, scale) = Where(); var sky = Sky; var soon = Soon; var now = DateTime.Now;
        string says = string.Join("|", [scale.ToString(), $"{work.L},{work.T},{work.R},{work.B}", $"{_set.WidgetX},{_set.WidgetY},{_set.WidgetRight},{_set.WidgetBottom}", Timed ? now.ToString("g") : "", sky?.Mark ?? "", sky?.Title ?? "", sky?.Detail ?? "", .. soon.Select(e => e.Title + Calendars.When(e) + e.Join)]);
        if (says == _said && _shown) return;
        if (_wnd == 0)
        {
            _wnd = Win.CreateWindowExW(Win.EX_TOOLWINDOW | Win.EX_NOACTIVATE | Win.EX_LAYERED, Class, "Finishbell widget", Win.WS_POPUP, 0, 0, 1, 1, 0, 0, _inst, 0); if (_wnd == 0) return; Capture();
        }
        try { Draw(g, work, scale); _said = says; } catch (Exception e) when (e is COMException or SharpGen.Runtime.SharpGenException) { Log.Write("widget: " + e.Message); _said = null; return; }
        if (!_shown) { _shown = true; Win.ShowWindow(_wnd, 4); Level(); }
    }

    (string Mark, string Title, string Detail)? Sky => _set.WidgetWeather ? _act.Sky : null;
    IReadOnlyList<Event> Soon => _set.WidgetEvents ? _act.Soon : [];
    /// <summary>The time is also there when there is nothing else to show, so that the card is never empty.</summary>
    bool Timed => _set.WidgetTime || Sky == null && Soon.Count == 0;
    public void Capture() { if (_wnd != 0) Win.SetWindowDisplayAffinity(_wnd, _set.HideFromCapture ? 0x11u : 0); }

    // ---- place ----

    (RECT Work, float Scale) Where()
    {
        var all = Host.Monitors(); var m = all.FirstOrDefault(x => x.I.szDevice == _set.WidgetDisplay); if (m.H == 0) m = all.FirstOrDefault(x => (x.I.dwFlags & 1) != 0); if (m.H == 0) m = all.FirstOrDefault(); return (m.I.rcWork, Host.ScaleOf(m.H));
    }
    /// <summary>Kept as the distance from the nearest corner, so it stays there when the card grows or the screen changes.</summary>
    RECT Place(RECT work, float scale, int w, int h)
    {
        int dx = (int)Math.Round(_set.WidgetX * scale), dy = (int)Math.Round(_set.WidgetY * scale), x = _set.WidgetRight ? work.R - dx - w : work.L + dx, y = _set.WidgetBottom ? work.B - dy - h : work.T + dy;
        x = Math.Max(work.L, Math.Min(x, work.R - w)); y = Math.Max(work.T, Math.Min(y, work.B - h)); return new() { L = x, T = y, R = x + w, B = y + h };
    }
    /// <summary>Let go of at this corner of the screen: it is remembered, and drawn again in case the other monitor has another scale.</summary>
    public void PutAt(int x, int y)
    {
        int w = _at.W, h = _at.H; nint on = Win.MonitorFromPoint(new() { X = x + w / 2, Y = y + h / 2 }, 2); var m = Host.Monitors().FirstOrDefault(i => i.H == on); if (m.H == 0) return;
        (x, y) = Snap(x, y, m.I.rcWork, Host.ScaleOf(m.H)); var r = m.I.rcWork; double k = Host.ScaleOf(m.H); _set.WidgetDisplay = (m.I.dwFlags & 1) != 0 ? "primary" : m.I.szDevice;
        _set.WidgetRight = x + w / 2 > r.L + r.W / 2; _set.WidgetBottom = y + h / 2 > r.T + r.H / 2;
        _set.WidgetX = Math.Round(Math.Max(0, _set.WidgetRight ? r.R - x - w : x - r.L) / k, 1); _set.WidgetY = Math.Round(Math.Max(0, _set.WidgetBottom ? r.B - y - h : y - r.T) / k, 1); _set.Save(); _said = null;
    }
    /// <summary>Close to an edge it takes the same small distance from it every time.</summary>
    (int X, int Y) Snap(int x, int y, RECT r, float k)
    {
        int near = (int)(Near * k), gap = (int)(Gap * k), w = _at.W, h = _at.H; int One(int v, int lo, int hi) => Math.Abs(v - lo) < near ? lo : Math.Abs(v - hi) < near ? hi : v; return (One(x, r.L + gap, r.R - gap - w), One(y, r.T + gap, r.B - gap - h));
    }

    // ---- above or below the other windows ----

    void Order(nint after) { _ordering = true; Win.SetWindowPos(_wnd, after, 0, 0, 0, 0, 0x13); _ordering = false; }
    public void Level() { if (_wnd == 0) return; _lifted = false; if (_set.WidgetOnTop) Order(-1); else { Order(-2); Order(1); } }
    /// <summary>Another window came to the front. "Show desktop" lifts the desktop over everything that is not always on top, so for that time the card has to be.</summary>
    public void Front(nint f)
    {
        if (!_shown || _set.WidgetOnTop || f == 0) return; bool desk = Win.ClassName(f) is "Progman" or "WorkerW";
        if (desk && !_lifted && Below(f)) { _lifted = true; Order(-1); } else if (!desk && _lifted && f != _host.Input) Level();
    }
    bool Below(nint f) { int n = 0; for (nint w = Win.GetWindow(f, 2); w != 0 && n < 2000; w = Win.GetWindow(w, 2), n++) if (w == _wnd) return true; return false; }

    // ---- picture ----

    float Body(Ui? ui)
    {
        float y = 16, end = W - Pad, wide = W - 2 * Pad; var now = DateTime.Now; var sky = Sky; _links.Clear();
        void Rule() { ui?.Line(new(Pad, y + 9), new(end, y + 9), Ui.A(Ui.White, 0.1f), 1); y += 19; }
        if (sky is { } s)
        {
            var t = s.Title.Split("  ", 2); var d = s.Detail.Split("  ·  ", 2);
            if (ui != null) { ui.Text(t[0], new Rect(Pad - 2, y - 6, 130, 54), Big, Ui.White); View.WeatherMark(ui, new(end - 20, y + 21), 19, s.Mark); ui.Text(t[^1], new Rect(Pad, y + 50, wide, 20), Strong, Ui.White); ui.Text(d[0], new Rect(Pad, y + 70, wide, 18), Soft, Ui.Dim); ui.Text(d[^1], new Rect(Pad, y + 88, wide, 18), Soft, Ui.Dim); }
            y += 108;
        }
        if (Timed)
        {
            string at = now.ToString("t"), day = View.Day(now);
            if (sky == null) { ui?.Text(at, new Rect(Pad - 2, y - 6, wide, 54), Big, Ui.White); ui?.Text(day, new Rect(Pad, y + 48, wide, 20), Soft, Ui.Dim); y += 70; }
            else { Rule(); if (ui != null) { float w = ui.Measure(at, Clock).X + 2; ui.Text(at, new Rect(Pad, y, w, 20), Clock, Ui.White); ui.Text(day, new Rect(Pad + w + 10, y, wide - w - 10, 20), Soft, Ui.Dim, Align.Right); } y += 21; }
        }
        bool first = true;
        foreach (var e in Soon)
        {
            if (first && y > 16) Rule(); first = false; float right = end;
            if (e.Join.Length > 0) { var b = new Rect(end - 46, y + 5, 46, 26); right = b.X - 10; _links.Add((b, e.Join)); ui?.Round(b, 13, Ui.A(Ui.White, 0.94f)); ui?.Text("Join", b, Button, Ui.Ink, Align.Center); }
            ui?.Text(e.Title, new Rect(Pad, y, right - Pad, 19), Strong, Ui.White); ui?.Text(Calendars.When(e), new Rect(Pad, y + 18, right - Pad, 18), Soft, Ui.Dim); y += 42;
        }
        return y + (first ? 15 : 9);
    }

    void Draw(Gpu g, RECT work, float scale)
    {
        float high = Body(null); int w = (int)MathF.Ceiling(W * scale), h = (int)MathF.Ceiling(high * scale); var c = g.D2D; var format = new PixelFormat(Vortice.DXGI.Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied);
        using var made = c.CreateBitmap(new SizeI(w, h), 0, 0, new BitmapProperties1(format, 96 * scale, 96 * scale, BitmapOptions.Target)); using var read = c.CreateBitmap(new SizeI(w, h), 0, 0, new BitmapProperties1(format, 96 * scale, 96 * scale, BitmapOptions.CpuRead | BitmapOptions.CannotDraw));
        c.Target = made; c.SetDpi(96 * scale, 96 * scale);
        try
        {
            c.BeginDraw(); c.Transform = Matrix3x2.Identity; c.Clear(new Color4(0, 0, 0, 0)); _ui!.NextFrame();
            _ui.Round(new Rect(0, 0, W, high), Round, Ui.Ink); _ui.RoundLine(new Rect(0.5f, 0.5f, W - 1, high - 1), Round - 0.5f, Ui.A(Ui.White, 0.12f)); Body(_ui); c.EndDraw().CheckError();
        }
        finally { c.Target = null; c.SetDpi(96 * g.Scale, 96 * g.Scale); }
        read.CopyFromBitmap(made); var at = Place(work, scale, w, h); var map = read.Map(MapOptions.Read);
        try { Show(map.Bits, (int)map.Pitch, at); } finally { read.Unmap(); }
        _at = at; _scale = scale;
    }

    unsafe void Show(nint from, int pitch, RECT at)
    {
        int w = at.W, h = at.H; var head = new BITMAPINFOHEADER { Size = 40, Width = w, Height = -h, Planes = 1, Bits = 32 }; nint dc = CreateCompatibleDC(0), dib = CreateDIBSection(0, ref head, 0, out nint to, 0, 0); if (dib == 0) { DeleteDC(dc); return; }
        nint old = SelectObject(dc, dib); for (int y = 0; y < h; y++) Buffer.MemoryCopy((byte*)from + y * pitch, (byte*)to + y * w * 4, w * 4, w * 4);
        var p = new POINT { X = at.L, Y = at.T }; var size = new POINT { X = w, Y = h }; var zero = new POINT(); uint blend = 0x01FF0000; if (!UpdateLayeredWindow(_wnd, 0, ref p, ref size, dc, ref zero, 0, ref blend, 2)) Log.Write("widget: Windows did not take the picture, " + Marshal.GetLastWin32Error());
        SelectObject(dc, old); Win.DeleteObject(dib); DeleteDC(dc);
    }

    // ---- mouse ----

    nint Proc(nint h, uint msg, nint w, nint l)
    {
        try
        {
            switch (msg)
            {
                case Win.WM_MOUSEACTIVATE: return 3;
                case 0x46 when !_ordering: unsafe { ((WINDOWPOS*)l)->Flags |= 4; } break; // nothing but this class moves it up or down
                case Win.WM_LBUTTONDOWN: Win.GetCursorPos(out _from); _down = true; _moved = false; Win.SetCapture(h); return 0;
                case Win.WM_MOUSEMOVE when _down:
                    Win.GetCursorPos(out var p); int dx = p.X - _from.X, dy = p.Y - _from.Y; if (!_moved && Math.Abs(dx) < 5 && Math.Abs(dy) < 5) return 0; _moved = true;
                    nint on = Win.MonitorFromPoint(p, 2); var m = Host.Monitors().FirstOrDefault(i => i.H == on); var (x, y) = m.H == 0 ? (_at.L + dx, _at.T + dy) : Snap(_at.L + dx, _at.T + dy, m.I.rcWork, Host.ScaleOf(m.H)); Win.SetWindowPos(h, 0, x, y, 0, 0, 0x15); return 0;
                case Win.WM_LBUTTONUP when _down:
                    _down = false; Win.ReleaseCapture(); Win.GetCursorPos(out var q); if (_moved) { Win.GetWindowRect(h, out var r); PutAt(r.L, r.T); Refresh(false); return 0; }
                    float cx = (q.X - _at.L) / _scale, cy = (q.Y - _at.T) / _scale; foreach (var (area, link) in _links) if (area.Contains(cx, cy)) { _act.OpenLink(link); break; } return 0;
                case Win.WM_CAPTURECHANGED when _down: _down = false; _said = null; return 0; // taken away in the middle: back to where it was
                case Win.WM_RBUTTONUP: Menu?.Invoke(); return 0;
                case Win.WM_DISPLAYCHANGE or Win.WM_DPICHANGED: _said = null; break;
            }
        }
        catch (Exception e) { Log.Write("widget: " + e); }
        return Win.DefWindowProcW(h, msg, w, l);
    }

    void Drop() { if (_wnd != 0) { Win.DestroyWindow(_wnd); _wnd = 0; } _shown = _lifted = _down = false; _said = null; _ui?.Dispose(); _ui = null; _g = null; }
    public void Dispose() => Drop();

    [StructLayout(LayoutKind.Sequential)] struct BITMAPINFOHEADER { public int Size, Width, Height; public short Planes, Bits; public int Compression, Image, X, Y, Used, Important; }
    [StructLayout(LayoutKind.Sequential)] struct WINDOWPOS { public nint Window, After; public int X, Y, W, H; public uint Flags; }
    [DllImport("gdi32.dll")] static extern nint CreateCompatibleDC(nint dc); [DllImport("gdi32.dll")] static extern bool DeleteDC(nint dc); [DllImport("gdi32.dll")] static extern nint SelectObject(nint dc, nint o);
    [DllImport("gdi32.dll")] static extern nint CreateDIBSection(nint dc, ref BITMAPINFOHEADER i, uint use, out nint bits, nint section, uint offset);
    [DllImport("user32.dll", SetLastError = true)] static extern bool UpdateLayeredWindow(nint h, nint screen, ref POINT at, ref POINT size, nint dc, ref POINT from, uint key, ref uint blend, uint flags);
}
