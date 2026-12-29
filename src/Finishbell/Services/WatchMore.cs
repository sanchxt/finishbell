using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Finishbell.Services;

/// <summary>Steam, OBS and the video editors. Like the rest of the watcher, this only reads.</summary>
sealed partial class Watch
{
    /// <summary>Reads what was added to a growing text file since last time. A new or shortened file starts from its beginning.</summary>
    sealed class Tail(string file, long from)
    {
        long _at = from; string _half = "";
        public List<string> Next()
        {
            var l = new List<string>(); if (!File.Exists(file)) { _at = 0; return l; } long size = SizeOf(file); if (size == _at) return l; if (size < _at) { _at = 0; _half = ""; }
            using var s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); s.Position = _at; var b = new byte[Math.Min(size - _at, 1 << 20)]; int n = s.ReadAtLeast(b, b.Length, false); _at += n;
            var parts = (_half + Encoding.UTF8.GetString(b, 0, n)).Split('\n'); _half = parts[^1]; l.AddRange(parts[..^1].Select(x => x.TrimEnd('\r'))); return l;
        }
    }
    static bool Testing => Environment.GetEnvironmentVariable("FINISHBELL_WATCH_ROOT") is { Length: > 0 };

    // ---- Steam: its log names the update, how big it is and, about once a minute, how fast it runs ----

    static string SteamRoot() => Testing ? Known("Steam", default) : (Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string ?? "").Replace('/', '\\');
    readonly string _steam = SteamRoot(); Tail? _steamLog; string _app = "", _game = ""; long _need, _had; double _got, _rate; DateTime _rated; bool _installing, _steamShown; const long GameWorth = 100_000_000;

    void Steam()
    {
        if (_steam.Length == 0) return; string f = Path.Combine(_steam, "logs", "content_log.txt");
        // Something may already be under way when Finishbell starts, so the recent end of the log is read too.
        if (_steamLog == null) { if (!File.Exists(f)) return; _steamLog = new Tail(f, Math.Max(0, SizeOf(f) - 200_000)); if (DateTime.UtcNow - File.GetLastWriteTimeUtc(f) > TimeSpan.FromMinutes(3)) { _steamLog.Next(); return; } }
        foreach (var l in _steamLog.Next())
        {
            if (l.Length < 23 || !DateTime.TryParseExact(l[1..20], "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal | DateTimeStyles.AdjustToUniversal, out var at)) continue; string x = l[22..];
            if (Regex.Match(x, @"^AppID (\d+) update started : download (\d+)/(\d+)") is { Success: true } m)
            {
                SteamOver(null); _app = m.Groups[1].Value; _had = long.Parse(m.Groups[2].Value); _need = long.Parse(m.Groups[3].Value); _got = _rate = 0; _rated = at; _installing = false; _game = GameName(_app);
                if (_app == "228980" || _need - _had < GameWorth) _app = ""; // shared tools, and patches too small to wait for
            }
            else if (_app.Length == 0) continue;
            else if (Regex.Match(x, @"^Current download rate: ([\d.]+) Mbps") is { Success: true } r)
            {
                double now = double.Parse(r.Groups[1].Value, CultureInfo.InvariantCulture) * 1e6 / 8; _got += now * Math.Clamp((at - _rated).TotalSeconds, 0, 90); _rate = now; _rated = at;
            }
            else if (!x.StartsWith($"AppID {_app} ", StringComparison.Ordinal)) continue;
            else if (x.Contains("Verifying Staged", StringComparison.Ordinal) || x.Contains("Committing", StringComparison.Ordinal)) _installing = true;
            else if (x.Contains(" finished update", StringComparison.Ordinal)) SteamOver(true);
            else if (x.Contains(" update canceled", StringComparison.Ordinal)) SteamOver(x.Contains("(Suspended)", StringComparison.Ordinal) ? null : false);
        }
        if (_app.Length == 0) return; double left = _need - _had, have = Math.Min(left * 0.99, _got + _rate * Math.Clamp((DateTime.UtcNow - _rated).TotalSeconds, 0, 75)); _steamShown = true;
        var o = new JsonObject { ["title"] = _game, ["icon"] = "game", ["state"] = "running", ["pid"] = PidOf("steam"), ["detail"] = _installing ? "Installing" : _rate > 0 ? $"{Bytes((long)(_had + have))} of {Bytes(_need)}  ·  {Bytes((long)_rate)}/s" : Bytes(_need) };
        if (_installing) { o["progress"] = 0.99; } else if (_rate > 0) { o["progress"] = Math.Round((_had + have) / _need, 4); o["eta"] = (left - have) / _rate; }
        Say("steam", o);
    }
    void SteamOver(bool? done)
    {
        if (_app.Length == 0) return; _app = ""; if (!_steamShown) return; _steamShown = false;
        if (done == null) Drop("steam"); else if (done == true) Say("steam", new() { ["title"] = _game, ["note"] = "Ready to play", ["state"] = "done" }); else Say("steam", new() { ["detail"] = "Steam could not finish the download", ["state"] = "failed" });
    }
    string GameName(string id)
    {
        try
        {
            var roots = new List<string> { _steam }; string v = Path.Combine(_steam, "steamapps", "libraryfolders.vdf");
            if (File.Exists(v)) roots.AddRange(Regex.Matches(File.ReadAllText(v), "\"path\"\\s+\"([^\"]+)\"").Select(m => m.Groups[1].Value.Replace(@"\\", @"\")));
            foreach (var r in roots) { string f = Path.Combine(r, "steamapps", $"appmanifest_{id}.acf"); if (File.Exists(f) && Regex.Match(File.ReadAllText(f), "\"name\"\\s+\"([^\"]+)\"") is { Success: true } m) return m.Groups[1].Value; }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return "A game on Steam";
    }

    // ---- OBS: recording and streaming, from the log it keeps for each run ----

    static readonly string ObsLogs = Known("AppData", Environment.SpecialFolder.ApplicationData, "obs-studio", "logs");
    Tail? _obs; string _obsFile = "", _clip = ""; DateTime _obsStamp; DateTime? _stopped; double _lost; bool _rec, _obsFirst = true;

    void Obs()
    {
        if (!Directory.Exists(ObsLogs)) return; var stamp = Directory.GetLastWriteTimeUtc(ObsLogs);
        if (stamp != _obsStamp)
        {
            _obsStamp = stamp; var f = new DirectoryInfo(ObsLogs).EnumerateFiles("*.txt").MaxBy(x => x.CreationTimeUtc);
            bool first = _obsFirst; _obsFirst = false;
            if (f != null && f.FullName != _obsFile)
            {
                _obsFile = f.FullName; _obs = new Tail(_obsFile, first && !Testing && PidOf("obs64") == 0 ? SizeOf(_obsFile) : 0);
                // Finishbell may start while OBS is recording. Only what is still running counts then, not what ended earlier.
                if (first) { var old = _obs.Next(); int From(string what) { int a = old.FindLastIndex(x => x.Contains($"==== {what} Start", StringComparison.Ordinal)); return a >= 0 && old.FindIndex(a, x => x.Contains($"==== {what} Stop", StringComparison.Ordinal) || x.Contains("==== Shutting down", StringComparison.Ordinal)) < 0 ? a : -1; }
                    int r = From("Recording"), s = From("Streaming"); if (r >= 0) ObsLines(old[r..].Where(x => !x.Contains("==== Streaming", StringComparison.Ordinal))); if (s >= 0) ObsLines(old[s..(s + 1)]); }
            }
        }
        ObsLines(_obs?.Next() ?? []); if (_stopped is { } t && DateTime.UtcNow - t > TimeSpan.FromSeconds(5)) ObsDone(); // the frame count follows a moment after the stop
    }
    void ObsLines(IEnumerable<string> lines)
    {
        foreach (var l in lines)
        {
            if (l.Contains("==== Recording Start", StringComparison.Ordinal)) { ObsDone(); _rec = true; _clip = ""; _lost = 0; Say("obs-rec", new() { ["title"] = "Recording", ["icon"] = "record", ["state"] = "running", ["detail"] = "OBS", ["elapsed"] = Since(l), ["pid"] = PidOf("obs64") }); }
            else if (l.Contains("==== Recording Stop", StringComparison.Ordinal)) { if (_rec) _stopped = DateTime.UtcNow; }
            else if (Regex.Match(l, @"Writing file '(.+)'") is { Success: true } w) { if (_clip.Length == 0) _clip = w.Groups[1].Value.Replace('/', '\\'); }
            else if (Regex.Match(l, @"skipped frames due to encoding lag: \d+/\d+ \(([\d.]+)%\)") is { Success: true } m) _lost = Math.Max(_lost, double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture));
            else if (l.Contains("==== Streaming Start", StringComparison.Ordinal)) Say("obs-live", new() { ["title"] = "Live", ["icon"] = "record", ["state"] = "running", ["detail"] = "Streaming with OBS", ["elapsed"] = Since(l), ["pid"] = PidOf("obs64") });
            else if (l.Contains("==== Streaming Stop", StringComparison.Ordinal)) Say("obs-live", new() { ["title"] = "Stream ended", ["state"] = "done" });
            else if (l.Contains("==== Shutting down", StringComparison.Ordinal)) { ObsDone(); Drop("obs-live"); }
        }
    }
    /// <summary>A recording that lost many frames looks fine until it is played, so it is worth a word now.</summary>
    void ObsDone()
    {
        if (!_rec) return; _rec = false; _stopped = null; var o = new JsonObject { ["title"] = "Recording saved", ["note"] = Path.GetFileName(_clip), ["open"] = _clip, ["state"] = "done" };
        if (_lost >= 2) { o["title"] = "Recording may stutter"; o["note"] = $"{Math.Round(_lost)}% of its frames were skipped"; } else if (_clip.Length > 0 && File.Exists(_clip)) o["note"] = $"{Path.GetFileName(_clip)}, {Bytes(SizeOf(_clip))}"; Say("obs-rec", o);
    }
    /// <summary>Seconds since a line like "04:11:34.667: …" was written.</summary>
    static double Since(string l) => l.Length > 12 && TimeSpan.TryParse(l[..12], CultureInfo.InvariantCulture, out var t) ? ((DateTime.Now.TimeOfDay - t).TotalSeconds + 86400) % 86400 : 0;

    // ---- exports made inside a video editor. None of them says how far it is, but the file it writes gives it away ----

    static readonly (string Process, string Name)[] Editors = [("Adobe Premiere Pro", "Premiere Pro"), ("AfterFX", "After Effects"), ("Resolve", "DaVinci Resolve")];
    static readonly string[] Films = ["*.mp4", "*.mov", "*.mxf", "*.avi", "*.mkv", "*.webm", "*.m4v", "*.mpg"];
    sealed class Film { public long Size; public double Progress; public DateTime Since = DateTime.UtcNow; public int Steps; public bool Shown; public string App = "", Stem = ""; public uint Pid; public DateTime Gone; }
    readonly Dictionary<string, Film> _films = new(StringComparer.OrdinalIgnoreCase); readonly ConcurrentQueue<string> _born = new(); readonly List<FileSystemWatcher> _eyes = []; DateTime _editorLook; List<(uint Pid, string Name)> _open = [];

    void Exports()
    {
        var now = DateTime.UtcNow;
        if (now - _editorLook > TimeSpan.FromSeconds(_open.Count > 0 || Testing ? 10 : 30)) // they take longer than that to open
        {
            _editorLook = now; _open = EditorsNow();
            // Windows is asked to report new video files only while an editor is open.
            if (_open.Count > 0 && _eyes.Count == 0) Look(); else if (_open.Count == 0 && _eyes.Count > 0) { foreach (var e in _eyes) e.Dispose(); _eyes.Clear(); }
        }
        while (_born.TryDequeue(out var f)) if (_films.Count < 200 && !Regex.IsMatch(f, @"\\(Adobe Premiere Pro Video Previews|Media Cache[^\\]*|Adobe Premiere Pro Auto-Save|CacheClip|ProxyMedia|\$Recycle\.Bin|AppData)\\", RegexOptions.IgnoreCase)) _films.TryAdd(f, new Film { Stem = StemOf(f) });
        foreach (var (f, m) in _films.ToList())
        {
            string id = "film-" + Path.GetFileName(m.Stem);
            if (!File.Exists(f))
            {
                if (!m.Shown) { _films.Remove(f); continue; } if (Path.GetFileNameWithoutExtension(f) == Path.GetFileName(m.Stem)) { _films.Remove(f); Drop(id); continue; } // cancelled
                // Adobe's apps write to a file with a long made-up name and put the real one together at the end.
                var real = Real(m.Stem, m.Since); if (m.Gone == default) m.Gone = now; if (real == null) { if (now - m.Gone > TimeSpan.FromSeconds(15)) { _films.Remove(f); Drop(id); } continue; }
                _films.Remove(f); _films[real] = new Film { Stem = m.Stem, Since = m.Since, Size = SizeOf(real), Shown = true, App = m.App, Pid = m.Pid, Steps = m.Steps }; continue;
            }
            if (!m.Shown && _films.Any(x => x.Value != m && x.Value.Shown && x.Value.Stem.Equals(m.Stem, StringComparison.OrdinalIgnoreCase))) continue; // the real one, while the made-up one is still there
            long s = SizeOf(f); if (s > m.Size) { m.Size = s; m.Steps++; }
            if (!m.Shown)
            {
                if (now - m.Since > TimeSpan.FromMinutes(3)) { _films.Remove(f); continue; } if (m.Steps < 2 || now - m.Since < TimeSpan.FromSeconds(4)) continue;
                // Many programs write video. Only a file the editor itself holds open counts.
                var by = Holders(f); var who = _open.FirstOrDefault(e => by.Contains(e.Pid)); if (who.Pid == 0 && by.Count > 0) who = (_open = EditorsNow()).FirstOrDefault(e => by.Contains(e.Pid)); if (who.Pid == 0) { if (by.Count > 0) _films.Remove(f); continue; } m.Shown = true; m.App = who.Name; m.Pid = who.Pid;
            }
            if (Holders(f).Contains(m.Pid))
            {
                // Premiere says how far it is only in the little window it shows while encoding.
                if (m.App == "Premiere Pro" && Bars.InDialog(m.Pid) is { } p && p >= m.Progress - 0.02) m.Progress = Math.Max(m.Progress, p);
                var o = new JsonObject { ["title"] = Path.GetFileName(m.Stem), ["icon"] = "video", ["state"] = "running", ["key"] = "film|" + m.Stem, ["elapsed"] = (now - m.Since).TotalSeconds, ["detail"] = $"{m.App}  ·  {Bytes(s)}", ["pid"] = m.Pid }; if (m.Progress > 0) o["progress"] = m.Progress; Say(id, o);
            }
            else
            {
                if (Path.GetFileNameWithoutExtension(f) != Path.GetFileName(m.Stem)) { if (m.Gone == default) m.Gone = now; if (now - m.Gone < TimeSpan.FromSeconds(15)) continue; } // about to become the real one
                _films.Remove(f); if (s > 0) Say(id, new() { ["title"] = Path.GetFileName(f), ["note"] = $"{m.App}  ·  {Bytes(s)}", ["open"] = f, ["state"] = "done" }); else Drop(id);
            }
        }
    }
    /// <summary>"D:\out\trailer" for trailer.mp4 and for trailer874dfd1e-….m4v alike.</summary>
    static string StemOf(string f) => Path.Combine(Path.GetDirectoryName(f) ?? "", Regex.Replace(Path.GetFileNameWithoutExtension(f), @"[\s._-]*[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$", "", RegexOptions.IgnoreCase));
    static string? Real(string stem, DateTime since) => Films.Select(x => stem + x[1..]).FirstOrDefault(p => File.Exists(p) && File.GetLastWriteTimeUtc(p) >= since);
    static List<(uint Pid, string Name)> EditorsNow() => [.. Running(EditorNames).Select(r => (r.Pid, Editors.First(e => e.Process == r.Name).Name))];
    static readonly string[] EditorNames = [.. Editors.Select(e => e.Process)];
    /// <summary>Which of these programs are running, from one cheap list of names. .NET's own way also collects every thread of every program.</summary>
    static unsafe List<(uint Pid, string Name)> Running(string[] names)
    {
        var l = new List<(uint, string)>(); nint s = CreateToolhelp32Snapshot(2, 0); if (s == -1) return l;
        try
        {
            var e = new Entry32 { Size = (uint)sizeof(Entry32) }; for (bool more = Process32FirstW(s, ref e); more; more = Process32NextW(s, ref e))
            {
                var n = MemoryMarshal.CreateReadOnlySpanFromNullTerminated(e.File); if (n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) n = n[..^4];
                foreach (var x in names) if (n.Equals(x, StringComparison.OrdinalIgnoreCase)) l.Add((e.Pid, x));
            }
        }
        finally { CloseHandle(s); }
        return l;
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] unsafe struct Entry32 { public uint Size, Usage, Pid; public nuint Heap; public uint Module, Threads, Parent; public int Priority; public uint Flags; public fixed char File[260]; }
    [DllImport("kernel32.dll")] static extern nint CreateToolhelp32Snapshot(uint flags, uint pid);
    [DllImport("kernel32.dll")] static extern bool Process32FirstW(nint s, ref Entry32 e);
    [DllImport("kernel32.dll")] static extern bool Process32NextW(nint s, ref Entry32 e);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(nint h);
    void Look()
    {
        IEnumerable<string> where = Testing ? [Known("Films", default)] : DriveInfo.GetDrives().Where(d => d is { DriveType: DriveType.Fixed or DriveType.Removable, IsReady: true }).Select(d => d.RootDirectory.FullName);
        foreach (var r in where)
            try
            {
                var e = new FileSystemWatcher(r) { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.FileName, InternalBufferSize = 65536 }; foreach (var x in Films) e.Filters.Add(x);
                e.Created += (_, a) => _born.Enqueue(a.FullPath); e.Renamed += (_, a) => _born.Enqueue(a.FullPath); e.Error += (_, _) => { }; e.EnableRaisingEvents = true; _eyes.Add(e);
            }
            catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { Log.Write("watch films: " + e.Message); }
    }

    /// <summary>The programs that have a file open, as Windows' own installer machinery finds them.</summary>
    static HashSet<uint> Holders(string file)
    {
        var r = new HashSet<uint>(); var key = new char[33]; if (RmStartSession(out uint s, 0, key) != 0) return r;
        try
        {
            if (RmRegisterResources(s, 1, [file], 0, 0, 0, 0) != 0) return r; uint n = 0, reason = 0; int e = RmGetList(s, out uint need, ref n, null, ref reason); if (e != 234 || need == 0) return r;
            const int Size = 668; n = need + 2; var b = new byte[n * Size]; if (RmGetList(s, out need, ref n, b, ref reason) != 0) return r; for (int i = 0; i < n; i++) r.Add(BitConverter.ToUInt32(b, i * Size));
        }
        finally { RmEndSession(s); }
        return r;
    }
    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)] static extern int RmStartSession(out uint s, int flags, [Out] char[] key);
    [DllImport("rstrtmgr.dll")] static extern int RmEndSession(uint s);
    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)] static extern int RmRegisterResources(uint s, uint files, string[] names, uint apps, nint a, uint services, nint v);
    [DllImport("rstrtmgr.dll")] static extern int RmGetList(uint s, out uint need, ref uint n, [In, Out] byte[]? infos, ref uint reason);
}
