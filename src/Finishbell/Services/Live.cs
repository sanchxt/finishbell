using System.Collections.Concurrent;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Vortice.WIC;

namespace Finishbell.Services;

/// <summary>
/// A page for your phone that shows what is running, with the newest frame, and can do a fixed list of things if you let it. It is served by this PC to your
/// own network and nothing else: only private addresses are answered. The page itself holds nothing; everything it asks and hears goes through <see cref="Veil"/>,
/// with the secret from the scanned code. Off until switched on.
/// </summary>
sealed class Live(Hub hub, Settings set, Func<Func<JsonObject>, Task<JsonObject>> onUi, Action<JsonObject> more, Func<JsonObject, Task<(JsonObject Said, byte[]? Data)>> act)
{
    sealed class Visit { public required Veil Veil; public DateTime Used = DateTime.UtcNow; public string Device = "", Name = ""; public bool Pc; }
    readonly ConcurrentDictionary<string, Visit> _visits = []; byte[] _secret = []; readonly Lock _sync = new();
    TaskCompletionSource _news = new(TaskCreationOptions.RunContinuationsAsynchronously);
    /// <summary>Something on the island changed: whoever waits for news gets it now.</summary>
    public void News() { if (!_visits.IsEmpty) Interlocked.Exchange(ref _news, new(TaskCreationOptions.RunContinuationsAsynchronously)).TrySetResult(); }
    /// <summary>Phones that looked in, newest first, and whether one is looking right now.</summary>
    public readonly ConcurrentDictionary<string, (string Name, DateTime At, bool Pc)> Phones = [];
    public bool Watched => Phones.Values.Any(p => !p.Pc && DateTime.UtcNow - p.At < TimeSpan.FromSeconds(25));
    /// <summary>A new code. Every phone that has the old one is out at once.</summary>
    public void Renew() { lock (_sync) { Secrets.Set("phone", "code", Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant()); Secrets.Set("phone", "known", ""); _secret = []; _visits.Clear(); Phones.Clear(); _wrong.Clear(); } }
    /// <summary>Empty while the file with the keys cannot be read: then nobody gets in, and no new code is made either.</summary>
    string Code() { lock (_sync) { var c = Secrets.Get("phone", "code"); if (c.Length != 32) { if (!Secrets.Ready) return ""; Renew(); c = Secrets.Get("phone", "code"); if (c.Length != 32) return ""; } if (_secret.Length == 0) _secret = Convert.FromHexString(c); return c; } }
    const int DefaultPort = 47822; static bool Testing => Environment.GetEnvironmentVariable("FINISHBELL_TEST") == "1";
    TcpListener? _l; public int Port { get; private set; } public string Problem = ""; int _busy; Dictionary<string, string> _pics = [];
    readonly ConcurrentDictionary<IPAddress, (int Wrong, DateTime At)> _wrong = []; readonly ConcurrentDictionary<string, (DateTime Stamp, byte[] Jpeg)> _small = [];

    public static string NewKey() => Convert.ToHexString(RandomNumberGenerator.GetBytes(12)).ToLowerInvariant();

    /// <summary>Follows the setting. Cheap to call often.</summary>
    public void Follow()
    {
        if (!set.PhoneView) { _l?.Stop(); _l = null; Port = 0; Problem = ""; _small.Clear(); _visits.Clear(); Phones.Clear(); return; } Code(); if (_l != null) return;
        // Tests stay on this PC, so that they never ask for a hole in the firewall.
        var where = Testing ? IPAddress.Loopback : IPAddress.Any;
        foreach (int p in new[] { DefaultPort, 0 }) try { var l = new TcpListener(where, p) { ExclusiveAddressUse = true }; l.Start(); _l = l; Port = ((IPEndPoint)l.LocalEndpoint).Port; Problem = ""; _ = Accept(l); return; } catch (SocketException e) { Problem = e.Message; }
        Log.Write("phone page: " + Problem);
    }

    /// <summary>Where a phone can find this PC: on the home network, and over Tailscale if it is there.</summary>
    public JsonArray Links()
    {
        var a = new JsonArray(); if (_l == null) return a; if (Testing) { a.Add(new JsonObject { ["name"] = "This PC", ["url"] = $"http://127.0.0.1:{Port}/#{Code()}" }); return a; }
        foreach (var n in NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback))
        {
            var p = n.GetIPProperties(); foreach (var ip in p.UnicastAddresses.Select(u => u.Address).Where(i => i.AddressFamily == AddressFamily.InterNetwork && Private(i)))
            {
                bool tail = ip.GetAddressBytes() is [100, ..]; if (!tail && !p.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any))) continue; // virtual switches lead nowhere
                a.Add(new JsonObject { ["name"] = tail ? "Tailscale, from anywhere" : n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ? "Wi-Fi" : "Home network", ["url"] = $"http://{ip}:{Port}/#{Code()}" });
            }
        }
        return a;
    }

    internal static bool Private(IPAddress a)
    {
        if (a.IsIPv4MappedToIPv6) a = a.MapToIPv4(); if (IPAddress.IsLoopback(a)) return true; if (a.AddressFamily != AddressFamily.InterNetwork) return false;
        return a.GetAddressBytes() is [10, ..] or [192, 168, ..] or [172, >= 16 and <= 31, ..] or [100, >= 64 and <= 127, ..];
    }

    async Task Accept(TcpListener l)
    {
        while (true) try { var c = await l.AcceptTcpClientAsync(); if (Interlocked.Increment(ref _busy) > 24) { Interlocked.Decrement(ref _busy); c.Dispose(); continue; } _ = Task.Run(async () => { try { await Serve(c); } finally { Interlocked.Decrement(ref _busy); } }); }
            catch (Exception e) when (e is ObjectDisposedException or InvalidOperationException) { return; } catch (SocketException) { if (_l != l) return; await Task.Delay(200); }
    }

    async Task Serve(TcpClient c)
    {
        using (c)
        try
        {
            if ((c.Client.RemoteEndPoint as IPEndPoint)?.Address is not { } from || !Private(from)) return; if (from.IsIPv4MappedToIPv6) from = from.MapToIPv4();
            // Guessing is pointless with a key this long, and still not something to sit through.
            if (_wrong.TryGetValue(from, out var w) && w.Wrong >= 20 && DateTime.UtcNow - w.At < TimeSpan.FromMinutes(10)) return;
            var s = c.GetStream(); using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(8)); var buf = new byte[8192]; int n = 0, end; while ((end = buf.AsSpan(0, n).IndexOf("\r\n\r\n"u8)) < 0) { if (n == buf.Length) return; int k = await s.ReadAsync(buf.AsMemory(n), limit.Token); if (k == 0) return; n += k; }
            var head = Encoding.ASCII.GetString(buf, 0, end).Split("\r\n"); var first = head[0].Split(' '); if (first.Length < 2) return; string path = first[1].Split('?')[0];
            // The page is the same for everybody and says nothing. Links from before it could do anything lead to it as well, and it asks for the new code.
            if (first[0] == "GET") { bool page = path == "/" || path.Length is 25 or 26 && path.AsSpan(1, 24).ToString().All(char.IsAsciiHexDigitLower); if (!page) { await Reply(s, 404, "text/plain", [], limit.Token); return; } using var m = new MemoryStream(); using var html = typeof(Live).Assembly.GetManifestResourceStream("live.html")!; html.CopyTo(m); await Reply(s, 200, "text/html; charset=utf-8", m.ToArray(), limit.Token); return; }
            if (first[0] != "POST") { await Reply(s, 405, "text/plain", [], limit.Token); return; }
            int size = head.Select(h => h.Split(':', 2)).Where(h => h.Length == 2 && h[0].Equals("Content-Length", StringComparison.OrdinalIgnoreCase)).Select(h => int.TryParse(h[1].Trim(), out int v) ? v : -1).FirstOrDefault(-1); if (size is < 0 or > 400_000) { await Reply(s, 413, "text/plain", [], limit.Token); return; }
            var body = new byte[size]; int have = Math.Min(size, n - end - 4); Array.Copy(buf, end + 4, body, 0, have); while (have < size) { int k = await s.ReadAsync(body.AsMemory(have), limit.Token); if (k == 0) return; have += k; }
            byte[] secret; lock (_sync) secret = Code().Length == 32 ? _secret : []; if (secret.Length != 16) { await Reply(s, 503, "text/plain", [], limit.Token); return; } async Task Bad(int code) { _wrong.AddOrUpdate(from, (1, DateTime.UtcNow), (_, o) => (DateTime.UtcNow - o.At > TimeSpan.FromMinutes(10) ? 1 : o.Wrong + 1, DateTime.UtcNow)); await Reply(s, code, "text/plain", [], limit.Token); }
            if (path == "/hi")
            {
                var said = Encoding.ASCII.GetString(body).Split(' '); if (said.Length != 2 || said[0].Length != 32 || !said[0].All(char.IsAsciiHexDigit) || !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Veil.Proof(secret, said[0])), Encoding.ASCII.GetBytes(said[1]))) { await Bad(403); return; }
                var b = RandomNumberGenerator.GetBytes(16); string id = Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant(); while (_visits.Count >= 32) _visits.TryRemove(_visits.MinBy(v => v.Value.Used).Key, out _); lock (_sync) { if (_secret != secret) return; _visits[id] = new() { Veil = new(secret, Convert.FromHexString(said[0]), b) }; }
                await Reply(s, 200, "text/plain", Encoding.ASCII.GetBytes($"{id} {Convert.ToHexString(b).ToLowerInvariant()}"), limit.Token); return;
            }
            if (!path.StartsWith("/x/", StringComparison.Ordinal) || !_visits.TryGetValue(path[3..], out var who)) { await Reply(s, 410, "text/plain", [], limit.Token); return; } // the PC was restarted: the page says hello again
            if (who.Veil.Read(body) is not { } msg) { await Bad(403); return; } who.Used = DateTime.UtcNow; if (JsonNode.Parse(msg.Text) is not JsonObject ask) return; string op = Hub.Str(ask, "op") ?? ""; JsonObject answer; byte[]? data = null;
            // Every message says which phone it is from. Without that nothing is done, so nobody can use a found code without being announced.
            if (Hub.Str(ask, "device") is { Length: 16 } dev && dev.All(char.IsAsciiHexDigit)) { who.Pc = ask["pc"] is JsonValue pv && pv.TryGetValue(out bool isPc) && isPc; Meet(who, dev, Hub.Clip(Link.One(Hub.Str(ask, "name"), 30), 30) is { Length: > 0 } nm ? nm : "A phone"); } else if (who.Device.Length == 0) { await Bad(403); return; }
            switch (op)
            {
                case "now":
                    Phones[who.Device] = (who.Name, DateTime.UtcNow, who.Pc); string had = Hub.Str(ask, "have") ?? ""; var until = DateTime.UtcNow.AddSeconds(Math.Clamp(Hub.Num(ask, "wait") ?? 0, 0, 20)); string mark;
                    // It answers when something has changed, so the page is quick without asking all the time.
                    while (true) { var news = _news.Task; answer = await onUi(Now); mark = Mark(answer); if (mark != had || DateTime.UtcNow >= until || !set.PhoneView || !_visits.ContainsKey(path[3..])) break; await Task.WhenAny(news, Task.Delay(2000)); await Task.Delay(400); } answer["mark"] = mark; break;
                case "pic": string pic = (Hub.Str(ask, "id") ?? "").Split('.')[0]; answer = []; if (_pics.TryGetValue(pic, out var f)) data = Small(f); if (data == null) answer["error"] = "gone"; break;
                default: (answer, data) = await act(ask); break;
            }
            var text = Encoding.UTF8.GetBytes(answer.ToJsonString()); using var slow = new CancellationTokenSource(TimeSpan.FromSeconds(20)); await Reply(s, 200, "application/octet-stream", who.Veil.Answer(msg.N, data == null ? text : [.. text, (byte)'\n', .. data]), slow.Token);
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or SocketException or ObjectDisposedException) { }
        catch (Exception e) { Log.Write("phone page: " + e.Message); }
    }
    /// <summary>What counts as a change: everything but the seconds going by.</summary>
    static string Mark(JsonObject o) { var c = (JsonObject)o.DeepClone(); foreach (var k in new[] { "jobs", "timers" }) foreach (var j in c[k] as JsonArray ?? []) if (j is JsonObject x) { x.Remove("ran"); x.Remove("left"); } if (c["song"] is JsonObject m) m.Remove("at"); return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(c.ToJsonString())))[..16]; }
    /// <summary>A phone that was not here before is announced, so that nobody uses your code without you knowing.</summary>
    void Meet(Visit v, string device, string name)
    {
        v.Device = device; v.Name = name; if (Phones.ContainsKey(device)) return; Phones[device] = (name, DateTime.UtcNow, v.Pc); var known = Secrets.Get("phone", "known").Split(',', StringSplitOptions.RemoveEmptyEntries); if (known.Contains(device)) return; Secrets.Set("phone", "known", string.Join(',', known.TakeLast(19).Append(device))); Log.Write("phone page: a new phone");
        hub.Post(() => hub.Tell(new() { Key = "newphone", Title = name + " is connected", Icon = "\uE8EA", Priority = 70, Rows = { new("why", set.PhoneDo ? "It can see what runs and control this PC" : "It can see what runs", "Not yours? Make a new code in Settings, Away") } }));
    }
    static async Task Reply(NetworkStream s, int code, string type, byte[] b, CancellationToken t)
    {
        await s.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {code} {(code == 200 ? "OK" : "No")}\r\nContent-Type: {type}\r\nContent-Length: {b.Length}\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer\r\nX-Content-Type-Options: nosniff\r\nX-Frame-Options: DENY\r\nContent-Security-Policy: default-src 'none'; img-src blob: data:; connect-src 'self'; style-src 'unsafe-inline'; script-src 'unsafe-inline'; base-uri 'none'; form-action 'none'\r\nConnection: close\r\n\r\n"), t); await s.WriteAsync(b, t); await s.FlushAsync(t);
    }

    /// <summary>What the page shows. Runs on the UI thread. Pictures get a name that says nothing about where they are.</summary>
    JsonObject Now()
    {
        var pics = new Dictionary<string, string>(); var jobs = new JsonArray();
        foreach (var j in hub.Jobs.Values.OrderBy(j => j.Phase != Phase.Running).ThenByDescending(j => j.Started).Take(20))
        {
            var o = new JsonObject { ["id"] = j.Id, ["icon"] = j.Icon, ["title"] = j.Title, ["detail"] = j.Asks.Length > 0 ? j.Asks : j.Detail, ["state"] = j.Asks.Length > 0 ? "asks" : j.Phase.ToString().ToLowerInvariant(), ["progress"] = j.Progress, ["left"] = j.Phase == Phase.Running ? j.Remaining : null, ["ran"] = Math.Round(j.Elapsed.TotalSeconds) };
            if (j.Preview.Length > 0 && File.Exists(j.Preview)) { string id = Convert.ToHexString(SHA256.HashData([.. _secret, .. Encoding.UTF8.GetBytes(j.Id)]))[..16]; pics[id] = j.Preview; o["pic"] = $"{id}.{File.GetLastWriteTimeUtc(j.Preview).Ticks:x}"; } jobs.Add((JsonNode)o);
        }
        _pics = pics; var all = new JsonObject
        {
            ["pc"] = Environment.MachineName, ["jobs"] = jobs, ["agents"] = new JsonArray([.. hub.Shown().Take(12).Select(a => (JsonNode)new JsonObject { ["name"] = a.AgentName, ["project"] = a.Project, ["state"] = hub.Requests.Any(q => q.Session == a) ? "asks" : a.State.ToString().ToLowerInvariant(), ["doing"] = a.State == AgentState.Working ? a.Doing : a.Title })]),
            ["notes"] = new JsonArray([.. hub.Notices.Where(x => x.Key is not ("check" or "newphone" or "phonetext")).Select(x => (JsonNode)new JsonObject { ["title"] = x.Title, ["rows"] = new JsonArray([.. x.Rows.Where(r => r.Id != "windows").Select(r => (JsonNode)new JsonArray(r.Title, r.Detail))]) })]),
        };
        more(all); return all;
    }

    /// <summary>Blue, green, red and an unused byte per dot, as Windows gives them, into a picture.</summary>
    internal static byte[] Jpeg(byte[] dots, uint w, uint h)
    {
        using var wic = new IWICImagingFactory(); var pin = System.Runtime.InteropServices.GCHandle.Alloc(dots, System.Runtime.InteropServices.GCHandleType.Pinned); using var bmp = wic.CreateBitmapFromMemory(w, h, PixelFormat.Format32bppBGR, pin.AddrOfPinnedObject(), w * 4, (uint)dots.Length); pin.Free(); using var conv = wic.CreateFormatConverter(); conv.Initialize(bmp, PixelFormat.Format24bppBGR, BitmapDitherType.None, null, 0, BitmapPaletteType.Custom); return Encode(wic, conv, w, h);
    }
    static byte[] Encode(IWICImagingFactory wic, IWICFormatConverter conv, uint w, uint h)
    {
        var o = new MemoryStream(); using (var enc = wic.CreateEncoder(ContainerFormat.Jpeg, o)) { using var part = enc.CreateNewFrame(out var props); part.Initialize(props); part.SetSize(w, h); var fmt = PixelFormat.Format24bppBGR; part.SetPixelFormat(ref fmt); part.WriteSource(conv); part.Commit(); enc.Commit(); props?.Dispose(); } return o.ToArray();
    }

    /// <summary>A frame can be 4K; a phone wants something it can load over Wi-Fi in an instant.</summary>
    public static byte[]? Shrink(string path) { var jpg = Small(path, []); return jpg is { Length: < 1_900_000 } ? jpg : null; }
    byte[]? Small(string path) => Small(path, _small);
    /// <summary>Where the page is, without the code.</summary>
    public string? Page() => _l != null && Links() is { Count: > 0 } l ? Hub.Str((JsonObject)l[0]!, "url")!.Split('#')[0] : null;
    static byte[]? Small(string path, ConcurrentDictionary<string, (DateTime Stamp, byte[] Jpeg)> _small)
    {
        try
        {
            var stamp = File.GetLastWriteTimeUtc(path); if (_small.TryGetValue(path, out var had) && had.Stamp == stamp) return had.Jpeg; var mem = new MemoryStream(); using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) { if (f.Length > 200 << 20) return null; f.CopyTo(mem); } mem.Position = 0;
            using var wic = new IWICImagingFactory(); using var dec = wic.CreateDecoderFromStream(mem, DecodeOptions.CacheOnLoad); using var frame = dec.GetFrame(0); var size = frame.Size; double k = Math.Min(1, 1000d / Math.Max(size.Width, size.Height)); uint w = (uint)Math.Max(1, size.Width * k), h = (uint)Math.Max(1, size.Height * k);
            using var sc = wic.CreateBitmapScaler(); sc.Initialize(frame, w, h, BitmapInterpolationMode.Fant); using var conv = wic.CreateFormatConverter(); conv.Initialize(sc, PixelFormat.Format24bppBGR, BitmapDitherType.None, null, 0, BitmapPaletteType.Custom);
            if (_small.Count > 12) _small.Clear(); var jpg = Encode(wic, conv, w, h); _small[path] = (stamp, jpg); return jpg;
        }
        catch (Exception e) { Log.Write("phone picture: " + e.Message); return null; }
    }
}
