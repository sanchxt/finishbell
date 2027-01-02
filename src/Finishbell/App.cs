using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Finishbell.Island;
using Finishbell.Render;
using Finishbell.Services;
using Microsoft.Win32;
using Vortice.Direct2D1;
using Vortice.Mathematics;

namespace Finishbell;

sealed partial class App : IActions
{
    public const string Name = "Finishbell";
    readonly Settings _set = Settings.Load(); readonly Hub _hub; readonly Host _host; readonly Media _media; readonly Lyrics _lyrics; readonly Audio _audio = new(); readonly Images _img; readonly Agents _agents; readonly Api _api; readonly Away _away; readonly Week _week; readonly Phone _phone; readonly Watch _watch; readonly Github _github; readonly Updates _updates; readonly Awake _awake; readonly Care _care; readonly Pickup _pickup; readonly Stuck _stuck; readonly Resume _resume; readonly Browsers _browsers; readonly Live _live; readonly Shelf _shelf; readonly Weather _weather; readonly Calendars _calendars; readonly Send _send; readonly Pops _pops; readonly Until _until; readonly Night _night; readonly Fix _fix; readonly Recipes _recipes; readonly Machines _machines; readonly Chat _chat;
    List<string> _scenes = []; string? _scene; (CountDown Timer, bool Off)? _power; string _why = "closed by Windows or another program";
    readonly FileList _names; readonly Find _find; readonly Icons _icons; DateTime _found; bool _searchTaken;
    readonly WinEventProc _fore; nint _icon; bool _full; int _tick; bool _keysOn;
    static readonly uint TaskbarCreated = Win.RegisterWindowMessageW("TaskbarCreated");

    public App()
    {
        Host? h = null; _hub = new Hub(a => h!.Post(a)); _img = new Images(() => h?.Gpu); _names = new FileList(_set, () => _full); _find = new Find(_hub, _set, _names, Deeds); _icons = new Icons(_hub, () => h?.Gpu);
        _host = h = new Host(_hub, _set, _find, _ => this);
        _lyrics = new Lyrics(_hub, _set); _media = new Media(_hub, _lyrics.Follow); _agents = new Agents(_hub, _set, () => _full); _api = new Api(Route); _away = new Away(_hub, _set); _week = new Week(_hub, _set); _phone = new Phone(_set); _chat = new Chat(_set); _fix = new Fix(_hub); _night = new Night(_hub, PowerSoon, (a, b, bad) => Out(a, b, false, bad)); _until = new Until(_hub); _watch = new Watch(_hub, _set, _until, _recipes = new Recipes(_hub, _set)); _machines = new Machines(_hub, _set, _agents); _github = new Github(_hub, _set); _updates = new Updates(_set, _hub, Quiet, f => _host.OpenCard(true, f));
        _awake = new Awake(_hub, _set, () => _set is { Phone: true, PhoneAnswer: true }); _care = new Care(_hub, _set, _awake, () => _night.On && _night.Waiting > 0 ? (_night.Waiting, _night.When) : null); _pickup = new Pickup(_hub, _set, SceneOpen, id => _night.Owns(id)); _stuck = new Stuck(_hub, _set, j => { Win.Focus(j.Window); _host.Close(); }); _resume = new Resume(_hub, _set); _browsers = new Browsers(_hub); _live = new Live(_hub, _set, f => OnUi(f), PhoneMore, PhoneDoes); _shelf = new Shelf(_hub, _set, () => _host.Input); _send = new Send(_hub, _set, _shelf, () => _host.Input, f => _host.OpenCard(true, f)); _shelf.ToPhone = () => _send.Start([.. _shelf.Files]); _host.Dropped = Dropped; _pops = new Pops(_hub, _set, _audio, _awake, _host.View); _host.DragOut = _shelf.DragOut; _weather = new Weather(_hub, _set); _calendars = new Calendars(_hub, _set);
        void Tell(string plain, string named, bool urgent) => Out(plain, named, urgent, false);
        _care.Found += t => Tell(t.Title, $"{t.Title}. {t.Detail}", true); _stuck.Told += (a, b) => { Sound(Moment.Ask); Tell(a, b, true); }; _resume.Told += (a, b) => Tell(a, b, false); _pickup.Told += (a, b) => { _phone.Notify(a, b, true, true); _chat.Tell(a, b, true); };
        _awake.LimitEnds = () => _resume.Waiting || _night.On; _agents.Limited += _resume.Hit; _agents.Active += _resume.Moved; _host.Hold = Holding; _pickup.Watch();
        _agents.Raise += q => { if (_set.OpenOnRequest) _host.OpenCard(true); Sound(Moment.Ask); Keys(); const string asks = "A coding agent needs your permission"; string who = $"{q.Session.AgentName} needs you in {q.Session.Project}"; _chat.Tell(asks, who, _away.Gone); if (!_away.Gone && !_set.PhoneAlways) return;
            if (_set.PhoneAnswer && q.Questions == null) _phone.Ask(q, yes => _hub.Post(() => { if (_hub.Requests.Contains(q)) { Log.Write("answered from the phone"); Answer(q, yes); } })); else if (!(_set.PhoneAnswer && _phone.Choose(q, s => _hub.Post(() => { if (!_hub.Requests.Contains(q)) return; Log.Write("answered from the phone"); q.Answers.Clear(); q.Answers[Hub.Str((JsonObject)q.Questions!["questions"]![0]!, "question") ?? ""] = [s]; AnswerQuestion(q); })))) _phone.Notify(asks, who, true, false); };
        _agents.Remote = () => _away.Gone && (_set is { Phone: true, PhoneAnswer: true } || _set is { PhoneView: true, PhoneAgents: true } && _live.Watched);
        _agents.Needs += s => { Sound(Moment.Ask); Out("A coding agent is waiting for you", $"{s.AgentName} is waiting for you in {s.Project}", true, false); };
        _hub.Announce += (_, _, p) => { if (p != Phase.Running) Sound(p == Phase.Done ? Moment.Done : Moment.Failed); };
        _phone.Page = () => _live.Page(); _hub.Announce += Note; _hub.Finished += AndThen;
        _hub.Changed += Keys; _hub.Changed += _live.News;
        _host.Message += OnMessage; _host.SecondTick += Second; _widget = new(_host, _set, this) { Menu = WidgetMenu };
        _fore = (_, ev, w, obj, _, _, _) => { if (obj == 0) Foreground(); };
    }

    public void Run()
    {
        _api.Start(); Tray(0); Motion();
        Win.SetWinEventHook(3, 3, 0, _fore, 0, 0, 2); // foreground changes
        if (_set.Media) _ = _media.Start(); Task.Run(_agents.CodexLimitsFromDisk);
        if (_set.Hotkeys) RegisterOpenKey(true); SearchKeys();
        if (DataFolder.Problem.Length > 0) { _set.Welcomed = true; _hub.Tell(new Notice { Key = "data", Title = "Your data folder", Icon = "\uE7BA", Priority = 80, Rows = { new("why", DataFolder.Problem.Split(": ", 2)[0].Split(". ", 2)[0], DataFolder.Problem.Split([": ", ". "], 2, StringSplitOptions.None).Last()) } }); } else if (DataFolder.Moved && !_test) OpenSettings("--page About");
        if (!_set.Welcomed) { _set.Welcomed = true; _set.Save(); OpenSettings("--welcome"); }
        _hub.Usual.On = _set.LearnTimes; _hub.Usual.Load(); _away.Load(); _week.Load(); _watch.Start(); _github.Start(); _updates.Start(); _live.Follow(); _shelf.Follow(); _calendars.Load(); _pops.Start(() => _host.Input); VolumeKeys(); Rescan(); _night.Load(); _pickup.Start(); _machines.Follow();
        Log.Write($"started, port {_api.Port}");
        _host.Run();
        _machines.Close(); _send.Stop("Finishbell closes"); _awake.Stop(); _names.Stop(); _week.Save(); Tray(2); foreach (var r in _hub.Requests) r.Answer.TrySetResult(null); _widget.Dispose(); _host.Dispose(); Log.Write("stopped: " + _why);
    }

    /// <summary>Starts a new copy, which waits for this one to close. The settings window closes too, because its files move as well.</summary>
    void Again(string why)
    {
        _why = "starts again, because " + why; if (_settings is { HasExited: false } && _settings.MainWindowHandle is not 0 and var w) Win.PostMessageW(w, Win.WM_CLOSE, 0, 0);
        _ = Task.Delay(300).ContinueWith(_ => _hub.Post(() => { Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--moved") { UseShellExecute = false }); _host.Quit = true; })); // the answer goes out first
    }

    async Task<(int, JsonNode?)> DataCall(JsonObject b)
    {
        string op = Hub.Str(b, "op") ?? ""; var (to, wrong, found) = await Task.Run(() => DataFolder.Look(Hub.Str(b, "folder") ?? "")); bool same = string.Equals(to, Settings.Data, StringComparison.OrdinalIgnoreCase), home = string.Equals(to, Settings.Home, StringComparison.OrdinalIgnoreCase);
        if (wrong == null && op == "use" && !found) wrong = "There is no data of Finishbell in that folder"; if (wrong == null && op == "move" && found && !home) wrong = "There is already data of Finishbell in that folder";
        if (wrong != null) return (409, new JsonObject { ["error"] = wrong }); if (op is "move" or "use" && !same) { DataFolder.Ask(to, op == "use"); await OnUi(() => { Again("the data folder changes"); return 0; }); }
        return (200, new JsonObject { ["folder"] = to, ["found"] = found && !home, ["same"] = same });
    }

    void Motion() { Win.SystemParametersInfoW(0x1042, 0, out int on, 0); _host.View.Reduced = on == 0; }
    void Sound(Moment m) { if (_set.Sounds && !Muted) Chime.Play(_set.Sound, m); }
    bool Muted => _set.Muted > DateTime.UtcNow;
    static DateTime? MuteEnd(DateTime? d) => d is not { } t ? null : t.Year >= 9999 ? DateTime.MaxValue : t.ToUniversalTime() is var u && u > DateTime.UtcNow ? u : null;
    static readonly int[] MuteMinutes = [30, 60, 120, 240, 480];

    // ---- once a second ----

    void Second()
    {
        _hub.Tick(); _away.Tick(); _week.Tick(_away.Gone); PowerTick(); _awake.Tick(); _care.Tick(); _pickup.Tick(); _stuck.Tick(); _resume.Tick(); _night.Tick(); _fix.Tick(); Reason(); if (++_tick % 30 == 0) _agents.DropStaleLimits(); _agents.ClaudeStops(); if (_tick % 5 == 0) _agents.CodexStops();
        if (_set.Github && _tick % 5 == 0) foreach (var s in _hub.Sessions.Values) if (s.On.Length == 0) _github.Folder(s.Cwd);
        _updates.Tick(); _phone.Follow(_away.Gone, [.. _hub.Jobs.Values.Where(j => j.Phase == Phase.Running && j.Icon is not ("scene" or "update"))], j => _hub.Post(() => { Log.Write("stop from the phone"); Stop(j); })); _weather.Tick(_away.Gone); _calendars.Tick(_away.Gone); _send.Tick(); _pops.Tick(); _names.Tick(); if (_find.On) _found = DateTime.UtcNow; else if (_found != default && DateTime.UtcNow - _found > TimeSpan.FromSeconds(30)) { _found = default; _icons.Drop(); }
        if (_set.Display == "cursor" && !_host.View.Open) _host.Place();
        Foreground(); if (_tick % 5 == 0) _host.Raise(); _widget.Refresh(_full);
    }

    void Foreground()
    {
        nint f = Win.GetForegroundWindow();
        bool full = _set.HideInFullscreen && Fullscreen(f);
        if (full != _full)
        {
            _full = full; VolumeKeys(); SearchKeys(); _host.View.Suppressed = full; if (full) { foreach (var r in _hub.Requests.Where(r => !(r.Remote && _away.Gone)).ToList()) r.Answer.TrySetResult(null); _host.Close(); }
            _host.View.Dirty(); _widget.Refresh(full);
        }
        _widget.Front(f);
        // Someone who switches to the terminal wants to answer there. Codex only shows its own prompt once the island lets go.
        if (!_set.AskWhenAgentFocused) foreach (var r in _hub.Requests.Where(r => !(r.Remote && _away.Gone) && r.Session is { Desktop: false } s && s.Window == f && f != 0).ToList()) Release(r);
        // Going back to the agent's own window counts as having seen its result.
        foreach (var s in _hub.Sessions.Values) if (!s.Seen && s.Window == f && f != 0) { s.Seen = true; _hub.Touch(); }
    }

    bool Fullscreen(nint f)
    {
        if (f == 0 || f == _host.Canvas || f == _host.Input) return false;
        return Win.MonitorFromWindow(f, 2) == _host.Monitor && Win.IsWindowVisible(f) && Covers(f, _host.MonitorRect);
    }
    static bool Covers(nint f, RECT m)
    {
        if (!Win.GetWindowRect(f, out var r) || r.L > m.L || r.T > m.T || r.R < m.R || r.B < m.B) return false;
        if (Win.ClassName(f) is "Progman" or "WorkerW" or "Shell_TrayWnd" or "XamlExplorerHostIslandWindow" or "Windows.UI.Core.CoreWindow" or "ForegroundStaging") return false;
        // A maximised window also covers the monitor when the taskbar hides itself, but it keeps its caption.
        return (Win.GetWindowLongPtrW(f, -16) & 0x01000000) == 0 || (Win.GetWindowLongPtrW(f, -16) & 0x00C00000) != 0x00C00000;
    }

    /// <summary>A game or film on any screen, also while you type on another one.</summary>
    bool AnyFullscreen()
    {
        var done = new HashSet<nint>(); bool any = false; var mi = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
        // From the front to the back. On each screen the first window that fills it hides whatever is behind.
        Win.EnumWindows((h, _) =>
        {
            if (!Win.IsWindowVisible(h) || Win.IsIconic(h) || (Win.GetWindowLongPtrW(h, -20) & 0x08000020) != 0 || Win.DwmGetWindowAttribute(h, 14, out int cloaked, 4) == 0 && cloaked != 0) return true; // overlays that cannot be clicked or focused do not count
            nint mon = Win.MonitorFromWindow(h, 0); if (mon == 0 || done.Contains(mon) || !Win.GetMonitorInfoW(mon, ref mi) || !Win.GetWindowRect(h, out var r)) return true;
            var w = mi.rcWork; if (r.L > w.L || r.T > w.T || r.R < w.R || r.B < w.B) return true; done.Add(mon); any |= Covers(h, mi.rcMonitor); return !any;
        }, 0);
        return any;
    }

    // ---- window messages, tray, shortcuts ----

    void OnMessage(uint msg, nint w, nint l)
    {
        if (msg == TaskbarCreated) Tray(0);
        else if (msg == Win.WM_APP + 1 && (l & 0xFFFF) is 0x202 or 0x205) { if ((l & 0xFFFF) == 0x202) { if (_host.View.Open) _host.Close(); else _host.OpenCard(true); } else Menu(); }
        else if (msg == Win.WM_SETTINGCHANGE) { Motion(); _host.Place(); System.Globalization.CultureInfo.CurrentCulture.ClearCachedData(); _host.View.Dirty(); } // the taskbar may have moved
        else if (msg == 0x1E) { TimeZoneInfo.ClearCachedData(); _host.View.Dirty(); } // WM_TIMECHANGE: a new time or time zone
        else if (msg == Win.WM_HOTKEY) Key((int)w);
        else if (msg == Win.WM_POWERBROADCAST) { _pops.Power(w, l); if (w is 0x12 or 0x7) _machines.Woke(); }
        else if (msg == Win.WM_CLOSE) _host.Quit = true;
        else if (msg == 0x16 && w == 0) { _pickup.Thaw(); }
        else if (msg == 0x16 && w != 0) { _why = "Windows is shutting down or signing out"; _host.Quit = true; } // WM_ENDSESSION
    }

    /// <summary>Said on Windows' own "these apps are preventing shutdown" screen, where "Shut down anyway" always stays possible.</summary>
    string _reason = ""; bool _leaving;
    void Reason()
    {
        var work = _set.WarnShutdown && !_leaving ? _awake.Work() : []; string t = work.Count == 0 ? "" : Hub.Clip(work[0], 60) + (work.Count == 1 ? " is still running" : $" and {work.Count - 1} more are still running"); if (t == _reason) return; _reason = t;
        if (t.Length > 0) ShutdownBlockReasonCreate(_host.Input, t); else ShutdownBlockReasonDestroy(_host.Input);
    }
    bool Holding(nint l) { _pickup.Freeze(); Reason(); return _reason.Length > 0 && (l & 1) == 0 && (l & 0x40000000) == 0; } // 1: only this app should close, for an update. 0x40000000: there is no way to say no
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool ShutdownBlockReasonCreate(nint h, string why); [DllImport("user32.dll")] static extern bool ShutdownBlockReasonDestroy(nint h);

    void Tray(uint op)
    {
        if (_icon == 0) _icon = Win.LoadImageW(Win.GetModuleHandleW(null), 32512, 1, 0, 0, 0x40);
        var d = new NOTIFYICONDATA { cbSize = Marshal.SizeOf<NOTIFYICONDATA>(), hWnd = _host.Input, uID = 1, uFlags = 7, uCallbackMessage = Win.WM_APP + 1, hIcon = _icon, szTip = Name, szInfo = "", szInfoTitle = "" };
        Win.Shell_NotifyIconW(op, ref d);
    }

    static readonly (string Name, string Edge, double Along)[] Spots = [("Top left", "top", 0), ("Top middle", "top", 0.5), ("Top right", "top", 1), ("Bottom left", "bottom", 0), ("Bottom middle", "bottom", 0.5), ("Bottom right", "bottom", 1)];
    public void Menu()
    {
        nint m = Win.CreatePopupMenu();
        if (_set.Search) Win.AppendMenuW(m, 0, 10, "Search" + (_searchTaken ? "" : "\t" + _set.SearchKeys)); Win.AppendMenuW(m, 0, 1, "Settings"); Win.AppendMenuW(m, 0x800, 0, null);
        nint t = Win.CreatePopupMenu(); foreach (int n in new[] { 1, 5, 10, 15, 25, 45, 60 }) Win.AppendMenuW(t, 0, 100 + n, n == 1 ? "1 minute" : $"{n} minutes");
        Win.AppendMenuW(m, 0x10, t, "Start a timer");
        nint wa = Win.CreatePopupMenu(); var open = Apps.Open().Where(w => w.App.Length > 0).Take(18).ToList(); for (int i = 0; i < open.Count; i++) Win.AppendMenuW(wa, 0, 400 + i, Hub.Clip(Until.Short(open[i].Title, open[i].App), 60)!.Replace("&", "&&")); if (open.Count > 0) Win.AppendMenuW(m, 0x10, wa, "Tell me when it is done"); else Win.DestroyMenu(wa);
        nint sc = Win.CreatePopupMenu(); var names = Scenes.Names(); for (int i = 0; i < names.Count && i < 100; i++) Win.AppendMenuW(sc, 0, 200 + i, "Open " + names[i]);
        if (names.Count > 0) Win.AppendMenuW(sc, 0x800, 0, null); Win.AppendMenuW(sc, 0, 4, "Save what is open now"); string? cur = Scenes.Current(); Win.AppendMenuW(sc, cur == null ? 1u : 0, 5, cur == null ? "Close scene" : "Close " + cur);
        Win.AppendMenuW(m, 0x10, sc, "Scenes"); if (_set.Send) Win.AppendMenuW(m, 0, 6, "Send to or from your phone"); Win.AppendMenuW(m, 0, 12, "Queue" + (_night.Waiting is > 0 and var qn ? $"\t{qn} waiting" : "")); Win.AppendMenuW(m, 0, 7, "Can I leave?"); Win.AppendMenuW(m, 0x800, 0, null);
        if (!_set.Sounds) Win.AppendMenuW(m, 1, 0, "Notification sounds are off");
        else if (Muted) Win.AppendMenuW(m, 0, 50, "Unmute notification sounds" + (_set.Muted == DateTime.MaxValue ? "" : $"\tMuted until {_set.Muted!.Value.ToLocalTime():t}"));
        else
        {
            nint mu = Win.CreatePopupMenu(); for (int i = 0; i < MuteMinutes.Length; i++) Win.AppendMenuW(mu, 0, 51 + i, MuteMinutes[i] switch { < 60 and var n => $"For {n} minutes", 60 => "For 1 hour", var n => $"For {n / 60} hours" });
            Win.AppendMenuW(mu, 0x800, 0, null); Win.AppendMenuW(mu, 0, 59, "Until I unmute"); Win.AppendMenuW(m, 0x10, mu, "Mute notification sounds");
        }
        nint aw = Win.CreatePopupMenu(); var till = _awake.Until; Win.AppendMenuW(aw, _set.KeepAwake ? 8u : 0, 30, "While work is running"); Win.AppendMenuW(aw, 0x800, 0, null); foreach (int h in new[] { 1, 2, 4, 8 }) Win.AppendMenuW(aw, 0, 30 + h, h == 1 ? "For 1 hour" : $"For {h} hours"); Win.AppendMenuW(aw, till == DateTime.MaxValue ? 8u : 0, 39, "Until I switch it off"); if (till != null && till != DateTime.MaxValue) Win.AppendMenuW(aw, 8, 39 + 1, $"Until {till.Value.ToLocalTime():t}");
        Win.AppendMenuW(m, 0x10, aw, "Stay awake");
        nint mv = Win.CreatePopupMenu(); Win.AppendMenuW(mv, _set.Media ? 8u : 0, 3, "Show media"); Win.AppendMenuW(mv, _set.Widget ? 8u : 0, 11, "Desktop widget"); Win.AppendMenuW(mv, 0x800, 0, null); for (int i = 0; i < Spots.Length; i++) { if (i == 3) Win.AppendMenuW(mv, 0x800, 0, null); Win.AppendMenuW(mv, _set.Edge == Spots[i].Edge && Math.Abs(_set.Along - Spots[i].Along) < 0.01 ? 8u : 0, 20 + i, Spots[i].Name); }
        Win.AppendMenuW(m, 0x10, mv, "View");
        var up = _updates.MenuItem; Win.AppendMenuW(m, 0x800, 0, null); Win.AppendMenuW(m, up.On ? 0 : 1u, 8, up.Text); Win.AppendMenuW(m, 0, 9, "Quit " + Name);
        Win.GetCursorPos(out var p); Win.SetForegroundWindow(_host.Input);
        int c = Win.TrackPopupMenuEx(m, 0x100 | 0x80, p.X, p.Y, _host.Input, 0); Win.DestroyMenu(m);
        if (c == 10) _host.Search(toggle: false); else if (c == 11) { _set.Widget = !_set.Widget; Apply(); } else if (c == 12) OpenSettings("--page Queue"); else if (c == 1) OpenSettings(); else if (c == 8) _updates.Click(); else if (c == 9) { _why = "Quit in the tray menu"; _host.Quit = true; } else if (c >= 400) Watch(open[c - 400].Window); else if (c >= 200) SceneOpen(names[c - 200]); else if (c > 100) _hub.StartTimer(TimeSpan.FromMinutes(c - 100));
        else if (c == 6) { if (_send.Start() is { } no) _host.View.Announce("send", no, Phase.Failed); } else if (c == 7) LeaveCheck(); else if (c == 30) { _set.KeepAwake = !_set.KeepAwake; Apply(); } else if (c is > 30 and < 39) _awake.Until = DateTime.UtcNow.AddHours(c - 30); else if (c is 39 or 40) _awake.Until = c == 40 || _awake.Until == DateTime.MaxValue ? null : DateTime.MaxValue;
        else if (c is >= 20 and < 26) { (_, _set.Edge, _set.Along) = Spots[c - 20]; Apply(); } else if (c == 4) SceneSave(); else if (c == 5) SceneClose();
        else if (c == 3) { _set.Media = !_set.Media; Apply(); }
        else if (c is >= 50 and < 60) { _set.Muted = c == 50 ? null : c == 59 ? DateTime.MaxValue : DateTime.UtcNow.AddMinutes(MuteMinutes[c - 51]); Apply(); }
    }

    void WidgetMenu()
    {
        nint m = Win.CreatePopupMenu(); Win.AppendMenuW(m, _set.WidgetOnTop ? 8u : 0, 1, "Keep above other windows"); Win.AppendMenuW(m, 0, 2, "Choose what it shows"); Win.AppendMenuW(m, 0x800, 0, null); Win.AppendMenuW(m, 0, 3, "Hide widget");
        Win.GetCursorPos(out var p); Win.SetForegroundWindow(_host.Input); int c = Win.TrackPopupMenuEx(m, 0x100 | 0x80, p.X, p.Y, _host.Input, 0); Win.DestroyMenu(m);
        if (c == 1) { _set.WidgetOnTop = !_set.WidgetOnTop; Apply(); } else if (c == 2) OpenSettings("--page \"Open card\""); else if (c == 3) { _set.Widget = false; Apply(); }
    }

    void LeaveCheck() { _care.Show(); _host.OpenCard(true, "note:check"); }

    /// <summary>Nothing would be lost by closing for a moment. When nobody asked for it, it also stays out of the way of whoever is looking.</summary>
    bool Quiet(bool asked) => _hub.Requests.Count == 0 && !_night.On && _hub.Timers.All(t => t.Rang && asked) && _power == null && _hub.Jobs.Values.All(j => j.Phase != Phase.Running || j.Elsewhere) && _hub.Sessions.Values.All(s => s.State is not (AgentState.Working or AgentState.Waiting) || s.On.Length > 0)
        && (asked || !_host.View.Open && !_full && (_settings == null || _settings.HasExited) && !AnyFullscreen());

    void RegisterOpenKey(bool on) { Win.UnregisterHotKey(_host.Input, 1); if (on) Win.RegisterHotKey(_host.Input, 1, 0x4003, 'M'); }

    /// <summary>
    /// Windows has no switch for its own volume pop-up, but it only shows it for keys it gets to see. So while that is asked for, the volume keys come here,
    /// and go back by themselves when this app ends. In full screen, where the island hides, Windows keeps them.
    /// </summary>
    void SearchKeys()
    {
        // Given back in full screen, where the island hides and a game may want them.
        string want = _set.Search && !_full && Hotkey(_set.SearchKeys) != null ? _set.SearchKeys : ""; if (want == _searchKeys && !_searchTaken) return; Win.UnregisterHotKey(_host.Input, 4); _searchKeys = want; _searchTaken = false;
        if (Hotkey(want) is { } k && !Win.RegisterHotKey(_host.Input, 4, k.Mods | 0x4000, k.Key)) _searchTaken = true;
    }
    string _searchKeys = "";
    /// <summary>Ctrl+Shift+Space, Alt+F2 and so on. Nothing that would take an ordinary key away from every other program.</summary>
    public static (uint Mods, uint Key)? Hotkey(string s)
    {
        uint mods = 0, key = 0; foreach (var p in s.Split('+', StringSplitOptions.TrimEntries)) switch (p.ToLowerInvariant()) { case "alt": mods |= 1; break; case "ctrl": mods |= 2; break; case "shift": mods |= 4; break; case "win": mods |= 8; break; case "space": key = 32; break; case [(>= 'a' and <= 'z') or (>= '0' and <= '9')] c: key = char.ToUpperInvariant(c[0]); break; case ['f', ..] f when int.TryParse(f[1..], out int n) && n is >= 1 and <= 24: key = 0x6F + (uint)n; break; default: return null; }
        return key == 0 || (mods & ~4u) == 0 && key is < 0x70 ? null : (mods, key);
    }

    void VolumeKeys()
    {
        bool want = _set is { HideWindowsVolume: true, PopVolume: true } && !_full; if (want == _volumeKeys) return; _volumeKeys = want; _volumeTaken = false;
        for (int i = 0; i < 3; i++) if (!want) Win.UnregisterHotKey(_host.Input, 10 + i); else if (!Win.RegisterHotKey(_host.Input, 10 + i, 0, 0xAD + (uint)i)) { _volumeTaken = true; Log.Write("volume keys: another program has them"); }
    }
    bool _volumeKeys, _volumeTaken;

    /// <summary>The answer shortcuts exist only while a card is asking, so they never shadow another app otherwise.</summary>
    void Keys()
    {
        bool want = _set.Hotkeys && _hub.Requests.Count > 0; if (want == _keysOn) return; _keysOn = want;
        if (want) { Win.RegisterHotKey(_host.Input, 2, 0x4003, 'Y'); Win.RegisterHotKey(_host.Input, 3, 0x4003, 'N'); } else { Win.UnregisterHotKey(_host.Input, 2); Win.UnregisterHotKey(_host.Input, 3); }
    }

    void Key(int id)
    {
        if (id == 10) { var (v, off) = _audio.Mute(); _host.View.ShowLevel("volume", v, off); return; } if (id is 11 or 12) { _host.View.ShowLevel("volume", _audio.Nudge(id == 11 ? -0.02f : 0.02f), _audio.Off); return; }
        if (id == 4) { _host.Search(); return; }
        if (id == 1) { if (_host.View.Open) _host.Close(); else _host.OpenCard(true); return; }
        if (_hub.Requests.Count == 0) return; var q = _hub.Requests[0];
        // Same rules as the button: the card must be on screen, fully readable and settled.
        if (!_host.View.Open) { _host.OpenCard(true); return; }
        if (q.Questions != null) return;
        if (id == 3) Answer(q, false); else if (id == 2 && _host.View.Armed(q) >= 1) Answer(q, true);
    }

    // ---- scenes ----

    public IReadOnlyList<string> SceneNames => _scenes;
    public string? SceneNow => _scene;
    void Rescan() { var l = Scenes.Names(); var c = Scenes.Current(); if (c == _scene && l.SequenceEqual(_scenes)) return; _scenes = l; _scene = c; _host.View.Dirty(); }

    public void SceneOpen(string name)
    {
        // Shown like any other work: one line of progress, then done.
        void Say(JsonObject o) => _hub.Post(() => { o["title"] = name == Scenes.Aside ? "Your windows" : name; o["icon"] = "scene"; _hub.Upsert("scene", o); });
        Say(new() { ["state"] = "running", ["detail"] = "Putting your windows in place" });
        _ = Scenes.Sta(() => Scenes.Open(name, (n, all) => Say(new() { ["state"] = "running", ["progress"] = all == 0 ? 0 : Math.Min(0.98, n / (double)all) }))).ContinueWith(t => _hub.Post(() =>
        {
            if (t.IsFaulted) { var e = t.Exception!.InnerException!; _hub.Upsert("scene", new() { ["state"] = "failed", ["detail"] = e.Message }); if (e is not InvalidDataException) Log.Write("scene: " + e); }
            else if (t.Result.Problems is { Count: > 0 } p) { Log.Write($"scene {name}: {string.Join("; ", p)}"); _hub.Upsert("scene", new() { ["state"] = "failed", ["detail"] = p[0], ["log"] = string.Join("\n", p) }); }
            else { _hub.Upsert("scene", new() { ["state"] = "done" }); }
            Rescan();
        }));
    }
    public void SceneSave() => _ = Scenes.Sta(() => Scenes.Save("")).ContinueWith(t => _hub.Post(() =>
    {
        if (t.IsFaulted) _host.View.Announce("scene", t.Exception!.InnerException!.Message, Phase.Failed); else _host.View.Announce("scene", $"Saved {t.Result.Windows} window{(t.Result.Windows == 1 ? "" : "s")} as {t.Result.Name}", Phase.Done);
        Rescan();
    }));
    public void SceneClose() { int n = Scenes.Close(); _host.View.Announce("scene", n == 0 ? "Nothing to close" : $"Closing {n} window{(n == 1 ? "" : "s")}", n == 0 ? Phase.Running : Phase.Done, 2.5); Rescan(); }

    JsonObject ScenesJson() { Rescan(); return new() { ["names"] = new JsonArray([.. _scenes.Select(n => (JsonNode)n!)]), ["windows"] = new JsonArray([.. _scenes.Select(n => (JsonNode)Scenes.Count(n))]), ["current"] = _scene }; }
    async Task<(int, JsonNode?)> SceneCall(JsonObject b)
    {
        string name = Hub.Str(b, "name") ?? ""; JsonNode? extra = null;
        try
        {
            switch (Hub.Str(b, "op"))
            {
                case "save": var s = await Scenes.Sta(() => Scenes.Save(name)); extra = s.Name; break;
                case "open": if (!Scenes.Names().Contains(name, StringComparer.OrdinalIgnoreCase)) throw new InvalidDataException($"There is no scene called “{name}”."); await OnUi(() => { SceneOpen(name); return 0; }); break;
                case "close": extra = Scenes.Close(); break;
                case "rename": Scenes.Rename(name, (Hub.Str(b, "to") ?? "").Trim()); break;
                case "delete": Scenes.Delete(name); break;
                default: return (400, null);
            }
        }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException) { return (409, new JsonObject { ["error"] = e.Message }); }
        return (200, await OnUi(() => { var o = ScenesJson(); o["result"] = extra; return o; }));
    }

    // ---- when something finishes ----

    /// <summary>Remembers what finished, and tells the phone if nobody is here to see it.</summary>
    void Note(string key, string text, Phase p)
    {
        if (p == Phase.Running || key is "media" or "away" or "scene" or "update" or "send" || key.StartsWith("note:")) return; bool bad = p == Phase.Failed; Job? j = key.StartsWith("job:") ? _hub.Jobs.GetValueOrDefault(key[4..]) : null; if (j is { Icon: "scene" or "update" } || j != null && bad && _night.TriesAgain(j.Id)) return;
        string detail = j == null ? "" : bad ? j.Detail : "Took " + Fmt.Took(j.Elapsed);
        _away.Add(new() { Title = text, Detail = detail, Failed = bad, Icon = j?.Icon ?? (key == "agents" ? "agents" : "timer"), Key = j?.Id ?? key });
        if (key == "queue" || j != null && !bad && _night.Owns(j.Id)) return; // the queue sends one notice at its end, and one for what fails
        Out((j != null ? "A job" : key == "agents" ? "A coding agent" : "Your timer") + (bad ? " failed" : j == null && key != "agents" ? " is up" : " finished") + (j != null && !bad ? $" after {Fmt.Took(j.Elapsed)}" : ""), detail.Length > 0 ? $"{text}. {detail}" : text, false, bad, j);
    }

    /// <summary>To the phone and to the chats, each only if it is switched on, and while somebody is here only if asked for.</summary>
    void Out(string plain, string named, bool urgent, bool bad, Job? j = null) { if (_away.Gone || _set.PhoneAlways) _phone.Notify(plain, named, urgent, bad, j?.Preview ?? "", j != null && bad && !j.Elsewhere && Pickup.Plan(j.Again, j.Frame).Go != null ? () => _hub.Post(() => { if (_hub.Jobs.GetValueOrDefault(j.Id) == j && j.Phase == Phase.Failed) { Log.Write("run again from the phone"); Failed(j, "again"); } }) : null, () => j?.Phase == Phase.Failed); _chat.Tell(plain, named, _away.Gone); }

    void AndThen(Job j)
    {
        bool ok = j.Phase == Phase.Done;
        switch (j.Then)
        {
            case "open" when ok: var path = j.OpenPath.Length > 0 ? j.OpenPath : j.Preview; if (path.Length > 0) try { Then.Open(path); } catch (System.ComponentModel.Win32Exception e) { Log.Write("open: " + e.Message); } break;
            // These hold even if it failed: you asked for the PC to be off by the time you are asleep. There is a minute to say no.
            case "sleep" or "shutdown": PowerSoon(j.Then == "shutdown"); break;
            case "queue" when ok: if (!_night.On) _night.Start(); break;
            case var t when ok && t.StartsWith("scene:"): SceneOpen(t[6..]); break;
        }
    }
    void PowerSoon(bool off) => _power ??= (_hub.StartTimer(TimeSpan.FromSeconds(_test ? 3 : 60), off ? "Shutting down" : "Going to sleep"), off);
    void PowerTick()
    {
        if (_power is not { } p) return; if (!_hub.Timers.Contains(p.Timer)) { _power = null; return; } if (!p.Timer.Rang) return;
        // Something else you are waiting on is still going, so the PC stays up for it.
        if (_night.On || _hub.Jobs.Values.Any(j => j.Phase == Phase.Running && !j.Elsewhere) || _hub.Sessions.Values.Any(s => s.State == AgentState.Working && s.On.Length == 0)) { p.Timer.Rang = false; p.Timer.Ends = DateTime.UtcNow.AddSeconds(60); return; }
        _power = null; _hub.Timers.Remove(p.Timer); _hub.Touch(); _leaving = p.Off; Reason(); Then.Power(p.Off);
    }

    public void ThenMenu(Job j)
    {
        nint m = Win.CreatePopupMenu(); var names = Scenes.Names(); uint On(string t) => j.Then == t ? 8u : 0;
        Win.AppendMenuW(m, 1, 0, "When it is done"); Win.AppendMenuW(m, On(""), 1, "Do nothing"); Win.AppendMenuW(m, On("open"), 2, "Open the result"); Win.AppendMenuW(m, 0x800, 0, null);
        for (int i = 0; i < names.Count && i < 50; i++) Win.AppendMenuW(m, On("scene:" + names[i]), 10 + i, "Open the scene " + names[i]); if (names.Count > 0) Win.AppendMenuW(m, 0x800, 0, null);
        if (_night.Waiting > 0) { Win.AppendMenuW(m, On("queue"), 5, $"Start the queue ({_night.Waiting} waiting)"); Win.AppendMenuW(m, 0x800, 0, null); }
        Win.AppendMenuW(m, On("sleep"), 3, "Put the PC to sleep"); Win.AppendMenuW(m, On("shutdown"), 4, "Shut down the PC");
        Win.GetCursorPos(out var p); Win.SetForegroundWindow(_host.Input); int c = Win.TrackPopupMenuEx(m, 0x100 | 0x80, p.X, p.Y, _host.Input, 0); Win.DestroyMenu(m);
        if (c == 0) return; j.Then = c switch { 2 => "open", 3 => "sleep", 4 => "shutdown", 5 => "queue", >= 10 => "scene:" + names[c - 10], _ => "" }; _hub.Touch();
    }
    /// <summary>Asks whoever runs this to end it. Our own helper listens for a signal, so that it happens at once; others hear it in the answer to their next message.</summary>
    public void Stop(Job j)
    {
        if (!j.CanStop || j.Phase != Phase.Running) return; if (j.Watched) { _until.Forget(j.Id); _hub.Forget(j.Id); return; } _night.Stopped(j.Id); j.Stopping = true; j.Detail = "Stopping"; Log.Write("asked to stop: " + j.Id); if (_machines.StopJob(j.Id)) { _hub.Touch(); return; }
        if (j.Id.All(c => char.IsAsciiLetterOrDigit(c) || c == '-') && EventWaitHandle.TryOpenExisting(@"Local\Finishbell-stop-" + j.Id, out var bell)) using (bell) bell.Set(); _hub.Touch();
    }
    /// <summary>A failed job: take its words elsewhere, let an agent on this PC look at it, or try again.</summary>
    public void FailedMenu(Job j)
    {
        nint m = Win.CreatePopupMenu(); var agents = Fix.Dir(j).Length > 0 ? Fix.Agents() : []; var (label, go) = Pickup.Plan(j.Again, j.Frame);
        if (j.LogTail.Length > 0) Win.AppendMenuW(m, 0, 1, "Copy the output"); Win.AppendMenuW(m, 0, 2, "Copy everything, to paste into an AI chat");
        string place = Path.GetFileName(Fix.Dir(j).TrimEnd('\\')) is { Length: > 0 } f ? f.Replace("&", "&&") : Fix.Dir(j); if (agents.Count > 0) Win.AppendMenuW(m, 0x800, 0, null); for (int i = 0; i < agents.Count; i++) Win.AppendMenuW(m, 0, 10 + i, "Ask " + (agents[i] == "claude" ? "Claude Code" : Names.Agent(agents[i])) + " in " + place);
        if (go != null) { Win.AppendMenuW(m, 0x800, 0, null); Win.AppendMenuW(m, 0, 3, label == "Continue" ? $"Go on from frame {j.Frame}" : label); }
        Win.GetCursorPos(out var p); Win.SetForegroundWindow(_host.Input); int c = Win.TrackPopupMenuEx(m, 0x100 | 0x80, p.X, p.Y, _host.Input, 0); Win.DestroyMenu(m); if (c != 0) Failed(j, c >= 10 ? agents[c - 10] : c == 1 ? "copy" : c == 2 ? "story" : "again");
    }
    string? Failed(Job j, string what)
    {
        string? no = null; if (what is "copy" or "story") { Copy(what == "copy" ? j.LogTail : Fix.Story(j)); _host.View.Announce("job:" + j.Id, "Copied", Phase.Done, 1.4); return null; }
        if (what == "again") { if (Pickup.Plan(j.Again, j.Frame).Go is { } go) go(); else no = "Its folder is gone"; } else no = _fix.Ask(j, what); if (no != null) _host.View.Announce("fix", no, Phase.Failed); else { j.Seen = true; _host.Close(); _hub.Touch(); } return no;
    }
    public void MissedSeen() => _away.Clear();
    readonly Widget _widget;
    readonly bool _test = Environment.GetEnvironmentVariable("FINISHBELL_TEST") == "1";

    // ---- actions from the island ----

    public float[] Levels { get { _audio.Sample(_hub.Media is { Playing: true }); return _audio.Levels; } }
    public Color4 Tint => _img.Tint;
    public ID2D1Bitmap? Art(MediaState m) => _img.Art(m);
    public ID2D1Bitmap? Preview(string p) => _img.File(p);
    public void DropBitmaps() { _img.Drop(); _icons.Drop(); }
    public (ID2D1Bitmap? Picture, bool None) Icon(Found f, int size) => _icons.Get(f, size);
    public void Search() => _host.Search(toggle: false);
    public void Drag(string file) { _shelf.Drag([file]); _host.Close(); }

    /// <summary>What was chosen in the search.</summary>
    public void Choose(Found f, How how)
    {
        if (how is How.Copy or How.CopyPath)
        {
            string t = f.Sort == Sort.Window ? f.Title : f.What.Length > 0 ? f.What : f.Title; bool file = how == How.Copy && f.IsFile; if (file) Clip.Files(_host.Input, [f.What]); else Clip.Set(_host.Input, t); _host.Close(); _host.View.Announce("note:find", file ? "Copied. Paste it anywhere" : "Copied", Phase.Done, 2); return;
        }
        if (f.Sort == Sort.Sum) { Clip.Set(_host.Input, f.What.Replace(System.Globalization.CultureInfo.CurrentCulture.NumberFormat.NumberGroupSeparator, "")); _host.Close(); _host.View.Announce("note:find", "Copied " + f.What, Phase.Done, 2); return; }
        if (how == How.Shelf) { _host.Close(); _shelf.Put(f.What); _host.OpenCard(true, "note:" + Shelf.Key); return; } if (how == How.Phone) { _host.Close(); if (_send.Start([f.What]) is { } no) _host.View.Announce("send", no, Phase.Failed); return; }
        if (f.Window != 0 && how == How.Show) { Watch(f.Window); return; } if (!f.IsFile && how == How.Show) how = How.Open; _find.Chose(f); if (_test && Environment.GetEnvironmentVariable("FINISHBELL_KEYBOARD") != "1") { Log.Write($"chose {how} {f.Id}"); if (f.Sort is not (Sort.Do or Sort.Window)) { _host.Close(); return; } }
        // What is opened now may come to the front, which Windows only lets the program somebody is using decide.
        Win.AllowSetForegroundWindow(-1); if (f.Go != null) { if (f.Sort == Sort.Window) f.Go(); _host.Close(false); if (f.Sort != Sort.Window) f.Go(); return; } _host.Close(false);
        Scenes.Sta(() =>
        {
            if (how == How.Show) { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{f.What}\"")); return 0; }
            nint r = Win.ShellExecuteW(0, how == How.Admin ? "runas" : null, f.What, null, f.Sort is Sort.File or Sort.Inside ? Path.GetDirectoryName(f.What) : null, 1); if (r == 31) r = Win.ShellExecuteW(0, "openas", f.What, null, null, 1); // no program for it yet: Windows asks which
            if (r <= 32 && r != 5) _hub.Post(() => _host.View.Announce("note:find", f.Title + " could not be opened", Phase.Failed)); return 0;
        }).ContinueWith(t => { if (t.Exception != null) Log.Write("open: " + t.Exception.InnerException!.Message); });
    }

    /// <summary>Follows a window until it has finished what it is doing.</summary>
    public void Watch(nint w)
    {
        _host.Close(); uint pid = PidOf(w); if (_until.Start(pid, w) is { } no) _host.View.Announce("watch", no, Phase.Failed, 4); else _host.View.Announce("watch", "You will hear when it is done", Phase.Done, 2.5);
    }

    /// <summary>What can be done straight from the search.</summary>
    List<Deed> Deeds()
    {
        var l = new List<Deed> { new("settings", "Finishbell settings", "options preferences", "\uE713", "Opens its settings", () => OpenSettings()), new("leave", "Can I leave?", "check running", "\uE7E8", "Says what is still running", LeaveCheck), new("mute", _audio.Off ? "Unmute the sound" : "Mute the sound", "volume silent quiet unmute", "\uE74F", "Of this PC", () => Key(10)), new("lock", "Lock the PC", "sign screen", "\uE72E", "Asks for your password again", () => LockWorkStation()), new("sleep", "Put the PC to sleep", "suspend standby", "\uE708", "Wakes up where you left off", () => Then.Power(false)), new("bin", "Recycle Bin", "trash deleted files", "\uE74D", "Opens it", () => Shell("shell:RecycleBinFolder")), new("snip", "Take a screenshot", "snip capture screen picture", "\uE722", "Windows' own tool", () => Shell("ms-screenclip:")), new("tasks", "Task Manager", "processes end task cpu", "\uE9D9", "Opens it", () => Shell("taskmgr.exe")), new("awake", _awake.Until != null ? "Let the PC sleep again" : "Keep the PC awake", "stay awake caffeine sleep", "\uEC46", _awake.Until != null ? "As usual" : "Until you switch it off", () => _awake.Until = _awake.Until != null ? null : DateTime.MaxValue) };
        if (Apps.Open().FirstOrDefault(w => w.App.Length > 0 && !w.App.Equals("explorer", StringComparison.OrdinalIgnoreCase)) is { Window: not 0 } top) l.Add(new("watch", $"Tell me when {Hub.Clip(Until.Short(top.Title, top.App), 40)} is done", "wait finished notify follow window ready", "\uEA8F", "The window you were in", () => Watch(top.Window)));
        l.Add(new("mutebell", Muted ? "Unmute notification sounds" : "Mute notification sounds", "finishbell silent quiet", "\uE7ED", Muted ? "" : "For 1 hour", () => { _set.Muted = Muted ? null : DateTime.UtcNow.AddHours(1); Apply(); }));
        if (_set.Send) l.Add(new("phone", "Send to or from your phone", "share transfer qr code", "\uE8EA", "Shows a code to scan", () => { if (_send.Start() is { } no) _host.View.Announce("send", no, Phase.Failed); else _host.OpenCard(true, "send"); }));
        if (_set.Phone) l.Add(new("ring", "Ring my phone", "find lost where phone", "\uEA8F", "As loud as a notice can be", () => _ = _phone.Ring().ContinueWith(t => _hub.Post(() => _host.View.Announce("send", t.Result ?? "Your phone should ring now", t.Result == null ? Phase.Done : Phase.Failed)))));
        if (_hub.Media is { } song) { l.Add(new("play", song.Playing ? "Pause the music" : "Play the music", "media resume stop", song.Playing ? "\uE769" : "\uE768", song.Title, MediaToggle)); l.Add(new("next", "Next song", "skip media music", "\uE893", "", MediaNext)); l.Add(new("prev", "Previous song", "back media music", "\uE892", "", MediaPrev)); }
        foreach (var n in _scenes) l.Add(new("scene:" + n, (n == _scene ? "Close " : "Open ") + n, "scene windows " + n, "\uE737", "Scene", () => { if (n == _scene) SceneClose(); else SceneOpen(n); })); l.Add(new("scenesave", "Save these windows as a scene", "arrangement layout", "\uE74E", "Scene", SceneSave)); return l;
    }
    [DllImport("user32.dll")] static extern bool LockWorkStation();
    public void MediaToggle() => _media.Toggle();
    public void MediaNext() => _media.Next();
    public void MediaPrev() => _media.Prev();
    public void MediaSeek(double f) => _media.Seek(f);
    public float Volume(float d) => _audio.Nudge(d); public float VolumeTo(float v) => _audio.To(v);
    public (bool Plugged, int Percent)? Battery => _awake.Battery();
    public (string Mark, string Title, string Detail)? Sky => _weather.Current is { } n ? (Weather.Mark(n.Code, n.Day), $"{_weather.Degrees(n.Temp)}  {Weather.Words(n.Code, n.Day)}", $"{_set.WeatherName}  ·  High {_weather.Degrees(n.High)}, low {_weather.Degrees(n.Low)}") : null;
    public Send Sender => _send;
    void Dropped(nint drop)
    {
        List<string> l; try { l = Shelf.FilesOf(drop); } finally { Shelf.Done(drop); } if (_send.Now != null || !_set.Shelf) { if (_send.Start(l) is { } no) _host.View.Announce("send", no, Phase.Failed); } else _shelf.Put(l);
    }
    public IReadOnlyList<Event> Soon => _calendars.Soon();

    public void Jump(Slot s)
    {
        if (s.Ref is MediaState m) { nint w = WindowFinder.ByName(m.App == "Edge" ? "msedge" : m.App.Replace(" ", "")); if (w != 0) Win.Focus(w); else Shell($"shell:AppsFolder\\{m.AppId}"); }
        else if (s.Ref is Job { Tab.Length: > 0 } b && _browsers.Show(b.Tab)) { b.Seen = true; _host.Close(); }
        else if (s.Ref is Job { Window: not 0 } j) Win.Focus(j.Window);
        else if (s.Ref is Request q) JumpSession(q.Session);
        else if (s.Kind == Kind.Agents && _hub.Shown().FirstOrDefault() is { } a) JumpSession(a);
    }

    public void JumpSession(Session s)
    {
        s.Seen = true; _hub.Touch();
        // Codex documents a link to one thread. Claude's app has none, so its window is the closest target.
        if (s is { Agent: "codex", Desktop: true } && s.Host is not ("orca" or "t3code" or "t3 code") && Guid.TryParse(s.Id, out var g)) Shell($"codex://threads/{g}");
        else if ((s.Window == 0 || !Win.Focus(s.Window)) && s.Agent is "claude" or "codex" or "kilo" or "cursor" or "antigravity") { nint w = WindowFinder.ByName(s.Agent); if (w != 0) Win.Focus(w); }
        _host.Close();
    }

    public void Answer(Request r, bool allow) { Log.Write($"{(allow ? "allowed" : "denied")} {r.Session.Agent} {r.Tool}"); Finish(r, allow ? Agents.Allow() : Agents.Deny(r.Session)); }
    public void AnswerQuestion(Request r) => Finish(r, Agents.Answered(r));
    public void Release(Request r) => Finish(r, null);
    public void Type(Request r, bool on) => _host.Type(r, on);
    void Finish(Request r, JsonObject? a) { r.Answer.TrySetResult(a); _hub.Requests.Remove(r); _host.Answered(); _hub.Touch(); }

    public void OpenPath(string p) { if (File.Exists(p)) Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { "/select,", p } }); else if (Directory.Exists(p)) Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { p } }); _host.Close(); }
    static uint PidOf(nint w) { Win.GetWindowThreadProcessId(w, out uint p); return p; }
    static void Shell(string uri) => Win.ShellExecuteW(0, null, uri, null, null, 1);

    public void OpenLink(string url) { if (Hub.Web(url)) Shell(url); _host.Close(); }
    public void Copy(string text) => Clip.Set(_host.Input, text);

    // ---- settings ----

    static Process? _settings;
    public void OpenSettings(string extra = "")
    {
        if (_settings is { HasExited: false }) { nint w = _settings.MainWindowHandle; if (w != 0) { Win.Focus(w); return; } }
        _settings = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, ("--settings " + extra).TrimEnd()) { UseShellExecute = false }); Win.AllowSetForegroundWindow(_settings!.Id); _host.Close();
    }

    void Apply()
    {
        _set.Save(); _host.CaptureAffinity(); RegisterOpenKey(_set.Hotkeys); Keys(); VolumeKeys(); SearchKeys(); if (!_set.Search && _find.On) _host.Close(); _pops.Follow(); Foreground(); _host.Place(); _host.Raise(); _widget.Capture(); _widget.Refresh(_full); _widget.Level();
        if (_set.Media) { _media.Enable(true); if (_hub.Media == null) _ = _media.Start(); } else _media.Enable(false);
        _host.View.Dirty();
    }

    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    static bool AutoStart
    {
        get { using var k = Registry.CurrentUser.OpenSubKey(RunKey); return k?.GetValue(Name) is string s && s.Contains(Environment.ProcessPath!, StringComparison.OrdinalIgnoreCase); }
        set { using var k = Registry.CurrentUser.CreateSubKey(RunKey); if (value) k.SetValue(Name, $"\"{Environment.ProcessPath}\""); else k.DeleteValue(Name, false); }
    }

    // ---- local API ----

    Task<T> OnUi<T>(Func<T> f)
    {
        var t = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _hub.Post(() => { try { t.SetResult(f()); } catch (Exception e) { t.SetException(e); } }); return t.Task;
    }

    async Task<(int, JsonNode?)> Route(ApiRequest r)
    {
        try
        {
            switch (r.Method, r.Path)
            {
                case ("GET", "/v1/ping"): return (200, new JsonObject { ["app"] = Name, ["version"] = typeof(App).Assembly.GetName().Version!.ToString(3) });
                case ("POST", "/v1/hook"): return (200, await _agents.Hook(r.Body, r.Gone) ?? []);
                case ("POST", "/v1/statusline"): _agents.ClaudeStatus(r.Body); return (200, null);
                case ("POST", "/v1/activities"):
                    string id = Hub.Str(r.Body, "id") ?? Guid.NewGuid().ToString("n")[..8]; if (id.Length > 100) return (400, null);
                    bool stop = await OnUi(() => _hub.Upsert(id, r.Body).Stopping); var back = new JsonObject { ["id"] = id }; if (stop) back["stop"] = true; return (200, back);
                case ("GET", "/v1/activities"):
                    return (200, await OnUi(() => new JsonArray([.. _hub.Jobs.Values.Select(j => (JsonNode)new JsonObject { ["id"] = j.Id, ["then"] = j.Then, ["open"] = j.OpenPath, ["title"] = j.Title, ["detail"] = j.Detail, ["progress"] = j.Progress, ["state"] = j.Phase.ToString().ToLowerInvariant(), ["remaining"] = j.Remaining, ["usual"] = j.Usual?.Seconds, ["note"] = j.Note, ["tab"] = j.Tab, ["icon"] = j.Icon, ["link"] = j.Link, ["preview"] = j.Preview, ["canStop"] = j.CanStop })])));
                case ("POST", var p) when p.StartsWith("/v1/activities/") && p.EndsWith("/stop"): return await OnUi(() => { if (_hub.Jobs.GetValueOrDefault(Uri.UnescapeDataString(p[15..^5])) is not { CanStop: true, Phase: Phase.Running } j) return (404, (JsonNode?)null); Stop(j); return (200, null); });
                case ("DELETE", var p) when p.StartsWith("/v1/activities/"): await OnUi(() => _hub.Forget(Uri.UnescapeDataString(p[15..]))); return (200, null);
                case ("POST", "/v1/timer"):
                    double sec = Hub.Num(r.Body, "seconds") ?? 0; if (sec is < 1 or > 86400) return (400, null);
                    await OnUi(() => _hub.StartTimer(TimeSpan.FromSeconds(sec), Hub.Clip(Hub.Str(r.Body, "title"), 40) ?? "Timer")); return (200, null);
                case ("POST", "/v1/open"): await OnUi(() => { _host.OpenCard(true, Hub.Str(r.Body, "focus")); return 0; }); return (200, null);
                case ("POST", "/v1/search"): return (200, await OnUi(() => { if (_set.Search) { _host.Search(Hub.Clip(Hub.Str(r.Body, "text"), 200) ?? "", false); } return (JsonNode)new JsonObject { ["open"] = _find.On }; }));
                case ("POST", "/v1/search/forget"): await OnUi(() => { _find.Forget(); return 0; }); return (200, null);
                case ("POST", "/v1/search/again"): _names.Forget(); return (200, null);
                case ("POST", "/v1/close"): await OnUi(() => { _host.Close(); return 0; }); return (200, null);
                case ("POST", "/v1/quit"): await OnUi(() => { _why = "asked to quit from settings, a script or the installer"; return _host.Quit = true; }); return (200, null);
                case ("POST", "/v1/data-folder"): return await DataCall(r.Body);
                case ("POST", "/v1/places"): return await _weather.Find((Hub.Clip(Hub.Str(r.Body, "name"), 80) ?? "").Trim()) is { } found ? (200, found) : (409, new JsonObject { ["error"] = "The weather service could not be reached" });
                case ("POST", "/v1/calendars"):
                    if (Hub.Str(r.Body, "link") is { } cal && await _calendars.Add(cal) is { } wrong) return (409, new JsonObject { ["error"] = wrong });
                    return (200, await OnUi(() => { if (Hub.Num(r.Body, "remove") is { } at) _calendars.Remove((int)at); return _calendars.List(); }));
                case ("POST", "/v1/send"):
                    return await OnUi(() => { if (Hub.Str(r.Body, "op") == "end") { _send.Stop(); return (200, (JsonNode?)null); } var no = _send.Start((r.Body["files"] as JsonArray)?.Select(f => f?.ToString() ?? ""), Hub.Str(r.Body, "text")); return _send.Now == null ? (409, new JsonObject { ["error"] = no }) : (200, new JsonObject { ["url"] = _send.Now.Url, ["problem"] = no }); });
                case ("POST", "/v1/watch"):
                    string named = Hub.Clip(Hub.Str(r.Body, "title"), 80) ?? ""; var refused = await OnUi(() => _until.Start((uint)(Hub.Num(r.Body, "pid") ?? 0), (nint)(Hub.Num(r.Body, "window") ?? 0), named, Hub.Str(r.Body, "then") ?? "")); return refused == null ? (200, null) : (409, new JsonObject { ["error"] = refused });
                case ("GET", "/v1/machines"): return (200, await OnUi(() => (JsonNode)new JsonObject { ["machines"] = _machines.Json(), ["hosts"] = Machines.Hosts(), ["linux"] = new JsonArray([.. WslLink.Names().Select(x => (JsonNode)x!)]) }));
                case ("POST", "/v1/machines"): { var no = await _machines.Do(r.Body, OnUi); return no != null ? (409, new JsonObject { ["error"] = no }) : (200, await OnUi(() => (JsonNode)new JsonObject { ["machines"] = _machines.Json() })); }
                case ("GET", "/v1/recipes"): return (200, _recipes.Json());
                case ("POST", "/v1/recipes"):
                    if (Hub.Str(r.Body, "op") == "guide") { string g = Recipes.Guide(); if (g.Length == 0) return (404, null); await OnUi(() => { Copy("Write a recipe for Finishbell by the guide below. Ask me which app it is for, and for its window title while it works or a few lines from its log. Answer with the JSON file only.\n\n" + g); return 0; }); return (200, new JsonObject()); }
                    return Hub.Str(r.Body, "recipe") is { Length: > 0 } rt ? (200, Recipes.Try(rt, Hub.Str(r.Body, "log"), r.Body["titles"] is JsonArray ts ? [.. ts.Select(x => x?.ToString() ?? "")] : [])) : (400, null);
                case ("GET", "/v1/queue"): return (200, await OnUi(_night.Json));
                case ("POST", "/v1/queue"): return await OnUi(() => _night.Do(r.Body) is { } no ? (409, (JsonNode?)new JsonObject { ["error"] = no }) : (200, _night.Json()));
                case ("POST", "/v1/chat"):
                    string kind = Hub.Str(r.Body, "kind") ?? ""; if (Hub.Str(r.Body, "op") == "remove") { _chat.Remove(kind); return (200, _chat.List()); }
                    return (Hub.Str(r.Body, "op") == "test" ? await _chat.Test(kind) : await _chat.Set(kind, Hub.Str(r.Body, "key") ?? "")) is { } nope ? (409, new JsonObject { ["error"] = nope }) : (200, _chat.List());
                case ("GET", "/v1/week"): return (200, await OnUi(_week.Report));
                case ("GET", "/v1/scenes"): return (200, await OnUi(ScenesJson));
                case ("POST", "/v1/scenes"): return await SceneCall(r.Body);
                case ("POST", "/v1/phone/ring"): return await _phone.Ring() is { } deaf ? (409, new JsonObject { ["error"] = deaf }) : (200, null);
                case ("POST", "/v1/phone/test"): return await _phone.Send("This is what a notice looks like.") is { } bad ? (409, new JsonObject { ["error"] = bad }) : (200, null);
                case ("POST", "/v1/browser"): return (await OnUi(() => _browsers.Take(r.Body)), null);
                case ("POST", "/v1/browser/next"): return (200, await _browsers.Next(Hub.Str(r.Body, "host") ?? "", r.Gone));
                case ("POST", "/v1/check"): await OnUi(() => { LeaveCheck(); return 0; }); return (200, null);
                case ("POST", "/v1/awake"): await OnUi(() => { double h = Hub.Num(r.Body, "hours") ?? 0; _awake.Until = h <= 0 ? null : h >= 1000 ? DateTime.MaxValue : DateTime.UtcNow.AddHours(h); _awake.Tick(); return 0; }); return (200, new JsonObject { ["on"] = _awake.On });
                case ("GET", "/v1/bars") when _test: { var t = Stopwatch.StartNew(); var a = new JsonArray([.. Taskbar.Read().Select(b => (JsonNode)new JsonObject { ["app"] = b.App, ["name"] = b.Name, ["value"] = b.Value })]); return (200, new JsonObject { ["bars"] = a, ["ms"] = t.Elapsed.TotalMilliseconds }); }
                case ("POST", "/v1/test") when _test:
                    if (Hub.Str(r.Body, "failed") is { } fj) return (200, await OnUi(() => { var x = _hub.Jobs[fj]; string what = Hub.Str(r.Body, "what") ?? ""; return (JsonNode)new JsonObject { ["problem"] = what.Length > 0 ? Failed(x, what) : null, ["story"] = Fix.Story(x), ["ran"] = _fix.Last, ["agents"] = new JsonArray([.. Fix.Agents().Select(a => (JsonNode)a!)]), ["log"] = x.LogTail.Length }; }));
                    if (Hub.Str(r.Body, "learnt") is { } lp) { Until.Learnt(lp, Hub.Num(r.Body, "pause") ?? 0); return (200, new JsonObject()); }
                    if (Hub.Str(r.Body, "trace") is { } tr) return (200, new JsonObject { ["trace"] = _until.Trace(tr) });
                    if (r.Body["judge"] is JsonArray runs) return (200, new JsonArray([.. runs.OfType<JsonArray>().Select(x => { var q = new Services.Quiet(); int at = -1, i = 0; foreach (var s in x.OfType<JsonArray>()) { double D(int k) => s[k] is JsonValue v && v.TryGetValue(out double d) ? d : 0; bool B(int k) => s.Count > k && s[k] is JsonValue v && v.TryGetValue(out bool d) && d; if (q.Step(new(D(0), D(1), D(2), B(3), s.Count > 4 && s[4] != null ? D(4) : null, B(5), B(7)), s.Count > 6 ? D(6) : 1) == Services.Quiet.Say.Done) { at = i; break; } i++; } return (JsonNode)new JsonArray(at, Math.Round(q.Needs), Math.Round(q.Lull), Math.Round(q.Worked), q.Sure); })]));
                    if (Hub.Str(r.Body, "crash") != null) { new Thread(() => throw new InvalidOperationException("test crash")).Start(); }
                    if (r.Body["widget"] is JsonObject card) return (200, await OnUi(() => { if (Hub.Num(card, "x") is { } wx && Hub.Num(card, "y") is { } wy) { _widget.PutAt((int)wx, (int)wy); _widget.Refresh(_full); } var a = _widget.At; return (JsonNode)new JsonObject { ["shown"] = _widget.Shown, ["window"] = (long)_widget.Window, ["says"] = _widget.Said, ["at"] = new JsonArray(a.L, a.T, a.R, a.B), ["from"] = new JsonArray(_set.WidgetDisplay, _set.WidgetX, _set.WidgetY, _set.WidgetRight, _set.WidgetBottom) }; }));
                    if (r.Body["risk"] is JsonArray risks) return (200, new JsonArray([.. risks.OfType<JsonObject>().Select(x => Risk.Of(Hub.Str(x, "tool") ?? "Bash", x["input"] as JsonObject ?? new() { ["command"] = Hub.Str(x, "command") }, Hub.Str(x, "cwd") ?? @"D:\work\shop") is { } k ? (JsonNode)new JsonObject { ["level"] = k.Level, ["line"] = k.Line } : null)]));
                    if (Hub.Str(r.Body, "ics") is { } ics) { var (calName, items) = Ics.Read(ics); DateTime T(string k) => DateTime.Parse(Hub.Str(r.Body, k)!, null, System.Globalization.DateTimeStyles.AdjustToUniversal); return (200, new JsonObject { ["name"] = calName, ["events"] = new JsonArray([.. Ics.Between(items, T("from"), T("to")).OrderBy(e => e.Start).Select(e => (JsonNode)new JsonArray(e.Title, e.Start.ToString("s"), e.End.ToString("s"), e.AllDay, e.Join))]) }); }
                    if (Hub.Str(r.Body, "container") is { } box) return (200, new JsonObject { ["level"] = await Pops.Battery(new Guid(box)) });
                    if (r.Body["pop"] is JsonObject pp) return (200, await OnUi(() => (JsonNode)new JsonObject { ["done"] = _pops.Pretend(pp) }));
                    if (Hub.Num(r.Body, "key") is { } vk) { await OnUi(() => { Key((int)vk); return 0; }); return (200, null); }
                    if (Hub.Str(r.Body, "offers") is { } of) return (200, await OnUi(() => (JsonNode)new JsonObject { ["offers"] = _shelf.Offers(of) }));
                    if (r.Body["world"] is JsonObject wd) { await OnUi(() => { _awake.Pretend = (int?)Hub.Num(wd, "battery"); _awake.PretendPlugged = Hub.Num(wd, "plugged") == 1; _care.Restart = wd["restart"] is JsonValue rv && rv.TryGetValue(out bool rb) ? rb : null; _care.Room = (long?)Hub.Num(wd, "room"); _stuck.Patience = Hub.Num(wd, "patience"); return 0; }); return (200, null); }
                    if (Hub.Num(r.Body, "seek") is { } to) return (200, await OnUi(() => { MediaSeek(to); return (JsonNode)new JsonObject(); }));
                    if (Hub.Str(r.Body, "press") is { } btn) return (200, await OnUi(() => { var h = _host.Hits().LastOrDefault(x => x.Id == btn); h.Click?.Invoke(); return (JsonNode)new JsonObject { ["pressed"] = h.Id != null }; }));
                    if (r.Body["find"] is JsonObject fd) return (200, await OnUi(() =>
                    {
                        if (Hub.Str(fd, "typed") is { } ft) _host.SearchBox?.Put(ft, false); if (Hub.Str(fd, "kind") is { } fk) _find.Only_(Enum.Parse<Only>(fk)); if (Hub.Num(fd, "key") is { } k) _host.SearchKey((int)k, fd["ctrl"] != null, fd["shift"] != null); _host.View.Dirty();
                        return (JsonNode)new JsonObject { ["on"] = _find.On, ["text"] = _find.Text, ["answered"] = _find.Answered == _find.Text && _find.AnsweredKind == _find.Filter, ["kind"] = _find.Filter.ToString(), ["at"] = _find.At, ["note"] = _find.Note, ["reading"] = _names.Reading, ["count"] = _names.Count, ["ms"] = _find.Ms, ["taken"] = _searchTaken, ["window"] = (long)(_host.SearchBox?.Window ?? 0), ["rows"] = new JsonArray([.. _find.Rows.Take(40).Select(x => (JsonNode)new JsonObject { ["id"] = x.Id, ["sort"] = x.Sort.ToString(), ["title"] = x.Title, ["detail"] = x.Detail, ["side"] = x.Side, ["score"] = x.Score, ["what"] = x.What })]) };
                    }));
                    if (Hub.Str(r.Body, "typed") is { } said) return (200, await OnUi(() => { _host.Box.Put(said); return (JsonNode)new JsonObject { ["typed"] = true }; }));
                    if (r.Body["typebox"] != null) return (200, await OnUi(() => (JsonNode)new JsonObject { ["shown"] = _host.Box.Shown, ["window"] = (long)_host.Box.Window, ["edit"] = (long)_host.Box.Edit }));
                    await OnUi(() => _away.Pretend = Hub.Num(r.Body, "idle")); return (200, null);
                case ("POST", "/v1/folder"): _github.Folder(Hub.Str(r.Body, "dir") ?? ""); return (200, null);
                case ("POST", "/v1/update"):
                    switch (Hub.Str(r.Body, "op")) { case "status": break; case "install": await OnUi(() => { _updates.Click(); return 0; }); break; default: await _updates.Check(); break; }
                    return (200, await OnUi(_updates.Status));
                case ("POST", "/v1/settings") when !_set.Github && r.Body["github"] is JsonValue g && g.TryGetValue(out bool want) && want && await Task.Run(Github.Problem) is { } why: return (409, new JsonObject { ["error"] = why });
                case ("GET", "/v1/settings"): return (200, await OnUi(SettingsJson));
                case ("POST", "/v1/settings"): return (200, await OnUi(() => { Merge(r.Body); return SettingsJson(); }));
                case ("POST", "/v1/connect"):
                    try { Connect.Set(Hub.Str(r.Body, "what") ?? "", r.Body["on"]?.GetValue<bool>() ?? false); } catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException) { return (409, new JsonObject { ["error"] = e.Message }); }
                    return (200, Connect.Status());
                case ("GET", "/v1/state"): return (200, await OnUi(State));
                default: return (404, null);
            }
        }
        catch (Exception e) { Log.Write($"route {r.Path}: {e}"); return (500, new JsonObject { ["error"] = e.Message }); }
    }

    JsonObject SettingsJson()
    {
        var o = (JsonObject)JsonSerializer.SerializeToNode(_set, Json.Default.Settings)!;
        o["autoStart"] = AutoStart; o["updates"] = _updates.Status(); o["connections"] = Connect.Status(); o["version"] = typeof(App).Assembly.GetName().Version!.ToString(3);
        o["displays"] = new JsonArray([.. Host.MonitorNames().Select(m => (JsonNode)new JsonObject { ["id"] = m.Id, ["label"] = m.Label })]); o["phoneLinks"] = _live.Links(); o["phoneProblem"] = _live.Problem; o["phones"] = new JsonArray([.. _live.Phones.Values.OrderByDescending(p => p.At).Take(6).Select(p => (JsonNode)new JsonArray(p.Name, Math.Round((DateTime.UtcNow - p.At).TotalSeconds)))]); o["calendars"] = _calendars.List(); o["chats"] = _chat.List(); o["searchTaken"] = _searchTaken; o["searchCount"] = _names.Count; o["dataFolder"] = Settings.Data; o["dataElsewhere"] = DataFolder.Elsewhere; o["dataProblem"] = DataFolder.Problem; o["hasBattery"] = _awake.Battery() != null; o["volumeTaken"] = _volumeTaken; o["sendTo"] = _send.Folder(); o["weatherNow"] = Sky is { } sky ? $"{sky.Title}  ·  {sky.Detail}" : null; return o;
    }

    void Merge(JsonObject b)
    {
        if (b["autoStart"] is { } a) AutoStart = a.GetValue<bool>();
        var o = (JsonObject)JsonSerializer.SerializeToNode(_set, Json.Default.Settings)!; foreach (var (k, v) in b) if (o.ContainsKey(k)) o[k] = v?.DeepClone();
        var n = o.Deserialize(Json.Default.Settings)!;
        if (_set.CountWeek && !n.CountWeek) _week.Forget(); _set.CountWeek = n.CountWeek; _set.Display = n.Display; _set.Edge = n.Edge == "bottom" ? "bottom" : "top"; _set.Along = double.IsFinite(n.Along) ? Math.Clamp(n.Along, 0, 1) : 0.5; _set.OffsetY = Math.Clamp(n.OffsetY, 0, 60); _set.Idle = n.Idle; _set.HoverOpens = n.HoverOpens; _set.OpenOnRequest = n.OpenOnRequest; _set.WaitSeconds = Math.Clamp(n.WaitSeconds, 5, 570);
        _set.AskWhenAgentFocused = n.AskWhenAgentFocused; _set.HideInFullscreen = n.HideInFullscreen; _set.HideFromCapture = n.HideFromCapture; _set.Sounds = n.Sounds; _set.Muted = MuteEnd(n.Muted); if (Chime.Known(n.Sound)) _set.Sound = n.Sound; _set.Hotkeys = n.Hotkeys; _set.Media = n.Media; _set.ScrollVolume = n.ScrollVolume;
        _set.TrackAfterSeconds = Math.Clamp(n.TrackAfterSeconds, 1, 3600); _set.WatchApps = n.WatchApps; _set.RecipesOff = [.. n.RecipesOff.Where(x => x is { Length: > 0 and < 100 }).Distinct().Take(300)]; _set.WatchDownloads = n.WatchDownloads; _set.WatchCloud = n.WatchCloud; _set.WatchInstalls = n.WatchInstalls; _set.Github = n.Github; _set.UpdateAuto = n.UpdateAuto && n.UpdateCheck; _set.UpdateCheck = n.UpdateCheck; _set.Lyrics = n.Lyrics; _set.LyricsPill = n.LyricsPill; _lyrics.Follow(); _set.Away = n.Away; if (_set.LearnTimes && !n.LearnTimes) _hub.Usual.Clear(); _set.LearnTimes = _hub.Usual.On = n.LearnTimes; _set.AwayMinutes = Math.Clamp(n.AwayMinutes, 1, 120);
        _set.Chat = n.Chat; _set.ChatNames = n.ChatNames; _set.ChatAlways = n.ChatAlways; _set.PhoneNames = n.PhoneNames; _set.PhoneAlways = n.PhoneAlways; _set.PhoneAnswer = n.PhoneAnswer; _set.PhoneProgress = n.PhoneProgress; _set.PhoneButtons = n.PhoneButtons; _set.PhonePicture = n.PhonePicture; if (Phone.ValidServer(n.PhoneServer.Trim())) _set.PhoneServer = n.PhoneServer.Trim().TrimEnd('/'); _set.Phone = n.Phone;
        if (n.PhoneTopic.Length >= 12 && n.PhoneTopic.Length <= 64 && n.PhoneTopic.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')) _set.PhoneTopic = n.PhoneTopic; if (_set.Phone && _set.PhoneTopic.Length == 0 || n.PhoneTopic == "new") _set.PhoneTopic = Phone.NewTopic();
        _set.PhoneView = n.PhoneView; _set.PhoneDo = n.PhoneDo; _set.PhoneAgents = n.PhoneAgents; _set.PhoneScreen = n.PhoneScreen; _set.PhoneKeys = n.PhoneKeys; if (Hub.Str(b, "phoneViewKey") == "new") _live.Renew(); _live.Follow(); _set.Shelf = n.Shelf; _shelf.Follow();
        _set.KeepAwake = n.KeepAwake; _set.AwakeBattery = n.AwakeBattery <= 0 ? 0 : Math.Clamp(n.AwakeBattery, 10, 90); _set.AwakeLid = n.AwakeLid; _set.WarnTrouble = n.WarnTrouble; _set.WarnShutdown = n.WarnShutdown; _set.Pickup = n.Pickup; _set.WatchStuck = n.WatchStuck; _set.StuckMinutes = Math.Clamp(n.StuckMinutes, 2, 240); _set.ExplainRisk = n.ExplainRisk; _set.ResumeLimits = n.ResumeLimits;
        _set.HomeClock = n.HomeClock; _set.HomeDate = n.HomeDate; _set.HomeBattery = n.HomeBattery; _set.HomeTimers = n.HomeTimers; _set.HomeScenes = n.HomeScenes; _set.Calendar = n.Calendar; _set.CalendarHours = Math.Clamp(n.CalendarHours, 1, 24 * 7); _set.CalendarCount = Math.Clamp(n.CalendarCount, 1, 3);
        _set.Weather = n.Weather; _set.WeatherBusy = n.WeatherBusy; _set.Widget = n.Widget; _set.WidgetWeather = n.WidgetWeather; _set.WidgetTime = n.WidgetTime; _set.WidgetEvents = n.WidgetEvents; _set.WidgetOnTop = n.WidgetOnTop; _set.WeatherName = Hub.Clip(n.WeatherName.Trim(), 60)!; _set.WeatherLat = double.IsFinite(n.WeatherLat) ? Math.Clamp(n.WeatherLat, -90, 90) : 0; _set.WeatherLon = double.IsFinite(n.WeatherLon) ? Math.Clamp(n.WeatherLon, -180, 180) : 0; _set.WeatherUnit = n.WeatherUnit is "c" or "f" ? n.WeatherUnit : "auto"; _weather.Follow();
        _set.Send = n.Send; static string Dir(string d) => (d = d.Trim()).Length > 2 && d.Length < 240 && char.IsAsciiLetter(d[0]) && d[1] == ':' && d[2] is '\\' or '/' && d.IndexOfAny(Path.GetInvalidPathChars()) < 0 ? d : ""; _set.SendFolder = Dir(n.SendFolder); _set.SendPhotos = Dir(n.SendPhotos); _set.SendOpen = n.SendOpen; _set.SendMinutes = Math.Clamp(n.SendMinutes, 1, 120); _set.SendAsk = n.SendAsk; _shelf.Follow(); _send.Tick();
        _set.PopVolume = n.PopVolume; _set.PopBrightness = n.PopBrightness; _set.PopMic = n.PopMic; _set.PopPower = n.PopPower; _set.PopBluetooth = n.PopBluetooth; _set.PopLow = n.PopLow <= 0 ? 0 : Math.Clamp(n.PopLow, 5, 50); _set.PopSeconds = double.IsFinite(n.PopSeconds) ? Math.Clamp(n.PopSeconds, 1, 6) : 2; _set.HideWindowsVolume = n.HideWindowsVolume;
        _set.Search = n.Search; if (Hotkey(n.SearchKeys) != null) _set.SearchKeys = n.SearchKeys; _set.SearchFiles = n.SearchFiles; _set.SearchInside = n.SearchInside; _set.SearchSums = n.SearchSums; _set.SearchDo = n.SearchDo; if (_set.SearchLearn && !n.SearchLearn) _find.Forget(); _set.SearchLearn = n.SearchLearn; _set.SearchWeb = n.SearchWeb is "google" or "bing" or "duckduckgo" ? n.SearchWeb : "";
        var skip = n.SearchSkip.Select(x => x.Trim().TrimEnd('\\')).Where(x => x.Length is > 3 and < 240 && x[1] == ':').Distinct(StringComparer.OrdinalIgnoreCase).Take(50).ToList(); bool anew = !skip.SequenceEqual(_set.SearchSkip); _set.SearchSkip = skip; if (anew) _names.Forget();
        Apply();
    }

    /// <summary>What is on screen right now, for tests and for measuring motion.</summary>
    JsonObject State()
    {
        long n = Math.Min(_host.Frames, _host.FrameMs.Length); var f = _host.FrameMs.Take((int)n).OrderBy(x => x).ToArray(); var v = _host.View; double P(double q) => f.Length == 0 ? 0 : Math.Round(f[(int)Math.Min(f.Length - 1, q * f.Length)], 2);
        var o = new JsonObject
        {
            ["open"] = v.Open, ["pinned"] = v.Pinned, ["hidden"] = v.Suppressed, ["primary"] = v.Primary?.Key, ["secondary"] = v.Secondary?.Key, ["requests"] = _hub.Requests.Count, ["risk"] = _hub.Requests.FirstOrDefault()?.Risk?.Line, ["awake"] = _awake.On, ["sound"] = Chime.Last, ["soundsPlayed"] = Chime.Count, ["muted"] = Muted, ["reason"] = _reason, ["resumed"] = _resume.Last, ["notices"] = new JsonArray([.. _hub.Notices.Select(x => (JsonNode)new JsonObject { ["key"] = x.Key, ["title"] = x.Title, ["rows"] = new JsonArray([.. x.Rows.Select(l => (JsonNode)new JsonArray(l.Id, l.Title, l.Detail, l.Button))]) })]), ["input"] = (long)_host.Input, ["pop"] = v.Popped, ["bluetooth"] = new JsonArray([.. _pops.Connected.Select(x => (JsonNode)x!)]), ["send"] = _send.Now is { } ln ? new JsonObject { ["url"] = ln.Url, ["phone"] = ln.Phone?.ToString(), ["left"] = (ln.Ends - DateTime.UtcNow).TotalSeconds, ["busy"] = ln.Busy, ["note"] = ln.Note, ["items"] = new JsonArray([.. ln.Items.Select(i => (JsonNode)new JsonArray(i.Name, i.Size, i.Taken))]) } : null, ["home"] = new JsonObject { ["sky"] = Sky?.Title, ["events"] = new JsonArray([.. Soon.Select(e => (JsonNode)new JsonArray(e.Title, Calendars.When(e), e.Join, e.AllDay ? e.Start : e.Start.ToLocalTime()))]) }, ["song"] = _hub.Media is { } song ? new JsonObject { ["title"] = song.Title, ["artist"] = song.Artist, ["album"] = song.Album, ["at"] = Math.Round(song.Now.TotalSeconds, 2), ["length"] = song.Duration.TotalSeconds, ["playing"] = song.Playing, ["canSeek"] = song.CanSeek, ["lines"] = song.Lyrics?.Count ?? 0, ["line"] = song.Line } : null, ["missed"] = new JsonArray([.. _hub.Missed.Select(e => (JsonNode)e.Title!)]), ["timers"] = new JsonArray([.. _hub.Timers.Select(t => (JsonNode)t.Title!)]), ["scene"] = _scene, ["sessions"] = _hub.Sessions.Count,
            ["pill"] = new JsonArray(v.Main.X, v.Main.Y, v.Main.Width, v.Main.Height), ["monitor"] = new JsonArray(_host.MonitorRect.L, _host.MonitorRect.T, _host.MonitorRect.R, _host.MonitorRect.B), ["scale"] = _host.Gpu?.Scale, ["canvas"] = new JsonArray(_host.CanvasRect.L, _host.CanvasRect.T, _host.CanvasRect.R, _host.CanvasRect.B),
            ["hits"] = new JsonArray([.. _host.Hits().Select(h => (JsonNode)new JsonObject { ["id"] = h.Id, ["x"] = h.Area.X + h.Area.Width / 2, ["y"] = h.Area.Y + h.Area.Height / 2 })]),
            ["agents"] = new JsonArray([.. _hub.Sessions.Values.Select(a => (JsonNode)new JsonObject { ["id"] = a.Id, ["agent"] = a.Agent, ["project"] = a.Project, ["state"] = a.State.ToString(), ["doing"] = a.Doing, ["desktop"] = a.Desktop, ["window"] = a.Window == 0 ? "" : Path.GetFileNameWithoutExtension(Win.ProcessPath(PidOf(a.Window))) })]),
            ["frames"] = new JsonObject { ["count"] = _host.Frames, ["p50"] = P(.5), ["p95"] = P(.95), ["p99"] = P(.99), ["max"] = P(1), ["late"] = f.Length == 0 ? 0 : Math.Round(100.0 * f.Count(x => x > 10.5) / f.Length, 2), ["paintMs"] = Math.Round(_host.PaintMs, 2) },
        };
        _host.ResetFrameStats(); return o;
    }
}

static class Clip
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterClipboardFormatW(string s); [DllImport("kernel32.dll")] static extern nint GlobalAlloc(uint f, nuint n); [DllImport("kernel32.dll")] static extern nint GlobalLock(nint h); [DllImport("kernel32.dll")] static extern bool GlobalUnlock(nint h);
    static nint Give(ReadOnlySpan<byte> b) { nint h = GlobalAlloc(2, (nuint)b.Length); unsafe { b.CopyTo(new Span<byte>((void*)GlobalLock(h), b.Length)); } GlobalUnlock(h); return h; }
    /// <summary>A picture, both as itself and as the file it was saved to: some programs paste one, some the other.</summary>
    public static bool Set(nint owner, byte[] png, string file)
    {
        if (!OpenClipboard(owner)) return false;
        try
        {
            EmptyClipboard(); SetClipboardData(RegisterClipboardFormatW("PNG"), Give(png));
            var drop = new byte[20 + (file.Length + 2) * 2]; drop[0] = 20; drop[16] = 1; System.Text.Encoding.Unicode.GetBytes(file).CopyTo(drop, 20); SetClipboardData(15, Give(drop)); return true;
        }
        finally { CloseClipboard(); }
    }
    [DllImport("user32.dll")] static extern bool OpenClipboard(nint h); [DllImport("user32.dll")] static extern bool EmptyClipboard(); [DllImport("user32.dll")] static extern bool CloseClipboard(); [DllImport("user32.dll")] static extern nint SetClipboardData(uint f, nint h);
    /// <summary>The way Explorer copies files, so they can be pasted into a folder, a mail or a chat.</summary>
    public static bool Files(nint owner, List<string> files)
    {
        if (!OpenClipboard(owner)) return false; var names = System.Text.Encoding.Unicode.GetBytes(string.Join('\0', files) + "\0\0"); var drop = new byte[20 + names.Length]; drop[0] = 20; drop[16] = 1; names.CopyTo(drop, 20);
        try { EmptyClipboard(); return SetClipboardData(15, Give(drop)) != 0; } finally { CloseClipboard(); }
    }
    /// <summary>What is on it: files the way Explorer copies them, or else text.</summary>
    public static (List<string> Files, string Text) Get(nint owner)
    {
        if (!OpenClipboard(owner)) return ([], ""); try { if (GetClipboardData(15) is not 0 and var d) return (Shelf.FilesOf(d), ""); nint h = GetClipboardData(13); if (h == 0) return ([], ""); nint p = GlobalLock(h); try { return ([], Marshal.PtrToStringUni(p) ?? ""); } finally { GlobalUnlock(h); } } finally { CloseClipboard(); }
    }
    [DllImport("user32.dll")] static extern nint GetClipboardData(uint f);
    public static void Set(nint owner, string s)
    {
        if (!OpenClipboard(owner)) return;
        try { EmptyClipboard(); SetClipboardData(13, Marshal.StringToHGlobalUni(s)); } finally { CloseClipboard(); }
    }
}
