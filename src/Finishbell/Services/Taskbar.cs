using System.Runtime.InteropServices;
using static Finishbell.Services.AppleMusic;

namespace Finishbell.Services;

/// <summary>
/// Many programs fill their taskbar button while they work: Media Encoder, installers, copy tools, game engines. Windows 11's taskbar
/// tells screen readers how far that has got, so it can be read for any program, without a plug-in in it.
/// </summary>
static class Taskbar
{
    public record struct Bar(string App, string Name, double Value);
    static IUIAutomation? _ui; static IUIAutomationElement? _bar; static nint _window; static object? _by; static IUIAutomationTreeWalker? _up; static IUIAutomationCacheRequest? _raw;

    /// <returns>Every program whose button shows progress now. App is its file name without .exe, or its id for a Store app.</returns>
    public static List<Bar> Read()
    {
        var l = new List<Bar>();
        try
        {
            nint h = FindWindowW("Shell_TrayWnd", null); if (h == 0) { _bar = null; return l; }
            if (_bar == null || h != _window) { _ui ??= Reader(); _by ??= _ui.CreatePropertyCondition(30011, "ProgressIndicator"); _up ??= _ui.RawViewWalker(); if (_raw == null) { _raw = _ui.CreateCacheRequest(); _raw.SetFilter(_ui.RawViewCondition()); } _bar = _ui.ElementFromHandle(h); _window = h; } // Explorer may have restarted
            // The filled part is left out of the usual view of the taskbar, so the whole of it is searched.
            if (_bar?.FindAllBuildCache(4, _by!, _raw!) is not { } all) return l;
            for (int i = 0, n = all.Length(); i < n; i++)
            {
                if (all.GetElement(i) is not { } e || e.GetCurrentPattern(10003) is not IRange r || _up!.GetParentElement(e) is not { } b) continue;
                string id = b.GetCurrentPropertyValue(30011) as string ?? "", name = b.GetCurrentPropertyValue(30005) as string ?? ""; double v = r.Value(), top = r.Maximum(); if (top > 1) v /= top;
                if (id.StartsWith("Appid: ", StringComparison.OrdinalIgnoreCase)) id = id[7..]; id = id.Trim(); if (id.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) id = Path.GetFileNameWithoutExtension(id);
                int cut = name.LastIndexOf(" - ", StringComparison.Ordinal); if (cut > 0) name = name[..cut]; // "Media Encoder - 1 running window", in any language
                if (id.Length > 0 && v is >= 0 and <= 1) l.Add(new(id, name, v));
            }
        }
        catch (Exception e) when (e is COMException or InvalidCastException or UnauthorizedAccessException or InvalidOperationException) { _bar = null; }
        return l;
    }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern nint FindWindowW(string cls, string? name);
}
