using System.Diagnostics;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Finishbell.Services;

/// <summary>
/// Writes down what is running, so that after a restart it can say what was cut off and offer to start it again. The file is encrypted for this
/// Windows account, because a command can hold a password. Nothing is ever started without a click.
/// </summary>
sealed class Pickup(Hub hub, Settings set, Action<string> openWindows)
{
    static string FileName => Path.Combine(Settings.Home, "running.dat"); static bool Testing => Environment.GetEnvironmentVariable("FINISHBELL_TEST") == "1";
    readonly Dictionary<string, (JsonObject Item, DateTime At)> _fell = []; string _last = ""; DateTime _saved; bool _frozen, _kept; int _n;

    // ---- while things run ----

    /// <summary>The same as long as nobody signed out or restarted, also when Windows only pretends to shut down.</summary>
    static string Visit()
    {
        if (Testing && Environment.GetEnvironmentVariable("FINISHBELL_VISIT") is { Length: > 0 } v) return v; int boot = 0; try { boot = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management\PrefetchParameters", "BootId", 0) as int? ?? 0; } catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        long luid = 0; if (OpenProcessToken(Win.GetCurrentProcess(), 8, out nint t)) { var b = new byte[56]; if (GetTokenInformation(t, 10, b, b.Length, out _)) luid = BitConverter.ToInt64(b, 8); Win.CloseHandle(t); } return $"{boot}:{luid:x}";
    }

    static JsonObject Of(Job j) => new() { ["title"] = j.Title, ["icon"] = j.Icon, ["progress"] = j.Progress, ["detail"] = j.Detail, ["again"] = j.Again?.DeepClone(), ["frame"] = j.Frame, ["ran"] = Math.Round(j.Elapsed.TotalSeconds), ["path"] = j.OpenPath };
    static JsonObject Of(Session s) => new() { ["agent"] = s.Agent, ["id"] = s.Id, ["cwd"] = s.Cwd, ["title"] = s.Title, ["desktop"] = s.Desktop, ["host"] = s.Host };
    static bool Counts(Job j) => j.Icon is not ("scene" or "update" or "record");

    public void Watch() => hub.Finished += j => { if (j.Phase == Phase.Failed && Counts(j) && !_frozen) _fell[j.Id] = (Of(j), DateTime.UtcNow); };

    public void Tick()
    {
        if (_frozen || !set.Pickup) { if (!set.Pickup && _last.Length > 0) { _last = ""; try { File.Delete(FileName); } catch (IOException) { } } return; }
        // Windows ends programs one after the other, so what failed in the last seconds may be the restart's doing.
        var now = DateTime.UtcNow; foreach (var (k, f) in _fell.ToList()) if (now - f.At > TimeSpan.FromSeconds(15)) _fell.Remove(k);
        Save(false); if (++_n % (Testing ? 5 : 240) == 0) Keep();
    }

    void Save(bool now)
    {
        var jobs = hub.Jobs.Values.Where(j => j.Phase == Phase.Running && Counts(j)).ToList(); var agents = hub.Sessions.Values.Where(s => s.State is AgentState.Working or AgentState.Waiting).ToList();
        string who = string.Join('|', jobs.Select(j => j.Id + j.Title).Concat(agents.Select(s => s.Id)).Concat(_fell.Keys)); if (who == _last && !now && (who.Length == 0 || DateTime.UtcNow - _saved < TimeSpan.FromSeconds(20))) return; _last = who; _saved = DateTime.UtcNow;
        try
        {
            if (who.Length == 0) { File.Delete(FileName); return; }
            var o = new JsonObject { ["visit"] = Visit(), ["at"] = _saved.ToString("o"), ["jobs"] = new JsonArray([.. jobs.Select(j => (JsonNode)Of(j)), .. _fell.Values.Select(f => f.Item.DeepClone())]), ["agents"] = new JsonArray([.. agents.Select(s => (JsonNode)Of(s))]) };
            File.WriteAllBytes(FileName + ".tmp", Seal(Encoding.UTF8.GetBytes(o.ToJsonString()), true)); File.Move(FileName + ".tmp", FileName, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write("pickup: " + e.Message); }
    }
    /// <summary>Windows is about to end everything: this is the picture to keep, whatever happens in the next seconds.</summary>
    public void Freeze() { if (_frozen || !set.Pickup) return; Save(true); _frozen = true; }
    public void Thaw() => _frozen = false;

    /// <summary>The windows as they are now and then, in case a restart takes them.</summary>
    void Keep() { if (_kept) return; _kept = true; _ = Scenes.Sta(() => Scenes.Keep(Visit())).ContinueWith(t => { _kept = false; if (t.IsFaulted && t.Exception!.InnerException is not InvalidDataException) Log.Write("keep windows: " + t.Exception.InnerException!.Message); }); }

    // ---- after a restart ----

    public void Start()
    {
        if (!set.Pickup) return; JsonObject? o = null; try { if (File.Exists(FileName)) o = JsonNode.Parse(Seal(File.ReadAllBytes(FileName), false)) as JsonObject; } catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException or InvalidDataException) { Log.Write("pickup: " + e.Message); }
        var windows = Scenes.Kept() is { } kept && kept.Visit != Visit() ? kept.At : (DateTime?)null; if (windows != null) Scenes.SetAside(); if (o != null && Hub.Str(o, "visit") == Visit()) o = null; if (o == null && windows == null) return;
        var at = DateTime.TryParse(Hub.Str(o, "at"), null, System.Globalization.DateTimeStyles.RoundtripKind, out var t) ? t : windows ?? DateTime.UtcNow; var jobs = (o?["jobs"] as JsonArray)?.OfType<JsonObject>().ToList() ?? []; var agents = (o?["agents"] as JsonArray)?.OfType<JsonObject>().ToList() ?? []; if (o != null) try { File.Delete(FileName); } catch (IOException) { }
        if (DateTime.UtcNow - at > TimeSpan.FromDays(3)) return;
        _ = Task.Run(() =>
        {
            var why = Testing ? Environment.GetEnvironmentVariable("FINISHBELL_WHY") ?? "Your PC restarted" : Why(at);
            // With no work lost, only a restart nobody asked for is worth a word.
            if (jobs.Count + agents.Count > 0 || why is not ("Your PC was restarted" or "Your PC restarted")) hub.Post(() => Show(why, at.ToLocalTime(), jobs, agents, windows != null));
        });
    }

    public event Action<string, string>? Told;
    void Show(string why, DateTime at, List<JsonObject> jobs, List<JsonObject> agents, bool windows)
    {
        var n = new Notice { Key = "restart", Title = $"{why} at {at:t}", Icon = "\uE777", Priority = 82 }; int i = 0;
        // What can be started again comes first, and nothing that was lost goes unmentioned.
        jobs = [.. jobs.OrderByDescending(j => j["again"] != null).ThenByDescending(j => Hub.Num(j, "ran") ?? 0)]; int room = 6 - (windows ? 1 : 0) - Math.Min(agents.Count, 2), fit = jobs.Count <= room ? jobs.Count : room - 1;
        foreach (var j in jobs.Take(fit))
        {
            string title = Hub.Str(j, "title") ?? "A job", id = "r" + i++; double? p = Hub.Num(j, "progress"); int? frame = (int?)Hub.Num(j, "frame"); var again = j["again"] as JsonObject; string got = p is > 0 ? $"Stopped at {Fmt.Pct(p.Value)}" : $"Stopped after {Fmt.About(Hub.Num(j, "ran") ?? 0)}";
            var (label, go) = Plan(again, frame); if (label == "Continue") got += $", goes on from frame {frame}"; else if (frame is { } f && label.Length > 0) got = $"Stopped at frame {f}"; n.Rows.Add(new(id, title, got, label, go == null ? null : () => { go(); Done(n, id, title); }));
        }
        if (jobs.Count > fit) n.Rows.Add(new("more", $"And {jobs.Count - fit} more", string.Join(", ", jobs.Skip(fit).Select(j => Hub.Str(j, "title"))), "", null));
        foreach (var a in agents.Take(2))
        {
            var s = new Session { Id = Hub.Str(a, "id") ?? "", Agent = Hub.Str(a, "agent") ?? "", Cwd = Hub.Str(a, "cwd") ?? "", Title = Hub.Str(a, "title") ?? "", Host = Hub.Str(a, "host") ?? "", Desktop = a["desktop"] is JsonValue v && v.TryGetValue(out bool d) && d }; string id = "r" + i++;
            n.Rows.Add(new(id, $"{s.AgentName} in {s.Project}", s.Title.Length > 0 ? s.Title : "Was in the middle of something", "Reopen", () => { Resume.Open(s); Done(n, id, s.Project); }));
        }
        if (windows && n.Rows.Count < 6) n.Rows.Add(new("windows", "Your windows", "As they were before", "Put back", () => { openWindows(Scenes.Aside); Done(n, "windows", ""); }));
        if (n.Rows.Count == 0) return; hub.Tell(n); int all = jobs.Count + agents.Count; Log.Write($"{why}: {all} cut off"); if (all > 0) Told?.Invoke(all == 1 ? "Your PC restarted and cut off 1 thing" : $"Your PC restarted and cut off {all} things", $"{n.Title}. Cut off: {string.Join(", ", n.Rows.Where(r => r.Id is not ("windows" or "more")).Select(r => r.Title))}");
    }
    /// <summary>What has been started again leaves the list; the notice goes with its last line.</summary>
    void Done(Notice n, string id, string _) { n.Rows.RemoveAll(r => r.Id == id); if (n.Rows.Count == 0) hub.Untell(n.Key); else hub.Touch(); }

    // ---- starting again ----

    static (string Label, Action? Go) Plan(JsonObject? a, int? frame)
    {
        if (a == null) return ("", null); string cmd = Hub.Str(a, "command") ?? "", dir = Hub.Str(a, "dir") ?? "", shell = Hub.Str(a, "shell") ?? "cmd", open = Hub.Str(a, "open") ?? "";
        if (open.Length > 0) return File.Exists(open) ? ("Open", () => Then.Open(open)) : ("", null); if (cmd.Length is 0 or > 7000) return ("", null); dir = Regex.Replace(dir, "^/([a-zA-Z])(/|$)", "$1:/"); if (!Directory.Exists(dir)) return ("", null);
        if (frame is { } f && From(cmd, f) is { } later) return ("Continue", () => Run(later, dir, shell)); return ("Run again", () => Run(cmd, dir, shell));
    }
    /// <summary>A Blender animation from the command line goes on where it stopped: the same command with another first frame.</summary>
    internal static string? From(string cmd, int frame)
    {
        var m = Regex.Match(cmd, @"\s(-a|--render-anim)(?=\s|$)"); if (!Regex.IsMatch(cmd, @"^\W*([^\s""]*[\\/])?blender(\.exe)?\b|^""[^""]*[\\/]blender(\.exe)?""", RegexOptions.IgnoreCase) || !m.Success) return null;
        string head = Regex.Replace(cmd[..m.Index], @"\s(-s|--frame-start)\s+\S+", ""); return $"{head} -s {frame}{cmd[m.Index..]}";
    }

    /// <summary>In a window of its own, where it can be seen and stopped like any other command.</summary>
    public static void Run(string cmd, string dir, string shell)
    {
        Log.Write("started again: a command"); string helper = Connect.Helper; ProcessStartInfo i;
        switch (shell)
        {
            // Our own script types it for you, so it is followed and lands in the history as before, also where the profile no longer loads it.
            case "powershell" or "pwsh": i = new(shell + ".exe", $"{(Testing ? "-NoProfile " : "")}-NoExit -Command \". '{Shell("ps1").Replace("'", "''")}'\"") { UseShellExecute = false }; i.Environment["FINISHBELL_AGAIN"] = Convert.ToBase64String(Encoding.UTF8.GetBytes(cmd)); break;
            case "bash": string bash = new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.LocalApplicationData }.Select(f => Path.Combine(Environment.GetFolderPath(f), f == Environment.SpecialFolder.ProgramFiles ? "" : "Programs", "Git", "bin", "bash.exe")).FirstOrDefault(File.Exists) ?? "bash.exe"; i = new(bash, Testing ? "--noprofile --norc -i" : "--login -i") { UseShellExecute = false }; i.Environment["PROMPT_COMMAND"] = $"[ -z \"$FINISHBELL_AGAIN\" ] || {{ . \"{Shell("bash").Replace('\\', '/')}\"; __mw_again; __mw_post; }}"; i.Environment["FINISHBELL_AGAIN"] = Convert.ToBase64String(Encoding.UTF8.GetBytes(cmd)); break;
            case "agent": i = new("cmd.exe", $"/k {cmd}") { UseShellExecute = false }; break; // agents have a connection of their own
            default: i = new("cmd.exe", $"/k \"\"{helper}\" {cmd}\"") { UseShellExecute = false }; break;
        }
        // Whatever this app was started from may have left it an output of its own; a new window must not write there.
        foreach (int h in new[] { -10, -11, -12 }) SetStdHandle(h, 0);
        // With no console to inherit, Windows gives a console program one of its own: the terminal you have chosen as the default.
        i.WorkingDirectory = dir; i.Environment.Remove("FINISHBELL_JOB"); if (Testing) i.WindowStyle = ProcessWindowStyle.Minimized; // a test must not take the keyboard away
        try { Process.Start(i)?.Dispose(); } catch (System.ComponentModel.Win32Exception e) { Log.Write("start again: " + e.Message); }
    }

    static string Shell(string kind) => Path.Combine(AppContext.BaseDirectory, "shell", "finishbell." + kind);

    // ---- why it restarted ----

    static string Why(DateTime cut)
    {
        try
        {
            // 1074: someone or something asked for it. 41: it just stopped, because of a crash or a loss of power.
            foreach (var x in Newest("System", "*[System[(EventID=1074 or EventID=41)]]", 4))
            {
                if (!DateTime.TryParse(Regex.Match(x, @"SystemTime='([^']+)'").Groups[1].Value, null, System.Globalization.DateTimeStyles.AdjustToUniversal, out var t) || t < cut.AddMinutes(-2)) break; string all = WebUtility.HtmlDecode(x);
                if (Regex.IsMatch(x, @"<EventID[^>]*>41<")) return Regex.Match(all, @"BugcheckCode'>(\d+)<").Groups[1].Value is { Length: > 0 } code && code != "0" ? "Windows crashed" : "Your PC lost power or was reset";
                if (Regex.IsMatch(all, @"TrustedInstaller\.exe|MoUsoCoreWorker|UsoClient|usocore|MusNotif|wuauclt|UpdateOrchestrator|TiWorker|\bUpgrade \(Planned\)|Service pack \(Planned\)|Hot fix|Security fix", RegexOptions.IgnoreCase)) return "Windows Update restarted your PC";
                return "Your PC was restarted";
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or RegexMatchTimeoutException) { Log.Write("why: " + e.Message); }
        return "Your PC restarted";
    }
    internal static List<string> Newest(string channel, string query, int n)
    {
        var l = new List<string>(); nint q = EvtQuery(0, channel, query, 0x201); if (q == 0) return l; var e = new nint[1];
        try { while (l.Count < n && EvtNext(q, 1, e, 2000, 0, out _)) { EvtRender(0, e[0], 1, 0, null, out int size, out _); if (size is > 0 and < 200_000) { var b = new byte[size]; if (EvtRender(0, e[0], 1, size, b, out size, out _)) l.Add(Encoding.Unicode.GetString(b, 0, size).TrimEnd('\0')); } EvtClose(e[0]); } } finally { EvtClose(q); } return l;
    }

    // ---- small print ----

    [DllImport("kernel32.dll")] static extern bool SetStdHandle(int which, nint h);
    [StructLayout(LayoutKind.Sequential)] struct BLOB { public int Size; public nint Data; }
    static byte[] Seal(byte[] b, bool on)
    {
        nint p = Marshal.AllocHGlobal(b.Length); Marshal.Copy(b, 0, p, b.Length); var i = new BLOB { Size = b.Length, Data = p };
        try { if (!(on ? CryptProtectData(ref i, null, 0, 0, 0, 1, out var o) : CryptUnprotectData(ref i, 0, 0, 0, 0, 1, out o))) throw new InvalidDataException("the file belongs to another account"); var r = new byte[o.Size]; Marshal.Copy(o.Data, r, 0, r.Length); Awake.LocalFree(o.Data); return r; } finally { Marshal.FreeHGlobal(p); }
    }
    [DllImport("crypt32.dll", CharSet = CharSet.Unicode)] static extern bool CryptProtectData(ref BLOB i, string? name, nint e, nint r, nint p, uint f, out BLOB o);
    [DllImport("crypt32.dll")] static extern bool CryptUnprotectData(ref BLOB i, nint name, nint e, nint r, nint p, uint f, out BLOB o);
    [DllImport("advapi32.dll")] static extern bool OpenProcessToken(nint p, uint a, out nint t);
    [DllImport("advapi32.dll")] static extern bool GetTokenInformation(nint t, int cls, byte[] b, int n, out int got);
    [DllImport("wevtapi.dll", CharSet = CharSet.Unicode)] static extern nint EvtQuery(nint s, string path, string query, uint flags);
    [DllImport("wevtapi.dll")] static extern bool EvtNext(nint q, int n, nint[] e, int ms, uint flags, out int got);
    [DllImport("wevtapi.dll")] static extern bool EvtRender(nint ctx, nint e, int flags, int size, byte[]? buf, out int used, out int props);
    [DllImport("wevtapi.dll")] static extern bool EvtClose(nint h);
}
