using System.Diagnostics;
using System.Text.Json.Nodes;
using Vortice.Direct2D1;

namespace Finishbell.Services;

enum Phase { Running, Done, Failed }
enum Kind { Idle, Media, Job, Agents, Request, Timer, Away, Notice, Send }
enum AgentState { Idle, Working, Waiting, Done, Failed }

/// <summary>Anything with a beginning and an end: a render, a build, an export.</summary>
sealed class Job
{
    public required string Id;
    public string Title = "Task", Detail = "", Icon = "task", Preview = "", LogTail = "", OpenPath = "", Then = "", Key = "", Note = "", Link = "";
    /// <summary>How long this same work took before, and over how many runs.</summary>
    public (double Seconds, int Runs)? Usual;
    public double? Progress; public double? Eta;
    public Phase Phase; public bool Seen;
    public uint Pid; public nint Window;
    /// <summary>Whoever sent this can end it when asked, and has been asked.</summary>
    public bool CanStop, Stopping;
    /// <summary>It runs on another machine, so nothing that happens to this PC can cut it off.</summary>
    public bool Elsewhere => Id.StartsWith("on-", StringComparison.Ordinal);
    /// <summary>A window somebody asked about, and whether its end is a judgement rather than something it said.</summary>
    public bool Watched, Unsure;
    /// <summary>What it takes to start this again: a command and its folder, or a file to open.</summary>
    public JsonObject? Again; public int? Frame;
    /// <summary>The question it is stuck on, for example "Overwrite? [y/N]".</summary>
    public string Asks = "";
    /// <summary>A browser tab this belongs to.</summary>
    public string Tab = "";
    public DateTime Started = DateTime.UtcNow, Updated = DateTime.UtcNow, Moved = DateTime.UtcNow, Ended;
    readonly Queue<(DateTime T, double P)> _samples = new();

    public void SetProgress(double? p)
    {
        if (p is { } v)
        {
            v = Math.Clamp(v, 0, 1);
            if (Progress is { } old && v < old - 0.02) _samples.Clear();
            _samples.Enqueue((DateTime.UtcNow, v));
            while (_samples.Count > 240 || (_samples.Count > 2 && (DateTime.UtcNow - _samples.Peek().T).TotalSeconds > 90)) _samples.Dequeue();
            p = v;
        }
        Progress = p;
    }

    /// <summary>Seconds left: the sender's own estimate if it gave one, otherwise from recent speed.</summary>
    public double? Remaining
    {
        get
        {
            if (Phase != Phase.Running) return null;
            double age = (DateTime.UtcNow - Updated).TotalSeconds;
            if (Eta is { } e) return Math.Max(0, e - age);
            if (Guess is { } g) return Usual!.Value.Seconds * (1 - g);
            if (Progress is not { } p || p <= 0.005 || _samples.Count < 2) return null;
            var a = _samples.Peek(); double dp = p - a.P, dt = (_samples.Last().T - a.T).TotalSeconds;
            if (dt < 2 || dp <= 0) return null;
            return Math.Max(0, (1 - p) * dt / dp - age);
        }
    }
    /// <summary>How far along it probably is, going by last time. Only when nothing better is known, and no longer once it runs over.</summary>
    public double? Guess => Phase == Phase.Running && Progress is null && Eta is null && Usual is { } u && Elapsed.TotalSeconds < u.Seconds ? Elapsed.TotalSeconds / u.Seconds : null;
    public TimeSpan Elapsed => (Phase == Phase.Running ? DateTime.UtcNow : Ended) - Started;
}

sealed class Session
{
    public required string Id, Agent; // see Names.Agent
    public string Cwd = "", Title = "", Doing = "", Last = "", Model = "", Host = "", Log = "", On = ""; // Host: the program whose window it lives in; On: the other machine it runs on
    public AgentState State; public bool Seen = true, Desktop, Behind; // Behind: its turn is over, but something it started goes on
    public uint Pid; public nint Window;
    public DateTime Started = DateTime.UtcNow, Updated = DateTime.UtcNow, TurnStarted = DateTime.UtcNow;
    public string Project => On.Length > 0 ? $"{Folder} on {On}" : Folder;
    string Folder => Cwd.Length == 0 ? AgentName : Path.GetFileName(Cwd.TrimEnd('\\', '/')) is { Length: > 0 } n ? n : Cwd;
    public string AgentName => Names.Agent(Agent);
}

/// <summary>Something worth knowing that is not work itself: what a restart cut off, a job that waits for an answer, a reason this PC may not last the night.</summary>
sealed class Notice
{
    public required string Key; public required string Title; public string Icon = "\uE946", Dismiss = "Dismiss"; public int Priority = 60; public DateTime At = DateTime.UtcNow;
    public readonly List<Line> Rows = []; public Action? Gone; public (string Label, Action Do)? Also;
    /// <param name="Button">What a click on the row does, in a word or two; empty when there is nothing to do.</param>
    public sealed record Line(string Id, string Title, string Detail = "", string Button = "", Action? Do = null);
}

sealed class Limit { public double Used; public DateTime Resets; public string Label = ""; }

/// <summary>A question an agent is blocked on. Completing <see cref="Answer"/> with null means "ask as usual".</summary>
sealed class Request
{
    public required string Id; public required Session Session;
    public string Tool = "", Verb = "", Body = "", Reason = "", Cwd = ""; public Risk.Say? Risk;
    public JsonObject? Questions; public int Step; public readonly Dictionary<string, List<string>> Answers = []; public bool Typing; public string Draft = ""; public readonly HashSet<string> Picked = [];
    public DateTime Asked = DateTime.UtcNow, Expires; public bool Remote; // Remote: asked while nobody was here, and answerable from the phone
    public readonly TaskCompletionSource<JsonObject?> Answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
    // Presentation state used by the safety guard.
    public DateTime? Settled; public float Scroll, ScrollMax; public bool ReadToEnd;
}

sealed class CountDown
{
    public required string Id; public string Title = "Timer"; public TimeSpan Length; public DateTime Ends; public TimeSpan? Paused; public bool Rang; public DateTime RangAt;
    public TimeSpan Left => Paused ?? (Ends > DateTime.UtcNow ? Ends - DateTime.UtcNow : TimeSpan.Zero);
}

sealed class MediaState
{
    public string Title = "", Artist = "", Album = "", App = "", AppId = ""; public bool Playing, CanSeek, CanNext, CanPrev, CanToggle = true;
    public TimeSpan Duration, Position; public DateTime PositionAt = DateTime.UtcNow; public double Rate = 1; public DateTime LastActive = DateTime.UtcNow;
    public byte[]? Art; public int ArtVersion; public List<(double At, string Text)>? Lyrics;
    /// <summary>Which line is being sung: -1 before the first.</summary>
    public int Line { get { if (Lyrics is not { } l) return -1; double t = Now.TotalSeconds + 0.15; int i = -1; while (i + 1 < l.Count && l[i + 1].At <= t) i++; return i; } }
    public TimeSpan Now { get { var p = Position + (Playing && DateTime.UtcNow > PositionAt ? (DateTime.UtcNow - PositionAt) * Rate : TimeSpan.Zero); return p > Duration && Duration > TimeSpan.Zero ? Duration : p; } }
}

readonly record struct Slot(string Key, Kind Kind, int Priority, object? Ref);

static class Names
{
    public static string Agent(string a) => a switch
    {
        "claude" => "Claude", "codex" => "Codex", "kilo" => "Kilo", "cursor" => "Cursor", "antigravity" => "Antigravity", "copilot" => "Copilot", "gemini" => "Gemini", "opencode" => "OpenCode", "qwen" => "Qwen", "droid" => "Droid", _ => a,
    };
}

/// <summary>Everything the island can show. Only touched from the UI thread.</summary>
sealed class Hub(Action<Action> post)
{
    public readonly Dictionary<string, Job> Jobs = [];
    public readonly Dictionary<string, Session> Sessions = [];
    public readonly List<Request> Requests = [];
    public readonly List<CountDown> Timers = [];
    public readonly Dictionary<string, List<Limit>> Limits = [];
    /// <summary>What finished while nobody was here, until it has been looked at.</summary>
    public readonly List<Entry> Missed = [];
    public readonly List<Notice> Notices = [];
    public MediaState? Media;
    /// <summary>The link a phone can send and fetch files with, while there is one.</summary>
    public Send.Link? Link;
    public readonly Usual Usual = new();
    public event Action? Changed;
    public event Action<Job>? Finished;
    /// <summary>Raised for moments worth widening the pill for: key, text, tint.</summary>
    public event Action<string, string, Phase>? Announce;

    public void Post(Action a) => post(a);
    public void Touch() => Changed?.Invoke();
    public void Say(string key, string text, Phase p) => Announce?.Invoke(key, text, p);

    /// <summary>What deserves space right now, most important first. The first is the pill, the second the bubble.</summary>
    public List<Slot> Slots()
    {
        var now = DateTime.UtcNow; var l = new List<Slot>();
        if (Requests.Count > 0) l.Add(new("request", Kind.Request, 100, Requests[0]));
        foreach (var t in Timers) l.Add(new("timer:" + t.Id, Kind.Timer, t.Rang ? 90 : 55, t));
        foreach (var j in Jobs.Values)
        {
            if (j.Phase != Phase.Running && (j.Seen || now - j.Ended > TimeSpan.FromMinutes(30))) continue;
            l.Add(new("job:" + j.Id, Kind.Job, j.Phase switch { Phase.Failed => 80, Phase.Done => 70, _ => 50 }, j));
        }
        foreach (var n in Notices) l.Add(new("note:" + n.Key, Kind.Notice, n.Priority, n));
        if (Link is { } link) l.Add(new("send", Kind.Send, 40, link));
        if (Missed.Count > 0) l.Add(new("away", Kind.Away, 75, null));
        int agents = 0;
        foreach (var s in Sessions.Values)
            agents = Math.Max(agents, s.State switch { AgentState.Waiting => 85, AgentState.Failed when !s.Seen => 78, AgentState.Done when !s.Seen => 65, AgentState.Working => 45, _ => 0 });
        if (agents > 0) l.Add(new("agents", Kind.Agents, agents, null));
        if (Media is { } m && (m.Playing || now - m.LastActive < TimeSpan.FromSeconds(45))) l.Add(new("media", Kind.Media, m.Playing ? 30 : 10, m));
        return [.. l.OrderByDescending(s => s.Priority).ThenByDescending(s => (s.Ref as Job)?.Progress ?? 0)];
    }

    public IEnumerable<Session> Shown()
    {
        var now = DateTime.UtcNow;
        return Sessions.Values.Where(s => s.State != AgentState.Idle || now - s.Updated < TimeSpan.FromHours(3))
            .OrderByDescending(s => s.State switch { AgentState.Waiting => 3, AgentState.Failed when !s.Seen => 2, AgentState.Done when !s.Seen => 2, AgentState.Working => 1, _ => 0 }).ThenByDescending(s => s.Updated);
    }

    public void MarkSeen(string key)
    {
        bool c = false;
        if (key.StartsWith("job:") && Jobs.TryGetValue(key[4..], out var j) && j.Phase != Phase.Running && !j.Seen) { j.Seen = true; c = true; }
        if (key == "agents") foreach (var s in Sessions.Values) if (!s.Seen && s.State is AgentState.Done or AgentState.Failed) { s.Seen = true; c = true; }
        if (c) Touch();
    }

    // ---- notices ----

    /// <summary>Shows a notice, or changes the one already there. It widens the pill only when it is new or says something else.</summary>
    public void Tell(Notice n, bool aloud = true)
    {
        int i = Notices.FindIndex(x => x.Key == n.Key); bool same = i >= 0 && Notices[i].Title == n.Title; if (i >= 0) { n.At = Notices[i].At; Notices[i] = n; } else Notices.Add(n);
        if (aloud && !same) Say("note:" + n.Key, n.Title, Phase.Running); Touch();
    }
    public void Untell(string key, bool byHand = false)
    {
        if (Notices.FirstOrDefault(n => n.Key == key) is not { } n) return; Notices.Remove(n); if (byHand) n.Gone?.Invoke(); Touch();
    }

    // ---- jobs ----

    public Job Upsert(string id, JsonObject o)
    {
        if (!Jobs.TryGetValue(id, out var j) || (j.Phase != Phase.Running && Str(o, "state") is null or "running" && o.ContainsKey("title")))
            Jobs[id] = j = new Job { Id = id };
        var before = (j.Progress, j.Detail);
        j.Title = Clip(Str(o, "title"), 80) ?? j.Title;
        j.Detail = Clip(Str(o, "detail"), 120) ?? j.Detail;
        j.Icon = Str(o, "icon") ?? j.Icon;
        if (Str(o, "log") is { } lg) j.LogTail = lg.Length > 12000 ? "…" + lg[^11999..] : lg; // its end is what matters
        j.Note = Clip(Str(o, "note"), 120) ?? j.Note;
        if (Str(o, "link") is { } ln && Web(ln)) j.Link = ln;
        if (Str(o, "key") is { Length: > 0 } key && j.Key.Length == 0) { j.Key = Usual.Key(key); j.Usual = Usual.For(j.Key); }
        if (Str(o, "then") is { } th && Services.Then.Valid(th)) j.Then = th;
        if (Num(o, "elapsed") is { } el and > 0 and < 1e7) j.Started = DateTime.UtcNow.AddSeconds(-el); // noticed late
        if (Str(o, "preview") is { } pv && LocalFile(pv)) j.Preview = pv;
        if (Str(o, "open") is { } op && LocalFile(op)) j.OpenPath = op;
        if (o.ContainsKey("progress")) j.SetProgress(Num(o, "progress"));
        if (o.ContainsKey("eta")) j.Eta = Num(o, "eta");
        if (o["again"] is JsonObject ag) j.Again = (JsonObject)ag.DeepClone(); if (Num(o, "frame") is { } fr) j.Frame = (int)fr; if (Str(o, "asks") is { } q) j.Asks = Clip(q, 140)!; if (Str(o, "tab") is { Length: < 80 } tab) j.Tab = tab;
        if (o["stop"] is JsonValue sv && sv.TryGetValue(out bool can)) j.CanStop = can;
        if (before != (j.Progress, j.Detail)) j.Moved = DateTime.UtcNow;
        if (Num(o, "pid") is { } pid) j.Pid = (uint)pid;
        if (Num(o, "window") is { } w) j.Window = (nint)w;
        j.Updated = DateTime.UtcNow;
        var state = Str(o, "state");
        if (state is "done" or "failed" && j.Phase == Phase.Running) Finish(j, state == "done" ? Phase.Done : Phase.Failed);
        Touch();
        return j;
    }

    /// <summary>For work that was called off: it simply goes, without a word.</summary>
    public bool Forget(string id) { bool c = Jobs.Remove(id); if (c) Touch(); return c; }

    public void Finish(Job j, Phase p)
    {
        j.Phase = p; j.Ended = DateTime.UtcNow; j.Eta = null;
        if (p == Phase.Done) { j.SetProgress(1); if (j.Key.Length > 0) Usual.Add(j.Key, j.Elapsed.TotalSeconds); }
        Say("job:" + j.Id, p == Phase.Done ? j.Icon is "record" or "phone" ? j.Title : $"{j.Title} {(j.Unsure ? "looks done" : "done")}" : $"{j.Title} failed", p);
        Finished?.Invoke(j); Touch();
    }

    /// <summary>Paths may only point at local drives, so a preview can never make Windows contact another machine.</summary>
    static bool LocalFile(string p) => p.Length > 3 && char.IsAsciiLetter(p[0]) && p[1] == ':' && p[2] is '\\' or '/';

    /// <summary>Links open only when clicked, and only ordinary secure web pages.</summary>
    public static bool Web(string s) => s.Length < 2000 && Uri.TryCreate(s, UriKind.Absolute, out var u) && u.Scheme == "https" && u.UserInfo.Length == 0;

    /// <summary>Once a second: notices crashed jobs, finished timers and stale sessions.</summary>
    public void Tick()
    {
        var now = DateTime.UtcNow;
        foreach (var j in Jobs.Values.ToList())
        {
            if (j.Phase == Phase.Running && j.Pid != 0 && !Alive(j.Pid))
            {
                j.Detail = j.LogTail.Length > 0 ? j.Detail : "It closed before finishing";
                Finish(j, Phase.Failed);
            }
            else if (j.Phase == Phase.Running && j.Pid == 0 && now - j.Updated > TimeSpan.FromMinutes(30)) { Jobs.Remove(j.Id); Touch(); }
            else if (j.Phase != Phase.Running && now - j.Ended > TimeSpan.FromHours(4)) Jobs.Remove(j.Id);
        }
        foreach (var t in Timers.ToList())
        {
            if (!t.Rang && t.Paused is null && t.Ends <= now) { t.Rang = true; t.RangAt = now; Say("timer:" + t.Id, t.Title == "Timer" ? "Time's up" : t.Title, Phase.Done); Touch(); }
            else if (t.Rang && now - t.RangAt > TimeSpan.FromMinutes(5)) { Timers.Remove(t); Touch(); }
        }
        foreach (var s in Sessions.Values.ToList())
        {
            bool gone = s.Pid != 0 && !Alive(s.Pid);
            if (gone && s.State is AgentState.Working or AgentState.Waiting) { s.State = AgentState.Idle; Touch(); }
            // Desktop sessions have no process of their own to watch, so a long silence is the only sign.
            if (s.State == AgentState.Working && now - s.Updated > TimeSpan.FromMinutes(20)) { s.State = AgentState.Idle; Touch(); }
            if (now - s.Updated > TimeSpan.FromHours(12)) Sessions.Remove(s.Id);
        }
    }

    static bool Alive(uint pid)
    {
        nint h = Win.OpenProcess(0x100000 | 0x1000, false, pid);
        if (h == 0) return false;
        bool alive = Win.WaitForSingleObjectEx(h, 0, false) != 0; Win.CloseHandle(h); return alive;
    }

    public CountDown StartTimer(TimeSpan length, string title = "Timer")
    {
        var t = new CountDown { Id = Guid.NewGuid().ToString("n")[..6], Length = length, Ends = DateTime.UtcNow + length, Title = title };
        Timers.Add(t); Touch(); return t;
    }

    public static string? Str(JsonNode? o, string k) => o is JsonObject x && x[k] is JsonValue v && v.TryGetValue(out string? s) ? s : null;
    public static double? Num(JsonNode? o, string k) => o is JsonObject x && x[k] is JsonValue v ? v.TryGetValue(out double d) && double.IsFinite(d) ? d : null : null;
    public static string? Clip(string? s, int n) => s is null ? null : s.Length <= n ? s : s[..(n - 1)] + "…";
}

static class Fmt
{
    public static string Pct(double p) => $"{(int)Math.Floor(p * 100 + 0.0001)}%";
    public static string Clock(TimeSpan t) => t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
    public static string Took(TimeSpan t) => t.TotalSeconds < 60 ? $"{Math.Max(1, (int)t.TotalSeconds)}s" : t.TotalHours < 1 ? $"{t.Minutes}m {t.Seconds}s" : $"{(int)t.TotalHours}h {t.Minutes}m";
    public static string Left(double sec) => sec < 60 ? $"{Math.Max(1, (int)Math.Ceiling(sec / 5) * 5)}s left" : sec < 3600 ? $"{(int)Math.Round(sec / 60)} min left" : $"{(int)(sec / 3600)}h {(int)(sec % 3600 / 60)}m left";
    public static string About(double sec) => sec < 55 ? $"{Math.Max(1, (int)Math.Round(sec / 5)) * 5} s" : sec < 3570 ? $"{(int)Math.Round(sec / 60)} min" : $"{(int)(sec / 3600)}h {(int)(sec % 3600 / 60)}m";
    public static string At(double sec) => DateTime.Now.AddSeconds(sec).ToShortTimeString();
    public static string Ago(DateTime utc)
    {
        var t = DateTime.UtcNow - utc;
        return t.TotalSeconds < 60 ? "now" : t.TotalMinutes < 60 ? $"{(int)t.TotalMinutes}m" : t.TotalHours < 24 ? $"{(int)t.TotalHours}h" : $"{(int)t.TotalDays}d";
    }
}
