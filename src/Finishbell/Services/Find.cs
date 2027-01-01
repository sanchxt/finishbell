using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Windows.Storage;
using Windows.Storage.Search;
using FileAttributes = System.IO.FileAttributes;

namespace Finishbell.Services;

enum Sort { App, Window, File, Folder, Sum, Page, Do, Web, Inside }
/// <param name="Id">The same the next time, so what somebody usually chooses can be remembered.</param>
/// <param name="What">What is opened: a file, an app, an address.</param>
sealed record Found(string Id, Sort Sort, string Title, string Detail, string What, string Glyph = "", Action? Go = null)
{
    public int Score; public string Side = ""; public nint Window; /// <summary>Its name is only close to what was typed.</summary>
    public bool Near; public bool IsFile => Sort is Sort.File or Sort.Folder or Sort.Inside;
}
/// <summary>Something this app or the PC can do at once.</summary>
sealed record Deed(string Id, string Title, string Words, string Glyph, string Detail, Action Do);

/// <summary>
/// One line for everything on the PC: apps, open windows, files, folders, settings, sums, words inside documents. Everything is looked up here.
/// The last row can hand the words to a search engine, and only choosing it does.
/// </summary>
sealed partial class Find(Hub hub, Settings set, FileList names, Func<List<Deed>> deeds)
{
    // All of this belongs to the thread that draws.
    public bool On { get; private set; } public string Text { get; private set; } = ""; public Only Filter { get; private set; } public List<Found> Rows { get; private set; } = []; public int At, Top; public string Note { get; private set; } = ""; public double Ms { get; private set; } /// <summary>What the rows are the answer to.</summary>
    public string Answered { get; private set; } = ""; public Only AnsweredKind { get; private set; }
    public bool Grid => Filter == Only.Images; public Found? Now => At >= 0 && At < Rows.Count ? Rows[At] : null;
    CancellationTokenSource _stop = new(); int _turn; DateTime _again; bool _listening; List<Deed> _deeds = [];
    // Made once and then only read, so any thread may look.
    volatile List<Apps.AppInfo> _apps = []; DateTime _appsAt; volatile List<(nint Window, string Title, string App)> _windows = []; volatile List<string> _recent = []; volatile Dictionary<string, Pick> _picks = []; bool _loaded;

    sealed class Pick { public Sort Sort; public string Title = "", Detail = "", What = ""; public int Count; public DateTime Last; public List<string> Typed = []; }
    static string PicksFile => Path.Combine(Settings.Data, "picks.json");

    public void Start(string text = "")
    {
        On = true; Text = text; Filter = Only.All; Rows = []; At = Top = 0; Note = ""; _deeds = set.SearchDo ? deeds() : []; if (!_loaded) { _loaded = true; LoadPicks(); } if (!_listening) { _listening = true; names.Changed += () => hub.Post(Grown); }
        if (set.SearchFiles) names.Open(); bool apps = DateTime.UtcNow - _appsAt > TimeSpan.FromMinutes(5); if (apps) _appsAt = DateTime.UtcNow;
        // The list of a moment ago is there at once; a fresh one takes its place when it is ready.
        Task.Run(() => { _windows = Apps.Open(); if (apps) _apps = Apps.Installed(); _recent = Apps.Recent(); hub.Post(() => Look(true)); }); Look(false);
    }
    public void End() { On = false; _stop.Cancel(); Rows = []; Text = ""; names.Close(); }
    public void Type(string t) { if (!On || t == Text) return; Text = t; At = Top = 0; Look(false); }
    public void Only_(Only f) { if (f == Filter) return; Filter = f; At = Top = 0; Look(false); }
    /// <summary>The list of files got longer or newer. While the drives are read for the first time that happens all the time, so not at every turn.</summary>
    void Grown() { if (!On) return; var now = DateTime.UtcNow; if (names.Reading && now - _again < TimeSpan.FromSeconds(1.5)) { Say(); return; } _again = now; Look(true); }
    void Say() { string n = names.Reading ? $"Reading your drives for the first time. {names.Count:n0} names so far" : ""; if (n != Note) { Note = n; hub.Touch(); } }

    /// <param name="same">The question did not change, only what is known, so the row that is selected stays selected.</param>
    void Look(bool same)
    {
        if (!On) return; _stop.Cancel(); _stop = new(); var stop = _stop.Token; int turn = ++_turn; string text = Text; var only = Filter; var list = _deeds; Say(); var w = Stopwatch.StartNew();
        void Put(List<Found> l, bool keep) => hub.Post(() => { if (turn != _turn || !On) return; var was = keep ? Now?.Id : null; Rows = l; Answered = text; AnsweredKind = only; int i = was == null ? -1 : l.FindIndex(x => x.Id == was); if (i >= 0) At = i; At = Math.Clamp(At, 0, Math.Max(0, l.Count - 1)); Top = Math.Clamp(Top, 0, At); if (!keep) Ms = w.Elapsed.TotalMilliseconds; hub.Touch(); });
        Task.Run(async () =>
        {
            try
            {
                var l = Gather(text, only, list, stop); if (stop.IsCancellationRequested) return; Put(l, same);
                // Only now the disk is asked, which may have to wake up: what is gone is left out.
                var real = Check(l, stop); if (stop.IsCancellationRequested) return; Put(real, true);
                // No file is called like that, so those come that are called nearly like that.
                if (set.SearchFiles && only != Only.Apps && InFolder(text) == null && !l.Any(x => x.IsFile || x.Sort == Sort.Sum))
                {
                    var near = Check([.. names.Near(text, only, 12, stop).Select(h => FileRow(h.Path, h.Dir) with { Near = true })], stop); if (stop.IsCancellationRequested) return;
                    if (near.Count > 0) { int w0 = real.FindIndex(x => x.Sort == Sort.Web); if (w0 < 0) w0 = real.Count; Put(real = [.. real[..w0], .. near, .. real[w0..]], true); }
                }
                if (!set.SearchInside || only is not (Only.All or Only.Files) || text.Trim().Length < 3 || InFolder(text) != null || l.Any(x => x.Sort == Sort.Sum)) return; await Task.Delay(220, stop); var more = await Inside(text, real, stop);
                if (more.Count == 0 || stop.IsCancellationRequested) return; int at = real.FindIndex(x => x.Sort == Sort.Web); if (at < 0) at = real.Count; Put([.. real[..at], .. more, .. real[at..]], true);
            }
            catch (OperationCanceledException) { }
            catch (Exception e) { Log.Write("search: " + e); }
        }, stop);
    }

    // ---- what fits ----

    List<Found> Gather(string text, Only only, List<Deed> list, CancellationToken stop)
    {
        string q = text.Trim(); if (q.Length == 0) return Before(only); if (InFolder(text) is { } inside) return inside.Where(f => only switch { Only.Folders => f.Sort == Sort.Folder, Only.Files => f.Sort == Sort.File, Only.Images => FileList.IsPicture(f.Title), Only.Apps => false, _ => true }).ToList();
        var l = new List<Found>(); var picks = _picks; bool all = only == Only.All;
        int Known(string id) { if (!set.SearchLearn || !picks.TryGetValue(id, out var p)) return 0; bool typed = p.Typed.Any(t => t.StartsWith(q, StringComparison.OrdinalIgnoreCase) || q.StartsWith(t, StringComparison.OrdinalIgnoreCase)); return (typed ? 480 : 90) + Math.Min(p.Count, 10) * 12; }
        void Add(Found f, int score) { f.Score = score + Known(f.Id); l.Add(f); }
        void Apps_(bool slips) { foreach (var a in _apps) if (Fit(q, a.Name, "", slips) is > 0 and var s) Add(AppRow(a), s + 520 - (a.Name.StartsWith("Uninstall", StringComparison.OrdinalIgnoreCase) && !q.StartsWith("un", StringComparison.OrdinalIgnoreCase) ? 500 : 0)); }
        void Windows_(bool slips) { foreach (var (h, title, app) in _windows) if (Fit(q, title, app, slips) is > 0 and var s) Add(new("window:" + app + title, Sort.Window, title, app, "", "\uE737", () => Win.Focus(h)) { Window = h, Side = "Open window" }, s + 300); }
        void Deeds_(bool slips) { foreach (var d in list) if (Fit(q, d.Title, d.Words, slips) is > 0 and var s) Add(new("do:" + d.Id, Sort.Do, d.Title, d.Detail, "", d.Glyph, d.Do), s + 330); }
        void Pages_(bool slips) { foreach (var p in Pages.All) if (Fit(q, p.Title, p.Words + " settings", slips) is > 0 and var s) Add(new("page:" + p.Link, Sort.Page, p.Title, "Windows settings", "ms-settings:" + p.Link, "\uE713") { Side = "Setting" }, s + 270); }
        if (all || only == Only.Apps) { Apps_(false); Windows_(false); }
        if (all && set.SearchDo)
        {
            Deeds_(false); Pages_(false);
            if (Timer(q) is { } t) Add(new("do:timer", Sort.Do, $"Start a timer for {Fmt(t.Length)}", t.Title.Length > 0 ? t.Title : "It rings on the island", "", "\uE916", () => hub.StartTimer(t.Length, t.Title.Length > 0 ? t.Title : "Timer")), 2400);
        }
        if (l.Count == 0 && (all || only == Only.Apps)) { Apps_(true); Windows_(true); if (all && set.SearchDo) { Deeds_(true); Pages_(true); } } // nothing is called like that, so it may be a slip of the finger
        if (all && set.SearchSums && Sums.Solve(q) is { } sum) Add(new("sum", Sort.Sum, sum.Answer, sum.Ask + "  =", sum.Answer, "\uE8EF") { Side = "Enter copies it" }, 3000);
        if (set.SearchFiles && only != Only.Apps)
        {
            if (only is Only.All or Only.Folders) foreach (var d in Folders) if (Fit(q, Path.GetFileName(d), "") is > 0 and var s && Directory.Exists(d)) Add(FileRow(d, true), s + 460);
            var recent = new HashSet<string>(_recent, StringComparer.OrdinalIgnoreCase); int n = 0;
            foreach (var h in names.Find(q, only, 200, stop)) { if (h.Name.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) && h.Path.Contains(@"\Start Menu\", StringComparison.OrdinalIgnoreCase)) continue; Add(FileRow(h.Path, h.Dir), h.Score + (recent.Contains(h.Path) ? 170 : 0) + (Near(h.Path) ? 60 : 0)); if (++n >= 150) break; }
        }
        l = Spread(l); if (all && l.Count > 60) l.RemoveRange(60, l.Count - 60); if (!all) return l;
        if (Address(q) is { } url) { var f = new Found("web:" + url, Sort.Web, "Open " + q, "In your browser", url, "\uE774"); if (l.Count > 0 && l[0].Score > 900) l.Insert(1, f); else l.Insert(0, f); }
        if (set.SearchWeb.Length > 0 && !(Address(q) != null)) l.Add(new("web", Sort.Web, $"Search {Engine.Name} for “{Hub.Clip(q, 60)}”", "Opens in your browser. Nothing is sent before you choose this", Engine.Url + Uri.EscapeDataString(q), "\uE721"));
        return l;
    }
    /// <summary>The best first. Of things with the very same name three come in their place, the others further down, so that forty icons cannot hide everything else.</summary>
    static List<Found> Spread(List<Found> l)
    {
        var n = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase); var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase); var r = new List<Found>(l.Count);
        foreach (var f in l.OrderByDescending(f => f.Score)) { if (!seen.Add(f.Id)) continue; int k = n[f.Title] = n.GetValueOrDefault(f.Title) + 1; if (k > 3 && f.IsFile) f.Score -= 400; r.Add(f); } return [.. r.OrderByDescending(f => f.Score)];
    }
    static readonly string[] Folders = [.. new[] { Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.MyPictures, Environment.SpecialFolder.MyVideos, Environment.SpecialFolder.MyMusic }.Select(Environment.GetFolderPath).Append(Watch.Downloads()).Where(d => d.Length > 3)];
    (string Name, string Url) Engine => set.SearchWeb switch { "bing" => ("Bing", "https://www.bing.com/search?q="), "duckduckgo" => ("DuckDuckGo", "https://duckduckgo.com/?q="), _ => ("Google", "https://www.google.com/search?q=") };
    static Found AppRow(Apps.AppInfo a) => new("app:" + a.Id, Sort.App, a.Name, "", @"shell:AppsFolder\" + a.Id) { Side = "App" };
    static Found FileRow(string path, bool dir) => new("file:" + path, dir ? Sort.Folder : Sort.File, Path.GetFileName(path.TrimEnd('\\')) is { Length: > 0 } n ? n : path, Where(path), path);

    static readonly string Me = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + "\\"; static readonly string[] Mine = [Me + "Desktop\\", Me + "Documents\\", Me + "Downloads\\", Me + "Pictures\\", Me + "Videos\\", Me + "Music\\", Me + "OneDrive"];
    static bool Near(string p) => Mine.Any(m => p.StartsWith(m, StringComparison.OrdinalIgnoreCase));
    /// <summary>The folder it is in, short enough to read. The end of it says most, so the middle goes first.</summary>
    static string Where(string path)
    {
        string d = Path.GetDirectoryName(path.TrimEnd('\\')) ?? "This PC"; if ((d + "\\").StartsWith(Me, StringComparison.OrdinalIgnoreCase)) d = d.Length + 1 == Me.Length ? "Your user folder" : d[Me.Length..]; return d.Length <= 64 ? d : d[..18] + "…" + d[^44..];
    }

    /// <summary>Nothing typed yet: what was opened lately, here or anywhere else.</summary>
    List<Found> Before(Only only)
    {
        var l = new List<Found>(); var picks = set.SearchLearn ? _picks : []; var apps = _apps; var byId = apps.ToDictionary(a => "app:" + a.Id, StringComparer.Ordinal);
        if (only == Only.Apps) { l.AddRange(picks.Where(p => byId.ContainsKey(p.Key)).OrderByDescending(p => p.Value.Count).Take(5).Select(p => AppRow(byId[p.Key]))); l.AddRange(apps.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).Select(AppRow).Where(a => l.All(x => x.Id != a.Id))); return l; }
        if (only == Only.Images) return [.. names.Find("", Only.Images, 60, default).Select(h => FileRow(h.Path, false))];
        if (only == Only.All) foreach (var (id, p) in picks.OrderByDescending(p => p.Value.Last).Take(6)) { if (p.Sort == Sort.App && byId.TryGetValue(id, out var a)) l.Add(AppRow(a)); else if (p.Sort is Sort.File or Sort.Folder) l.Add(FileRow(p.What, p.Sort == Sort.Folder)); else if (p.Sort == Sort.Page) l.Add(new(id, Sort.Page, p.Title, p.Detail, p.What, "\uE713") { Side = "Setting" }); }
        foreach (var f in _recent) { if (l.Count >= 40) break; if (l.Any(x => x.What.Equals(f, StringComparison.OrdinalIgnoreCase))) continue; bool dir = Path.GetExtension(f).Length == 0 && Directory.Exists(f); if (only == Only.Files && dir || only == Only.Folders && !dir) continue; l.Add(FileRow(f, dir)); } return l;
    }

    /// <summary>A path is typed, or a folder was entered with the right arrow: what is in it, those first that begin with the rest.</summary>
    static List<Found>? InFolder(string text)
    {
        string t = text.TrimStart().Trim('"'); if (t.Length < 3 || !char.IsAsciiLetter(t[0]) || t[1] != ':' || t[2] != '\\' && t[2] != '/') return null; t = t.Replace('/', '\\'); int cut = t.LastIndexOf('\\'); string dir = t[..(cut + 1)], rest = t[(cut + 1)..]; var l = new List<Found>();
        try { foreach (var e in new DirectoryInfo(dir).EnumerateFileSystemInfos()) { if (l.Count >= 3000) break; if ((e.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0 || rest.Length > 0 && !e.Name.Contains(rest, StringComparison.OrdinalIgnoreCase)) continue; l.Add(FileRow(e.FullName, (e.Attributes & FileAttributes.Directory) != 0) with { Score = e.Name.StartsWith(rest, StringComparison.OrdinalIgnoreCase) ? 1 : 0 }); } }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or System.Security.SecurityException) { }
        return [.. l.OrderByDescending(f => f.Score).ThenByDescending(f => f.Sort == Sort.Folder).ThenBy(f => f.Title, StringComparer.CurrentCultureIgnoreCase)];
    }

    /// <summary>Leaves out what is no longer there, and says when the rest was last changed.</summary>
    static List<Found> Check(List<Found> l, CancellationToken stop)
    {
        var r = new List<Found>(l.Count); int n = 0; foreach (var f in l)
        {
            if (!f.IsFile || ++n > 60) { r.Add(f); continue; } if (stop.IsCancellationRequested) return l;
            try { if (f.Sort == Sort.Folder ? !Directory.Exists(f.What) : !File.Exists(f.What)) continue; if (f.Side.Length == 0) f.Side = When(File.GetLastWriteTime(f.What)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } r.Add(f);
        }
        return r;
    }
    static string When(DateTime t) { int d = (DateTime.Today - t.Date).Days; return d == 0 ? t.ToString("t") : d == 1 ? "Yesterday" : d is > 1 and < 7 ? t.ToString("dddd") : t.Year == DateTime.Today.Year ? t.ToString("d MMM") : t.ToString("d MMM yyyy"); }

    /// <summary>Words in the text of documents, out of the index Windows keeps itself. Nothing is opened for it.</summary>
    [GeneratedRegex(@"\\(AppData|node_modules|\.[^\\]+)\\", RegexOptions.IgnoreCase)] private static partial Regex Hidden();
    static readonly string[] Papers = [".pdf", ".doc", ".docx", ".odt", ".rtf", ".txt", ".md", ".xls", ".xlsx", ".ods", ".csv", ".ppt", ".pptx", ".odp", ".epub", ".htm", ".html", ".eml", ".msg", ".tex"];
    static async Task<List<Found>> Inside(string text, List<Found> have, CancellationToken stop)
    {
        var words = text.Split([' ', '"', ':', '(', ')', '\\', '/', '*', '?'], StringSplitOptions.RemoveEmptyEntries).Where(w => w.Any(char.IsLetterOrDigit)).Take(6).ToList(); if (words.Count == 0) return [];
        try
        {
            var q = new QueryOptions(CommonFileQuery.DefaultQuery, Papers) { FolderDepth = FolderDepth.Deep, IndexerOption = IndexerOption.OnlyUseIndexer, ApplicationSearchFilter = string.Join(' ', words.Select(w => $"System.Search.Contents:\"{w}\"")) }; var dir = await StorageFolder.GetFolderFromPathAsync(Me.TrimEnd('\\')).AsTask(stop);
            var files = await dir.CreateFileQueryWithOptions(q).GetFilesAsync(0, 20).AsTask(stop); var l = new List<Found>();
            foreach (var f in files) { if (l.Count >= 6) break; if (f.Path.Length == 0 || Hidden().IsMatch(f.Path) || have.Any(h => h.What.Equals(f.Path, StringComparison.OrdinalIgnoreCase))) continue; l.Add(FileRow(f.Path, false) with { Sort = Sort.Inside }); } return Check(l, stop);
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or UnauthorizedAccessException or IOException or ArgumentException) { return []; } // the index is switched off
    }

    // ---- how well a name fits ----

    /// <summary>For the short lists: every word has to be there, as a beginning, somewhere inside, as first letters (vsc), or with a letter wrong.</summary>
    public static int Fit(string q, string name, string extra, bool slips = false)
    {
        string n = Plain(name), k = Plain(q); if (k.Length == 0) return 0; if (n == k) return 1000; if (n.StartsWith(k)) return 820 - Math.Min(n.Length, 60) / 2;
        var parts = n.Split([' ', '-', '_', '.', '(', ')', ':', '/', '&'], StringSplitOptions.RemoveEmptyEntries); var more = Plain(extra).Split(' ', StringSplitOptions.RemoveEmptyEntries); string first = string.Concat(parts.Select(p => p[0])); int sum = 0, count = 0;
        if (k.Length is > 1 and < 7 && !k.Contains(' ') && first.StartsWith(k)) return 600;
        foreach (var w in k.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            int s = parts.Any(p => p == w) ? 660 : parts.Any(p => p.StartsWith(w)) ? 620 : w.Length is > 1 and < 5 && first.Contains(w) ? 430 : w.Length > 2 && n.Contains(w) ? 300 : more.Any(p => p == w) ? 420 : w.Length > 2 && more.Any(p => p.StartsWith(w)) ? 340 : slips && w.Length > 3 && parts.Any(p => Slips<char>(w, p) >= 0) ? 260 : slips && w.Length > 4 && more.Any(p => Slips<char>(w, p) >= 0) ? 200 : 0;
            if (s == 0) return 0; sum += s; count++;
        }
        return sum / count - Math.Min(n.Length, 60) / 2;
    }
    static string Plain(string s)
    {
        bool easy = true; foreach (char c in s) if (c > 127) { easy = false; break; } if (easy) return s.ToLowerInvariant(); var b = new StringBuilder(); foreach (char c in s.Normalize(NormalizationForm.FormD)) if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) b.Append(char.ToLowerInvariant(c)); return b.ToString();
    }
    /// <summary>One slip of the finger in a short word, two in a long one: a letter wrong, missing, too many, or two swapped. The name may go on after it.</summary>
    /// <returns>How many slips, or -1 for too many.</returns>
    public static int Slips<T>(ReadOnlySpan<T> w, ReadOnlySpan<T> name) where T : unmanaged, IEquatable<T>
    {
        if (name.Length == 0 || !w[0].Equals(name[0])) return -1; int allowed = w.Length >= 8 ? 2 : 1, n = Math.Min(name.Length, w.Length + allowed); Span<int> a = stackalloc int[n + 1], b = stackalloc int[n + 1], c = stackalloc int[n + 1]; for (int j = 0; j <= n; j++) b[j] = j;
        for (int i = 1; i <= w.Length; i++) { c[0] = i; for (int j = 1; j <= n; j++) { int x = w[i - 1].Equals(name[j - 1]) ? 0 : 1; c[j] = Math.Min(Math.Min(b[j] + 1, c[j - 1] + 1), b[j - 1] + x); if (i > 1 && j > 1 && w[i - 1].Equals(name[j - 2]) && w[i - 2].Equals(name[j - 1])) c[j] = Math.Min(c[j], a[j - 2] + 1); } var t = a; a = b; b = c; c = t; }
        int best = 99; for (int j = 0; j <= n; j++) best = Math.Min(best, b[j]); return best <= allowed ? best : -1;
    }

    /// <summary>timer 10, timer 10 tea, 5 min, 1h 30m, remind me in 20 minutes to call.</summary>
    public static (TimeSpan Length, string Title)? Timer(string q)
    {
        if (TimerWords().Match(q) is not { Success: true } m) return null; bool named = m.Groups["ask"].Success; if (!named && !m.Groups["h"].Success && !m.Groups["m"].Success && !m.Groups["s"].Success) return null; double V(string g) => m.Groups[g].Success ? double.Parse(m.Groups[g].Value, CultureInfo.InvariantCulture) : 0;
        double s = V("h") * 3600 + V("m") * 60 + V("s") + V("bare") * 60; return s is < 1 or > 86400 ? null : (TimeSpan.FromSeconds(s), Hub.Clip(m.Groups["title"].Value.Trim(), 40) is { Length: > 0 } t ? char.ToUpper(t[0]) + t[1..] : "");
    }
    [GeneratedRegex(@"^\s*(?<ask>timer|set (?:a )?timer|remind(?: me)?)?\s*(?:for|in)?\s*(?:(?:(?<h>\d{1,2})\s*(?:h|hr|hrs|hours?))?\s*(?:(?<m>\d{1,4})\s*(?:m|min|mins|minutes?))?\s*(?:(?<s>\d{1,5})\s*(?:s|sec|secs|seconds?))?|(?<bare>\d{1,4}))(?:\s+(?:to\s+|for\s+)?(?!in\b)(?<title>.*))?$", RegexOptions.IgnoreCase)] private static partial Regex TimerWords();
    static string Fmt(TimeSpan t) { var l = new List<string>(); void A(int n, string w) { if (n > 0) l.Add($"{n} {w}{(n == 1 ? "" : "s")}"); } A((int)t.TotalHours, "hour"); A(t.Minutes, "minute"); A(t.Seconds, "second"); return string.Join(" ", l); }

    /// <summary>Something that looks like the address of a page, and not like the name of a file.</summary>
    public static string? Address(string q)
    {
        if (q.Contains(' ') || q.Length > 2000) return null; if (q.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || q.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return Uri.TryCreate(q, UriKind.Absolute, out var u) && u.Host.Length > 0 ? u.AbsoluteUri : null;
        return Site().IsMatch(q) && Uri.TryCreate("https://" + q, UriKind.Absolute, out var v) ? v.AbsoluteUri : null;
    }
    [GeneratedRegex(@"^(localhost(:\d+)?|([a-z0-9-]+\.)+(com|org|net|io|dev|app|ai|co|in|uk|de|fr|eu|us|ca|au|nl|ch|at|es|it|se|no|dk|pl|br|jp|edu|gov|info|me|tv|gg|xyz|shop|site|online|cloud|tech)(:\d+)?)(/\S*)?$", RegexOptions.IgnoreCase)] private static partial Regex Site();

    // ---- what was chosen ----

    public void Chose(Found f)
    {
        if (!set.SearchLearn || f.Sort is not (Sort.App or Sort.File or Sort.Folder or Sort.Page or Sort.Do) || f.Id == "do:timer") return; var l = new Dictionary<string, Pick>(_picks); string typed = Text.Trim().ToLowerInvariant();
        var old = l.GetValueOrDefault(f.Id); var p = new Pick { Sort = f.Sort, Title = f.Title, Detail = f.Detail, What = f.What, Count = (old?.Count ?? 0) + 1, Last = DateTime.UtcNow, Typed = [.. (typed.Length is > 0 and < 60 ? [typed] : Array.Empty<string>()).Concat(old?.Typed ?? []).Distinct().Take(5)] }; l[f.Id] = p;
        foreach (var k in l.OrderByDescending(x => x.Value.Last).Skip(200).Select(x => x.Key).ToList()) l.Remove(k); _picks = l;
        var a = new JsonArray([.. l.Select(x => (JsonNode)new JsonObject { ["id"] = x.Key, ["sort"] = x.Value.Sort.ToString(), ["title"] = x.Value.Title, ["detail"] = x.Value.Detail, ["what"] = x.Value.What, ["count"] = x.Value.Count, ["last"] = x.Value.Last.ToString("o"), ["typed"] = new JsonArray([.. x.Value.Typed.Select(t => (JsonNode)t)]) })]);
        string s = a.ToJsonString(); Task.Run(() => { try { lock (PicksFile) { File.WriteAllText(PicksFile + ".tmp", s); File.Move(PicksFile + ".tmp", PicksFile, true); } } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write("picks: " + e.Message); } });
    }
    void LoadPicks()
    {
        try
        {
            if (!File.Exists(PicksFile) || JsonNode.Parse(File.ReadAllText(PicksFile)) is not JsonArray a) return; var l = new Dictionary<string, Pick>();
            foreach (var o in a.OfType<JsonObject>()) if (Hub.Str(o, "id") is { } id && Enum.TryParse<Sort>(Hub.Str(o, "sort"), out var s)) l[id] = new() { Sort = s, Title = Hub.Str(o, "title") ?? "", Detail = Hub.Str(o, "detail") ?? "", What = Hub.Str(o, "what") ?? "", Count = (int)(Hub.Num(o, "count") ?? 1), Last = DateTime.TryParse(Hub.Str(o, "last"), null, DateTimeStyles.RoundtripKind, out var t) ? t : default, Typed = [.. (o["typed"] as JsonArray ?? []).Select(x => x?.ToString() ?? "")] };
            _picks = l;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { Log.Write("picks: " + e.Message); }
    }
    public void Forget() { _picks = []; try { File.Delete(PicksFile); } catch (IOException) { } }
}
