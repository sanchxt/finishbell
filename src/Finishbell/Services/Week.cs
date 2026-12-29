using System.Text.Json;
using System.Text.Json.Nodes;

namespace Finishbell.Services;

/// <summary>
/// Counts how long this PC was busy for you, for the card in Settings. It keeps seconds per day and kind of work, and nothing that
/// says what the work was. The file stays on this PC.
/// </summary>
sealed class Week(Hub hub, Settings set)
{
    const int KeepDays = 70;
    static string FileName => Path.Combine(Settings.Home, "week.json");
    readonly SortedDictionary<string, Dictionary<string, long>> _days = new(StringComparer.Ordinal); bool _dirty;

    public void Load()
    {
        try
        {
            if (JsonNode.Parse(File.ReadAllText(FileName)) is JsonObject o) foreach (var (d, v) in o) if (v is JsonObject n && DateOnly.TryParseExact(d, "yyyy-MM-dd", out _)) _days[d] = n.Where(x => Hub.Num(n, x.Key) is >= 0 and < 1e9).ToDictionary(x => x.Key, x => (long)Hub.Num(n, x.Key)!.Value);
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
        hub.Finished += j => { if (set.CountWeek && Kind(j.Icon) != null) Add(j.Phase == Phase.Done ? "done" : "failed", 1); };
    }

    public void Save()
    {
        if (!_dirty) return; _dirty = false;
        var o = new JsonObject(); foreach (var (d, v) in _days) o[d] = new JsonObject(v.Select(x => KeyValuePair.Create(x.Key, (JsonNode?)x.Value)));
        try { File.WriteAllText(FileName, o.ToJsonString()); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write("week: " + e.Message); }
    }
    public void Forget() { _days.Clear(); _dirty = false; try { File.Delete(FileName); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }

    /// <summary>What a job counts as. Recordings and scenes are not work the PC does while you wait.</summary>
    static string? Kind(string icon) => icon switch
    {
        "blender" or "render" or "3d" => "renders", "video" or "ffmpeg" or "export" => "exports", "ai" or "train" or "image" => "ai", "build" or "test" or "package" => "builds",
        "download" or "upload" or "copy" or "cloud" or "archive" or "game" => "transfers", "record" or "scene" or "update" => null, _ => "other",
    };

    /// <summary>Once a second. Two things at once count once in the total, and each in its own line.</summary>
    public void Tick(bool gone)
    {
        if (!set.CountWeek) return; HashSet<string>? on = null;
        foreach (var j in hub.Jobs.Values) if (j.Phase == Phase.Running && Kind(j.Icon) is { } k) (on ??= []).Add(k);
        foreach (var s in hub.Sessions.Values) if (s.State == AgentState.Working) { (on ??= []).Add("agents"); break; }
        if (on != null) { Add("total", 1); if (gone) Add("away", 1); foreach (var k in on) Add(k, 1); }
        if (_dirty && DateTime.Now.Second == 0) Save();
    }
    void Add(string what, long n)
    {
        string day = DateTime.Now.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        if (!_days.TryGetValue(day, out var d)) { _days[day] = d = []; while (_days.Count > KeepDays) _days.Remove(_days.Keys.First()); }
        d[what] = d.GetValueOrDefault(what) + n; _dirty = true;
    }

    /// <summary>This week and the one before it, from Monday on.</summary>
    public JsonObject Report()
    {
        var today = DateOnly.FromDateTime(DateTime.Now); var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        JsonObject One(DateOnly from)
        {
            var sum = new Dictionary<string, long>();
            for (int i = 0; i < 7; i++) if (_days.TryGetValue(from.AddDays(i).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), out var d)) foreach (var (k, v) in d) sum[k] = sum.GetValueOrDefault(k) + v;
            var o = new JsonObject { ["from"] = from.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) }; foreach (var (k, v) in sum) o[k] = v; return o;
        }
        return new() { ["weeks"] = new JsonArray(One(monday), One(monday.AddDays(-7))) };
    }
}
