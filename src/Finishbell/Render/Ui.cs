using System.Numerics;
using Vortice.Direct2D1;
using Vortice.Direct2D1.Effects;
using Vortice.DirectWrite;
using Vortice.Mathematics;
using Rect = Vortice.Mathematics.Rect;

namespace Finishbell.Render;

enum Face { Text, Display, Mono, Icon }
readonly record struct Font(Face Face, float Size, FontWeight Weight = FontWeight.Normal);
enum Align { Left, Center, Right }

/// <summary>A clickable area recorded while drawing, so hit-testing always matches what is on screen.</summary>
readonly record struct Hit(string Id, Rect Area, Action Click, Action<float>? Scrub = null);

/// <summary>Small immediate-mode drawing layer over Direct2D. All units are device-independent pixels.</summary>
sealed class Ui
{
    public readonly Gpu G;
    readonly ID2D1DeviceContext _c;
    readonly ID2D1SolidColorBrush _brush;
    readonly GaussianBlur _blur;
    readonly ID2D1StrokeStyle _round;
    readonly Dictionary<Font, IDWriteTextFormat> _formats = [];
    readonly Dictionary<(string, Font, int, int, Align, bool), (IDWriteTextLayout L, long Used)> _layouts = [];
    readonly Dictionary<Face, string> _families = [];
    long _tick;

    public readonly List<Hit> Hits = [];
    /// <summary>False while a view is entering or leaving, so nothing half-visible can be clicked.</summary>
    public bool Live;
    public string? Hover, Pressed;
    readonly Dictionary<string, Spring> _hover = [];

    public static readonly Color4 White = new(1, 1, 1, 1);
    public static readonly Color4 Dim = new(1, 1, 1, 0.58f);
    public static readonly Color4 Faint = new(1, 1, 1, 0.36f);
    public static readonly Color4 Fill = new(1, 1, 1, 0.11f);
    // One palette: white at four strengths on black. Colour belongs to content (artwork, rendered frames);
    // the single exception is failure.
    public static readonly Color4 Red = Rgb(0xFF6B66), Ink = Rgb(0x0B0B0C);

    public static Color4 Rgb(uint v, float a = 1) => new(((v >> 16) & 255) / 255f, ((v >> 8) & 255) / 255f, (v & 255) / 255f, a);
    public static Color4 A(Color4 c, float a) => new(c.R, c.G, c.B, c.A * a);
    public static Color4 Mix(Color4 a, Color4 b, float t) => new(a.R + (b.R - a.R) * t, a.G + (b.G - a.G) * t, a.B + (b.B - a.B) * t, a.A + (b.A - a.A) * t);

    public Ui(Gpu g)
    {
        G = g; _c = g.D2D;
        _brush = _c.CreateSolidColorBrush(White);
        _blur = new GaussianBlur(_c) { BorderMode = BorderMode.Soft, Optimization = GaussianBlurOptimization.Speed };
        _round = g.Factory.CreateStrokeStyle(new StrokeStyleProperties { StartCap = CapStyle.Round, EndCap = CapStyle.Round, LineJoin = LineJoin.Round });
        _families[Face.Text] = Pick("Segoe UI Variable Text", "Segoe UI");
        _families[Face.Display] = Pick("Segoe UI Variable Display", "Segoe UI");
        _families[Face.Mono] = Pick("Cascadia Mono", "Consolas");
        _families[Face.Icon] = Pick("Segoe Fluent Icons", "Segoe MDL2 Assets");
    }

    string Pick(string a, string b)
    {
        using var fonts = G.DWrite.GetSystemFontCollection(false);
        return fonts.FindFamilyName(a, out _) ? a : b;
    }

    IDWriteTextFormat Format(Font f)
    {
        if (_formats.TryGetValue(f, out var t)) return t;
        t = G.DWrite.CreateTextFormat(_families[f.Face], f.Weight, FontStyle.Normal, FontStretch.Normal, f.Size);
        return _formats[f] = t;
    }

    IDWriteTextLayout Layout(string s, Font f, float w, float h, Align a, bool wrap)
    {
        // Titles from web pages can carry line breaks, often invisible ones at the end. In a single line they would push the text off centre.
        if (!wrap) s = OneLine(s);
        var key = (s, f, (int)MathF.Round(w * 4), (int)MathF.Round(h * 4), a, wrap);
        if (_layouts.TryGetValue(key, out var e)) { _layouts[key] = (e.L, _tick); return e.L; }
        var fmt = Format(f);
        var l = G.DWrite.CreateTextLayout(s, fmt, MathF.Max(w, 0), MathF.Max(h, 0));
        l.TextAlignment = a switch { Align.Center => TextAlignment.Center, Align.Right => TextAlignment.Trailing, _ => TextAlignment.Leading };
        if (wrap) l.WordWrapping = f.Face == Face.Mono ? WordWrapping.EmergencyBreak : WordWrapping.Wrap;
        else
        {
            l.WordWrapping = WordWrapping.NoWrap;
            l.ParagraphAlignment = ParagraphAlignment.Center;
        }
        if (f.Face != Face.Icon && f.Face != Face.Mono)
        {
            using var sign = G.DWrite.CreateEllipsisTrimmingSign(fmt);
            l.SetTrimming(new Trimming { Granularity = TrimmingGranularity.Character }, sign);
        }
        _layouts[key] = (l, _tick);
        return l;
    }

    static string OneLine(string s)
    {
        static bool Break(char c) => char.IsControl(c) || c is '\u2028' or '\u2029';
        foreach (char c in s) if (Break(c)) return string.Join(' ', new string([.. s.Select(x => Break(x) ? ' ' : x)]).Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return s;
    }

    /// <summary>Called once per frame; drops text layouts that have not been used lately.</summary>
    public void NextFrame()
    {
        _tick++; Hits.Clear();
        if (_layouts.Count > 160)
            foreach (var k in _layouts.Where(e => e.Value.Used < _tick - 30).Select(e => e.Key).ToList()) { _layouts[k].L.Dispose(); _layouts.Remove(k); }
    }

    public Vector2 Measure(string s, Font f, float maxW = 4000, bool wrap = false)
    {
        var m = Layout(s, f, maxW, 4000, Align.Left, wrap).Metrics;
        return new(MathF.Ceiling(m.WidthIncludingTrailingWhitespace), MathF.Ceiling(m.Height));
    }

    ID2D1SolidColorBrush B(Color4 c) { _brush.Color = c; return _brush; }

    public void Text(string s, Rect r, Font f, Color4 c, Align a = Align.Left, bool wrap = false)
    {
        if (s.Length == 0 || r.Width <= 0) return;
        _c.DrawTextLayout(new Vector2(r.X, r.Y), Layout(s, f, r.Width, r.Height, a, wrap), B(c), DrawTextOptions.Clip | DrawTextOptions.EnableColorFont);
    }

    /// <summary>Wrapped text scrolled inside a clip.</summary>
    public void ScrollText(string s, Rect r, Font f, Color4 c, float scroll)
    {
        _c.PushAxisAlignedClip(r, AntialiasMode.PerPrimitive);
        _c.DrawTextLayout(new Vector2(r.X, r.Y - scroll), Layout(s, f, r.Width, 4000, Align.Left, true), B(c), DrawTextOptions.None);
        _c.PopAxisAlignedClip();
    }

    public void Icon(string glyph, Vector2 centre, float size, Color4 c)
        => Text(glyph, new Rect(centre.X - size, centre.Y - size, size * 2, size * 2), new Font(Face.Icon, size), c, Align.Center);

    public void Round(Rect r, float radius, Color4 c) => _c.FillRoundedRectangle(new RoundedRectangle(ToRaw(r), radius, radius), B(c));
    /// <summary>Sharp edges, for things a camera has to read.</summary>
    public void Box(Rect r, Color4 c) { _c.AntialiasMode = AntialiasMode.Aliased; _c.FillRectangle(ToRaw(r), B(c)); _c.AntialiasMode = AntialiasMode.PerPrimitive; }
    public void RoundLine(Rect r, float radius, Color4 c, float w = 1) => _c.DrawRoundedRectangle(new RoundedRectangle(ToRaw(r), radius, radius), B(c), w);
    public void Circle(Vector2 p, float r, Color4 c) => _c.FillEllipse(new Ellipse(p, r, r), B(c));
    public void CircleLine(Vector2 p, float r, Color4 c, float w) => _c.DrawEllipse(new Ellipse(p, r, r), B(c), w);
    public void Line(Vector2 a, Vector2 b, Color4 c, float w) => _c.DrawLine(a, b, B(c), w, _round);
    static System.Drawing.RectangleF ToRaw(Rect r) => new(r.X, r.Y, r.Width, r.Height);

    public void Path(ReadOnlySpan<Vector2> pts, Color4 c, bool closed = true, float stroke = 0)
    {
        using var g = G.Factory.CreatePathGeometry();
        using (var s = g.Open())
        {
            s.BeginFigure(pts[0], closed ? FigureBegin.Filled : FigureBegin.Hollow);
            for (int i = 1; i < pts.Length; i++) s.AddLine(pts[i]);
            s.EndFigure(closed ? FigureEnd.Closed : FigureEnd.Open); s.Close();
        }
        if (closed) _c.FillGeometry(g, B(c));
        if (stroke > 0) _c.DrawGeometry(g, B(c), stroke, _round);
    }

    public void Arc(Vector2 p, float r, float from, float sweep, Color4 c, float w)
    {
        if (sweep <= 0.001f) return;
        if (sweep >= MathF.Tau - 0.01f) { CircleLine(p, r, c, w); return; }
        using var g = G.Factory.CreatePathGeometry();
        using (var s = g.Open())
        {
            Vector2 At(float a) => p + new Vector2(MathF.Cos(a), MathF.Sin(a)) * r;
            s.BeginFigure(At(from), FigureBegin.Hollow);
            s.AddArc(new ArcSegment { Point = At(from + sweep), Size = new Size(r, r), SweepDirection = SweepDirection.Clockwise, ArcSize = sweep > MathF.PI ? ArcSize.Large : ArcSize.Small });
            s.EndFigure(FigureEnd.Open); s.Close();
        }
        _c.DrawGeometry(g, B(c), w, _round);
    }

    public void Ring(Vector2 p, float r, float w, float progress, Color4 c)
    {
        CircleLine(p, r, A(c, 0.25f), w);
        Arc(p, r, -MathF.PI / 2, Math.Clamp(progress, 0, 1) * MathF.Tau, c, w);
    }

    /// <summary>Draws an image filling the rectangle (centre crop) with rounded corners.</summary>
    public void Image(ID2D1Bitmap b, Rect r, float radius, float opacity = 1)
    {
        var s = b.Size;
        float k = MathF.Max(r.Width / s.Width, r.Height / s.Height);
        using var br = _c.CreateBitmapBrush(b, new BitmapBrushProperties1 { ExtendModeX = ExtendMode.Clamp, ExtendModeY = ExtendMode.Clamp, InterpolationMode = InterpolationMode.HighQualityCubic }, new BrushProperties(opacity,
            Matrix3x2.CreateScale(k) * Matrix3x2.CreateTranslation(r.X + (r.Width - s.Width * k) / 2, r.Y + (r.Height - s.Height * k) / 2)));
        _c.FillRoundedRectangle(new RoundedRectangle(ToRaw(r), radius, radius), br);
    }

    /// <summary>
    /// Draws a group with an entrance or exit applied: blurred, slightly smaller and transparent when absent,
    /// sharp when fully present. Skips the extra pass entirely once settled.
    /// </summary>
    public void Layer(float presence, Vector2 pivot, float fromScale, float blur, Action draw)
    {
        presence = Math.Clamp(presence, 0, 1.2f);
        if (presence < 0.01f) return;
        if (presence > 0.995f && presence < 1.005f) { draw(); return; }
        var saved = _c.Transform; var target = _c.Target;
        using var list = _c.CreateCommandList();
        _c.Target = list; _c.Transform = Matrix3x2.Identity;
        draw();
        list.Close(); _c.Target = target;
        float op = Math.Clamp(presence, 0, 1); op = op * op * (3 - 2 * op);
        _c.Transform = Matrix3x2.CreateScale(fromScale + (1 - fromScale) * presence, pivot) * saved;
        float dev = MathF.Max(0, 1 - presence) * blur;
        _c.PushLayer(new LayerParameters1 { ContentBounds = new System.Drawing.RectangleF(-1e5f, -1e5f, 2e5f, 2e5f), MaskTransform = Matrix3x2.Identity, Opacity = op, MaskAntialiasMode = AntialiasMode.Aliased }, null!);
        if (dev > 0.3f) { _blur.SetInput(0, list, true); _blur.StandardDeviation = dev; _c.DrawImage(_blur); _blur.SetInput(0, null, true); }
        else _c.DrawImage(list);
        _c.PopLayer();
        _c.Transform = saved;
    }

    public void Offset(float x, float y, Action draw) { var t = _c.Transform; _c.Transform = Matrix3x2.CreateTranslation(x, y) * t; draw(); _c.Transform = t; }
    public void ScaleAt(float s, Vector2 p, Action draw) { var t = _c.Transform; _c.Transform = Matrix3x2.CreateScale(s, p) * t; draw(); _c.Transform = t; }
    public void Rotate(float rad, Vector2 p, Action draw) { var t = _c.Transform; _c.Transform = Matrix3x2.CreateRotation(rad, p) * t; draw(); _c.Transform = t; }

    /// <summary>Registers a clickable area and returns how hovered it is (0 to 1, animated).</summary>
    public float Area(string id, Rect r, Action click, Action<float>? scrub = null)
    {
        if (Live)
        {
            var m = _c.Transform; // translate-only in live views
            Hits.Add(new Hit(id, new Rect(r.X + m.M31, r.Y + m.M32, r.Width, r.Height), click, scrub));
        }
        if (!_hover.TryGetValue(id, out var s)) s = new Spring(0, 0.22, 1);
        s.Target = Hover == id ? (Pressed == id ? 1.6 : 1) : 0;
        _hover[id] = s;
        return s;
    }

    public bool StepHover(double dt)
    {
        bool moving = false;
        foreach (var k in _hover.Keys.ToList())
        {
            var s = _hover[k];
            if (s.Step(dt)) moving = true;
            else if (s.Target == 0) { _hover.Remove(k); continue; }
            _hover[k] = s;
        }
        return moving;
    }

    public void IconButton(string id, string glyph, Vector2 c, float size, Action click, float hit = 18, Color4? colour = null)
    {
        float h = Area(id, new Rect(c.X - hit, c.Y - hit, hit * 2, hit * 2), click);
        if (h > 0.01f) Circle(c, hit * (0.9f + 0.1f * MathF.Min(h, 1)), A(White, 0.12f * MathF.Min(h, 1)));
        ScaleAt(1 - MathF.Max(0, h - 1) * 0.16f, c, () => Icon(glyph, c, size, colour ?? White));
    }

    /// <param name="ready">Below 1 the button is inert and shows its colour filling in from the left.</param>
    public void Button(string id, string label, Rect r, bool primary, Action click, float ready = 1)
    {
        float h = ready >= 1 ? Area(id, r, click) : 0, hov = MathF.Min(h, 1);
        ScaleAt(1 - MathF.Max(0, h - 1) * 0.045f, new Vector2(r.X + r.Width / 2, r.Y + r.Height / 2), () =>
        {
            var f = new Font(Face.Text, 13, FontWeight.SemiBold); float rad = r.Height / 2;
            if (!primary) { Round(r, rad, A(White, 0.11f + 0.06f * hov)); Text(label, r, f, A(White, 0.92f), Align.Center); return; }
            Round(r, rad, A(White, ready >= 1 ? 0.94f + 0.06f * hov : 0.11f));
            if (ready >= 1) { Text(label, r, f, Ink, Align.Center); return; }
            Text(label, r, f, A(White, 0.4f), Align.Center);
            if (ready <= 0) return;
            _c.PushAxisAlignedClip(new Rect(r.X, r.Y, r.Width * ready, r.Height), AntialiasMode.PerPrimitive);
            Round(r, rad, A(White, 0.94f)); Text(label, r, f, Ink, Align.Center);
            _c.PopAxisAlignedClip();
        });
    }

    public void Dispose()
    {
        foreach (var l in _layouts.Values) l.L.Dispose();
        foreach (var f in _formats.Values) f.Dispose();
        _blur.Dispose(); _brush.Dispose(); _round.Dispose();
    }
}
