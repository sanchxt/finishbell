using System.Runtime.InteropServices;

namespace Finishbell.Services;

/// <summary>
/// Notices work that will not finish by itself: a command that asks something, one that has gone quiet, one that takes far longer than ever before.
/// Quiet means that neither the program nor anything it started used the processor, a file or the network for a good while.
/// </summary>
sealed class Stuck(Hub hub, Settings set, Action<Job> jump)
{
    static bool Testing => Environment.GetEnvironmentVariable("FINISHBELL_TEST") == "1"; static int Every => Testing ? 2 : 20;
    sealed class Seen { public long Cpu, Moved; public DateTime Since = DateTime.UtcNow; public bool Asked, Quiet, Slow, Known; }
    readonly Dictionary<Job, Seen> _seen = []; int _n;
    public event Action<string, string>? Told;
    /// <summary>For tests: how long quiet has to last, in seconds.</summary>
    public double? Patience;

    public void Tick()
    {
        foreach (var gone in _seen.Keys.Where(j => j.Phase != Phase.Running || !hub.Jobs.ContainsValue(j)).ToList()) { _seen.Remove(gone); hub.Untell("ask-" + gone.Id); hub.Untell("quiet-" + gone.Id); }
        if (!set.WatchStuck) { foreach (var k in hub.Notices.Where(n => n.Key.StartsWith("ask-", StringComparison.Ordinal) || n.Key.StartsWith("quiet-", StringComparison.Ordinal)).Select(n => n.Key).ToList()) hub.Untell(k); _seen.Clear(); return; }
        var run = hub.Jobs.Values.Where(j => j.Phase == Phase.Running && j.Icon is not ("scene" or "update" or "record")).ToList(); Dictionary<uint, List<(uint Pid, string Name)>>? tree = null; bool look = ++_n % Every == 0;
        foreach (var j in run)
        {
            if (!_seen.TryGetValue(j, out var s)) _seen[j] = s = new();
            if (j.Asks.Length > 0 != s.Asked) { s.Asked = !s.Asked; if (s.Asked && j.Icon == "print") Say(j, "ask-", $"{j.Title} is paused", j.Asks, 84, "Your 3D printer is waiting"); else if (s.Asked) Say(j, "ask-", $"{j.Title} is asking something", j.Asks, 84, "A command is waiting for an answer"); else hub.Untell("ask-" + j.Id); }
            if (!s.Slow && j.Usual is { Runs: >= 2 } u && j.Progress is null && j.Elapsed.TotalSeconds > u.Seconds * 2.5 + 60) { s.Slow = true; Say(j, "quiet-", $"{j.Title} takes unusually long", $"Usually {Fmt.About(u.Seconds)}, now {Fmt.About(j.Elapsed.TotalSeconds)}", 58, "A job is taking much longer than usual"); }
            if (!look || j.Pid == 0 || s.Asked) continue;
            tree ??= Tree(); var (cpu, moved, known) = Use(j.Pid, tree); double secs = Every;
            bool busy = !known || !s.Known || cpu < s.Cpu || moved < s.Moved || cpu - s.Cpu > secs * 10_000_000 * 0.004 || moved - s.Moved > secs * 2048 || DateTime.UtcNow - j.Moved < TimeSpan.FromSeconds(secs); s.Cpu = cpu; s.Moved = moved; s.Known = known;
            if (busy) { s.Since = DateTime.UtcNow; if (s.Quiet) { s.Quiet = false; hub.Untell("quiet-" + j.Id); } continue; }
            double quiet = (DateTime.UtcNow - s.Since).TotalSeconds; if (s.Quiet || quiet < (Patience ?? set.StuckMinutes * 60)) continue;
            s.Quiet = true; Say(j, "quiet-", $"{j.Title} has gone quiet", $"Nothing has happened for {Fmt.About(quiet)}. It may be stuck", 83, "A job may be stuck");
        }
    }
    void Say(Job j, string kind, string title, string detail, int priority, string plain)
    {
        hub.Tell(new() { Key = kind + j.Id, Title = title, Icon = kind == "ask-" ? "\uE9CE" : "\uE916", Priority = priority, Rows = { new("job", detail, j.Detail, j.Window != 0 ? "Go to window" : "", j.Window != 0 ? () => jump(j) : null) } }); Told?.Invoke(plain, $"{title}. {detail}");
    }

    internal static Dictionary<uint, List<(uint, string)>> Tree()
    {
        var d = new Dictionary<uint, List<(uint, string)>>(); nint s = CreateToolhelp32Snapshot(2, 0); if (s == -1) return d; var e = new ENTRY { Size = (uint)Marshal.SizeOf<ENTRY>() };
        if (Process32FirstW(s, ref e)) do { if (!d.TryGetValue(e.Parent, out var l)) d[e.Parent] = l = []; l.Add((e.Pid, e.Name)); } while (Process32NextW(s, ref e)); Win.CloseHandle(s); return d;
    }
    /// <summary>Processor time and bytes moved, over a process and everything it started. Unknown as soon as one of them may not be looked at.</summary>
    static (long Cpu, long Bytes, bool Known) Use(uint root, Dictionary<uint, List<(uint Pid, string Name)>> tree)
    {
        long cpu = 0, bytes = 0; bool known = true; var todo = new Queue<uint>([root]); var done = new HashSet<uint>();
        while (todo.Count > 0 && done.Count < 400)
        {
            uint p = todo.Dequeue(); if (!done.Add(p)) continue; if (tree.TryGetValue(p, out var kids)) foreach (var (k, name) in kids) if (!name.Equals("finishbell.exe", StringComparison.OrdinalIgnoreCase) || p != root) todo.Enqueue(k); // our own helper looks at the screen all the time
            if (p == root && Path.GetFileName(Win.ProcessPath(p)).Equals("finishbell.exe", StringComparison.OrdinalIgnoreCase)) continue;
            nint h = Win.OpenProcess(0x1000, false, p); if (h == 0) { known &= p != root; continue; }
            try { if (GetProcessTimes(h, out _, out _, out long k, out long u)) cpu += k + u; else known = false; if (GetProcessIoCounters(h, out var io)) bytes += (long)(io.ReadBytes + io.WriteBytes + io.OtherBytes); } finally { Win.CloseHandle(h); }
        }
        return (cpu, bytes, known);
    }

    /// <summary>One process by itself: processor time, bytes moved and when it began.</summary>
    internal static (long Cpu, long Io, long Made)? Use(uint pid)
    {
        nint h = Win.OpenProcess(0x1000, false, pid); if (h == 0) return null;
        try { return GetProcessTimes(h, out long made, out _, out long k, out long u) ? (k + u, GetProcessIoCounters(h, out var io) ? (long)(io.ReadBytes + io.WriteBytes + io.OtherBytes) : 0, made) : null; } finally { Win.CloseHandle(h); }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct ENTRY { public uint Size, Usage, Pid; public nint Heap; public uint Module, Threads, Parent; public int Priority; public uint Flags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Name; }
    [StructLayout(LayoutKind.Sequential)] struct IO { public ulong Reads, Writes, Others, ReadBytes, WriteBytes, OtherBytes; }
    [DllImport("kernel32.dll")] static extern nint CreateToolhelp32Snapshot(uint f, uint p);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32FirstW(nint h, ref ENTRY e);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32NextW(nint h, ref ENTRY e);
    [DllImport("kernel32.dll")] static extern bool GetProcessTimes(nint h, out long made, out long ended, out long kernel, out long user);
    [DllImport("kernel32.dll")] static extern bool GetProcessIoCounters(nint h, out IO io);
}
