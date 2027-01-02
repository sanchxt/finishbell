using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using Finishbell.Services;

namespace Finishbell;

/// <summary>What the page on the phone may do here. It is this list and nothing else: no commands, no paths, no typing. Each group has a switch of its own.</summary>
sealed partial class App
{
    /// <summary>The rest of what the page shows, as far as it may act on it. Runs on the UI thread.</summary>
    void PhoneMore(JsonObject o)
    {
        o["can"] = new JsonObject { ["do"] = _set.PhoneDo, ["agents"] = _set.PhoneAgents, ["screen"] = _set.PhoneScreen, ["keys"] = _set.PhoneKeys, ["send"] = _set.PhoneDo && _set.Send };
        if (_set.PhoneAgents) o["asks"] = new JsonArray([.. _hub.Requests.Select(q => (JsonNode)new JsonObject
        {
            ["id"] = q.Id, ["agent"] = q.Session.AgentName, ["project"] = q.Session.Project, ["verb"] = q.Verb, ["body"] = q.Body, ["reason"] = q.Reason, ["risk"] = q.Risk?.Line,
            ["questions"] = q.Questions?["questions"] is JsonArray l ? new JsonArray([.. l.OfType<JsonObject>().Select(x => (JsonNode)new JsonObject { ["text"] = Hub.Str(x, "question"), ["many"] = x["multiSelect"]?.ToString() == "true", ["options"] = new JsonArray([.. (x["options"] as JsonArray ?? []).OfType<JsonObject>().Select(y => (JsonNode)new JsonArray(Hub.Str(y, "label"), Hub.Str(y, "description")))]) })]) : null
        })]);
        if (!_set.PhoneDo) return;
        foreach (var x in (JsonArray)o["jobs"]!) if (x is JsonObject j && _hub.Jobs.GetValueOrDefault(Hub.Str(j, "id") ?? "") is { } job)
            { j["stop"] = job.CanStop && !job.Stopping && job.Phase == Phase.Running; j["then"] = job.Phase == Phase.Running && job.Icon is not ("scene" or "update") ? job.Then : null; if (job.Phase == Phase.Failed && !job.Elsewhere && Pickup.Plan(job.Again, job.Frame) is { Go: not null } p) j["again"] = p.Label; }
        o["timers"] = new JsonArray([.. _hub.Timers.Select(t => (JsonNode)new JsonObject { ["id"] = t.Id, ["title"] = t.Title, ["left"] = Math.Round(t.Left.TotalSeconds), ["over"] = t.Rang, ["still"] = t.Paused != null })]);
        if (_hub.Media is { } m) o["song"] = new JsonObject { ["title"] = m.Title, ["artist"] = m.Artist, ["playing"] = m.Playing, ["next"] = m.CanNext, ["prev"] = m.CanPrev, ["art"] = m.Art != null ? m.ArtVersion : null };
        o["volume"] = Math.Round(_audio.Nudge(0), 2); o["off"] = _audio.Off; o["scenes"] = new JsonArray([.. _scenes.Select(n => (JsonNode)n!)]); o["scene"] = _scene; o["awake"] = _awake.Until != null; o["power"] = _power is { } w ? w.Off ? "shutdown" : "sleep" : null; o["waiting"] = _night.Waiting; o["queue"] = _night.On;
    }

    DateTime _lookedAt;
    async Task<(JsonObject, byte[]?)> PhoneDoes(JsonObject b)
    {
        static (JsonObject, byte[]?) No(string why) => (new() { ["error"] = why }, null); string op = Hub.Str(b, "op") ?? "", id = Hub.Str(b, "id") ?? ""; byte[]? data = null; var said = new JsonObject();
        bool may = op switch { "answer" => _set.PhoneAgents, "screen" => _set.PhoneScreen, "key" => _set.PhoneKeys, _ => _set.PhoneDo }; if (!may) return No("This is switched off on the PC");
        string? why = await OnUi(() => { try { return Do(); } catch (Exception e) { Log.Write("phone: " + e.Message); return "That did not work"; } }); if (why != null) return No(why); if (op == "screen") data = await Task.Run(Screens.Take); if (op == "screen" && data == null) return No("The screen cannot be seen right now. Is the PC locked?"); if (op is not ("volume" or "key" or "art" or "screen")) Log.Write("phone: " + op); return (said, data);

        string? Do()
        {
            var job = _hub.Jobs.GetValueOrDefault(id);
            switch (op)
            {
                case "answer":
                    if (_hub.Requests.FirstOrDefault(r => r.Id == id) is not { } q) return "That was answered already"; if (b["answers"] is not JsonArray given) { if (q.Questions != null) return "Pick an answer"; Answer(q, b["allow"] is JsonValue v && v.TryGetValue(out bool yes) && yes); return null; }
                    // An answer has to be one of the choices, or words of your own where the agent takes them anyway.
                    if (q.Questions?["questions"] is not JsonArray l || l.Count != given.Count) return "That was answered already"; q.Answers.Clear(); for (int i = 0; i < l.Count; i++) { var words = (given[i] as JsonArray ?? []).Select(x => Hub.Clip(x?.ToString()?.Trim(), 2000) ?? "").Where(x => x.Length > 0).Take(12).ToList(); if (words.Count == 0) return "Pick an answer"; q.Answers[Hub.Str((JsonObject)l[i]!, "question") ?? ""] = words; } AnswerQuestion(q); return null;
                case "stop": if (job is not { CanStop: true, Phase: Phase.Running }) return "It is over already"; Stop(job); return null;
                case "then": string t = Hub.Str(b, "what") ?? ""; if (job is not { Phase: Phase.Running }) return "It is over already"; if (!Then.Valid(t)) return "Unknown"; job.Then = t; _hub.Touch(); return null;
                case "again": return job is { Phase: Phase.Failed } ? Failed(job, "again") : "It is not there any more";
                case "seen": if (job is { Phase: not Phase.Running }) { job.Seen = true; _hub.Forget(job.Id); } return null;
                case "timer": double sec = Hub.Num(b, "seconds") ?? 0; if (sec is < 1 or > 86400) return "That is too long"; _hub.StartTimer(TimeSpan.FromSeconds(sec), Link.One(Hub.Str(b, "title"), 40) is { Length: > 0 } n ? n : "Timer"); return null;
                case "untimer": _hub.Timers.RemoveAll(x => x.Id == id); _hub.Touch(); return null;
                case "play": MediaToggle(); return null; case "next": MediaNext(); return null; case "prev": MediaPrev(); return null; case "mute": Key(10); return null;
                case "volume": VolumeTo((float)Math.Clamp(Hub.Num(b, "to") ?? 0, 0, 1)); return null;
                case "art": data = _hub.Media?.Art; return data == null ? "gone" : null;
                case "text":
                    string text = Hub.Str(b, "text") ?? ""; if (text.Trim().Length == 0) return "There is nothing in it"; Copy(text); string one = Link.One(text, 90); bool web = Hub.Web(text.Trim());
                    _hub.Tell(new() { Key = "phonetext", Title = "From your phone", Icon = "\uE8EA", Priority = 75, Rows = { new("text", one, "It is on the clipboard", web ? "Open link" : "", web ? () => { _hub.Untell("phonetext"); OpenLink(text.Trim()); } : null) } }); return null;
                case "clip": var (files, clip) = Clip.Get(_host.Input); if (string.IsNullOrEmpty(clip)) return files.Count > 0 ? "There are files on the clipboard, not text" : "There is no text on the clipboard"; if (clip.Length > 50_000) return "That text is too long"; said["text"] = clip; return null;
                case "send": if (_send.Start() is { } no && _send.Now == null) return no; said["url"] = _send.Now!.Url; return null;
                case "check": var n2 = _care.Say(); said["title"] = n2.Title; said["rows"] = new JsonArray([.. n2.Rows.Select(r => (JsonNode)new JsonArray(r.Title, r.Detail))]); return null;
                case "lock": return LockWorkStation() ? null : "Windows did not allow it";
                case "awake": _awake.Until = b["on"] is JsonValue on && on.TryGetValue(out bool up) && up ? DateTime.MaxValue : null; _awake.Tick(); _hub.Touch(); return null;
                case "power": if (Hub.Str(b, "what") is not ("sleep" or "shutdown") and not null) return "Unknown"; if (Hub.Str(b, "what") is { } p) PowerSoon(p == "shutdown"); else if (_power is { } w) { _hub.Timers.Remove(w.Timer); _power = null; } _hub.Touch(); return null;
                case "scene": string s = Hub.Str(b, "name") ?? ""; if (!_scenes.Contains(s)) return "That scene is not there any more"; SceneOpen(s); return null;
                case "queue": if (_night.On) _night.Do(new() { ["op"] = "pause" }); else if (_night.Waiting == 0) return "The queue is empty"; else _night.Start(); return null;
                case "screen": if (DateTime.UtcNow - _lookedAt > TimeSpan.FromMinutes(5)) { _hub.Say("phonelook", "Your phone looks at the screen", Phase.Running); _lookedAt = DateTime.UtcNow; } return null;
                case "key": return Screens.Press(Hub.Str(b, "what") ?? "") ? null : "Unknown";
                default: return "Unknown";
            }
        }
    }
}

/// <summary>A picture of the main display, and the handful of keys that steer a presentation.</summary>
static partial class Screens
{
    static readonly Dictionary<string, ushort> Keys = new() { ["next"] = 0x27, ["prev"] = 0x25, ["start"] = 0x74, ["end"] = 0x1B, ["black"] = 0x42 };
    public static bool Press(string what)
    {
        if (!Keys.TryGetValue(what, out ushort k)) return false; if (Environment.GetEnvironmentVariable("FINISHBELL_TEST") == "1") { Log.Write("key: " + what); return true; } keybd_event((byte)k, 0, what is "next" or "prev" ? 1u : 0, 0); keybd_event((byte)k, 0, (what is "next" or "prev" ? 1u : 0) | 2, 0); return true;
    }
    public static byte[]? Take()
    {
        nint screen = GetDC(0), mem = 0, bmp = 0, old = 0; try
        {
            int w = GetSystemMetrics(0), h = GetSystemMetrics(1); if (w <= 0 || h <= 0) return null; double k = Math.Min(1, 1600d / w); int tw = Math.Max(1, (int)(w * k)), th = Math.Max(1, (int)(h * k)); mem = CreateCompatibleDC(screen); var info = new BITMAPINFOHEADER { Size = 40, Width = tw, Height = -th, Planes = 1, Bits = 32 }; bmp = CreateDIBSection(mem, ref info, 0, out nint bits, 0, 0); if (bmp == 0) return null; old = SelectObject(mem, bmp);
            SetStretchBltMode(mem, 4); SetBrushOrgEx(mem, 0, 0, 0); if (!StretchBlt(mem, 0, 0, tw, th, screen, 0, 0, w, h, 0x00CC0020)) return null; GdiFlush(); var b = new byte[tw * th * 4]; Marshal.Copy(bits, b, 0, b.Length); return Live.Jpeg(b, (uint)tw, (uint)th);
        }
        finally { if (old != 0) SelectObject(mem, old); if (bmp != 0) DeleteObject(bmp); if (mem != 0) DeleteDC(mem); ReleaseDC(0, screen); }
    }
    [StructLayout(LayoutKind.Sequential)] struct BITMAPINFOHEADER { public uint Size; public int Width, Height; public ushort Planes, Bits; public uint Compression, Image; public int X, Y; public uint Used, Important; }
    [DllImport("user32.dll")] static extern nint GetDC(nint w); [DllImport("user32.dll")] static extern int ReleaseDC(nint w, nint dc); [DllImport("user32.dll")] static extern int GetSystemMetrics(int i); [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, nint extra);
    [DllImport("gdi32.dll")] static extern nint CreateCompatibleDC(nint dc); [DllImport("gdi32.dll")] static extern nint CreateDIBSection(nint dc, ref BITMAPINFOHEADER i, uint use, out nint bits, nint section, uint offset); [DllImport("gdi32.dll")] static extern nint SelectObject(nint dc, nint o); [DllImport("gdi32.dll")] static extern bool DeleteObject(nint o); [DllImport("gdi32.dll")] static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] static extern int SetStretchBltMode(nint dc, int mode); [DllImport("gdi32.dll")] static extern bool SetBrushOrgEx(nint dc, int x, int y, nint old); [DllImport("gdi32.dll")] static extern bool StretchBlt(nint to, int x, int y, int w, int h, nint from, int fx, int fy, int fw, int fh, uint rop); [DllImport("gdi32.dll")] static extern bool GdiFlush();
}
