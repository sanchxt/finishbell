using System.Runtime.InteropServices;
using Finishbell.Services;
using Vortice.Mathematics;

namespace Finishbell.Island;

/// <summary>
/// The one place where the island takes the keyboard, and only after a click on "Type your own answer". It is an ordinary Windows text field
/// lying on the card, so pasting, undo and every input language work as everywhere else. The keyboard goes back to where it was when it closes.
/// </summary>
sealed class TypeBox : IDisposable
{
    const int Room = 4000; const uint Back = 0x262626; // the colour of a row on the card
    readonly WndProc _outer, _inner; readonly nint _old, _brush; nint _font, _before; float _fontScale; RECT _at; Request? _for; readonly Settings _set;
    public nint Window { get; } public nint Edit { get; } public bool Shown => _for != null;
    /// <summary>Enter, and Esc.</summary>
    public Action? Send, Leave;

    public TypeBox(nint owner, nint inst, Settings set)
    {
        _set = set; _outer = Outer; _inner = Inner; _brush = CreateSolidBrush(Back);
        var c = new WNDCLASSEX { cbSize = Marshal.SizeOf<WNDCLASSEX>(), lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_outer), hInstance = inst, hCursor = Win.LoadCursorW(0, 32513), hbrBackground = _brush, lpszClassName = Marshal.StringToHGlobalUni("FinishbellType") }; Win.RegisterClassExW(ref c);
        Window = Win.CreateWindowExW(Win.EX_TOPMOST | Win.EX_TOOLWINDOW, "FinishbellType", "Your answer", Win.WS_POPUP, 0, 0, 10, 10, owner, 0, inst, 0);
        Edit = Win.CreateWindowExW(0, "EDIT", "", 0x40000000 | 0x10000000 | 0x0004 | 0x0040 | 0x1000, 0, 0, 10, 10, Window, 0, inst, 0); // child, visible, several lines, scrolls by itself, Enter is ours
        _old = Win.SetWindowLongPtrW(Edit, -4, Marshal.GetFunctionPointerForDelegate(_inner)); SendMessageW(Edit, 0xC5, Room, 0);
        int round = 2, none = unchecked((int)0xFFFFFFFE), dark = 1; Win.DwmSetWindowAttribute(Window, 33, ref round, 4); Win.DwmSetWindowAttribute(Window, 34, ref none, 4); Win.DwmSetWindowAttribute(Window, 20, ref dark, 4);
    }

    /// <summary>Lies on this part of the screen for this question, or goes away. Called after every frame, so it does nothing when nothing changed.</summary>
    public void Follow(Request? q, RECT at, float scale)
    {
        if (q == null) { Hide(); return; }
        if (_for == q && at.L == _at.L && at.T == _at.T && at.R == _at.R && at.B == _at.B) return; bool fresh = _for != q; _at = at;
        if (_fontScale != scale) { if (_font != 0) DeleteObject(_font); _font = CreateFontW(-(int)MathF.Round(13 * scale), 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI Variable Text"); _fontScale = scale; SendMessageW(Edit, 0x30, _font, 1); }
        int px = (int)(12 * scale), py = (int)(8 * scale), w = at.R - at.L, h = at.B - at.T;
        Win.SetWindowPos(Window, -1, at.L, at.T, w, h, 0x10); Win.SetWindowPos(Edit, 0, px, py, Math.Max(10, w - 2 * px), Math.Max(10, h - 2 * py), 0x14);
        if (!fresh) return;
        _for = q; SetWindowTextW(Edit, q.Draft.Replace("\n", "\r\n")); SendMessageW(Edit, 0xB1, Room, Room); Win.SetWindowDisplayAffinity(Window, _set.HideFromCapture ? 0x11u : 0); Win.ShowWindow(Window, 8);
        if (!Quiet) Take();
    }
    /// <summary>Tests must not take the keyboard from whoever is using the PC.</summary>
    static readonly bool Quiet = Environment.GetEnvironmentVariable("FINISHBELL_TEST") == "1" && Environment.GetEnvironmentVariable("FINISHBELL_KEYBOARD") != "1";
    public void Take() { if (Quiet) return; nint f = Win.GetForegroundWindow(); if (f != Window) { _before = f; Win.SetForegroundWindow(Window); } SetFocus(Edit); }

    void Hide()
    {
        if (_for == null) return; bool ours = Win.GetForegroundWindow() == Window; _for = null; _at = default; Win.ShowWindow(Window, 0); SetWindowTextW(Edit, "");
        if (ours && _before != 0) Win.SetForegroundWindow(_before); _before = 0;
    }
    public void Raise() { if (Shown) Win.SetWindowPos(Window, -1, 0, 0, 0, 0, 0x13); }

    /// <summary>For tests: these keys, one by one, and Enter, posted to the field itself.</summary>
    public void Put(string s) { foreach (char c in s) Win.PostMessageW(Edit, 0x102, c, 0); Win.PostMessageW(Edit, 0x100, 0x0D, 0); }

    string Text() { int n = (int)SendMessageW(Edit, 0xE, 0, 0); var b = new char[n + 1]; int k = GetWindowTextW(Edit, b, b.Length); return new string(b, 0, k).Replace("\r\n", "\n"); }

    nint Outer(nint h, uint m, nint w, nint l)
    {
        if (m == 0x133) { SetTextColor(w, 0xFFFFFF); SetBkColor(w, Back); return _brush; } // WM_CTLCOLOREDIT
        if (m == 0x111 && (w >> 16) == 0x300 && _for != null) { _for.Draft = Text(); return 0; } // EN_CHANGE
        if (m == 0x07) { SetFocus(Edit); return 0; } if (m == 0x10) { Leave?.Invoke(); return 0; } // WM_SETFOCUS, Alt+F4
        return Win.DefWindowProcW(h, m, w, l);
    }
    nint Inner(nint h, uint m, nint w, nint l)
    {
        bool shift = Win.GetAsyncKeyState(0x10) < 0;
        if (m == 0x100 && w == 0x0D && !shift) { Send?.Invoke(); return 0; } if (m == 0x100 && w == 0x1B) { Leave?.Invoke(); return 0; }
        if (m == 0x102 && (w == 0x1B || w == 0x7F || w == 0x0A || w == 0x0D && !shift)) return 0; // what the keys above would type
        if (m == 0x102 && w == 1) { SendMessageW(Edit, 0xB1, 0, -1); return 0; } // Ctrl+A
        return CallWindowProcW(_old, h, m, w, l);
    }

    public void Dispose() { Win.DestroyWindow(Window); DeleteObject(_brush); if (_font != 0) DeleteObject(_font); }

    [DllImport("user32.dll")] static extern nint SendMessageW(nint h, uint m, nint w, nint l);
    [DllImport("user32.dll")] static extern nint CallWindowProcW(nint p, nint h, uint m, nint w, nint l);
    [DllImport("user32.dll")] static extern nint SetFocus(nint h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool SetWindowTextW(nint h, string s);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowTextW(nint h, [Out] char[] s, int n);
    [DllImport("gdi32.dll")] static extern nint CreateSolidBrush(uint c);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(nint h);
    [DllImport("gdi32.dll")] static extern uint SetTextColor(nint dc, uint c);
    [DllImport("gdi32.dll")] static extern uint SetBkColor(nint dc, uint c);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] static extern nint CreateFontW(int h, int w, int e, int o, int weight, uint i, uint u, uint s, uint set, uint op, uint cp, uint q, uint pf, string face);
}
