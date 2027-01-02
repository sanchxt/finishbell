using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Finishbell.Services;

/// <summary>
/// A list of commands that run one after the other: now, at a time, or once what is running is through. Each runs through our own helper, in a
/// window that stays in the taskbar. The list is encrypted for this Windows account, because a command can hold a password, and after a restart
/// of the PC nothing goes on without a click.
/// </summary>
sealed class Night(Hub hub, Action<bool> power, Action<string, string, bool> tell)
{
    static bool Testing => Environment.GetEnvironmentVariable("FINISHBELL_TEST") == "1"; static string FileName => Path.Combine(Settings.Data, "queue.dat");
    const int Cancelled = unchecked((int)0xC000013A);
    sealed class Item
    {
        public string Id = Guid.NewGuid().ToString("n")[..8], Command = "", Dir = "", Title = "", State = "waiting", Why = ""; public int Tries = 1, Tried, Pid; public long Born; public double Took; public DateTime Began, Not; public int? Frame; public bool Stopped;
        public JsonObject Json() => new() { ["id"] = Id, ["command"] = Command, ["dir"] = Dir, ["title"] = Title, ["state"] = State, ["why"] = Why, ["tries"] = Tries, ["tried"] = Tried, ["took"] = Math.Round(Took) };
    }
    readonly List<Item> _all = []; Process? _now; DateTime? _at; bool _after, _goOn = true; string _end = ""; int _done, _failed;
    public bool On { get; private set; }
    public int Waiting => _all.Count(x => x.State is "waiting" or "running");
    /// <summary>Whether a job on the island is one of ours.</summary>
    public bool Owns(string job) => _now != null && job == "run-" + _now.Id;
    /// <summary>It failed, but it gets another try, so there is no bad news yet.</summary>
    public bool TriesAgain(string job) => Owns(job) && On && _all.FirstOrDefault(x => x.State == "running") is { Stopped: false } x && x.Tried < x.Tries;
    public string When => _at is { } t ? "at " + t.ToLocalTime().ToShortTimeString() : _after ? "when what is running is done" : "now";

    // ---- changing the list ----

    public string? Add(string command, string dir, string title, int tries)
    {
        command = command.Trim(); dir = dir.Trim(); if (command.Length == 0) return "Type a command first"; if (command.Length > 7000 || command.Any(c => c < 32 && c != '\t')) return "That command is too long, or has more than one line"; if (dir.Length == 0) dir = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile); if (!Path.IsPathFullyQualified(dir) || !Directory.Exists(dir)) return "There is no folder " + dir; if (_all.Count >= 200) return "The queue is full";
        _all.Add(new() { Command = command, Dir = dir, Title = title.Trim().Length > 0 ? Hub.Clip(title.Trim(), 80)! : Name(command), Tries = Math.Clamp(tries, 1, 10) }); Save(); return null;
    }
    /// <summary>"ffmpeg -i clip.mov out.mp4" is "ffmpeg out.mp4"; anything else keeps its first words.</summary>
    static string Name(string c) { var w = Regex.Matches(c, "\"[^\"]*\"|\\S+").Select(m => m.Value.Trim('"')).ToList(); string exe = Path.GetFileNameWithoutExtension(w[0].Split('\\', '/').Last()); if (exe.Equals("ffmpeg", StringComparison.OrdinalIgnoreCase) && w.Count > 2) return "ffmpeg " + w[^1].Split('\\', '/').Last(); if (exe.Equals("blender", StringComparison.OrdinalIgnoreCase) && w.FirstOrDefault(x => x.EndsWith(".blend", StringComparison.OrdinalIgnoreCase)) is { } b) return b.Split('\\', '/').Last(); return Hub.Clip(exe + " " + string.Join(' ', w.Skip(1).Select(x => x.Length > 3 && (x[1] == ':' || x.StartsWith(@"\\")) ? x.TrimEnd('\\', '/').Split('\\', '/').Last() : x)), 50)!.Trim(); }

    public string? Do(JsonObject b)
    {
        string id = Hub.Str(b, "id") ?? ""; int i = _all.FindIndex(x => x.Id == id); var it = i < 0 ? null : _all[i];
        switch (Hub.Str(b, "op"))
        {
            case "add": return Add(Hub.Str(b, "command") ?? "", Hub.Str(b, "dir") ?? "", Hub.Str(b, "title") ?? "", (int)(Hub.Num(b, "tries") ?? 1));
            case "remove" when it is { State: not "running" }: _all.RemoveAt(i); break;
            case "move" when it != null: int to = Math.Clamp(i + (int)(Hub.Num(b, "by") ?? 0), 0, _all.Count - 1); _all.RemoveAt(i); _all.Insert(to, it); break;
            case "again" when it is { State: not "running" }: Fresh(it); it.Frame = null; break;
            case "clear": _all.RemoveAll(x => x.State != "running" && (b["all"] != null || x.State is "done")); break;
            case "set": if (b["goOn"] is JsonValue g && g.TryGetValue(out bool go)) _goOn = go; if (Hub.Str(b, "end") is "" or "sleep" or "shutdown") _end = Hub.Str(b, "end")!; break;
            case "start":
                if (Hub.Str(b, "end") is "" or "sleep" or "shutdown") _end = Hub.Str(b, "end")!; DateTime? at = null;
                if (Hub.Str(b, "at") is { Length: > 0 } t) { if (!TimeOnly.TryParse(t, System.Globalization.CultureInfo.InvariantCulture, out var h) && !TimeOnly.TryParse(t, out h)) return "Write the time like 23:00"; var d = DateTime.Today + h.ToTimeSpan(); if (d <= DateTime.Now) d = d.AddDays(1); at = d.ToUniversalTime(); }
                if (Waiting == 0) return "Nothing is waiting in the queue"; Start(at, b["after"] is JsonValue a && a.TryGetValue(out bool after) && after); break;
            case "pause": Pause("paused"); break;
            case null: break;
            default: return "That is not possible right now";
        }
        Save(); hub.Touch(); return null;
    }
    static void Fresh(Item x) { x.State = "waiting"; x.Why = ""; x.Tried = 0; x.Stopped = false; x.Not = default; }

    public void Start(DateTime? at = null, bool after = false) { if (Waiting == 0) return; (_at, _after, _done, _failed, On) = (at, after, 0, 0, true); hub.Untell("queue"); Log.Write($"queue starts {(at != null ? "later" : after ? "after the rest" : "now")}: {Waiting}"); Save(); }
    /// <summary>What runs now runs to its end. Nothing new begins.</summary>
    void Pause(string why) { if (!On) return; (On, _at, _after) = (false, null, false); Log.Write("queue " + why); Save(); }
    /// <summary>Somebody stopped one of our jobs by hand, and will not want the next one to jump in.</summary>
    public void Stopped(string job) { if (Owns(job) && _all.FirstOrDefault(x => x.State == "running") is { } x) x.Stopped = true; }

    public JsonObject Json() => new() { ["on"] = On, ["running"] = _now != null, ["at"] = _at?.ToString("o"), ["after"] = _after, ["goOn"] = _goOn, ["end"] = _end, ["items"] = new JsonArray([.. _all.Select(x => (JsonNode)x.Json())]) };

    // ---- once a second ----

    public void Tick()
    {
        if (_now != null) { if (_now.HasExited) Ended(); return; } if (!On) return; var now = DateTime.UtcNow;
        if (_at is { } t) { if (now < t) return; _at = null; }
        if (_after) { if (hub.Jobs.Values.Any(j => j.Phase == Phase.Running && !j.Elsewhere) || hub.Sessions.Values.Any(s => s.State == AgentState.Working && s.On.Length == 0)) return; _after = false; }
        if (_all.FirstOrDefault(x => x.State == "waiting") is not { } next) { Over(); return; } if (now < next.Not) return; Run(next);
    }

    void Run(Item x)
    {
        string cmd = x.Frame is { } f && Pickup.From(x.Command, f) is { } later ? later : x.Command;
        // Signs such as && and > mean something to the Command Prompt only, so a line that uses them goes through it as a whole.
        if (Shell(cmd)) cmd = $"cmd /d /s /c \"{cmd}\"";
        string line = $"\"{Connect.Helper}\" run --title \"{x.Title.Replace("\"", "'").TrimEnd('\\')}\" -- {cmd}"; Environment.SetEnvironmentVariable("FINISHBELL_JOB", null); Environment.SetEnvironmentVariable("FINISHBELL_HOME", Settings.Home); Pickup.NoHandles();
        try { _now = Quietly(line, x.Dir); x.State = "running"; x.Began = DateTime.UtcNow; x.Tried++; x.Pid = _now!.Id; x.Born = _now.StartTime.ToFileTimeUtc(); Log.Write($"queue: runs {_all.IndexOf(x) + 1} of {_all.Count}{(x.Tried > 1 ? $", try {x.Tried}" : "")}"); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { x.State = "failed"; x.Why = e.Message; _failed++; _now = null; if (!_goOn) Pause("stops after a failure"); }
        Save();
    }
    /// <summary>In the taskbar, and never in front: somebody may be typing when the next one begins. Process.Start cannot do that, it always activates.</summary>
    static Process Quietly(string line, string dir)
    {
        var s = new STARTUP { Size = Marshal.SizeOf<STARTUP>(), Flags = 1, Show = 7 }; if (!CreateProcessW(null, new StringBuilder(line), 0, 0, false, 0x410, 0, dir, ref s, out var p)) throw new System.ComponentModel.Win32Exception(); // a console of its own; 7: minimised without being activated
        try { var x = Process.GetProcessById(p.Id); _ = x.SafeHandle; return x; } catch (ArgumentException) { throw new InvalidOperationException("It ended at once"); } finally { Win.CloseHandle(p.Thread); Win.CloseHandle(p.Process); }
    }
    [StructLayout(LayoutKind.Sequential)] struct STARTUP { public int Size; nint _a, _b, _c; int _d, _e, _f, _g, _h, _i, _j; public int Flags; public short Show; short _k; nint _l, _m, _n, _o; }
    [StructLayout(LayoutKind.Sequential)] struct STARTED { public nint Process, Thread; public int Id, ThreadId; }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool CreateProcessW(string? app, StringBuilder line, nint a, nint b, bool inherit, uint flags, nint env, string dir, ref STARTUP s, out STARTED p);
    internal static bool Shell(string c) { bool q = false; foreach (char k in c) if (k == '"') q = !q; else if (!q && k is '&' or '|' or '<' or '>' && !q) return true; return false; }

    void Ended()
    {
        int code; try { code = _now!.ExitCode; } catch (InvalidOperationException) { code = 0; } var j = hub.Jobs.GetValueOrDefault("run-" + _now!.Id); var x = _all.FirstOrDefault(y => y.State == "running"); _now.Dispose(); _now = null; if (x == null) return;
        // The helper tells the island first and then ends. Its word counts, because for some programs 1 is fine.
        bool ok = j is { Phase: not Phase.Running } ? j.Phase == Phase.Done : code == 0; x.Took = (DateTime.UtcNow - x.Began).TotalSeconds; if (j?.Frame is { } f) x.Frame = f;
        if (!ok && (x.Stopped || code == Cancelled)) { x.State = "stopped"; x.Why = "You stopped it"; Pause("paused, because a job was stopped by hand"); hub.Say("queue", "The queue is paused", Phase.Running); }
        else if (ok) { x.State = "done"; x.Why = ""; _done++; }
        else if (On && x.Tried < x.Tries) { x.State = "waiting"; x.Why = j?.Detail ?? "Exit code " + code; x.Not = DateTime.UtcNow.AddSeconds(Testing ? 1 : 10); if (j != null) hub.Forget(j.Id); hub.Say("queue", x.Title + " failed, one more try", Phase.Running); }
        else { x.State = "failed"; x.Why = j?.Detail is { Length: > 0 } d ? d : "Exit code " + code; _failed++; if (!_goOn && On && _all.Any(y => y.State == "waiting")) { Pause("stops after a failure"); tell("The queue stopped after a failure", $"The queue stopped, because {x.Title} failed. {x.Why}", true); } }
        Save(); hub.Touch(); if (On && _all.All(y => y.State != "waiting")) Over();
    }

    void Over()
    {
        int all = _done + _failed; string say = _failed == 0 ? $"The queue is done: {all} finished" : $"The queue is done: {_done} finished, {_failed} failed"; Pause("is done"); if (all == 0) return;
        if (all > 1) hub.Say("queue", say, _failed > 0 ? Phase.Failed : Phase.Done); string bad = string.Join(", ", _all.Where(x => x.State == "failed").Select(x => x.Title)); tell(say, _failed > 0 ? $"{say}. Failed: {bad}" : say, _failed > 0); string end = _end; _end = ""; Save(); if (end.Length > 0) power(end == "shutdown"); // asked for this once, not for every list after it
    }

    // ---- across restarts ----

    public void Load()
    {
        try
        {
            if (!File.Exists(FileName) || JsonNode.Parse(Sealed.Open(File.ReadAllBytes(FileName))) is not JsonObject o) return; _goOn = o["goOn"] is not JsonValue g || !g.TryGetValue(out bool go) || go; _end = Hub.Str(o, "end") ?? ""; bool was = o["on"] is JsonValue v && v.TryGetValue(out bool on) && on;
            foreach (var x in (o["items"] as JsonArray ?? []).OfType<JsonObject>()) _all.Add(new() { Id = Hub.Str(x, "id") ?? "", Command = Hub.Str(x, "command") ?? "", Dir = Hub.Str(x, "dir") ?? "", Title = Hub.Str(x, "title") ?? "", State = Hub.Str(x, "state") ?? "waiting", Why = Hub.Str(x, "why") ?? "", Tries = (int)(Hub.Num(x, "tries") ?? 1), Tried = (int)(Hub.Num(x, "tried") ?? 0), Took = Hub.Num(x, "took") ?? 0, Pid = (int)(Hub.Num(x, "pid") ?? 0), Born = long.TryParse(Hub.Str(x, "born"), out long b) ? b : 0, Frame = (int?)Hub.Num(x, "frame") });
            // Only this app was closed for a moment, and the job goes on: then so does the queue.
            if (_all.FirstOrDefault(x => x.State == "running") is { } r)
            {
                try { var p = Process.GetProcessById(r.Pid); if (p.StartTime.ToFileTimeUtc() == r.Born) { _ = p.SafeHandle; _now = p; r.Began = p.StartTime.ToUniversalTime(); On = was; Log.Write("queue goes on"); return; } } catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
                r.State = "waiting"; r.Why = "Cut off"; if (r.Tried > 0) r.Tried--;
            }
            if (!was || Waiting == 0) return; int n = Waiting; var t = new Notice { Key = "queue", Title = "Your queue did not finish", Icon = "\uE777", Priority = 81 }; t.Rows.Add(new("go", n == 1 ? _all.First(x => x.State == "waiting").Title : $"{n} jobs are still waiting", "Nothing starts by itself after a restart", "Go on", () => { Start(); hub.Touch(); })); hub.Tell(t); Save();
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException or InvalidDataException) { Log.Write("queue: " + e.Message); }
    }
    void Save()
    {
        try
        {
            if (_all.Count == 0 && _goOn && _end == "") { File.Delete(FileName); return; } var o = Json(); var l = (JsonArray)o["items"]!; for (int i = 0; i < l.Count; i++) { l[i]!["pid"] = _all[i].Pid; l[i]!["born"] = _all[i].Born.ToString(); if (_all[i].Frame is { } f) l[i]!["frame"] = f; }
            File.WriteAllBytes(FileName + ".tmp", Sealed.Close(Encoding.UTF8.GetBytes(o.ToJsonString()))); File.Move(FileName + ".tmp", FileName, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write("queue: " + e.Message); }
    }
}
