using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Finishbell.Services;

/// <summary>
/// "Tell me when this is done", for any window. It looks once a second at how much of the PC the program uses, together with everything it
/// started, and leaves the judging to <see cref="Quiet"/>. Nothing runs here while nobody waits for a window.
/// </summary>
sealed class Until(Hub hub)
{
    static bool Testing => Environment.GetEnvironmentVariable("FINISHBELL_TEST") == "1";
    sealed class One
    {
        public required uint Pid; public required nint Window, Process; public required string Id, App, Title; public Quiet Judge = new(); public Dictionary<uint, (long Cpu, long Io, long Made)> Was = []; public HashSet<nint> Windows = [];
        public volatile string Then = ""; public string News = "", Said = ""; public double? Bar; public DateTime BarAt; public Quiet.Say State; public DateTime Ended, Started = DateTime.UtcNow; public double Again; public bool Front; public long At, NewsAt; public List<JsonArray>? Trace;
    }
    readonly List<One> _all = []; readonly Lock _lock = new(); Thread? _thread; static readonly Dictionary<string, double> Lulls = []; static string LullFile => Path.Combine(Settings.Data, "pauses.json");

    // Windows that many unrelated things share, where "done" would mean nothing.
    static readonly Regex Shared = new("^(chrome|msedge|firefox|brave|opera|vivaldi|arc|zen)$", RegexOptions.IgnoreCase), Never = new("^(explorer|dwm|csrss|searchhost|startmenuexperiencehost|shellexperiencehost|textinputhost|systemsettings|taskmgr|finishbell)$", RegexOptions.IgnoreCase);

    /// <returns>What is wrong with it, or null when it is being watched.</returns>
    public string? Start(uint pid, nint window = 0, string title = "", string then = "")
    {
        if (window == 0) window = First(pid); if (window != 0) { if (pid == 0) Win.GetWindowThreadProcessId(window, out pid); pid = Real(window, pid); } string app = Path.GetFileNameWithoutExtension(Win.ProcessPath(pid));
        if (pid == 0 || app.Length == 0) return "That window cannot be followed"; if (Shared.IsMatch(app)) return "For a web page, use “Follow this page” in the browser extension"; if (Never.IsMatch(app)) return "That one has nothing to wait for";
        nint h = Win.OpenProcess(0x101000, false, pid); if (h == 0) return "Windows does not let that program be followed"; if (title.Length == 0) title = Short(window == 0 ? "" : Win.WindowText(window), app);
        var o = new One { Pid = pid, Window = window, Process = h, Id = "done-" + pid, App = app, Title = title, Then = then }; lock (Lulls) { if (Lulls.Count == 0) Load(); o.Judge.Known = Lulls.GetValueOrDefault(app.ToLowerInvariant()); } o.Windows = [.. WindowsOf(pid)];
        lock (_lock) { foreach (var x in _all.Where(x => x.Pid == pid).ToList()) { _all.Remove(x); Win.CloseHandle(x.Process); } if (Testing) o.Trace = []; _all.Add(o); if (_thread is not { IsAlive: true }) { _thread = new Thread(Loop) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "until" }; _thread.Start(); } }
        hub.Post(() => { hub.Upsert(o.Id, new() { ["title"] = title, ["detail"] = "Waiting for it to begin", ["state"] = "running", ["window"] = (long)window, ["then"] = then, ["stop"] = true }); if (hub.Jobs.GetValueOrDefault(o.Id) is { } j) { j.Watched = true; } }); Log.Write("waits for " + app); return null;
    }

    /// <summary>The part of a window's title that names the work: "trailer.prproj", not the whole of "Adobe Premiere Pro 2027 - D:\films\trailer.prproj *".</summary>
    public static string Short(string t, string app) { t = Regex.Replace(t.Trim(), @"^[*●•]\s*|\s*[*●•]$", ""); var m = Regex.Match(t, @"[^\\/:*?""<>|]+\.[A-Za-z][A-Za-z0-9]{1,8}(?=\s|\*|$|""|\))"); string s = m.Success ? m.Value.Trim() : t; return s.Length is > 1 and < 60 ? s : app; }
    public void Forget(string id) { lock (_lock) foreach (var x in _all.Where(x => x.Id == id).ToList()) { _all.Remove(x); Win.CloseHandle(x.Process); } }
    /// <summary>A program's own progress, from the part of this app that reads it. True when that is all that should be done with it.</summary>
    public bool Took(string app, double v) { lock (_lock) { bool any = false; foreach (var x in _all.Where(x => x.Ended == default && x.App.Equals(app, StringComparison.OrdinalIgnoreCase))) { x.Bar = v; x.BarAt = DateTime.UtcNow; any = true; } return any; } }
    public bool Any { get { lock (_lock) return _all.Count > 0; } }
    /// <summary>For tests: everything that was read, so that a real run can be judged again later.</summary>
    public JsonArray? Trace(string id) { lock (_lock) return _all.FirstOrDefault(x => x.Id == id)?.Trace is { } t ? new JsonArray([.. t.Select(x => x.DeepClone())]) : null; }

    Gpu? _cards;
    void Loop()
    {
        _cards ??= new Gpu(() => Any); _cards.Wake(); var gpu = _cards; int n = 0;
        while (true)
        {
            List<One> l; lock (_lock) { if (_all.Count == 0) { _thread = null; return; } l = [.. _all]; }
            try { var tree = Stuck.Tree(); var g = gpu.Now; bool full = Full(); foreach (var o in l) Look(o, tree, g, full); } catch (Exception e) { if (n++ < 5) Log.Write("until: " + e.Message); }
            Thread.Sleep(1000);
        }
    }

    void Look(One o, Dictionary<uint, List<(uint Pid, string Name)>> tree, Dictionary<uint, double> gpu, bool full)
    {
        long now = Environment.TickCount64; double dt = o.At == 0 ? 0 : (now - o.At) / 1000.0; o.At = now;
        if (Win.WaitForSingleObjectEx(o.Process, 0, false) == 0) { Gone(o); return; }
        long cpu = 0, io = 0; double g = 0; var next = new Dictionary<uint, (long, long, long)>(); var todo = new Queue<(uint Pid, long Made)>([(o.Pid, 0)]);
        while (todo.Count > 0 && next.Count < 400)
        {
            var (p, made) = todo.Dequeue(); if (next.ContainsKey(p) || Stuck.Use(p) is not { } u || u.Made < made) continue; // an old number that was given away again is not a child
            next[p] = (u.Cpu, u.Io, u.Made); g += gpu.GetValueOrDefault(p); var was = o.Was.TryGetValue(p, out var w) && w.Made == u.Made ? w : (Cpu: 0, Io: 0, u.Made); if (o.At != 0 && o.Was.Count > 0) { cpu += u.Cpu - was.Cpu; io += u.Io - was.Io; }
            if (tree.TryGetValue(p, out var kids)) foreach (var (k, _) in kids) todo.Enqueue((k, u.Made));
        }
        bool first = o.Was.Count == 0; o.Was = next; if (first || dt < 0.2) return;
        nint f = Win.GetForegroundWindow(); uint fp = 0; if (f != 0) Win.GetWindowThreadProcessId(f, out fp); bool front = next.ContainsKey(fp) || f == o.Window, news = false;
        if (front) foreach (var h in WindowsOf(o.Pid)) o.Windows.Add(h); else foreach (var h in WindowsOf(o.Pid)) if (o.Windows.Add(h) && DateTime.UtcNow - o.Started > TimeSpan.FromSeconds(5)) { news = true; o.News = Win.WindowText(h); o.NewsAt = now; }
        if (o.News.Length > 0 && o.Judge.Still == 0 && now - o.NewsAt > 12000) o.News = ""; // it went on working, so that window was not the end
        double? bar = o.Bar is { } b && DateTime.UtcNow - o.BarAt < TimeSpan.FromSeconds(16) ? b : null; if (bar == null) o.Bar = null;
        var look = new Quiet.Look(cpu / 1e7 / dt, g, io / dt, front, bar, news, full); o.Trace?.Add(new JsonArray(Math.Round(look.Cpu, 3), Math.Round(g, 1), Math.Round(look.Io), front, bar, news, Math.Round(dt, 2), full));
        if (o.Ended != default) { After(o, look, dt); return; }
        if (o.Judge.Still > 3 || now / 1000 % 5 == 0) hub.Post(() => o.Then = hub.Jobs.GetValueOrDefault(o.Id)?.Then ?? ""); o.Judge.Careful = o.Then is "sleep" or "shutdown"; var s = o.Judge.Step(look, dt); if (o.Trace is { Count: > 20000 }) o.Trace.Clear();
        if (s == Quiet.Say.Done) { Finish(o); return; }
        string say = s switch { Quiet.Say.Waiting => "Waiting for it to begin", Quiet.Say.Checking when o.Judge.Still > 8 => "Quiet, making sure it is done", _ => "Working" }; var m = new JsonObject { ["detail"] = say }; if (bar != null || o.Said != say) { o.Said = say; m["progress"] = bar; Tell(o, m); } else if (now / 1000 % 60 == 0) Tell(o, m);
        o.State = s;
    }
    void Tell(One o, JsonObject m) => hub.Post(() => { if (hub.Jobs.ContainsKey(o.Id)) hub.Upsert(o.Id, m); else Forget(o.Id); });

    static readonly Regex Wrong = new(@"\b(error|failed|failure|crash(ed)?|not responding|could not|unable to|fehler|erreur|errore)\b", RegexOptions.IgnoreCase);
    void Finish(One o)
    {
        double ago = o.Judge.Since; o.Ended = DateTime.UtcNow; bool sure = o.Judge.Sure, bad = o.News.Length > 0 && Wrong.IsMatch(o.News); string at = DateTime.Now.AddSeconds(-ago).ToShortTimeString();
        string note = o.News.Length > 0 ? $"It shows “{Hub.Clip(o.News, 60)}”" : sure ? "" : $"It has been quiet since {at}"; Log.Write($"{o.App} {(sure ? "is" : "looks")} done: quiet for {ago:0} s of {o.Judge.Needs:0}, worked {o.Judge.Worked:0} s, longest pause {o.Judge.Lull:0} s");
        hub.Post(() => { if (!hub.Jobs.TryGetValue(o.Id, out var j) || j.Phase != Phase.Running) return; j.Unsure = !sure; j.Ended = default; hub.Upsert(o.Id, bad ? new() { ["state"] = "failed", ["detail"] = note } : new() { ["state"] = "done", ["note"] = note }); if (j.Started < DateTime.UtcNow.AddSeconds(-ago)) j.Ended = DateTime.UtcNow.AddSeconds(-ago); });
    }

    /// <summary>It may have been a long pause after all. Then it says so, goes on watching, and remembers how long this program can pause.</summary>
    void After(One o, in Quiet.Look l, double dt)
    {
        // Once somebody is back at it, whatever it does next is new work.
        if (l.Front) o.Front = true; double since = (DateTime.UtcNow - o.Ended).TotalSeconds; if (since > 900 && o.Judge.Known > 0) Learnt(o.App, o.Judge.Known * 0.7); if (o.Front || since > 900) { Forget(o.Id); return; } // it really was done, so next time it need not wait quite as long
        var s = o.Judge; double still = s.Still; s.Step(l, dt); o.Again = s.Still == 0 ? o.Again + dt : Math.Max(0, o.Again - dt); if (o.Again < 12) return;
        o.Again = 0; o.Ended = default; o.News = ""; o.Said = ""; double pause = Math.Max(still, s.Lull); Learnt(o.App, Math.Min(600, Math.Max(pause, s.Known))); Log.Write($"{o.App} went on after {pause:0} s");
        hub.Post(() => { string then = ""; if (hub.Jobs.TryGetValue(o.Id, out var j)) then = j.Then; hub.Jobs.Remove(o.Id); var n = hub.Upsert(o.Id, new() { ["title"] = o.Title, ["detail"] = "It went on after a pause", ["state"] = "running", ["window"] = (long)o.Window, ["then"] = then, ["stop"] = true, ["elapsed"] = (DateTime.UtcNow - o.Started).TotalSeconds }); n.Watched = true; hub.Say("job:" + o.Id, $"{o.Title} goes on after all", Phase.Running); });
    }

    void Gone(One o)
    {
        int code = GetExitCodeProcess(o.Process, out int c) ? c : 0; bool worked = o.Judge.Begun, over = o.Ended != default; Forget(o.Id); if (over) return;
        hub.Post(() => { if (!hub.Jobs.TryGetValue(o.Id, out var j) || j.Phase != Phase.Running) return; if (!worked && code == 0) { hub.Forget(o.Id); return; } hub.Upsert(o.Id, code == 0 ? new() { ["state"] = "done", ["note"] = "It finished and closed" } : new() { ["state"] = "failed", ["detail"] = code < -1000 ? "It crashed" : $"It closed with code {code}" }); });
    }

    long _idle, _total; bool _full;
    bool Full()
    {
        if (!GetSystemTimes(out long idle, out long kernel, out long user)) return false; long all = kernel + user, t = all - _total, i = idle - _idle; if (t < 1_000_000) return _full; bool first = _total == 0; (_total, _idle) = (all, idle); return _full = !first && i < t * 0.06; // kernel time has the idle time in it
    }
    [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

    // ---- windows ----

    static List<nint> WindowsOf(uint pid)
    {
        var l = new List<nint>(); Win.EnumWindows((h, _) => { Win.GetWindowThreadProcessId(h, out uint p); if (p == pid && Win.IsWindowVisible(h) && (Win.DwmGetWindowAttribute(h, 14, out int cloaked, 4) != 0 || cloaked == 0) && Win.GetWindowRect(h, out var r) && r.W > 120 && r.H > 60 && Win.WindowText(h).Length > 0 && (Win.GetWindowLongPtrW(h, -20) & 0x80) == 0) l.Add(h); return true; }, 0); return l;
    }
    static nint First(uint pid) => pid == 0 ? 0 : WindowsOf(pid).FirstOrDefault();
    /// <summary>Apps from the Store live in a frame that belongs to Windows; the program itself is inside it.</summary>
    static uint Real(nint h, uint pid) { if (!Path.GetFileName(Win.ProcessPath(pid)).Equals("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase)) return pid; uint found = pid; EnumChildWindows(h, (c, _) => { Win.GetWindowThreadProcessId(c, out uint p); if (p == pid) return true; found = p; return false; }, 0); return found; }

    public static void Learnt(string app, double pause) { lock (Lulls) { if (Lulls.Count == 0) Load(); if (pause < 15) Lulls.Remove(app.ToLowerInvariant()); else Lulls[app.ToLowerInvariant()] = pause; Save(); } }
    static void Load() { Lulls[""] = 0; try { if (File.Exists(LullFile) && JsonNode.Parse(File.ReadAllText(LullFile)) is JsonObject o) foreach (var (k, _) in o) if (Hub.Num(o, k) is { } v) Lulls[k] = v; } catch (Exception e) when (e is IOException or JsonException) { } }
    static void Save() { try { var o = new JsonObject(); foreach (var (k, v) in Lulls) if (k.Length > 0) o[k] = Math.Round(v); File.WriteAllText(LullFile, o.ToJsonString()); } catch (IOException) { } }

    delegate bool Each(nint h, nint l);
    [DllImport("user32.dll")] static extern bool EnumChildWindows(nint h, Each e, nint l);
    [DllImport("kernel32.dll")] static extern bool GetExitCodeProcess(nint h, out int code);

    /// <summary>How busy each program keeps the graphics card, the way Task Manager reads it.
    /// The first look takes Windows many seconds, so it has a thread of its own, which ends when nobody waits for a window.</summary>
    sealed class Gpu(Func<bool> wanted)
    {
        public volatile Dictionary<uint, double> Now = []; Thread? _t; byte[] _b = new byte[1 << 16];
        public void Wake() { if (_t is { IsAlive: true }) return; _t = new Thread(Run) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "gpu" }; _t.Start(); }
        void Run()
        {
            long t = Environment.TickCount64; if (PdhOpenQueryW(null, 0, out nint q) != 0) return;
            try { if (PdhAddEnglishCounterW(q, @"\GPU Engine(*)\Utilization Percentage", 0, out nint c) != 0) return; PdhCollectQueryData(q); if (Testing) Log.Write($"graphics counters after {Environment.TickCount64 - t} ms"); while (wanted()) { Thread.Sleep(2000); if (PdhCollectQueryData(q) == 0 && Read(c) is { } d) Now = d; } } finally { PdhCloseQuery(q); Now = []; }
        }
        unsafe Dictionary<uint, double>? Read(nint c)
        {
            int size = _b.Length, count; uint r; fixed (byte* p = _b) r = PdhGetFormattedCounterArrayW(c, 0x200, ref size, out count, p); if (r == 0x800007D2) { _b = new byte[size + 16384]; size = _b.Length; fixed (byte* p = _b) r = PdhGetFormattedCounterArrayW(c, 0x200, ref size, out count, p); } if (r != 0) return null;
            var d = new Dictionary<uint, double>(); fixed (byte* p = _b) for (int i = 0; i < count; i++) { var it = (Item*)(p + i * sizeof(Item)); if (it->Status > 1 || it->Value <= 0) continue; var name = Marshal.PtrToStringUni(it->Name)!; int e = name.IndexOf('_', 4); if (name.StartsWith("pid_") && e > 4 && uint.TryParse(name.AsSpan(4, e - 4), out uint pid)) d[pid] = Math.Max(d.GetValueOrDefault(pid), it->Value); } // the busiest part of the card counts, as in Task Manager
            return d;
        }
        [StructLayout(LayoutKind.Sequential)] struct Item { public nint Name; public uint Status; public double Value; }
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhOpenQueryW(string? src, nint user, out nint q); [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhAddEnglishCounterW(nint q, string path, nint user, out nint c);
        [DllImport("pdh.dll")] static extern uint PdhCollectQueryData(nint q); [DllImport("pdh.dll")] static extern unsafe uint PdhGetFormattedCounterArrayW(nint c, uint fmt, ref int size, out int count, byte* items); [DllImport("pdh.dll")] static extern uint PdhCloseQuery(nint q);
    }
}
