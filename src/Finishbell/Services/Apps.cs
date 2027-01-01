using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Finishbell.Services;

[GeneratedComInterface, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe")]
partial interface IShellItem { [PreserveSig] int BindToHandler(nint ctx, in Guid what, in Guid iid, out nint o); [PreserveSig] int GetParent(out nint p); [PreserveSig] int GetDisplayName(uint how, out nint s); [PreserveSig] int GetAttributes(uint mask, out uint a); [PreserveSig] int Compare(nint o, uint how, out int r); }
[GeneratedComInterface, Guid("70629033-e363-4a28-a567-0db78006e6d7")]
partial interface IEnumShellItems { [PreserveSig] int Next(uint n, out nint item, out uint got); [PreserveSig] int Skip(uint n); [PreserveSig] int Reset(); [PreserveSig] int Clone(out nint o); }
[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16), Guid("000214F9-0000-0000-C000-000000000046")]
partial interface IShellLinkW { [PreserveSig] int GetPath([Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 1)] char[] file, int n, nint data, uint how); }
[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16), Guid("0000010b-0000-0000-C000-000000000046")]
partial interface IPersistFile { [PreserveSig] int GetClassID(out Guid g); [PreserveSig] int IsDirty(); [PreserveSig] int Load(string f, uint how); }
[StructLayout(LayoutKind.Sequential)] struct SIZE { public int W, H; }
[GeneratedComInterface, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b")]
partial interface IShellItemImageFactory { [PreserveSig] int GetImage(SIZE s, int flags, out nint bmp); }

/// <summary>What is in the Start menu, which windows are open, and the pictures Explorer shows for things.</summary>
static class Apps
{
    public sealed record AppInfo(string Name, string Id);
    static readonly StrategyBasedComWrappers Wrap = new(); static T Get<T>(nint p) { try { return (T)Wrap.GetOrCreateObjectForComInstance(p, CreateObjectFlags.UniqueInstance); } finally { Marshal.Release(p); } }

    /// <summary>Every app in the Start menu, those from the Store too. Takes a few tenths of a second, so not on the thread that draws.</summary>
    public static List<AppInfo> Installed()
    {
        var l = new List<AppInfo>(); CoInitializeEx(0, 0);
        try
        {
            if (SHCreateItemFromParsingName("shell:AppsFolder", 0, typeof(IShellItem).GUID, out nint p) < 0) return l; var all = Get<IShellItem>(p); if (all.BindToHandler(0, new Guid("94f60519-2850-4924-aa5a-d15e84868039"), typeof(IEnumShellItems).GUID, out p) < 0) return l; var e = Get<IEnumShellItems>(p);
            while (e.Next(1, out p, out uint got) == 0 && got == 1) { var i = Get<IShellItem>(p); if (Text(i, 0) is { Length: > 0 } name && Text(i, 0x80018001) is { Length: > 0 } id) l.Add(new(name, id)); ((ComObject)(object)i).FinalRelease(); }
        }
        catch (Exception e) when (e is COMException or InvalidCastException) { Log.Write("apps: " + e.Message); }
        return l;
    }
    static string? Text(IShellItem i, uint how) { if (i.GetDisplayName(how, out nint s) < 0) return null; var t = Marshal.PtrToStringUni(s); Marshal.FreeCoTaskMem(s); return t; }

    public static List<(nint Window, string Title, string App)> Open()
    {
        var l = new List<(nint, string, string)>(); uint me = (uint)Environment.ProcessId;
        Win.EnumWindows((h, _) =>
        {
            if (!Win.IsWindowVisible(h) || GetWindow(h, 4) != 0 && (Win.GetWindowLongPtrW(h, -20) & 0x40000) == 0 || (Win.GetWindowLongPtrW(h, -20) & 0x80) != 0 || Win.DwmGetWindowAttribute(h, 14, out int cloaked, 4) == 0 && cloaked != 0) return true;
            Win.GetWindowThreadProcessId(h, out uint pid); if (pid == me) return true; var b = new char[256]; int n = GetWindowTextW(h, b, b.Length); if (n == 0 || Win.ClassName(h) is "Progman" or "Shell_TrayWnd") return true; l.Add((h, new string(b, 0, n), Path.GetFileNameWithoutExtension(Win.ProcessPath(pid)))); return true;
        }, 0); return l;
    }

    static readonly Dictionary<(string, DateTime), string> Links = [];
    /// <summary>Files and folders opened lately in any program, the newest first, the way the Start menu remembers them.</summary>
    public static List<string> Recent()
    {
        var l = new List<string>(); CoInitializeEx(0, 0); var d = new DirectoryInfo(Environment.GetFolderPath(Environment.SpecialFolder.Recent)); if (!d.Exists) return l;
        try
        {
            lock (Links) foreach (var f in d.EnumerateFiles("*.lnk").OrderByDescending(f => f.LastWriteTimeUtc).Take(80))
            {
                if (!Links.TryGetValue((f.FullName, f.LastWriteTimeUtc), out var to)) { if (Links.Count > 400) Links.Clear(); Links[(f.FullName, f.LastWriteTimeUtc)] = to = Target(f.FullName); } if (to.Length > 3 && to[1] == ':' && !l.Contains(to, StringComparer.OrdinalIgnoreCase)) l.Add(to);
            }
        }
        catch (Exception e) when (e is COMException or InvalidCastException or IOException or UnauthorizedAccessException) { Log.Write("recent: " + e.Message); }
        return l;
    }
    static string Target(string lnk)
    {
        if (CoCreateInstance(new Guid("00021401-0000-0000-C000-000000000046"), 0, 1, typeof(IShellLinkW).GUID, out nint p) < 0) return ""; var o = Get<IShellLinkW>(p); try { var b = new char[1024]; return ((IPersistFile)o).Load(lnk, 0) >= 0 && o.GetPath(b, b.Length, 0, 0) == 0 ? new string(b).Split('\0')[0] : ""; } finally { ((ComObject)(object)o).FinalRelease(); }
    }

    /// <summary>The picture Explorer would show: a small view of a photo or document, or else the icon. Four bytes a pixel, ready to draw.</summary>
    public static (byte[] Pixels, int W, int H)? Picture(string what, int size, bool iconOnly)
    {
        CoInitializeEx(0, 0); if (SHCreateItemFromParsingName(what, 0, typeof(IShellItemImageFactory).GUID, out nint p) < 0) return null; nint bmp = 0;
        try
        {
            var f = Get<IShellItemImageFactory>(p); int r = f.GetImage(new() { W = size, H = size }, iconOnly ? 4 : 0, out bmp); ((ComObject)(object)f).FinalRelease(); if (r < 0 || bmp == 0) return null;
            var h = new BITMAPINFO { Size = 40 }; nint dc = CreateCompatibleDC(0);
            try
            {
                if (GetDIBits(dc, bmp, 0, 0, null, ref h, 0) == 0 || h.W <= 0 || h.W > 1024 || Math.Abs(h.H) > 1024) return null; int hh = Math.Abs(h.H); h = new() { Size = 40, W = h.W, H = -hh, Planes = 1, Bits = 32 }; var px = new byte[h.W * hh * 4]; if (GetDIBits(dc, bmp, 0, (uint)hh, px, ref h, 0) == 0) return null;
                bool any = false; for (int i = 3; i < px.Length && !any; i += 4) any = px[i] != 0; if (!any) for (int i = 3; i < px.Length; i += 4) px[i] = 255; return (px, h.W, hh);
            }
            finally { DeleteDC(dc); }
        }
        catch (Exception e) when (e is COMException or InvalidCastException) { return null; }
        finally { if (bmp != 0) DeleteObject(bmp); }
    }

    [StructLayout(LayoutKind.Sequential)] struct BITMAPINFO { public int Size, W, H; public short Planes, Bits; public int Compression, SizeImage, X, Y, Used, Important; public int C0, C1, C2; }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHCreateItemFromParsingName(string s, nint ctx, in Guid iid, out nint o);
    [DllImport("ole32.dll")] static extern int CoCreateInstance(in Guid c, nint outer, uint ctx, in Guid iid, out nint o);
    [DllImport("ole32.dll")] static extern int CoInitializeEx(nint r, int how);
    [DllImport("user32.dll")] static extern nint GetWindow(nint h, uint what); [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowTextW(nint h, [Out] char[] s, int n);
    [DllImport("gdi32.dll")] static extern nint CreateCompatibleDC(nint dc); [DllImport("gdi32.dll")] static extern bool DeleteDC(nint dc); [DllImport("gdi32.dll")] static extern bool DeleteObject(nint o);
    [DllImport("gdi32.dll")] static extern int GetDIBits(nint dc, nint bmp, uint from, uint n, [Out] byte[]? px, ref BITMAPINFO i, uint how);
}
