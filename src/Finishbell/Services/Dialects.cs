using System.Text.Json;
using System.Text.Json.Nodes;

namespace Finishbell.Services;

/// <summary>
/// Every coding agent reports the same few moments in its own words: a prompt, a tool, a question, the end of a turn.
/// This turns them all into Claude Code's, so the rest of the app knows one language only.
/// </summary>
static class Dialects
{
    /// <summary>Agents whose own rules let the island answer. The others say what they are doing, and ask in their own window.</summary>
    public static bool Answers(string agent) => agent is "claude" or "codex" or "kilo" or "opencode" or "qwen";

    static readonly Dictionary<string, string> Events = new(StringComparer.OrdinalIgnoreCase)
    {
        ["beforeSubmitPrompt"] = "UserPromptSubmit", ["userPromptSubmitted"] = "UserPromptSubmit", ["BeforeAgent"] = "UserPromptSubmit", ["PreInvocation"] = "UserPromptSubmit", ["UserPromptSubmit"] = "UserPromptSubmit",
        ["PreToolUse"] = "PreToolUse", ["BeforeTool"] = "PreToolUse", ["PostToolUse"] = "PostToolUse", ["AfterTool"] = "PostToolUse", ["PostToolUseFailure"] = "PostToolUseFailure",
        ["Stop"] = "Stop", ["agentStop"] = "Stop", ["AfterAgent"] = "Stop", ["errorOccurred"] = "StopFailure", ["StopFailure"] = "StopFailure", ["Interrupt"] = "Interrupt", ["afterAgentResponse"] = "Said",
        ["SessionStart"] = "SessionStart", ["SessionEnd"] = "SessionEnd", ["Notification"] = "Notification", ["PermissionRequest"] = "PermissionRequest",
    };
    static readonly Dictionary<string, string> Tools = new(StringComparer.OrdinalIgnoreCase)
    {
        ["shell"] = "Bash", ["bash"] = "Bash", ["run_shell_command"] = "Bash", ["run_command"] = "Bash", ["run_terminal_cmd"] = "Bash", ["execute"] = "Bash", ["powershell"] = "PowerShell",
        ["read"] = "Read", ["read_file"] = "Read", ["read_many_files"] = "Read", ["view"] = "Read", ["view_file"] = "Read", ["write"] = "Write", ["write_file"] = "Write", ["create"] = "Write",
        ["edit"] = "Edit", ["edit_file"] = "Edit", ["replace"] = "Edit", ["multiedit"] = "Edit", ["str_replace"] = "Edit", ["ApplyPatch"] = "apply_patch", ["apply_patch"] = "apply_patch",
        ["grep"] = "Grep", ["grep_search"] = "Grep", ["search_file_content"] = "Grep", ["rg"] = "Grep", ["glob"] = "Glob", ["list_directory"] = "Glob", ["ls"] = "Glob",
        ["web_fetch"] = "WebFetch", ["webfetch"] = "WebFetch", ["FetchUrl"] = "WebFetch", ["google_web_search"] = "WebSearch", ["search_web"] = "WebSearch", ["web_search"] = "WebSearch", ["websearch"] = "WebSearch",
        ["task"] = "Task", ["agent"] = "Task", ["invoke_subagent"] = "Task", ["ask_user"] = "AskUserQuestion", ["AskUser"] = "AskUserQuestion", ["ask_question"] = "AskUserQuestion", ["ask_user_question"] = "AskUserQuestion",
        ["todowrite"] = "TodoWrite", ["todo_write"] = "TodoWrite", ["write_todos"] = "TodoWrite", ["exit_plan_mode"] = "ExitPlanMode",
    };

    /// <param name="given">The event's name where the agent leaves it out of the message.</param>
    /// <returns>The event as Claude Code would have told it, or null when there is nothing to show.</returns>
    public static (string Agent, JsonObject Event)? Translate(string agent, string given, JsonObject ev)
    {
        // Cursor also runs the hooks people set up for Claude Code, and signs them with its version.
        if (agent == "claude" && ev["cursor_version"] != null) agent = "cursor";
        if (agent is "claude" or "codex" or "kilo" or "opencode") return (agent, ev); // already speak it
        string? S(params string[] names) { foreach (var n in names) if (Hub.Str(ev, n) is { Length: > 0 } v) return v; return null; }
        if (!Events.TryGetValue(S("hook_event_name", "hookEventName") ?? given, out var name)) return null;
        string? id = S("conversation_id", "conversationId", "session_id", "sessionId"), root = S("rootConversationId"); bool helper = root != null && root != id;
        if (helper) { if (name is not "PreToolUse") return null; id = root; } if (id == null || name == "PermissionRequest" && !Answers(agent)) return null;

        var o = new JsonObject { ["session_id"] = id, ["cwd"] = Folder(S("cwd") ?? First(ev["workspace_roots"]) ?? First(ev["workspacePaths"])), ["model"] = S("model", "modelName") };
        string Say(string? s) => s ?? "";
        switch (name)
        {
            case "UserPromptSubmit":
                o["prompt"] = Say(S("prompt", "lastUserInput"));
                if (agent == "antigravity") name = "Thinking"; break; // comes before every model call, not only before the first
            case "PreToolUse" or "PostToolUse" or "PostToolUseFailure" or "PermissionRequest":
                var call = ev["toolCall"] as JsonObject; string tool = S("tool_name", "toolName") ?? Hub.Str(call, "name") ?? "";
                o["tool_name"] = Tool(tool); o["tool_input"] = Input(ev["tool_input"] ?? ev["toolArgs"] ?? call?["args"]); break;
            case "Notification":
                string kind = S("notification_type", "notificationType") ?? ""; o["notification_type"] = kind == "ToolPermission" ? "permission_prompt" : kind; o["message"] = Say(S("message")); break;
            case "Said": o["last_assistant_message"] = Say(S("text")); break;
            case "Stop":
                o["last_assistant_message"] = S("last_assistant_message", "prompt_response", "error");
                string how = S("status", "terminationReason") ?? ""; if (how is "aborted" or "USER_CANCELED") name = "Interrupt"; else if (how is "error" or "ERROR" or "MAX_TOKEN_BUDGET_EXCEEDED") name = "StopFailure";
                if (ev["background_tasks"] is JsonArray b) o["background_tasks"] = b.DeepClone(); else if (name == "Stop" && ev["fullyIdle"] is JsonValue f && f.TryGetValue(out bool idle) && !idle) o["background_tasks"] = new JsonArray(new JsonObject());
                break;
            case "StopFailure":
                if (ev["recoverable"] is JsonValue r && r.TryGetValue(out bool again) && again) return null; // it tries again by itself
                o["last_assistant_message"] = S("last_assistant_message") ?? Hub.Str(ev["error"], "message") ?? S("error"); break;
        }
        o["hook_event_name"] = name; return (agent, o);
    }

    static string? First(JsonNode? list) => list is JsonArray { Count: > 0 } a && a[0] is JsonValue v && v.TryGetValue(out string? s) ? s : null;
    /// <summary>Some editors write D:\work as /d:/work.</summary>
    static string? Folder(string? s) => s is ['/', _, ':', ..] ? s[1..].Replace('/', '\\') : s;

    static string Tool(string t)
    {
        if (t.StartsWith("mcp__", StringComparison.Ordinal)) return t; if (t.StartsWith("MCP:", StringComparison.Ordinal)) return "mcp__tool__" + t[4..].Trim();
        if (t.Split("___") is [{ Length: > 0 } server, { Length: > 0 } leaf]) return $"mcp__{server}__{leaf}"; return Tools.GetValueOrDefault(t, t);
    }

    /// <summary>The same facts under the names the cards look for. Nothing is left out, so a card never shows less than what was asked.</summary>
    static JsonObject Input(JsonNode? n)
    {
        if (n is JsonValue v && v.TryGetValue(out string? text)) try { n = JsonNode.Parse(text); } catch (JsonException) { return new() { ["input"] = text }; }
        if (n is not JsonObject o) return []; var r = (JsonObject)o.DeepClone();
        void Also(string want, params string[] names) { if (r[want] == null) foreach (var k in names) if (Hub.Str(r, k) is { Length: > 0 } s) { r[want] = s; return; } }
        Also("command", "CommandLine", "commandLine", "Command"); Also("file_path", "path", "Path", "absolute_path", "filePath", "AbsolutePath", "TargetFile"); Also("query", "Query"); Also("url", "Url"); Also("description", "Description");
        return r;
    }
}
