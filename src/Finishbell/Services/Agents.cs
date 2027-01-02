using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Finishbell.Island;

namespace Finishbell.Services;

/// <summary>Turns hook events from coding agents into sessions, and permission requests into cards.</summary>
sealed partial class Agents(Hub hub, Settings set, Func<bool> hidden)
{
    [System.Text.RegularExpressions.GeneratedRegex(@"\b(usage|quota|rate|session|weekly|plan)\b[^.]{0,30}\b(limit|exceeded|exhausted)\b|\blimit (reached|resets)\b|\bout of (credits|quota)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase)] private static partial System.Text.RegularExpressions.Regex AtLimit();
    static readonly JsonSerializerOptions Pretty = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, TypeInfoResolver = Json.Default };
    const int MaxCommand = 24000, MaxFileText = 6000;

    /// <returns>The hook's reply, or null for "no opinion", which leaves the agent's own prompt in charge.</returns>
    public async Task<JsonObject?> Hook(JsonObject env, CancellationToken gone)
    {
        string agent = Hub.Str(env, "agent") ?? "claude"; if (env["event"] is not JsonObject ev) return null;
        if (Dialects.Translate(agent, Hub.Str(env, "name") ?? "", ev) is not { } said) return null; (agent, ev) = said;
        string name = Hub.Str(ev, "hook_event_name") ?? "", id = Hub.Str(ev, "session_id") ?? ""; if (id.Length == 0) return null;
        var asked = new TaskCompletionSource<Request?>(TaskCreationOptions.RunContinuationsAsynchronously);
        hub.Post(() => { try { asked.TrySetResult(Apply(agent, name, id, ev, env)); } catch (Exception e) { Log.Write("hook: " + e); asked.TrySetResult(null); } });
        var q = await asked.Task; if (q == null) return null;

        JsonObject? answer = null;
        using (gone.Register(() => q.Answer.TrySetResult(null)))
        {
            // The agent gives up on us after ten minutes. Someone who has begun to type gets nearly all of that.
            for (var end = q.Asked.AddSeconds(570); !q.Answer.Task.IsCompleted;)
            {
                var left0 = (q.Expires < end ? q.Expires : end) - DateTime.UtcNow; if (left0 <= TimeSpan.Zero) { q.Answer.TrySetResult(null); break; }
                await Task.WhenAny(q.Answer.Task, Task.Delay(left0));
            }
            answer = q.Answer.Task.Result;
        }
        bool left = gone.IsCancellationRequested;
        hub.Post(() =>
        {
            hub.Requests.Remove(q);
            q.Session.State = answer != null || left ? AgentState.Working : AgentState.Waiting;
            q.Session.Doing = answer != null || left ? "" : "Waiting for you";
            hub.Touch();
        });
        return left ? null : answer;
    }

    Request? Apply(string agent, string name, string id, JsonObject ev, JsonObject env)
    {
        if (name == "SessionEnd") { Drop(id, null); hub.Sessions.Remove(id); hub.Touch(); return null; }
        if (!hub.Sessions.TryGetValue(id, out var s)) hub.Sessions[id] = s = new Session { Id = id, Agent = agent };
        s.Updated = DateTime.UtcNow; s.On = Hub.Str(env, "on") ?? s.On; s.Cwd = Hub.Str(ev, "cwd") ?? s.Cwd; s.Model = Hub.Str(ev, "model") ?? s.Model;
        WindowFinder.Locate(s, env); if (agent == "codex" && Hub.Str(ev, "transcript_path") is { } log && ev["agent_id"] == null) s.Log = log;
        string tool = Hub.Str(ev, "tool_name") ?? ""; var input = ev["tool_input"] as JsonObject;
        bool sub = ev["agent_id"] != null; if (name is "UserPromptSubmit" or "PreToolUse") Active?.Invoke(id);
        switch (name)
        {
            case "UserPromptSubmit":
                s.Title = Hub.Clip(FirstLine(Hub.Str(ev, "prompt")), 120) ?? s.Title; s.State = AgentState.Working; s.Doing = ""; s.Last = ""; s.Seen = true; s.Behind = false; s.TurnStarted = DateTime.UtcNow; break;
            case "Thinking":
                if (s.State != AgentState.Working) { s.TurnStarted = DateTime.UtcNow; s.Last = ""; s.Seen = true; } s.State = AgentState.Working; s.Doing = "Thinking"; s.Title = Hub.Clip(FirstLine(Hub.Str(ev, "prompt")), 120) ?? s.Title; break;
            case "Said": s.Last = Hub.Clip(FirstLine(Hub.Str(ev, "last_assistant_message")), 160) ?? s.Last; break;
            case "PreToolUse":
                if (sub && s.State == AgentState.Idle) s.Behind = true; // a helper that goes on after its conversation was stopped
                if (s.State != AgentState.Working) { if (s.State != AgentState.Waiting) s.TurnStarted = DateTime.UtcNow; s.State = AgentState.Working; }
                s.Doing = Doing(tool, input); s.Seen = true; if (tool == "AskUserQuestion") { s.State = AgentState.Waiting; if (!Dialects.Answers(agent)) Needs?.Invoke(s); } break;
            case "PostToolUse" or "PostToolUseFailure":
                // A finished tool means its question was answered somewhere else, for example in the desktop app.
                Drop(id, tool); s.State = hub.Requests.Any(r => r.Session.Id == id) ? AgentState.Waiting : AgentState.Working; break;
            case "Notification":
                if (Hub.Str(ev, "notification_type") is "permission_prompt" or "elicitation_dialog" or "agent_needs_input" && !hub.Requests.Any(r => r.Session.Id == id))
                { if (s.State != AgentState.Waiting && !Dialects.Answers(agent)) Needs?.Invoke(s); if (s.State != AgentState.Waiting || s.Doing.Length == 0) s.Doing = Hub.Clip(Hub.Str(ev, "message"), 120) ?? "Waiting for you"; s.State = AgentState.Waiting; }
                break;
            case "Stop":
                Drop(id, null); s.Last = Hub.Clip(FirstLine(Hub.Str(ev, "last_assistant_message")), 160) ?? s.Last; bool told = s.State == AgentState.Done; // two connections can report the same end
                if (ev["background_tasks"] is JsonArray { Count: > 0 } bg) { s.State = AgentState.Working; s.Behind = true; s.Doing = "Waiting for " + (Hub.Clip(Hub.Str(bg[0], "description"), 60) ?? "a background task"); break; }
                s.State = AgentState.Done; s.Doing = ""; s.Seen = InFront(s);
                if (!s.Seen && !told) hub.Say("agents", $"{s.Project} is ready", Phase.Done);
                break;
            case "StopFailure":
                Drop(id, null); told = s.State == AgentState.Failed; s.State = AgentState.Failed; s.Seen = InFront(s); s.Last = Hub.Str(ev, "error") == "rate_limit" ? "Hit the usage limit" : Hub.Clip(FirstLine(Hub.Str(ev, "last_assistant_message")), 160) ?? "Stopped with an error";
                if (!s.Seen && !told) hub.Say("agents", $"{s.Project} stopped", Phase.Failed); if (s.Last == "Hit the usage limit" || AtLimit().IsMatch(s.Last)) Limited?.Invoke(s, null);
                break;
            case "Interrupt": Drop(id, null); s.State = AgentState.Idle; s.Doing = ""; break;
            case "SessionStart": if (s.State != AgentState.Working) s.State = AgentState.Idle; break;
            case "PermissionRequest": return Ask(s, tool, input ?? [], ev);
        }
        if (!sub && agent == "codex" && name is "Stop" or "PostToolUse" && Hub.Str(ev, "transcript_path") is { } tp) _ = Task.Run(() => CodexLimits(tp));
        hub.Touch(); return null;
    }

    void Drop(string session, string? tool)
    {
        foreach (var r in hub.Requests.Where(r => r.Session.Id == session && (tool == null || r.Tool == tool)).ToList()) { hub.Requests.Remove(r); r.Answer.TrySetResult(null); }
    }

    Request? Ask(Session s, string tool, JsonObject input, JsonObject ev)
    {
        string? own = OwnCard(tool, input); s.State = AgentState.Waiting; s.Doing = own ?? "Asking: " + Doing(tool, input); hub.Touch();
        // If the island cannot be seen, or the person is already looking at the agent, its own prompt is the better place.
        // A desktop app is different: its window holds many sessions, and the one asking may not be the one on screen.
        // With nobody at the PC and answers coming from the phone, neither matters.
        bool remote = Remote(); if (hidden() && !remote) { Needs?.Invoke(s); return null; } if (!remote && !set.AskWhenAgentFocused && !s.Desktop && InFront(s)) return null;
        if (own != null) { Needs?.Invoke(s); return null; }
        var q = new Request { Id = Guid.NewGuid().ToString("n"), Session = s, Tool = tool, Cwd = Hub.Str(input, "directory") is { Length: > 0 } d ? Path.Combine(s.Cwd, d) : s.Cwd, Expires = DateTime.UtcNow.AddSeconds(remote ? 540 : set.WaitSeconds), Remote = remote };
        if (tool == "AskUserQuestion")
        {
            // The others keep their questions to themselves: Qwen Code only takes an answer in its own window, OpenCode 2 has no way in for a plugin.
            if (s.Agent is not ("claude" or "kilo" or "opencode") || input["questions"] is not JsonArray { Count: > 0 } qs || qs.Any(x => x is not JsonObject || x["options"] is JsonArray { Count: > 5 })) { Needs?.Invoke(s); return null; }
            q.Questions = (JsonObject)input.DeepClone(); q.Verb = "ask you something";
        }
        else if (!Describe(q, tool, input)) return null;
        if (set.ExplainRisk && q.Questions == null && Risk.Of(tool, input, q.Cwd) is { } risk) q.Risk = risk with { Line = View.Reveal(risk.Line) };
        hub.Requests.Add(q); hub.Touch(); Raise?.Invoke(q); return q;
    }
    public Func<bool> Remote = () => false;
    /// <summary>A session stopped at its usage limit, and when that ends if the agent said so.</summary>
    public event Action<Session, DateTime?>? Limited; public event Action<string>? Active;
    public event Action<Request>? Raise;
    /// <summary>An agent waits for an answer that can only be given in its own window.</summary>
    public event Action<Session>? Needs;

    /// <summary>
    /// Some tools put up a card with choices of its own: which apps, for how long, which folder. An answer from here does not close that card,
    /// it only looks as if it did, so these are never offered an Allow. The agent's side marks them "requiresUserInteraction", but a hook is not told,
    /// hence the names: everything an MCP server calls request_…, and the few that are called something else. A wrong guess only costs a button.
    /// </summary>
    static string? OwnCard(string tool, JsonObject input)
    {
        // Approving a plan also picks how the agent may act afterwards.
        if (tool == "ExitPlanMode") return "Plan ready to review"; if (tool.Split("__") is not ["mcp", _, ..] p) return null;
        string leaf = p[^1].StartsWith("computer_request_", StringComparison.Ordinal) ? p[^1][9..] : p[^1]; if (!leaf.StartsWith("request_", StringComparison.Ordinal) && !(p[1] == "ccd_directory" && leaf == "change_directory")) return null;
        string what = leaf switch
        {
            "request_full_control" => "Wants to control your whole screen",
            "request_access" when input["apps"] is JsonArray { Count: > 0 } apps && apps.Select(Name).Where(x => x.Length > 0).ToList() is { Count: > 0 } names => "Wants to use " + string.Join(", ", names.Take(2)) + (names.Count > 2 ? $" and {names.Count - 2} more" : ""),
            "request_directory" or "change_directory" => "Wants to use a folder", _ => "Wants your permission",
        };
        return View.Reveal(Hub.Clip(what, 80)!);
        static string Name(JsonNode? n) => n is JsonValue v && v.TryGetValue(out string? s) ? s.Replace('\n', ' ') : Hub.Str(n, "displayName") ?? Hub.Str(n, "name") ?? "";
    }

    static bool Describe(Request q, string tool, JsonObject input)
    {
        string? S(string k) => Hub.Str(input, k);
        string file = S("file_path") ?? S("notebook_path") ?? "", leaf = file.Length > 0 ? Path.GetFileName(file) : "a file"; string body;
        switch (tool)
        {
            case "Bash" or "PowerShell" or "Monitor" when S("command") is { } c:
                if (c.Length > MaxCommand) return false; // too long to read here; let the agent show it
                q.Verb = "run a command"; body = c; q.Reason = Hub.Clip(S("description")?.Replace('\n', ' '), 90) ?? ""; break;
            case "Edit": q.Verb = $"edit {leaf}"; body = $"{file}\n\n{Mark('-', S("old_string"))}\n{Mark('+', S("new_string"))}"; break;
            case "Write": q.Verb = $"write {leaf}"; body = $"{file}\n\n{Cut(S("content") ?? "")}"; break;
            case "apply_patch" when S("command") is { } p: if (p.Length > MaxCommand) return false; q.Verb = "edit files"; body = p; q.Reason = Hub.Clip(S("description"), 90) ?? ""; break;
            case "WebFetch": q.Verb = "open a web page"; body = S("url") ?? ""; break;
            case "WebSearch": q.Verb = "search the web"; body = S("query") ?? ""; break;
            default:
                var parts = tool.Split("__"); q.Verb = parts is ["mcp", _, ..] ? $"use {parts[^1]} ({parts[1]})" : $"use {tool}";
                body = input.Count == 0 ? "It gave no details." : input.ToJsonString(Pretty); if (body.Length > MaxCommand) return false; break;
        }
        q.Verb = Hub.Clip(View.Reveal(q.Verb), 44)!; q.Body = View.Reveal(body); q.Cwd = View.Reveal(q.Cwd); q.Reason = View.Reveal(q.Reason);
        return q.Body.Length > 0;
    }

    static string Cut(string s) => s.Length <= MaxFileText ? s : s[..MaxFileText] + $"\n\n[{s.Length - MaxFileText:N0} more characters not shown]";
    static string Mark(char m, string? s) => string.Join('\n', Cut(s ?? "").Split('\n').Select(l => $"{m} {l}"));
    static string? FirstLine(string? s) => s?.Split('\n').Select(l => l.Trim(' ', '#', '*', '\r')).FirstOrDefault(l => l.Length > 0)?.Replace("**", "").Replace("`", "");

    static string Doing(string tool, JsonObject? i)
    {
        string? S(string k) => Hub.Str(i, k); string F() => Path.GetFileName(S("file_path") ?? S("path") ?? S("notebook_path") ?? "file");
        return Hub.Clip(tool switch
        {
            "Bash" or "PowerShell" => S("description") ?? "Running " + (FirstLine(S("command")) ?? "a command"),
            "Read" => "Reading " + F(), "Edit" or "MultiEdit" or "NotebookEdit" => "Editing " + F(), "Write" => "Writing " + F(), "apply_patch" => "Editing files",
            "Grep" or "Glob" => "Searching the code", "WebSearch" => "Searching the web", "WebFetch" => "Reading a web page", "Agent" or "Task" => "Running a helper: " + (S("description") ?? ""),
            "AskUserQuestion" => "Has a question", "ExitPlanMode" => "Plan ready to review", "TodoWrite" or "TaskCreate" or "TaskUpdate" or "update_plan" => "Planning",
            _ => tool.StartsWith("mcp__") ? "Using " + tool.Split("__")[^1].Replace('_', ' ') : "Using " + tool,
        }, 90) ?? "";
    }

    static bool InFront(Session s) => s.Window != 0 && Win.GetForegroundWindow() == s.Window;

    // ---- answers ----

    static JsonObject Decision(JsonObject d) => new() { ["hookSpecificOutput"] = new JsonObject { ["hookEventName"] = "PermissionRequest", ["decision"] = d } };
    public static JsonObject Allow() => Decision(new() { ["behavior"] = "allow" });
    public static JsonObject Deny(Session s) => Decision(new() { ["behavior"] = "deny", ["message"] = "The user denied this from Finishbell. Do not retry it; ask what they would prefer." });
    public static JsonObject Answered(Request q)
    {
        var input = (JsonObject)q.Questions!.DeepClone(); var a = new JsonObject(); foreach (var (k, v) in q.Answers) a[k] = q.Session.Agent == "claude" ? string.Join(", ", v) : new JsonArray([.. v.Select(x => (JsonNode)x)]); input["answers"] = a;
        return Decision(new() { ["behavior"] = "allow", ["updatedInput"] = input });
    }

    // ---- usage ----

    static string Window(double minutes) => minutes >= 9000 ? "Week" : minutes >= 1400 ? "Day" : $"{Math.Round(minutes / 60)}h";

    /// <summary>Codex writes its limits into the session transcript; only the newest entry matters.</summary>
    public void CodexLimits(string path)
    {
        try
        {
            using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            f.Seek(-Math.Min(f.Length, 400_000), SeekOrigin.End); var text = new StreamReader(f, Encoding.UTF8).ReadToEnd();
            int at = text.LastIndexOf("\"rate_limits\":{", StringComparison.Ordinal); if (at < 0) return;
            int a = text.LastIndexOf('\n', at) + 1, b = text.IndexOf('\n', at); if (b < 0) return;
            if (JsonNode.Parse(text[a..b])?["payload"]?["rate_limits"] is not JsonObject r) return;
            var l = new List<Limit>();
            foreach (var k in new[] { "primary", "secondary" })
                if (r[k] is JsonObject w && Hub.Num(w, "used_percent") is { } used)
                    l.Add(new Limit { Used = used, Label = Window(Hub.Num(w, "window_minutes") ?? (k == "primary" ? 300 : 10080)), Resets = Hub.Num(w, "resets_at") is { } t ? DateTime.UnixEpoch.AddSeconds(t) : DateTime.UtcNow.AddSeconds(Hub.Num(w, "resets_in_seconds") ?? 3600) });
            if (l.Count > 0) hub.Post(() => { hub.Limits["codex"] = l; hub.Touch(); });
        }
        catch (Exception e) { Log.Write("codex limits: " + e.Message); }
    }

    /// <summary>
    /// Claude Code runs no hook when somebody presses Stop or Esc, so a conversation that was called off would look busy until it is used again.
    /// It does keep a small file for every conversation that is open, which says "idle" a moment later. Once a second.
    /// </summary>
    public void ClaudeStops()
    {
        var l = hub.Sessions.Values.Where(s => s.Agent == "claude" && !s.Behind && s.State is AgentState.Working or AgentState.Waiting && DateTime.UtcNow - s.TurnStarted > TimeSpan.FromSeconds(1.5)).Select(s => (s, s.TurnStarted)).ToList(); // at the very beginning the file may still be about the time before
        if (l.Count == 0 || _reading) return; _reading = true;
        _ = Task.Run(() =>
        {
            var idle = new HashSet<string>();
            try
            {
                var dir = new DirectoryInfo(Path.Combine(Connect.ClaudeHome, "sessions"));
                if (dir.Exists) foreach (var f in dir.EnumerateFiles("*.json"))
                    try { using var r = new FileStream(f.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); if (JsonNode.Parse(r) is { } o && Hub.Str(o, "status") == "idle" && Hub.Str(o, "sessionId") is { } id) idle.Add(id); }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { } // being written right now
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write("claude sessions: " + e.Message); }
            hub.Post(() =>
            {
                _reading = false;
                foreach (var (s, began) in l)
                {
                    if (!idle.Contains(s.Id) || s.Behind || s.TurnStarted != began || s.State is not (AgentState.Working or AgentState.Waiting)) continue;
                    Drop(s.Id, null); s.State = AgentState.Idle; s.Doing = ""; hub.Touch();
                }
            });
        });
    }
    bool _reading;

    /// <summary>
    /// Codex runs no hook when it stops at its usage limit; only its own log says so. The end of a turn carries the error there, and
    /// the last count before it says when the limit is over.
    /// </summary>
    public void CodexStops()
    {
        foreach (var s in hub.Sessions.Values.Where(s => s.Agent == "codex" && s.Log.Length > 0 && s.State == AgentState.Working).ToList())
        {
            string path = s.Log; var began = s.TurnStarted;
            _ = Task.Run(() =>
            {
                try
                {
                    var i = new FileInfo(path); if (!i.Exists || i.LastWriteTimeUtc < began) return; using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); f.Seek(-Math.Min(f.Length, 200_000), SeekOrigin.End);
                    DateTime? resets = null; bool hit = false;
                    foreach (var l in new StreamReader(f, Encoding.UTF8).ReadToEnd().Split('\n'))
                    {
                        bool count = l.Contains("\"token_count\"", StringComparison.Ordinal), over = l.Contains("\"task_complete\"", StringComparison.Ordinal) || l.Contains("\"turn_complete\"", StringComparison.Ordinal), start = l.Contains("\"task_started\"", StringComparison.Ordinal) || l.Contains("\"turn_started\"", StringComparison.Ordinal); if (!count && !over && !start) continue;
                        JsonNode? p; try { p = JsonNode.Parse(l)?["payload"]; } catch (JsonException) { continue; } string kind = Hub.Str(p, "type") ?? "";
                        if (kind is "task_started" or "turn_started") hit = false; else if (kind is "task_complete" or "turn_complete") hit = Hub.Str(p?["error"], "codex_error_info") == "usage_limit_exceeded";
                        else if (kind == "token_count" && p?["rate_limits"] is JsonObject r) resets = new[] { "primary", "secondary" }.Select(k => r[k]).Where(w => Hub.Num(w, "used_percent") >= 99).Select(w => Hub.Num(w, "resets_at")).Where(t => t != null).Select(t => (DateTime?)DateTime.UnixEpoch.AddSeconds(t!.Value)).Max();
                    }
                    if (hit) hub.Post(() => { if (s.State != AgentState.Working || s.TurnStarted != began) return; s.State = AgentState.Failed; s.Doing = ""; s.Last = "Hit the usage limit"; s.Seen = InFront(s); if (!s.Seen) hub.Say("agents", $"{s.Project} stopped", Phase.Failed); Limited?.Invoke(s, resets); hub.Touch(); });
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write("codex log: " + e.Message); }
            });
        }
    }

    /// <summary>The newest Codex transcript, so limits show before the first event arrives.</summary>
    public void CodexLimitsFromDisk()
    {
        try
        {
            var dir = Path.Combine(Connect.CodexHome, "sessions"); if (!Directory.Exists(dir)) return;
            var f = new DirectoryInfo(dir).EnumerateFiles("*.jsonl", SearchOption.AllDirectories).Where(x => x.LastWriteTimeUtc > DateTime.UtcNow.AddDays(-7)).MaxBy(x => x.LastWriteTimeUtc);
            if (f != null) CodexLimits(f.FullName);
        }
        catch { }
    }

    public void ClaudeStatus(JsonObject st)
    {
        if (st["rate_limits"] is not JsonObject r) return; var l = new List<Limit>();
        foreach (var (k, label) in new[] { ("five_hour", "5h"), ("seven_day", "Week"), ("spend_limit", "Spend") })
            if (r[k] is JsonObject w && Hub.Num(w, "used_percentage") is { } u) l.Add(new Limit { Label = label, Used = u, Resets = DateTime.UnixEpoch.AddSeconds(Hub.Num(w, "resets_at") ?? 0) });
        if (l.Count > 0) hub.Post(() => { hub.Limits["claude"] = [.. l.Take(2)]; hub.Touch(); });
    }

    public void DropStaleLimits() { foreach (var k in hub.Limits.Keys.ToList()) { hub.Limits[k].RemoveAll(l => l.Resets < DateTime.UtcNow); if (hub.Limits[k].Count == 0) hub.Limits.Remove(k); } }
}

/// <summary>Finds and raises the window an agent, job or player lives in.</summary>
static class WindowFinder
{
    static readonly string[] Shells = ["explorer", "svchost", "services", "winlogon", "sihost"];

    public static void Locate(Session s, JsonObject env)
    {
        if (s.Window != 0 && Win.IsWindow(s.Window)) return;
        var (w, pid, host) = Find(env, s.Agent); s.Window = w; s.Pid = pid; s.Host = host; s.Desktop = host is "claude" or "codex" or "chatgpt" or "t3code" or "t3 code" or "orca" || Hub.Str(env, "entry") is "claude-desktop";
    }

    /// <param name="env">"chain": the helper's ancestors as [pid, name], nearest first; "console": its terminal window.</param>
    public static (nint Window, uint Pid, string Host) Find(JsonObject env, string agent)
    {
        uint pid = 0; nint win = 0; string host = "";
        if (Hub.Num(env, "console") is { } c && c != 0 && Usable((nint)c)) win = (nint)c;
        if (env["chain"] is JsonArray a)
        {
            var chain = a.OfType<JsonArray>().Where(x => x.Count == 2).Select(x => ((uint)x[0]!.GetValue<double>(), x[1]!.GetValue<string>())).ToList();
            foreach (var (p, n) in chain) if (pid == 0 && (n.Equals(agent, StringComparison.OrdinalIgnoreCase) || n is "node" or "bun" or "agy")) pid = p;
            if (win == 0) foreach (var (p, n) in chain)
            {
                if (Shells.Contains(n, StringComparer.OrdinalIgnoreCase)) break;
                if (OfProcess(p) is var h && h != 0) { win = h; host = n.ToLowerInvariant(); break; }
            }
        }
        return (win, pid, host);
    }

    static bool Usable(nint h) => Win.IsWindow(h) && Win.IsWindowVisible(h) && Win.ClassName(h) != "PseudoConsoleWindow";

    static nint OfProcess(uint pid)
    {
        nint found = 0;
        Win.EnumWindows((h, _) => { Win.GetWindowThreadProcessId(h, out uint p); if (p == pid && Usable(h) && Win.GetWindow(h, 4) == 0 && Win.WindowText(h).Length > 0 && (Win.GetWindowLongPtrW(h, -20) & 0x80) == 0) { found = h; return false; } return true; }, 0);
        return found;
    }

    public static nint ByName(string part)
    {
        nint found = 0;
        Win.EnumWindows((h, _) =>
        {
            if (!Usable(h) || Win.GetWindow(h, 4) != 0 || Win.WindowText(h).Length == 0 || (Win.GetWindowLongPtrW(h, -20) & 0x80) != 0) return true;
            Win.GetWindowThreadProcessId(h, out uint p); if (Path.GetFileNameWithoutExtension(Win.ProcessPath(p)).Contains(part, StringComparison.OrdinalIgnoreCase)) { found = h; return false; } return true;
        }, 0);
        return found;
    }
}
