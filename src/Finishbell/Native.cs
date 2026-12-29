using System.Runtime.InteropServices;

namespace Finishbell;

[StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
[StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; public readonly int W => R - L; public readonly int H => B - T; }
[StructLayout(LayoutKind.Sequential)] struct MSG { public nint hwnd; public uint message; public nint wParam, lParam; public uint time; public POINT pt; public uint priv; }

[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
struct WNDCLASSEX
{
    public int cbSize; public uint style; public nint lpfnWndProc; public int cbClsExtra, cbWndExtra;
    public nint hInstance, hIcon, hCursor, hbrBackground; public nint lpszMenuName, lpszClassName, hIconSm;
}

[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
struct MONITORINFOEX
{
    public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szDevice;
}

[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
struct NOTIFYICONDATA
{
    public int cbSize; public nint hWnd; public uint uID, uFlags, uCallbackMessage; public nint hIcon;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
    public uint dwState, dwStateMask;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
    public uint uVersion;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
    public uint dwInfoFlags; public Guid guidItem; public nint hBalloonIcon;
}

[StructLayout(LayoutKind.Sequential)] struct TRACKMOUSEEVENT { public int cbSize; public uint dwFlags; public nint hwnd; public uint dwHoverTime; }

[UnmanagedFunctionPointer(CallingConvention.Winapi)] delegate nint WndProc(nint hwnd, uint msg, nint w, nint l);
delegate bool MonitorEnumProc(nint mon, nint dc, ref RECT rc, nint data);
delegate bool EnumWindowsProc(nint hwnd, nint data);
delegate void WinEventProc(nint hook, uint ev, nint hwnd, int obj, int child, uint thread, uint time);

static class Win
{
    const string U = "user32.dll", K = "kernel32.dll", G = "gdi32.dll", S = "shell32.dll";

    public const uint WS_POPUP = 0x80000000, WS_VISIBLE = 0x10000000;
    public const uint EX_TOPMOST = 8, EX_TRANSPARENT = 0x20, EX_TOOLWINDOW = 0x80, EX_LAYERED = 0x80000, EX_NOREDIR = 0x200000, EX_NOACTIVATE = 0x08000000;
    public const uint WM_DESTROY = 2, WM_CLOSE = 0x10, WM_QUIT = 0x12, WM_SETCURSOR = 0x20, WM_MOUSEACTIVATE = 0x21, WM_DISPLAYCHANGE = 0x7E, WM_QUERYENDSESSION = 0x11,
        WM_MOUSEMOVE = 0x200, WM_LBUTTONDOWN = 0x201, WM_LBUTTONUP = 0x202, WM_LBUTTONDBLCLK = 0x203, WM_RBUTTONUP = 0x205, WM_MOUSEWHEEL = 0x20A, WM_MOUSELEAVE = 0x2A3,
        WM_CAPTURECHANGED = 0x215, WM_HOTKEY = 0x312, WM_SETTINGCHANGE = 0x1A, WM_DPICHANGED = 0x2E0, WM_APP = 0x8000, WM_COMMAND = 0x111, WM_POWERBROADCAST = 0x218;

    [DllImport(U, CharSet = CharSet.Unicode, SetLastError = true)] public static extern ushort RegisterClassExW(ref WNDCLASSEX c);
    [DllImport(U, CharSet = CharSet.Unicode, SetLastError = true)] public static extern nint CreateWindowExW(uint ex, string cls, string name, uint style, int x, int y, int w, int h, nint parent, nint menu, nint inst, nint p);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] public static extern uint GetShortPathNameW(string p, [Out] char[] b, uint n);
    [DllImport(U)] public static extern nint DefWindowProcW(nint h, uint m, nint w, nint l);
    [DllImport(U)] public static extern bool DestroyWindow(nint h);
    [DllImport(U)] public static extern bool ShowWindow(nint h, int cmd);
    [DllImport(U)] public static extern bool SetWindowPos(nint h, nint after, int x, int y, int w, int hh, uint flags);
    [DllImport(U)] public static extern bool SetLayeredWindowAttributes(nint h, uint key, byte alpha, uint flags);
    [DllImport(U)] public static extern int SetWindowRgn(nint h, nint rgn, bool redraw);
    [DllImport(U)] public static extern bool PeekMessageW(out MSG m, nint h, uint min, uint max, uint remove);
    [DllImport(U)] public static extern bool TranslateMessage(ref MSG m);
    [DllImport(U)] public static extern nint DispatchMessageW(ref MSG m);
    [DllImport(U)] public static extern bool PostMessageW(nint h, uint m, nint w, nint l);
    [DllImport(U)] public static extern uint MsgWaitForMultipleObjectsEx(uint n, nint[]? handles, uint ms, uint wake, uint flags);
    [DllImport(U)] public static extern nint LoadCursorW(nint inst, nint name);
    [DllImport(U, CharSet = CharSet.Unicode)] public static extern nint LoadCursorFromFileW(string f);
    [DllImport(U)] public static extern nint SetCursor(nint c);
    [DllImport(U)] public static extern bool GetCursorPos(out POINT p);
    [DllImport(U)] public static extern bool ScreenToClient(nint h, ref POINT p);
    [DllImport(U)] public static extern nint SetCapture(nint h);
    [DllImport(U)] public static extern bool ReleaseCapture();
    [DllImport(U)] public static extern bool TrackMouseEvent(ref TRACKMOUSEEVENT t);
    [DllImport(U)] public static extern short GetAsyncKeyState(int vk);
    [DllImport(U)] public static extern bool EnumDisplayMonitors(nint dc, nint clip, MonitorEnumProc cb, nint data);
    [DllImport(U, CharSet = CharSet.Unicode)] public static extern bool GetMonitorInfoW(nint mon, ref MONITORINFOEX mi);
    [DllImport(U)] public static extern nint MonitorFromWindow(nint h, uint flags);
    [DllImport(U)] public static extern nint MonitorFromPoint(POINT p, uint flags);
    [DllImport("shcore.dll")] public static extern int GetDpiForMonitor(nint mon, int type, out uint x, out uint y);
    [DllImport(U)] public static extern nint GetForegroundWindow();
    [DllImport(U)] public static extern bool SetForegroundWindow(nint h);
    [DllImport(U)] public static extern bool IsIconic(nint h);
    [DllImport(U)] public static extern bool IsWindow(nint h);
    [DllImport(U)] public static extern bool IsWindowVisible(nint h);
    [DllImport(U)] public static extern bool GetWindowRect(nint h, out RECT r);
    [DllImport(U)] public static extern nint GetAncestor(nint h, uint flags);
    [DllImport(U)] public static extern nint GetWindow(nint h, uint cmd);
    [DllImport(U, CharSet = CharSet.Unicode)] static extern int GetClassNameW(nint h, [Out] char[] s, int n);
    [DllImport(U, CharSet = CharSet.Unicode)] static extern int GetWindowTextW(nint h, [Out] char[] s, int n);
    [DllImport(U)] public static extern uint GetWindowThreadProcessId(nint h, out uint pid);
    [DllImport(U)] public static extern bool EnumWindows(EnumWindowsProc cb, nint data);
    [DllImport(U)] public static extern bool EnumChildWindows(nint h, EnumWindowsProc cb, nint data);
    [DllImport(U)] public static extern nint GetWindowLongPtrW(nint h, int idx);
    [DllImport(U)] public static extern nint SetWindowLongPtrW(nint h, int idx, nint v);
    [DllImport(U)] public static extern bool SetWindowDisplayAffinity(nint h, uint a);
    [DllImport(U)] public static extern nint SetWinEventHook(uint min, uint max, nint mod, WinEventProc cb, uint pid, uint tid, uint flags);
    [DllImport(U)] public static extern bool RegisterHotKey(nint h, int id, uint mods, uint vk);
    [DllImport(U)] public static extern bool UnregisterHotKey(nint h, int id);
    [DllImport(U)] public static extern nint CreatePopupMenu();
    [DllImport(U)] public static extern bool DestroyMenu(nint m);
    [DllImport(U, CharSet = CharSet.Unicode)] public static extern bool AppendMenuW(nint m, uint flags, nint id, string? text);
    [DllImport(U)] public static extern int TrackPopupMenuEx(nint m, uint flags, int x, int y, nint h, nint p);
    [DllImport(U, CharSet = CharSet.Unicode)] public static extern uint RegisterWindowMessageW(string s);
    [DllImport(U, CharSet = CharSet.Unicode)] public static extern nint LoadImageW(nint inst, nint name, uint type, int cx, int cy, uint flags);
    [DllImport(U)] public static extern void keybd_event(byte vk, byte scan, uint flags, nint extra);
    [DllImport(U)] public static extern bool SystemParametersInfoW(uint a, uint b, out int v, uint f);
    [DllImport(U, CharSet = CharSet.Unicode)] public static extern int MessageBoxW(nint h, string t, string c, uint type);
    [DllImport(U)] public static extern bool AllowSetForegroundWindow(int pid);
    [DllImport(U)] public static extern bool GetClientRect(nint h, out RECT r);
    [DllImport(U)] public static extern uint GetDpiForWindow(nint h);

    [DllImport(G)] public static extern nint CreateRoundRectRgn(int l, int t, int r, int b, int w, int h);
    [DllImport(G)] public static extern int CombineRgn(nint d, nint a, nint b, int mode);
    [DllImport(G)] public static extern bool DeleteObject(nint o);
    [DllImport(G)] public static extern nint GetStockObject(int i);

    [DllImport(K, CharSet = CharSet.Unicode)] public static extern nint GetModuleHandleW(string? n);
    [DllImport(K)] public static extern uint WaitForSingleObjectEx(nint h, uint ms, bool alertable);
    [DllImport(K)] public static extern bool SetProcessWorkingSetSize(nint p, nint min, nint max);
    [DllImport(K)] public static extern nint GetCurrentProcess();
    [DllImport(K)] public static extern nint OpenProcess(uint access, bool inherit, uint pid);
    [DllImport(K)] public static extern bool CloseHandle(nint h);
    [DllImport(K, CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageNameW(nint h, uint f, [Out] char[] s, ref uint n);
    [DllImport(K)] public static extern bool SetProcessInformation(nint h, int cls, ref long info, int size);
    [DllImport(S, CharSet = CharSet.Unicode)] public static extern bool Shell_NotifyIconW(uint msg, ref NOTIFYICONDATA d);
    [DllImport(S, CharSet = CharSet.Unicode)] public static extern nint ShellExecuteW(nint h, string? op, string file, string? args, string? dir, int show);
    [DllImport(S)] public static extern int SHQueryUserNotificationState(out int s);
    [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(nint h, int a, ref int v, int n);
    [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(nint h, int a, out int v, int n);

    public static string ClassName(nint h) { var b = new char[256]; int n = GetClassNameW(h, b, b.Length); return new string(b, 0, n); }
    public static string WindowText(nint h) { var b = new char[512]; int n = GetWindowTextW(h, b, b.Length); return new string(b, 0, n); }

    public static string ProcessPath(uint pid)
    {
        nint h = OpenProcess(0x1000, false, pid);
        if (h == 0) return "";
        try { var b = new char[1024]; uint n = 1024; return QueryFullProcessImageNameW(h, 0, b, ref n) ? new string(b, 0, (int)n) : ""; }
        finally { CloseHandle(h); }
    }

    public static (int x, int y) XY(nint l) => ((short)(l & 0xFFFF), (short)((l >> 16) & 0xFFFF));

    /// <summary>Brings a window forward even though this app never holds focus itself.</summary>
    public static bool Focus(nint h)
    {
        if (!IsWindow(h)) return false;
        if (IsIconic(h)) ShowWindow(h, 9);
        if (SetForegroundWindow(h)) return true;
        // Windows only lets the process with the last input take the foreground; a no-op key counts as input.
        keybd_event(0xE8, 0, 0, 0); keybd_event(0xE8, 0, 2, 0);
        return SetForegroundWindow(h);
    }
}
