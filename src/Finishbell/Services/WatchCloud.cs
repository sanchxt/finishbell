using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using Microsoft.Win32;

namespace Finishbell.Services;

/// <summary>
/// Files on their way into OneDrive, Dropbox, iCloud and every other cloud folder that Windows knows as one. Such a folder keeps a mark on each file
/// that says whether it has arrived, the same one File Explorer draws as a tick. Only names, sizes and that mark are read, never what is in a file.
/// Google Drive's own drive letter has no such mark, so it cannot be followed this way.
/// </summary>
sealed partial class Watch
{
    sealed class Cloud
    {
        public required string Name, Path, Id; public required FileSystemWatcher Ear; public readonly ConcurrentQueue<string> Heard = new(); public readonly Dictionary<string, (long Size, DateTime Since)> Waiting = new(StringComparer.OrdinalIgnoreCase);
        public long Arrived; public int Files; public string One = ""; public bool Shown; public DateTime Began, Moved;
    }
    List<Cloud>? _clouds; DateTime _cloudLook;

    static IEnumerable<(string Name, string Path)> CloudRoots()
    {
        if (Testing) return Environment.GetEnvironmentVariable("FINISHBELL_CLOUD") is { Length: > 0 } t ? [(t.Split('|')[0], t.Split('|')[1])] : []; var l = new List<(string, string)>();
        using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\SyncRootManager"); string me = System.Security.Principal.WindowsIdentity.GetCurrent().User?.Value ?? "";
        foreach (var n in k?.GetSubKeyNames() ?? []) { using var u = k!.OpenSubKey(n + @"\UserSyncRoots"); if (u?.GetValue(me) is string { Length: > 3 } p && Directory.Exists(p)) l.Add((n.Split('!')[0] switch { "iCloudDrive" => "iCloud Drive", "iCloudPhotos" => "iCloud Photos", var x => x }, p)); }
        return l.DistinctBy(r => r.Item2.TrimEnd('\\').ToLowerInvariant());
    }

    void Clouds()
    {
        var now = DateTime.UtcNow; if (!set.WatchCloud) { if (_clouds != null) { foreach (var c in _clouds) { c.Ear.Dispose(); if (c.Shown) Drop(c.Id); } _clouds = null; } return; }
        if (_clouds == null || now - _cloudLook > TimeSpan.FromMinutes(5))
        {
            _cloudLook = now; _clouds ??= []; var roots = CloudRoots().ToList();
            foreach (var gone in _clouds.Where(c => roots.All(r => r.Path != c.Path)).ToList()) { gone.Ear.Dispose(); if (gone.Shown) Drop(gone.Id); _clouds.Remove(gone); }
            foreach (var (name, path) in roots.Where(r => _clouds.All(c => c.Path != r.Path)))
                try
                {
                    var e = new FileSystemWatcher(path) { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.LastWrite, InternalBufferSize = 65536 }; var c = new Cloud { Name = name, Path = path, Id = "cloud-" + Hub.Clip(name, 40), Ear = e };
                    e.Created += (_, a) => c.Heard.Enqueue(a.FullPath); e.Changed += (_, a) => c.Heard.Enqueue(a.FullPath); e.Renamed += (_, a) => c.Heard.Enqueue(a.FullPath); e.Error += (_, _) => { }; e.EnableRaisingEvents = true; _clouds.Add(c);
                }
                catch (Exception x) when (x is IOException or ArgumentException or UnauthorizedAccessException) { Log.Write($"cloud {name}: {x.Message}"); }
        }
        foreach (var c in _clouds) Sync(c, now);
    }

    void Sync(Cloud c, DateTime now)
    {
        var fresh = new HashSet<string>(StringComparer.OrdinalIgnoreCase); while (c.Heard.TryDequeue(out var f)) fresh.Add(f);
        foreach (var f in fresh) if (c.Waiting.Count < 5000 && !c.Waiting.ContainsKey(f) && Mark(f) is { Arrived: false } m) { if (c.Waiting.Count == 0 && !c.Shown) { c.Arrived = 0; c.Files = 0; c.One = Path.GetFileName(f); c.Began = c.Moved = now; } c.Waiting[f] = (m.Size, now); c.Files++; }
        if (c.Waiting.Count == 0 && !c.Shown) return;
        foreach (var (f, w) in c.Waiting.Take(400).ToList())
        {
            if (Mark(f) is not { } m) { c.Waiting.Remove(f); c.Files--; c.Moved = now; continue; } // deleted or moved away
            if (!m.Arrived) { if (m.Size != w.Size) { c.Waiting[f] = (m.Size, w.Since); c.Moved = now; } else if (c.Waiting.Count > 400) { c.Waiting.Remove(f); c.Waiting[f] = w; } continue; }
            c.Waiting.Remove(f); c.Arrived += m.Size; c.Moved = now;
        }
        long left = c.Waiting.Values.Sum(w => w.Size), all = left + c.Arrived; string what = c.Files == 1 ? c.One : $"{c.Files} files";
        if (c.Waiting.Count == 0) { if (c.Shown) Say(c.Id, new() { ["title"] = what, ["detail"] = $"In {c.Name}  ·  {Bytes(all)}", ["state"] = "done" }); c.Shown = false; return; }
        if (now - c.Moved > (Testing ? TimeSpan.FromSeconds(12) : TimeSpan.FromMinutes(45)))
        {
            // Signed out, out of space, paused, or files that this service never takes. It is not known which, so only what is certain is said.
            if (c.Shown) Say(c.Id, new() { ["state"] = "failed", ["detail"] = $"Not in {c.Name} yet, and nothing has moved for a while" }); c.Shown = false; c.Waiting.Clear(); return;
        }
        if (!c.Shown && all > Worth && now - c.Began > TimeSpan.FromSeconds(Testing ? 2 : 6)) c.Shown = true; if (!c.Shown) return;
        // With one file there is no telling how far it is; with several, those that have arrived say it.
        Say(c.Id, new() { ["title"] = what, ["icon"] = "cloud", ["state"] = "running", ["elapsed"] = (now - c.Began).TotalSeconds, ["progress"] = c.Arrived > 0 ? (double)c.Arrived / all : null, ["detail"] = c.Arrived > 0 ? $"To {c.Name}  ·  {Bytes(c.Arrived)} of {Bytes(all)}" : $"To {c.Name}  ·  {Bytes(all)}" });
    }

    /// <summary>Whether a file has arrived, and its size. Null when it is gone or not worth following. Looking does not fetch a file that is only online.</summary>
    static (bool Arrived, long Size)? Mark(string f)
    {
        string n = Path.GetFileName(f); if (n.StartsWith("~$", StringComparison.Ordinal) || n.StartsWith('.') || n.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) || Partial(n) || n.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase) || n.Equals("Thumbs.db", StringComparison.OrdinalIgnoreCase)) return null;
        // Windows hides these marks from programs that do not ask for them.
        sbyte was = RtlSetThreadPlaceholderCompatibilityMode(2); nint h; FOUND d; try { h = FindFirstFileW(f, out d); } finally { RtlSetThreadPlaceholderCompatibilityMode(was); }
        if (h == -1) return null; FindClose(h); if ((d.Attributes & (0x10 | 0x4 | 0x2 | 0x100)) != 0) return null; uint s = CfGetPlaceholderStateFromFindData(ref d); return ((s & 1) != 0 && (s & 8) != 0 && s != uint.MaxValue, (long)d.SizeHigh << 32 | d.SizeLow);
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct FOUND { public uint Attributes; public uint C1, C2, A1, A2, W1, W2; public uint SizeHigh, SizeLow, Tag, Reserved; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Name; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)] public string Short; }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern nint FindFirstFileW(string f, out FOUND d);
    [DllImport("kernel32.dll")] static extern bool FindClose(nint h);
    [DllImport("cldapi.dll")] static extern uint CfGetPlaceholderStateFromFindData(ref FOUND d);
    [DllImport("ntdll.dll")] static extern sbyte RtlSetThreadPlaceholderCompatibilityMode(sbyte mode);
}
