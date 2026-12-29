using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Finishbell.Services;

/// <summary>
/// Timed lyrics from LRCLIB, a free and open database, for whatever music app is playing. Off until switched on: the song's title, artist,
/// album and length are sent to look them up. Browser tabs are left out, because their titles say what you watch. Kept in memory only.
/// </summary>
sealed class Lyrics(Hub hub, Settings set)
{
    static readonly string Test = Environment.GetEnvironmentVariable("FINISHBELL_LYRICS") ?? ""; static string Server => Test.Length > 0 ? Test : "https://lrclib.net";
    static readonly string[] MusicApps = ["applemusic", "spotify", "itunes", "tidal", "zunemusic", "deezer", "amazonmusic", "amazon music", "qobuz", "musicbee", "foobar", "winamp", "youtube-music", "ytmdesktop"];
    readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(12) }; readonly Dictionary<string, List<(double, string)>?> _kept = []; string _now = ""; DateTime _quiet;

    static string Key(MediaState m) => $"{m.Title}|{m.Artist}|{Math.Round(m.Duration.TotalSeconds)}";

    /// <summary>Called on the app's own thread whenever the song or its length may have changed.</summary>
    public void Follow()
    {
        if (hub.Media is not { } m) { _now = ""; return; }
        if (!set.Lyrics || m.Title.Length == 0 || m.Artist.Length == 0 || m.Duration.TotalSeconds is < 20 or > 3600 || !MusicApps.Any(a => m.AppId.Contains(a, StringComparison.OrdinalIgnoreCase))) { _now = ""; if (m.Lyrics != null) { m.Lyrics = null; hub.Touch(); } return; }
        string key = Key(m); if (key == _now) return; _now = key; m.Lyrics = null; hub.Touch(); if (_kept.TryGetValue(key, out var had)) { m.Lyrics = had; return; }
        // Waits a moment, so skipping through songs asks for nothing, and a new song has its own length.
        _ = Task.Run(async () =>
        {
            await Task.Delay(1500); if (key != _now || DateTime.UtcNow < _quiet) { if (key == _now) _now = ""; return; }
            var (sure, l) = await Get(m.Title, m.Artist, m.Album, m.Duration.TotalSeconds); hub.Post(() =>
            {
                if (sure) { if (_kept.Count > 60) _kept.Clear(); _kept[key] = l; } if (key != _now || hub.Media is not { } n || Key(n) != key) return; n.Lyrics = l; hub.Touch();
            });
        });
    }

    async Task<(bool Sure, List<(double, string)>?)> Get(string title, string artist, string album, double length)
    {
        try
        {
            static string q(string s) => Uri.EscapeDataString(s); string len = Math.Round(length).ToString(CultureInfo.InvariantCulture);
            var a = await Ask($"/api/get?track_name={q(title)}&artist_name={q(artist)}{(album.Length > 0 ? "&album_name=" + q(album) : "")}&duration={len}"); if (Read(a as JsonObject) is { } hit) return (true, hit); if ((a as JsonObject)?["instrumental"]?.ToString() == "true") return (true, null);
            // The same song is often filed under another album, or without the "(feat. …)".
            await Task.Delay(400); string plain = Regex.Replace(title, @"\s*[\(\[](feat|ft|with)\b.*?[\)\]]", "", RegexOptions.IgnoreCase).Trim(), first = Regex.Split(artist, @"\s*(?:,|&| feat\.? | x )\s*", RegexOptions.IgnoreCase)[0];
            var all = await Ask($"/api/search?track_name={q(plain)}&artist_name={q(first)}") as JsonArray ?? [];
            return (true, all.OfType<JsonObject>().Where(o => Math.Abs((Hub.Num(o, "duration") ?? 0) - length) <= 3).OrderBy(o => Math.Abs((Hub.Num(o, "duration") ?? 0) - length)).Select(Read).FirstOrDefault(l => l != null));
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or IOException) { _quiet = DateTime.UtcNow.AddSeconds(Math.Max(30, (_quiet - DateTime.UtcNow).TotalSeconds)); return (false, null); }
    }
    async Task<JsonNode?> Ask(string path)
    {
        using var r = new HttpRequestMessage(HttpMethod.Get, Server + path); r.Headers.TryAddWithoutValidation("User-Agent", "desktop-lyrics/0.1"); // before a launch: the app's name and page, as LRCLIB asks
        using var a = await _http.SendAsync(r); if (a.StatusCode == HttpStatusCode.NotFound) return null;
        if (a.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable) _quiet = DateTime.UtcNow + (a.Headers.RetryAfter?.Delta ?? TimeSpan.FromMinutes(2)) * 1.2;
        a.EnsureSuccessStatusCode(); return JsonNode.Parse(await a.Content.ReadAsStringAsync());
    }

    /// <summary>"[01:23.45] words", one or more times per line. A line without words is a pause.</summary>
    static List<(double, string)>? Read(JsonObject? o)
    {
        if (Hub.Str(o, "syncedLyrics") is not { Length: > 0 and < 100_000 } t) return null; var l = new List<(double At, string Text)>();
        foreach (var line in t.Split('\n'))
        {
            var m = Regex.Match(line, @"^((?:\[\d{1,3}:\d{1,2}(?:[.:]\d{1,3})?\]\s*)+)(.*)$"); if (!m.Success) continue; string words = Regex.Replace(m.Groups[2].Value, @"<\d+:\d+(\.\d+)?>", "").Trim();
            foreach (Match s in Regex.Matches(m.Groups[1].Value, @"\[(\d+):(\d+)(?:[.:](\d+))?\]")) l.Add((int.Parse(s.Groups[1].Value) * 60 + int.Parse(s.Groups[2].Value) + (s.Groups[3].Success ? double.Parse("0." + s.Groups[3].Value, CultureInfo.InvariantCulture) : 0), words));
        }
        l.Sort((a, b) => a.At.CompareTo(b.At)); return l.Count > 2 ? l : null;
    }
}
