using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Finishbell.Services;

/// <summary>
/// Finds a newer version, downloads its installer and runs it: from the tray menu, from settings, or by itself if that is switched on.
/// The download page holds two files, update.json and FinishbellSetup.exe. What update.json says counts only when it was signed with the
/// key that belongs to the one built into this program, so whoever can change the page still cannot change what gets installed.
/// Everything but the network and disk work happens on the UI thread.
/// </summary>
sealed class Updates(Settings set, Hub hub, Func<bool, bool> quiet, Action<string> open)
{
    sealed record Release(string Version, long Size, string Hash, string Notes);
    enum Step { Idle, Checking, Downloading, Waiting, Installing }

    const string Setup = "FinishbellSetup.exe"; const long Biggest = 300 << 20;
    static readonly bool Testing = Environment.GetEnvironmentVariable("FINISHBELL_TEST") == "1";
    /// <summary>The folder the two files are in, and the key they are signed with. Both are set by release.sh in Finishbell.csproj.</summary>
    static readonly string Feed = Built("UpdateUrl", "FINISHBELL_UPDATES"), Key = Built("UpdateKey", "FINISHBELL_UPDATE_KEY");
    static string Built(string name, string test) => Testing && Environment.GetEnvironmentVariable(test) is { Length: > 0 } t ? t
        : typeof(Updates).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == name)?.Value ?? "";
    public static bool Possible => Feed.Length > 0 && Key.Length > 0;

    static string App => AppContext.BaseDirectory.TrimEnd('\\');
    static string Folder => Path.Combine(Settings.Data, "update");
    static string File => Path.Combine(Folder, Setup);
    /// <summary>One word and a sentence, left by the installer for whichever copy runs next.</summary>
    static string Result => Path.Combine(Folder, "result.txt");
    static readonly string Mine = typeof(Updates).Assembly.GetName().Version!.ToString(3);

    Step _step; Release? _new; double _got; string _problem = ""; bool _byHand; int _calm, _age; DateTime _next = DateTime.UtcNow.AddSeconds(Testing ? 4 : 90); (string Text, Phase Phase)? _news;

    public string Newer => _new?.Version ?? "";
    public JsonObject Status() => new() { ["possible"] = Possible, ["newer"] = Newer, ["notes"] = _new?.Notes ?? "", ["step"] = _step.ToString().ToLowerInvariant(), ["progress"] = _got, ["problem"] = _problem };
    public (string Text, bool On) MenuItem => _step switch
    {
        Step.Checking => ("Checking for updates…", false), Step.Downloading => ($"Downloading {Newer}, {Fmt.Pct(_got)}", false), Step.Waiting => ($"Update to {Newer} now", true), Step.Installing => ($"Installing {Newer}…", false),
        _ => (_new == null ? "Check for updates" : $"Update to {Newer}", true),
    };

    /// <summary>The item in the tray menu: looks, or installs what was found. While an update waits for your work to end, it stops waiting.</summary>
    public void Click()
    {
        if (_step == Step.Waiting) Install(); else if (_step == Step.Idle && _new != null) _ = Get(true);
        else if (_step == Step.Idle) _ = Look(true);
    }

    async Task Look(bool say)
    {
        await Check(); // back on the UI thread only through Post
        hub.Post(() =>
        {
            if (!say) return; if (_problem.Length == 0 && _new != null) { Offer(false); open("note:update"); return; }
            hub.Say("update", _problem.Length > 0 ? _problem : "You have the newest version", _problem.Length > 0 ? Phase.Failed : Phase.Done);
        });
    }

    /// <summary>Says that there is a newer version, with the button that installs it. It stays below everything else until one of the two is chosen.</summary>
    void Offer(bool aloud)
    {
        if (set.UpdateTold != Newer) { set.UpdateTold = Newer; set.Save(); }
        string news = _new!.Notes.Split('\n').Select(l => l.Trim(' ', '-', '*', '#', '\r')).FirstOrDefault(l => l.Length > 0) ?? "";
        hub.Tell(new Notice { Key = "update", Title = $"{Finishbell.App.Name} {Newer} is available", Icon = "\uE896", Priority = 5, Dismiss = "Later", Rows = { new("get", $"You have {Mine}", news, "Update", () => { _ = Get(true); }) } }, aloud);
    }

    /// <summary>Asks the page. Safe from any thread. Afterwards Status says what came of it.</summary>
    public async Task Check()
    {
        if (!await Ui(() => { if (_step != Step.Idle) return false; _step = Step.Checking; _problem = ""; return true; })) return;
        var (r, bad) = await Ask();
        await Ui(() => { _step = Step.Idle; _problem = bad ?? ""; if (bad == null) { _new = r; if (r == null) hub.Untell("update"); } _next = DateTime.UtcNow + (bad == null ? TimeSpan.FromDays(1) : TimeSpan.FromHours(1)); return 0; });
    }

    /// <returns>The newer version, or null when there is none; and what went wrong, if something did.</returns>
    static async Task<(Release?, string?)> Ask()
    {
        if (!Possible) return (null, "There is no download page yet");
        try
        {
            using var c = Http(TimeSpan.FromSeconds(12)); c.MaxResponseContentBufferSize = 64 << 10;
            if (JsonNode.Parse(await c.GetStringAsync(Feed + "update.json")) is not JsonObject o || Hub.Str(o, "version") is not { } v || Hub.Str(o, "sha256") is not { } h || Hub.Num(o, "size") is not (> 0 and < Biggest and var size)
                || !Regex.IsMatch(v, @"\A\d{1,5}\.\d{1,5}\.\d{1,5}\z") || !Regex.IsMatch(h, @"\A[0-9a-f]{64}\z")) return (null, "The download page gave no clear answer");
            var r = new Release(v, (long)size, h, Hub.Str(o, "notes") ?? "");
            if (!Signed(r, Hub.Str(o, "signature") ?? "")) { Log.Write($"update {v}: the signature does not fit"); return (null, "That update is not genuine, so it was ignored"); }
            return (new Version(r.Version) > new Version(Mine) ? r : null, null);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException) { Log.Write("update: " + e.Message); return (null, "The download page could not be reached"); }
    }

    /// <summary>The same lines release.sh signs. The version is among them, so an old update cannot be passed off as a new one.</summary>
    static bool Signed(Release r, string signature)
    {
        try
        {
            using var k = ECDsa.Create(); k.ImportSubjectPublicKeyInfo(Convert.FromBase64String(Key), out _);
            return k.VerifyData(Encoding.UTF8.GetBytes($"finishbell-update-1\n{r.Version}\n{r.Size}\n{r.Hash}\n{r.Notes}"), Convert.FromBase64String(signature), HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
        }
        catch (Exception e) when (e is FormatException or CryptographicException) { return false; }
    }

    static HttpClient Http(TimeSpan timeout) { var c = new HttpClient { Timeout = timeout }; c.DefaultRequestHeaders.UserAgent.ParseAdd("update-check"); return c; }

    // ---- getting it ----

    /// <summary>Downloads the update and installs it once nothing is running. Safe from any thread.</summary>
    public async Task Get(bool byHand)
    {
        // Looked at again first: the page may have moved on since the last look, and the two files must belong together.
        await Check();
        var r = await Ui(() =>
        {
            if (_step != Step.Idle || _problem.Length > 0 || _new == null) { if (byHand && _problem.Length > 0) hub.Say("update", _problem, Phase.Failed); return null; }
            if (!System.IO.File.Exists(Path.Combine(App, "installed.txt"))) { Fail("This copy was not put here by the installer, so it cannot update itself", byHand); return null; }
            hub.Untell("update"); _step = Step.Downloading; _got = 0; _byHand = byHand; return _new;
        });
        if (r == null) return;
        string? bad = null;
        try { await Download(r, p => hub.Post(() => { if (_step != Step.Downloading) return; _got = p; if (_byHand) hub.Upsert("update", new() { ["title"] = $"{Finishbell.App.Name} {r.Version}", ["icon"] = "update", ["detail"] = "Downloading the update", ["progress"] = p }); })); }
        catch (InvalidDataException e) { bad = e.Message; }
        catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException or UnauthorizedAccessException) { Log.Write("update: " + e.Message); bad = "The update could not be downloaded"; }
        hub.Post(() =>
        {
            hub.Forget("update"); if (bad != null) { _step = Step.Idle; Fail(bad, byHand); return; }
            _step = Step.Waiting; _calm = 0; Log.Write($"update {r.Version} downloaded");
            if (quiet(_byHand) && _byHand) Install(); else if (_byHand) hub.Say("update", "It will update when your work is done", Phase.Running);
        });
    }

    void Fail(string why, bool say) { _problem = why; Log.Write("update: " + why); if (say) hub.Say("update", why, Phase.Failed); }

    static async Task Download(Release r, Action<double> progress)
    {
        Directory.CreateDirectory(Folder); string part = File + ".part"; using var c = Http(Timeout.InfiniteTimeSpan); using var stall = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using (var a = await c.GetAsync(Feed + Setup, HttpCompletionOption.ResponseHeadersRead, stall.Token))
        {
            a.EnsureSuccessStatusCode(); using var from = await a.Content.ReadAsStreamAsync(stall.Token); using var to = System.IO.File.Create(part);
            var b = new byte[1 << 16]; long got = 0; var told = Stopwatch.StartNew(); progress(0);
            while (await from.ReadAsync(b, stall.Token) is > 0 and var n)
            {
                if ((got += n) > r.Size) break; await to.WriteAsync(b.AsMemory(0, n), stall.Token); stall.CancelAfter(TimeSpan.FromSeconds(30)); // as long as something arrives, it may take its time
                if (told.ElapsedMilliseconds > 150) { told.Restart(); progress((double)got / r.Size); }
            }
        }
        using (var s = System.IO.File.OpenRead(part)) if (!Fits(s, r)) { s.Dispose(); System.IO.File.Delete(part); throw new InvalidDataException("The download was not the real one, so it was thrown away"); }
        System.IO.File.Move(part, File, true);
    }
    static bool Fits(Stream s, Release r) => s.Length == r.Size && Convert.ToHexStringLower(SHA256.HashData(s)) == r.Hash;

    // ---- installing it ----

    void Install()
    {
        var r = _new!; _step = Step.Installing; set.UpdateTried = r.Version; set.Save(); Log.Write($"installing {r.Version}");
        _ = Task.Run(async () =>
        {
            string? bad = null;
            try
            {
                // Checked once more, and held so that nothing can swap it between the check and the start. It may have waited for hours.
                using var hold = new FileStream(File, FileMode.Open, FileAccess.Read, FileShare.Read); if (!Fits(hold, r)) throw new InvalidDataException("The download was changed on this PC, so it was not used");
                System.IO.File.Delete(Result);
                using var p = Process.Start(new ProcessStartInfo(File) { UseShellExecute = false, WorkingDirectory = Folder, ArgumentList = { "/update", "/dir=" + App, "/result=" + Result } })!;
                await p.WaitForExitAsync(); // it asks this copy to close along the way, so getting past here means that it gave up before that
                bad = "The update could not be installed";
            }
            catch (InvalidDataException e) { bad = e.Message; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { Log.Write("update: " + e.Message); bad = "The update could not be started"; }
            hub.Post(() => { _step = Step.Idle; Read(); Fail(bad, _byHand); _news = null; });
        });
    }

    /// <summary>What the installer left behind, once.</summary>
    void Read()
    {
        try
        {
            if (!System.IO.File.Exists(Result)) return; var l = System.IO.File.ReadAllLines(Result); System.IO.File.Delete(Result);
            if (l is ["ok", ..]) { Log.Write("updated to " + Mine); _news = ($"Updated to {Mine}", Phase.Done); } else { Log.Write("installer: " + string.Join(' ', l)); _problem = "The update could not be installed"; _news = (_problem, Phase.Failed); }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>At the start: add-ons that live in other programs' folders are copies, and have to follow the version of this one.</summary>
    public void Start()
    {
        Read(); if (set.LastVersion == Mine) return; set.LastVersion = Mine; set.Save(); Task.Run(Connect.Refresh);
    }

    /// <summary>Once a second.</summary>
    public void Tick()
    {
        if (++_age == 2 && _news is { } n) { hub.Say("update", n.Text, n.Phase); _news = null; }
        if (_age == 15 && _step == Step.Idle) try { if (Directory.Exists(Folder)) Directory.Delete(Folder, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        if (_step == Step.Waiting) { if (!quiet(_byHand)) _calm = 0; else if (++_calm > (_byHand ? 2 : Testing ? 4 : 60)) Install(); }
        if (!set.UpdateCheck || !Possible || _step != Step.Idle || DateTime.UtcNow < _next) return; _next = DateTime.UtcNow.AddHours(1); _ = Daily();
    }

    async Task Daily()
    {
        await Check();
        hub.Post(() =>
        {
            if (_new == null || _step != Step.Idle) return;
            // By itself it tries each version once. If that one fails, it is left to you.
            if (set.UpdateAuto && set.UpdateTried != Newer && System.IO.File.Exists(Path.Combine(App, "installed.txt"))) { _ = Get(false); return; }
            if (set.UpdateTold != Newer) Offer(true);
        });
    }

    Task<T> Ui<T>(Func<T> f) { var t = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously); hub.Post(() => { try { t.SetResult(f()); } catch (Exception e) { t.SetException(e); } }); return t.Task; }
}
