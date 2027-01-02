using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Finishbell.Services;

/// <summary>One other machine as it stands in the settings. Secrets are kept apart, in machines.dat.</summary>
sealed class Machine
{
    public string Id { get; set; } = ""; public string Kind { get; set; } = "ssh"; public string Name { get; set; } = ""; public string Host { get; set; } = ""; public bool On { get; set; } = true;
}

/// <summary>Other machines whose work shows up here. Each one is asked by this PC; none of them gets a way in.</summary>
abstract class Link(Machine m, Hub hub)
{
    public readonly Machine M = m; public string State = "Connecting", Problem = ""; public bool Good, Resting; protected readonly Hub Hub = hub; protected readonly CancellationTokenSource Off = new(); readonly HashSet<string> _mine = [];
    public virtual JsonObject More => []; protected volatile TaskCompletionSource Sooner = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public void Start() => _ = Task.Run(async () =>
    {
        int miss = 0; while (!Off.IsCancellationRequested)
        {
            Good = Resting = false; var t = DateTime.UtcNow; try { await Talk(Off.Token); } catch (OperationCanceledException) when (Off.IsCancellationRequested) { break; } catch (Exception e) { Say(Explain(e)); }
            if (Off.IsCancellationRequested) break; if (Good && !Resting) Lost(); Good = false; miss = DateTime.UtcNow - t > TimeSpan.FromMinutes(1) ? 0 : miss + 1;
            var wait = Testing ? 1 : miss switch { 0 or 1 => 5, 2 => 15, 3 => 45, < 12 => 120, _ => 600 }; if (Resting) { wait = Testing ? 4 : 600; miss = 0; State = "Resting"; Problem = ""; } var s = Sooner; try { await Task.WhenAny(s.Task, Task.Delay(TimeSpan.FromSeconds(wait), Off.Token)); } catch (OperationCanceledException) { break; } if (s.Task.IsCompleted) { Sooner = new(TaskCreationOptions.RunContinuationsAsynchronously); miss = 0; }
        }
    });
    /// <summary>The PC woke up, or somebody pressed "Try again".</summary>
    public void Now() => Sooner.TrySetResult();
    public virtual void Stop() { Off.Cancel(); var ids = Mine(); Hub.Post(() => { foreach (var i in ids) Hub.Forget(i); }); }
    protected static bool Testing => Environment.GetEnvironmentVariable("FINISHBELL_TEST") == "1";
    protected abstract Task Talk(CancellationToken off);
    protected void Say(string problem) { if (problem != Problem && problem.Length > 0) Log.Write($"machine {M.Kind}: {problem}"); Problem = problem; if (problem.Length > 0) State = "Not connected"; }
    protected void Connected() { Good = true; Problem = ""; State = "Connected"; }
    protected virtual string Explain(Exception e) => e.Message;
    public virtual bool StopJob(string id) => false;
    List<string> Mine() { lock (_mine) return [.. _mine]; }

    static readonly string[] Icons = ["task", "video", "render", "blender", "audio", "download", "upload", "build", "test", "package", "train", "copy", "print"];
    public string IdOf(string id) => $"on-{M.Id}-{Regex.Replace(id, "[^A-Za-z0-9_-]", "-")}"[..Math.Min(100, 4 + M.Id.Length + Math.Min(id.Length, 80))];
    /// <summary>Only what may be shown comes through: nothing another machine says can open a file, a window or a program on this one.</summary>
    protected void Show(string id, JsonObject said)
    {
        id = IdOf(id); var o = new JsonObject(); bool first; lock (_mine) first = _mine.Add(id); string state = Hub.Str(said, "state") ?? "running"; if (state is not ("done" or "failed")) state = "running";
        foreach (var k in new[] { "progress", "eta" }) if (said.ContainsKey(k)) o[k] = Hub.Num(said, k); o["state"] = state; o["title"] = One(Hub.Str(said, "title"), 80) is { Length: > 0 } t ? t : M.Name; if (Hub.Str(said, "icon") is { } ic && Icons.Contains(ic)) o["icon"] = ic; if (Hub.Str(said, "log") is { } lg) o["log"] = Plain(lg);
        string d = One(Hub.Str(said, "detail"), 90); o["detail"] = state == "failed" && d.Length > 0 ? d : d.Length > 0 ? $"{d}  ·  {M.Name}" : M.Name; if (state == "done") o["note"] = One(Hub.Str(said, "note"), 80) is { Length: > 0 } n ? $"{n}  ·  {M.Name}" : "On " + M.Name; if (Hub.Str(said, "asks") is { } q) o["asks"] = One(q, 140);
        if (Hub.Str(said, "link") is { } ln && Hub.Web(ln)) o["link"] = ln; o["stop"] = state == "running" && CanStop && said["stop"] is JsonValue sv && sv.TryGetValue(out bool can) && can; double? ran = Hub.Num(said, "elapsed");
        Hub.Post(() =>
        {
            if (Hub.Jobs.TryGetValue(id, out var had) && had.Phase != Phase.Running) { if (state != "running") return; } else if (had == null && ran is > 0) o["elapsed"] = ran;
            if (had == null && state != "running") { var start = (JsonObject)o.DeepClone(); start["state"] = "running"; start.Remove("log"); Hub.Upsert(id, start); } // it began and ended while this PC was away
            Hub.Upsert(id, o);
        });
    }
    protected virtual bool CanStop => false;
    /// <summary>After a lost line: what was running here before and is not there any more has ended without us.</summary>
    protected void Only(IEnumerable<string> there) { var keep = there.Select(IdOf).ToHashSet(); var ids = Mine().Where(i => !keep.Contains(i)).ToList(); Hub.Post(() => { foreach (var i in ids) if (Hub.Jobs.GetValueOrDefault(i) is { Phase: Phase.Running }) Hub.Forget(i); }); }
    protected void Forget(string id) { id = IdOf(id); lock (_mine) _mine.Remove(id); Hub.Post(() => Hub.Forget(id)); }
    void Lost() { var ids = Mine(); Hub.Post(() => { foreach (var i in ids) if (Hub.Jobs.TryGetValue(i, out var j) && j.Phase == Phase.Running) { j.Detail = "Lost the connection to " + M.Name; j.Eta = null; j.Asks = ""; } Hub.Touch(); }); }
    internal static string One(string? s, int max) => s == null ? "" : Hub.Clip(Regex.Replace(Plain(s), @"\s+", " ").Trim(), max) ?? "";
    /// <summary>No escape codes, and none of the signs that turn text around or hide it.</summary>
    internal static string Plain(string s) => new([.. s.Where(c => c is '\n' or '\t' || !char.IsControl(c) && c is not (>= '\u202a' and <= '\u202e' or >= '\u2066' and <= '\u2069' or >= '\u200b' and <= '\u200f' or '\ufeff'))]);
}

/// <summary>A machine reached over SSH, with the keys and the config Windows' own ssh already has. One Python file there keeps notes of what runs, and this PC reads them.</summary>
class SshLink(Machine m, Hub hub, Agents agents) : Link(m, hub)
{
    const int Version = 1; Process? _p; readonly object _write = new(); double _since = -1; JsonObject? _about; readonly Dictionary<string, CancellationTokenSource> _asks = []; DateTime _heard;
    public override JsonObject More => _about is { } a ? new() { ["system"] = Hub.Str(a, "os"), ["claude"] = a["claude"]?.DeepClone(), ["follows"] = a["on"]?.DeepClone() } : [];
    protected override bool CanStop => true;
    public static bool Valid(string host) => host.Length is > 0 and < 200 && Regex.IsMatch(host, @"^(?:[A-Za-z0-9_][A-Za-z0-9_.\\-]*@)?[A-Za-z0-9_\[][A-Za-z0-9_.:\[\]-]*$");

    static string Exe() { string w = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "OpenSSH", "ssh.exe"); return File.Exists(w) ? w : "ssh.exe"; }
    /// <summary>What starts a program over there, given as plain words.</summary>
    protected virtual ProcessStartInfo To(params string[] words) => Line(M.Host, string.Join(" ", words.Select(w => w == Helper ? w : Regex.IsMatch(w, "^[A-Za-z0-9_./-]+$") ? w : throw new IOException("Unexpected"))));
    static ProcessStartInfo Line(string host, string command)
    {
        var i = new ProcessStartInfo(Exe()) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8, StandardInputEncoding = new UTF8Encoding(false) };
        if (Environment.GetEnvironmentVariable("FINISHBELL_SSH") is { Length: > 0 } cfg) { i.ArgumentList.Add("-F"); i.ArgumentList.Add(cfg); } // tests have a config of their own
        // BatchMode: it never asks for anything, so it can neither hang nor be talked into trusting a machine nobody has looked at.
        foreach (var o in new[] { "BatchMode=yes", "ConnectTimeout=10", "ServerAliveInterval=15", "ServerAliveCountMax=2", "ClearAllForwardings=yes", "ForwardAgent=no", "ForwardX11=no", "RequestTTY=no", "RemoteCommand=none" }) { i.ArgumentList.Add("-o"); i.ArgumentList.Add(o); }
        i.ArgumentList.Add("-T"); i.ArgumentList.Add("--"); i.ArgumentList.Add(host); i.ArgumentList.Add(command); Pickup.NoHandles(); return i;
    }
    /// <summary>One command there, with something on its input. Gives back what it printed.</summary>
    protected static async Task<(int Code, string Out, string Err)> Ask(ProcessStartInfo line, string input, CancellationToken off, int seconds = 40)
    {
        using var p = Process.Start(line) ?? throw new IOException("ssh did not start"); using var end = CancellationTokenSource.CreateLinkedTokenSource(off); end.CancelAfter(TimeSpan.FromSeconds(seconds));
        try { var o = p.StandardOutput.ReadToEndAsync(end.Token); var e = p.StandardError.ReadToEndAsync(end.Token); try { await p.StandardInput.WriteAsync(input.AsMemory(), end.Token); p.StandardInput.Close(); } catch (IOException) { } await p.WaitForExitAsync(end.Token); return (p.ExitCode, await o, await e); }
        catch (OperationCanceledException) { Kill(p); if (off.IsCancellationRequested) throw; throw new IOException("It did not answer in time"); }
    }
    static void Kill(Process p) { try { p.Kill(true); } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or AggregateException) { } }

    protected const string Helper = "\"$HOME/.finishbell/finishbell\"";
    protected static string Source() => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "remote", "finishbell")).ReplaceLineEndings("\n");
    /// <summary>Puts the one file there. Written beside the old one first, so a broken line never leaves half of it.</summary>
    protected virtual (ProcessStartInfo Line, string Input) Placing() => (Line(M.Host, "sh -c 'umask 077; mkdir -p \"$HOME/.finishbell\" && cat > \"$HOME/.finishbell/finishbell.new\" && chmod 700 \"$HOME/.finishbell/finishbell.new\" && mv -f \"$HOME/.finishbell/finishbell.new\" \"$HOME/.finishbell/finishbell\" && exec python3 \"$HOME/.finishbell/finishbell\" hello'"), Source());
    /// <summary>Whether asking it now would be a bother. Only Windows' own Linux can be asleep.</summary>
    protected virtual Task<bool> Sleeps(CancellationToken off) => Task.FromResult(false);
    protected virtual string[] Serve => [];
    async Task Install(CancellationToken off)
    {
        var (line, input) = Placing(); var (code, said, err) = await Ask(line, input, off);
        if (code != 0 || Lines(said).FirstOrDefault(o => Hub.Str(o, "fb") == "hello") is not { } h) throw new IOException(Why(err + "\n" + said, code)); _about = h; Log.Write("machine ssh: helper installed");
    }
    static IEnumerable<JsonObject> Lines(string s) => s.Split('\n').Select(Parse).OfType<JsonObject>();
    static JsonObject? Parse(string l) { if (!l.StartsWith('{') || l.Length > 400_000) return null; try { return JsonNode.Parse(l) as JsonObject; } catch (JsonException) { return null; } }

    protected virtual string Why(string err, int code)
    {
        bool Has(string x) => err.Contains(x, StringComparison.OrdinalIgnoreCase);
        if (Has("REMOTE HOST IDENTIFICATION HAS CHANGED")) return "It is not the machine it was before. Its key has changed, so nothing was sent"; if (Has("Host key verification failed") || Has("authenticity of host")) return $"Connect to it once in a terminal first, with “ssh {M.Host}”, and check its key there";
        if (Has("Permission denied")) return "It did not accept your key. Passwords cannot be typed here, so it needs an SSH key without a passphrase, or one in the ssh agent"; if (Has("Could not resolve") || Has("No such host")) return "There is no machine with that name";
        if (Has("refused")) return "It refused the connection"; if (Has("timed out") || Has("timeout")) return "It did not answer"; if (Has("python3") && (code == 127 || Has("not found"))) return "Python 3 is missing there"; if (Has("SyntaxError")) return "The Python there is too old. It needs 3.6 or newer";
        string last = One(err.Split('\n').LastOrDefault(l => l.Trim().Length > 0), 160); return last.Length > 0 ? last : code == 255 ? "The connection ended" : $"It ended with code {code}";
    }

    protected virtual void Check() { if (!Valid(M.Host)) throw new IOException("That is not a name ssh can use"); }
    protected override async Task Talk(CancellationToken off)
    {
        Check(); State = "Connecting"; if (await Sleeps(off)) { Resting = true; return; } if (_about == null) { var (code, said, err) = await Ask(To("python3", Helper, "hello"), "", off); var h = Lines(said).FirstOrDefault(o => Hub.Str(o, "fb") == "hello"); if (code == 255 || h == null && (err.Contains("python3: ") && !err.Contains("can't open") && !err.Contains("No such file"))) throw new IOException(Why(err, code)); if (h == null || Hub.Num(h, "v") != Version) await Install(off); else _about = h; }
        if (_since < 0) _since = Hub.Num(_about, "now") ?? 0; using var p = Process.Start(To(["python3", Helper, "serve", _since.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture), .. Serve])) ?? throw new IOException("ssh did not start"); _p = p; _heard = DateTime.UtcNow; var errs = p.StandardError.ReadToEndAsync(off);
        using var quiet = new Timer(_ => { if (DateTime.UtcNow - _heard > TimeSpan.FromSeconds(Testing ? 15 : 45)) Kill(p); }, null, 5000, 5000); // a line can die without either end being told
        try
        {
            while (await p.StandardOutput.ReadLineAsync(off) is { } l)
            {
                _heard = DateTime.UtcNow; if (Parse(l) is not { } o) continue; string id = Hub.Str(o, "id") ?? "";
                switch (Hub.Str(o, "fb"))
                {
                    case "hello": if (Hub.Num(o, "v") != Version) { _about = null; return; } _about = o; Connected(); break;
                    case "rest": _since = Hub.Num(o, "now") ?? _since; Resting = true; return;
                    case "tick": _since = Hub.Num(o, "now") ?? _since; break;
                    case "job" when id.Length > 0: Show(id, o); break;
                    case "forget": Forget(id); break;
                    case "all" when o["ids"] is JsonArray ids: Only(ids.Select(x => x?.ToString() ?? "")); break;
                    case "hook" when o["env"] is JsonObject env: Hook(id, o["wait"] is JsonValue w && w.TryGetValue(out bool b) && b, env, off); break;
                    case "gone": lock (_asks) if (_asks.Remove(id, out var c)) c.Cancel(); break;
                }
            }
            await p.WaitForExitAsync(off); string err = await errs; throw new IOException(Why(err, p.ExitCode));
        }
        finally { _p = null; lock (_asks) { foreach (var c in _asks.Values) c.Cancel(); _asks.Clear(); } Kill(p); Hub.Post(() => { foreach (var s in Hub.Sessions.Values.Where(s => s.Id.StartsWith(M.Id + ".", StringComparison.Ordinal) && s.State is AgentState.Working or AgentState.Waiting)) { s.State = AgentState.Idle; s.Doing = ""; } Hub.Touch(); }); }
    }

    /// <summary>What a coding agent there reports or asks. Its sessions carry the machine's name, and its answer goes back to the very question it belongs to.</summary>
    void Hook(string id, bool wait, JsonObject env, CancellationToken off)
    {
        if (env["event"] is not JsonObject ev || Hub.Str(env, "agent") is not "claude" || Hub.Str(ev, "session_id") is not { Length: > 0 and < 100 } sid) return; ev = (JsonObject)ev.DeepClone(); ev["session_id"] = $"{M.Id}.{sid}"; ev.Remove("transcript_path");
        var clean = new JsonObject { ["agent"] = "claude", ["event"] = ev, ["on"] = M.Name }; var gone = CancellationTokenSource.CreateLinkedTokenSource(off); if (wait) lock (_asks) _asks[id] = gone;
        _ = Ask(); // begun right here, so that what a session says arrives in the order it was said
        async Task Ask()
        {
            JsonObject? a = null; try { a = await agents.Hook(clean, gone.Token); } catch (Exception e) { Log.Write("machine hook: " + e.Message); }
            if (wait && !gone.IsCancellationRequested) Send(new() { ["answer"] = id, ["reply"] = a?.DeepClone() }); lock (_asks) _asks.Remove(id); gone.Dispose();
        }
    }
    void Send(JsonObject o) { var p = _p; if (p == null) return; lock (_write) try { p.StandardInput.Write(o.ToJsonString() + "\n"); p.StandardInput.Flush(); } catch (Exception e) when (e is IOException or InvalidOperationException or ObjectDisposedException) { } }
    public override bool StopJob(string id) { string mine = $"on-{M.Id}-"; if (_p == null || !id.StartsWith(mine, StringComparison.Ordinal)) return false; Send(new() { ["stop"] = id[mine.Length..] }); return true; }
    public override void Stop() { base.Stop(); var p = _p; if (p != null) Kill(p); }

    /// <summary>Switches following on or off there: new terminals, or Claude Code.</summary>
    public async Task<string?> Set(string what, bool on)
    {
        if (what is not ("shell" or "claude")) return "Unknown"; var (code, said, err) = await Ask(To("python3", Helper, on ? "setup" : "remove", what), "", CancellationToken.None); if (code != 0) return Why(err + "\n" + said, code); (_, said, _) = await Ask(To("python3", Helper, "hello"), "", CancellationToken.None);
        if (Lines(said).FirstOrDefault(o => Hub.Str(o, "fb") == "hello") is { } h) _about = h; return null;
    }
    /// <summary>Takes everything off that machine again.</summary>
    public async Task<string?> Clean() { var (code, said, err) = await Ask(To("python3", Helper, "remove", "all"), "", CancellationToken.None); return code == 0 ? null : Why(err + "\n" + said, code); }
}

/// <summary>Windows' own Linux. The same helper, over a pipe instead of a network. It is left alone while it sleeps, and let go again when nothing runs there, because being connected would keep it awake.</summary>
sealed class WslLink(Machine m, Hub hub, Agents agents) : SshLink(m, hub, agents)
{
    static string Exe => Environment.GetEnvironmentVariable("FINISHBELL_WSL") is { Length: > 0 } t ? t : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "wsl.exe");
    /// <summary>The distributions there are, without starting anything.</summary>
    public static List<string> Names()
    {
        if (Environment.GetEnvironmentVariable("FINISHBELL_WSL") is { Length: > 0 }) return ["Testbuntu"]; var l = new List<string>();
        try { using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Lxss"); foreach (var n in k?.GetSubKeyNames() ?? []) { using var d = k!.OpenSubKey(n); if (d?.GetValue("DistributionName") is string s && !s.StartsWith("docker-desktop", StringComparison.OrdinalIgnoreCase)) l.Add(s); } } catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { } return l;
    }
    static ProcessStartInfo Start(params string[] args)
    {
        var i = new ProcessStartInfo(Exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8, StandardInputEncoding = new UTF8Encoding(false) }; i.Environment["WSL_UTF8"] = "1"; foreach (var a in args) i.ArgumentList.Add(a); Pickup.NoHandles(); return i;
    }
    // Plain words only, from the home folder: wsl.exe has its own ideas about quotes and dollar signs.
    protected override ProcessStartInfo To(params string[] words) => Start(["-d", M.Host, "--cd", "~", "--exec", .. words.Select(w => w == Helper ? ".finishbell/finishbell" : w)]);
    protected override void Check() { if (!Names().Contains(M.Host)) throw new IOException("This Linux is not installed any more"); }
    protected override string[] Serve => ["rest"];
    protected override async Task<bool> Sleeps(CancellationToken off) { var (_, said, _) = await Ask(Start("--list", "--running", "--quiet"), "", off, 15); return !said.Replace("\0", "").Split('\n').Any(l => l.Trim().Equals(M.Host, StringComparison.OrdinalIgnoreCase)); }
    protected override (ProcessStartInfo Line, string Input) Placing()
    {
        string cli = Path.Combine(AppContext.BaseDirectory, "bin", "finishbell.exe"); string B(string s) => Convert.ToBase64String(Encoding.UTF8.GetBytes(s));
        return (To("python3", "-"), $"""
            import base64, os, subprocess, sys
            os.umask(0o077); d = os.path.join(os.environ.get("HOME") or os.path.expanduser("~"), ".finishbell"); os.makedirs(d, exist_ok=True); t = os.path.join(d, "finishbell"); pc = base64.b64decode("{B(cli)}").decode()
            with open(t + ".new", "wb") as f: f.write(base64.b64decode("{B(Source())}"))
            os.chmod(t + ".new", 0o700); os.replace(t + ".new", t)
            try: pc = subprocess.check_output(["wslpath", "-u", pc]).decode().strip()
            except Exception: pass
            with open(os.path.join(d, "pc"), "w", encoding="utf-8") as f: f.write(pc)
            sys.exit(subprocess.call([sys.executable, t, "hello"]))
            """);
    }
    protected override string Why(string err, int code) => err.Contains("HCS_E") || err.Contains("WSL_E") || err.Contains("0x8") ? "Windows could not start this Linux. Try “wsl” in a terminal" : base.Why(err, code);
}

/// <summary>What is secret about a machine, readable by this Windows account only.</summary>
static class Secrets
{
    static string FileName => Path.Combine(Settings.Data, "machines.dat"); static readonly Lock Sync = new();
    static JsonObject? _all; static string _from = "";
    /// <summary>Null while the file is there but cannot be read right now, because something else holds it. Nothing may be written then, or the rest would be lost.</summary>
    static JsonObject? All()
    {
        string f = FileName; if (_all != null && _from == f) return _all; JsonObject? a = null;
        try { a = File.Exists(f) ? JsonNode.Parse(Sealed.Open(File.ReadAllBytes(f))) as JsonObject ?? [] : []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException && e is not InvalidDataException) { Log.Write("keys: " + e.Message); return null; }
        catch (Exception e) when (e is JsonException or InvalidDataException) { Log.Write("keys: " + e.Message + ". Kept as machines.old"); try { File.Move(f, f + ".old", true); a = []; } catch (Exception x) when (x is IOException or UnauthorizedAccessException) { return null; } } // sealed for another account: it will never open here
        (_all, _from) = (a, f); return a;
    }
    public static bool Ready { get { lock (Sync) return All() != null; } }
    public static string Get(string id, string what) { lock (Sync) return All()?[id] is JsonObject o ? Hub.Str(o, what) ?? "" : ""; }
    public static bool Set(string id, string what, string value) { lock (Sync) { if (All() is not { } a) return false; if (a[id] is not JsonObject o) a[id] = o = []; o[what] = value; return Save(a); } }
    public static void Drop(string id) { lock (Sync) { if (All() is { } a && a.Remove(id)) Save(a); } }
    static bool Save(JsonObject a) { try { Write(a); return true; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write("keys: " + e.Message); return false; } }
    static void Write(JsonObject a) { if (a.Count == 0) { File.Delete(FileName); return; } File.WriteAllBytes(FileName + ".tmp", Sealed.Close(Encoding.UTF8.GetBytes(a.ToJsonString()))); File.Move(FileName + ".tmp", FileName, true); }
}

/// <summary>Another PC with Finishbell, followed the way a phone follows it: with the link from its settings. This PC only asks, and stops a job there if that PC lets phones do things.</summary>
sealed class PcLink(Machine m, Hub hub, string code) : Link(m, hub)
{
    static readonly System.Net.Http.HttpClient Web = new(new System.Net.Http.SocketsHttpHandler { AllowAutoRedirect = false, UseProxy = false, UseCookies = false, ConnectTimeout = TimeSpan.FromSeconds(6) }) { Timeout = TimeSpan.FromSeconds(30), MaxResponseContentBufferSize = 4_000_000 };
    /// <summary>Takes the link apart: where it is, and the code that is never sent.</summary>
    public static (string Host, string Code)? Take(string link) { var x = Regex.Match(link.Trim(), @"^http://([0-9a-zA-Z.-]+:\d{2,5})/#([0-9a-f]{32})$"); return x.Success ? (x.Groups[1].Value, x.Groups[2].Value) : null; }
    Veil? _veil; string _visit = ""; long _n; bool _may; readonly HashSet<string> _seen = [];
    protected override bool CanStop => _may;
    bool Seen(string id) { lock (_seen) return _seen.Contains(id); }
    async Task<JsonObject> Say(JsonObject o, CancellationToken off)
    {
        ulong n = (ulong)Interlocked.Increment(ref _n); using var r = await Web.PostAsync($"http://{M.Host}/x/{_visit}", new System.Net.Http.ByteArrayContent(_veil!.Write(n, Encoding.UTF8.GetBytes(o.ToJsonString()))), off); if (r.StatusCode is System.Net.HttpStatusCode.Gone or System.Net.HttpStatusCode.Forbidden) throw new IOException("The other PC started anew"); r.EnsureSuccessStatusCode();
        return _veil.ReadAnswer(n, await r.Content.ReadAsByteArrayAsync(off)) is { } t && JsonNode.Parse(t) is JsonObject a ? a : throw new IOException("Something else answers at that address");
    }
    protected override async Task Talk(CancellationToken off)
    {
        var secret = Convert.FromHexString(code); var a = System.Security.Cryptography.RandomNumberGenerator.GetBytes(16); string hex = Convert.ToHexString(a).ToLowerInvariant(); using (var r = await Web.PostAsync($"http://{M.Host}/hi", new System.Net.Http.StringContent($"{hex} {Veil.Proof(secret, hex)}"), off)) { if (r.StatusCode == System.Net.HttpStatusCode.Forbidden) throw new IOException("Its code has changed. Take it off this list and add it with the new link"); r.EnsureSuccessStatusCode(); var s = (await r.Content.ReadAsStringAsync(off)).Split(' '); if (s.Length != 2 || s[0].Length != 16 || s[1].Length != 32) throw new IOException("Something else answers at that address"); _visit = s[0]; _veil = new(secret, a, Convert.FromHexString(s[1])); _n = 0; }
        string mark = ""; while (true)
        {
            var d = await Say(new() { ["op"] = "now", ["have"] = mark, ["wait"] = mark.Length > 0 ? 15 : 0, ["device"] = M.Id + M.Id, ["pc"] = true, ["name"] = Environment.MachineName }, off); mark = Hub.Str(d, "mark") ?? ""; _may = d["can"]?["do"]?.GetValue<bool>() ?? false; Connected(); var here = new HashSet<string>();
            foreach (var j in (d["jobs"] as JsonArray ?? []).OfType<JsonObject>())
            {
                string id = Hub.Str(j, "id") ?? "", st = Hub.Str(j, "state") ?? ""; if (id.Length == 0 || id.StartsWith("on-", StringComparison.Ordinal)) continue; here.Add(id); // not what that PC itself only follows, or two PCs would show each other for ever
                bool over = st is "done" or "failed"; if (over && !Seen(id)) continue; lock (_seen) _seen.Add(id); Show(id, new() { ["title"] = Hub.Str(j, "title"), ["detail"] = st == "asks" ? "" : Hub.Str(j, "detail"), ["asks"] = st == "asks" ? Hub.Str(j, "detail") : "", ["state"] = over ? st : "running", ["progress"] = Hub.Num(j, "progress"), ["eta"] = Hub.Num(j, "left"), ["elapsed"] = Hub.Num(j, "ran"), ["icon"] = Hub.Str(j, "icon"), ["stop"] = j["stop"]?.GetValueKind() == JsonValueKind.True });
            }
            List<string> left; lock (_seen) { left = [.. _seen.Where(x => !here.Contains(x))]; _seen.ExceptWith(left); } foreach (var gone in left) { Hub.Post(() => { if (Hub.Jobs.GetValueOrDefault(IdOf(gone)) is { Phase: Phase.Running }) Hub.Forget(IdOf(gone)); }); }
            await Task.Delay(700, off);
        }
    }
    public override bool StopJob(string id) { string? real; lock (_seen) real = _seen.FirstOrDefault(x => IdOf(x) == id); if (!Good || real == null) return false; _ = Task.Run(async () => { try { await Say(new() { ["op"] = "stop", ["id"] = real }, Off.Token); } catch (Exception e) when (e is IOException or System.Net.Http.HttpRequestException or OperationCanceledException) { } }); return true; }
    protected override string Explain(Exception e) => e is System.Net.Http.HttpRequestException or TaskCanceledException ? "It did not answer. Is the live page on there?" : e.Message;
}

sealed class Machines(Hub hub, Settings set, Agents agents)
{
    public static readonly string[] Printers = ["klipper", "octoprint", "prusa", "bambu"];
    readonly Dictionary<string, Link> _links = [];
    Link? Make(Machine m) => m.Kind switch { "ssh" => new SshLink(m, hub, agents), "pc" => new PcLink(m, hub, Secrets.Get(m.Id, "key")), "wsl" => new WslLink(m, hub, agents), "bambu" => new Bambu(m, hub, Secrets.Get(m.Id, "key"), Secrets.Get(m.Id, "serial"), Secrets.Get(m.Id, "pin"), p => Secrets.Set(m.Id, "pin", p)), "klipper" or "octoprint" or "prusa" => new WebPrinter(m, hub, Secrets.Get(m.Id, "key")), _ => null };

    /// <summary>Follows the list in the settings. Runs on the UI thread.</summary>
    public void Follow()
    {
        foreach (var (id, l) in _links.ToList()) if (set.Machines.FirstOrDefault(m => m.Id == id) is not { On: true } m || m.Host != l.M.Host || m.Kind != l.M.Kind) { l.Stop(); _links.Remove(id); }
        foreach (var m in set.Machines.Where(m => m.On && !_links.ContainsKey(m.Id))) if (Make(m) is { } l) { _links[m.Id] = l; l.Start(); }
    }
    /// <summary>The names in your own ssh config, so that none has to be typed.</summary>
    public static JsonArray Hosts()
    {
        string f = Environment.GetEnvironmentVariable("FINISHBELL_SSH") is { Length: > 0 } t ? t : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh", "config"); var a = new JsonArray();
        try { if (File.Exists(f)) foreach (var h in File.ReadLines(f).Take(2000).Select(l => Regex.Match(l, @"^\s*Host\s+(.+)$", RegexOptions.IgnoreCase)).Where(m => m.Success).SelectMany(m => m.Groups[1].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries)).Where(h => SshLink.Valid(h) && h.IndexOfAny(['*', '?', '!']) < 0 && h != "github.com" && !h.StartsWith("github", StringComparison.OrdinalIgnoreCase) && !h.StartsWith("gitlab", StringComparison.OrdinalIgnoreCase)).Distinct().Take(30)) a.Add((JsonNode)h); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } return a;
    }
    public void Woke() { foreach (var l in _links.Values) if (!l.Good) l.Now(); }
    public bool StopJob(string id) => _links.Values.Any(l => l.StopJob(id));
    public bool Good(string id) => _links.TryGetValue(id, out var l) && l.Good;

    public JsonArray Json() => new([.. set.Machines.Select(m => { _links.TryGetValue(m.Id, out var l); var o = l?.More ?? []; o["id"] = m.Id; o["kind"] = m.Kind; o["name"] = m.Name; o["host"] = m.Host; o["on"] = m.On; o["good"] = l is { Good: true } or { Resting: true }; o["state"] = l?.State ?? "Off"; o["problem"] = l?.Problem ?? ""; return (JsonNode)o; })]);

    /// <returns>What is in the way, or null.</returns>
    public async Task<string?> Do(JsonObject b, Func<Func<int>, Task<int>> ui)
    {
        string op = Hub.Str(b, "op") ?? "", id = Hub.Str(b, "id") ?? "";
        if (op == "add")
        {
            string kind = Hub.Str(b, "kind") ?? "ssh", host = (Hub.Str(b, "host") ?? "").Trim(), name = Link.One(Hub.Str(b, "name"), 30); string key = (Hub.Str(b, "key") ?? "").Trim(), serial = (Hub.Str(b, "serial") ?? "").Trim().ToUpperInvariant(); bool printer = Printers.Contains(kind); if (kind is not ("ssh" or "wsl" or "pc") && !printer) return "That kind is not known"; if (kind == "pc") { if (PcLink.Take(host) is not { } pc) return "Paste the whole link from the other PC: Settings, Away, Live page"; host = pc.Host; key = pc.Code; } if (host.StartsWith("ssh ", StringComparison.Ordinal)) host = host[4..].Trim();
            if (kind == "wsl" && !WslLink.Names().Contains(host)) return "This Linux is not installed"; if (printer && !WebPrinter.Valid(host)) return "Type the printer's address on your network, such as 192.168.1.40"; if (kind != "klipper" && printer && key.Length is 0 or > 200) return kind == "bambu" ? "The access code is missing" : "The key is missing"; if (key.Any(c => c is < ' ' or > '~')) return "That key has signs in it that no key has"; if (kind == "bambu" && !Bambu.Valid(serial)) return "The serial number is missing. It is on the printer's screen, under Settings";
            if (kind == "ssh" && !SshLink.Valid(host)) return "Type it as you would after “ssh”, such as me@server"; string no = ""; await ui(() => { no = set.Machines.Count >= 12 ? "Twelve are enough" : set.Machines.Any(m => m.Kind == kind && m.Host.Equals(host, StringComparison.OrdinalIgnoreCase)) ? "That one is there already" : ""; return 0; }); if (no.Length > 0) return no; if (!Secrets.Ready) return "The file with the keys is in use. Try again in a moment";
            var m = new Machine { Id = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(4)).ToLowerInvariant(), Kind = kind, Host = host, Name = name.Length > 0 ? name : kind switch { "ssh" => Regex.Replace(host, "^.*@|[.:].*$", ""), "wsl" => host, "klipper" => "3D printer", "pc" => "Other PC", "octoprint" => "OctoPrint", "prusa" => "Prusa", _ => "Bambu" } }; if (key.Length > 0) Secrets.Set(m.Id, "key", key); if (kind == "bambu") Secrets.Set(m.Id, "serial", serial); await ui(() => { set.Machines.Add(m); set.Save(); Follow(); return 0; }); return null;
        }
        if (op == "knock") { await ui(() => { foreach (var l in _links.Values.OfType<WslLink>()) if (!l.Good) l.Now(); return 0; }); return null; }
        Machine? it = null; Link? link = null; await ui(() => { it = set.Machines.FirstOrDefault(m => m.Id == id); _links.TryGetValue(id, out link); return 0; }); if (it == null) return "It is not there any more";
        switch (op)
        {
            case "on": await ui(() => { it.On = b["value"]?.GetValue<bool>() ?? true; set.Save(); Follow(); return 0; }); return null;
            case "again": link?.Now(); return null;
            case "name": await ui(() => { if (Link.One(Hub.Str(b, "name"), 30) is { Length: > 0 } n) it.Name = n; set.Save(); return 0; }); return null;
            case "set" when link is SshLink s: try { return await s.Set(Hub.Str(b, "what") ?? "", b["value"]?.GetValue<bool>() ?? true); } catch (IOException e) { return e.Message; }
            case "remove":
                string? left = null; if (link is SshLink and ({ Good: true } or { Resting: true }) && link is SshLink gone) try { left = await gone.Clean(); } catch (IOException e) { left = e.Message; } await ui(() => { set.Machines.Remove(it); Secrets.Drop(id); set.Save(); Follow(); return 0; }); if (left != null) Log.Write("machine removed, but its files stayed: " + left); return null;
            default: return "Unknown";
        }
    }
    public void Close() { foreach (var l in _links.Values) l.Stop(); _links.Clear(); }
}
