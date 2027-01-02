using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using Finishbell.Services;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;

namespace Finishbell;

/// <summary>
/// Settings and the first-run welcome. It runs as its own short-lived process, so the browser engine it uses
/// is gone from memory once it closes. The page has no network and no token: it can only ask for the few things listed here.
/// </summary>
static class SettingsWindow
{
    static nint _h; static CoreWebView2Controller? _view; static HttpClient _http = null!; static bool _welcome, _shown; static string? _page;
    static WndProc _proc = null!; static readonly Ctx Context = new();
    static bool Light => Environment.GetEnvironmentVariable("FINISHBELL_THEME") is { } t ? t == "light" : Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is int and 1;

    public static int Run(string[] args)
    {
        _welcome = args.Contains("--welcome"); _page = args.SkipWhile(a => a != "--page").Skip(1).FirstOrDefault();
        SynchronizationContext.SetSynchronizationContext(Context);
        var c = new WNDCLASSEX { cbSize = Marshal.SizeOf<WNDCLASSEX>(), lpszClassName = Marshal.StringToHGlobalUni("FinishbellSettings"), hInstance = Win.GetModuleHandleW(null), hCursor = Win.LoadCursorW(0, 32512), lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_proc = Proc) };
        c.hIcon = Win.LoadImageW(c.hInstance, 32512, 1, 0, 0, 0x40); c.hIconSm = c.hIcon; Win.RegisterClassExW(ref c);

        Win.GetCursorPos(out var p); nint mon = Win.MonitorFromPoint(p, 1); var mi = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() }; Win.GetMonitorInfoW(mon, ref mi);
        Win.GetDpiForMonitor(mon, 0, out uint dpi, out _); int w = Math.Min((int)(900 * dpi / 96), mi.rcWork.W), h = Math.Min((int)(700 * dpi / 96), mi.rcWork.H);
        _h = Win.CreateWindowExW(0, "FinishbellSettings", App.Name, 0x00CF0000, mi.rcWork.L + (mi.rcWork.W - w) / 2, mi.rcWork.T + (mi.rcWork.H - h) / 2, w, h, 0, 0, c.hInstance, 0);
        Theme(); _ = Start();

        while (true)
        {
            while (Win.PeekMessageW(out var m, 0, 0, 0, 1)) { if (m.message == Win.WM_QUIT) return 0; Win.TranslateMessage(ref m); Win.DispatchMessageW(ref m); }
            Context.Drain(); Win.MsgWaitForMultipleObjectsEx(0, null, Context.Empty ? 1000u : 0, 0x04FF, 4);
        }
    }

    static void Theme()
    {
        bool light = Light; int dark = light ? 0 : 1, back = light ? 0xF7F6F6 : 0x0E0D0D, text = light ? 0xF7F6F6 : 0x0E0D0D; // the caption blends in, name included
        Win.DwmSetWindowAttribute(_h, 20, ref dark, 4); Win.DwmSetWindowAttribute(_h, 35, ref back, 4); Win.DwmSetWindowAttribute(_h, 36, ref text, 4);
        if (_view != null) _view.DefaultBackgroundColor = light ? Color.FromArgb(0xF6, 0xF6, 0xF7) : Color.FromArgb(0x0D, 0x0D, 0x0E);
    }

    static async Task Start()
    {
        try
        {
            var env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(Settings.Data, "webview"), new CoreWebView2EnvironmentOptions("--disable-features=msSmartScreenProtection --disable-background-networking"));
            // Right after a window was closed, its browser may still be shutting down ("in use"). That passes within moments.
            for (int tries = 0; _view == null; tries++) try { _view = await env.CreateCoreWebView2ControllerAsync(_h); } catch (COMException e) when (e.HResult == unchecked((int)0x800700AA) && tries < 25) { await Task.Delay(200); }
            Theme(); Fit(); var v = _view.CoreWebView2; var s = v.Settings; v.Profile.PreferredColorScheme = Light ? CoreWebView2PreferredColorScheme.Light : CoreWebView2PreferredColorScheme.Dark;
            s.AreDevToolsEnabled = s.AreDefaultContextMenusEnabled = s.IsStatusBarEnabled = s.IsZoomControlEnabled = s.AreBrowserAcceleratorKeysEnabled = s.IsPasswordAutosaveEnabled = s.IsGeneralAutofillEnabled = false;
            v.NewWindowRequested += (_, e) => e.Handled = true; bool first = true; v.NavigationStarting += (_, e) => { if (!first) e.Cancel = true; first = false; };
            v.WebMessageReceived += async (_, e) => { if (JsonNode.Parse(e.WebMessageAsJson) is JsonObject m) { var r = await Handle(m); r["id"] = m["id"]?.DeepClone(); try { v.PostWebMessageAsJson(r.ToJsonString()); } catch (Exception x) when (x is InvalidOperationException or COMException) { } } };
            using var html = new StreamReader(typeof(SettingsWindow).Assembly.GetManifestResourceStream("settings.html")!); v.NavigateToString(html.ReadToEnd());
            await Task.Delay(4000); Show(); // even if the page never reports in
        }
        catch (Exception e)
        {
            Log.Write("settings: " + e);
            Win.MessageBoxW(0, "The settings window needs Microsoft Edge WebView2, which is part of Windows 11 and can be installed from Microsoft's site.\n\nFinishbell itself keeps working. Its settings are in\n" + Path.Combine(Settings.Data, "settings.json"), App.Name, 0x40); Win.PostMessageW(_h, Win.WM_CLOSE, 0, 0);
        }
    }

    static void Show() { if (_shown) return; _shown = true; if (_view != null) { _view.IsVisible = false; _view.IsVisible = true; } if (Quiet) { Win.SetWindowPos(_h, 1, 0, 0, 0, 0, 0x53); Fit(); return; } Win.ShowWindow(_h, 5); Fit(); Win.Focus(_h); _view?.MoveFocus(CoreWebView2MoveFocusReason.Programmatic); }

    static async Task<JsonObject> Handle(JsonObject m)
    {
        var body = m["body"] as JsonObject ?? [];
        switch (Hub.Str(m, "op"))
        {
            case "load": var r = await Api("GET", "/v1/settings"); r["welcome"] = _welcome; r["page"] = _page; return r;
            case "settings": return await Api("POST", "/v1/settings", body);
            case "scenes": return body.Count == 0 ? await Api("GET", "/v1/scenes") : await Api("POST", "/v1/scenes", body);
            case "phone-test": return await Api("POST", "/v1/phone/test", []);
            case "update": return await Api("POST", "/v1/update", body);
            case "connect": return await Api("POST", "/v1/connect", body);
            case "week": return await Api("GET", "/v1/week");
            case "card": return Card(Hub.Str(body, "png") ?? "", Hub.Str(body, "name") ?? "", Hub.Str(body, "to") == "copy");
            case "quit": await Api("POST", "/v1/quit", []); Win.PostMessageW(_h, Win.WM_CLOSE, 0, 0); break;
            case "copy": Clip.Set(_h, Hub.Str(body, "text") ?? ""); break;
            case "sound": if (Hub.Str(body, "name") is { } sound && Chime.Known(sound)) Chime.Play(sound, Hub.Str(body, "moment") switch { "ask" => Moment.Ask, "failed" => Moment.Failed, _ => Moment.Done }); break;
            case "ring": return await Api("POST", "/v1/phone/ring", []);
            case "machines": return body.Count == 0 ? await Api("GET", "/v1/machines") : await Api("POST", "/v1/machines", body);
            case "recipes": return body.Count == 0 ? await Api("GET", "/v1/recipes") : await Api("POST", "/v1/recipes", body);
            case "queue": return body.Count == 0 ? await Api("GET", "/v1/queue") : await Api("POST", "/v1/queue", body);
            case "chat": return await Api("POST", "/v1/chat", body);
            case "places": return await Api("POST", "/v1/places", body);
            case "calendars": return await Api("POST", "/v1/calendars", body);
            case "search": return await Api("POST", Hub.Str(body, "op") switch { "forget" => "/v1/search/forget", "again" => "/v1/search/again", _ => "/v1/search" }, body);
            case "data-folder": var moved = await Api("POST", "/v1/data-folder", body); if (body.ContainsKey("op") && moved["ok"]?.GetValue<bool>() == true) Win.PostMessageW(_h, Win.WM_CLOSE, 0, 0); return moved; // its own files go along, so it opens again afterwards
            case "send": return await Api("POST", "/v1/send", []);
            case "site": Process.Start(new ProcessStartInfo("https://open-meteo.com/") { UseShellExecute = true }); break;
            case "pick-folder":
                if (Quiet) return new() { ["ok"] = true, ["data"] = new JsonObject { ["path"] = Environment.GetEnvironmentVariable("FINISHBELL_PICK") } }; // tests choose without a window
                var pick = new Windows.Storage.Pickers.FolderPicker(); pick.FileTypeFilter.Add("*"); WinRT.Interop.InitializeWithWindow.Initialize(pick, _h); return new() { ["ok"] = true, ["data"] = new JsonObject { ["path"] = (await pick.PickSingleFolderAsync())?.Path } };
            case "folder":
                string dir = Settings.Data; if (Hub.Str(body, "of") == "recipes") { try { Recipes.MakeFolder(); dir = Recipes.Own; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write("settings: " + e.Message); } } if (Hub.Str(body, "of") is "send" or "photos") { var all = (await Api("GET", "/v1/settings"))["data"]; dir = Hub.Str(all, Hub.Str(body, "of") == "photos" ? "sendPhotos" : "sendTo") is { Length: > 0 } sd ? sd : dir; try { Directory.CreateDirectory(dir); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write("settings: " + e.Message); } }
                Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { dir } }); break;
            case "store": Process.Start(new ProcessStartInfo(Hub.Str(body, "of") == "firefox" ? Browsers.FirefoxStore : Browsers.ChromeStore) { UseShellExecute = true }); break;
            case "close": Win.PostMessageW(_h, Win.WM_CLOSE, 0, 0); break;
            case "ready": Show(); break;
        }
        return new() { ["ok"] = true };
    }

    /// <summary>For tests beside somebody who works: behind everything else, and never in the foreground.</summary>
    static bool Quiet => Testing && Environment.GetEnvironmentVariable("FINISHBELL_QUIET") == "1";
    static bool Testing => Environment.GetEnvironmentVariable("FINISHBELL_TEST") == "1";
    static JsonObject Card(string png, string name, bool copy)
    {
        try
        {
            var b = Convert.FromBase64String(png); if (b.Length < 8 || b[1] != 'P' || b[2] != 'N' || !name.All(c => char.IsAsciiLetterOrDigit(c) || c is ' ' or '-')) return new() { ["ok"] = false };
            string dir = copy ? Path.Combine(Path.GetTempPath(), "Finishbell") : Testing ? Path.Combine(Settings.Data, "pictures") : Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), f = Path.Combine(dir, name + ".png"); Directory.CreateDirectory(dir);
            if (!copy) for (int i = 2; File.Exists(f) && !File.ReadAllBytes(f).AsSpan().SequenceEqual(b); i++) f = Path.Combine(dir, $"{name} {i}.png");
            File.WriteAllBytes(f, b); if (copy) return new() { ["ok"] = Clip.Set(_h, b, f) };
            if (!Testing) using (Process.Start(new ProcessStartInfo("explorer.exe") { Arguments = $"/select,\"{f}\"" })) { } return new() { ["ok"] = true };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException or System.ComponentModel.Win32Exception) { Log.Write("card: " + e.Message); return new() { ["ok"] = false }; }
    }

    static async Task<JsonObject> Api(string method, string path, JsonObject? body = null)
    {
        for (int tries = 0; ; tries++)
            try
            {
                var i = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(Settings.Home, "api.json")))!;
                _http ??= new HttpClient(new SocketsHttpHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(45) };
                using var q = new HttpRequestMessage(new(method), $"http://127.0.0.1:{i["port"]}{path}"); q.Headers.Add("Authorization", "Bearer " + i["token"]);
                if (body != null) q.Content = new StringContent(body.ToJsonString(), System.Text.Encoding.UTF8, "application/json");
                using var a = await _http.SendAsync(q); string t = await a.Content.ReadAsStringAsync();
                return new() { ["ok"] = a.IsSuccessStatusCode, ["data"] = t.Length > 0 ? JsonNode.Parse(t) : null };
            }
            catch (Exception e) when (e is IOException or HttpRequestException or TaskCanceledException or System.Text.Json.JsonException) { if (tries >= 2) return new() { ["ok"] = false }; await Task.Delay(250); }
    }

    [DllImport("gdi32.dll")] static extern nint CreateSolidBrush(uint c);
    [DllImport("user32.dll")] static extern int FillRect(nint dc, ref RECT r, nint b);
    static void Fit() { if (_view == null) return; Win.GetClientRect(_h, out var r); _view.Bounds = new Rectangle(0, 0, r.W, r.H); }

    static nint Proc(nint h, uint m, nint w, nint l)
    {
        switch (m)
        {
            case 0x14: { Win.GetClientRect(h, out var c); nint b = CreateSolidBrush(Light ? 0xF7F6F6u : 0x0E0D0Du); FillRect(w, ref c, b); Win.DeleteObject(b); return 1; } // WM_ERASEBKGND
            case 5: Fit(); return 0; // WM_SIZE
            case 3: _view?.NotifyParentWindowPositionChanged(); break;
            case 7: _view?.MoveFocus(CoreWebView2MoveFocusReason.Programmatic); return 0;
            case Win.WM_SETTINGCHANGE: Theme(); break;
            case Win.WM_DPICHANGED: var r = Marshal.PtrToStructure<RECT>(l); Win.SetWindowPos(h, 0, r.L, r.T, r.W, r.H, 0x14); return 0;
            case 0x24: { var dpi = Win.GetDpiForWindow(h); Marshal.WriteInt32(l, 24, (int)(760 * dpi / 96)); Marshal.WriteInt32(l, 28, (int)(560 * dpi / 96)); return 0; } // WM_GETMINMAXINFO: smallest size
            case Win.WM_DESTROY: _view?.Close(); Environment.Exit(0); return 0;
        }
        return Win.DefWindowProcW(h, m, w, l);
    }

    /// <summary>Brings awaited work back to the window's thread, where the browser control must be used.</summary>
    sealed class Ctx : SynchronizationContext
    {
        readonly ConcurrentQueue<(SendOrPostCallback, object?)> _q = new();
        public bool Empty => _q.IsEmpty;
        public override void Post(SendOrPostCallback d, object? s) { _q.Enqueue((d, s)); if (_h != 0) Win.PostMessageW(_h, Win.WM_APP + 9, 0, 0); }
        public void Drain() { while (_q.TryDequeue(out var x)) x.Item1(x.Item2); }
    }
}
