using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Finishbell.Services;

/// <summary>
/// Keeps the PC from falling asleep while there is work you wait for. The screen may still go dark, and a sleep you ask for yourself
/// always happens. Windows lists the request under "powercfg /requests" and drops it by itself when this app ends.
/// </summary>
sealed class Awake(Hub hub, Settings set, Func<bool> answersByPhone)
{
    static readonly TimeSpan Grace = TimeSpan.FromSeconds(Testing ? 2 : 90); // the next step of a chain often starts a moment later
    static bool Testing => Environment.GetEnvironmentVariable("FINISHBELL_TEST") == "1";
    nint _ask; DateTime _last; public bool On { get; private set; }
    /// <summary>Asked for by hand in the tray menu: until then, or until switched off when it is MaxValue.</summary>
    public DateTime? Until;
    /// <summary>For tests: pretend to run on a battery with this much left.</summary>
    public int? Pretend; public bool PretendPlugged;

    /// <summary>What would be lost by stopping now, in the order it should be named.</summary>
    public List<string> Work() => [.. hub.Jobs.Values.Where(Counts).OrderByDescending(j => j.Progress ?? 0).Select(j => j.Title), .. hub.Sessions.Values.Where(s => s.State == AgentState.Working).Select(s => $"{s.AgentName} in {s.Project}")];
    static bool Counts(Job j) => j.Phase == Phase.Running && !j.Elsewhere && j.Icon is not ("scene" or "update");
    bool Busy => hub.Jobs.Values.Any(Counts) || hub.Sessions.Values.Any(s => s.State == AgentState.Working || s.State == AgentState.Waiting && answersByPhone()) || LimitEnds();
    /// <summary>An agent goes on by itself when its usage limit ends, and the PC has to be up for that.</summary>
    public Func<bool> LimitEnds = () => false;

    public void Tick()
    {
        var now = DateTime.UtcNow; if (Until <= now) Until = null; if (Busy) _last = now; var (plugged, percent) = Power();
        bool allowed = plugged || set.AwakeBattery > 0 && percent > set.AwakeBattery, want = Until != null || set.KeepAwake && now - _last < Grace && allowed;
        if (want != On) { On = want; Request(want); Log.Write(want ? "keeping the PC awake" : "the PC may sleep again"); }
        // A closed lid is only ignored on mains power: a working laptop in a bag gets hot.
        if (want && set.AwakeLid && plugged && set.KeepAwake) Lid.Ignore(); else Lid.Restore();
    }
    public void Stop() { if (On) Request(false); On = false; Lid.Restore(); }

    void Request(bool on)
    {
        if (_ask == 0) { var why = new REASON { Flags = 1, Text = "Work you are waiting for is still running" }; _ask = PowerCreateRequest(ref why); if (_ask is 0 or -1) { Log.Write("power request: " + Marshal.GetLastPInvokeError()); _ask = 0; return; } }
        // SystemRequired is the ordinary one. ExecutionRequired also covers laptops that never fully sleep.
        foreach (int kind in new[] { 1, 3 }) if (!(on ? PowerSetRequest(_ask, kind) : PowerClearRequest(_ask, kind))) Log.Write($"power request {kind}: {Marshal.GetLastPInvokeError()}");
    }

    /// <summary>Nothing on a PC without one.</summary>
    public (bool Plugged, int Percent)? Battery()
    {
        if (Pretend is { } p) return (PretendPlugged, p); if (!GetSystemPowerStatus(out var s) || (s.Battery & 128) != 0) return null; return (s.Line != 0, s.Percent > 100 ? 100 : s.Percent);
    }
    public (bool Plugged, int Percent) Power() => Battery() ?? (true, 100);
    /// <summary>Minutes without input until Windows puts this PC to sleep, or null when it never does.</summary>
    public static int? SleepsAfter(bool plugged)
    {
        if (PowerGetActiveScheme(0, out nint s) != 0) return null;
        try { Guid sub = new("238C9FA8-0AAD-41ED-83F4-97BE242C8F20"), id = new("29F6C1DB-86DA-48C5-9FDB-F2B67B1F44DA"); uint v; uint r = plugged ? PowerReadACValueIndex(0, s, ref sub, ref id, out v) : PowerReadDCValueIndex(0, s, ref sub, ref id, out v); return r == 0 && v > 0 ? (int)Math.Max(1, v / 60) : null; }
        finally { LocalFree(s); }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct REASON { public uint Version, Flags; [MarshalAs(UnmanagedType.LPWStr)] public string Text; readonly nint a, b; }
    [StructLayout(LayoutKind.Sequential)] struct STATUS { public byte Line, Battery, Percent, Saver; public int Left, Full; }
    [DllImport("kernel32.dll", SetLastError = true)] static extern nint PowerCreateRequest(ref REASON r);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool PowerSetRequest(nint h, int type);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool PowerClearRequest(nint h, int type);
    [DllImport("kernel32.dll")] static extern bool GetSystemPowerStatus(out STATUS s);
    [DllImport("powrprof.dll")] internal static extern uint PowerGetActiveScheme(nint root, out nint scheme);
    [DllImport("powrprof.dll")] internal static extern uint PowerReadACValueIndex(nint root, nint scheme, ref Guid sub, ref Guid id, out uint v);
    [DllImport("powrprof.dll")] static extern uint PowerReadDCValueIndex(nint root, nint scheme, ref Guid sub, ref Guid id, out uint v);
    [DllImport("kernel32.dll")] internal static extern nint LocalFree(nint p);
}

/// <summary>
/// Changes what closing the lid does, on mains power only, and puts it back. The old value is written down before anything is changed,
/// so it also comes back after a crash or a power cut, the next time this app starts.
/// </summary>
static class Lid
{
    static string FileName => Path.Combine(Settings.Data, "lid.txt"); static bool _on, _bad;
    static Guid _sub = new("4F971E89-EEBD-4455-A8DE-9E59040E7347"), _id = new("5CA83367-6E45-459F-A27B-476B1D01C936");

    public static void Ignore()
    {
        if (_on || _bad) return; if (File.Exists(FileName)) Restore();
        try
        {
            var g = Scheme(); if (Read(g) is not { } old) { _bad = true; Log.Write("lid: this PC has no such setting"); return; } if (old == 0) { _on = true; return; } // it already does nothing
            File.WriteAllText(FileName, $"{g} {old}"); _on = true; if (!Write(g, 0)) { _bad = true; Restore(); }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _bad = true; Log.Write("lid: " + e.Message); }
    }
    /// <summary>Cheap to call often: it does nothing unless a value is waiting to go back.</summary>
    public static void Restore()
    {
        if (!_on && _checked) return; _on = false; _checked = true;
        try
        {
            if (!File.Exists(FileName)) return; var p = File.ReadAllText(FileName).Split(' ');
            // Someone who changed it in the meantime meant it, so their value stays.
            if (p.Length == 2 && Guid.TryParse(p[0], out var g) && uint.TryParse(p[1], out uint old) && Read(g) == 0 && !Write(g, old)) { Log.Write("lid: could not be put back"); _checked = false; return; }
            File.Delete(FileName);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write("lid: " + e.Message); }
    }
    static bool _checked;

    static Guid Scheme()
    {
        if (Environment.GetEnvironmentVariable("FINISHBELL_SCHEME") is { Length: > 0 } t) return new(t); // tests use a copy of the power plan
        if (Awake.PowerGetActiveScheme(0, out nint s) != 0) throw new IOException("no power plan"); try { return Marshal.PtrToStructure<Guid>(s); } finally { Awake.LocalFree(s); }
    }
    static unsafe uint? Read(Guid g) => Awake.PowerReadACValueIndex(0, (nint)(&g), ref _sub, ref _id, out uint v) == 0 ? v : null;
    static unsafe bool Write(Guid g, uint v)
    {
        if (PowerWriteACValueIndex(0, (nint)(&g), ref _sub, ref _id, v) != 0) return false;
        if (Awake.PowerGetActiveScheme(0, out nint s) == 0) { bool active = Marshal.PtrToStructure<Guid>(s) == g; Awake.LocalFree(s); if (active) PowerSetActiveScheme(0, (nint)(&g)); } // only then does it take effect
        Log.Write($"closing the lid: {(v == 0 ? "ignored for now" : "back to how it was")}"); return true;
    }
    [DllImport("powrprof.dll")] static extern uint PowerWriteACValueIndex(nint root, nint scheme, ref Guid sub, ref Guid id, uint v);
    [DllImport("powrprof.dll")] static extern uint PowerSetActiveScheme(nint root, nint scheme);
}

/// <summary>Looks for what could stop the work before it is done: a waiting update, an empty battery, a full drive.</summary>
sealed class Care(Hub hub, Settings set, Awake awake, Func<(int Waiting, string When)?> queue)
{
    public sealed record Trouble(string Id, string Title, string Detail, string Button, Action? Do);
    static bool Testing => Environment.GetEnvironmentVariable("FINISHBELL_TEST") == "1";
    readonly HashSet<string> _told = []; int _n; readonly Dictionary<string, Queue<(DateTime At, long Free)>> _free = [];
    /// <summary>For tests: what the outside world looks like.</summary>
    public bool? Restart; public long? Room;
    /// <summary>Told once per trouble, when it first shows up while something runs.</summary>
    public event Action<Trouble>? Found;

    static bool RestartWaiting() { using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired"); return k != null; }
    static string Hours()
    {
        using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\WindowsUpdate\UX\Settings"); if (k?.GetValue("ActiveHoursStart") is not int a || k.GetValue("ActiveHoursEnd") is not int b) return "It may restart by itself";
        static string T(int h) => DateTime.Today.AddHours(h % 24).ToShortTimeString(); return $"May restart by itself outside {T(a)}–{T(b)}";
    }

    /// <summary>The drives this work writes to, as far as it is known, and always the one Windows is on.</summary>
    IEnumerable<string> Drives() => hub.Jobs.Values.Where(j => j.Phase == Phase.Running).SelectMany(j => new[] { j.OpenPath, j.Preview, Hub.Str(j.Again, "dir") ?? "" }).Where(p => p.Length > 2 && p[1] == ':').Select(p => char.ToUpperInvariant(p[0]) + @":\").Append(Path.GetPathRoot(Environment.SystemDirectory)!).Distinct();
    long Free(string d) { if (Room is { } r) return r; try { return new DriveInfo(d).AvailableFreeSpace; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return long.MaxValue; } }
    static string Size(long b) => b >= 1L << 30 ? $"{b / (double)(1L << 30):0.0} GB" : $"{b >> 20} MB";

    public List<Trouble> Look(bool byHand)
    {
        var l = new List<Trouble>(); var (plugged, percent) = awake.Power(); double left = hub.Jobs.Values.Where(j => j.Phase == Phase.Running).Select(j => j.Remaining ?? 0).DefaultIfEmpty().Max();
        if (Restart ?? RestartWaiting()) l.Add(new("restart", "Windows wants to restart for an update", Hours(), "Open updates", () => Win.ShellExecuteW(0, null, "ms-settings:windowsupdate", null, null, 1)));
        if (!plugged && !(set.KeepAwake && set.AwakeBattery > 0 && percent > set.AwakeBattery + 10)) l.Add(new("battery", $"Running on battery, {percent}%", set.AwakeBattery > 0 && set.KeepAwake ? $"Below {set.AwakeBattery}% it may go to sleep. Plug it in" : "It may go to sleep before this is done. Plug it in", "", null));
        foreach (var d in Drives())
        {
            long f = Free(d); string n = d[..2];
            if (f < (byHand ? 5L << 30 : 2L << 30)) l.Add(new("disk" + n, $"Only {Size(f)} left on {n}", "Work that writes files may stop", "Free up space", () => Win.ShellExecuteW(0, null, "ms-settings:storagesense", null, null, 1)));
            else if (Fills(d, f) is { } h && (left == 0 || h * 3600 < left)) l.Add(new("disk" + n, $"{n} will be full in about {Fmt.About(h * 3600)}", $"{Size(f)} left, and it is going down fast", "Free up space", () => Win.ShellExecuteW(0, null, "ms-settings:storagesense", null, null, 1)));
        }
        if (byHand && !awake.On && Awake.SleepsAfter(plugged) is { } m) l.Add(new("sleep", $"Goes to sleep after {Fmt.About(m * 60)}", awake.Work().Count > 0 ? "Even while work is running" : "Nothing is running that keeps it awake", "Stay awake", () => { awake.Until = DateTime.MaxValue; awake.Tick(); hub.Untell("check"); }));
        return l;
    }

    /// <summary>Hours until the drive is full at the speed of the last ten minutes. Only said when that speed is real and steady.</summary>
    double? Fills(string d, long free)
    {
        if (!_free.TryGetValue(d, out var q)) _free[d] = q = new(); var now = DateTime.UtcNow; if (q.Count == 0 || now - q.Last().At > TimeSpan.FromSeconds(25)) q.Enqueue((now, free)); while (q.Count > 0 && now - q.Peek().At > TimeSpan.FromMinutes(11)) q.Dequeue();
        if (q.Count < 12) return null; var a = q.ToArray(); double min = (now - a[0].At).TotalMinutes; long half = a[a.Length / 2].Free; double whole = (a[0].Free - free) / min, late = (half - free) / Math.Max(1, (now - a[a.Length / 2].At).TotalMinutes);
        if (min < 5 || whole < 50 << 20 || late < whole * 0.6) return null; double h = free / Math.Min(whole, late) / 60; return h < 8 ? h : null;
    }

    public void Tick()
    {
        if (++_n % (Testing ? 2 : 30) != 0) return; bool long_ = hub.Jobs.Values.Any(j => j.Phase == Phase.Running && !j.Elsewhere && j.Icon is not ("scene" or "update") && j.Elapsed > TimeSpan.FromSeconds(Testing ? 2 : 120)) || hub.Sessions.Values.Any(s => s.State == AgentState.Working && DateTime.UtcNow - s.TurnStarted > TimeSpan.FromSeconds(Testing ? 2 : 120));
        if (!set.WarnTrouble || !long_) { if (!long_) { _told.Clear(); hub.Untell("trouble"); } return; }
        var l = Look(false); _told.RemoveWhere(id => l.All(t => t.Id != id)); var fresh = l.Where(t => _told.Add(t.Id)).ToList();
        bool shown = hub.Notices.Any(n => n.Key == "trouble"); if (l.Count == 0) { hub.Untell("trouble"); return; } if (fresh.Count == 0 && !shown) return; // dismissed: said once is enough
        hub.Tell(new Notice { Key = "trouble", Title = l.Count == 1 ? "This could stop your work" : $"{l.Count} things could stop your work", Icon = "\uE7BA", Priority = 60 }.With(l)); foreach (var t in fresh) Found?.Invoke(t);
    }

    /// <summary>The look before you leave: what runs, for how long, and whether it will get there.</summary>
    public void Show() => hub.Tell(Say(), false);
    public Notice Say()
    {
        var l = Look(true); var work = awake.Work(); var n = new Notice { Key = "check", Title = work.Count == 0 ? l.Count == 0 ? "Nothing is running" : "Nothing is running, but" : l.Count == 0 ? "All set, you can leave" : "Before you leave", Icon = l.Count == 0 ? "\uE73E" : "\uE7BA", Priority = 95, Dismiss = "Close" };
        if (work.Count > 0) { double left = hub.Jobs.Values.Where(j => j.Phase == Phase.Running).Select(j => j.Remaining ?? 0).DefaultIfEmpty().Max(); n.Rows.Add(new("work", work.Count == 1 ? $"{work[0]} is running" : $"{work[0]} and {work.Count - 1} more are running", left > 0 ? $"Ready at about {Fmt.At(left)}" : "")); }
        if (queue() is { } q) n.Rows.Add(new("queue", q.Waiting == 1 ? "1 job in the queue" : $"{q.Waiting} jobs in the queue", q.When == "now" ? "One after the other" : "Starts " + q.When));
        if (awake.On) n.Rows.Add(new("awake", awake.Until == null ? "Stays awake until it is done" : awake.Until == DateTime.MaxValue ? "Stays awake until you say otherwise" : $"Stays awake until {awake.Until.Value.ToLocalTime():t}", "The screen can still turn off"));
        return n.With(l);
    }
}

static class NoticeRows { public static Notice With(this Notice n, List<Care.Trouble> l) { foreach (var t in l) n.Rows.Add(new(t.Id, t.Title, t.Detail, t.Button, t.Do)); return n; } }
