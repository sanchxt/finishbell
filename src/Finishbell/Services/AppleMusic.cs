using System.Runtime.InteropServices;

namespace Finishbell.Services;

/// <summary>
/// Apple Music tells Windows that its position can't be changed, although its own slider can. So that slider is moved instead,
/// through the interface screen readers use: the mouse stays where it is, and the window is not raised and may be minimised.
/// </summary>
static class AppleMusic
{
    public static bool Is(string appId) => appId.Contains("AppleMusic", StringComparison.OrdinalIgnoreCase);
    static readonly Lock _lock = new(); static IUIAutomation? _ui; static IUIAutomationElement? _slider;

    /// <returns>False when the slider can't be found, for example after Apple changed the window.</returns>
    public static bool Seek(double fraction)
    {
        lock (_lock)
            for (int i = 0; i < 2; i++) // a remembered slider may belong to a window that is gone
                try
                {
                    if ((_slider ??= Find("LCDScrubber") ?? Find("Scrubber")) is not { } s) return false; // the second is the mini player's
                    if (s.GetCurrentPattern(10003) is IRange r) { double lo = r.Minimum(), hi = r.Maximum(); if (hi > lo) { r.SetValue(lo + (hi - lo) * Math.Clamp(fraction, 0, 1)); return true; } }
                    _slider = null;
                }
                catch (Exception e) when (e is COMException or InvalidCastException or UnauthorizedAccessException or InvalidOperationException) { _slider = null; if (i > 0) Log.Write("apple music: " + e.Message); }
        return false;
    }
    public static bool Back()
    {
        lock (_lock) try { if (Find("TransportControl_SkipBack")?.GetCurrentPattern(10000) is IInvoke b) { b.Invoke(); return true; } } catch (Exception e) when (e is COMException or InvalidCastException or InvalidOperationException) { Log.Write("apple music: " + e.Message); }
        return false;
    }

    internal static IUIAutomation Reader() => (IUIAutomation)Activator.CreateInstance(Type.GetTypeFromCLSID(new("ff48dba4-60ef-4201-aa87-54103eef594e"))!)!;
    static IUIAutomationElement? Find(string id)
    {
        _ui ??= Reader(); var by = _ui.CreatePropertyCondition(30011, id);
        foreach (var w in Windows()) if (_ui.ElementFromHandle(w)?.FindFirst(4, by) is { } e) return e; return null;
    }
    static List<nint> Windows()
    {
        var l = new List<nint>(); uint pid = Watch.PidOf("AppleMusic"); if (pid == 0) return l;
        EnumWindows((h, _) => { GetWindowThreadProcessId(h, out uint p); if (p == pid && IsWindowVisible(h)) l.Add(h); return true; }, 0); return l;
    }
    delegate bool Each(nint h, nint l);
    [DllImport("user32.dll")] static extern bool EnumWindows(Each f, nint l);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(nint h, out uint pid);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(nint h);

    // Only the calls used here are spelled out; the others hold their place in Windows' own order (UIAutomationClient.h).
    [ComImport, Guid("30cbe57d-d9d0-452a-ab13-7ac5ac4825ee"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IUIAutomation
    {
        void _3(); void _4(); void _5(); IUIAutomationElement? ElementFromHandle(nint h); void _7(); void _8(); void _9(); void _10(); void _11(); void _12(); void _13(); void _14(); void _15(); IUIAutomationTreeWalker RawViewWalker(); [return: MarshalAs(UnmanagedType.IUnknown)] object RawViewCondition(); void _18(); void _19(); IUIAutomationCacheRequest CreateCacheRequest(); void _21(); void _22();
        [return: MarshalAs(UnmanagedType.IUnknown)] object CreatePropertyCondition(int property, [MarshalAs(UnmanagedType.Struct)] object value);
    }
    [ComImport, Guid("d22108aa-8ac5-49a5-837b-37bbb3d7591e"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IUIAutomationElement
    {
        void _3(); void _4(); IUIAutomationElement? FindFirst(int scope, [MarshalAs(UnmanagedType.IUnknown)] object condition);
        void _6(); void _7(); IUIAutomationElementArray? FindAllBuildCache(int scope, [MarshalAs(UnmanagedType.IUnknown)] object condition, IUIAutomationCacheRequest cache); void _9(); [return: MarshalAs(UnmanagedType.Struct)] object? GetCurrentPropertyValue(int id); void _11(); void _12(); void _13(); void _14(); void _15(); [return: MarshalAs(UnmanagedType.IUnknown)] object? GetCurrentPattern(int id);
    }
    [ComImport, Guid("14314595-b4bc-4055-95f2-58f2e42c9855"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IUIAutomationElementArray { int Length(); IUIAutomationElement? GetElement(int i); }
    [ComImport, Guid("b32a92b5-bc25-4078-9c08-d7ee95c48e03"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IUIAutomationCacheRequest { void _3(); void _4(); void _5(); int GetScope(); void SetScope(int s); void _8(); void SetFilter([MarshalAs(UnmanagedType.IUnknown)] object condition); }
    [ComImport, Guid("4042c624-389c-4afc-a630-9df854a541fc"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IUIAutomationTreeWalker { IUIAutomationElement? GetParentElement(IUIAutomationElement e); }
    [ComImport, Guid("59213f4f-7346-49e5-b120-80555987a148"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IRange { void SetValue(double v); double Value(); [return: MarshalAs(UnmanagedType.Bool)] bool ReadOnly(); double Maximum(); double Minimum(); }
    [ComImport, Guid("fb377fbe-8ea6-46d5-9c73-6499642d3059"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IInvoke { void Invoke(); }
}
