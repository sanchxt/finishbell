using System.Numerics;
using Finishbell.Render;
using Finishbell.Services;
using Vortice.DirectWrite;
using Vortice.Mathematics;
using Rect = Vortice.Mathematics.Rect;

namespace Finishbell.Island;

/// <summary>The card when there is nothing to wait on: the time, the day, and what comes next. Every part can be switched off.</summary>
sealed partial class View
{
    static readonly Font ClockFont = new(Face.Display, 34, FontWeight.Light);
    const float LineH = 46;
    bool Faced => set.HomeClock || set.HomeDate;
    float HeadH => !Faced ? 48 : 12 + (set.HomeClock ? 44 : 8) + (set.HomeDate ? 20 : 0) + 8;
    int HomeLines => (act.Sky != null ? 1 : 0) + act.Soon.Count;

    Vector2 HomeSize()
    {
        float h = HeadH + HomeLines * LineH + (HomeLines > 0 ? 4 : 0) + (set.HomeTimers ? 42 : 0) + (set.HomeScenes ? 42 : 0) + (set.Send ? 42 : 0);
        return new(344, h + (hub.Shown().Any() ? Math.Min(2, hub.Shown().Count()) * 54 : 0) + 12);
    }

    void IdleCard(Rect r)
    {
        float y = r.Y + 12, right = r.X + r.Width, x = r.X + 20; var now = DateTime.Now;
        _ui.IconButton("menu", "\uE713", new(right - 30, r.Y + 26), 14, act.Menu, 15, Ui.Dim); if (set.Search) _ui.IconButton("search", "\uE721", new(right - 62, r.Y + 26), 14, act.Search, 15, Ui.Dim);
        if (set.HomeBattery && act.Battery is { } b) Battery(new(right - (set.Search ? 90 : 56), r.Y + 26), b.Plugged, b.Percent);
        if (!Faced) _ui.Text("Nothing to wait on", new Rect(x, r.Y + 14, 200, 22), TitleFont, Ui.White);
        if (set.HomeClock) { _ui.Text(now.ToString("t"), new Rect(x - 1, y - 2, 200, 46), ClockFont, Ui.White); y += 44; } else if (Faced) y += 2;
        if (set.HomeDate) _ui.Text(Day(now), new Rect(x, y, set.HomeClock ? r.Width - 40 : 210, 22), set.HomeClock ? BodyFont : TitleFont, set.HomeClock ? Ui.Dim : Ui.White);
        y = r.Y + HeadH;

        if (act.Sky is { } sky) { HomeLine("sky", r, y, sky.Title, sky.Detail, "", () => act.OpenLink("https://open-meteo.com/")); WeatherMark(_ui, new(x + 12, y + 23), 11, sky.Mark); y += LineH; }
        int n = 0; foreach (var e in act.Soon)
        {
            string id = "event" + n++; HomeLine(id, r, y, e.Title, Calendars.When(e), e.Join.Length > 0 ? "Join" : "", e.Join.Length > 0 ? () => act.OpenLink(e.Join) : null);
            _ui.Icon(e.Join.Length > 0 ? "\uE714" : "\uE787", new(x + 12, y + 23), 15, Ui.White); y += LineH;
        }
        if (n > 0 || act.Sky != null) y += 4;

        if (set.HomeTimers)
        {
            int[] mins = [5, 10, 25]; float w = (r.Width - 40 - 16) / 3, bx = x;
            foreach (int m in mins) { _ui.Button("t" + m, $"{m} min", new Rect(bx, y, w, 34), false, () => { hub.StartTimer(TimeSpan.FromMinutes(m)); }); bx += w + 8; } y += 42;
        }
        if (set.HomeScenes)
        {
            // The scene that is open can be closed, the others opened, and there is always room to save another.
            var names = act.SceneNames; string? open = act.SceneNow; var l = new List<(string Id, string Label, Action Do)>(); float bx = x;
            if (open != null) l.Add(("sclose", "Close " + open, act.SceneClose)); foreach (var s in names.Where(s => s != open).Take(open != null ? 1 : 2)) l.Add(("scene:" + s, s, () => act.SceneOpen(s)));
            l.Add(("ssave", l.Count == 0 ? "Save these windows as a scene" : "Save scene", act.SceneSave)); float w = (r.Width - 40 - 8 * (l.Count - 1)) / l.Count;
            foreach (var (id, label, go) in l) { _ui.Button(id, Fit(label, w - 18), new Rect(bx, y, w, 34), false, go); bx += w + 8; } y += 42;
        }
        if (set.Send) { _ui.Button("phone", "Send to or from your phone", new Rect(x, y, r.Width - 40, 34), false, () => act.Sender.Start()); y += 42; }
        foreach (var s in hub.Shown().Take(2)) { SessionRow(s, new Rect(r.X + 8, y, r.Width - 16, 54)); y += 54; }
    }

    const float StripH = 38;
    /// <summary>The weather would never be seen by someone who always has an agent or music in the island, so it also gets a thin line below those. Not below a question or a list that wants an answer.</summary>
    bool Stripped(Kind k) => set.WeatherBusy && act.Sky != null && k is (Kind.Agents or Kind.Media or Kind.Job or Kind.Timer);
    void Strip(Rect r)
    {
        if (act.Sky is not { } sky) return; float x = r.X + Pad, end = r.X + r.Width - Pad, y = r.Y + 9; _ui.Line(new(x, r.Y), new(end, r.Y), Ui.A(Ui.White, 0.09f), 1);
        string t = DateTime.Now.ToString("t"); float w = _ui.Measure(t, CompactDim).X + 2; WeatherMark(_ui, new(x + 12, y + 10), 9, sky.Mark);
        _ui.Text(sky.Title, new Rect(x + 34, y, end - w - 12 - x - 34, 20), CompactFont, Ui.White); _ui.Text(t, new Rect(end - w, y, w, 20), CompactDim, Ui.Dim, Align.Right);
    }

    /// <summary>The day the way this country writes it, without the year: everyone knows which one it is.</summary>
    internal static string Day(DateTime d)
    {
        var c = System.Globalization.CultureInfo.CurrentCulture.DateTimeFormat; string md = d.ToString("m"); string w = c.GetDayName(d.DayOfWeek); return w.Length == 0 ? md : $"{char.ToUpper(w[0])}{w[1..]}, {md}";
    }

    void HomeLine(string id, Rect r, float y, string title, string detail, string button, Action? go)
    {
        var a = new Rect(r.X + 8, y, r.Width - 16, LineH); float x = r.X + 54, end = r.X + r.Width - Pad, h = go == null ? 0 : _ui.Area("home:" + id, a, go); if (h > 0.01f) _ui.Round(a, 16, Ui.A(Ui.White, 0.07f * MathF.Min(1, h)));
        if (button.Length > 0) { float w = _ui.Measure(button, ButtonFont).X + 26; var b = new Rect(end - w, y + 9, w, 28); _ui.Round(b, 14, Ui.A(Ui.White, 0.94f)); _ui.Text(button, b, ButtonFont, Ui.Ink, Align.Center); end -= w + 12; }
        _ui.Text(title, new Rect(x, y + 4, end - x, 20), CompactFont, Ui.White); _ui.Text(detail, new Rect(x, y + 22, end - x, 18), new Font(Face.Text, 12), Ui.Dim);
    }

    /// <summary>A small battery, drawn with its right end at the given point and the percentage before it.</summary>
    void Battery(Vector2 end, bool plugged, int percent)
    {
        var b = new Rect(end.X - 24, end.Y - 5.5f, 21, 11); BatteryMark(b, plugged, percent); string t = $"{percent}%"; float w = _ui.Measure(t, CompactDim).X;
        _ui.Text(t, new Rect(b.X - 8 - w, end.Y - 10, w + 2, 20), CompactDim, Ui.Dim, Align.Right);
    }
    void BatteryMark(Rect b, bool plugged, int percent)
    {
        float k = b.Height / 11; _ui.RoundLine(b, 3.4f * k, Ui.A(Ui.White, 0.5f), 1.1f * k); _ui.Round(new Rect(b.X + b.Width + 1.3f * k, b.Y + b.Height * 0.32f, 1.7f * k, b.Height * 0.36f), 0.8f * k, Ui.A(Ui.White, 0.5f));
        float full = b.Width - 4 * k; _ui.Round(new Rect(b.X + 2 * k, b.Y + 2 * k, MathF.Max(2 * k, full * Math.Clamp(percent, 0, 100) / 100f), b.Height - 4 * k), 1.7f * k, Ui.White);
        if (!plugged) return; var c = new Vector2(b.X + b.Width / 2, b.Y + b.Height / 2); Vector2[] bolt = [c + new Vector2(1.6f, -6.4f) * k, c + new Vector2(-3.6f, 1) * k, c + new Vector2(-0.3f, 1) * k, c + new Vector2(-1.6f, 6.4f) * k, c + new Vector2(3.6f, -1) * k, c + new Vector2(0.3f, -1) * k];
        _ui.Path(bolt, Ui.Ink, true, 2.6f * k); _ui.Path(bolt, Ui.White);
    }

    internal static void WeatherMark(Ui ui, Vector2 c, float r, string mark)
    {
        void Sun(Vector2 o, float s) { ui.Circle(o, s * 0.46f, Ui.White); for (int i = 0; i < 8; i++) { float a = i * MathF.Tau / 8; var d = new Vector2(MathF.Cos(a), MathF.Sin(a)); ui.Line(o + d * s * 0.72f, o + d * s * 0.95f, Ui.White, s * 0.16f); } }
        void Cloud(Vector2 o, float s, float edge = 0)
        {
            var col = edge > 0 ? Ui.Ink : Ui.White; ui.Circle(o + new Vector2(-0.42f, 0.12f) * s, s * 0.36f + edge, col); ui.Circle(o + new Vector2(0.06f, -0.16f) * s, s * 0.48f + edge, col); ui.Circle(o + new Vector2(0.52f, 0.14f) * s, s * 0.34f + edge, col);
            ui.Round(new Rect(o.X - 0.78f * s - edge, o.Y + 0.02f * s - edge, 1.64f * s + 2 * edge, 0.46f * s + 2 * edge), 0.23f * s + edge, col);
        }
        void Fall(int n, Action<Vector2> one) { for (int i = 0; i < n; i++) one(c + new Vector2((i - (n - 1) / 2f) * 0.5f, 0.68f) * r); }
        var up = c + new Vector2(0, -0.2f) * r;
        switch (mark)
        {
            case "sun": Sun(c, r); break;
            case "moon": ui.Circle(c, r * 0.78f, Ui.White); ui.Circle(c + new Vector2(0.42f, -0.3f) * r, r * 0.68f, Ui.Ink); break;
            case "part": Sun(c + new Vector2(0.3f, -0.34f) * r, r * 0.74f); Cloud(c + new Vector2(-0.12f, 0.26f) * r, r * 0.86f, 2); Cloud(c + new Vector2(-0.12f, 0.26f) * r, r * 0.86f); break;
            case "fog": for (int i = 0; i < 4; i++) { float w = i is 1 or 2 ? 0.9f : 0.6f; ui.Line(c + new Vector2(-w, -0.6f + i * 0.4f) * r, c + new Vector2(w, -0.6f + i * 0.4f) * r, Ui.White, r * 0.17f); } break;
            case "rain": Cloud(up, r); Fall(3, p => ui.Line(p + new Vector2(0.08f, -0.14f) * r, p + new Vector2(-0.1f, 0.24f) * r, Ui.White, r * 0.15f)); break;
            case "snow": Cloud(up, r); Fall(3, p => ui.Circle(p + new Vector2(0, 0.06f) * r, r * 0.12f, Ui.White)); break;
            case "storm": Cloud(up, r); ui.Path([c + new Vector2(0.2f, 0.34f) * r, c + new Vector2(-0.24f, 0.78f) * r, c + new Vector2(0.02f, 0.78f) * r, c + new Vector2(-0.12f, 1.14f) * r, c + new Vector2(0.34f, 0.64f) * r, c + new Vector2(0.08f, 0.64f) * r], Ui.White); break;
            default: Cloud(c, r); break;
        }
    }
}
