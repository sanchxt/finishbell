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
/// A page for your phone that shows what is running, with the newest frame. It is served by this PC to your own network and nothing else: only
/// private addresses are answered, only with the secret link, and there is nothing on it to press. Off until switched on.
/// </summary>
sealed class Live(Hub hub, Settings set, Func<Func<JsonObject>, Task<JsonObject>> onUi)
{
    const int DefaultPort = 47822; static bool Testing => Environment.GetEnvironmentVariable("FINISHBELL_TEST") == "1";
    TcpListener? _l; public int Port { get; private set; } public string Problem = ""; int _busy; Dictionary<string, string> _pics = [];
    readonly ConcurrentDictionary<IPAddress, (int Wrong, DateTime At)> _wrong = []; readonly ConcurrentDictionary<string, (DateTime Stamp, byte[] Jpeg)> _small = [];

    public static string NewKey() => Convert.ToHexString(RandomNumberGenerator.GetBytes(12)).ToLowerInvariant();

    /// <summary>Follows the setting. Cheap to call often.</summary>
    public void Follow()
    {
        if (!set.PhoneView) { _l?.Stop(); _l = null; Port = 0; Problem = ""; _small.Clear(); return; } if (_l != null) return;
        // Tests stay on this PC, so that they never ask for a hole in the firewall.
        var where = Testing ? IPAddress.Loopback : IPAddress.Any;
        foreach (int p in new[] { DefaultPort, 0 }) try { var l = new TcpListener(where, p) { ExclusiveAddressUse = true }; l.Start(); _l = l; Port = ((IPEndPoint)l.LocalEndpoint).Port; Problem = ""; _ = Accept(l); return; } catch (SocketException e) { Problem = e.Message; }
        Log.Write("phone page: " + Problem);
    }

    /// <summary>Where a phone can find this PC: on the home network, and over Tailscale if it is there.</summary>
    public JsonArray Links()
    {
        var a = new JsonArray(); if (_l == null) return a; if (Testing) { a.Add(new JsonObject { ["name"] = "This PC", ["url"] = $"http://127.0.0.1:{Port}/{set.PhoneViewKey}/" }); return a; }
        foreach (var n in NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback))
        {
            var p = n.GetIPProperties(); foreach (var ip in p.UnicastAddresses.Select(u => u.Address).Where(i => i.AddressFamily == AddressFamily.InterNetwork && Private(i)))
            {
                bool tail = ip.GetAddressBytes() is [100, ..]; if (!tail && !p.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any))) continue; // virtual switches lead nowhere
                a.Add(new JsonObject { ["name"] = tail ? "Tailscale, from anywhere" : n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ? "Wi-Fi" : "Home network", ["url"] = $"http://{ip}:{Port}/{set.PhoneViewKey}/" });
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
            var s = c.GetStream(); using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(8)); var buf = new byte[8192]; int n = 0; while (buf.AsSpan(0, n).IndexOf("\r\n\r\n"u8) < 0) { if (n == buf.Length) return; int k = await s.ReadAsync(buf.AsMemory(n), limit.Token); if (k == 0) return; n += k; }
            var first = Encoding.ASCII.GetString(buf, 0, Array.IndexOf(buf, (byte)'\r')).Split(' '); if (first.Length < 2 || first[0] != "GET") { await Reply(s, 405, "text/plain", [], limit.Token); return; }
            var p = first[1].Split('?')[0].Split('/'); string key = set.PhoneViewKey;
            if (p.Length < 3 || key.Length < 20 || !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(p[1]), Encoding.ASCII.GetBytes(key))) { if (p.Length > 1 && p[1] is not ("favicon.ico" or "apple-touch-icon.png" or "apple-touch-icon-precomposed.png")) _wrong.AddOrUpdate(from, (1, DateTime.UtcNow), (_, o) => (DateTime.UtcNow - o.At > TimeSpan.FromMinutes(10) ? 1 : o.Wrong + 1, DateTime.UtcNow)); await Reply(s, 404, "text/plain", [], limit.Token); return; }
            switch (p[2])
            {
                case "": using (var m = new MemoryStream()) { using var html = typeof(Live).Assembly.GetManifestResourceStream("live.html")!; html.CopyTo(m); await Reply(s, 200, "text/html; charset=utf-8", m.ToArray(), limit.Token); } break;
                case "now": await Reply(s, 200, "application/json", Encoding.UTF8.GetBytes((await onUi(Now)).ToJsonString()), limit.Token); break;
                case "pic" when p.Length > 3 && _pics.TryGetValue(p[3], out var f) && Small(f) is { } jpg: await Reply(s, 200, "image/jpeg", jpg, limit.Token); break;
                default: await Reply(s, 404, "text/plain", [], limit.Token); break;
            }
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or SocketException or ObjectDisposedException) { }
        catch (Exception e) { Log.Write("phone page: " + e.Message); }
    }
    static async Task Reply(NetworkStream s, int code, string type, byte[] b, CancellationToken t)
    {
        await s.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {code} {(code == 200 ? "OK" : "No")}\r\nContent-Type: {type}\r\nContent-Length: {b.Length}\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer\r\nX-Content-Type-Options: nosniff\r\nX-Frame-Options: DENY\r\nContent-Security-Policy: default-src 'none'; img-src 'self' data:; connect-src 'self'; style-src 'unsafe-inline'; script-src 'unsafe-inline'\r\nConnection: close\r\n\r\n"), t); await s.WriteAsync(b, t); await s.FlushAsync(t);
    }

    /// <summary>What the page shows. Runs on the UI thread. Pictures get a name that says nothing about where they are.</summary>
    JsonObject Now()
    {
        var pics = new Dictionary<string, string>(); var jobs = new JsonArray();
        foreach (var j in hub.Jobs.Values.OrderBy(j => j.Phase != Phase.Running).ThenByDescending(j => j.Started).Take(20))
        {
            var o = new JsonObject { ["title"] = j.Title, ["detail"] = j.Asks.Length > 0 ? j.Asks : j.Detail, ["state"] = j.Asks.Length > 0 ? "asks" : j.Phase.ToString().ToLowerInvariant(), ["progress"] = j.Progress, ["left"] = j.Phase == Phase.Running ? j.Remaining : null, ["ran"] = Math.Round(j.Elapsed.TotalSeconds) };
            if (j.Preview.Length > 0 && File.Exists(j.Preview)) { string id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(set.PhoneViewKey + j.Id)))[..16]; pics[id] = j.Preview; o["pic"] = $"{id}?{File.GetLastWriteTimeUtc(j.Preview).Ticks:x}"; } jobs.Add((JsonNode)o);
        }
        _pics = pics; return new()
        {
            ["pc"] = Environment.MachineName, ["jobs"] = jobs, ["agents"] = new JsonArray([.. hub.Shown().Take(12).Select(a => (JsonNode)new JsonObject { ["name"] = a.AgentName, ["project"] = a.Project, ["state"] = hub.Requests.Any(q => q.Session == a) ? "asks" : a.State.ToString().ToLowerInvariant(), ["doing"] = a.State == AgentState.Working ? a.Doing : a.Title })]),
            ["notes"] = new JsonArray([.. hub.Notices.Where(x => x.Key != "check").Select(x => (JsonNode)new JsonObject { ["title"] = x.Title, ["rows"] = new JsonArray([.. x.Rows.Where(r => r.Id != "windows").Select(r => (JsonNode)new JsonArray(r.Title, r.Detail))]) })]),
        };
    }

    /// <summary>A frame can be 4K; a phone wants something it can load over Wi-Fi in an instant.</summary>
    byte[]? Small(string path)
    {
        try
        {
            var stamp = File.GetLastWriteTimeUtc(path); if (_small.TryGetValue(path, out var had) && had.Stamp == stamp) return had.Jpeg; var mem = new MemoryStream(); using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) { if (f.Length > 200 << 20) return null; f.CopyTo(mem); } mem.Position = 0;
            using var wic = new IWICImagingFactory(); using var dec = wic.CreateDecoderFromStream(mem, DecodeOptions.CacheOnLoad); using var frame = dec.GetFrame(0); var size = frame.Size; double k = Math.Min(1, 1000d / Math.Max(size.Width, size.Height)); uint w = (uint)Math.Max(1, size.Width * k), h = (uint)Math.Max(1, size.Height * k);
            using var sc = wic.CreateBitmapScaler(); sc.Initialize(frame, w, h, BitmapInterpolationMode.Fant); using var conv = wic.CreateFormatConverter(); conv.Initialize(sc, PixelFormat.Format24bppBGR, BitmapDitherType.None, null, 0, BitmapPaletteType.Custom);
            var o = new MemoryStream(); using (var enc = wic.CreateEncoder(ContainerFormat.Jpeg, o)) { using var part = enc.CreateNewFrame(out var props); part.Initialize(props); part.SetSize(w, h); var fmt = PixelFormat.Format24bppBGR; part.SetPixelFormat(ref fmt); part.WriteSource(conv); part.Commit(); enc.Commit(); props?.Dispose(); }
            if (_small.Count > 12) _small.Clear(); var jpg = o.ToArray(); _small[path] = (stamp, jpg); return jpg;
        }
        catch (Exception e) { Log.Write("phone picture: " + e.Message); return null; }
    }
}
