using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Finishbell.Services;

/// <summary>
/// Remembers how long repeated work takes, so the next run can say how much is left even when the tool itself prints nothing.
/// The file holds only times next to a salted fingerprint: neither the command nor its folder can be read back from it.
/// </summary>
sealed class Usual
{
    const int Keep = 8, MaxKeys = 400;
    static string FileName => Path.Combine(Settings.Data, "usual.json");
    readonly Dictionary<string, List<double>> _all = []; readonly List<string> _order = []; string _salt = "";
    public bool On = true;

    public void Load()
    {
        try
        {
            if (JsonNode.Parse(File.ReadAllText(FileName)) is not JsonObject o) return; _salt = Hub.Str(o, "salt") ?? "";
            if (o["times"] is JsonObject t) foreach (var (k, v) in t) if (v is JsonArray a) { _all[k] = [.. a.OfType<JsonValue>().Select(x => x.TryGetValue(out double d) ? d : 0).Where(d => d > 0)]; _order.Add(k); }
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
    }
    void Save()
    {
        var t = new JsonObject(); foreach (var k in _order) t[k] = new JsonArray([.. _all[k].Select(d => (JsonNode)Math.Round(d, 1))]);
        try { File.WriteAllText(FileName, new JsonObject { ["salt"] = _salt, ["times"] = t }.ToJsonString()); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write("usual: " + e.Message); }
    }

    public string Key(string what)
    {
        if (_salt.Length == 0) _salt = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(_salt + what)))[..20];
    }

    /// <summary>The usual length in seconds and how many runs it rests on. Null when there is none, or when the runs disagree too much to be worth saying.</summary>
    public (double Seconds, int Runs)? For(string key)
    {
        if (!On || !_all.TryGetValue(key, out var l) || l.Count == 0) return null;
        var s = l.Order().ToList(); double mid = s.Count % 2 == 1 ? s[s.Count / 2] : (s[s.Count / 2 - 1] + s[s.Count / 2]) / 2;
        if (mid < 5 || s.Count > 1 && s.Count(d => Math.Abs(d - mid) <= mid * 0.4) < s.Count * 0.6) return null; return (mid, s.Count);
    }

    public void Add(string key, double seconds)
    {
        if (!On || seconds < 3) return; if (!_all.TryGetValue(key, out var l)) _all[key] = l = [];
        l.Add(seconds); if (l.Count > Keep) l.RemoveAt(0); _order.Remove(key); _order.Add(key);
        while (_order.Count > MaxKeys) { _all.Remove(_order[0]); _order.RemoveAt(0); } Save();
    }
    public void Clear() { _all.Clear(); _order.Clear(); _salt = ""; try { File.Delete(FileName); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write("usual: " + e.Message); } }
}
