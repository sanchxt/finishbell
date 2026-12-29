using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Finishbell.Services;

/// <summary>Models that Ollama and the Hugging Face tools are fetching. Both keep the unfinished ones in a folder of their own, which is all that is looked at.</summary>
sealed partial class Watch
{
    static string From(string env, string test, params string[] home) => Environment.GetEnvironmentVariable("FINISHBELL_WATCH_ROOT") is { Length: > 0 } r ? Path.Combine(r, test) : Environment.GetEnvironmentVariable(env) is { Length: > 0 } d ? d : Path.Combine([Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), .. home]);
    static readonly string Ollama = From("OLLAMA_MODELS", "ollama", ".ollama", "models"), Hub_ = From("HF_HUB_CACHE", "hub", ".cache", "huggingface", "hub");
    static readonly string HuggingFace = Environment.GetEnvironmentVariable("FINISHBELL_WATCH_ROOT") is not { Length: > 0 } && Environment.GetEnvironmentVariable("HF_HUB_CACHE") is not { Length: > 0 } && Environment.GetEnvironmentVariable("HF_HOME") is { Length: > 0 } h ? Path.Combine(h, "hub") : Hub_;
    sealed class Fetch { public long Got, Start, Total; public DateTime Since = DateTime.UtcNow, Grew = DateTime.UtcNow, Gone; public double Speed; public bool Shown; public string Name = "", Open = ""; }
    readonly Dictionary<string, Fetch> _models = [];

    void Models()
    {
        var now = DateTime.UtcNow; var seen = new Dictionary<string, (long Got, long Total, string Name, string Open)>();
        string blobs = Path.Combine(Ollama, "blobs");
        if (Directory.Exists(blobs))
        {
            var all = Directory.EnumerateFiles(blobs, "*-partial").Select(f => (File: f, At: File.GetLastWriteTimeUtc(f), Parts: Parts(f))).Where(x => x.Parts.Total > 0).ToList(); var live = all.Where(x => now - x.At < TimeSpan.FromHours(1)).ToList(); if (live.Count == 0) live = all;
            foreach (var x in live)
            {
                string id = "ollama-" + Path.GetFileName(x.File)[..^8]; long got = x.Parts.Done;
                if (live.Count == 1) // with two at once nobody can say which one the bytes went to
                {
                    long w = Written(); if (!_wrote.TryGetValue(id, out var b) || w < b.Last) b = (Math.Max(got, _models.GetValueOrDefault(id)?.Got ?? 0), w, w);
                    _wrote[id] = b with { Last = w }; got = Math.Max(got, Math.Min(b.Base + w - b.From, x.Parts.Total * 99 / 100));
                }
                seen[id] = (got, x.Parts.Total, "Ollama model", x.File[..^8]);
            }
            foreach (var id in _wrote.Keys.Where(k => !seen.ContainsKey(k)).ToList()) _wrote.Remove(id);
        }
        if (Directory.Exists(HuggingFace))
            foreach (var repo in new DirectoryInfo(HuggingFace).EnumerateDirectories("*--*"))
            {
                var b = new DirectoryInfo(Path.Combine(repo.FullName, "blobs")); string id = "hub-" + repo.Name; if (!b.Exists || !_models.ContainsKey(id) && now - b.LastWriteTimeUtc > TimeSpan.FromMinutes(5)) continue;
                var files = b.EnumerateFiles().ToList(); if (!files.Any(f => f.Name.EndsWith(".incomplete", StringComparison.Ordinal) && now - f.LastWriteTimeUtc < TimeSpan.FromHours(6))) continue;
                // What was finished before this began is left out, so the number is what this download has brought in.
                seen[id] = (files.Sum(f => SizeOf(f.FullName)), 0, string.Join('/', repo.Name.Split("--").Skip(1)), repo.FullName);
            }
        foreach (var (id, s) in seen)
        {
            if (!_models.TryGetValue(id, out var m)) _models[id] = m = new Fetch { Got = s.Got, Start = s.Got, Name = s.Name }; m.Total = s.Total; m.Open = s.Open; m.Gone = default;
            if (s.Got > m.Got) { double v = (s.Got - m.Got) / Math.Max(0.5, (now - m.Grew).TotalSeconds); m.Speed = m.Speed <= 0 ? v : m.Speed * 0.7 + v * 0.3; m.Got = s.Got; m.Grew = now; }
            if (now - m.Grew > TimeSpan.FromMinutes(2)) { if (m.Shown) { m.Shown = false; Drop("model-" + id); } continue; } // stopped or paused
            if (!m.Shown && m.Got - m.Start > Worth) m.Shown = true; if (!m.Shown) continue;
            var o = new JsonObject { ["title"] = m.Name, ["icon"] = "download", ["state"] = "running", ["elapsed"] = (now - m.Since).TotalSeconds, ["detail"] = m.Total > 0 ? $"{Bytes(m.Got)} of {Bytes(m.Total)}  ·  {Bytes((long)m.Speed)}/s" : $"{Bytes(m.Got - m.Start)} so far  ·  {Bytes((long)m.Speed)}/s" };
            if (m.Total > 0) { o["progress"] = Math.Min(1, m.Got / (double)m.Total); if (m.Speed > 0) o["eta"] = (m.Total - m.Got) / m.Speed; }
            Say("model-" + id, o);
        }
        foreach (var (id, m) in _models.Where(x => !seen.ContainsKey(x.Key)).ToList())
        {
            if (!m.Shown) { _models.Remove(id); continue; } if (m.Gone == default) m.Gone = now; if (now - m.Gone < TimeSpan.FromSeconds(6)) continue; _models.Remove(id); // the next file of the same model may follow at once
            bool ollama = id.StartsWith("ollama-", StringComparison.Ordinal);
            if (ollama ? File.Exists(m.Open) : Directory.Exists(Path.Combine(m.Open, "snapshots"))) Say("model-" + id, new() { ["title"] = ollama ? Newest() ?? m.Name : m.Name, ["state"] = "done", ["note"] = Bytes(ollama ? m.Total : m.Got - m.Start), ["open"] = ollama ? Path.GetDirectoryName(m.Open) : m.Open }); else Drop("model-" + id);
        }
    }

    /// <summary>What Ollama has written since each download was first seen. Neither the length of its file nor the space it takes will do: both are there in full from the start.</summary>
    readonly Dictionary<string, (long Base, long From, long Last)> _wrote = [];
    static long Written()
    {
        long sum = 0;
        foreach (var (pid, _) in Running(["ollama"])) { nint h = Win.OpenProcess(0x1000, false, pid); if (h == 0) continue; if (GetProcessIoCounters(h, out var c)) sum += (long)c.Written; CloseHandle(h); }
        return sum;
    }
    [StructLayout(LayoutKind.Sequential)] struct IoCounters { public ulong Reads, Writes, Others, Read, Written, Other; }
    [DllImport("kernel32.dll")] static extern bool GetProcessIoCounters(nint h, out IoCounters c);

    /// <summary>Ollama fetches a file in pieces and writes down how long each is, and how much of it is there once that piece is finished or broken off.</summary>
    static (long Done, long Total) Parts(string file)
    {
        long done = 0, total = 0;
        foreach (var p in Directory.EnumerateFiles(Path.GetDirectoryName(file)!, Path.GetFileName(file) + "-*"))
            try { using var s = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); if (JsonNode.Parse(s) is JsonObject o) { done += (long)(Hub.Num(o, "Completed") ?? 0); total += (long)(Hub.Num(o, "Size") ?? 0); } } catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
        return (done, total);
    }
    /// <summary>The name, once Ollama has filed the model under it.</summary>
    static string? Newest()
    {
        var d = new DirectoryInfo(Path.Combine(Ollama, "manifests")); if (!d.Exists) return null;
        var f = d.EnumerateFiles("*", SearchOption.AllDirectories).MaxBy(x => x.LastWriteTimeUtc); return f != null && DateTime.UtcNow - f.LastWriteTimeUtc < TimeSpan.FromMinutes(2) ? f.Directory!.Name + ":" + f.Name : null;
    }
}
