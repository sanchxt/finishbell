using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Finishbell.Services;

/// <summary>
/// Follows work in apps that know nothing about Finishbell, by reading what they already show or write down:
/// a percentage in a window's title, a half-finished download, an encoder's own log. It reads and never touches.
/// Runs on a quiet background thread and looks at a folder only after Windows says it changed.
/// </summary>
sealed partial class Watch(Hub hub, Settings set, Until until, Recipes recipes)
{
    [GeneratedRegex(@"(?<![\d.,])(100|\d{1,2})(?:[.,]\d+)?\s?%")] private static partial Regex Pct();
    [GeneratedRegex(@"^(complete[d]?|done)\b\s*[-–—:]?\s*|^[\s\-–—:|·()\[\]]+|[\s\-–—:|·()\[\]]+$", RegexOptions.IgnoreCase)] private static partial Regex Edges();
    // A web page or a document can say "50%" in its title without anything being under way.
    static readonly HashSet<string> Talk = new(StringComparer.OrdinalIgnoreCase) { "chrome", "msedge", "firefox", "brave", "opera", "vivaldi", "arc", "zen", "code", "cursor", "devenv", "rider64", "notepad", "winword", "excel", "powerpnt", "slack", "discord", "teams", "ms-teams", "whatsapp", "telegram", "obsidian", "notion", "acrobat", "windowsterminal", "conhost", "openconsole", "mintty", "claude", "codex", "antigravity", "orca", "spotify", "vlc", "finishbell", "blender" };

    static string Known(string env, Environment.SpecialFolder f, params string[] more) => Path.Combine([Environment.GetEnvironmentVariable("FINISHBELL_WATCH_ROOT") is { Length: > 0 } r ? Path.Combine(r, env) : Environment.GetFolderPath(f), .. more]);
    static readonly string Media = Known("Documents", Environment.SpecialFolder.MyDocuments, "Adobe", "Adobe Media Encoder"), Brake = Known("AppData", Environment.SpecialFolder.ApplicationData, "HandBrake", "logs");
    internal static string Downloads()
    {
        if (Environment.GetEnvironmentVariable("FINISHBELL_WATCH_ROOT") is { Length: > 0 } r) return Path.Combine(r, "Downloads");
        var id = new Guid("374DE290-123F-4565-9164-39C4925E467B"); if (SHGetKnownFolderPath(ref id, 0, 0, out nint p) != 0) return ""; try { return Marshal.PtrToStringUni(p) ?? ""; } finally { Marshal.FreeCoTaskMem(p); }
    }
    [DllImport("shell32.dll")] static extern int SHGetKnownFolderPath(ref Guid id, uint f, nint t, out nint p);

    public void Start()
    {
        new Thread(Loop) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "watch" }.Start();
        new Thread(Taskbars) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "taskbar" }.Start();
    }

    void Loop()
    {
        string downloads = Downloads(); int n = 0;
        while (true)
        {
            Thread.Sleep(1000); n++;
            Try("titles", () => { if (set.WatchApps || set.WatchInstalls) Titles(); if (!set.WatchApps) Forget(); });
            Try("downloads", () => { if (set.WatchDownloads) Download(downloads); else if (_ears.Count > 0) { foreach (var e in _ears) e.Dispose(); _ears.Clear(); _gets.Clear(); } });
            Try("cloud", Clouds);
            Try("installs", () => { if (set.WatchInstalls) { Installs(); SetupsOver(); } });
            if (n % (Testing ? 2 : 4) == 0) Try("exports", () => { if (set.WatchApps) { MediaEncoder(); HandBrake(); } });
            if (n % 4 == 0) Try("models", () => { if (set.WatchDownloads) Models(); });
            if (!set.WatchApps) continue;
            if (n % 2 == 0) { _barsSoon = _filling || _queue || _bars.Count > 0 || _films.Values.Any(f => f.Shown); _barsWanted = true; Try("taskbar", Buttons); }
            if (n % 2 == 0) Try("recipes", recipes.Tick);
            if (n % 2 == 0) { Try("editors", Exports); Try("steam", Steam); Try("obs", Obs); }
        }
    }
    readonly HashSet<string> _told = [];
    void Try(string what, Action a) { long t = Environment.TickCount64; try { a(); if (Testing && Environment.TickCount64 - t > 700) Log.Write($"watch {what} took {Environment.TickCount64 - t} ms"); } catch (Exception e) { if (_told.Add(what + e.GetType())) Log.Write($"watch {what}: {e.Message}"); } }

    void Say(string id, JsonObject o) => hub.Post(() => hub.Upsert(id, o));
    void Drop(string id) => hub.Post(() => hub.Forget(id));
    internal static List<string> PathsOf(string name) => [.. Running([name]).Select(r => Win.ProcessPath(r.Pid)).Where(p => p.Length > 0).Distinct()];
    internal static uint PidOf(string name) => Running([name]).FirstOrDefault().Pid;

    // ---- a percentage in a window's title ----

    sealed class Titled { public double First, Last; public DateTime Since, Changed; public int Steps; public bool Shown; public string Name = "", App = ""; public uint Pid; }
    readonly Dictionary<nint, Titled> _titles = []; readonly Dictionary<uint, string> _apps = [];

    void Forget() { foreach (var (h, t) in _titles) if (t.Shown) Drop("title-" + h); _titles.Clear(); }

    void Titles()
    {
        var now = DateTime.UtcNow; var seen = new HashSet<nint>(); if (_apps.Count > 400) _apps.Clear(); bool byRecipe = recipes.AnyTitles; var told = new HashSet<nint>();
        Win.EnumWindows((h, _) =>
        {
            if (!Win.IsWindowVisible(h)) return true; string text = Win.WindowText(h);
            if (set.WatchInstalls && Setup().IsMatch(text)) { Win.GetWindowThreadProcessId(h, out uint by); if (!_apps.TryGetValue(by, out var who)) _apps[by] = who = Path.GetFileNameWithoutExtension(Win.ProcessPath(by)); if (!Talk.Contains(who) && !who.Equals("explorer", StringComparison.OrdinalIgnoreCase)) { SetupWindow(h, text, who, by); if (_setups.ContainsKey(h)) return true; } }
            if (set.WatchApps && byRecipe && text.Length > 0)
            {
                Win.GetWindowThreadProcessId(h, out uint of); if (!_apps.TryGetValue(of, out var its)) _apps[of] = its = Path.GetFileNameWithoutExtension(Win.ProcessPath(of)); if (its.Length > 0 && recipes.Title(h, text, its)) { told.Add(h); return true; }
            }
            if (!set.WatchApps || text.IndexOf('%') < 0 || Pct().Match(text) is not { Success: true } m) return true;
            Win.GetWindowThreadProcessId(h, out uint pid); if (!_apps.TryGetValue(pid, out var app)) _apps[pid] = app = Path.GetFileNameWithoutExtension(Win.ProcessPath(pid)); if (app.Length == 0 || Talk.Contains(app)) return true;
            double p = double.Parse(m.Value.TrimEnd('%', ' ').Replace(',', '.'), System.Globalization.CultureInfo.InvariantCulture) / 100;
            if (app.Equals("HandBrake", StringComparison.OrdinalIgnoreCase)) { _brakeProgress = p; return true; } // its log says the rest
            if (until.Any && until.Took(app, p)) return true; // somebody asked about this very window
            seen.Add(h); if (!_titles.TryGetValue(h, out var t) || p < t.Last - 0.02) { if (t is { Shown: true }) End(h, t, now); _titles[h] = t = new Titled { First = p, Last = p, Since = now, Changed = now, App = app, Pid = pid }; }
            if (p > t.Last) { t.Last = p; t.Changed = now; t.Steps++; }
            string rest = Edges().Replace(Edges().Replace(text.Remove(m.Index, m.Length).Replace("  ", " ").Trim(), ""), "").Trim(); t.Name = rest.Length > 2 ? rest : app.Equals("explorer", StringComparison.OrdinalIgnoreCase) ? "Copying files" : Label(app, pid);
            // Shown once it has clearly moved and is not over in a moment.
            if (!t.Shown && t.Steps >= 2 && now - t.Since > TimeSpan.FromSeconds(4)) t.Shown = true;
            if (t.Shown) Say("title-" + h, new() { ["title"] = t.Name, ["icon"] = app.Equals("explorer", StringComparison.OrdinalIgnoreCase) ? "copy" : "task", ["progress"] = p, ["window"] = (long)h, ["detail"] = app.Equals("explorer", StringComparison.OrdinalIgnoreCase) ? "" : Label(app, pid) });
            return true;
        }, 0);
        recipes.Over(told); foreach (var (h, t) in _titles.Where(x => !seen.Contains(x.Key)).ToList()) { if (t.Shown) End(h, t, now); _titles.Remove(h); }
    }

    sealed class Filling { public double First, Last; public DateTime Since, Changed; public int Steps; public bool Shown; public string Name = ""; }
    readonly Dictionary<string, Filling> _bars = []; volatile bool _barsWanted, _barsSoon, _filling; volatile List<Taskbar.Bar>? _seenBars; double _ameLast;
    /// <summary>Asking the taskbar can take many seconds when a program is busy starting, so nothing else waits for the answer.</summary>
    void Taskbars()
    {
        for (int quiet = 0; ; Thread.Sleep(1000))
        {
            // Every look costs this app and Explorer some 25 ms each, so it is often only while something fills or an export is known to run.
            if (!_barsWanted || !set.WatchApps || ++quiet < (_barsSoon ? 2 : 15)) continue; _barsWanted = false; quiet = 0;
            var l = Taskbar.Read(); _seenBars = l; _filling = l.Count > 0;
        }
    }
    /// <summary>Programs that fill their taskbar button. What another part of this class already follows only gets its number from here.</summary>
    void Buttons()
    {
        if (_seenBars is not { } all) return; _seenBars = null; var now = DateTime.UtcNow;
        foreach (var b in all)
        {
            if (b.App.Equals("Adobe Media Encoder", StringComparison.OrdinalIgnoreCase)) 
            {
                // Its log says what is being made. When the start of the queue was missed there, a bar that moves says enough.
                if (!_queue && b.Value > _ameLast && _ameLast > 0) { _files = _bad = 0; _lastOut = ""; _queue = true; Say("media-encoder", new() { ["title"] = "Media Encoder", ["icon"] = "video", ["state"] = "running", ["detail"] = "Exporting", ["pid"] = PidOf("Adobe Media Encoder") }); }
                _ameLast = b.Value; if (_queue) Say("media-encoder", new() { ["progress"] = b.Value }); continue;
            }
            if (_films.Values.FirstOrDefault(f => f.Shown && Editors.Any(e => e.Name == f.App && e.Process.Equals(b.App, StringComparison.OrdinalIgnoreCase))) is { } film) { film.Progress = Math.Max(film.Progress, b.Value); continue; }
            if (until.Any && until.Took(b.App, b.Value)) continue;
            if (Talk.Contains(b.App) || b.App is "explorer" or "HandBrake" or "steam" || b.App.Contains("Explorer", StringComparison.OrdinalIgnoreCase) || _titles.Values.Any(t => t.App.Equals(b.App, StringComparison.OrdinalIgnoreCase))) continue;
            if (!_bars.TryGetValue(b.App, out var f2) || b.Value < f2.Last - 0.02) { if (f2 is { Shown: true }) Drop("bar-" + b.App); _bars[b.App] = f2 = new Filling { First = b.Value, Last = b.Value, Since = now, Changed = now, Name = b.Name }; }
            if (b.Value > f2.Last) { f2.Last = b.Value; f2.Changed = now; f2.Steps++; }
            if (!f2.Shown && f2.Steps >= 2 && now - f2.Since > TimeSpan.FromSeconds(4)) f2.Shown = true;
            if (f2.Shown) Say("bar-" + b.App, new() { ["title"] = f2.Name.Length > 0 ? f2.Name : b.App, ["icon"] = "task", ["state"] = "running", ["progress"] = b.Value, ["pid"] = PidOf(b.App) });
        }
        if (!all.Any(b => b.App.Equals("Adobe Media Encoder", StringComparison.OrdinalIgnoreCase))) _ameLast = 0;
        foreach (var (app, f) in _bars.Where(x => !all.Any(b => b.App == x.Key)).ToList())
        {
            _bars.Remove(app); if (!f.Shown) continue; double rate = (f.Last - f.First) / Math.Max(1, (f.Changed - f.Since).TotalSeconds);
            if (f.Last + rate * ((now - f.Changed).TotalSeconds + 2) >= 0.97) Say("bar-" + app, new() { ["state"] = "done" }); else Drop("bar-" + app);
        }
    }

    /// <summary>A window that goes away near the end has finished; one that goes away early was cancelled.</summary>
    void End(nint h, Titled t, DateTime now)
    {
        double rate = (t.Last - t.First) / Math.Max(1, (t.Changed - t.Since).TotalSeconds), reach = t.Last + rate * ((now - t.Changed).TotalSeconds + 1.5);
        if (reach >= 0.97) Say("title-" + h, new() { ["state"] = "done" }); else Drop("title-" + h);
    }
    readonly Dictionary<string, string> _labels = [];
    string Label(string app, uint pid)
    {
        if (_labels.TryGetValue(app, out var l)) return l; l = "";
        try { l = FileVersionInfo.GetVersionInfo(Win.ProcessPath(pid)).FileDescription ?? ""; } catch (Exception e) when (e is FileNotFoundException or ArgumentException) { }
        return _labels[app] = l.Length is > 1 and < 40 ? l : app;
    }

    // ---- browser downloads ----

    sealed class Getting { public long Size; public DateTime Since, Grew; public double Speed; public bool Shown; public string Name = ""; public ulong File; }
    readonly Dictionary<string, Getting> _gets = []; readonly ConcurrentQueue<string> _begun = new(); readonly List<FileSystemWatcher> _ears = [];
    /// <summary>Browsers save wherever you tell them to, so Windows is asked to report half-finished downloads on every drive. It does the filtering by name; nothing is searched.</summary>
    void Listen(string dir)
    {
        IEnumerable<string> where = Testing ? [Path.GetDirectoryName(dir)!] : DriveInfo.GetDrives().Where(d => d is { DriveType: DriveType.Fixed or DriveType.Removable, IsReady: true }).Select(d => d.RootDirectory.FullName);
        foreach (var r in where)
            try
            {
                var e = new FileSystemWatcher(r) { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.FileName, InternalBufferSize = 65536 }; foreach (var x in Halves) e.Filters.Add("*" + x);
                void Got(string f) { if (Partial(f) && (Testing || !f.Contains(@"\AppData\", StringComparison.OrdinalIgnoreCase))) _begun.Enqueue(f); } e.Created += (_, a) => Got(a.FullPath); e.Renamed += (_, a) => Got(a.FullPath); e.Error += (_, _) => { }; e.EnableRaisingEvents = true; _ears.Add(e);
            }
            catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { Log.Write("watch downloads: " + e.Message); }
        if (_ears.Count == 0) throw new IOException("no drive could be followed");
    }
    const long Worth = 15 << 20;
    static readonly string[] Halves = [".crdownload", ".part", ".opdownload", ".partial", ".download"];
    static bool Partial(string f) => Halves.Any(x => f.EndsWith(x, StringComparison.OrdinalIgnoreCase));

    void Download(string dir)
    {
        var now = DateTime.UtcNow; if (_ears.Count == 0) { Listen(dir); if (dir.Length > 0 && Directory.Exists(dir)) foreach (var f in Directory.EnumerateFiles(dir).Where(Partial)) _begun.Enqueue(f); } // some may be under way already
        while (_begun.TryDequeue(out var f)) if (_gets.Count < 200 && File.Exists(f) && !_gets.ContainsKey(f)) _gets[f] = new Getting { Size = SizeOf(f), Since = now, Grew = now, File = FileId(f) };
        foreach (var (f, g) in _gets.ToList())
        {
            string id = "dl-" + Path.GetFileName(f);
            if (!File.Exists(f))
            {
                _gets.Remove(f); if (!g.Shown) continue;
                // Finished means the very same file now carries its real name. Anything else was a cancelled download.
                var real = g.File == 0 ? null : new DirectoryInfo(Path.GetDirectoryName(f)!).EnumerateFiles().Where(x => !Partial(x.Name) && x.Length >= g.Size && now - Max(x.LastWriteTimeUtc, x.CreationTimeUtc) < TimeSpan.FromHours(1)).OrderBy(x => x.Length - g.Size).Take(50).FirstOrDefault(x => FileId(x.FullName) == g.File);
                if (real != null) Say(id, new() { ["title"] = real.Name, ["detail"] = Bytes(real.Length), ["open"] = real.FullName, ["state"] = "done" }); else Drop(id);
                continue;
            }
            long s = SizeOf(f);
            if (s > g.Size) { double dt = Math.Max(0.5, (now - g.Grew).TotalSeconds); g.Speed = g.Speed == 0 ? (s - g.Size) / dt : g.Speed * 0.7 + (s - g.Size) / dt * 0.3; g.Size = s; g.Grew = now; }
            else if (now - g.Grew > TimeSpan.FromSeconds(20)) { if (g.Shown) { g.Shown = false; Drop(id); } continue; } // paused, or left over from long ago
            if (Browsers.Reports(s, g.Speed)) { if (g.Shown) { g.Shown = false; Drop(id); } continue; } // the extension knows more about it
            if (!g.Shown && s > Worth && now - g.Since > TimeSpan.FromSeconds(4) && g.Speed > 0) { g.Shown = true; g.Name = NameOf(f); }
            if (g.Shown) Say(id, new() { ["title"] = g.Name, ["icon"] = "download", ["detail"] = $"{Bytes(s)}  ·  {Bytes((long)g.Speed)}/s" });
        }
    }
    static DateTime Max(DateTime a, DateTime b) => a > b ? a : b;
    /// <summary>The folder's own listing lags behind for a file that is still open, so the file itself is asked.</summary>
    static long SizeOf(string f) { try { using var s = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); return s.Length; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { try { return new FileInfo(f).Length; } catch (IOException) { return 0; } } }
    /// <summary>The number Windows gives a file. It stays the same through a rename. 0 when it cannot be read.</summary>
    static ulong FileId(string f)
    {
        try { using var s = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); return GetFileInformationByHandle(s.SafeFileHandle, out var i) ? (ulong)i.IndexHigh << 32 | i.IndexLow : 0; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return 0; }
    }
    [StructLayout(LayoutKind.Sequential, Pack = 4)] struct FILEINFO { public uint Attributes; public long Created, Read, Written; public uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow; }
    [DllImport("kernel32.dll")] static extern bool GetFileInformationByHandle(Microsoft.Win32.SafeHandles.SafeFileHandle h, out FILEINFO i);
    static string NameOf(string f) { var n = Path.GetFileNameWithoutExtension(f); return n.StartsWith("Unconfirmed ", StringComparison.Ordinal) || n.Length < 3 ? "Download" : n; }
    static string Bytes(long b) => b >= 1L << 30 ? $"{b / (double)(1L << 30):0.0} GB" : $"{Math.Max(1, b >> 20)} MB";

    // ---- Adobe Media Encoder, which also takes exports sent from Premiere and After Effects ----

    readonly Dictionary<string, long> _logs = []; DateTime _mediaLook; int _files, _bad; string _lastOut = ""; bool _queue;

    void MediaEncoder()
    {
        if (!Directory.Exists(Media)) return; var now = DateTime.UtcNow;
        if (now - _mediaLook > TimeSpan.FromMinutes(1))
        {
            _mediaLook = now; foreach (var d in Directory.GetDirectories(Media)) foreach (var n in new[] { "AMEEncodingLog.txt", "AMEEncodingErrorLog.txt" }) { var f = Path.Combine(d, n); if (!_logs.ContainsKey(f)) _logs[f] = File.Exists(f) ? SizeOf(f) : 0; }
        }
        foreach (var f in _logs.Keys.ToList())
        {
            if (!File.Exists(f)) { _logs[f] = 0; continue; } long size = SizeOf(f), from = _logs[f]; if (size == from) continue; if (size < from) from = 0; _logs[f] = size; bool errors = f.EndsWith("ErrorLog.txt", StringComparison.Ordinal);
            foreach (var l in Utf16(f, from))
            {
                if (l.EndsWith(": Queue Started", StringComparison.Ordinal)) { _files = _bad = 0; _lastOut = ""; _queue = true; Say("media-encoder", new() { ["title"] = "Media Encoder", ["icon"] = "video", ["state"] = "running", ["detail"] = "Exporting", ["pid"] = PidOf("Adobe Media Encoder") }); }
                else if (l.Contains("- Output File:", StringComparison.Ordinal)) _lastOut = l[(l.IndexOf("File:", StringComparison.Ordinal) + 5)..].Trim();
                else if (l.EndsWith("File Successfully Encoded", StringComparison.Ordinal)) { _files++; if (_queue) Say("media-encoder", new() { ["title"] = "Media Encoder", ["detail"] = _files == 1 ? "1 file done" : $"{_files} files done", ["open"] = _lastOut }); }
                else if (errors ? l.Contains("Encoding Failed", StringComparison.OrdinalIgnoreCase) : l.EndsWith("Encoding Failed", StringComparison.OrdinalIgnoreCase)) _bad = errors ? Math.Max(_bad, 1) : _bad + 1;
                else if (l.EndsWith(": Queue Stopped", StringComparison.Ordinal) && _queue)
                {
                    _queue = false; string name = _files == 1 && _lastOut.Length > 0 ? Path.GetFileName(_lastOut) : _files > 1 ? $"{_files} exports" : "Media Encoder";
                    if (_bad > 0) Say("media-encoder", new() { ["state"] = "failed", ["detail"] = _bad == 1 ? "An export failed" : $"{_bad} exports failed" });
                    else if (_files == 0) Drop("media-encoder"); else Say("media-encoder", new() { ["title"] = name, ["open"] = _lastOut, ["state"] = "done" });
                }
            }
        }
    }
    static IEnumerable<string> Utf16(string f, long from)
    {
        using var s = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); s.Position = from & ~1L; var b = new byte[Math.Min(s.Length - s.Position, 1 << 20)]; int n = s.ReadAtLeast(b, b.Length, false);
        return Encoding.Unicode.GetString(b, 0, n & ~1).Split('\n').Select(l => l.Trim('\r', '\uFEFF', ' ')).Where(l => l.Length > 0);
    }

    // ---- HandBrake, which starts a new log for every encode ----

    string _brakeLog = ""; DateTime _brakeStamp; double? _brakeProgress; bool _brakeFirst = true;

    void HandBrake()
    {
        if (!Directory.Exists(Brake)) return; var stamp = Directory.GetLastWriteTimeUtc(Brake);
        if (stamp != _brakeStamp)
        {
            _brakeStamp = stamp; var f = new DirectoryInfo(Brake).EnumerateFiles("*_encode_*.txt").OrderByDescending(x => x.CreationTimeUtc).FirstOrDefault();
            if (f != null && f.FullName != _brakeLog && !_brakeFirst && DateTime.UtcNow - f.CreationTimeUtc < TimeSpan.FromMinutes(1))
            {
                if (_brakeLog.Length > 0) BrakeEnd(); _brakeLog = f.FullName; _brakeProgress = null;
                Say("handbrake", new() { ["title"] = Path.GetFileName(_brakeLog)[..Path.GetFileName(_brakeLog).IndexOf("_encode_", StringComparison.Ordinal)], ["icon"] = "video", ["state"] = "running", ["detail"] = "HandBrake", ["pid"] = PidOf("HandBrake") });
            }
            _brakeFirst = false;
        }
        if (_brakeLog.Length == 0) return; if (_brakeProgress is { } p) Say("handbrake", new() { ["progress"] = Math.Min(p, 0.99) }); BrakeEnd();
    }
    void BrakeEnd()
    {
        string tail; using (var s = new FileStream(_brakeLog, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) { s.Position = Math.Max(0, s.Length - 3000); using var r = new StreamReader(s); tail = r.ReadToEnd(); }
        var m = Regex.Match(tail, @"work result = (\d+)"); if (!m.Success && !tail.Contains("# Job ", StringComparison.Ordinal)) return;
        string code = m.Success ? m.Groups[1].Value : tail.Contains("# Job Completed", StringComparison.Ordinal) ? "0" : "4"; _brakeLog = ""; _brakeProgress = null;
        if (code == "0") Say("handbrake", new() { ["state"] = "done" }); else if (code == "1") Drop("handbrake"); else Say("handbrake", new() { ["state"] = "failed", ["detail"] = "HandBrake could not finish it", ["log"] = tail }); // 1 is "cancelled by you"
    }
}
