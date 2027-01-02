using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Finishbell.Services;

/// <summary>
/// Opens a coding agent's own conversation again, and lets agents that stop at a usage limit go on once it is over. Claude Code does that by
/// itself, so it is only told apart here and left alone.
/// </summary>
sealed class Resume(Hub hub, Settings set)
{
    static bool Testing => Environment.GetEnvironmentVariable("FINISHBELL_TEST") == "1";
    sealed class Wait { public required Session Session; public DateTime At; public bool Go; }
    readonly Dictionary<string, Wait> _waits = [];
    /// <summary>For tests: what would have been run.</summary>
    public string Last = "";

    /// <summary>The words each agent opens one conversation with, or null where that is not known. The id is checked first: it ends up on a command line.</summary>
    public static string? Command(string agent, string id, string say = "")
    {
        if (!Regex.IsMatch(id, "^[A-Za-z0-9][A-Za-z0-9_-]{5,79}$")) return null; string more = say.Length > 0 ? $" \"{say}\"" : "";
        return agent switch
        {
            "claude" => $"claude --resume {id}{more}", "codex" => $"codex resume {id}{more}", "opencode" => $"opencode -s {id}" + (say.Length > 0 ? $" --prompt \"{say}\"" : ""), "gemini" => $"gemini -r {id}" + (say.Length > 0 ? $" -i \"{say}\"" : ""), "qwen" => $"qwen -r {id}" + (say.Length > 0 ? $" -i \"{say}\"" : ""),
            // These open the conversation, but do not say that they take a first message along with it.
            "kilo" when say.Length == 0 => $"kilo -s {id}", "copilot" when say.Length == 0 => $"copilot --resume={id}", "cursor" when say.Length == 0 => $"cursor-agent --resume={id}", "droid" when say.Length == 0 => $"droid --resume {id}", "antigravity" when say.Length == 0 => $"agy --conversation {id}", _ => null,
        };
    }

    public static void Open(Session s, string say = "")
    {
        if (s.On.Length > 0) return; // its folder is not on this PC
        if (s is { Agent: "codex", Desktop: true } && Guid.TryParse(s.Id, out var g)) { Win.ShellExecuteW(0, null, $"codex://threads/{g}", null, null, 1); return; }
        if (s is { Agent: "claude", Desktop: true }) { Win.ShellExecuteW(0, null, "claude://", null, null, 1); return; } // its app has no link to one conversation
        if (Command(s.Agent, s.Id, say) is { } c && Directory.Exists(s.Cwd)) Pickup.Run(c, s.Cwd, "agent"); else if (Directory.Exists(s.Cwd)) Win.ShellExecuteW(0, null, s.Cwd, null, null, 1);
    }

    /// <summary>Claude goes on by itself when the limit ends within a day, as long as its window stays open and the PC does not sleep through it.</summary>
    static bool Alone(Wait w) => w.Session.Agent == "claude" && w.At - DateTime.UtcNow < TimeSpan.FromHours(24);
    /// <summary>Codex, OpenCode, Gemini and Qwen stop for good. Kilo and Copilot try again on their own, so opening a second copy would only get in the way.</summary>
    public static bool Can(Session s) => s.On.Length == 0 && s.Agent is "codex" or "opencode" or "gemini" or "qwen" && !s.Desktop && Command(s.Agent, s.Id, Say) != null;
    /// <summary>Someone goes on by itself soon, which a sleeping PC would miss.</summary>
    public bool Waiting => _waits.Values.Any(w => (w.Go || Alone(w)) && w.At - DateTime.UtcNow < TimeSpan.FromHours(12));

    public void Hit(Session s, DateTime? resets)
    {
        var at = resets ?? hub.Limits.GetValueOrDefault(s.Agent)?.Where(l => l.Used >= 99 && l.Resets > DateTime.UtcNow).Select(l => l.Resets).DefaultIfEmpty().Max() ?? default; if (at <= DateTime.UtcNow || at > DateTime.UtcNow.AddDays(8)) return;
        if (_waits.TryGetValue(s.Id, out var old) && Math.Abs((old.At - at).TotalMinutes) < 5) return; _waits[s.Id] = new() { Session = s, At = at, Go = set.ResumeLimits && Can(s) }; Show();
    }
    /// <summary>Someone went on with it by hand, so there is nothing left to wait for.</summary>
    public void Moved(string id) { if (_waits.Remove(id)) Show(); }

    void Show()
    {
        if (_waits.Count == 0) { hub.Untell("limit"); return; } var first = _waits.Values.MinBy(w => w.At)!; var n = new Notice { Key = "limit", Title = _waits.Count == 1 ? $"{first.Session.AgentName} hit its limit" : $"{_waits.Count} agents hit their limit", Icon = "\uE916", Priority = 62, Dismiss = "Forget it", Gone = _waits.Clear };
        foreach (var w in _waits.Values.OrderBy(w => w.At).Take(5))
        {
            string when = w.At.ToLocalTime().Date == DateTime.Today ? $"{w.At.ToLocalTime():t}" : $"{w.At.ToLocalTime():ddd} {w.At.ToLocalTime():t}"; bool can = Can(w.Session);
            n.Rows.Add(new(w.Session.Id, w.Session.Project, w.Go ? $"Goes on by itself at {when}" : $"Free again at {when}" + (Alone(w) ? ", and Claude goes on by itself" : ""), !can ? "" : w.Go ? "Do not" : "Go on then", !can ? null : () => { w.Go = !w.Go; Show(); }));
        }
        hub.Tell(n);
    }

    public event Action<string, string>? Told;
    public void Tick()
    {
        foreach (var (id, w) in _waits.ToList())
        {
            if (DateTime.UtcNow < w.At.AddSeconds(Testing ? 0 : 45)) continue; _waits.Remove(id); hub.Limits.Remove(w.Session.Agent);
            if (w.Go) { Last = Command(w.Session.Agent, id, Say) ?? ""; if (!Testing) Open(w.Session, Say); Log.Write($"went on after the limit: {w.Session.Agent}"); hub.Say("agents", $"{w.Session.AgentName} goes on", Phase.Done); Told?.Invoke("A coding agent goes on after its limit", $"{w.Session.AgentName} goes on in {w.Session.Project}"); }
            else { hub.Say("agents", $"{w.Session.AgentName} is free again", Phase.Done); Told?.Invoke("A usage limit is over", $"{w.Session.AgentName}’s limit is over"); }
            Show();
        }
    }
    const string Say = "The usage limit is over. Carry on where you stopped.";
}
