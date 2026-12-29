using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Windows.ApplicationModel;

namespace Finishbell.Services;

/// <summary>
/// Installs and updates, whoever starts them. Windows writes down when an update, a Microsoft Store app or an .msi begins and ends,
/// and passes that on as it happens. Other installers are recognised by their own window with a progress bar in it.
/// </summary>
sealed partial class Watch
{
    sealed class Work { public string Title = "", Detail = ""; public double? Progress; public DateTime Since = DateTime.UtcNow, Heard = DateTime.UtcNow, Ended; public bool Shown, Ok = true, Quiet; public string Note = "", Why = ""; }
    readonly Dictionary<string, Work> _work = []; readonly ConcurrentQueue<Action> _heard = new(); readonly List<object> _held = []; bool _listening; static double Patience => Testing ? 1 : 6;

    void Installs()
    {
        if (!_listening) { _listening = true; Listen(); }
        if (Testing && Path.Combine(Known("Events", default), "next.txt") is var f && File.Exists(f)) { var t = File.ReadAllLines(f); File.Delete(f); foreach (var x in t) Heard(x); }
        while (_heard.TryDequeue(out var a)) a();
        var now = DateTime.UtcNow; foreach (var (k, w) in _work.ToList())
        {
            string id = "inst-" + k;
            // One installer often runs several more, so the end counts once nothing has followed it for a moment.
            if (w.Ended != default && now - w.Ended > TimeSpan.FromSeconds(k == "msi" ? Patience : 0.5))
            {
                _work.Remove(k); if (!w.Shown) continue; if (w.Quiet) { Drop(id); continue; }
                Say(id, w.Ok ? new() { ["title"] = w.Title, ["note"] = w.Note, ["state"] = "done" } : new() { ["title"] = w.Title, ["detail"] = w.Why, ["state"] = "failed" }); continue;
            }
            if (now - w.Heard > TimeSpan.FromHours(3)) { _work.Remove(k); if (w.Shown) Drop(id); continue; }
            if (w.Ended == default && !w.Shown && now - w.Since > TimeSpan.FromSeconds(Patience)) w.Shown = true; // most are over before they are worth a word
            if (w.Shown && w.Ended == default) { var o = new JsonObject { ["title"] = w.Title, ["icon"] = "download", ["state"] = "running", ["detail"] = w.Detail, ["elapsed"] = (now - w.Since).TotalSeconds }; if (w.Progress is > 0 and < 1) o["progress"] = w.Progress; Say(id, o); }
        }
    }
    Work On(string key, string title) { if (!_work.TryGetValue(key, out var w)) _work[key] = w = new(); w.Heard = DateTime.UtcNow; w.Ended = default; if (title.Length > 0) w.Title = title; return w; }

    // ---- what Windows writes down ----

    void Listen()
    {
        if (Testing && !File.Exists(Path.Combine(Known("Events", default), "live.txt"))) return;
        Subscribe("Application", "*[System[Provider[@Name='MsiInstaller'] and (EventID=1040 or EventID=1042 or EventID=1033 or EventID=1034)]]");
        Subscribe("System", "*[System[Provider[@Name='Microsoft-Windows-WindowsUpdateClient'] and (EventID=43 or EventID=44 or EventID=19 or EventID=20)]]");
        try
        {
            // App packages also say how far they are.
            var c = PackageCatalog.OpenForCurrentUser(); _held.Add(c); void Pack(Package? p, double at, bool over, Exception? bad) { try { if (p == null || p.IsFramework || p.IsResourcePackage) return; string n = p.Id.Name, t = p.DisplayName; _heard.Enqueue(() => Packed(n, t, at / 100, over, bad)); } catch (Exception) { } }
            c.PackageStaging += (_, a) => Pack(a.Package, a.Progress, false, null); c.PackageInstalling += (_, a) => Pack(a.Package, a.Progress, a.IsComplete, a.ErrorCode); c.PackageUpdating += (_, a) => Pack(a.TargetPackage, a.Progress, a.IsComplete, a.ErrorCode);
        }
        catch (Exception e) { Log.Write("watch packages: " + e.Message); }
    }
    void Packed(string name, string title, double at, bool over, Exception? bad)
    {
        string key = "app-" + name.ToLowerInvariant(); if (!over && at <= 0 && !_work.ContainsKey(key)) return; if (over && !_work.ContainsKey(key)) return; var w = On(key, title); w.Detail = "Installing"; w.Progress = at; if (over) End(w, bad == null, "");
    }
    static void End(Work w, bool ok, string why) { w.Ended = DateTime.UtcNow; w.Ok = ok; w.Note = "Installed"; w.Why = why.Length > 0 ? why : "It was not installed"; }

    void Subscribe(string channel, string query)
    {
        EvtCallback cb = (action, _, e) => { if (action == 1) try { if (Xml(e) is { } x) _heard.Enqueue(() => Heard(x)); } catch (Exception) { } return 0; }; _held.Add(cb);
        if (EvtSubscribe(0, 0, channel, query, 0, 0, cb, 1) == 0) Log.Write($"watch installs: {channel} could not be followed ({Marshal.GetLastPInvokeError()})");
    }
    static string? Xml(nint e) { EvtRender(0, e, 1, 0, null, out int n, out _); if (n is <= 0 or > 200_000) return null; var b = new byte[n]; return EvtRender(0, e, 1, n, b, out n, out _) ? Encoding.Unicode.GetString(b, 0, n).TrimEnd('\0') : null; }

    void Heard(string xml)
    {
        int id = int.TryParse(Regex.Match(xml, @"<EventID[^>]*>(\d+)<").Groups[1].Value, out int i) ? i : 0; var d = Regex.Matches(xml, @"<Data(?:\s+Name='([^']*)')?\s*>([^<]*)</Data>").Select(m => (Name: m.Groups[1].Value, Value: WebUtility.HtmlDecode(m.Groups[2].Value))).ToList(); if (d.Count == 0) return;
        switch (id)
        {
            case 1040: var b = On("msi", _work.TryGetValue("msi", out var had) && had.Title.Length > 0 ? "" : Subject(d[0].Value) is { Length: > 0 } s ? s : "Installing an app"); b.Detail = "Installing"; break;
            case 1033 when d.Count > 3 && _work.TryGetValue("msi", out var w): w.Title = d[0].Value; w.Ok = d[3].Value is "0" or "3010" or "1641"; w.Quiet = d[3].Value == "1602"; w.Note = d[3].Value == "0" ? "Installed" : "Installed. Windows needs a restart"; w.Why = "It was not installed"; break; // 1602: you cancelled it
            case 1034 when d.Count > 3 && _work.TryGetValue("msi", out var g): g.Title = d[0].Value; g.Ok = d[3].Value is "0" or "3010" or "1641"; g.Quiet = d[3].Value == "1602"; g.Note = "Removed"; g.Why = "It was not removed"; break;
            case 1042 when _work.TryGetValue("msi", out var z): z.Ended = z.Heard = DateTime.UtcNow; break;
            case 43 or 44 or 19 or 20:
                string raw = d.FirstOrDefault(x => x.Name == "updateTitle").Value ?? ""; if (raw.Length == 0 || Regex.IsMatch(raw, "Security Intelligence|Defender|Malicious Software", RegexOptions.IgnoreCase)) return; // several a day, and nobody waits for them
                bool store = Regex.Match(raw, "^[0-9A-Z]{12}-(.+)$") is { Success: true } m && (raw = m.Groups[1].Value).Length > 0; string key = (store ? "app-" : "wu-") + raw.ToLowerInvariant();
                if (id is 43 or 44) { var n = On(key, _work.TryGetValue(key, out var o) && o.Title.Length > 0 ? "" : store ? Spaced(raw) : Regex.Replace(raw, @"\s*\((KB\d+|Version [\d.]+)\).*$", "")); n.Detail = id == 44 ? "Downloading" : store ? "Installing" : "Installing an update"; n.Progress = id == 43 ? n.Progress : null; }
                else if (_work.TryGetValue(key, out var u)) { string code = d.FirstOrDefault(x => x.Name == "errorCode").Value ?? ""; End(u, id == 19, $"Windows could not install it{(code.Length > 0 ? $" ({Hex(code)})" : "")}"); u.Quiet = Hex(code) == "0x80073D02"; if (!store) u.Note = "Installed. It may need a restart"; } // that code: the app was open, Windows tries again later
                break;
        }
    }
    static string Hex(string c) => c.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? "0x" + c[2..].ToUpperInvariant() : int.TryParse(c, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int i) ? "0x" + i.ToString("X8") : c;
    /// <summary>"Microsoft.WindowsCalculator" as "Windows Calculator".</summary>
    static string Spaced(string s) => Regex.Replace(s[(s.LastIndexOf('.') + 1)..], "(?<=[a-z])(?=[A-Z])", " ");
    static string Subject(string msi)
    {
        if (!File.Exists(msi) || MsiGetSummaryInformationW(0, msi, 0, out uint h) != 0) return ""; try { var b = new char[256]; int n = b.Length; return MsiSummaryInfoGetPropertyW(h, 3, out _, out _, 0, b, ref n) == 0 ? new string(b, 0, n) : ""; } finally { MsiCloseHandle(h); }
    }

    // ---- installers with a window of their own ----

    readonly Dictionary<nint, (string Key, DateTime Seen)> _setups = []; [GeneratedRegex(@"\b(setup|install(er|ing|ation|shield)?|uninstall(er|ing)?)\b", RegexOptions.IgnoreCase)] private static partial Regex Setup();

    /// <summary>Looked at only for windows that call themselves a setup. Reading a bar's position changes nothing in the other program.</summary>
    void SetupWindow(nint h, string text, string app, uint pid)
    {
        if (app.Equals("msiexec", StringComparison.OrdinalIgnoreCase)) return; nint bar = 0; // Windows' own records cover those
        Win.EnumChildWindows(h, (c, _) => { if (Win.IsWindowVisible(c) && ClassOf(c) is var n && (n.Contains("progress", StringComparison.OrdinalIgnoreCase))) { bar = c; return false; } return true; }, 0);
        if (bar == 0) return; string key = "win-" + h; var w = On(key, Regex.Replace(Setup().Replace(text, ""), @"^[\s\-–—:|]+|[\s\-–—:|]+$", "").Trim() is { Length: > 1 } t ? t : Label(app, pid)); _setups[h] = (key, DateTime.UtcNow); bool gone = Regex.IsMatch(text, "uninstall", RegexOptions.IgnoreCase); w.Detail = gone ? "Removing" : "Installing";
        // An installer running as administrator does not answer; it then shows without a percentage.
        if (SendMessageTimeoutW(bar, 0x407, 0, 0, 2, 200, out nint hi) != 0 && hi > 0 && SendMessageTimeoutW(bar, 0x408, 0, 0, 2, 200, out nint pos) != 0) w.Progress = (double)pos / hi;
    }
    void SetupsOver()
    {
        foreach (var (h, s) in _setups.Where(x => DateTime.UtcNow - x.Value.Seen > TimeSpan.FromSeconds(3)).ToList())
        {
            _setups.Remove(h); if (!_work.TryGetValue(s.Key, out var w)) continue; bool gone = w.Detail == "Removing";
            // Its bar is gone. Only Windows' list of installed apps can tell whether anything came of it.
            string? name = Testing ? File.Exists(Path.Combine(Known("Events", default), "installed.txt")) ? w.Title : null : gone ? w.Title : Newest(w.Since); w.Ended = DateTime.UtcNow; w.Quiet = name == null; if (name != null) { w.Title = name; w.Note = gone ? "Removed" : "Installed"; }
        }
    }
    static string? Newest(DateTime since)
    {
        foreach (var (root, path) in new[] { (Microsoft.Win32.Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"), (Microsoft.Win32.Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"), (Microsoft.Win32.Registry.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall") })
        {
            using var all = root.OpenSubKey(path); if (all == null) continue;
            foreach (var n in all.GetSubKeyNames()) { using var k = all.OpenSubKey(n); if (k?.GetValue("DisplayName") is not string d || k.GetValue("SystemComponent") is 1) continue; if (RegQueryInfoKeyW(k.Handle, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, out long at) == 0 && DateTime.FromFileTimeUtc(at) >= since) return d; }
        }
        return null;
    }
    static unsafe string ClassOf(nint h) { char* b = stackalloc char[128]; int n = GetClassNameW(h, b, 128); return new string(b, 0, Math.Max(0, n)); }

    delegate uint EvtCallback(int action, nint ctx, nint e);
    [DllImport("wevtapi.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern nint EvtSubscribe(nint session, nint signal, string channel, string query, nint bookmark, nint ctx, EvtCallback cb, uint flags);
    [DllImport("wevtapi.dll", SetLastError = true)] static extern bool EvtRender(nint ctx, nint e, int flags, int size, byte[]? buf, out int used, out int props);
    [DllImport("msi.dll", CharSet = CharSet.Unicode)] static extern uint MsiGetSummaryInformationW(uint db, string path, uint updates, out uint h);
    [DllImport("msi.dll", CharSet = CharSet.Unicode)] static extern uint MsiSummaryInfoGetPropertyW(uint h, uint prop, out uint type, out int num, nint time, [Out] char[] buf, ref int n);
    [DllImport("msi.dll")] static extern uint MsiCloseHandle(uint h);
    [DllImport("user32.dll")] static extern nint SendMessageTimeoutW(nint h, uint m, nint w, nint l, uint flags, uint ms, out nint r);
    [DllImport("user32.dll")] static extern unsafe int GetClassNameW(nint h, char* b, int n);
    [DllImport("advapi32.dll")] static extern int RegQueryInfoKeyW(Microsoft.Win32.SafeHandles.SafeRegistryHandle h, nint a, nint b, nint c, nint d, nint e, nint f, nint g, nint i, nint j, nint k, out long written);
}
