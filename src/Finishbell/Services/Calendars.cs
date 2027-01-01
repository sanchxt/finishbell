using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Finishbell.Services;

/// <summary>One thing in a calendar. Start and end are in UTC, except for whole days, which are plain dates.</summary>
sealed record Event(string Title, DateTime Start, DateTime End, bool AllDay, string Join);

/// <summary>
/// What comes next, read from calendar links (iCal). Off until switched on. Whoever has such a link can read the calendar, so they are kept encrypted for
/// this Windows account, and never leave the app again: Settings only sees which service a link belongs to.
/// </summary>
sealed class Calendars(Hub hub, Settings set)
{
    sealed class Source { public required string Url; public string Name = ""; public string? Tag; public List<Ics.Item>? Items; public string Problem = ""; public DateTime Next; public bool Busy; }
    static string File => Path.Combine(Settings.Home, "calendars.dat"); static bool Testing => Environment.GetEnvironmentVariable("FINISHBELL_TEST") == "1";
    readonly HttpClient _http = new(new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All, MaxAutomaticRedirections = 5 }) { Timeout = TimeSpan.FromSeconds(30), MaxResponseContentBufferSize = 32 << 20 };
    readonly List<Source> _all = []; List<Event> _soon = []; DateTime _looked; bool _dirty = true;
    const int Most = 8;

    public void Load()
    {
        try { if (System.IO.File.Exists(File)) foreach (var o in (JsonNode.Parse(Encoding.UTF8.GetString(Sealed.Open(System.IO.File.ReadAllBytes(File)))) as JsonArray ?? []).OfType<JsonObject>()) if (Hub.Str(o, "url") is { } u) _all.Add(new() { Url = u, Name = Hub.Str(o, "name") ?? "" }); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException) { Log.Write("calendars: " + e.Message); }
    }
    void Save()
    {
        if (_all.Count == 0) { System.IO.File.Delete(File); return; }
        var b = Sealed.Close(Encoding.UTF8.GetBytes(new JsonArray([.. _all.Select(s => (JsonNode)new JsonObject { ["url"] = s.Url, ["name"] = s.Name })]).ToJsonString()));
        System.IO.File.WriteAllBytes(File + ".tmp", b); System.IO.File.Move(File + ".tmp", File, true);
    }

    /// <summary>For Settings: a name and whether it works, and never the link.</summary>
    public JsonArray List() => new([.. _all.Select(s => (JsonNode)new JsonObject { ["name"] = s.Name.Length > 0 ? s.Name : Service(s.Url), ["service"] = Service(s.Url), ["problem"] = s.Problem, ["events"] = s.Items?.Count })]);
    static string Service(string url) => new Uri(url).Host switch { var h when h.EndsWith("google.com") => "Google", var h when h.EndsWith("icloud.com") => "iCloud", var h when h.EndsWith("outlook.com") || h.EndsWith("office365.com") || h.EndsWith("live.com") || h.EndsWith("office.com") => "Outlook", var h => h };

    /// <summary>Tries the link before keeping it. Returns what is wrong with it, or null.</summary>
    public async Task<string?> Add(string link)
    {
        link = link.Trim(); if (link.StartsWith("webcal://", StringComparison.OrdinalIgnoreCase)) link = "https://" + link[9..];
        if (!Uri.TryCreate(link, UriKind.Absolute, out var u) || link.Length > 2000 || u.Scheme != "https" && !(Testing && u is { Scheme: "http", IsLoopback: true })) return "That is not a link to a calendar. It starts with https:// or webcal://";
        if (await Ui(() => _all.Count >= Most)) return $"{Most} calendars are the most it can follow"; if (await Ui(() => _all.Any(s => s.Url == link))) return "You already have this one";
        var s = new Source { Url = link }; await Fetch(s); if (s.Problem.Length > 0) return s.Problem;
        await Ui(() => { _all.Add(s); Save(); _dirty = true; hub.Touch(); return 0; }); return null;
    }
    public void Remove(int i) { if (i < 0 || i >= _all.Count) return; _all.RemoveAt(i); Save(); _dirty = true; hub.Touch(); }
    Task<T> Ui<T>(Func<T> f) { var t = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously); hub.Post(() => { try { t.SetResult(f()); } catch (Exception e) { t.SetException(e); } }); return t.Task; }

    async Task Fetch(Source s)
    {
        try
        {
            using var q = new HttpRequestMessage(HttpMethod.Get, s.Url); if (s.Tag != null && s.Items != null && EntityTagHeaderValue.TryParse(s.Tag, out var tag)) q.Headers.IfNoneMatch.Add(tag);
            using var a = await _http.SendAsync(q);
            if (a.StatusCode == HttpStatusCode.NotModified) { s.Problem = ""; return; }
            if (a.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone or HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized) { s.Problem = "This link no longer works, or the calendar is not shared"; return; }
            if (!a.IsSuccessStatusCode) { s.Problem = $"The calendar answered with an error ({(int)a.StatusCode})"; return; }
            string t = await a.Content.ReadAsStringAsync(); if (!t.AsSpan().TrimStart("\uFEFF \r\n\t").StartsWith("BEGIN:VCALENDAR", StringComparison.OrdinalIgnoreCase)) { s.Problem = "There is no calendar behind this link. Look for the one that ends in .ics"; return; }
            var (name, items) = Ics.Read(t); s.Items = items; s.Name = Hub.Clip(name, 60) ?? ""; s.Tag = a.Headers.ETag?.ToString(); s.Problem = "";
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or InvalidOperationException) { s.Problem = "The calendar could not be reached"; Log.Write($"calendar at {new Uri(s.Url).Host}: {e.GetType().Name}"); } // never the link itself
    }

    /// <summary>Once a second: every calendar is asked for again after a quarter of an hour.</summary>
    public void Tick(bool gone)
    {
        if (!set.Calendar || gone) return;
        foreach (var s in _all.Where(s => !s.Busy && DateTime.UtcNow >= s.Next).ToList())
        {
            if (s.Items != null && s.Next == default) { s.Next = DateTime.UtcNow.AddMinutes(15); continue; } // just added
            s.Busy = true; _ = Task.Run(async () => { await Fetch(s); hub.Post(() => { s.Busy = false; s.Next = DateTime.UtcNow.AddMinutes(s.Problem.Length > 0 && s.Items == null ? 3 : 15); _dirty = true; hub.Touch(); }); });
        }
    }

    /// <summary>What is on or comes next, soonest first. Whole days come last: they are background, not somewhere to be.</summary>
    public IReadOnlyList<Event> Soon()
    {
        if (!set.Calendar) return []; var now = DateTime.UtcNow;
        if (_dirty || now - _looked > TimeSpan.FromMinutes(5))
        {
            _dirty = false; _looked = now; var l = new List<Event>();
            foreach (var s in _all) if (s.Items != null) try { l.AddRange(Ics.Between(s.Items, now.AddMinutes(-1), now.AddHours(set.CalendarHours).AddMinutes(6))); } catch (Exception e) when (e is ArgumentException or OverflowException) { Log.Write("calendar: " + e.Message); }
            _soon = [.. l.DistinctBy(e => (e.Title, e.Start, e.End)).OrderBy(e => e.AllDay).ThenBy(e => e.Start)];
        }
        var live = _soon.Where(e => (e.AllDay ? e.End > DateTime.Now : e.End > now) && (e.AllDay ? e.Start : e.Start.ToLocalTime()) < DateTime.Now.AddHours(set.CalendarHours)).ToList();
        // Something long that is already going on gives way to what starts within a quarter of an hour.
        return [.. live.OrderBy(e => e.AllDay).ThenBy(e => e.Start < now.AddMinutes(-10) && live.Any(x => !x.AllDay && x != e && x.Start > now.AddMinutes(-10) && x.Start < now.AddMinutes(15))).ThenBy(e => e.Start).Take(set.CalendarCount)];
    }

    /// <summary>"In 12 min", "Now, until 15:30", "Tomorrow, 09:00".</summary>
    public static string When(Event e)
    {
        var now = DateTime.Now; if (e.AllDay) return e.Start.Date <= now.Date ? "All day" : e.Start.Date == now.Date.AddDays(1) ? "Tomorrow, all day" : $"{e.Start:dddd}, all day";
        DateTime a = e.Start.ToLocalTime(), b = e.End.ToLocalTime(); string span = a.Date == b.Date ? $"{a:t} – {b:t}" : $"{a:t}"; double min = (a - now).TotalMinutes;
        if (min <= 0) return b - now < TimeSpan.FromHours(20) ? $"Now, until {b:t}" : "Now"; if (min < 59.5) return $"In {Math.Max(1, (int)Math.Ceiling(min))} min  ·  {span}";
        return a.Date == now.Date ? span : a.Date == now.Date.AddDays(1) ? $"Tomorrow, {span}" : $"{a:dddd}, {span}";
    }
}

/// <summary>Reads iCal files: as much of RFC 5545 as calendars that people really share make use of.</summary>
static partial class Ics
{
    public sealed class Item
    {
        public string Uid = "", Title = "", Join = ""; public DateTime Start; public TimeSpan Length; public bool AllDay, Cancelled; public TimeZoneInfo? Zone; // Start is wall time in Zone, or UTC without one
        public Dictionary<string, string>? Rule; public HashSet<DateTime> Not = []; public List<DateTime> Also = []; public DateTime? Instead; // Instead: the one time of a series that this replaces
    }
    sealed record Prop(string Name, Dictionary<string, string> Args, string Value);

    public static (string Name, List<Item> Items) Read(string text)
    {
        var l = new List<Item>(); string name = ""; TimeZoneInfo home = TimeZoneInfo.Local; var stack = new Stack<string>(); List<Prop>? ev = null;
        foreach (var line in Lines(text))
        {
            if (Parse(line) is not { } p) continue;
            if (p.Name == "BEGIN") { stack.Push(p.Value.ToUpperInvariant()); if (stack.Peek() == "VEVENT") ev = []; }
            else if (p.Name == "END") { if (stack.Count > 0 && stack.Pop() == "VEVENT" && ev != null) { if (Make(ev, home) is { } i) l.Add(i); ev = null; if (l.Count > 50_000) break; } }
            else if (stack.Count == 1 && p.Name == "X-WR-CALNAME") name = Plain(p.Value); else if (stack.Count == 1 && p.Name == "X-WR-TIMEZONE") home = Zone(p.Value) ?? home;
            else if (stack.Count > 0 && stack.Peek() == "VEVENT") ev?.Add(p); // an alarm inside an event has lines of its own
        }
        return (name, l);
    }

    /// <summary>Long lines are broken up in the file, and go on after a space or tab.</summary>
    static IEnumerable<string> Lines(string t)
    {
        StringBuilder? b = null; using var r = new StringReader(t);
        while (r.ReadLine() is { } s) { if (s.Length > 0 && s[0] is ' ' or '\t') { if (b?.Length < 100_000) b.Append(s, 1, s.Length - 1); continue; } if (b != null) yield return b.ToString(); b = new(s); }
        if (b != null) yield return b.ToString();
    }

    static Prop? Parse(string s)
    {
        int end = -1; bool quoted = false; var cuts = new List<int>(); for (int i = 0; i < s.Length; i++) { if (s[i] == '"') quoted = !quoted; else if (!quoted && s[i] == ';') cuts.Add(i); else if (!quoted && s[i] == ':') { end = i; break; } }
        if (end <= 0) return null; cuts.Add(end); var args = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i + 1 < cuts.Count; i++) { var a = s[(cuts[i] + 1)..cuts[i + 1]]; int e = a.IndexOf('='); if (e > 0) args[a[..e]] = a[(e + 1)..].Trim('"'); }
        return new(s[..cuts[0]].ToUpperInvariant(), args, s[(end + 1)..]);
    }
    static string Plain(string v) => Escapes().Replace(v, m => m.Value[1] is 'n' or 'N' ? "\n" : m.Value[1..]);
    [GeneratedRegex(@"\\.")] private static partial Regex Escapes();

    static TimeZoneInfo? Zone(string? id)
    {
        if (string.IsNullOrEmpty(id)) return null; if (TimeZoneInfo.TryFindSystemTimeZoneById(id, out var z)) return z;
        // Some programs put their own name in front: /citadel.org/20210210_1/Europe/Berlin
        var p = id.Split('/'); for (int n = Math.Min(3, p.Length - 1); n >= 2; n--) if (TimeZoneInfo.TryFindSystemTimeZoneById(string.Join('/', p[^n..]), out z)) return z; return null;
    }

    static (DateTime At, bool Day, TimeZoneInfo? Zone)? Time(Prop p, string v, TimeZoneInfo home)
    {
        v = v.Trim(); if (v.Length == 8 && DateTime.TryParseExact(v, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) return (d, true, null);
        bool utc = v.EndsWith('Z'); if (!DateTime.TryParseExact(v.TrimEnd('Z'), "yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out d)) return null;
        return (d, false, utc ? null : Zone(p.Args.GetValueOrDefault("TZID")) ?? home);
    }
    static DateTime Utc(DateTime t, TimeZoneInfo? z)
    {
        if (z == null) return DateTime.SpecifyKind(t, DateTimeKind.Utc); t = DateTime.SpecifyKind(t, DateTimeKind.Unspecified);
        if (z.IsInvalidTime(t)) t = t.AddHours(1); return TimeZoneInfo.ConvertTimeToUtc(t, z); // the hour that is skipped in spring
    }

    static Item? Make(List<Prop> ps, TimeZoneInfo home)
    {
        string? One(string n) => ps.FirstOrDefault(p => p.Name == n)?.Value; if (ps.FirstOrDefault(p => p.Name == "DTSTART") is not { } sp || Time(sp, sp.Value, home) is not { } s) return null;
        var i = new Item { Uid = One("UID") ?? "", Title = Hub.Clip(Plain(One("SUMMARY") ?? "").Trim(), 120) is { Length: > 0 } t ? t : "Busy", Start = s.At, AllDay = s.Day, Zone = s.Zone, Cancelled = One("STATUS")?.Trim().Equals("CANCELLED", StringComparison.OrdinalIgnoreCase) == true };
        if (ps.FirstOrDefault(p => p.Name == "DTEND") is { } ep && Time(ep, ep.Value, home) is { } e) i.Length = s.Day ? e.At - s.At : Utc(e.At, e.Zone) - Utc(s.At, s.Zone); else if (One("DURATION") is { } du) i.Length = Length(du); else i.Length = s.Day ? TimeSpan.FromDays(1) : TimeSpan.Zero;
        if (i.Length < TimeSpan.Zero || i.Length > TimeSpan.FromDays(400)) i.Length = s.Day ? TimeSpan.FromDays(1) : TimeSpan.Zero;
        // Moments of a series are compared in the series' own time.
        DateTime Own((DateTime At, bool Day, TimeZoneInfo? Zone) x) => x.Day || s.Day ? s.Day ? x.At.Date : x.At + s.At.TimeOfDay : s.Zone == null ? Utc(x.At, x.Zone) : DateTime.SpecifyKind(TimeZoneInfo.ConvertTimeFromUtc(Utc(x.At, x.Zone), s.Zone), DateTimeKind.Unspecified);
        foreach (var p in ps.Where(p => p.Name is "EXDATE" or "RDATE")) foreach (var v in p.Value.Split(',')) if (Time(p, v.Split('/')[0], home) is { } x) { if (p.Name == "EXDATE") i.Not.Add(Own(x)); else if (i.Also.Count < 2000) i.Also.Add(Own(x)); }
        if (ps.FirstOrDefault(p => p.Name == "RECURRENCE-ID") is { } rp && Time(rp, rp.Value, home) is { } r) i.Instead = r.Day ? r.At : Utc(r.At, r.Zone);
        if (One("RRULE") is { } rule) { i.Rule = new(StringComparer.OrdinalIgnoreCase); foreach (var part in rule.Split(';')) if (part.Split('=') is [var k, var v]) i.Rule[k.Trim()] = v.Trim().ToUpperInvariant(); }
        i.Join = Join([One("X-GOOGLE-CONFERENCE"), One("X-MICROSOFT-SKYPETEAMSMEETINGURL"), One("LOCATION"), One("URL"), One("DESCRIPTION")]); return i;
    }
    static TimeSpan Length(string s) { var m = Duration().Match(s); if (!m.Success) return TimeSpan.Zero; double N(int g) => double.TryParse(m.Groups[g].Value, CultureInfo.InvariantCulture, out var d) ? Math.Min(d, 1e5) : 0; return TimeSpan.FromDays(N(1) * 7 + N(2)) + TimeSpan.FromHours(N(3)) + TimeSpan.FromMinutes(N(4)) + TimeSpan.FromSeconds(N(5)); }
    [GeneratedRegex(@"^\+?P(?:(\d+)W)?(?:(\d+)D)?(?:T(?:(\d+)H)?(?:(\d+)M)?(?:(\d+)S)?)?$")] private static partial Regex Duration();

    // Anyone can send an invitation, so only links to services that hold meetings get a button.
    static readonly string[] Rooms = ["meet.google.com", "zoom.us", "zoomgov.com", "teams.microsoft.com", "teams.live.com", "teams.cloud.microsoft", "webex.com", "whereby.com", "meet.jit.si", "gotomeeting.com", "goto.com", "chime.aws", "around.co", "discord.gg", "app.slack.com", "facetime.apple.com"];
    internal static string Join(string?[] texts)
    {
        foreach (var t in texts) if (t != null) foreach (Match m in Links().Matches(Plain(t)))
        {
            var s = WebUtility.HtmlDecode(m.Value).TrimEnd('.', ',', ';', ')', ']', '>'); if (!Hub.Web(s)) continue; var u = new Uri(s); if (u.AbsolutePath.Length > 1 && u.IsDefaultPort && Rooms.Any(r => u.Host.Equals(r, StringComparison.OrdinalIgnoreCase) || u.Host.EndsWith("." + r, StringComparison.OrdinalIgnoreCase))) return s;
        }
        return "";
    }
    [GeneratedRegex(@"https://[^\s""<>\\]+", RegexOptions.IgnoreCase)] private static partial Regex Links();

    // ---- when things happen ----

    public static List<Event> Between(List<Item> items, DateTime from, DateTime to)
    {
        var l = new List<Event>(); var moved = items.Where(i => i.Instead != null).Select(i => (i.Uid, i.Instead!.Value)).ToHashSet();
        foreach (var i in items)
        {
            if (i.Cancelled) continue; DateTime lo = i.AllDay ? from.ToLocalTime() : from, hi = i.AllDay ? to.ToLocalTime() : to;
            void Put(DateTime wall) { DateTime a = i.AllDay ? wall : Utc(wall, i.Zone), b = a + i.Length; if (a < hi && (b > lo || a >= lo)) l.Add(new(i.Title, a, b, i.AllDay, i.Join)); }
            if (i.Instead != null || i.Rule == null && i.Also.Count == 0) { Put(i.Start); continue; }
            bool Free(DateTime w) => !i.Not.Contains(w) && !moved.Contains((i.Uid, i.AllDay ? w : Utc(w, i.Zone)));
            var stop = (i.AllDay ? hi : hi.AddDays(1)); var start = (i.AllDay ? lo : lo.AddDays(-1)) - i.Length;
            foreach (var w in (i.Rule == null ? [i.Start] : Times(i, start, stop)).Concat(i.Also).Distinct()) if (w >= start && w <= stop && Free(w)) Put(w);
        }
        return l;
    }

    static readonly string[] Days = ["SU", "MO", "TU", "WE", "TH", "FR", "SA"];
    /// <summary>The moments of a series, in order, as wall times of its own zone.</summary>
    static IEnumerable<DateTime> Times(Item i, DateTime from, DateTime to)
    {
        var r = i.Rule!; string freq = r.GetValueOrDefault("FREQ") ?? ""; if (freq is not ("DAILY" or "WEEKLY" or "MONTHLY" or "YEARLY")) { yield return i.Start; yield break; }
        int step = int.TryParse(r.GetValueOrDefault("INTERVAL"), out var iv) ? Math.Clamp(iv, 1, 1000) : 1, count = int.TryParse(r.GetValueOrDefault("COUNT"), out var c) ? c : int.MaxValue; DateTime? until = null;
        if (r.GetValueOrDefault("UNTIL") is { } un && Time(new("", [], un), un, i.Zone ?? TimeZoneInfo.Utc) is { } ut) until = ut.Day ? ut.At.Date.AddDays(1).AddTicks(-1) : ut.Zone != null || i.Zone == null ? ut.At : TimeZoneInfo.ConvertTimeFromUtc(Utc(ut.At, null), i.Zone);
        List<int> Nums(string k) => [.. (r.GetValueOrDefault(k) ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(x => int.TryParse(x, out var n) ? n : 0).Where(n => n != 0)];
        var byDay = (r.GetValueOrDefault("BYDAY") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Where(x => x.Length >= 2 && Days.Contains(x[^2..])).Select(x => (Nth: int.TryParse(x[..^2], out var n) ? n : 0, Day: (DayOfWeek)Array.IndexOf(Days, x[^2..]))).ToList();
        List<int> byMonthDay = Nums("BYMONTHDAY"), byMonth = Nums("BYMONTH"), bySet = Nums("BYSETPOS"); int week = Math.Max(0, Array.IndexOf(Days, r.GetValueOrDefault("WKST") ?? "MO")); var first = i.Start.Date; var time = i.Start.TimeOfDay; int made = 0;

        // Without a limit on how often, the years before the window need not be walked through.
        int k = 0; if (count == int.MaxValue && from > i.Start) { double d = (from - i.Start).TotalDays; k = Math.Max(0, (int)(freq switch { "DAILY" => d, "WEEKLY" => d / 7, "MONTHLY" => d / 31, _ => d / 366 } / step) - 2); }
        for (int guard = 0; guard < 20_000; guard++, k++)
        {
            List<DateTime> set_; DateTime begin;
            try
            {
                switch (freq)
                {
                    case "DAILY": begin = first.AddDays((double)k * step); set_ = (byMonth.Count == 0 || byMonth.Contains(begin.Month)) && (byDay.Count == 0 || byDay.Any(d => d.Day == begin.DayOfWeek)) && (byMonthDay.Count == 0 || InMonth(begin.Year, begin.Month).Contains(begin)) ? [begin] : []; break;
                    case "WEEKLY":
                        begin = first.AddDays(-(((int)first.DayOfWeek - week + 7) % 7)).AddDays(7.0 * k * step);
                        set_ = byDay.Count == 0 ? [begin.AddDays(((int)first.DayOfWeek - week + 7) % 7)] : [.. byDay.Select(d => begin.AddDays(((int)d.Day - week + 7) % 7))]; if (byMonth.Count > 0) set_.RemoveAll(d => !byMonth.Contains(d.Month)); break;
                    case "MONTHLY": begin = new DateTime(first.Year, first.Month, 1).AddMonths(k * step); set_ = byMonth.Count > 0 && !byMonth.Contains(begin.Month) ? [] : InMonth(begin.Year, begin.Month); break;
                    default:
                        begin = new DateTime(first.Year, 1, 1).AddYears(k * step); set_ = byMonth.Count == 0 && byDay.Count > 0 && byMonthDay.Count == 0 ? Nth(begin, begin.AddYears(1)) : [.. (byMonth.Count > 0 ? byMonth.Where(m => m is > 0 and < 13) : [first.Month]).SelectMany(m => InMonth(begin.Year, m))]; break;
                }
            }
            catch (ArgumentOutOfRangeException) { yield break; } // the end of time
            set_ = [.. set_.Distinct().Order()]; if (bySet.Count > 0) set_ = [.. bySet.Select(n => n > 0 ? n - 1 : set_.Count + n).Where(n => n >= 0 && n < set_.Count).Distinct().Order().Select(n => set_[n])];
            foreach (var d in set_) { var w = d + time; if (w < i.Start) continue; if (until is { } u && w > u || made >= count) yield break; made++; if (w > to) yield break; if (w >= from) yield return w; }
            if (begin > to) yield break;
        }

        List<DateTime> InMonth(int y, int m)
        {
            int n = DateTime.DaysInMonth(y, m); var start = new DateTime(y, m, 1);
            if (byMonthDay.Count > 0) { var l = byMonthDay.Select(d => d > 0 ? d : n + 1 + d).Where(d => d >= 1 && d <= n).Select(d => new DateTime(y, m, d)); return [.. byDay.Count > 0 ? l.Where(d => byDay.Any(b => b.Day == d.DayOfWeek)) : l]; }
            if (byDay.Count > 0) return Nth(start, start.AddMonths(1)); return first.Day <= n ? [new DateTime(y, m, first.Day)] : []; // a month without a 31st is left out
        }
        List<DateTime> Nth(DateTime a, DateTime b)
        {
            var l = new List<DateTime>(); foreach (var (nth, day) in byDay) { var all = new List<DateTime>(); for (var d = a.AddDays(((int)day - (int)a.DayOfWeek + 7) % 7); d < b; d = d.AddDays(7)) all.Add(d); if (nth == 0) l.AddRange(all); else { int at = nth > 0 ? nth - 1 : all.Count + nth; if (at >= 0 && at < all.Count) l.Add(all[at]); } } return l;
        }
    }
}
