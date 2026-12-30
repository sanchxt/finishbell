using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using Microsoft.Win32;

namespace Finishbell.Services;

/// <summary>
/// The other end of the browser extension. The browser starts our helper and hands it the extension's messages; the helper passes them on to here
/// and waits for what the island has to say back, which is only ever "show this tab". What an extension may set on a job is listed below.
/// </summary>
sealed class Browsers(Hub hub)
{
    static readonly string[] May = ["title", "detail", "progress", "eta", "state", "elapsed"], Icons = ["download", "upload", "answer", "page"];
    sealed class Link { public readonly ConcurrentQueue<JsonObject> Out = new(); public readonly SemaphoreSlim Ready = new(0); }
    readonly ConcurrentDictionary<string, Link> _links = []; static readonly ConcurrentDictionary<string, (long Bytes, DateTime At)> Gets = [];
    static bool Named(string h) => h.Length is > 0 and < 12 && h.All(char.IsAsciiDigit);

    /// <summary>Runs on the UI thread.</summary>
    public int Take(JsonObject b)
    {
        string host = Hub.Str(b, "host") ?? ""; if (!Named(host)) return 400; string mine = $"br-{host}-";
        if (b["gone"] != null)
        {
            // The browser was closed, or the extension has nothing more to say. What was still running is no longer known.
            _links.TryRemove(host, out _); foreach (var j in hub.Jobs.Values.Where(j => j.Id.StartsWith(mine, StringComparison.Ordinal)).ToList()) if (j.Phase == Phase.Running) hub.Forget(j.Id); else j.Tab = ""; foreach (var k in Gets.Keys.Where(k => k.StartsWith(mine, StringComparison.Ordinal))) Gets.TryRemove(k, out _); hub.Touch(); return 200;
        }
        _links.GetOrAdd(host, _ => new()); if (b["msg"] is not JsonObject m || Hub.Str(m, "id") is not { Length: > 0 and < 60 } key) return 200; string id = mine + key;
        switch (Hub.Str(m, "op"))
        {
            case "bytes": Gets[id] = ((long)(Hub.Num(m, "bytes") ?? 0), DateTime.UtcNow); break;
            case "drop": Gets.TryRemove(id, out _); hub.Forget(id); break;
            case "job":
                bool ends = Hub.Str(m, "state") is "done" or "failed"; if (!hub.Jobs.ContainsKey(id) && Hub.Str(m, "title") == null) break; // an end without a beginning
                var o = new JsonObject(); foreach (var k in May) if (m.ContainsKey(k)) o[k] = m[k]?.DeepClone(); if (Hub.Str(m, "icon") is { } i && Icons.Contains(i)) o["icon"] = i; if (Hub.Num(m, "tab") is { } t) o["tab"] = $"{host}:{(long)t}"; if (Hub.Str(m, "open") is { } f) o["open"] = f;
                if (hub.Jobs.TryGetValue(id, out var old) && old.Phase == Phase.Running) { if (Hub.Str(o, "state") == "running") o.Remove("elapsed"); } else if (ends) break; hub.Upsert(id, o); if (ends) Gets.TryRemove(id, out _); break;
        }
        return 200;
    }

    /// <summary>The helper asks and is kept waiting until there is something to say.</summary>
    public async Task<JsonObject> Next(string host, CancellationToken gone)
    {
        if (!Named(host)) return []; var l = _links.GetOrAdd(host, _ => new()); try { await l.Ready.WaitAsync(TimeSpan.FromSeconds(25), gone); } catch (OperationCanceledException) { } return l.Out.TryDequeue(out var o) ? o : [];
    }
    /// <summary>The browser comes to the front by itself, which Windows allows only right after a click here.</summary>
    public bool Show(string tab)
    {
        var p = tab.Split(':'); if (p.Length != 2 || !long.TryParse(p[1], out long t) || !_links.TryGetValue(p[0], out var l)) return false; AllowSetForegroundWindow(-1); l.Out.Enqueue(new JsonObject { ["op"] = "tab", ["tab"] = t }); l.Ready.Release(); return true;
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int pid);

    /// <summary>A half-finished file of this size is most likely the one an extension already reports, with a better name and a percentage.</summary>
    public static bool Reports(long size, double speed) { var now = DateTime.UtcNow; long near = Math.Max(32L << 20, (long)(speed * 5)); return Gets.Values.Any(g => now - g.At < TimeSpan.FromSeconds(6) && Math.Abs(g.Bytes - size) < near); }

    // ---- telling the browsers where our helper is ----

    const string Name = "app.finishbell.browser", Gecko = "extension@finishbell.local";
    /// <summary>The extension from our own folder. Each store gives it a name of its own, which belongs here too: see docs/extension-stores.md.</summary>
    static readonly string[] Ids = ["fmgfmknnecncfgplegdkiabhockdakej", "ciooakcehnonjbenmoejnldgbpaaiomd"];
    /// <summary>Brave, Vivaldi, Opera and Arc look where Chrome looks; Zen, LibreWolf and Waterfox where Firefox looks.</summary>
    static readonly string[] Chromium = [@"Software\Google\Chrome", @"Software\Microsoft\Edge", @"Software\Chromium", @"Software\BraveSoftware\Brave-Browser", @"Software\Vivaldi"];
    static string Dir => Path.Combine(Settings.Home, "browser"); static string FileOf(bool fox) => Path.Combine(Dir, fox ? "firefox.json" : "chromium.json");
    public static string Extension => Path.Combine(AppContext.BaseDirectory, "browser");
    public const string ChromeStore = "https://chromewebstore.google.com/detail/finishbell/ciooakcehnonjbenmoejnldgbpaaiomd", FirefoxStore = "https://addons.mozilla.org/firefox/addon/finishbell/";
    static IEnumerable<(string Key, bool Fox)> Keys() => Chromium.Select(k => ($@"{k}\NativeMessagingHosts\{Name}", false)).Append(($@"Software\Mozilla\NativeMessagingHosts\{Name}", true));
    public static bool On { get { try { return Keys().Any(k => { using var r = Registry.CurrentUser.OpenSubKey(k.Key); return r?.GetValue("") is string f && f.Equals(FileOf(k.Fox), StringComparison.OrdinalIgnoreCase) && File.Exists(f); }); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; } } }
    public static void Connect(bool on)
    {
        if (on)
        {
            Directory.CreateDirectory(Dir); foreach (bool fox in new[] { false, true })
            {
                var o = new JsonObject { ["name"] = Name, ["description"] = "Shows what this browser is busy with in the Finishbell island", ["path"] = Services.Connect.Helper, ["type"] = "stdio" }; if (fox) o["allowed_extensions"] = new JsonArray(Gecko); else o["allowed_origins"] = new JsonArray([.. Ids.Select(i => (JsonNode)$"chrome-extension://{i}/")]); File.WriteAllText(FileOf(fox), o.ToJsonString());
            }
            foreach (var (key, fox) in Keys()) { using var r = Registry.CurrentUser.CreateSubKey(key); r.SetValue("", FileOf(fox)); }
            return;
        }
        // Only entries that point at this copy are ours to remove.
        foreach (var (key, fox) in Keys()) { bool ours; using (var r = Registry.CurrentUser.OpenSubKey(key)) ours = r?.GetValue("") is string f && f.Equals(FileOf(fox), StringComparison.OrdinalIgnoreCase); if (ours) Registry.CurrentUser.DeleteSubKey(key, false); }
        if (Directory.Exists(Dir)) Directory.Delete(Dir, true);
    }
}
