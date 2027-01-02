using System.Numerics;
using Finishbell.Render;
using Finishbell.Services;
using Vortice.Direct2D1;
using Vortice.Mathematics;
using Rect = Vortice.Mathematics.Rect;

namespace Finishbell.Island;

/// <summary>What the island can ask the rest of the app to do.</summary>
interface IActions
{
    void MediaToggle(); void MediaNext(); void MediaPrev(); void MediaSeek(double fraction);
    float Volume(float delta); float VolumeTo(float v);
    void Type(Request q, bool on); void Jump(Slot s); void JumpSession(Session s);
    void Answer(Request r, bool allow); void AnswerQuestion(Request r); void Release(Request r);
    void OpenPath(string path); void OpenLink(string url); void Copy(string text); void Menu();
    void ThenMenu(Job j); void Stop(Job j); void FailedMenu(Job j); void MissedSeen(); void SceneOpen(string name); void SceneSave(); void SceneClose(); IReadOnlyList<string> SceneNames { get; } string? SceneNow { get; }
    (bool Plugged, int Percent)? Battery { get; } (string Mark, string Title, string Detail)? Sky { get; } IReadOnlyList<Event> Soon { get; }
    Send Sender { get; }
    void Choose(Found f, How how); void Drag(string file); (ID2D1Bitmap? Picture, bool None) Icon(Found f, int size); void Search(); void Watch(nint window);
    float[] Levels { get; }
    ID2D1Bitmap? Art(MediaState m); ID2D1Bitmap? Preview(string path);
    Color4 Tint { get; }
    void DropBitmaps();
}

/// <summary>
/// Decides which shape the island should have and draws it. Every quantity that moves is a spring,
/// so new events redirect the motion in progress instead of restarting it.
/// </summary>
sealed partial class View(Hub hub, Settings set, IActions act)
{
    // Canvas in DIPs. The visible window is this big and click-through; only the pill's own area takes input.
    public const float CanvasW = 620, CanvasH = 560;
    public const float PillH = 36, BubbleGap = 8;

    sealed class Pane { public required string Key; public Spring P = new(0, 0.36, 1), W; public required Action<Rect> Draw; public Vector2 Size; public bool Current; }
    sealed class Hero { public required string Key; public Spring X, Y, S, R, P; public Slot Slot; public bool Wanted; }
    readonly record struct HeroWish(string Key, Slot Slot, float X, float Y, float Size, float Round);

    readonly Dictionary<string, Pane> _panes = [];
    readonly Dictionary<string, Hero> _heroes = [];
    readonly List<HeroWish> _wishes = [];
    readonly Dictionary<string, Spring> _shown = [];   // displayed progress per job

    Spring _w = new(76), _h = new(8), _r = new(4), _x = new(0), _y = new(0), _split = new(0), _op = new(1), _glow = new(0), _shadow = new(0), _drag = new(0), _swell = new(0), _scrubH = new(0), _volShow = new(0), _vol = new(0);
    Color4 _glowColour = Ui.White; double _sweepFrom = -10; Spring _beam = new(0), _shake = new(0);
    Ui _ui = null!;

    public bool Open, Pinned, Hovering, Suppressed;
    public string? Focus;
    public Vector2 Pointer;
    string _paneKey = "";
    (string Key, string Text, Phase P, DateTime Until)? _say;
    DateTime _volUntil;
    bool _dirty = true;
    public double Now;            // seconds, monotonic
    public float DragX;
    public double? ScrubTo;
    List<Slot> _slots = [];
    public Rect Main { get; private set; }
    public Rect? Bubble { get; private set; }
    /// <summary>Where the pill is heading; the input window uses this so it never chases the animation.</summary>
    public Rect Goal { get; private set; }
    public Rect? BubbleGoal { get; private set; }
    public Slot? Primary => _slots.Count > 0 ? _slots[0] : null;
    public Slot? Secondary { get; private set; }

    /// <summary>The island may sit anywhere along the top or bottom edge. The canvas goes with it but stops at the screen's sides,
    /// so this is where the island wants its middle inside the canvas, and how far left and right it may reach.</summary>
    float _base = CanvasW / 2, _lo = 8, _hi = CanvasW - 8; bool Low => set.Edge == "bottom";
    public void Rebase(float middle, float lo, float hi)
    {
        if (middle != _base) _x.Snap(_x + middle - _base); _base = middle; _lo = lo; _hi = hi; _dirty = true;
    }
    float TopOf(float h) => Low ? CanvasH - set.OffsetY - h : set.OffsetY;

    public void Dirty() => _dirty = true;
    /// <summary>Works out now where everything goes, for something that cannot wait for the next frame.</summary>
    public void Settle() => Arrange();
    public bool IsDirty => _dirty;
    /// <summary>Whether this activity was visible in the open card, so closing it counts as having seen it.</summary>
    public bool WasShown(string key) => _heroes.TryGetValue(key, out var h) && h.Wanted || (key == "agents" && _paneKey is "card:agents" or "card:idle");
    public void Attach(Ui ui) { _ui = ui; _dirty = true; }

    bool _asking;
    /// <summary>The edge light is travelling, which is worth a smoother rate than other decoration.</summary>
    public bool Sweeping => !Reduced && !Suppressed && (_asking || Now - _sweepFrom < SweepOnce);
    const double SweepOnce = 1.5;

    public void Announce(string key, string text, Phase p, double seconds = 4.5)
    {
        if (p == Phase.Done) _sweepFrom = Now; else if (p == Phase.Failed && !Reduced) _shake.V = 520;
        _say = (key, text, p, DateTime.UtcNow.AddSeconds(seconds)); _dirty = true; }
    public void ShowVolume(float v)
    {
        ShowLevel("volume", v, false);
    }
    string _level = "volume"; bool _levelOff; Pop? _pop; DateTime _popUntil;
    /// <summary>A bar for something that was turned up or down: volume or brightness.</summary>
    public void ShowLevel(string what, float v, bool off)
    {
        if (_volUntil < DateTime.UtcNow || _level != what) _vol.Snap(v); _level = what; _levelOff = off; _popUntil = default;
        _vol.To(v, 0.18, 1); _volUntil = DateTime.UtcNow.AddSeconds(set.PopSeconds); _dirty = true;
    }
    /// <summary>A few words about something that just changed. It gives way to a question that waits for an answer.</summary>
    public void Show(Pop p) { if (Suppressed || Open || _slots.Count > 0 && _slots[0].Kind == Kind.Request) return; _pop = p; _popUntil = DateTime.UtcNow.AddSeconds(set.PopSeconds * (p.Long ? 3 : 1)); _volUntil = default; _dirty = true; }
    /// <summary>Seconds until something that only shows for a moment has to go.</summary>
    public double Due()
    {
        var now = DateTime.UtcNow; double d = double.MaxValue; if (_volUntil != default && _ui?.Hover == "level") _volUntil = now.AddSeconds(Math.Max(0.8, (_volUntil - now).TotalSeconds)); void Look(ref DateTime t) { if (t == default) return; if (t <= now) { t = default; _dirty = true; } else d = Math.Min(d, (t - now).TotalSeconds); } Look(ref _volUntil); Look(ref _popUntil); return d;
    }
    public string? Popped => _popUntil > DateTime.UtcNow ? _pop!.Text : _volUntil > DateTime.UtcNow ? $"{_level} {Math.Round(_vol.Target * 100)}{(_levelOff ? " off" : "")}" : null;

    Slot Focused()
    {
        if (_slots.Count > 0 && _slots[0].Kind == Kind.Request) return _slots[0];
        if (Focus != null) foreach (var s in _slots) if (s.Key == Focus) return s;
        return _slots.Count > 0 ? _slots[0] : new Slot("idle", Kind.Idle, 0, null);
    }

    /// <summary>Chooses targets for every spring from the current state.</summary>
    void Arrange()
    {
        _slots = hub.Slots(); _wishes.Clear();
        if (_say is { } sy && sy.Until < DateTime.UtcNow) _say = null;
        bool calm = Reduced;
        string key; Vector2 size; Action<Rect> draw; float radius; bool hasBubble = false; Secondary = null;
        bool vol = _volUntil > DateTime.UtcNow;

        if (Open && Finding) { key = "find"; size = FindSize(Finder!); radius = 30; draw = FindCard; }
        else if (Open)
        {
            var f = Focused();
            var others = _slots.Where(s => s.Key != f.Key).Take(3).ToList();
            var body = CardSize(f);
            float extra = others.Count == 0 || f.Kind == Kind.Request ? 0 : others.Count * RowH + 9;
            if (f.Kind == Kind.Request) others.Clear();
            bool level = vol && f.Kind != Kind.Request; float strip = level || Stripped(f.Kind) && body.Y + extra + StripH <= CanvasH - 40 ? StripH : 0; size = new(body.X, MathF.Min(body.Y + extra + strip, CanvasH - 40));
            key = "card:" + f.Key; radius = 32;
            CardHeroes(f, size);
            for (int i = 0; i < others.Count; i++) RowHero(others[i], size, body.Y + 5 + i * RowH);
            draw = r =>
            {
                Card(f, new Rect(r.X, r.Y, r.Width, body.Y)); if (strip > 0) { var at = new Rect(r.X, r.Y + MathF.Min(body.Y + extra, size.Y - StripH), r.Width, StripH); if (level) LevelStrip(at); else Strip(at); }
                if (others.Count == 0) return;
                _ui.Line(new(r.X + 20, r.Y + body.Y), new(r.X + r.Width - 20, r.Y + body.Y), Ui.A(Ui.White, 0.09f), 1);
                for (int i = 0; i < others.Count; i++) Row(others[i], new Rect(r.X + 8, r.Y + body.Y + 5 + i * RowH, r.Width - 16, RowH));
            };
        }
        else if (vol)
        {
            key = "volume"; size = new(232, PillH); radius = PillH / 2; draw = LevelPill;
        }
        else if (_popUntil > DateTime.UtcNow && _pop is { } pop)
        {
            key = "pop:" + pop.Text; radius = PillH / 2; size = new(PopWidth(pop), PillH); draw = r => PopPill(r, pop);
        }
        else if (_say is { } say)
        {
            var slot = SlotFor(say.Key);
            key = "say:" + say.Key + say.Text; radius = PillH / 2;
            float tw = MathF.Min(_ui.Measure(say.Text, CompactFont).X, 250);
            size = new(tw + 40 + 40, PillH);
            Wish(slot, -size.X / 2 + 19, PillH / 2, 24, HeroRound(slot, 24));
            draw = r => SayPill(r, say.Text, say.P, slot);
            Secondary = _slots.Cast<Slot?>().FirstOrDefault(s => s!.Value.Key != say.Key);
            hasBubble = Secondary != null;
        }
        else if (_slots.Count > 0)
        {
            var s = _slots[0];
            key = "pill:" + s.Key; radius = PillH / 2;
            size = new(PillWidth(s), PillH);
            Wish(s, -size.X / 2 + 19, PillH / 2, 24, HeroRound(s, 24));
            draw = r => Pill(s, r);
            if (_slots.Count > 1) { Secondary = _slots[1]; hasBubble = true; }
        }
        else { key = "idle"; size = new(Hovering ? 96 : 76, Hovering ? 11 : 8); radius = size.Y / 2; draw = r => _ui.Round(new Rect(r.X + r.Width / 2 - 13, r.Y + r.Height / 2 - 1, 26, 2), 1, Ui.A(Ui.White, 0.75f)); } // the light line keeps it findable on dark wallpaper

        bool gone = Suppressed || (key == "idle" && set.Idle == "hidden" && !Hovering);
        bool growing = size.X * size.Y > _w.Target * _h.Target;
        // Opening has a little life in it; closing is quicker and settles without a wobble.
        var (resp, damp) = calm ? (0.2, 1.0) : key == "find" ? (0.26, 1.0) : growing ? (0.42, 0.74) : (0.36, 0.86); // the search changes with every letter, so it must not wobble
        if (_w.Target != size.X || _h.Target != size.Y) { _w.To(size.X, resp, damp); _h.To(size.Y, resp * (growing ? 1.04 : 0.92), Math.Min(1, damp + 0.04)); _r.To(radius, resp, 1); }
        bool idle = key == "idle";
        _split.To(hasBubble ? 1 : 0, calm ? 0.2 : hasBubble ? 0.5 : 0.34, calm ? 1 : hasBubble ? 0.68 : 0.95);
        float beside = hasBubble ? PillH + BubbleGap : 0, span = size.X + beside, middle = span >= _hi - _lo ? (_lo + _hi) / 2 : Math.Clamp(_base, _lo + span / 2, _hi - span / 2);
        _x.To(middle - CanvasW / 2 - beside / 2, resp, damp);
        _y.To(gone ? -(size.Y + set.OffsetY + 30) : 0, 0.4, 0.9);
        _op.To(gone ? 0 : idle ? (Hovering ? 1 : 0.88) : 1, 0.3, 1);
        _shadow.To(Open ? 0.55 : idle ? 0.22 : 0.34, 0.35, 1);
        _swell.To(Hovering && !Open && !idle ? 1 : 0, 0.28, 0.7);

        // Asking for attention is done with light, not colour: a highlight circles the edge while someone
        // waits on you, and passes once when something finishes. Failure is the only thing that is red.
        bool asking = _slots.Count > 0 && _slots[0].Kind == Kind.Request, failed = _say is { P: Phase.Failed } && key is not ("volume" or "find") && !key.StartsWith("pop:");
        _glowColour = failed ? Ui.Red : Ui.White;
        _glow.To(failed ? 0.5 : asking ? 0.05 : 0, 0.5, 1);
        _asking = asking; _beam.To(asking ? (Open ? 0.55 : 0.9) : 0, 0.6, 1);

        if (hasBubble) Wish(Secondary!.Value, size.X / 2 + BubbleGap + PillH / 2, PillH / 2, 24, 12);

        foreach (var p in _panes.Values) p.Current = false;
        if (!_panes.TryGetValue(key, out var pane)) _panes[key] = pane = new Pane { Key = key, Draw = draw, W = new(size.X) };
        pane.W.To(size.X, calm ? 0.2 : 0.4, calm ? 1 : 0.8); // the same spring as the icon, so text and icon move as one
        pane.Draw = draw; pane.Size = size; pane.Current = true; _paneKey = key;
        foreach (var p in _panes.Values) p.P.To(p.Current ? 1 : 0, p.Current ? 0.38 : 0.2, 1);

        foreach (var h in _heroes.Values) h.Wanted = false;
        foreach (var w in _wishes)
        {
            if (!_heroes.TryGetValue(w.Key, out var h))
                _heroes[w.Key] = h = new Hero { Key = w.Key, X = new(w.X), Y = new(w.Y), S = new(w.Size), R = new(w.Round), P = new(0) };
            h.Wanted = true; h.Slot = w.Slot;
            var (hr, hd) = calm ? (0.2, 1.0) : (0.4, 0.8);
            h.X.To(w.X, hr, hd); h.Y.To(w.Y, hr, hd); h.S.To(w.Size, hr, hd + 0.06); h.R.To(w.Round, hr, 1); h.P.To(1, 0.32, 1);
        }
        foreach (var h in _heroes.Values) if (!h.Wanted) h.P.To(0, 0.2, 1);

        float cx = CanvasW / 2 + (float)_x.Target, top = TopOf(size.Y);
        // The thin line can be reached by pushing the pointer against the edge of the screen.
        Goal = gone ? new Rect(0, 0, 0, 0) : new Rect(cx - size.X / 2, idle && !Low ? 0 : top, size.X, !idle ? size.Y : Low ? CanvasH - top : top + size.Y);
        BubbleGoal = hasBubble && !gone ? new Rect(cx + size.X / 2 + BubbleGap, top, PillH, PillH) : null;
    }

    void Wish(Slot s, float x, float y, float size, float round) => _wishes.Add(new(s.Key, s, x, y, size, round));
    float HeroRound(Slot s, float size) => s.Kind == Kind.Media ? size * 0.26f : size / 2;
    Slot SlotFor(string key)
    {
        foreach (var s in _slots) if (s.Key == key) return s;
        if (key.StartsWith("job:") && hub.Jobs.TryGetValue(key[4..], out var j)) return new(key, Kind.Job, 0, j);
        if (key == "media") return new(key, Kind.Media, 0, hub.Media);
        if (key == "away") return new(key, Kind.Away, 0, null);
        if (key.StartsWith("note:") && hub.Notices.FirstOrDefault(n => n.Key == key[5..]) is { } note) return new(key, Kind.Notice, 0, note);
        if (key == "send") return new(key, Kind.Send, 0, hub.Link);
        if (key == "scene") return new(key, Kind.Job, 0, SceneMark);
        if (key == "update") return new(key, Kind.Job, 0, UpdateMark);
        return new(key, key == "agents" ? Kind.Agents : key.StartsWith("timer") ? Kind.Timer : Kind.Idle, 0, null);
    }

    static readonly Job SceneMark = new() { Id = "scene", Icon = "scene", Phase = Phase.Done }, UpdateMark = new() { Id = "update", Icon = "update", Phase = Phase.Done };
    public bool Reduced { get; set; }

    /// <summary>Something decorative is moving (sound bars, a working agent), which only needs a gentle frame rate.</summary>
    public bool Ambient => !Suppressed && (_slots.Any(s => s is { Kind: Kind.Media, Ref: MediaState { Playing: true } } && Visible(s.Key)) || _slots.Any(s => s.Kind == Kind.Agents && Visible(s.Key) && hub.Sessions.Values.Any(x => x.State == AgentState.Working))
        || _slots.Any(s => s is { Kind: Kind.Job, Ref: Job { Phase: Phase.Running, Progress: null } } && Visible(s.Key)) || _slots.Any(s => s is { Kind: Kind.Timer, Ref: CountDown { Rang: true } }) || !Open && _slots.Count > 0 && _slots[0].Ref is Send.Link { Phone: null }
        || Sweeping || (Open && _slots.Count > 0 && _slots[0].Ref is Request { Settled: { } t } && DateTime.UtcNow - t < TimeSpan.FromSeconds(2)));
    bool Visible(string key) => _heroes.TryGetValue(key, out var h) && h.Wanted;
    /// <summary>Text on screen that counts time.</summary>
    public bool Ticking => !Suppressed && (Open || _slots.Count > 0 || _say != null || _volUntil > DateTime.UtcNow || _popUntil > DateTime.UtcNow);

    /// <returns>True while anything is still springing.</returns>
    public bool Step(double dt)
    {
        if (hub.Media is { Lyrics: not null } song && song.Line is var sung && sung != _line) { _line = sung; _lineAt = Now; _dirty = true; }
        if (_dirty) { _dirty = false; Arrange(); }
        bool m = false;
        m |= _w.Step(dt, 0.02); m |= _h.Step(dt, 0.02); m |= _r.Step(dt, 0.02); m |= _x.Step(dt, 0.02); m |= _y.Step(dt, 0.05); m |= _split.Step(dt);
        m |= _op.Step(dt); m |= _glow.Step(dt); m |= _beam.Step(dt); _shake.To(0, 0.16, 0.22); m |= _shake.Step(dt, 0.05); m |= _shadow.Step(dt); m |= _swell.Step(dt); m |= _scrubH.Step(dt); m |= _vol.Step(dt);
        if (!float.IsNaN(DragX) && _dragging) _drag.Snap(Rubber(DragX)); else { _drag.To(0, 0.38, 0.62); m |= _drag.Step(dt, 0.05); }
        foreach (var k in _panes.Keys.ToList()) { var p = _panes[k]; m |= p.P.Step(dt); m |= p.W.Step(dt, 0.02); if (!p.Current && p.P.X < 0.01) _panes.Remove(k); }
        foreach (var k in _heroes.Keys.ToList())
        {
            var h = _heroes[k];
            m |= h.X.Step(dt, 0.02); m |= h.Y.Step(dt, 0.02); m |= h.S.Step(dt, 0.02); m |= h.R.Step(dt, 0.02); m |= h.P.Step(dt);
            if (!h.Wanted && h.P.X < 0.01) _heroes.Remove(k);
        }
        foreach (var k in _shown.Keys.ToList()) { var s = _shown[k]; if (s.Step(dt, 0.0004)) m = true; _shown[k] = s; if (!hub.Jobs.ContainsKey(k)) _shown.Remove(k); }
        m |= _ui.StepHover(dt);
        return m;
    }

    bool _dragging;
    public void Drag(float x, bool on) { DragX = x; _dragging = on; _dirty = true; }
    static float Rubber(float x) => MathF.Sign(x) * 70 * (1 - 1 / (MathF.Abs(x) / 90 + 1));

    float ShownProgress(Job j)
    {
        float v = (float)(j.Progress ?? j.Guess ?? 0);
        if (!_shown.TryGetValue(j.Id, out var s)) s = new Spring(v, 0.6, 1);
        s.Target = v; _shown[j.Id] = s; return s;
    }

    public ShapeParams Paint()
    {
        float sw = _swell, w = _w + sw * 8, h = _h + sw * 3;
        float cx = CanvasW / 2 + _x + _drag + _shake, top = TopOf(h) + (Low ? -_y : _y);
        Main = new Rect(cx - w / 2, top, w, h);
        float split = _split, br = MathF.Min(PillH, h) / 2;
        float bx = cx + w / 2 - br + split * (br * 2 + BubbleGap), by = top + br;
        Bubble = split > 0.01f ? new Rect(bx - br, by - br, br * 2, br * 2) : null;

        _ui.NextFrame();
        foreach (var p in _panes.Values.OrderBy(p => p.Current))
        {
            float pr = p.P; _ui.Live = p.Current && pr > 0.6f && !Suppressed;
            // Contents stay pinned to the top centre of the pill and are revealed as it grows around them.
            float pw = p.Size.Y <= PillH ? p.W : p.Size.X;
            var box = new Rect(cx - pw / 2, top + (p.Size.Y <= PillH ? (MathF.Min(h, PillH + 3) - p.Size.Y) / 2 : 0), pw, p.Size.Y);
            _ui.Layer(pr, new Vector2(cx, top + MathF.Min(h, p.Size.Y) / 2), p.Current ? 0.93f : 0.97f, 9, () => p.Draw(box));
        }
        _ui.Live = false;
        foreach (var o in _heroes.Values.OrderBy(o => o.Wanted))
        {
            var c = new Vector2(cx + o.X, top + o.Y + sw * 1.5f);
            _ui.Layer(o.P, c, 0.5f, 5, () => DrawHero(o.Slot, c, o.S, o.R));
        }

        float sc = _ui.G.Scale;
        double once = (Now - _sweepFrom) / SweepOnce, beam = _beam, angle = Now * 2.1;
        if (!_asking && once is >= 0 and < 1 && !Reduced) { beam = Math.Max(beam, Math.Sin(once * Math.PI)); angle = -Math.PI * 0.9 + once * once * (3 - 2 * once) * Math.Tau * 1.05; }
        float card = Math.Clamp((h - PillH) / 70, 0, 1);
        return new ShapeParams
        {
            A = new Vector4(cx * sc, (top + h / 2) * sc, w / 2 * sc, h / 2 * sc),
            B = new Vector4(bx * sc, by * sc, br * sc, br * sc),
            Ra = MathF.Min(_r + sw * 1.5f, h / 2) * sc, Rb = br * sc,
            // Wide smoothing while the bubble is leaving makes a neck that thins and snaps.
            K = (5 + 24 * (1 - Math.Clamp(split, 0, 1))) * sc * Math.Clamp(split * 6, 0, 1),
            N = 2 + 0.55f * card,
            Sweep = new Vector4((float)(angle % Math.Tau), (float)beam, 0.62f, card),
            Glow = new Vector4(_glowColour.R, _glowColour.G, _glowColour.B, (float)_glow.X),
            Opacity = _op, Rim = 0.10f + 0.05f * sw, Shadow = _shadow, Scale = sc,
            Size = new Vector2(_ui.G.W, _ui.G.H), HasB = split > 0.01f ? 1 : 0, Fill = 0,
        };
    }
}
