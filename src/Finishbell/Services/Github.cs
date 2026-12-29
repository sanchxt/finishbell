using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Finishbell.Services;

/// <summary>
/// After you push, follows what GitHub runs for that commit: builds, tests, and deployments that report back to it.
/// It notices the push in the project folder's own git log and asks GitHub through your own "gh" program, so no password or key
/// is ever seen here. Off until switched on, and silent on the network except while something you pushed is running.
/// </summary>
sealed class Github(Hub hub, Settings set)
{
    sealed class Push { public string Dir = "", Owner = "", Repo = "", Sha = "", Branch = "", Subject = ""; public DateTime At, Next; public bool Shown; public int Misses; }
    readonly HashSet<string> _dirs = new(StringComparer.OrdinalIgnoreCase); readonly Dictionary<string, Push> _live = []; readonly HashSet<string> _seen = []; readonly Lock _lock = new();
    static readonly string Gh = Environment.GetEnvironmentVariable("FINISHBELL_GH") is { Length: > 0 } t ? t : (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';').Append(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "GitHub CLI")).Where(p => p.Trim().Length > 0).Select(p => Path.Combine(p.Trim().Trim('"'), "gh.exe")).FirstOrDefault(File.Exists) ?? "";
    public static bool Found => Gh.Length > 0;

    /// <summary>A folder you or an agent works in. Pushes made from it are noticed whichever program makes them.</summary>
    public void Folder(string dir) { if (dir.Length < 3) return; lock (_lock) if (_dirs.Count < 200) _dirs.Add(dir); }

    public void Start() => new Thread(() =>
    {
        while (true)
        {
            Thread.Sleep(3000); if (!set.Github || !Found) { if (_live.Count > 0) _live.Clear(); continue; }
            try { Pushes(); foreach (var p in _live.Values.ToList()) if (DateTime.UtcNow >= p.Next) Ask(p); } catch (Exception e) { Log.Write("github: " + e.Message); }
        }
    }) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "github" }.Start();

    // ---- noticing a push ----

    void Pushes()
    {
        string[] dirs; lock (_lock) dirs = [.. _dirs];
        foreach (var d in dirs)
        {
            if (GitDir(d) is not { } git) { lock (_lock) _dirs.Remove(d); continue; } string logs = Path.Combine(git, "logs", "refs", "remotes"); if (!Directory.Exists(logs)) continue;
            foreach (var f in new DirectoryInfo(logs).EnumerateFiles("*", SearchOption.AllDirectories).Where(f => DateTime.UtcNow - f.LastWriteTimeUtc < TimeSpan.FromMinutes(10)))
            {
                // "<old> <new> Name <mail> 1798412345 +0530	update by push"
                string last = Last(f.FullName); if (Regex.Match(last, @"^[0-9a-f]{40} ([0-9a-f]{40}) .*> (\d+) [+-]\d{4}\tupdate by push") is not { Success: true } m || !_seen.Add(m.Groups[1].Value)) continue;
                var at = DateTime.UnixEpoch.AddSeconds(long.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture)); if (DateTime.UtcNow - at > TimeSpan.FromMinutes(10)) continue;
                string rel = Path.GetRelativePath(logs, f.FullName).Replace('\\', '/'), remote = rel.Split('/')[0]; if (Address(Path.Combine(git, "config"), remote) is not { } a) continue;
                _live[m.Groups[1].Value] = new Push { Dir = d, Owner = a.Owner, Repo = a.Repo, Sha = m.Groups[1].Value, Branch = rel[(remote.Length + 1)..], At = DateTime.UtcNow, Next = DateTime.UtcNow.AddSeconds(3) };
            }
        }
    }
    static string Last(string f)
    {
        try { using var s = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); s.Position = Math.Max(0, s.Length - 2000); return new StreamReader(s).ReadToEnd().TrimEnd('\n').Split('\n')[^1]; } catch (IOException) { return ""; }
    }
    /// <summary>The folder git keeps its records in, for a normal checkout, a folder inside one, and a worktree.</summary>
    static string? GitDir(string d)
    {
        try
        {
            for (var x = new DirectoryInfo(d); x is { Exists: true }; x = x.Parent)
            {
                string g = Path.Combine(x.FullName, ".git"); if (Directory.Exists(g)) return g; if (!File.Exists(g)) continue;
                string to = Path.GetFullPath(Path.Combine(x.FullName, File.ReadAllText(g).Replace("gitdir:", "").Trim())), common = Path.Combine(to, "commondir"); return File.Exists(common) ? Path.GetFullPath(Path.Combine(to, File.ReadAllText(common).Trim())) : to;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { }
        return null;
    }
    static (string Owner, string Repo)? Address(string config, string remote)
    {
        bool here = false; foreach (var l in File.ReadLines(config))
        {
            var t = l.Trim(); if (t.StartsWith('[')) here = t == $"[remote \"{remote}\"]";
            else if (here && Regex.Match(t, @"^url\s*=\s*(?:https://(?:[^/@]+@)?github\.com/|(?:ssh://)?git@(?:ssh\.)?github\.com(?::\d+)?[:/])([\w.-]+)/([\w.-]+?)(?:\.git)?/?$") is { Success: true } m) return (m.Groups[1].Value, m.Groups[2].Value);
        }
        return null;
    }

    // ---- asking GitHub ----

    const string Query = "query($o:String!,$r:String!,$s:GitObjectID!){repository(owner:$o,name:$r){object(oid:$s){... on Commit{messageHeadline statusCheckRollup{state contexts(first:100){nodes{__typename ... on CheckRun{name status conclusion detailsUrl} ... on StatusContext{context state targetUrl}}}}}}}}";

    void Ask(Push p)
    {
        string id = "gh-" + p.Sha[..12]; var age = DateTime.UtcNow - p.At;
        // Polls gently: often enough to feel live, slower the longer it takes.
        p.Next = DateTime.UtcNow.AddSeconds(Environment.GetEnvironmentVariable("FINISHBELL_GH") is { Length: > 0 } ? 1 : age.TotalMinutes < 10 ? 12 : 30);
        var (ok, text) = Run("api", "graphql", "-f", "query=" + Query, "-f", "o=" + p.Owner, "-f", "r=" + p.Repo, "-f", "s=" + p.Sha); JsonNode? c = null;
        if (ok) try { c = JsonNode.Parse(text)?["data"]?["repository"]?["object"]; } catch (JsonException) { ok = false; }
        if (!ok) { if (++p.Misses >= 5) { _live.Remove(p.Sha); if (p.Shown) hub.Post(() => hub.Forget(id)); Log.Write("github: could not ask about a push"); } return; } p.Misses = 0;
        p.Subject = Hub.Str(c, "messageHeadline") ?? p.Subject;
        if (c?["statusCheckRollup"]?["contexts"]?["nodes"] is not JsonArray { Count: > 0 } all) { if (age > TimeSpan.FromMinutes(2)) _live.Remove(p.Sha); return; } // nothing runs for this project

        int done = 0; string bad = "", link = "", now = "", any = "";
        foreach (var n in all.OfType<JsonObject>())
        {
            bool run = Hub.Str(n, "__typename") == "CheckRun"; string name = Hub.Str(n, run ? "name" : "context") ?? "", to = Hub.Str(n, run ? "detailsUrl" : "targetUrl") ?? "", state = (run ? Hub.Str(n, "status") == "COMPLETED" ? Hub.Str(n, "conclusion") : "RUNNING" : Hub.Str(n, "state")) ?? "";
            if (state is "RUNNING" or "PENDING" or "EXPECTED") { if (now.Length == 0) now = name; if (link.Length == 0) link = to; continue; } done++; if (any.Length == 0) any = to;
            if (state is "FAILURE" or "ERROR" or "TIMED_OUT" or "STARTUP_FAILURE" or "ACTION_REQUIRED" && bad.Length == 0) { bad = name; link = to; }
        }
        bool over = done == all.Count; if (over && !p.Shown && age < TimeSpan.FromSeconds(20) && bad.Length == 0) return; // the slower ones may not have started yet
        var o = new JsonObject { ["title"] = $"{p.Repo}: {(p.Subject.Length > 0 ? p.Subject : p.Branch)}", ["icon"] = "cloud", ["link"] = link.Length > 0 ? link : any, ["key"] = $"gh|{p.Owner}/{p.Repo}|{p.Branch}", ["elapsed"] = age.TotalSeconds, ["state"] = !over ? "running" : bad.Length > 0 ? "failed" : "done" };
        o["detail"] = over ? bad.Length > 0 ? $"{bad} failed" : "" : $"{(bad.Length > 0 ? bad + " failed, " : "")}{done} of {all.Count} done{(now.Length > 0 ? "  ·  " + now : "")}"; if (over && bad.Length == 0) o["note"] = all.Count == 1 ? "The check passed" : $"All {all.Count} checks passed";
        p.Shown = true; hub.Post(() => hub.Upsert(id, o)); if (over || age > TimeSpan.FromHours(3)) _live.Remove(p.Sha);
    }

    static (bool Ok, string Out) Run(params string[] args)
    {
        var i = new ProcessStartInfo(Gh) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = System.Text.Encoding.UTF8 }; foreach (var a in args) i.ArgumentList.Add(a);
        i.Environment["GH_PROMPT_DISABLED"] = "1"; i.Environment["GH_NO_UPDATE_NOTIFIER"] = "1"; i.Environment["NO_COLOR"] = "1"; i.Environment["GH_HOST"] = "github.com";
        using var p = Process.Start(i)!; p.ErrorDataReceived += (_, _) => { }; p.BeginErrorReadLine(); var t = p.StandardOutput.ReadToEndAsync(); if (!p.WaitForExit(20000)) { p.Kill(true); return (false, ""); } return (p.ExitCode == 0, t.Result);
    }
    /// <summary>Asked when the switch is turned on, so a missing sign-in shows there and not as silence later.</summary>
    public static string? Problem() => !Found ? "This needs GitHub’s own command line program, gh, from cli.github.com." : Run("auth", "status").Ok ? null : "Sign in first: run “gh auth login” in a terminal, then try again.";
}
