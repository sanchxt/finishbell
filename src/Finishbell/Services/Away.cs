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
    static string FileName => Path.Combine(Settings.Data, "history.json");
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
    /// <summary>Where the page on the home network is, without its secret: a tap on a notice opens it, and only a phone that has the code gets further.</summary>
    public Func<string?> Page = () => null;
    static readonly HttpClient Http = new(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) }) { Timeout = TimeSpan.FromSeconds(12) };
    readonly Queue<DateTime> _sent = new();

    /// <summary>Easy to type on a phone: no letters that look like numbers.</summary>
    public static string NewTopic() { const string a = "abcdefghjkmnpqrstuvwxyz23456789"; var s = new StringBuilder("finishbell"); for (int i = 0; i < 16; i++) { if (i % 4 == 0) s.Append('-'); s.Append(a[RandomNumberGenerator.GetInt32(a.Length)]); } return s.ToString(); }
    public static bool ValidServer(string s) => Uri.TryCreate(s, UriKind.Absolute, out var u) && (u.Scheme == "https" || u.Scheme == "http" && (u.IsLoopback || u.HostNameType is UriHostNameType.IPv4 && Private(u.Host))) && u.AbsolutePath == "/" && u.UserInfo.Length == 0;
    static bool Private(string h) => h.StartsWith("10.") || h.StartsWith("192.168."); // a server of your own at home

    bool Ready => set.Phone && set.PhoneTopic.Length >= 12 && ValidServer(set.PhoneServer);
    public void Notify(string plain, string named, bool urgent, bool bad, string picture = "", Action? again = null, Func<bool>? still = null)
    {
        if (!Ready || !Room()) return; string text = set.PhoneNames ? named : plain; if (again != null && still != null && set.PhoneButtons) { _ = Offer(text, urgent, bad, picture, [("Run again", again)], still, TimeSpan.FromHours(3)); return; } _ = Send(text, urgent, bad, null, picture);
    }

    // ---- buttons ----

    /// <summary>
    /// A notice with buttons. Each carries a secret made for this one notice, and posts to an address made for it too, so an old notice, a repeated answer or a
    /// guess does nothing. What was pressed is heard only as long as it still means something, and only once.
    /// </summary>
    readonly List<CancellationTokenSource> _open = [];
    async Task Offer(string text, bool urgent, bool bad, string picture, (string Label, Action Do)[] what, Func<bool> still, TimeSpan time, string mark = "", int level = 0)
    {
        string reply = NewTopic(), secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant(), url = $"{set.PhoneServer}/{reply}"; var b = new JsonArray([.. what.Select((w, i) => (JsonNode)new JsonObject { ["action"] = "http", ["label"] = w.Label, ["url"] = url, ["method"] = "POST", ["body"] = $"{i}:{secret}", ["clear"] = true })]);
        using var end = new CancellationTokenSource(time); bool spare = time >= TimeSpan.FromHours(3); if (spare) lock (_open) { _open.Add(end); if (_open.Count > 8) { _open[0].Cancel(); _open.RemoveAt(0); } } // only the newest few failures can still be run again from there
        var heard = Hear($"{url}/json?since={DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 5}", [.. what.Select((_, i) => $"{i}:{secret}")], end, still); if (await Send(text, urgent, bad, b, picture, mark, level) != null) { end.Cancel(); return; } int n = await heard; if (spare) lock (_open) _open.Remove(end); if (n >= 0) what[n].Do();
    }
    async Task<int> Hear(string url, string[] words, CancellationTokenSource end, Func<bool> still)
    {
        var want = words.Select(Encoding.ASCII.GetBytes).ToList(); using var look = new Timer(_ => { try { if (!still()) end.Cancel(); } catch (ObjectDisposedException) { } }, null, 1000, 1000);
        int pause = 1; while (!end.IsCancellationRequested)
        {
            var t = DateTime.UtcNow; using var dead = CancellationTokenSource.CreateLinkedTokenSource(end.Token); dead.CancelAfter(TimeSpan.FromSeconds(150)); // the server sends a sign of life every 45 seconds or so
            try
            {
                using var r = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, dead.Token); r.EnsureSuccessStatusCode(); using var lines = new StreamReader(await r.Content.ReadAsStreamAsync(dead.Token), Encoding.UTF8);
                while (await lines.ReadLineAsync(dead.Token) is { } l) { dead.CancelAfter(TimeSpan.FromSeconds(150)); if (l.Length > 8192 || JsonNode.Parse(l) is not JsonObject m || Hub.Str(m, "event") != "message") continue; var said = Encoding.UTF8.GetBytes(Hub.Str(m, "message") ?? ""); for (int i = 0; i < want.Count; i++) if (CryptographicOperations.FixedTimeEquals(said, want[i])) return still() ? i : -1; }
            }
            catch (Exception e) when (e is HttpRequestException or IOException or JsonException or OperationCanceledException or InvalidOperationException) { }
            pause = DateTime.UtcNow - t > TimeSpan.FromSeconds(30) ? 1 : Math.Min(60, pause * 2); try { await Task.Delay(TimeSpan.FromSeconds(pause), end.Token); } catch (OperationCanceledException) { }
        }
        return -1;
    }

    /// <summary>A question with up to three choices, answered right on the notice. Anything longer needs the page or the PC.</summary>
    public bool Choose(Request q, Action<string> answer)
    {
        if (!Ready || q.Questions?["questions"] is not JsonArray { Count: 1 } l || l[0] is not JsonObject x || x["multiSelect"]?.ToString() == "true" || x["options"] is not JsonArray { Count: >= 1 and <= 3 } o || !Room()) return false; var labels = o.OfType<JsonObject>().Select(y => Hub.Str(y, "label") ?? "").ToList(); if (labels.Any(s => s.Length is 0 or > 40)) return false;
        string text = $"{q.Session.AgentName} asks in {q.Session.Project}\n\n{Hub.Clip(Hub.Str(x, "question"), 300)}" + string.Concat(o.OfType<JsonObject>().Where(y => !string.IsNullOrEmpty(Hub.Str(y, "description"))).Select(y => $"\n\u2022 {Hub.Str(y, "label")}: {Hub.Clip(Hub.Str(y, "description"), 120)}")), mark = "ask-" + Live.NewKey()[..12];
        _ = Offer(text, true, false, "", [.. labels.Select(s => (s, (Action)(() => answer(s))))], () => !q.Answer.Task.IsCompleted && DateTime.UtcNow < q.Expires, q.Expires - DateTime.UtcNow, mark); Settled(q, mark); return true;
    }
    /// <summary>Takes the notice back once the question is answered elsewhere, so that the phone does not show what is over.</summary>
    void Settled(Request q, string mark) => _ = q.Answer.Task.ContinueWith(async _ => { await Task.Delay(1000); await Drop(mark); }, TaskScheduler.Default);
    async Task Drop(string mark) { try { using var m = new HttpRequestMessage(HttpMethod.Delete, $"{set.PhoneServer}/{set.PhoneTopic}/{mark}"); using var r = await Http.SendAsync(m); } catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { } }

    // ---- one quiet notice with what is running ----

    string _mark = ""; (int Step, string Job, DateTime At) _last; CancellationTokenSource? _stop; static bool Testing => Environment.GetEnvironmentVariable("FINISHBELL_TEST") == "1";
    /// <summary>While you are away, one silent notice that says how far the longest job is. The same notice is written again, at most every few minutes, and goes when you are back.</summary>
    public void Follow(bool away, List<Job> running, Action<Job> stop)
    {
        var j = running.Where(x => x.Elapsed > TimeSpan.FromMinutes(Testing ? 0 : 2)).OrderByDescending(x => x.Remaining ?? 0).ThenByDescending(x => x.Elapsed).FirstOrDefault(); if (!Ready || !set.PhoneProgress || !away || j == null) { if (_mark.Length > 0) { _ = Drop(_mark); _mark = ""; _last = default; _stop?.Cancel(); } return; }
        int step = j.Progress is { } p ? (int)(p * 10) : 0; var now = DateTime.UtcNow; bool other = _last.Job != j.Id; if (_mark.Length > 0 && !other && (step == _last.Step ? now - _last.At < TimeSpan.FromMinutes(30) : now - _last.At < (Testing ? TimeSpan.FromSeconds(1) : TimeSpan.FromMinutes(4)))) return; if (_mark.Length > 0 && other && now - _last.At < (Testing ? TimeSpan.Zero : TimeSpan.FromMinutes(1)) || !Room()) return;
        if (_mark.Length == 0) _mark = "now-" + Live.NewKey()[..12]; _last = (step, j.Id, now); string say = (set.PhoneNames ? j.Title : "Still running") + (j.Progress is { } f ? $": {f:P0}" : "") + (j.Remaining is > 0 and { } left ? $", ready at about {Fmt.At(left)}" : $", for {Fmt.Took(j.Elapsed)} so far") + (running.Count > 1 ? $". {running.Count - 1} more" : "");
        _stop?.Cancel(); var c = _stop = new(); if (j.CanStop && !j.Stopping && set.PhoneButtons) _ = Offer(say, false, false, "", [("Stop", () => stop(j))], () => !c.IsCancellationRequested && j.Phase == Phase.Running, TimeSpan.FromHours(2), _mark, 2); else _ = Send(say, false, false, null, "", _mark, 2);
    }
    /// <summary>As loud as a notice can be, for a phone that lies somewhere in the house.</summary>
    public Task<string?> Ring() => !Ready ? Task.FromResult<string?>("Switch on “Tell my phone” first") : Send("Here I am. Your PC was asked to find this phone.", true, false, null, "", "", 5);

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
        string mark = "ask-" + Live.NewKey()[..12], text = $"{q.Session.AgentName} wants to {q.Verb} in {q.Cwd}\n{(q.Risk is { } k ? $"\u26A0 {k.Line}\n" : "")}\n{(whole ? q.Body : q.Body[..Math.Min(MaxShown, q.Body.Length)] + "…\n\nToo long to allow from here. Read the rest at the PC.")}";
        _ = Task.Run(async () =>
        {
            long since = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 5; var heard = Listen($"{url}/json?since={since}", secret, q);
            if (await Send(text, true, false, buttons, "", mark) != null) return; Settled(q, mark);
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

    public async Task<string?> Send(string text, bool urgent = false, bool bad = false, JsonArray? buttons = null, string picture = "", string mark = "", int level = 0)
    {
        if (!ValidServer(set.PhoneServer)) return "That server address will not work. It should look like https://ntfy.sh";
        var o = new JsonObject { ["topic"] = set.PhoneTopic, ["title"] = "Finishbell", ["message"] = text, ["priority"] = level > 0 ? level : urgent ? 4 : 3, ["tags"] = new JsonArray(level == 2 ? "hourglass_flowing_sand" : urgent ? "raised_hand" : bad ? "x" : "white_check_mark") }; if (buttons != null) o["actions"] = buttons; if (mark.Length > 0) o["sequence_id"] = mark; if (Page() is { } page) o["click"] = page; string why = "";
        byte[]? jpg = set.PhonePicture && picture.Length > 0 && File.Exists(picture) ? await Task.Run(() => Live.Shrink(picture)) : null;
        for (int i = 0; i < 3; i++)
        {
            if (i > 0) await Task.Delay(1500 * i);
            try { using var r = jpg != null && i == 0 ? await Http.SendAsync(With(o, jpg)) : await Http.PostAsync(set.PhoneServer, new StringContent(o.ToJsonString(), Encoding.UTF8, "application/json")); if (jpg != null && i == 0 && !r.IsSuccessStatusCode) continue; if (r.IsSuccessStatusCode) return null; why = (int)r.StatusCode == 429 ? "The service says too many notices were sent today." : $"The service answered {(int)r.StatusCode}."; if ((int)r.StatusCode is >= 400 and < 500) break; }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { why = "The service could not be reached."; }
        }
        Log.Write("phone: " + why); return why;
    }
    /// <summary>With a picture the picture is the message, and the words travel in front of it.</summary>
    HttpRequestMessage With(JsonObject o, byte[] jpg)
    {
        static string H(string s) => s.All(c => c is >= ' ' and <= '~') ? s : "=?UTF-8?B?" + Convert.ToBase64String(Encoding.UTF8.GetBytes(s)) + "?="; var m = new HttpRequestMessage(HttpMethod.Put, $"{set.PhoneServer}/{set.PhoneTopic}") { Content = new ByteArrayContent(jpg) }; void Add(string k, string v) => m.Headers.TryAddWithoutValidation(k, v);
        Add("Filename", "picture.jpg"); Add("Title", "Finishbell"); Add("Message", H(Hub.Str(o, "message")!.Replace("\r", "").Replace('\n', ' '))); Add("Priority", o["priority"]!.ToJsonString()); Add("Tags", Hub.Str((JsonObject)new JsonObject { ["t"] = o["tags"]![0]!.ToString() }, "t")!); if (o["actions"] is { } a) Add("Actions", a.ToJsonString()); if (o["click"] is { } c) Add("Click", c.ToString()); if (o["sequence_id"] is { } s) Add("X-Sequence-ID", s.ToString()); return m;
    }
}
