using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Finishbell.Services;

sealed class Entry
{
    public string Title { get; set; } = ""; public string Detail { get; set; } = ""; public string Icon { get; set; } = "task"; public string Key { get; set; } = "";
    public bool Failed { get; set; } public DateTime At { get; set; } public bool Missed { get; set; }
}

/// <summary>Notices when nobody is at the PC, and keeps what finished in the meantime for when they are back.</summary>
sealed class Away(Hub hub, Settings set)
{
    static string FileName => Path.Combine(Settings.Home, "history.json");
    List<Entry> _all = []; DateTime _since; public bool Gone { get; private set; }
    /// <summary>For tests: pretend the last input was this many seconds ago.</summary>
    public double? Pretend;

    public void Load()
    {
        try { _all = JsonSerializer.Deserialize(File.ReadAllText(FileName), Json.Default.ListEntry) ?? []; } catch (Exception e) when (e is IOException or JsonException) { }
        if (_all.Any(e => e.Missed)) Back(); // the PC was shut down before anyone saw it
    }
    void Save() { try { File.WriteAllText(FileName, JsonSerializer.Serialize(_all, Json.Default.ListEntry)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write("history: " + e.Message); } }

    public void Add(Entry e)
    {
        e.At = DateTime.UtcNow; e.Missed = Gone; _all.Add(e); if (_all.Count > 40) _all.RemoveRange(0, _all.Count - 40); Save();
    }

    double Idle()
    {
        if (Pretend is { } p) return p; var l = new LASTINPUT { cb = 8 }; return GetLastInputInfo(ref l) ? unchecked((uint)Environment.TickCount - l.time) / 1000.0 : 0;
    }

    public void Tick()
    {
        double idle = Idle(); var now = DateTime.UtcNow;
        if (!Gone && idle >= set.AwayMinutes * 60)
        {
            Gone = true; _since = now.AddSeconds(-idle); bool c = false;
            foreach (var e in _all.Where(e => !e.Missed && e.At > _since)) { e.Missed = c = true; } // what finished in the first minutes counts too
            if (c) Save();
        }
        else if (Gone && idle < 3) { Gone = false; Back(); }
    }

    void Back()
    {
        var l = _all.Where(e => e.Missed).OrderByDescending(e => e.Failed).ThenByDescending(e => e.At).ToList(); if (l.Count == 0) return;
        if (!set.Away) { Clear(); return; }
        hub.Missed.Clear(); hub.Missed.AddRange(l);
        // The summary speaks for each of them, so they do not also queue up one by one.
        foreach (var e in l) { if (hub.Jobs.TryGetValue(e.Key, out var j) && j.Phase != Phase.Running) j.Seen = true; }
        if (l.Any(e => e.Key == "agents")) foreach (var s in hub.Sessions.Values) if (s.State is AgentState.Done or AgentState.Failed) s.Seen = true;
        int bad = l.Count(e => e.Failed), ok = l.Count - bad;
        hub.Say("away", l.Count == 1 ? $"{l[0].Title}, while you were away" : bad == 0 ? $"{ok} finished while you were away" : ok == 0 ? $"{bad} failed while you were away" : $"{ok} finished, {bad} failed", bad > 0 ? Phase.Failed : Phase.Done); hub.Touch();
    }

    public void Clear() { hub.Missed.Clear(); if (_all.Any(e => e.Missed)) { foreach (var e in _all) e.Missed = false; Save(); } hub.Touch(); }

    [StructLayout(LayoutKind.Sequential)] struct LASTINPUT { public uint cb, time; }
    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LASTINPUT l);
}

/// <summary>
/// Uses the internet only once it is switched on. It sends short notices through
/// ntfy, an open source notification service. Whoever knows the topic can read it, so the topic is long and random,
/// and names of files and projects stay out unless asked for.
/// </summary>
sealed class Phone(Settings set)
{
    static readonly HttpClient Http = new(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) }) { Timeout = TimeSpan.FromSeconds(12) };
    readonly Queue<DateTime> _sent = new();

    /// <summary>Easy to type on a phone: no letters that look like numbers.</summary>
    public static string NewTopic() { const string a = "abcdefghjkmnpqrstuvwxyz23456789"; var s = new StringBuilder("finishbell"); for (int i = 0; i < 16; i++) { if (i % 4 == 0) s.Append('-'); s.Append(a[RandomNumberGenerator.GetInt32(a.Length)]); } return s.ToString(); }
    public static bool ValidServer(string s) => Uri.TryCreate(s, UriKind.Absolute, out var u) && (u.Scheme == "https" || u.Scheme == "http" && (u.IsLoopback || u.HostNameType is UriHostNameType.IPv4 && Private(u.Host))) && u.AbsolutePath == "/" && u.UserInfo.Length == 0;
    static bool Private(string h) => h.StartsWith("10.") || h.StartsWith("192.168."); // a server of your own at home

    public void Notify(string plain, string named, bool urgent, bool bad)
    {
        if (!set.Phone || set.PhoneTopic.Length < 12 || !Room()) return; _ = Send(set.PhoneNames ? named : plain, urgent, bad);
    }

    // A notification is easily cut short on a phone. What cannot be read there in full cannot be allowed there.
    const int MaxShown = 400, MaxLines = 8;

    /// <summary>
    /// Sends the request itself with Allow and Deny on it, and waits for the answer. The buttons carry a secret made for this one
    /// request and post to an address made for it too, so an old notice, a repeated answer or a guess does nothing.
    /// </summary>
    public void Ask(Request q, Action<bool> answer)
    {
        if (!set.Phone || set.PhoneTopic.Length < 12 || !ValidServer(set.PhoneServer) || !Room()) return;
        string reply = NewTopic(), secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant(), url = $"{set.PhoneServer}/{reply}"; bool whole = q.Body.Length <= MaxShown && q.Body.Count(c => c == '\n') < MaxLines;
        JsonObject Button(string label, string word) => new() { ["action"] = "http", ["label"] = label, ["url"] = url, ["method"] = "POST", ["body"] = $"{word}:{secret}", ["clear"] = true };
        var buttons = new JsonArray(Button("Deny", "deny")); if (whole) buttons.Insert(0, Button("Allow once", "allow"));
        string text = $"{q.Session.AgentName} wants to {q.Verb} in {q.Cwd}\n{(q.Risk is { } k ? $"\u26A0 {k.Line}\n" : "")}\n{(whole ? q.Body : q.Body[..Math.Min(MaxShown, q.Body.Length)] + "…\n\nToo long to allow from here. Read the rest at the PC.")}";
        _ = Task.Run(async () =>
        {
            long since = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 5; var heard = Listen($"{url}/json?since={since}", secret, q);
            if (await Send(text, true, false, buttons) != null) return;
            if (await heard is { } yes && (whole || !yes)) answer(yes);
        });
    }

    async Task<bool?> Listen(string url, string secret, Request q)
    {
        using var end = new CancellationTokenSource(); _ = q.Answer.Task.ContinueWith(_ => { try { end.Cancel(); } catch (ObjectDisposedException) { } }, TaskScheduler.Default); // answered here, or the agent gave up
        byte[] allow = Encoding.ASCII.GetBytes("allow:" + secret), deny = Encoding.ASCII.GetBytes("deny:" + secret);
        while (!end.IsCancellationRequested && DateTime.UtcNow < q.Expires)
        {
            try
            {
                using var r = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, end.Token); r.EnsureSuccessStatusCode();
                using var lines = new StreamReader(await r.Content.ReadAsStreamAsync(end.Token), Encoding.UTF8);
                while (await lines.ReadLineAsync(end.Token) is { } l)
                {
                    if (l.Length > 8192 || JsonNode.Parse(l) is not JsonObject m || Hub.Str(m, "event") != "message") continue; var said = Encoding.UTF8.GetBytes(Hub.Str(m, "message") ?? "");
                    if (CryptographicOperations.FixedTimeEquals(said, allow)) return true; if (CryptographicOperations.FixedTimeEquals(said, deny)) return false;
                }
            }
            catch (Exception e) when (e is HttpRequestException or IOException or JsonException or TaskCanceledException or OperationCanceledException) { }
            try { await Task.Delay(1500, end.Token); } catch (OperationCanceledException) { }
        }
        return null;
    }

    bool Room() { var now = DateTime.UtcNow; while (_sent.Count > 0 && now - _sent.Peek() > TimeSpan.FromHours(1)) _sent.Dequeue(); if (_sent.Count >= 40) return false; _sent.Enqueue(now); return true; } // more than that, and something is stuck in a loop

    public async Task<string?> Send(string text, bool urgent = false, bool bad = false, JsonArray? buttons = null)
    {
        if (!ValidServer(set.PhoneServer)) return "That server address will not work. It should look like https://ntfy.sh";
        var o = new JsonObject { ["topic"] = set.PhoneTopic, ["title"] = "Finishbell", ["message"] = text, ["priority"] = urgent ? 4 : 3, ["tags"] = new JsonArray(urgent ? "raised_hand" : bad ? "x" : "white_check_mark") }; if (buttons != null) o["actions"] = buttons; string why = "";
        for (int i = 0; i < 3; i++)
        {
            if (i > 0) await Task.Delay(1500 * i);
            try { using var r = await Http.PostAsync(set.PhoneServer, new StringContent(o.ToJsonString(), Encoding.UTF8, "application/json")); if (r.IsSuccessStatusCode) return null; why = (int)r.StatusCode == 429 ? "The service says too many notices were sent today." : $"The service answered {(int)r.StatusCode}."; if ((int)r.StatusCode is >= 400 and < 500) break; }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { why = "The service could not be reached."; }
        }
        Log.Write("phone: " + why); return why;
    }
}
