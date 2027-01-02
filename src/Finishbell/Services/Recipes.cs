using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Finishbell.Services;

/// <summary>
/// One small text file that says how to follow one app: what its window title or its own log looks like when work starts, moves and ends.
/// It can only read. Nothing in it is ever run, and nothing it names is ever written to.
/// </summary>
sealed class Recipe
{
    /// <summary>The order in which a line is looked at. Any pattern may carry any of the named groups.</summary>
    static readonly string[] Steps = ["start", "name", "total", "progress", "why", "stopped", "failed", "done"];
    static readonly string[] Groups = ["key", "name", "detail", "percent", "now", "all", "left", "why", "open"];
    public string Id = "", Name = "", About = "", Icon = "task", LogFile = "", Gone = "done", Closed = "failed", Problem = ""; public string[] Apps = []; public double After = 5; public bool Shipped; public int Slow;
    public readonly Dictionary<string, Regex> Log = [], Title = [];

    public static Recipe Read(string id, string text)
    {
        var r = new Recipe { Id = id, Name = id }; JsonObject o;
        try { o = JsonNode.Parse(text, null, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) as JsonObject ?? throw new JsonException("it has to start with {"); _ = o.Count; }
        catch (Exception e) when (e is JsonException or ArgumentException) { r.Problem = e is JsonException { LineNumber: { } n } ? $"Line {n + 1} is not proper JSON. A backslash has to be written twice" : "It is not proper JSON: " + e.Message; return r; }
        string? Bad()
        {
            foreach (var (k, _) in o) if (k is not ("name" or "about" or "app" or "icon" or "after" or "log" or "title" or "closed")) return $"“{k}” is not a word it knows";
            r.Name = Hub.Clip(Hub.Str(o, "name"), 40) ?? ""; if (r.Name.Length == 0) return "“name” is missing"; r.About = Hub.Clip(Hub.Str(o, "about"), 160) ?? ""; r.Icon = Hub.Str(o, "icon") ?? "task"; r.After = Math.Clamp(Hub.Num(o, "after") ?? 5, 0, 600); r.Closed = Hub.Str(o, "closed") ?? "failed"; if (r.Closed is not ("failed" or "done" or "stopped")) return "“closed” is failed, done or stopped";
            r.Apps = [.. (o["app"] is JsonArray a ? a.Select(x => x is JsonValue v && v.TryGetValue(out string? s) ? s : "") : [Hub.Str(o, "app") ?? ""]).Select(x => Regex.Replace(x.Trim(), @"\.exe$", "", RegexOptions.IgnoreCase)).Where(x => x.Length > 0).Take(10)]; if (r.Apps.Any(x => x.IndexOfAny(['\\', '/', '*']) >= 0)) return "“app” is the program’s name without its folder, such as HandBrake";
            if (o["log"] is null && o["title"] is null) return "It needs “log” or “title”"; foreach (var k in new[] { "log", "title" }) if (o[k] is { } x and not JsonObject) return $"“{k}” holds patterns in {{ }}";
            if (o["log"] is JsonObject l)
            {
                r.LogFile = Environment.ExpandEnvironmentVariables(Hub.Str(l, "file") ?? "").Replace('/', '\\'); if (r.LogFile.Length == 0) return "“log” needs “file”"; if (!Regex.IsMatch(r.LogFile, @"^[A-Za-z]:\\") || r.LogFile.Contains("..") || r.LogFile.Contains('%')) return "“file” has to be a full path on this PC, such as %APPDATA%\\\\App\\\\log.txt";
                if (Patterns(l, r.Log, "log", "file") is { } no) return no; if (!r.Log.ContainsKey("start") && !r.Log.ContainsKey("done") && !r.Log.ContainsKey("failed")) return "“log” needs “start”, “done” or “failed”"; if (r.Log.ContainsKey("start") && !r.Log.ContainsKey("done") && r.Closed != "done") return "“log” needs “done”, or nobody will know when it ends";
            }
            if (o["title"] is JsonObject t)
            {
                r.Gone = Hub.Str(t, "gone") ?? "done"; if (r.Gone is not ("failed" or "done" or "stopped")) return "“gone” is failed, done or stopped"; if (r.Apps.Length == 0) return "“title” needs “app”, so that no other window is taken for it"; if (Patterns(t, r.Title, "title", "gone") is { } no) return no; if (!r.Title.ContainsKey("start") && !r.Title.ContainsKey("progress")) return "“title” needs “start” or “progress”";
            }
            return null;
        }
        try { r.Problem = Bad() ?? ""; } catch (InvalidOperationException) { r.Problem = "A value is not of the kind it should be"; } return r;
    }
    static string? Patterns(JsonObject o, Dictionary<string, Regex> to, string where, string also)
    {
        foreach (var (k, v) in o)
        {
            if (k == also) continue; if (Array.IndexOf(Steps, k) < 0) return $"“{k}” is not a word “{where}” knows"; if (v is not JsonValue jv || !jv.TryGetValue(out string? p) || p.Length == 0) return $"“{k}” in “{where}” has to be a pattern"; if (p.Length > 1000) return $"“{k}” in “{where}” is too long";
            try { var x = new Regex(p, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(60)); if (x.GetGroupNames().FirstOrDefault(g => !char.IsAsciiDigit(g[0]) && Array.IndexOf(Groups, g) < 0) is { } odd) return $"“{k}” in “{where}” has a part called “{odd}”, which means nothing here"; to[k] = x; } catch (ArgumentException e) { return $"The pattern “{k}” in “{where}” does not work: {e.Message}"; }
        }
        return null;
    }

    public sealed class Work { public string Key = "", Name = "", Detail = "", Why = "", Open = "", State = "running"; public double? Progress, Left; public double All; public DateTime Since = DateTime.UtcNow; public bool Shown, Begun; public int Id; /** <summary>One that never said how it ended, because the next one began.</summary> */ public Work? Before; }
    static int _ids;

    /// <summary>Looks at one line, or one window title. Gives back the work it was about, if it was about any.</summary>
    public Work? Look(Dictionary<string, Regex> by, string line, List<Work> works)
    {
        Work? w = null; if (line.Length > 4000) line = line[..4000];
        foreach (var step in Steps)
        {
            if (!by.TryGetValue(step, out var re)) continue; Match m; try { m = re.Match(line); } catch (RegexMatchTimeoutException) { if (++Slow >= 5) Problem = $"The pattern “{step}” takes too long, so it was switched off"; continue; } if (!m.Success) continue;
            string G(string g) => m.Groups[g] is { Success: true } x ? x.Value.Trim() : ""; string key = G("key"); w = key.Length > 0 ? works.FirstOrDefault(x => x.Key == key) : w ?? works.LastOrDefault();
            if (step == "start") { if (w == null || key.Length == 0 && by == Log) { var old = w; if (w != null) works.Remove(w); works.Add(w = new Work { Key = key, Begun = true, Id = ++_ids, Before = old }); } }
            if (w == null) { if (step is not ("done" or "failed") && !(by == Title && step == "progress")) continue; works.Add(w = new Work { Key = key, Id = ++_ids, Begun = by == Title }); }
            if (G("name") is { Length: > 0 } nm) w.Name = nm; if (G("detail") is { Length: > 0 } d) w.Detail = d; if (G("why") is { Length: > 0 } y) w.Why = y.Replace('_', ' '); if (G("open") is { Length: > 0 } op) w.Open = op.Replace('/', '\\');
            if (Number(G("all")) is { } all and > 0) w.All = all; if (Number(G("percent")) is { } pc) w.Progress = Math.Clamp(pc / 100, 0, 1); else if (Number(G("now")) is { } now && w.All > 0) w.Progress = Math.Clamp(now / w.All, 0, 1); if (G("left") is { Length: > 0 } left && Seconds(left) is { } sec) w.Left = sec;
            if (step is "stopped" or "failed" or "done") { w.State = step; break; }
        }
        return w;
    }
    static double? Number(string s) { if (s.Length == 0) return null; s = s.Replace(" ", "").Replace("\u00a0", ""); if (Regex.IsMatch(s, @"^\d{1,3}([.,]\d{3})+$") && s.Length > 6) s = s.Replace(",", "").Replace(".", ""); return double.TryParse(s.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && double.IsFinite(v) ? v : null; }
    /// <summary>"95" are seconds; "1:02:03" and "02:03" are what they look like.</summary>
    static double? Seconds(string s) { double t = 0; foreach (var p in s.Split(':')) { if (Number(p) is not { } n) return null; t = t * 60 + n; } return t < 1e6 ? t : null; }
}

/// <summary>Follows apps by the recipes that came along and the ones in the data folder.</summary>
sealed class Recipes(Hub hub, Settings set)
{
    static bool Testing => Environment.GetEnvironmentVariable("FINISHBELL_TEST") == "1";
    public static string Own => Path.Combine(Settings.Data, "recipes"); static string Shipped => Path.Combine(AppContext.BaseDirectory, "recipes");
    sealed class Followed { public required Recipe R; public readonly List<Recipe.Work> Works = []; public string File = "", Rest = ""; public long At; public Encoding Enc = Encoding.UTF8; public DateTime Next, Said; public bool First = true, Runs; }
    sealed class Windowed { public required Recipe R; public readonly List<Recipe.Work> Works = []; public DateTime Seen = DateTime.UtcNow; public bool Ended; }
    volatile List<Recipe> _all = []; readonly Dictionary<string, Followed> _logs = []; readonly Dictionary<nint, Windowed> _wins = []; string _stamp = "-"; DateTime _looked; readonly Dictionary<string, (string Stamp, Recipe R)> _read = [];

    public List<Recipe> All => _all; public bool On(Recipe r) => r.Problem.Length == 0 && !set.RecipesOff.Contains(r.Id);
    public bool AnyTitles => _all.Any(r => r.Title.Count > 0 && On(r));

    /// <summary>Reads the files again when one of them changed. One of your own takes the place of a shipped one with the same name.</summary>
    void Load()
    {
        if (DateTime.UtcNow - _looked < TimeSpan.FromSeconds(Testing ? 1 : 4)) return; _looked = DateTime.UtcNow; var files = new List<(FileInfo F, bool Mine)>();
        foreach (var (dir, mine) in new[] { (Own, true), (Shipped, false) }) if (Directory.Exists(dir)) files.AddRange(new DirectoryInfo(dir).EnumerateFiles("*.json").OrderBy(f => f.Name).Take(200).Select(f => (f, mine)));
        string stamp = string.Join('|', files.Select(f => f.F.FullName + f.F.LastWriteTimeUtc.Ticks + "," + f.F.Length)); if (stamp == _stamp) return; _stamp = stamp; var l = new List<Recipe>();
        foreach (var (f, mine) in files)
        {
            string id = Path.GetFileNameWithoutExtension(f.Name).ToLowerInvariant(); if (l.Any(r => r.Id == id)) continue; string one = $"{f.LastWriteTimeUtc.Ticks},{f.Length}"; if (_read.TryGetValue(f.FullName, out var had) && had.Stamp == one) { l.Add(had.R); continue; } Recipe r; try { r = f.Length > 64 << 10 ? new() { Id = id, Name = f.Name, Problem = "It is too large" } : Recipe.Read(id, File.ReadAllText(f.FullName)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _stamp = "-"; r = new() { Id = id, Name = f.Name, Problem = e.Message }; }
            r.Shipped = !mine; l.Add(r); if (_stamp != "-") _read[f.FullName] = (one, r);
        }
        // Only what follows a file that changed starts over.
        foreach (var (k, f) in _logs.Where(x => !l.Contains(x.Value.R)).ToList()) { foreach (var w in f.Works.Where(w => w.Shown)) Drop(f.R, w); _logs.Remove(k); } foreach (var (h, v) in _wins.Where(x => !l.Contains(x.Value.R)).ToList()) { foreach (var w in v.Works.Where(w => w.Shown)) Drop(v.R, w); _wins.Remove(h); } _all = l;
    }

    public void Tick()
    {
        Load(); foreach (var r in _all)
        {
            if (r.Log.Count == 0) continue; if (!On(r)) { if (_logs.Remove(r.Id, out var off)) foreach (var w in off.Works.Where(w => w.Shown)) Drop(r, w); continue; }
            if (!_logs.TryGetValue(r.Id, out var f)) _logs[r.Id] = f = new() { R = r }; try { Follow(f); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    // ---- an app's own log ----

    const int Most = 2 << 20;
    void Follow(Followed f)
    {
        var now = DateTime.UtcNow; var r = f.R;
        // Looking for a running program costs far more than looking at a file. While the log stands still and nothing is under way, it need not be known.
        if (now >= f.Next && !f.First && f.Works.Count == 0 && f.File.Length > 0 && Newest(r.LogFile) is { } same && same.FullName == f.File && same.Length == f.At) f.Next = now.AddSeconds(Testing ? 1 : 6);
        if (now >= f.Next)
        {
            f.Next = now.AddSeconds(Testing ? 1 : 6); bool runs = r.Apps.Length == 0 || r.Apps.Any(a => Watch.PidOf(a) != 0);
            if (f.Runs && !runs) { Read(f, true); foreach (var w in f.Works.ToList()) { w.State = r.Closed; if (w.Why.Length == 0) w.Why = "It closed before finishing"; Out(r, w, f.Works); } } f.Runs = runs;
            // Closed: only remember how far its log is, so that the next start does not tell old news.
            if (!runs) { var shut = Newest(r.LogFile); if (shut != null && shut.FullName != f.File) f.Enc = EncodingOf(shut.FullName); (f.File, f.At, f.Rest, f.First) = (shut?.FullName ?? "", shut?.Length ?? 0, "", false); return; }
            if (Newest(r.LogFile) is { } newest && newest.FullName != f.File)
            {
                // What is under way already is worth showing. What ended before anybody looked is not.
                bool late = f.First && (now - newest.CreationTimeUtc).TotalSeconds > 20; f.File = newest.FullName; f.Rest = ""; f.Enc = EncodingOf(f.File); f.At = late ? Math.Max(0, newest.Length - Most) : 0; f.First = false;
                if (late) { bool live = now - newest.LastWriteTimeUtc < TimeSpan.FromMinutes(5); f.Works.Clear(); Read(f, false); f.Works.RemoveAll(w => !live || w.State != "running"); foreach (var w in f.Works) w.Since = now; f.Rest = ""; }
            }
        }
        if (f.File.Length == 0) return; Read(f, true); bool again = now - f.Said > TimeSpan.FromMinutes(5); if (again) f.Said = now; foreach (var w in f.Works) if (w.Begun && (now - w.Since).TotalSeconds >= r.After && (!w.Shown || again)) Show(r, w);
    }
    void Read(Followed f, bool aloud)
    {
        if (f.File.Length == 0) return; var i = new FileInfo(f.File); if (!i.Exists || i.Length == f.At) return; if (i.Length < f.At) { f.At = 0; f.Rest = ""; } // it began anew
        bool cut = false; if (i.Length - f.At > Most) { f.At = i.Length - Most; f.Rest = ""; cut = true; } if (f.Enc is UnicodeEncoding && f.At % 2 == 1) f.At++;
        using var s = new FileStream(f.File, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); s.Position = f.At; var b = new byte[i.Length - f.At]; int n = s.ReadAtLeast(b, b.Length, false);
        // Only whole lines: the rest is read again once its end is there. That also keeps letters of several bytes in one piece.
        byte[] end = f.Enc.GetBytes("\n"); int k = b.AsSpan(0, n).LastIndexOf(end); if (f.Enc is UnicodeEncoding) while (k > 0 && k % 2 == 1) k = b.AsSpan(0, k).LastIndexOf(end); if (k < 0) { if (n >= 1 << 20) f.At += n; return; } f.At += k + end.Length;
        foreach (var line in Lines(f.Enc.GetString(b, 0, k), cut)) { if (f.R.Problem.Length > 0) return; if (f.R.Look(f.R.Log, line, f.Works) is { } w) Out(f.R, w, f.Works, aloud); }
    }
    static IEnumerable<string> Lines(string s, bool cut) => s.Split('\n').Skip(cut ? 1 : 0).SelectMany(l => l.TrimEnd('\r').Split('\r')).Where(l => l.Length > 0);
    static Encoding EncodingOf(string file)
    {
        using var s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); Span<byte> b = stackalloc byte[256]; int n = s.ReadAtLeast(b, 256, false); if (n >= 2 && (b[0] == 0xFF && b[1] == 0xFE)) return Encoding.Unicode; int zero = 0; for (int i = 1; i < n; i += 2) if (b[i] == 0) zero++; return n > 20 && zero > n / 4 ? Encoding.Unicode : Encoding.UTF8;
    }

    /// <summary>The newest file a path with * in it leads to. A * may stand for a folder's name too, once.</summary>
    internal static FileInfo? Newest(string path)
    {
        var parts = path.Split('\\'); IEnumerable<DirectoryInfo> dirs = [new DirectoryInfo(parts[0] + "\\")]; var quiet = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        foreach (var p in parts[1..^1]) { if (p.Length == 0) continue; var l = new List<DirectoryInfo>(); foreach (var d in dirs) { if (p.Contains('*')) l.AddRange(d.EnumerateDirectories(p, quiet).Take(100)); else { var x = new DirectoryInfo(Path.Combine(d.FullName, p)); if (x.Exists) l.Add(x); } } dirs = l.OrderByDescending(d => d.LastWriteTimeUtc).Take(20).ToList(); if (l.Count == 0) return null; }
        string rx = "^" + Regex.Escape(parts[^1]).Replace("\\*", ".*").Replace("\\?", ".") + "$"; // Windows itself lets "*.log" also mean "x.log1" in places
        return dirs.SelectMany(d => d.EnumerateFiles(parts[^1], quiet)).Where(f => Regex.IsMatch(f.Name, rx, RegexOptions.IgnoreCase)).MaxBy(f => f.LastWriteTimeUtc);
    }

    // ---- a window's title ----

    /// <returns>Whether a recipe speaks for this window, so that nobody else has to guess.</returns>
    public bool Title(nint h, string text, string app)
    {
        foreach (var r in _all)
        {
            if (r.Title.Count == 0 || !On(r) || !r.Apps.Contains(app, StringComparer.OrdinalIgnoreCase)) continue; var now = DateTime.UtcNow; bool had = _wins.TryGetValue(h, out var v); v ??= new() { R = r };
            var w = r.Look(r.Title, text, v.Works); if (w == null) { if (had && now - v.Seen > TimeSpan.FromSeconds(3)) { _wins.Remove(h); foreach (var x in v.Works.ToList()) { x.State = x.Progress is { } p and < .9 && r.Gone == "done" ? "stopped" : r.Gone; Out(r, x, v.Works); } } return true; }
            v.Seen = now; if (!had) _wins[h] = v; if (w.State != "running" && v.Ended) { v.Works.Clear(); return true; } v.Ended = w.State != "running"; w.Id = (int)(h & 0x7fffffff); if (w.State == "running" && (now - w.Since).TotalSeconds >= r.After) Show(r, w, h); else Out(r, w, v.Works); return true; // one that says "Failed" for an hour says it once
        }
        return false;
    }
    /// <summary>Windows that are gone altogether: near the end that means finished, otherwise somebody closed it.</summary>
    public void Over(HashSet<nint> open) { foreach (var (h, v) in _wins.Where(x => !open.Contains(x.Key)).ToList()) { _wins.Remove(h); foreach (var w in v.Works.ToList()) { w.State = w.Progress >= .95 ? "done" : "stopped"; Out(v.R, w, v.Works); } } }

    // ---- to the island ----

    static string IdOf(Recipe r, Recipe.Work w) => $"recipe-{r.Id}-{w.Id}";
    void Drop(Recipe r, Recipe.Work w) { string id = IdOf(r, w); hub.Post(() => hub.Forget(id)); }
    void Out(Recipe r, Recipe.Work w, List<Recipe.Work> all, bool aloud = true)
    {
        if (w.State != "running") all.Remove(w); if (!aloud) return; if (w.Before is { } b) { w.Before = null; if (b.Shown) Drop(r, b); }
        if (w.State == "running") { if (w.Shown) Show(r, w); return; } if (w.State == "stopped" || w.State == "done" && w.Begun && !w.Shown) { if (w.Shown) Drop(r, w); return; } // over before it was worth a word
        string id = IdOf(r, w); var o = new JsonObject { ["title"] = w.Name.Length > 0 ? w.Name : r.Name, ["icon"] = r.Icon, ["state"] = w.State }; if (w.State == "failed") o["detail"] = w.Why.Length > 0 ? char.ToUpperInvariant(w.Why[0]) + w.Why[1..] : r.Name; else o["note"] = r.Name; if (w.Open.Length > 0) o["open"] = w.Open; hub.Post(() => hub.Upsert(id, o));
    }
    void Show(Recipe r, Recipe.Work w, nint h = 0)
    {
        var o = new JsonObject { ["title"] = w.Name.Length > 0 ? w.Name : r.Name, ["icon"] = r.Icon, ["detail"] = w.Detail.Length > 0 ? w.Detail : w.Name.Length > 0 ? r.Name : "" }; if (!w.Shown) { o["state"] = "running"; o["elapsed"] = Math.Max(1, (DateTime.UtcNow - w.Since).TotalSeconds); } w.Shown = true;
        if (w.Progress is { } p) o["progress"] = Math.Min(p, .99); if (w.Left is { } l) o["eta"] = l; if (h != 0) o["window"] = (long)h; string id = IdOf(r, w); hub.Post(() => hub.Upsert(id, o));
    }

    // ---- settings, and trying one out ----

    public JsonObject Json() => new() { ["folder"] = Own, ["recipes"] = new JsonArray([.. _all.Select(r => (JsonNode)new JsonObject { ["id"] = r.Id, ["name"] = r.Name, ["about"] = r.About, ["shipped"] = r.Shipped, ["on"] = On(r), ["problem"] = r.Problem })]) };

    /// <summary>The page that explains recipes. It also goes into the folder for your own, where somebody looks first.</summary>
    public static string Guide() { try { return File.ReadAllText(Path.Combine(Shipped, "README.md")); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return ""; } }
    public static void MakeFolder() { Directory.CreateDirectory(Own); string f = Path.Combine(Own, "How to write a recipe.txt"), g = Guide(); if (g.Length > 0 && !File.Exists(f)) File.WriteAllText(f, g.ReplaceLineEndings("\r\n")); }

    /// <summary>What a recipe would have said about a log that is already written, or about some window titles.</summary>
    public static JsonObject Try(string text, string? log, string[] titles)
    {
        var r = Recipe.Read("test", text); var o = new JsonObject { ["name"] = r.Name, ["problem"] = r.Problem }; if (r.Problem.Length > 0) return o; var by = titles.Length > 0 ? r.Title : r.Log; if (by.Count == 0) { o["problem"] = titles.Length > 0 ? "It has no “title” part" : "It has no “log” part"; return o; }
        string from = titles.Length > 0 ? "" : log is { Length: > 0 } ? Path.GetFullPath(log) : Newest(r.LogFile)?.FullName ?? ""; IEnumerable<string> lines = titles;
        if (titles.Length == 0) { if (from.Length == 0) { o["problem"] = "There is no file like " + r.LogFile + " on this PC"; return o; } if (from.StartsWith(@"\\", StringComparison.Ordinal) || !File.Exists(from)) { o["problem"] = "There is no file " + from; return o; } o["file"] = from; var enc = EncodingOf(from); lines = Lines(enc.GetString(Whole(from)), false); }
        var works = new List<Recipe.Work>(); var said = new JsonArray(); var seen = new Dictionary<int, (JsonObject J, int N)>(); int n = 0, hits = 0;
        foreach (var line in lines)
        {
            n++; var w = r.Look(by, line, works); if (r.Problem.Length > 0) { o["problem"] = r.Problem; break; } if (w == null) continue; hits++;
            if (!seen.TryGetValue(w.Id, out var s)) { if (said.Count >= 200) break; s = (new JsonObject { ["line"] = n }, 0); said.Add((JsonNode)s.J); } if (w.Progress != null && w.Progress != (double?)s.J["progress"]) s.N++; seen[w.Id] = s;
            s.J["name"] = w.Name; s.J["state"] = w.State; s.J["progress"] = w.Progress; s.J["steps"] = s.N; s.J["why"] = w.Why; s.J["detail"] = w.Detail; s.J["until"] = n; if (w.State != "running") works.Remove(w);
        }
        o["lines"] = n; o["hits"] = hits; o["found"] = said; if ((string?)o["problem"] is { Length: > 0 }) return o;
        var b = new StringBuilder($"{r.Name}: {n} {(titles.Length > 0 ? "titles" : "lines")} read, {hits} of them mean something."); foreach (var x in said) b.Append($"\n  {(string?)x!["state"],-8} {((string?)x["name"] is { Length: > 0 } nm ? nm : r.Name)}{(x["progress"] is JsonValue pv ? $", {(double)pv:P0} after {(int)x["steps"]!} steps" : "")}{((string?)x["why"] is { Length: > 0 } y ? $" ({y})" : "")}{((int)x["line"]! == (int)x["until"]! ? $"  [line {x["line"]}]" : $"  [lines {x["line"]} to {x["until"]}]")}");
        if (said.Count == 0) b.Append("\n  It would have shown nothing."); o["text"] = b.ToString(); return o;
    }
    static byte[] Whole(string f) { using var s = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); s.Position = Math.Max(0, s.Length - (32 << 20)) & ~1L; var b = new byte[s.Length - s.Position]; s.ReadAtLeast(b, b.Length, false); return b; }
}
