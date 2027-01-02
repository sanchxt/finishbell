using System.Numerics;
using Finishbell.Render;
using Finishbell.Services;
using Vortice.DirectWrite;
using Vortice.Mathematics;
using Rect = Vortice.Mathematics.Rect;

namespace Finishbell.Island;

sealed partial class View
{
    const float RowH = 46, Pad = 20;
    static readonly Font CompactFont = new(Face.Text, 13, FontWeight.SemiBold);
    static readonly Font CompactDim = new(Face.Text, 12.5f);
    static readonly Font TitleFont = new(Face.Text, 14.5f, FontWeight.SemiBold);
    static readonly Font BodyFont = new(Face.Text, 12.5f);
    static readonly Font SmallFont = new(Face.Text, 11.5f);
    static readonly Font CodeFont = new(Face.Mono, 12.5f, FontWeight.SemiLight);
    static readonly Font NumberFont = new(Face.Display, 25, FontWeight.Normal);

    // ---- compact ----

    static (string Left, string Right) PillText(Slot s, Hub hub)
    {
        switch (s.Ref)
        {
            case Job j:
                if (j.Phase != Phase.Running) return (j.Title, "");
                return (j.Title, j.Remaining is { } r ? Fmt.Left(r) : j.Progress is { } p ? Fmt.Pct(p) : Fmt.Took(j.Elapsed));
            case CountDown t: return (t.Rang ? "Time's up" : t.Title == "Timer" ? "" : t.Title, t.Rang ? "" : Fmt.Clock(t.Left + TimeSpan.FromSeconds(0.999)));
            case Request q: return ($"{q.Session.AgentName} needs you", "");
            case Notice n: return (n.Title, "");
        }
        if (s.Kind == Kind.Agents)
        {
            var l = hub.Shown().ToList();
            if (l.FirstOrDefault(x => x.State == AgentState.Waiting) is { } w) return ($"{w.AgentName} is waiting", "");
            int n = l.Count(x => x.State == AgentState.Working);
            if (n > 1) return ($"{n} agents working", "");
            if (n == 1) { var a = l.First(x => x.State == AgentState.Working); return (a.Project, ""); }
            if (l.FirstOrDefault(x => !x.Seen) is { } d) return (d.Project, "");
            return ("Agents", "");
        }
        if (s.Ref is Send.Link k) return (k.Phone == null ? "Waiting for your phone" : "Phone connected", "");
        if (s.Kind == Kind.Away) return ("While you were away", hub.Missed.Count.ToString());
        return ("", "");
    }

    float PillWidth(Slot s)
    {
        if (s.Kind == Kind.Media) return Sung(s) is { } line ? Math.Clamp(38 + _ui.Measure(line, CompactFont).X + 48, 116, 420) : 116;
        var (l, r) = PillText(s, hub);
        float lw = l.Length == 0 ? 0 : MathF.Min(_ui.Measure(l, CompactFont).X, 150);
        // Widths snap to steps so a ticking clock does not make the pill breathe.
        float rw = r.Length == 0 ? 26 : MathF.Ceiling(_ui.Measure(r, CompactDim).X / 8) * 8 + 4;
        return MathF.Max(104, 38 + lw + 12 + rw + 14);
    }

    /// <summary>The line being sung, when it belongs in the closed pill.</summary>
    string? Sung(Slot s) => set is { Lyrics: true, LyricsPill: true } && s.Ref is MediaState { Playing: true, Lyrics: { } l } m && m.Line is >= 0 and var i && l[i].Text.Length > 0 ? l[i].Text : null;
    int _line = -1; double _lineAt;

    void Pill(Slot s, Rect r)
    {
        var mid = r.Y + r.Height / 2;
        if (s.Kind == Kind.Media && Sung(s) is { } line) _ui.Text(line, new Rect(r.X + 38, r.Y, r.Width - 38 - 44, r.Height), CompactFont, Ui.A(Ui.White, (float)Math.Clamp((Now - _lineAt) / 0.25, 0, 1)));
        if (s.Kind == Kind.Media) { Bars(new(r.X + r.Width - 26, mid), 14, act.Tint, s.Ref is MediaState { Playing: true }); return; }
        var (l, t) = PillText(s, hub);
        float x = r.X + 38, right = r.X + r.Width - 14;
        if (t.Length > 0) { float w = _ui.Measure(t, CompactDim).X; _ui.Text(t, new Rect(right - w - 2, r.Y, w + 4, r.Height), CompactDim, Ui.Dim, Align.Right); right -= w + 10; }
        else if (s.Kind == Kind.Agents)
        {
            var c = new Vector2(right - 9, mid);
            if (hub.Sessions.Values.Any(z => z.State == AgentState.Waiting)) Ping(c);
            else if (hub.Sessions.Values.Any(z => z.State == AgentState.Working)) Dots(c, Ui.Dim);
            else if (hub.Sessions.Values.Any(z => z is { State: AgentState.Failed, Seen: false })) Cross(c, 8);
            else Check(c, 8);
            right -= 26;
        }
        else if (s.Ref is Send.Link k) { if (k.Phone == null) Dots(new(right - 9, mid), Ui.Dim); else Check(new(right - 7, mid), 8); right -= 26; }
        else if (s.Ref is Job j) { if (j.Phase == Phase.Done) Check(new(right - 7, mid), 8); else Cross(new(right - 7, mid), 8); right -= 24; }
        else if (s.Kind == Kind.Request || s.Ref is Notice { Priority: >= 80 }) { Ping(new(right - 7, mid)); right -= 24; }
        // While the pill is still widening the label keeps its full width, so it never flashes an ellipsis.
        _ui.Text(l, new Rect(x, r.Y, MathF.Max(right - x, MathF.Min(_ui.Measure(l, CompactFont).X, 150) + 2), r.Height), CompactFont, Ui.White);
    }

    void SayPill(Rect r, string text, Phase p, Slot s)
    {
        float mid = r.Y + r.Height / 2;
        _ui.Text(text, new Rect(r.X + 40, r.Y, r.Width - 78, r.Height), CompactFont, Ui.White, Align.Left);
        var c = new Vector2(r.X + r.Width - 21, mid);
        if (s.Kind == Kind.Media) Bars(new(c.X - 2, mid), 14, act.Tint, true);
        else if (p == Phase.Done) Check(c, 8.5f);
        else if (p == Phase.Failed) Cross(c, 8.5f);
        else Dots(c, Ui.Dim);
    }

    void LevelPill(Rect r)
    {
        float mid = r.Y + r.Height / 2; Level(new(r.X + 21, mid), r.X + 42, r.X + r.Width - 15);
    }
    /// <summary>The same in the open card, as a line at the bottom. There the volume can also be dragged.</summary>
    void LevelStrip(Rect r)
    {
        float x = r.X + Pad, end = r.X + r.Width - Pad, mid = r.Y + 19; _ui.Round(new Rect(r.X + 20, r.Y, r.Width - 40, StripH), 0, new(0, 0, 0, 1)); _ui.Line(new(x, r.Y), new(end, r.Y), Ui.A(Ui.White, 0.09f), 1); var bar = Level(new(x + 12, mid), x + 34, end);
        if (_level == "volume") _ui.Area("level", new Rect(bar.X, mid - 13, bar.Width, 26), () => { }, f => ShowLevel("volume", act.VolumeTo((float)f), false));
    }
    /// <summary>Its sign, the bar and the number. Returns where the bar is.</summary>
    Rect Level(Vector2 icon, float from, float to)
    {
        float mid = icon.Y, v = Math.Clamp((float)_vol, 0, 1); string mark = _level == "brightness" ? "\uE706" : _levelOff || v <= 0.001f ? "\uE74F" : v < 0.34f ? "\uE993" : v < 0.67f ? "\uE994" : "\uE995";
        string n = $"{MathF.Round((float)_vol.Target * 100)}%"; float w = _ui.Measure("100%", CompactFont).X + 2; _ui.Text(n, new Rect(to - w, mid - 10, w, 20), CompactFont, _levelOff ? Ui.Faint : Ui.White, Align.Right);
        _ui.Icon(mark, icon, 15, Ui.White); var bar = new Rect(from, mid - 3, to - w - 12 - from, 6);
        _ui.Round(bar, 3, Ui.A(Ui.White, 0.22f)); if (v > 0.001f) _ui.Round(new Rect(bar.X, bar.Y, MathF.Max(6, bar.Width * v), 6), 3, _levelOff ? Ui.A(Ui.White, 0.4f) : Ui.White); return bar;
    }

    static string PopSide(Pop p) => p.Battery is { } b ? $"{b.Percent}%" : "";
    float PopWidth(Pop p) { float side = p.Battery == null ? 0 : _ui.Measure(PopSide(p), CompactDim).X + 12; return 42 + MathF.Min(_ui.Measure(p.Text, CompactFont).X, 260) + side + 18; }
    void PopPill(Rect r, Pop p)
    {
        float mid = r.Y + r.Height / 2, right = r.X + r.Width - 16; var c = new Vector2(r.X + 22, mid); string side = PopSide(p);
        if (p.Kind == "power" && p.Battery is { } b) BatteryMark(new Rect(c.X - 11, mid - 5.5f, 21, 11), b.Plugged, b.Percent); else _ui.Icon(p.Kind switch { "mic" or "micoff" => "\uE720", "headphones" => "\uE7F6", _ => "\uE702" }, c, 15, Ui.White);
        if (p.Kind == "micoff") { _ui.Line(c + new Vector2(-6.5f, -6.5f), c + new Vector2(7.5f, 7.5f), Ui.Ink, 4); _ui.Line(c + new Vector2(-7, -7), c + new Vector2(7, 7), Ui.White, 1.6f); }
        if (side.Length > 0) { float w = _ui.Measure(side, CompactDim).X; _ui.Text(side, new Rect(right - w - 2, r.Y, w + 4, r.Height), CompactDim, Ui.Dim, Align.Right); right -= w + 10; }
        _ui.Text(p.Text, new Rect(r.X + 42, r.Y, MathF.Max(right - r.X - 42, MathF.Min(_ui.Measure(p.Text, CompactFont).X, 260) + 2), r.Height), CompactFont, Ui.White);
    }

    // ---- small marks ----

    void Check(Vector2 c, float r)
        => _ui.Path([c + new Vector2(-0.62f, 0.06f) * r, c + new Vector2(-0.16f, 0.5f) * r, c + new Vector2(0.66f, -0.46f) * r], Ui.White, false, MathF.Max(1.7f, r * 0.2f));
    void Cross(Vector2 c, float r)
    {
        float k = r * 0.46f, w = MathF.Max(1.7f, r * 0.2f);
        _ui.Line(c + new Vector2(-k, -k), c + new Vector2(k, k), Ui.Red, w); _ui.Line(c + new Vector2(k, -k), c + new Vector2(-k, k), Ui.Red, w);
    }
    /// <summary>Someone is waiting on you: a solid dot with a slow ripple.</summary>
    void Ping(Vector2 c)
    {
        float t = Reduced ? 0 : (float)(Now * 0.7 % 1);
        if (t > 0) _ui.Circle(c, 3.6f + 6 * t, Ui.A(Ui.White, 0.35f * (1 - t) * (1 - t)));
        _ui.Circle(c, 3.6f, Ui.White);
    }
    void Dots(Vector2 c, Color4 col)
    {
        for (int i = 0; i < 3; i++)
        {
            float a = Reduced ? 0.7f : 0.35f + 0.65f * MathF.Pow(MathF.Max(0, MathF.Sin((float)Now * 4.2f - i * 0.9f)), 2);
            _ui.Circle(c + new Vector2((i - 1) * 6.5f, 0), 1.9f, Ui.A(Ui.White, a));
        }
    }
    void Bars(Vector2 c, float h, Color4 col, bool on)
    {
        var lv = act.Levels; const float bw = 2.6f, gap = 1.9f;
        float x = c.X - (lv.Length * bw + (lv.Length - 1) * gap) / 2;
        for (int i = 0; i < lv.Length; i++)
        {
            float bh = MathF.Max(bw, h * (on ? lv[i] : 0));
            _ui.Round(new Rect(x + i * (bw + gap), c.Y - bh / 2, bw, bh), bw / 2, on ? col : Ui.Faint);
        }
    }

    static string JobMark(string icon) => icon switch
    {
        "blender" or "render" or "3d" => "",
        "video" or "ffmpeg" or "export" => "\uE714",
        "build" => "\uE90F",
        "download" => "\uE896", "answer" => "\uE8BD", "page" => "\uE774",
        "upload" => "\uE898",
        "test" => "\uE9D5",
        "package" => "\uE7B8",
        "music" or "audio" => "\uE8D6",
        "ai" or "train" => "\uE945",
        "copy" => "\uE8C8",
        "archive" => "\uE7B8",
        "scene" => "\uE737",
        "update" => "\uE895",
        "game" => "\uE7FC", "print" => "\uE914",
        "record" => "\uE7C8",
        "cloud" => "\uE753", "phone" => "\uE8EA",
        _ => "\uE756",
    };

    // ---- heroes: the icon that travels between pill, bubble, card and row ----

    void DrawHero(Slot s, Vector2 c, float size, float round)
    {
        float r = size / 2;
        switch (s.Kind)
        {
            case Kind.Media when s.Ref is MediaState m:
                var box = new Rect(c.X - r, c.Y - r, size, size);
                if (act.Art(m) is { } art) _ui.Image(art, box, MathF.Min(round, r));
                else { _ui.Round(box, MathF.Min(round, r), Ui.Rgb(0x3A3A40)); _ui.Icon("\uE8D6", c, size * 0.45f, Ui.Dim); }
                break;
            case Kind.Job when s.Ref is Job j:
                var g = JobMark(j.Icon); var col = Ui.White;
                float ring = Math.Clamp((34 - size) / 10, 0, 1); // a progress ring when small, a tile when large
                if (ring < 1) _ui.Round(new Rect(c.X - r, c.Y - r, size, size), size * 0.28f, Ui.A(col, 0.10f * (1 - ring)));
                if (ring > 0)
                {
                    if (j.Phase == Phase.Running && j.Progress is null && j.Guess is null)
                    {
                        _ui.CircleLine(c, r - 1.3f, Ui.A(col, 0.2f * ring), 2);
                        _ui.Arc(c, r - 1.3f, (float)(Now * 3.4 % Math.Tau), 1.5f, Ui.A(col, ring), 2);
                    }
                    else _ui.Ring(c, r - 1.3f, 2, j.Phase == Phase.Running ? ShownProgress(j) : 1, Ui.A(j.Phase == Phase.Failed ? Ui.Red : col, ring));
                }
                float gs = size * (0.42f + 0.04f * (1 - ring));
                if (g.Length == 0) Cube(c, gs * 0.62f, col); else _ui.Icon(g, c, gs, col);
                break;
            case Kind.Agents:
                var lead = hub.Shown().FirstOrDefault();
                AgentMark(c, r * 0.82f, lead?.Agent ?? "claude", lead?.State == AgentState.Working);
                break;
            case Kind.Request when s.Ref is Request q: AgentMark(c, r * 0.82f, q.Session.Agent, false); break;
            case Kind.Notice when s.Ref is Notice n: _ui.CircleLine(c, r - 1.3f, Ui.A(Ui.White, 0.24f), 2); _ui.Icon(n.Icon, c, size * 0.46f, Ui.White); break;
            case Kind.Send: _ui.CircleLine(c, r - 1.3f, Ui.A(Ui.White, 0.24f), 2); _ui.Icon("\uE8EA", c, size * 0.46f, Ui.White); break;
            case Kind.Away: _ui.CircleLine(c, r - 1.3f, Ui.A(Ui.White, 0.24f), 2); _ui.Icon("\uE823", c, size * 0.46f, Ui.White); break;
            case Kind.Timer when s.Ref is CountDown t:
                float left = t.Rang ? 1 : (float)(t.Left / t.Length);
                float shake = t.Rang && !Reduced ? MathF.Sin((float)Now * 38) * 1.4f * MathF.Max(0, MathF.Sin((float)Now * 5)) : 0;
                var tc = c + new Vector2(shake, 0);
                _ui.Ring(tc, r - 1.3f, size > 34 ? 2.6f : 2, left, Ui.White);
                // A single hand, so the ring reads as time and not as progress.
                float ha = -MathF.PI / 2 + left * MathF.Tau; _ui.Line(tc, tc + new Vector2(MathF.Cos(ha), MathF.Sin(ha)) * r * 0.46f, Ui.White, size > 34 ? 2.2f : 1.6f);
                break;
        }
    }

    void Cube(Vector2 c, float r, Color4 col)
    {
        Vector2 P(float a, float k = 1) => c + new Vector2(MathF.Sin(a), -MathF.Cos(a)) * r * k;
        const float s = MathF.Tau / 6;
        _ui.Path([P(0), P(s), c, P(5 * s)], col);
        _ui.Path([P(5 * s), c, P(3 * s), P(4 * s)], Ui.Mix(col, new Color4(0, 0, 0, col.A), 0.28f));
        _ui.Path([c, P(s), P(2 * s), P(3 * s)], Ui.Mix(col, new Color4(0, 0, 0, col.A), 0.5f));
    }

    void AgentMark(Vector2 c, float r, string agent, bool working)
    {
        var col = Ui.White; float t = Reduced ? 0 : (float)Now;
        if (agent == "claude")
        {
            // A small burst that turns and breathes while work is going on.
            const int n = 9; float spin = working ? t * 0.7f : 0;
            for (int i = 0; i < n; i++)
            {
                float a = i * MathF.Tau / n + spin, k = working ? 0.86f + 0.1f * MathF.Sin(t * 5 + i * MathF.Tau / n * 2) : 0.92f;
                var d = new Vector2(MathF.Cos(a), MathF.Sin(a));
                _ui.Line(c + d * r * 0.24f, c + d * r * k, col, r * 0.17f);
            }
        }
        else if (agent == "codex")
        {
            _ui.CircleLine(c, r * 0.94f, col, r * 0.15f);
            _ui.Path([c + new Vector2(-0.42f, -0.34f) * r, c + new Vector2(-0.08f, 0) * r, c + new Vector2(-0.42f, 0.34f) * r], col, false, r * 0.17f);
            float w = working ? 0.5f + 0.5f * MathF.Sin(t * 6) : 1;
            _ui.Line(c + new Vector2(0.08f, 0.34f) * r, c + new Vector2(0.48f, 0.34f) * r, Ui.A(col, 0.25f + 0.75f * w), r * 0.17f);
        }
        else
        {
            _ui.Round(new Rect(c.X - r * 0.86f, c.Y - r * 0.86f, r * 1.72f, r * 1.72f), r * 0.42f, col);
            string l = agent switch { "cursor" => "Cu", "copilot" => "Co", _ => Names.Agent(agent)[..1] }; // these two share a first letter
            _ui.Text(l, new Rect(c.X - r, c.Y - r, r * 2, r * 2), new Font(Face.Text, r * (l.Length > 1 ? 0.92f : 1.15f), FontWeight.Bold), Ui.Ink, Align.Center);
        }
    }

    // ---- cards ----

    Vector2 CardSize(Slot s) => s.Kind switch
    {
        Kind.Media => new(368, s.Ref is MediaState { Lyrics: not null } ? 240 : 170),
        Kind.Job => JobSize((Job)s.Ref!),
        Kind.Agents => new(404, 12 + Math.Clamp(hub.Shown().Count(), 1, 4) * 54 + LimitsH + 10),
        Kind.Request => RequestSize((Request)s.Ref!),
        Kind.Notice => NoticeSize((Notice)s.Ref!),
        Kind.Send => SendSize((Send.Link)s.Ref!),
        Kind.Timer => new(316, 88),
        Kind.Away => new(392, 56 + Math.Min(MaxMissed, hub.Missed.Count) * 46 + (Waiting() ? 46 : 0) + 38),
        _ => HomeSize(),
    };

    void CardHeroes(Slot s, Vector2 size)
    {
        float l = -size.X / 2;
        switch (s.Kind)
        {
            case Kind.Media: Wish(s, l + Pad + 30, Pad + 30, 60, 13); break;
            case Kind.Job: float top = HasPreview((Job)s.Ref!) ? PreviewH + 12 : 0; Wish(s, l + Pad + 21, top + Pad + 21, 42, 12); break;
            case Kind.Request: Wish(s, l + Pad + 13, Pad + 13, 30, 15); break;
            case Kind.Timer: Wish(s, l + Pad + 26, 44, 52, 26); break;
            case Kind.Send when ((Send.Link)s.Ref!).Phone == null: break; // the code is there instead
            case Kind.Away or Kind.Notice or Kind.Send: Wish(s, l + Pad + 13, 28, 28, 14); break;
        }
    }

    void Card(Slot s, Rect r)
    {
        switch (s.Kind)
        {
            case Kind.Media: MediaCard((MediaState)s.Ref!, r); break;
            case Kind.Job: JobCard(s, (Job)s.Ref!, r); break;
            case Kind.Agents: AgentsCard(r); break;
            case Kind.Request: RequestCard((Request)s.Ref!, r); break;
            case Kind.Timer: TimerCard((CountDown)s.Ref!, r); break;
            case Kind.Away: AwayCard(r); break;
            case Kind.Notice: NoticeCard((Notice)s.Ref!, r); break;
            case Kind.Send: SendCard((Send.Link)s.Ref!, r); break;
            default: IdleCard(r); break;
        }
    }

    void MediaCard(MediaState m, Rect r)
    {
        float x = r.X + Pad + 74, right = r.X + r.Width - Pad;
        _ui.Text(m.Title.Length > 0 ? m.Title : "Nothing playing", new Rect(x, r.Y + 24, right - x - 34, 22), TitleFont, Ui.White);
        _ui.Text(m.Artist.Length > 0 ? m.Artist : m.App, new Rect(x, r.Y + 45, right - x - 34, 20), BodyFont, Ui.Dim);
        Bars(new(right - 11, r.Y + 48), 22, act.Tint, m.Playing);
        _ui.Area("open:media", new Rect(r.X + Pad, r.Y + Pad, 60, 60), () => act.Jump(new("media", Kind.Media, 0, m)));

        // Scrubber
        double dur = m.Duration.TotalSeconds, pos = ScrubTo is { } st ? st * dur : m.Now.TotalSeconds; bool known = dur > 0.5;
        float y = r.Y + 100; float grow = _scrubH;
        var bar = new Rect(r.X + Pad, y - 3 - grow, r.Width - Pad * 2, 6 + grow * 2);
        if (known && m.CanSeek) _scrubH.To(_ui.Hover == "scrub" || ScrubTo != null ? 1.6 : 0, 0.25, 0.8);
        _ui.Round(bar, bar.Height / 2, Ui.A(Ui.White, 0.2f));
        if (known) _ui.Round(new Rect(bar.X, bar.Y, MathF.Max(bar.Height, bar.Width * (float)Math.Clamp(pos / dur, 0, 1)), bar.Height), bar.Height / 2, Ui.A(Ui.White, 0.92f));
        if (known && m.CanSeek) _ui.Area("scrub", new Rect(bar.X, y - 11, bar.Width, 22), () => { }, f => { ScrubTo = f; _dirty = true; });
        if (known)
        {
            _ui.Text(Fmt.Clock(TimeSpan.FromSeconds(pos)), new Rect(bar.X, y + 6, 60, 16), SmallFont, Ui.Faint);
            _ui.Text("-" + Fmt.Clock(TimeSpan.FromSeconds(Math.Max(0, dur - pos))), new Rect(right - 60, y + 6, 60, 16), SmallFont, Ui.Faint, Align.Right);
        }

        float cy = r.Y + 139, cx = r.X + r.Width / 2;
        Skip("prev", new(cx - 66, cy), -1, m.CanPrev, act.MediaPrev);
        PlayButton(new(cx, cy), m);
        Skip("next", new(cx + 66, cy), 1, m.CanNext, act.MediaNext);
        if (m.Lyrics is { } words) LyricLines(m, words, r);
    }

    void LyricLines(MediaState m, List<(double At, string Text)> l, Rect r)
    {
        int i = m.Line; var box = new Rect(r.X + Pad, r.Y + 174, r.Width - Pad * 2, 54); float a = (float)Math.Clamp((Now - _lineAt) / 0.25, 0, 1), y = box.Y;
        string Words(int n) => n < 0 || l[n].Text.Length == 0 ? "♪" : l[n].Text;
        // A long line may take two rows; what comes next moves down for it.
        string now = Words(i); float h = MathF.Min(38, _ui.Measure(now, BodyFont with { Weight = FontWeight.SemiBold }, box.Width, true).Y); _ui.Text(now, new Rect(box.X, y, box.Width, h + 2), BodyFont with { Weight = FontWeight.SemiBold }, Ui.A(Ui.White, a), Align.Left, true);
        if (i + 1 < l.Count) _ui.Text(Words(i + 1), new Rect(box.X, y + h + 2, box.Width, 18), SmallFont, Ui.Faint);
    }

    void Skip(string id, Vector2 c, int dir, bool can, Action click)
    {
        float h = can ? _ui.Area(id, new Rect(c.X - 22, c.Y - 20, 44, 40), click) : 0;
        var col = can ? Ui.White : Ui.Rgb(0x4A4A4D);
        float push = MathF.Max(0, h - 1) * 4 * dir;
        if (h > 0.01f) _ui.Circle(c, 20, Ui.A(Ui.White, 0.1f * MathF.Min(1, h)));
        for (int i = 0; i < 2; i++)
        {
            float x = c.X + push + dir * (i * 9.5f - 9.5f);
            _ui.Path([new(x, c.Y - 6.8f), new(x + dir * 9.2f, c.Y), new(x, c.Y + 6.8f)], col, true, 2.2f);
        }
    }

    Spring _play = new(0, 0.28, 0.85);
    void PlayButton(Vector2 c, MediaState m)
    {
        float h = _ui.Area("play", new Rect(c.X - 24, c.Y - 22, 48, 44), act.MediaToggle);
        if (h > 0.01f) _ui.Circle(c, 23, Ui.A(Ui.White, 0.1f * MathF.Min(1, h)));
        _ui.ScaleAt(1 - MathF.Max(0, h - 1) * 0.2f, c, () =>
        {
            if (m.Playing) { _ui.Round(new Rect(c.X - 9, c.Y - 11, 6.4f, 22), 2, Ui.White); _ui.Round(new Rect(c.X + 2.6f, c.Y - 11, 6.4f, 22), 2, Ui.White); }
            else _ui.Path([c + new Vector2(-6.5f, -10), c + new Vector2(10.5f, 0), c + new Vector2(-6.5f, 10)], Ui.White, true, 3);
        });
    }

    // Job

    const float PreviewH = 190;
    bool HasPreview(Job j) => j.Preview.Length > 0 && act.Preview(j.Preview) != null;
    Vector2 JobSize(Job j)
    {
        float h = j.Phase == Phase.Running ? j.Icon is "scene" or "update" ? 116 : 142 : 100;
        if (j.Phase == Phase.Failed && j.LogTail.Length > 0) h += 74;
        if (HasPreview(j)) h += PreviewH + 12;
        return new(372, h);
    }

    void JobCard(Slot s, Job j, Rect r)
    {
        float y = r.Y, right = r.X + r.Width - Pad;
        if (HasPreview(j))
        {
            _ui.Image(act.Preview(j.Preview)!, new Rect(r.X + 12, y + 12, r.Width - 24, PreviewH), 20);
            y += PreviewH + 12;
        }
        var col = Ui.White;
        float x = r.X + Pad + 54;
        bool run = j.Phase == Phase.Running;
        string big = run ? j.Progress is { } p ? Fmt.Pct(p) : Fmt.Clock(j.Elapsed) : "";
        float bw = big.Length > 0 ? _ui.Measure(big, NumberFont).X : 24;
        if (big.Length > 0) _ui.Text(big, new Rect(right - bw - 2, y + Pad + 2, bw + 2, 38), NumberFont, Ui.White, Align.Right);
        else if (j.Phase == Phase.Done) Check(new(right - 12, y + Pad + 20), 12); else Cross(new(right - 12, y + Pad + 20), 12);
        _ui.Text(j.Title, new Rect(x, y + Pad + 1, right - bw - 12 - x, 21), TitleFont, Ui.White);
        string sub = run ? j.Detail.Length > 0 ? j.Detail : "Running" : j.Phase == Phase.Done ? j.Note.Length > 0 ? j.Note : $"Finished in {Fmt.Took(j.Elapsed)}" : j.Detail.Length > 0 ? j.Detail : $"Stopped after {Fmt.Took(j.Elapsed)}";
        _ui.Text(sub, new Rect(x, y + Pad + 21, right - bw - 12 - x, 19), BodyFont, Ui.Dim);
        y += Pad + 54;
        if (run)
        {
            var bar = new Rect(r.X + Pad, y, r.Width - Pad * 2, 5);
            _ui.Round(bar, 2.5f, Ui.A(col, 0.16f));
            if (j.Progress != null || j.Guess != null) _ui.Round(new Rect(bar.X, bar.Y, MathF.Max(6, bar.Width * ShownProgress(j)), 5), 2.5f, col);
            else
            {
                float t = Reduced ? 0.3f : (float)(Now * 0.55 % 1), w = bar.Width * 0.3f, a = bar.X + (bar.Width + w) * t - w;
                float x0 = MathF.Max(bar.X, a), x1 = MathF.Min(bar.X + bar.Width, a + w); if (x1 - x0 > 6) _ui.Round(new Rect(x0, y, x1 - x0, 5), 2.5f, col);
            }
            string l = j.Usual is { } us && j.Progress is null && j.Eta is null ? (j.Guess is null ? "Taking longer  ·  " : $"About {Fmt.Left(j.Remaining ?? 0)}  ·  ") + $"{(us.Runs > 1 ? "usually" : "last time")} {Fmt.About(us.Seconds)}"
                : j.Remaining is { } rem ? $"{Fmt.Left(rem)}  ·  ready at {Fmt.At(rem)}" : j.Progress != null ? "Working out the time left" : "Running for " + Fmt.Took(j.Elapsed);
            _ui.Text(l, new Rect(r.X + Pad, y + 13, r.Width - Pad * 2, 17), new Font(Face.Text, 12), Ui.Dim);
            if (j.Icon is not ("scene" or "update")) { float tx = r.X + Pad; TextLink("then", j.Then.Length > 0 ? "Then " + Then.Label(j.Then) : "When it is done…", ref tx, y + 43, () => act.ThenMenu(j)); if (j.Then.Length > 0) _ui.IconButton("thenoff", "\uE711", new(tx - 8, y + 48), 9, () => { j.Then = ""; hub.Touch(); }, 11, Ui.Dim);
                // One stray click must not end hours of work, so the same words ask once more.
                if (j.CanStop) { bool sure = _sureId == j.Id && Now < _sureUntil; string say = j.Watched ? "Stop watching" : j.Stopping ? "Stopping" : sure ? "Click again to stop" : "Stop"; float sx = right - _ui.Measure(say, new Font(Face.Text, 12, FontWeight.SemiBold)).X; TextLink("stop", say, ref sx, y + 43, () => { if (j.Stopping) return; if (sure || j.Watched) { _sureId = ""; act.Stop(j); } else { _sureId = j.Id; _sureUntil = Now + 5; } hub.Touch(); }); } }
            if (j.Window != 0 || j.Tab.Length > 0) _ui.Area("jump:" + j.Id, new Rect(r.X + Pad, r.Y + Pad, r.Width - 2 * Pad, 44), () => act.Jump(s));
            return;
        }
        if (j.Phase == Phase.Failed && j.LogTail.Length > 0)
        {
            var box = new Rect(r.X + Pad, y - 6, r.Width - Pad * 2, 66);
            _ui.Round(box, 10, Ui.A(Ui.White, 0.07f));
            string tail = string.Join('\n', j.LogTail.TrimEnd().Split('\n').TakeLast(3));
            _ui.ScrollText(tail, new Rect(box.X + 10, box.Y + 8, box.Width - 20, 51), new Font(Face.Mono, 11.5f), Ui.Dim, 0);
            _ui.Area("copylog", box, () => { act.Copy(j.LogTail); Announce(s.Key, "Copied", Phase.Done, 1.4); });
            y += 74;
        }
        float bx = r.X + Pad;
        if (j.Link.Length > 0) TextLink("web", "Open in browser", ref bx, y, () => act.OpenLink(j.Link));
        if (j.Phase == Phase.Done && (j.OpenPath.Length > 0 || j.Preview.Length > 0)) { TextLink("openout", "Show in folder", ref bx, y, () => act.OpenPath(j.OpenPath.Length > 0 ? j.OpenPath : j.Preview)); }
        if (j.Phase == Phase.Failed && (j.LogTail.Length > 0 || j.Again != null)) TextLink("fix", "What now…", ref bx, y, () => act.FailedMenu(j));
        if (j.Phase == Phase.Failed && j.LogTail.Length > 0) TextLink("copyerr", "Copy output", ref bx, y, () => act.Copy(j.LogTail));
        if (j.Tab.Length > 0) TextLink("jumpjob", "Go to tab", ref bx, y, () => act.Jump(s)); else if (j.Window != 0) TextLink("jumpjob", "Go to window", ref bx, y, () => act.Jump(s));
        TextLink("dismiss", "Dismiss", ref bx, y, () => { j.Seen = true; hub.Touch(); });
    }

    string _sureId = ""; double _sureUntil;
    void TextLink(string id, string label, ref float x, float y, Action click)
    {
        var f = new Font(Face.Text, 12, FontWeight.SemiBold);
        float w = _ui.Measure(label, f).X; var a = new Rect(x - 6, y - 8, w + 12, 26);
        float h = _ui.Area(id, a, click);
        _ui.Text(label, new Rect(x, y - 8, w + 4, 26), f, Ui.A(Ui.White, 0.62f + 0.38f * MathF.Min(1, h)));
        x += w + 20;
    }

    // Agents

    float LimitsH => hub.Limits.Count == 0 ? 0 : 14 + hub.Limits.Count * 26;

    void AgentsCard(Rect r)
    {
        var l = hub.Shown().Take(4).ToList(); float y = r.Y + 12;
        if (l.Count == 0) { _ui.Text("No sessions yet", new Rect(r.X, y, r.Width, 50), BodyFont, Ui.Dim, Align.Center); y += 54; }
        foreach (var s in l) { SessionRow(s, new Rect(r.X + 8, y, r.Width - 16, 54)); y += 54; }
        LimitRows(r, y);
    }

    void LimitRows(Rect r, float y)
    {
        if (hub.Limits.Count == 0) return;
        _ui.Line(new(r.X + 20, y + 3), new(r.X + r.Width - 20, y + 3), Ui.A(Ui.White, 0.07f), 1); y += 10;
        foreach (var (agent, lim) in hub.Limits)
        {
            _ui.Text(Names.Agent(agent), new Rect(r.X + 20, y, 54, 24), SmallFont, Ui.Dim);
            float x = r.X + 72, w = (r.Width - 92) / Math.Max(1, lim.Count);
            foreach (var m in lim)
            {
                string t = $"{m.Label} {(int)m.Used}%"; float tw = _ui.Measure(t, SmallFont).X;
                _ui.Text(t, new Rect(x, y, tw + 4, 24), SmallFont, Ui.White);
                var b = new Rect(x + tw + 8, y + 10, MathF.Max(20, w - tw - 24), 4);
                _ui.Round(b, 2, Ui.A(Ui.White, 0.16f));
                _ui.Round(new Rect(b.X, b.Y, MathF.Max(4, b.Width * (float)Math.Clamp(m.Used / 100, 0, 1)), 4), 2, m.Used > 90 ? Ui.Red : Ui.White);
                x += w;
            }
            y += 26;
        }
    }

    void SessionRow(Session s, Rect r)
    {
        float h = _ui.Area("session:" + s.Id, r, () => act.JumpSession(s));
        if (h > 0.01f) _ui.Round(r, 16, Ui.A(Ui.White, 0.07f * MathF.Min(1, h)));
        float mid = r.Y + r.Height / 2;
        AgentMark(new(r.X + 26, mid), 11, s.Agent, s.State == AgentState.Working);
        float x = r.X + 50, right = r.X + r.Width - 14;
        var c = new Vector2(right - 9, mid);
        switch (s.State)
        {
            case AgentState.Working: Dots(c, Ui.Dim); break;
            case AgentState.Waiting: Ping(c); break;
            case AgentState.Done when !s.Seen: Check(c, 8); break;
            case AgentState.Failed: Cross(c, 8); break;
            default: _ui.Text(Fmt.Ago(s.Updated), new Rect(right - 40, r.Y, 40, r.Height), SmallFont, Ui.Faint, Align.Right); break;
        }
        string title = s.Project, side = s.State == AgentState.Working ? Fmt.Took(DateTime.UtcNow - s.TurnStarted) : s.Desktop ? "app" : "";
        if (s.Agent is not ("claude" or "codex")) side = Names.Agent(s.Agent) + (side.Length > 0 ? "  ·  " + side : ""); // a letter alone does not say which agent it is
        float tw = MathF.Min(_ui.Measure(title, CompactFont).X + 2, 180);
        _ui.Text(title, new Rect(x, r.Y + 8, tw, 20), CompactFont, Ui.White);
        _ui.Text(side, new Rect(x + tw + 8, r.Y + 8.5f, MathF.Max(20, right - 28 - x - tw - 8), 20), SmallFont, Ui.Faint);
        string sub = s.State switch
        {
            AgentState.Working => s.Doing.Length > 0 ? s.Doing : "Thinking",
            AgentState.Waiting => s.Doing.Length > 0 ? s.Doing : "Waiting for you",
            _ => s.Last.Length > 0 ? s.Last : s.Title.Length > 0 ? s.Title : "Ready",
        };
        _ui.Text(sub, new Rect(x, r.Y + 27, right - x - 28, 18), new Font(Face.Text, 12), Ui.Dim);
    }

    // Timer

    void TimerCard(CountDown t, Rect r)
    {
        string v = t.Rang ? "Done" : Fmt.Clock(t.Left + TimeSpan.FromSeconds(0.999));
        bool named = t.Title != "Timer"; if (named) _ui.Text(t.Title, new Rect(r.X + Pad + 67, r.Y + 13, 150, 20), BodyFont, Ui.Dim);
        _ui.Text(v, new Rect(r.X + Pad + 66, r.Y + (named ? 27 : 16), 160, 50), new Font(Face.Display, named ? 30 : 34, FontWeight.Light), Ui.White);
        float cy = r.Y + 44, x = r.X + r.Width - 36;
        _ui.IconButton("tcancel", t.Rang ? "\uE73E" : "\uE711", new(x, cy), 14, () => { hub.Timers.Remove(t); hub.Touch(); }, 18);
        if (!t.Rang) _ui.IconButton("tpause", t.Paused is null ? "\uE769" : "\uE768", new(x - 42, cy), 14, () => { if (t.Paused is { } p) { t.Ends = DateTime.UtcNow + p; t.Paused = null; } else t.Paused = t.Left; hub.Touch(); }, 18);
    }

    static readonly Font ButtonFont = new(Face.Text, 13, FontWeight.SemiBold);
    string Fit(string s, float w) { if (_ui.Measure(s, ButtonFont).X <= w) return s; while (s.Length > 1 && _ui.Measure(s + "…", ButtonFont).X > w) s = s[..^1]; return s.TrimEnd() + "…"; }

    // While you were away

    const int MaxMissed = 5;
    bool Waiting() => hub.Sessions.Values.Any(s => s.State == AgentState.Waiting);

    void AwayCard(Rect r)
    {
        _ui.Text("While you were away", new Rect(r.X + Pad + 38, r.Y + 17, r.Width - 80, 22), TitleFont, Ui.White); float y = r.Y + 50, right = r.X + r.Width - Pad;
        if (hub.Shown().FirstOrDefault(s => s.State == AgentState.Waiting) is { } w)
        {
            var a = new Rect(r.X + 8, y, r.Width - 16, 46); float h = _ui.Area("session:" + w.Id, a, () => act.JumpSession(w)); if (h > 0.01f) _ui.Round(a, 16, Ui.A(Ui.White, 0.07f * MathF.Min(1, h)));
            Ping(new(r.X + 34, y + 23)); _ui.Text($"{w.AgentName} is waiting for you", new Rect(r.X + 58, y + 4, r.Width - 80, 20), CompactFont, Ui.White); _ui.Text(w.Project, new Rect(r.X + 58, y + 22, r.Width - 80, 18), new Font(Face.Text, 12), Ui.Dim); y += 46;
        }
        foreach (var e in hub.Missed.Take(MaxMissed))
        {
            if (e.Failed) Cross(new(r.X + 34, y + 23), 8); else Check(new(r.X + 34, y + 23), 8); string ago = Fmt.Ago(e.At);
            _ui.Text(e.Title, new Rect(r.X + 58, e.Detail.Length > 0 ? y + 4 : y + 13, right - 40 - r.X - 58, 20), CompactFont, Ui.White); if (e.Detail.Length > 0) _ui.Text(e.Detail, new Rect(r.X + 58, y + 22, right - 40 - r.X - 58, 18), new Font(Face.Text, 12), Ui.Dim);
            _ui.Text(ago, new Rect(right - 40, y, 40, 46), SmallFont, Ui.Faint, Align.Right); y += 46;
        }
        float x = r.X + Pad; TextLink("missedok", hub.Missed.Count > MaxMissed ? $"Dismiss all {hub.Missed.Count}" : "Dismiss", ref x, y + 14, act.MissedSeen);
    }

    // Rows for everything else that is going on, under the main card

    void RowHero(Slot s, Vector2 size, float y) => Wish(s, -size.X / 2 + 8 + 26, y + RowH / 2, 26, HeroRound(s, 26));

    void Row(Slot s, Rect r)
    {
        float h = _ui.Area("row:" + s.Key, r, () => { Focus = s.Key; Pinned = true; _dirty = true; });
        if (h > 0.01f) _ui.Round(r, 16, Ui.A(Ui.White, 0.07f * MathF.Min(1, h)));
        float x = r.X + 50, right = r.X + r.Width - 14, mid = r.Y + r.Height / 2;
        string title, side = "";
        switch (s.Ref)
        {
            case MediaState m: title = m.Title; Bars(new(right - 11, mid), 14, act.Tint, m.Playing); right -= 34; break;
            case Job j:
                title = j.Title;
                if (j.Phase == Phase.Done) { Check(new(right - 8, mid), 8); right -= 26; } else if (j.Phase == Phase.Failed) { Cross(new(right - 8, mid), 8); right -= 26; }
                else side = j.Remaining is { } rem ? Fmt.Left(rem) : j.Progress is { } p ? Fmt.Pct(p) : Fmt.Took(j.Elapsed);
                break;
            case Notice n: title = n.Title; if (n.Priority >= 80) { Ping(new(right - 8, mid)); right -= 26; } break;
            case Send.Link: title = PillText(s, hub).Left; break;
            case null when s.Kind == Kind.Away: title = "While you were away"; side = hub.Missed.Count.ToString(); break;
            case CountDown t: title = t.Title; side = t.Rang ? "Done" : Fmt.Clock(t.Left + TimeSpan.FromSeconds(0.999)); break;
            default:
                var (l, _) = PillText(s, hub); title = l;
                if (hub.Sessions.Values.Any(z => z.State == AgentState.Working)) { Dots(new(right - 9, mid), Ui.Dim); right -= 30; }
                else { Check(new(right - 8, mid), 8); right -= 26; }
                break;
        }
        if (side.Length > 0) { float w = _ui.Measure(side, BodyFont).X; _ui.Text(side, new Rect(right - w - 2, r.Y, w + 4, r.Height), BodyFont, Ui.Dim, Align.Right); right -= w + 10; }
        _ui.Text(title, new Rect(x, r.Y, right - x, r.Height), CompactFont, Ui.White);
    }
}
