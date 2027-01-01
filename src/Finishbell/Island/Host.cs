using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using Finishbell.Render;
using Finishbell.Services;
using Vortice.Mathematics;

namespace Finishbell.Island;

/// <summary>
/// Two windows make one island. The visible one is a fixed, click-through canvas that never resizes, so
/// motion cannot stutter on window management. An invisible one exactly covers the pill and takes the mouse.
/// </summary>
sealed class Host : IDisposable
{
    readonly Hub _hub; readonly Settings _set; readonly View _view; readonly IActions _act;
    readonly WndProc _proc; // kept alive for the lifetime of the windows
    readonly nint _inst = Win.GetModuleHandleW(null);
    public nint Canvas { get; private set; }
    public nint Input { get; private set; }
    Gpu? _gpu; Ui? _ui; readonly TypeBox _type; TypeBox? _search; double _escAfter, _findAt; bool _had; readonly Find _find;
    MONITORINFOEX _mon; float _scale = 1; nint _monHandle; int _ox, _oy; float _middle; // the canvas's corner on the screen, and the island's middle inside it
    readonly System.Collections.Concurrent.ConcurrentQueue<Action> _queue = new();
    readonly Stopwatch _clock = Stopwatch.StartNew();
    public bool Quit;
    public event Action<uint, nint, nint>? Message;
    public event Action? SecondTick;

    // Pointer state
    bool _inside, _tracking, _down, _moved, _held; Vector2 _downAt; double _enterAt = -1, _leaveAt = -1, _downTime, _justAnswered = -1; string? _downHit;
    double _lastFrame, _nextAmbient, _nextSecond; bool _wasMoving; double _settledAt = -1; bool _trimmed;
    Rect _regionGoal; Rect? _regionBubble;

    // Frame timing, readable through the API for testing
    public readonly double[] FrameMs = new double[4096]; public long Frames; public double PaintMs;

    public Host(Hub hub, Settings set, Find find, Func<Host, IActions> actions)
    {
        _hub = hub; _set = set; _act = actions(this); _find = find; _view = new View(hub, set, _act) { Finder = find };
        _proc = Proc;
        var cls = new WNDCLASSEX { cbSize = Marshal.SizeOf<WNDCLASSEX>(), style = 8, lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_proc), hInstance = _inst, hCursor = Environment.GetEnvironmentVariable("FINISHBELL_CURSOR") is { } cf ? Win.LoadCursorFromFileW(cf) : Win.LoadCursorW(0, 32512), lpszClassName = Marshal.StringToHGlobalUni("FinishbellIsland") };
        Win.RegisterClassExW(ref cls);
        Input = Win.CreateWindowExW(Win.EX_TOPMOST | Win.EX_TOOLWINDOW | Win.EX_NOACTIVATE | Win.EX_LAYERED, "FinishbellIsland", "Finishbell", Win.WS_POPUP, 0, 0, 1, 1, 0, 0, _inst, 0);
        Win.SetLayeredWindowAttributes(Input, 0, 1, 2);
        _type = new TypeBox(Input, _inst, set) { Send = () => { if (Typing is { } q) _view.Typed(q); }, Leave = () => { if (Typing is { } q) Type(q, false); }, Changed = (q, t) => ((Request)q).Draft = t };
        hub.Changed += _view.Dirty;
        hub.Announce += (k, t, p) => { if (!_view.Open) _view.Announce(k, t, p); };
        Place();
    }

    public View View => _view;
    public nint Monitor => _monHandle;
    public RECT MonitorRect => _mon.rcMonitor;

    // ---- placement ----

    public static List<(nint H, MONITORINFOEX I)> Monitors()
    {
        var l = new List<(nint, MONITORINFOEX)>();
        Win.EnumDisplayMonitors(0, 0, (nint m, nint _, ref RECT _, nint _) => { var i = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() }; if (Win.GetMonitorInfoW(m, ref i)) l.Add((m, i)); return true; }, 0);
        return l;
    }
    public static List<(string Id, string Label)> MonitorNames() => [.. Monitors().OrderByDescending(m => m.I.dwFlags & 1).Select((m, i) => (m.I.szDevice, $"Display {i + 1} ({m.I.rcMonitor.W} × {m.I.rcMonitor.H}{((m.I.dwFlags & 1) != 0 ? ", main" : "")})"))];

    (nint H, MONITORINFOEX I) PickMonitor()
    {
        var all = Monitors();
        if (all.Count == 0) return default;
        if (_set.Display == "cursor") { Win.GetCursorPos(out var p); var h = Win.MonitorFromPoint(p, 2); var f = all.FirstOrDefault(m => m.H == h); if (f.H != 0) return f; }
        else if (_set.Display != "primary") { var f = all.FirstOrDefault(m => m.I.szDevice == _set.Display); if (f.H != 0) return f; }
        return all.FirstOrDefault(m => (m.I.dwFlags & 1) != 0) is { H: not 0 } pr ? pr : all[0];
    }

    public static float ScaleOf(nint monitor)
    {
        if (float.TryParse(Environment.GetEnvironmentVariable("FINISHBELL_SCALE"), System.Globalization.CultureInfo.InvariantCulture, out float fs)) return Math.Clamp(fs, 0.5f, 4); // larger, for recordings
        return Win.GetDpiForMonitor(monitor, 0, out uint dpi, out _) == 0 && dpi > 0 ? dpi / 96f : 1;
    }

    /// <summary>Puts the island on the chosen monitor, rebuilding the canvas only when size or scale changed.</summary>
    public void Place(bool force = false)
    {
        var (h, info) = PickMonitor();
        if (h == 0) return;
        float scale = ScaleOf(h);
        int w = (int)MathF.Round(View.CanvasW * scale), hh = (int)MathF.Round(View.CanvasH * scale);
        var m = info.rcMonitor; double at = m.L + Math.Clamp(_set.Along, 0, 1) * m.W;
        int x = m.W <= w ? m.L + (m.W - w) / 2 : Math.Clamp((int)Math.Round(at - w / 2.0), m.L, m.R - w), y = _set.Edge == "bottom" ? info.rcWork.B - hh : m.T;
        float middle = (float)(at - x) / scale;
        if (h == _monHandle && scale == _scale && x == _ox && y == _oy && MathF.Abs(middle - _middle) < 0.5f && !force && _gpu != null) { _mon = info; return; }
        bool moving = _carry && h == _monHandle; _monHandle = h; _mon = info; _ox = x; _oy = y; _middle = middle; _view.Rebase(middle, (Math.Max(m.L, x) - x) / scale + 8, (Math.Min(m.R, x + w) - x) / scale - 8);
        if (_gpu == null || _scale != scale || force)
        {
            _ui?.Dispose(); _gpu?.Dispose(); _act.DropBitmaps();
            if (Canvas != 0) Win.DestroyWindow(Canvas);
            Canvas = Win.CreateWindowExW(Win.EX_TOPMOST | Win.EX_TOOLWINDOW | Win.EX_NOACTIVATE | Win.EX_LAYERED | Win.EX_TRANSPARENT | Win.EX_NOREDIR, "FinishbellIsland", "Finishbell", Win.WS_POPUP, x, y, w, hh, 0, 0, _inst, 0);
            Win.SetLayeredWindowAttributes(Canvas, 0, 255, 2);
            _scale = scale; _gpu = new Gpu(Canvas, w, hh, scale); _ui = new Ui(_gpu); _view.Attach(_ui);
            CaptureAffinity();
        }
        Win.SetWindowPos(Canvas, -1, x, y, w, hh, 0x10 | 0x40);
        _regionGoal = default; _regionBubble = null; _view.Dirty();
        if (!moving) Log.Write($"placed on {info.szDevice} scale {scale} at {x},{y} {w}x{hh}");
    }

    public Gpu? Gpu => _gpu;
    public IReadOnlyList<Hit> Hits() => _ui?.Hits ?? [];
    public void CaptureAffinity() => Win.SetWindowDisplayAffinity(Canvas, _set.HideFromCapture ? 0x11u : 0);

    void PlaceInput()
    {
        var g = _view.Goal; var b = _view.BubbleGoal;
        if (g == _regionGoal && b == _regionBubble) return;
        _regionGoal = g; _regionBubble = b;
        if (g.Width <= 0) { Win.ShowWindow(Input, 0); return; }
        float pad = _view.Open ? 8 : 5;
        float l = g.X - pad, t = MathF.Max(0, g.Y - pad), r = (b is { } bb ? bb.X + bb.Width : g.X + g.Width) + pad, bt = MathF.Min(View.CanvasH, g.Y + g.Height + pad);
        int S(float v) => (int)MathF.Round(v * _scale);
        // Fully round so neighbouring pixels stay clickable for the window underneath.
        int rad = S(MathF.Min(g.Height + 2 * pad, 76));
        nint rgn = Win.CreateRoundRectRgn(0, 0, S(g.X + g.Width + pad) - S(l), S(bt) - S(t), rad, rad);
        if (b is { } q)
        {
            nint c = Win.CreateRoundRectRgn(S(q.X - pad) - S(l), 0, S(r) - S(l), S(bt) - S(t), rad, rad);
            Win.CombineRgn(rgn, rgn, c, 2); Win.DeleteObject(c);
        }
        Win.SetWindowRgn(Input, rgn, false);
        Win.SetWindowPos(Input, -1, _ox + S(l), _oy + S(t), S(r) - S(l), S(bt) - S(t), 0x10 | 0x40);
    }

    /// <summary>The question someone is typing an answer to, while its card is the one on screen.</summary>
    Request? Typing => _view is { Open: true, Suppressed: false, Primary: { Kind: Kind.Request, Ref: Request { Typing: true } q } } ? q : null;
    public TypeBox Box => _type;
    public void Type(Request q, bool on)
    {
        if (on && q.Typing) { _type.Take(); return; }
        q.Typing = on; _view.Pinned = true; if (on) q.Expires = q.Asked.AddSeconds(570); else { _escAfter = _clock.Elapsed.TotalSeconds + 0.6; } _view.Dirty();
    }
    // ---- the search ----

    public TypeBox? SearchBox => _search;
    /// <summary>Opens the search with the cursor in it, or closes it when it is open already.</summary>
    public void Search(string text = "", bool toggle = true)
    {
        if (_view.Suppressed || !_set.Search) return; if (_find.On) { if (toggle) Close(); else { _find.Type(text); _search!.Say(text); } return; }
        _search ??= new TypeBox(Input, _inst, _set, true) { Hint = "Search this PC", Send = () => Choose(How.Open), Leave = Close, Changed = (_, t) => _find.Type(t), Key = SearchKey };
        OpenCard(true); _view.Hovering = false; _find.Start(text); _findAt = _clock.Elapsed.TotalSeconds; _had = false; _view.Dirty(); _view.Settle(); PlaceSearch(); _search.Take();
    }
    void Choose(How how) { if (_find.Now is { } f) _act.Choose(f, how); }
    public bool SearchKey(int k, bool ctrl, bool shift)
    {
        var f = _find.Now; switch (k)
        {
            case -1 or -2: _view.FindScroll(k == -1 ? -1 : 1); return true;
            case 0x26: _view.FindMove(0, -1); return true; case 0x28: _view.FindMove(0, 1); return true; case 0x21: _view.FindMove(0, _find.Grid ? -3 : -6); return true; case 0x22: _view.FindMove(0, _find.Grid ? 3 : 6); return true;
            case 0x25 when _find.Grid && !shift && !ctrl: _view.FindMove(-1, 0); return true; case 0x27 when _find.Grid && !shift && !ctrl: _view.FindMove(1, 0); return true;
            case 0x27 when f is { Sort: Sort.Folder } && !shift && !ctrl && _search!.AtEnd: string p = f.What.TrimEnd('\\') + "\\"; _search.Say(p); return true;
            case 0x09: _view.FindKind(shift ? -1 : 1); return true;
            case 0x0D when ctrl && shift: Choose(f is { Sort: Sort.App } ? How.Admin : How.Show); return true; case 0x0D when ctrl: Choose(How.Show); return true;
            case 0x43 when ctrl && shift: Choose(How.CopyPath); return true; case 0x43 when ctrl && !_search!.Selected && f != null: Choose(How.Copy); return true;
        }
        return false;
    }
    void PlaceSearch()
    {
        if (_search == null) return; if (!_find.On || !_view.Open || _view.Suppressed) { _search.Follow(null, "", default, _scale); return; } var a = _view.Field; int S(float v) => (int)MathF.Round(v * _scale);
        bool there = _clock.Elapsed.TotalSeconds - _findAt > 0.5; _search.Follow(_find, _find.Text, new() { L = _ox + S(a.X), T = _oy + S(a.Y), R = _ox + S(a.X + a.Width), B = _oy + S(a.Y + a.Height) }, _scale, there || !_wasMoving && _view.Main.Width > View.FindW - 4 ? (byte)255 : (byte)0);
    }

    void PlaceType()
    {
        PlaceSearch();
        if (Typing is not { } q || _find.On) { _type.Follow(null, "", default, _scale); return; } if (_wasMoving && !_type.Shown || Find("typebox") is not { } h) return; // the card settles first
        int S(float v) => (int)MathF.Round(v * _scale); _type.Follow(q, q.Draft, new() { L = _ox + S(h.Area.X), T = _oy + S(h.Area.Y), R = _ox + S(h.Area.X + h.Area.Width), B = _oy + S(h.Area.Y + h.Area.Height) }, _scale);
    }

    /// <summary>Other always-on-top windows can climb over us; this quietly climbs back.</summary>
    public void Raise()
    {
        Win.SetWindowPos(Canvas, -1, 0, 0, 0, 0, 0x13); if (_view.Goal.Width > 0) Win.SetWindowPos(Input, -1, 0, 0, 0, 0, 0x13); _type.Raise(); _search?.Raise();
    }

    // ---- loop ----

    public void Post(Action a) { _queue.Enqueue(a); Win.PostMessageW(Input, Win.WM_APP, 0, 0); }

    public void Run()
    {
        Thread.CurrentThread.Priority = ThreadPriority.Highest; // a few ms of work per frame, but it has to be on time
        while (!Quit)
        {
            while (Win.PeekMessageW(out var m, 0, 0, 0, 1)) { if (m.message == Win.WM_QUIT) { Quit = true; break; } Win.TranslateMessage(ref m); Win.DispatchMessageW(ref m); }
            while (_queue.TryDequeue(out var a)) try { a(); } catch (Exception e) { Log.Write("ui: " + e); }
            if (Quit) break;
            double now = _clock.Elapsed.TotalSeconds;
            if (now >= _nextSecond) { _nextSecond = Math.Floor(now) + 1; SecondTick?.Invoke(); if (_view.Ticking) _view.Dirty(); }
            Pointer(now); double due = _view.Due();
            bool frame = _view.IsDirty || _wasMoving || (_view.Ambient && now >= _nextAmbient);
            if (frame) { Frame(); continue; }
            if (_settledAt >= 0 && !_trimmed && now - _settledAt > 5 && !_view.Ambient) { _trimmed = true; _gpu?.Trim(); }
            double until = Math.Min(Math.Min(_nextSecond, now + due), _view.Ambient ? _nextAmbient : double.MaxValue);
            if (_enterAt >= 0 || _leaveAt >= 0 || _down || _view.Open) until = Math.Min(until, now + 0.03);
            Win.MsgWaitForMultipleObjectsEx(0, null, (uint)Math.Clamp((until - now) * 1000, 1, 1000), 0x1CFF, 4);
        }
    }

    void Frame()
    {
        if (_gpu == null || _ui == null) return;
        _gpu.WaitForFrame();
        double now = _clock.Elapsed.TotalSeconds, gap = now - _lastFrame;
        // After a pause the first step is one ordinary frame, not the whole pause.
        double dt = _wasMoving ? Math.Min(gap, 0.05) : 1 / 144.0;
        if (_wasMoving) FrameMs[Frames++ % FrameMs.Length] = gap * 1000;
        _lastFrame = now; _view.Now = now;
        bool moving = _view.Step(dt);
        _gpu.Begin();
        var p = _view.Paint();
        try { if (!_gpu.Present(ref p)) { Place(true); } }
        catch (Exception e) { Log.Write("gpu: " + e.Message); Place(true); }
        PaintMs = PaintMs * 0.95 + (_clock.Elapsed.TotalSeconds - now) * 1000 * 0.05;
        _view.Guard();
        if (_wasMoving && !moving) _settledAt = now; else if (moving) _settledAt = -1;
        if (moving) _trimmed = false;
        if (moving != _wasMoving) _gpu.Boost(moving);
        _wasMoving = moving; _nextAmbient = now + (_view.Reduced ? 0.25 : _view.Sweeping ? 0.011 : 0.032);
        PlaceInput(); PlaceType();
    }

    public void ResetFrameStats() { Frames = 0; Array.Clear(FrameMs); }

    // ---- pointer ----

    Vector2 ToCanvas(int sx, int sy) => new((sx - _ox) / _scale, (sy - _oy) / _scale);
    public RECT CanvasRect => new() { L = _ox, T = _oy, R = _ox + (int)MathF.Round(View.CanvasW * _scale), B = _oy + (int)MathF.Round(View.CanvasH * _scale) };

    /// <summary>Carried with Ctrl held down: it goes to the nearest edge under the pointer, and settles in a corner or the middle when it is close to one.</summary>
    bool _carry;
    void Carry(POINT p)
    {
        nint h = Win.MonitorFromPoint(p, 2); var to = Monitors().FirstOrDefault(m => m.H == h); if (to.H == 0) return; var r = to.I.rcMonitor;
        if (_set.Display != "cursor") _set.Display = (to.I.dwFlags & 1) != 0 ? "primary" : to.I.szDevice;
        double along = Math.Clamp((p.X - r.L) / (double)r.W, 0, 1); foreach (double stop in (double[])[0, 0.5, 1]) if (Math.Abs(along - stop) < 0.03) along = stop;
        _set.Along = Math.Round(along, 4); _set.Edge = p.Y > r.T + r.H / 2 ? "bottom" : "top"; Place(); _view.Dirty();
    }

    void Pointer(double now)
    {
        if (_enterAt >= 0 && now - _enterAt > 0.24 && !_down)
        {
            _enterAt = -1;
            if (_inside && _set.HoverOpens && !_view.Open) OpenCard(false);
        }
        if (_leaveAt >= 0 && now - _leaveAt > 0.32 && !_find.On) { _leaveAt = -1; if (!_inside && _view.Open && !_view.Pinned && !Blocked) Close(); }
        if (_down && !_carry && !_held && !_moved && now - _downTime > 0.55)
        {
            _held = true; // press and hold goes to wherever this is coming from
            if (_downHit is null && (_view.Open ? null : _view.Primary) is { } s) { _act.Jump(s); if (_view.Open) Close(); }
        }
        if (_view.Open && _view.Pinned)
        {
            // Never taking focus means no focus-lost event, so look at the buttons directly while pinned.
            bool click = (Win.GetAsyncKeyState(1) & 1) != 0, esc = (Win.GetAsyncKeyState(0x1B) & 1) != 0;
            if (_find.On)
            {
                // Like a menu: a click anywhere else, or another window coming to the front, closes it.
                bool mine = _search is { Focused: true }; if (mine) _had = true; else if (_had && Win.GetForegroundWindow() is not 0 and var fg && fg != Input && !_down) { Close(); return; }
                if (esc && !mine || click && !_inside && !_down && !Over(_search!.Window)) Close(); return;
            }
            if (Typing != null || now < _escAfter) return; // the text field has its own Esc, and a click elsewhere may be to look something up
            if (esc || (click && !_inside && !_down)) { if (Blocked) { if (esc) _act.Release((Request)_view.Primary!.Value.Ref!); } else Close(); }
        }
        if (_justAnswered >= 0 && !_find.On && now - _justAnswered > 0.5) { _justAnswered = -1; if (!_inside && _view.Open && !Blocked) Close(); } // the next question may already be here
    }

    static bool Over(nint w) { Win.GetCursorPos(out var p); return Win.GetWindowRect(w, out var r) && p.X >= r.L && p.X < r.R && p.Y >= r.T && p.Y < r.B; }

    /// <summary>An unanswered request holds the card open until it is answered, passed on or expires.</summary>
    bool Blocked => _view.Primary is { Kind: Kind.Request } && _set.OpenOnRequest;

    public void OpenCard(bool pinned, string? focus = null)
    {
        if (_view.Suppressed) return;
        if (!_view.Open) { _view.Focus = focus; Win.GetAsyncKeyState(1); Win.GetAsyncKeyState(0x1B); } else if (focus != null) _view.Focus = focus;
        _view.Open = true; _view.Pinned |= pinned; _view.Dirty();
    }

    public void Close() => Close(true);
    /// <param name="back">Whether the keyboard goes back to where it was before the search.</param>
    public void Close(bool back)
    {
        if (_search != null) _search.GiveBack = back;
        if (!_view.Open) return;
        if (_find.On) { _find.End(); _escAfter = _clock.Elapsed.TotalSeconds + 0.6; PlaceSearch(); _view.Dirty(); if (Blocked) return; } // a question that came meanwhile gets its turn
        else foreach (var k in _hub.Slots().Select(s => s.Key).ToList()) if (_view.WasShown(k)) { if (k == "away") _act.MissedSeen(); else _hub.MarkSeen(k); }
        _view.Open = false; _view.Pinned = false; _view.Focus = null; _view.ScrubTo = null; _view.Dirty(); _hub.Untell("check"); // an answer to a question, not something to keep
    }

    public void Answered() { _justAnswered = _clock.Elapsed.TotalSeconds; if (_hub.Requests.Count == 0) _view.Pinned = false; _view.Dirty(); }

    string? HitAt(Vector2 p) => _ui!.Hits.LastOrDefault(h => h.Area.Contains(p.X, p.Y)) is { Id: not null } h ? h.Id : null;

    /// <summary>Asked when Windows wants to shut down or sign out. True: there is work that would be lost.</summary>
    public Func<nint, bool>? Hold;
    /// <summary>Files dropped on the island, and one of its files being dragged away.</summary>
    public Action<nint>? Dropped; public Action<string>? DragOut;

    nint Proc(nint hwnd, uint msg, nint w, nint l)
    {
        if (hwnd != Input) return msg == Win.WM_MOUSEACTIVATE ? 3 : Win.DefWindowProcW(hwnd, msg, w, l);
        try
        {
            switch (msg)
            {
                case Win.WM_MOUSEACTIVATE: return 3;
                case Win.WM_MOUSEMOVE: Move(); return 0;
                case Win.WM_MOUSELEAVE:
                    _tracking = false; if (_down) return 0;
                    _inside = false; _enterAt = -1; _leaveAt = _clock.Elapsed.TotalSeconds; _view.Hovering = false; _ui!.Hover = null; _view.Dirty(); return 0;
                case Win.WM_LBUTTONDOWN or Win.WM_LBUTTONDBLCLK: Down(); return 0;
                case Win.WM_LBUTTONUP: Up(); return 0;
                case Win.WM_CAPTURECHANGED: if (_down) { _down = false; if (_carry) { _carry = false; _set.Save(); } _view.Drag(0, false); _view.ScrubTo = null; _ui!.Pressed = null; } return 0;
                case Win.WM_RBUTTONUP: _act.Menu(); return 0;
                case Win.WM_MOUSEWHEEL:
                    float d = (short)((w >> 16) & 0xFFFF) / 120f;
                    if (_view.FindScroll(d) || _view.ScrollRequest(-d * 40)) return 0;
                    if (_set.ScrollVolume && _view.Primary is not { Kind: Kind.Request }) _view.ShowVolume(_act.Volume(d * 0.02f));
                    return 0;
                case Win.WM_DISPLAYCHANGE or Win.WM_DPICHANGED: Post(() => Place()); break;
            }
            Message?.Invoke(msg, w, l);
            if (msg == 0x233) { Dropped?.Invoke(w); return 0; } // WM_DROPFILES
            if (msg == Win.WM_QUERYENDSESSION) return Hold?.Invoke(l) == true ? 0 : 1;
        }
        catch (Exception e) { Log.Write("input: " + e); }
        return Win.DefWindowProcW(hwnd, msg, w, l);
    }

    void Move()
    {
        Win.GetCursorPos(out var sp); var p = ToCanvas(sp.X, sp.Y); double now = _clock.Elapsed.TotalSeconds;
        if (!_tracking) { var t = new TRACKMOUSEEVENT { cbSize = Marshal.SizeOf<TRACKMOUSEEVENT>(), dwFlags = 2, hwnd = Input }; Win.TrackMouseEvent(ref t); _tracking = true; }
        if (!_inside) { _inside = true; _leaveAt = -1; if (!_view.Open) _enterAt = now; _view.Hovering = true; _view.Dirty(); }
        _view.Pointer = p;
        if (_down)
        {
            var d = p - _downAt;
            if (!_moved && d.Length() > 5) _moved = true;
            if (_carry) { if (_moved) Carry(sp); return; }
            if (_downHit is { } id && Find(id) is { Scrub: { } sc } h) { sc(Math.Clamp((p.X - h.Area.X) / h.Area.Width, 0, 1)); return; }
            if (_moved && _downHit is { } file && file.StartsWith("note:shelf:", StringComparison.Ordinal) && DragOut != null) { _down = false; _downHit = null; _ui!.Pressed = null; Win.ReleaseCapture(); DragOut(file[11..]); _view.Dirty(); return; }
            if (_moved && _find.On && _downHit is { } row && row.StartsWith("find:") && int.TryParse(row[5..], out int n) && n < _find.Rows.Count) { if (_find.Rows[n] is { IsFile: true } x) { _down = false; _downHit = null; _ui!.Pressed = null; Win.ReleaseCapture(); _act.Drag(x.What); } return; }
            if (_moved && !_held && _downHit is null && !_view.Open && _view.Primary is { Kind: Kind.Media }) _view.Drag(d.X, true);
            return;
        }
        var hit = HitAt(p); if (hit != _ui!.Hover) { _ui.Hover = hit; if (_find.On && hit != null && hit.StartsWith("find:") && int.TryParse(hit[5..], out int at) && at < _find.Rows.Count) _find.At = at; _view.Dirty(); }
    }

    Hit? Find(string id) { foreach (var h in _ui!.Hits) if (h.Id == id) return h; return null; }

    void Down()
    {
        Win.GetCursorPos(out var sp); _downAt = ToCanvas(sp.X, sp.Y); _down = true; _moved = _held = false; _downTime = _clock.Elapsed.TotalSeconds; _enterAt = -1;
        _downHit = HitAt(_downAt); _carry = !_view.Open && Win.GetAsyncKeyState(0x11) < 0; _ui!.Pressed = _downHit; Win.SetCapture(Input);
        if (_downHit is { } id && Find(id) is { Scrub: { } sc } h) sc(Math.Clamp((_downAt.X - h.Area.X) / h.Area.Width, 0, 1));
        _view.Dirty();
    }

    void Up()
    {
        if (!_down) return;
        Win.GetCursorPos(out var sp); var p = ToCanvas(sp.X, sp.Y); _down = false; _ui!.Pressed = null; bool carried = _carry; _carry = false; Win.ReleaseCapture();
        if (carried) { if (_moved) { _set.Save(); Log.Write($"moved to {_set.Edge} {_set.Along} on {_set.Display}"); } return; }
        float dx = p.X - _downAt.X; var hit = _downHit; _downHit = null;
        if (_view.ScrubTo is { } f) { _view.ScrubTo = null; _act.MediaSeek(f); _view.Dirty(); return; }
        if (hit != null) { if (HitAt(p) == hit && Find(hit) is { } h) h.Click(); _view.Dirty(); return; }
        if (_moved && !_view.Open)
        {
            _view.Drag(0, false);
            if (_view.Primary is { Kind: Kind.Media } && MathF.Abs(dx) > 44) { if (dx < 0) _act.MediaNext(); else _act.MediaPrev(); }
            return;
        }
        if (_held) return;
        if (!_view.Open) OpenCard(true, _view.BubbleGoal is { } b && b.Contains(p.X, p.Y) ? _view.Secondary?.Key : null);
        else _view.Pinned = true;
        _view.Dirty();
    }

    public void Dispose() { _type.Dispose(); _search?.Dispose(); _ui?.Dispose(); _gpu?.Dispose(); Win.DestroyWindow(Canvas); Win.DestroyWindow(Input); }
}
