using System.Runtime.InteropServices;
using System.Reflection;
using System.Text.Json;

namespace Finishbell.Services;

sealed class SceneWindow
{
    public string App { get; set; } = ""; public string Title { get; set; } = "";
    /// <summary>Set for Store apps and installed web apps, which start by ID and not by file.</summary>
    public string? AppId { get; set; }
    public string? Folder { get; set; } public string? Args { get; set; }
    public int Monitor { get; set; } = 1;                  // counted from the left
    public string State { get; set; } = "normal";          // "normal", "maximized" or "minimized"
    public double[] Place { get; set; } = [0, 0, 0.5, 1];  // left, top, width, height as a share of the monitor, so it fits any screen
}
sealed class Scene
{
    public List<string> Open { get; set; } = [];           // extra files, folders or web addresses
    public List<SceneWindow> Windows { get; set; } = [];
    public string? Visit { get; set; }                     // only for the copy kept by itself
}
sealed class OpenedWindow { public long Handle { get; set; } public uint Process { get; set; } }
sealed class Opened { public string Name { get; set; } = ""; public List<OpenedWindow> Windows { get; set; } = []; }

/// <summary>
/// Saves which windows are open and where, and puts them back. Windows that are already open are reused, and
/// closing a scene closes only what the scene itself opened. All of it can wait on other apps, so it runs off the UI thread.
/// </summary>
static class Scenes
{
    sealed record Seen(nint H, string Exe, string? AppId, string Title, string State, RECT Rect, string? Folder);
    sealed record Screen(nint H, RECT Area, RECT Work);
    static string Dir => Path.Combine(Settings.Home, "scenes");
    static string LastFile => Path.Combine(Settings.Home, "last-scene.json");
    static string FileOf(string name) => Path.Combine(Dir, name + ".json");
    static int _busy;

    public static List<string> Names() => Directory.Exists(Dir) ? [.. Directory.GetFiles(Dir, "*.json").Select(f => Path.GetFileNameWithoutExtension(f)!).Order(StringComparer.CurrentCultureIgnoreCase)] : [];
    public static int Count(string name) { try { return Load(name).Windows.Count; } catch (Exception e) when (e is IOException or InvalidDataException) { return 0; } }
    public static bool Valid(string n) => n.Length is > 0 and <= 40 && n.Trim() == n && n.All(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_') && !Reserved(n);
    static bool Reserved(string n) => n.ToUpperInvariant() is "CON" or "PRN" or "AUX" or "NUL" || n.Length == 4 && n[3] is >= '0' and <= '9' && n[..3].ToUpperInvariant() is "COM" or "LPT";
    static string Check(string n) => Valid(n) ? n : throw new InvalidDataException("Use letters, numbers, spaces, - and _ in a scene's name.");
    static Scene Load(string name)
    {
        string t; try { t = File.ReadAllText(name == Aside ? AsideFile : FileOf(Check(name))); } catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { throw new InvalidDataException($"There is no scene called “{name}”."); }
        try { return JsonSerializer.Deserialize(t, Json.Default.Scene) ?? new(); } catch (JsonException e) { throw new InvalidDataException($"The scene “{name}” has a mistake in it: {e.Message}"); }
    }

    /// <summary>File Explorer's folders and app IDs come through COM, which wants a thread of its own kind.</summary>
    public static Task<T> Sta<T>(Func<T> f)
    {
        var t = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var th = new Thread(() => { try { t.SetResult(f()); } catch (Exception e) { t.SetException(e); } }) { IsBackground = true }; th.SetApartmentState(ApartmentState.STA); th.Start(); return t.Task;
    }

    /// <summary>Never replaces a scene: it may have been arranged with care.</summary>
    public static (string Name, int Windows) Save(string name)
    {
        if (name.Length == 0) name = Enumerable.Range(1, 999).Select(n => $"Scene {n}").First(n => !File.Exists(FileOf(n)));
        if (File.Exists(FileOf(Check(name)))) throw new InvalidDataException($"There is already a scene called “{name}”.");
        var mons = Screens(); var l = List().Select(w => Item(w, mons)).OfType<SceneWindow>().Reverse().ToList(); // back to front, so the front window is raised last
        if (l.Count == 0) throw new InvalidDataException("There are no open windows to save.");
        Directory.CreateDirectory(Dir); File.WriteAllText(FileOf(name), JsonSerializer.Serialize(new Scene { Windows = l }, Json.Default.Scene)); return (name, l.Count);
    }
    public static void Rename(string from, string to)
    {
        if (!File.Exists(FileOf(Check(from)))) throw new InvalidDataException($"There is no scene called “{from}”.");
        if (File.Exists(FileOf(Check(to))) && !from.Equals(to, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException($"There is already a scene called “{to}”.");
        File.Move(FileOf(from), FileOf(to));
    }
    /// <summary>Moved aside rather than erased, so a slip can be undone from the folder.</summary>
    public static void Delete(string name) { var bin = Path.Combine(Dir, "deleted"); Directory.CreateDirectory(bin); File.Move(FileOf(Check(name)), Path.Combine(bin, $"{name}.{DateTime.Now:yyyyMMdd-HHmmssfff}.json")); }

    // ---- the windows as they were, kept by itself ----

    /// <summary>Not a name anyone can give a scene, so it never gets in the way of one.</summary>
    public const string Aside = "?before";
    static string KeptFile => Path.Combine(Settings.Home, "windows.json"); static string AsideFile => Path.Combine(Settings.Home, "windows-before.json");
    /// <summary>Which visit the kept windows are from, or null.</summary>
    public static (string? Visit, DateTime At)? Kept() { try { return File.Exists(KeptFile) ? (JsonSerializer.Deserialize(File.ReadAllText(KeptFile), Json.Default.Scene)?.Visit, File.GetLastWriteTimeUtc(KeptFile)) : null; } catch (Exception e) when (e is IOException or JsonException) { return null; } }
    public static void SetAside() { try { File.Move(KeptFile, AsideFile, true); } catch (IOException e) { Log.Write("windows: " + e.Message); } }
    public static int Keep(string visit)
    {
        var mons = Screens(); var l = List().Select(w => Item(w, mons)).OfType<SceneWindow>().Reverse().ToList(); if (l.Count == 0) return 0; // nothing open is not worth remembering over what was
        File.WriteAllText(KeptFile, JsonSerializer.Serialize(new Scene { Windows = l, Visit = visit }, Json.Default.Scene)); return l.Count;
    }

    // ---- opening ----

    static readonly TimeSpan Patience = TimeSpan.FromSeconds(25);

    /// <param name="step">Told how many windows are ready, out of how many.</param>
    public static (int Reused, int Opened, List<string> Problems) Open(string name, Action<int, int>? step = null)
    {
        if (Interlocked.Exchange(ref _busy, 1) == 1) throw new InvalidDataException("Another scene is still opening.");
        try
        {
            var scene = Load(name); var mons = Screens(); var items = scene.Windows; var before = List(); var problems = new List<string>(); var opened = new List<nint>();
            var got = Pair(items, before).Select(j => j < 0 ? 0 : before[j].H).ToArray(); int reused = got.Count(h => h != 0);
            void Put(int i, nint h) { if (!Place(h, Target(items[i], mons), items[i].State)) problems.Add($"{Friendly(items[i].App)} could not be moved"); }
            for (int i = 0; i < got.Length; i++) if (got[i] != 0) Put(i, got[i]);
            step?.Invoke(reused, items.Count);

            var waiting = new List<int>();
            for (int i = 0; i < items.Count; i++) if (got[i] == 0) { if (Launch(items[i]) is { } bad) problems.Add($"{Friendly(items[i].App)}: {bad}"); else waiting.Add(i); }
            foreach (var o in scene.Open) if (!Start(o, null)) problems.Add($"{o} could not be opened");

            // New windows are matched as they appear. Splash screens vanish, so a match that dies goes back in the queue.
            var known = before.Select(w => w.H).ToHashSet(); var settling = new List<(int I, nint H, DateTime At)>(); var end = DateTime.UtcNow + Patience;
            while ((waiting.Count > 0 || settling.Count > 0) && DateTime.UtcNow < end)
            {
                Thread.Sleep(80);
                if (waiting.Count > 0 && Handles().Any(h => !known.Contains(h)))
                {
                    var fresh = List().Where(w => !known.Contains(w.H)).ToList(); var pairs = Pair([.. waiting.Select(i => items[i])], fresh);
                    for (int k = 0; k < pairs.Length; k++) if (pairs[k] >= 0) { int i = waiting[k]; nint h = fresh[pairs[k]].H; known.Add(h); got[i] = h; Put(i, h); settling.Add((i, h, DateTime.UtcNow)); }
                    waiting.RemoveAll(i => got[i] != 0);
                }
                // Many apps restore their own position just after opening, so check again before moving on.
                foreach (var s in settling.ToList())
                {
                    if (!Alive(s.H)) { settling.Remove(s); got[s.I] = 0; waiting.Add(s.I); }
                    else if (DateTime.UtcNow - s.At > TimeSpan.FromMilliseconds(900)) { settling.Remove(s); Put(s.I, s.H); opened.Add(s.H); step?.Invoke(reused + opened.Count, items.Count); }
                }
            }
            opened.AddRange(settling.Select(s => s.H)); problems.AddRange(waiting.Select(i => $"{Friendly(items[i].App)} did not open a window"));
            for (int i = 0; i < got.Length; i++) if (got[i] != 0 && items[i].State != "minimized" && (Win.GetWindowLongPtrW(got[i], -20) & Win.EX_TOPMOST) == 0) Raise(got[i]);

            // Opening the same scene again reuses its windows; they still count as opened by the scene.
            int fresh0 = opened.Count; opened.AddRange(LastOpened().Where(h => got.Contains(h)));
            if (name != Aside) Remember(name, [.. opened.Distinct()]); return (reused, fresh0, [.. problems.Distinct()]);
        }
        finally { _busy = 0; }
    }

    static void Remember(string name, List<nint> l) => File.WriteAllText(LastFile, JsonSerializer.Serialize(new Opened { Name = name, Windows = [.. l.Select(h => new OpenedWindow { Handle = h, Process = Pid(h) })] }, Json.Default.Opened));
    static Opened Last() { try { return JsonSerializer.Deserialize(File.ReadAllText(LastFile), Json.Default.Opened) ?? new(); } catch (Exception e) when (e is IOException or JsonException) { return new(); } }
    /// <summary>Windows reuses handles, so the process is checked too.</summary>
    static List<nint> LastOpened() => [.. Last().Windows.Where(w => Alive((nint)w.Handle) && Pid((nint)w.Handle) == w.Process).Select(w => (nint)w.Handle)];
    /// <summary>The scene whose windows are still around, or null.</summary>
    public static string? Current() => LastOpened().Count > 0 ? Last().Name : null;

    /// <summary>Asks the windows the last scene opened to close. Each app can still ask about unsaved work.</summary>
    public static int Close() { var l = LastOpened(); foreach (var h in l) Win.PostMessageW(h, Win.WM_CLOSE, 0, 0); if (l.Count == 0) File.Delete(LastFile); return l.Count; }

    // ---- matching ----

    static int Fit(SceneWindow i, Seen w)
    {
        if (i.AppId != null || w.AppId != null ? i.AppId != w.AppId : !Path.GetFileName(i.App).Equals(Path.GetFileName(w.Exe), StringComparison.OrdinalIgnoreCase)) return -1;
        if (i.Folder != null) return i.Folder.Equals(w.Folder, StringComparison.OrdinalIgnoreCase) ? 1000 : -1;
        if (i.Title == w.Title) return 1000;
        var words = i.Title.Split(' ').ToHashSet(); return w.Title.Split(' ').Count(words.Contains);
    }
    /// <summary>Pairs scene windows with open ones, best fits first. Each open window is used once.</summary>
    static int[] Pair(List<SceneWindow> items, List<Seen> open)
    {
        var o = Enumerable.Repeat(-1, items.Count).ToArray(); var used = new HashSet<int>();
        foreach (var (_, i, j) in items.SelectMany((it, i) => open.Select((w, j) => (S: Fit(it, w), I: i, J: j))).Where(x => x.S >= 0).OrderByDescending(x => x.S)) if (o[i] < 0 && used.Add(j)) o[i] = j;
        return o;
    }

    static string? Launch(SceneWindow i)
    {
        if (i.AppId != null) return Start("explorer.exe", $"shell:AppsFolder\\{i.AppId}") ? null : "could not be started";
        var exe = FindExe(i.App); if (exe == null) return "not found where it was";
        if (i.Folder != null && !Directory.Exists(i.Folder)) return $"the folder {i.Folder} is gone";
        return Start(exe, i.Folder != null ? $"\"{i.Folder}\"" : i.Args) ? null : "could not be started";
    }
    static bool Start(string file, string? args) => Win.ShellExecuteW(0, null, file, args, null, 1) > 32;
    /// <summary>Some apps put their version in the folder name (app-1.2.3), so the saved path goes stale after an update.</summary>
    static string? FindExe(string p)
    {
        if (File.Exists(p)) return p; var up = Path.GetDirectoryName(Path.GetDirectoryName(p)); if (up == null || !Directory.Exists(up)) return null;
        try { return Directory.GetDirectories(up).Select(d => Path.Combine(d, Path.GetFileName(p))).Where(File.Exists).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault(); } catch (UnauthorizedAccessException) { return null; }
    }
    static string Friendly(string exe) { var n = Path.GetFileNameWithoutExtension(exe); return n.Length > 0 ? char.ToUpper(n[0]) + n[1..] : "An app"; }

    // ---- windows and monitors ----

    static List<Screen> Screens()
    {
        var l = new List<Screen>();
        Win.EnumDisplayMonitors(0, 0, (nint m, nint _, ref RECT _, nint _) => { var i = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() }; if (Win.GetMonitorInfoW(m, ref i)) l.Add(new(m, i.rcMonitor, i.rcWork)); return true; }, 0);
        return [.. l.OrderBy(m => m.Area.L).ThenBy(m => m.Area.T)];
    }
    static SceneWindow? Item(Seen w, List<Screen> mons)
    {
        int i = mons.FindIndex(m => m.H == Win.MonitorFromWindow(w.H, 2)); if (i < 0) return null; var a = mons[i].Work;
        double X(int v) => Math.Round((double)v / a.W, 4); double Y(int v) => Math.Round((double)v / a.H, 4);
        return new() { App = w.Exe, Title = w.Title, AppId = w.AppId, Folder = w.Folder, Monitor = i + 1, State = w.State, Place = [X(w.Rect.L - a.L), Y(w.Rect.T - a.T), X(w.Rect.W), Y(w.Rect.H)] };
    }
    static RECT Target(SceneWindow i, List<Screen> mons)
    {
        var a = (i.Monitor >= 1 && i.Monitor <= mons.Count ? mons[i.Monitor - 1] : mons[0]).Work; var p = i.Place.Length == 4 ? i.Place : [0, 0, 0.5, 1]; // that monitor may be unplugged
        int l = a.L + (int)Math.Round(p[0] * a.W), t = a.T + (int)Math.Round(p[1] * a.H); return new() { L = l, T = t, R = l + (int)Math.Max(120, Math.Round(p[2] * a.W)), B = t + (int)Math.Max(80, Math.Round(p[3] * a.H)) };
    }

    static bool Alive(nint h) => Win.IsWindow(h) && Win.IsWindowVisible(h);
    static uint Pid(nint h) { Win.GetWindowThreadProcessId(h, out uint p); return p; }
    /// <summary>Store apps live inside a shared frame window. This finds the process that is really the app.</summary>
    static uint AppPid(nint h)
    {
        uint frame = Pid(h), found = frame; if (!Path.GetFileName(Win.ProcessPath(frame)).Equals("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase)) return frame;
        EnumChildWindows(h, (c, _) => { uint p = Pid(c); if (p == 0 || p == frame) return true; found = p; return false; }, 0); return found;
    }
    static bool IsApp(nint h)
    {
        if (!Win.IsWindowVisible(h) || Win.GetWindow(h, 4) != 0) return false; long ex = Win.GetWindowLongPtrW(h, -20);
        if ((ex & (Win.EX_TOOLWINDOW | Win.EX_NOACTIVATE)) != 0 || (ex & (Win.EX_LAYERED | Win.EX_TRANSPARENT)) == (Win.EX_LAYERED | Win.EX_TRANSPARENT)) return false;
        Win.DwmGetWindowAttribute(h, 14, out int cloaked, 4); return cloaked == 0 && Win.WindowText(h).Length > 0; // cloaked: on another virtual desktop, or a suspended Store app
    }
    static List<nint> Handles() { var l = new List<nint>(); Win.EnumWindows((h, _) => { if (IsApp(h)) l.Add(h); return true; }, 0); return l; }

    static List<Seen> List()
    {
        var folders = Folders(); var mons = Screens(); var l = new List<Seen>();
        foreach (var h in Handles())
        {
            uint pid = AppPid(h); string exe = Win.ProcessPath(pid), n = Path.GetFileName(exe).ToLowerInvariant(); if (exe.Length == 0 || pid == Environment.ProcessId || n is "finishbell.exe" or "textinputhost.exe" or "shellexperiencehost.exe" or "searchhost.exe") continue;
            string state = Win.IsIconic(h) ? "minimized" : IsZoomed(h) ? "maximized" : "normal"; RECT r;
            if (state == "normal") Win.GetWindowRect(h, out r); // also right for snapped windows, unlike the saved placement
            else
            {
                var p = new WINDOWPLACEMENT { length = Marshal.SizeOf<WINDOWPLACEMENT>() }; GetWindowPlacement(h, ref p); r = p.normal;
                if (mons.Find(m => m.H == Win.MonitorFromWindow(h, 2)) is { } m) { int dx = m.Work.L - m.Area.L, dy = m.Work.T - m.Area.T; r.L += dx; r.R += dx; r.T += dy; r.B += dy; } // it leaves out the taskbar
            }
            l.Add(new(h, exe, PackageId(pid) ?? WebAppId(h), Win.WindowText(h), state, r, n == "explorer.exe" ? folders.GetValueOrDefault(h) : null));
        }
        return l;
    }

    static Dictionary<nint, string> Folders()
    {
        var d = new Dictionary<nint, string>();
        try
        {
            static object? Get(object o, string n, BindingFlags f, params object[] a) => o.GetType().InvokeMember(n, f, null, o, a);
            object shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!; var all = Get(shell, "Windows", BindingFlags.InvokeMethod)!; int n = Convert.ToInt32(Get(all, "Count", BindingFlags.GetProperty));
            for (int i = 0; i < n; i++)
                try { if (Get(all, "Item", BindingFlags.InvokeMethod, i) is { } w && Get(w, "LocationURL", BindingFlags.GetProperty) is string u && Uri.TryCreate(u, UriKind.Absolute, out var x) && x.IsFile) d.TryAdd((nint)Convert.ToInt64(Get(w, "HWND", BindingFlags.GetProperty)), x.LocalPath); }
                catch (Exception e) when (e is TargetInvocationException or COMException) { }
        }
        catch (Exception e) when (e is TargetInvocationException or COMException or ArgumentNullException) { Log.Write("folders: " + e.Message); }
        return d;
    }

    static string? PackageId(uint pid)
    {
        nint p = Win.OpenProcess(0x1000, false, pid); if (p == 0) return null;
        try { var b = new char[512]; uint n = 512; return GetApplicationUserModelId(p, ref n, b) == 0 ? new string(b, 0, (int)n - 1) : null; } finally { Win.CloseHandle(p); }
    }
    /// <summary>Web apps installed from Chrome or Edge share the browser's program and differ only by this ID.</summary>
    static string? WebAppId(nint h)
    {
        var iid = typeof(IPropertyStore).GUID; if (SHGetPropertyStoreForWindow(h, ref iid, out var s) != 0 || s == null) return null;
        var key = new PropertyKey { Set = new("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), Id = 5 }; var v = new PropVariant();
        try { if (s.GetValue(ref key, ref v) != 0 || v.Type != 31) return null; var id = Marshal.PtrToStringUni(v.Value); return id?.Contains("_crx_") == true ? id : null; }
        finally { PropVariantClear(ref v); Marshal.ReleaseComObject(s); }
    }

    /// <summary>Everything here is asked for without waiting, because the other app may be frozen.</summary>
    static bool Place(nint h, RECT r, string state)
    {
        if (Win.IsIconic(h) || IsZoomed(h)) { ShowWindowAsync(h, 4); for (int i = 0; i < 20 && (Win.IsIconic(h) || IsZoomed(h)); i++) Thread.Sleep(15); }
        bool Go() => Win.SetWindowPos(h, 0, r.L, r.T, r.W, r.H, 0x4014);
        if (!Go()) return false; Thread.Sleep(60); if (!Go()) return false; // crossing to a monitor with other scaling makes an app resize itself, so set it again
        if (state == "maximized") ShowWindowAsync(h, 3); else if (state == "minimized") ShowWindowAsync(h, 7); return true;
    }
    /// <summary>Topmost for a moment, because Windows does not let a background app bring others forward directly.</summary>
    static void Raise(nint h) { Win.SetWindowPos(h, -1, 0, 0, 0, 0, 0x4013); Win.SetWindowPos(h, -2, 0, 0, 0, 0, 0x4013); }

    [StructLayout(LayoutKind.Sequential)] struct WINDOWPLACEMENT { public int length, flags, show; public POINT min, max; public RECT normal; }
    [StructLayout(LayoutKind.Sequential)] struct PropertyKey { public Guid Set; public int Id; }
    [StructLayout(LayoutKind.Sequential)] struct PropVariant { public ushort Type, a, b, c; public nint Value, More; }
    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPropertyStore { [PreserveSig] int GetCount(out uint n); [PreserveSig] int GetAt(uint i, out PropertyKey k); [PreserveSig] int GetValue(ref PropertyKey k, ref PropVariant v); [PreserveSig] int SetValue(ref PropertyKey k, ref PropVariant v); [PreserveSig] int Commit(); }
    [DllImport("shell32.dll")] static extern int SHGetPropertyStoreForWindow(nint h, ref Guid iid, out IPropertyStore? s);
    [DllImport("ole32.dll")] static extern int PropVariantClear(ref PropVariant v);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern int GetApplicationUserModelId(nint p, ref uint n, [Out] char[] b);
    [DllImport("user32.dll")] static extern bool EnumChildWindows(nint h, EnumWindowsProc cb, nint data);
    [DllImport("user32.dll")] static extern bool IsZoomed(nint h);
    [DllImport("user32.dll")] static extern bool GetWindowPlacement(nint h, ref WINDOWPLACEMENT p);
    [DllImport("user32.dll")] static extern bool ShowWindowAsync(nint h, int cmd);
}
