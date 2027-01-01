using System.Runtime.InteropServices;

namespace Finishbell.Services;

/// <summary>
/// A place to park files on their way from one window to another: drop them on the island, then drag them out or paste them where they belong.
/// It only remembers where they are. Nothing is moved, and leaving the shelf never deletes a file.
/// </summary>
sealed class Shelf(Hub hub, Settings set, Func<nint> window)
{
    public const string Key = "shelf"; readonly List<string> _files = []; public IReadOnlyList<string> Files => _files;

    public void Follow() { DragAcceptFiles(window(), set.Shelf || set.Send); if (!set.Shelf && _files.Count > 0) { _files.Clear(); hub.Untell(Key); } }

    public static List<string> FilesOf(nint drop)
    {
        var l = new List<string>(); uint n = DragQueryFileW(drop, uint.MaxValue, null, 0); for (uint i = 0; i < Math.Min(n, 200); i++) { var b = new char[32768]; uint k = DragQueryFileW(drop, i, b, (uint)b.Length); if (k > 0) l.Add(new string(b, 0, (int)k)); } return l;
    }
    public static void Done(nint drop) => DragFinish(drop);
    public void Put(params IEnumerable<string> files) { foreach (var f in files) Add(f); Show(); }
    /// <summary>Sends what is on the shelf to a phone, when that is switched on.</summary>
    public Action? ToPhone;
    void Add(string f) { _files.RemoveAll(x => x.Equals(f, StringComparison.OrdinalIgnoreCase)); if (_files.Count < 200) _files.Insert(0, f); }

    public void Show()
    {
        _files.RemoveAll(f => !File.Exists(f) && !Directory.Exists(f)); if (_files.Count == 0) { hub.Untell(Key); return; }
        var n = new Notice { Key = Key, Title = _files.Count == 1 ? Path.GetFileName(_files[0].TrimEnd('\\')) : $"{_files.Count} files", Icon = "\uE8B7", Priority = 8, Dismiss = "Clear", Gone = _files.Clear, Also = set.Send && ToPhone != null ? ("Send to phone", ToPhone) : null }; int room = _files.Count > 1 ? 5 : 6;
        if (_files.Count > 1) n.Rows.Add(new("all", "All of them", "Drag this out, or click to copy", "Copy", () => Copy("all")));
        for (int i = 0; i < Math.Min(room, _files.Count); i++) { string f = _files[i]; bool last = i == room - 1 && _files.Count > room; n.Rows.Add(last ? new("rest", $"And {_files.Count - i} more", "", "", null) : new(f, Path.GetFileName(f.TrimEnd('\\')) is { Length: > 0 } name ? name : f, Directory.Exists(f) ? "Folder" : Size(f), "Copy", () => Copy(f))); }
        hub.Tell(n, false);
    }
    static string Size(string f) { try { long b = new FileInfo(f).Length; return b >= 1L << 30 ? $"{b / (double)(1L << 30):0.0} GB" : b >= 1 << 20 ? $"{b >> 20} MB" : $"{Math.Max(1, b >> 10)} KB"; } catch (IOException) { return ""; } }
    List<string> Of(string id) => id == "all" ? [.. _files] : _files.Where(f => f == id).ToList();
    void Copy(string id) { var l = Of(id); if (l.Count > 0 && Clip.Files(window(), l)) hub.Say("note:" + Key, l.Count == 1 ? "Copied. Paste it anywhere" : $"{l.Count} files copied", Phase.Done); }

    /// <summary>Hands the files to Windows' own drag and drop. Returns when they are dropped or the drag is given up.</summary>
    public void DragOut(string id)
    {
        Show(); Drag(Of(id));
    }
    public void Drag(List<string> l)
    {
        if (l.Count == 0) return; nint o = Data(l); if (o == 0) return;
        // Copy and link only: a program that would move them must not take the originals away.
        try { _ = OleInitialize(0); SHDoDragDrop(window(), o, 0, 1 | 4, out _); } finally { Marshal.Release(o); }
    }
    /// <summary>What Explorer itself would hand over for these files.</summary>
    static nint Data(List<string> files)
    {
        var ids = files.Select(f => ILCreateFromPathW(f)).Where(p => p != 0).ToArray(); if (ids.Length == 0) return 0; nint a = 0;
        try { if (SHCreateShellItemArrayFromIDLists((uint)ids.Length, ids, out a) != 0) return 0; Guid h = new("B8C0BD9F-ED24-455C-83E6-D5390C4FE8C4"), i = new("0000010E-0000-0000-C000-000000000046"); unsafe { nint o; return ((delegate* unmanaged<nint, nint, Guid*, Guid*, nint*, int>)(*(void***)a)[3])(a, 0, &h, &i, &o) == 0 ? o : 0; } }
        finally { if (a != 0) Marshal.Release(a); foreach (var p in ids) ILFree(p); }
    }
    /// <summary>For tests: whether the files would be offered the way other programs expect.</summary>
    public bool Offers(string id) { nint o = Data(Of(id)); if (o == 0) return false; var f = new FORMAT { Format = 15, Aspect = 1, Index = -1, Medium = 1 }; try { unsafe { return ((delegate* unmanaged<nint, FORMAT*, int>)(*(void***)o)[5])(o, &f) == 0; } } finally { Marshal.Release(o); } }

    [StructLayout(LayoutKind.Sequential)] struct FORMAT { public ushort Format; public nint Target; public uint Aspect; public int Index; public uint Medium; }
    [DllImport("shell32.dll")] static extern void DragAcceptFiles(nint h, bool on);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern uint DragQueryFileW(nint d, uint i, [Out] char[]? b, uint n);
    [DllImport("shell32.dll")] static extern void DragFinish(nint d);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern nint ILCreateFromPathW(string f);
    [DllImport("shell32.dll")] static extern void ILFree(nint p);
    [DllImport("shell32.dll")] static extern int SHCreateShellItemArrayFromIDLists(uint n, nint[] ids, out nint a);
    [DllImport("shell32.dll")] static extern int SHDoDragDrop(nint h, nint data, nint source, uint effects, out uint effect);
    [DllImport("ole32.dll")] static extern int OleInitialize(nint r);
}
