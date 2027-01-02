using System.Net;
using System.Net.Http;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Finishbell.Services;

/// <summary>A 3D printer on the home network. It is only ever asked how far it is: nothing here can start, stop or heat anything.</summary>
abstract class Printer(Machine m, Hub hub) : Link(m, hub)
{
    protected enum Is { Idle, Printing, Paused, Done, Failed, Stopped }
    protected sealed record Look(Is State, string Name = "", double? Progress = null, double? Left = null, string Detail = "", double? Ran = null);
    string? _job; string _name = ""; double _far; DateTime? _paused; protected static readonly TimeSpan Every = TimeSpan.FromSeconds(Testing ? .3 : 5), Seldom = TimeSpan.FromSeconds(Testing ? .3 : 20);
    protected bool Busy => _job != null;

    /// <summary>Turns what the printer says into one job per print. A print that was over before anybody looked is nobody's news.</summary>
    protected void Track(Look now)
    {
        bool on = now.State is Is.Printing or Is.Paused; string name = Title(now.Name);
        if (on && _job != null && name.Length > 0 && _name.Length > 0 && name != _name) { Forget(_job); _job = null; }
        if (on)
        {
            bool first = _job == null; if (first) { _job = "print-" + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(); _name = ""; _far = 0; _paused = null; } if (name.Length > 0) _name = name; _far = now.Progress ?? _far; if (now.State == Is.Paused) _paused ??= DateTime.UtcNow; else _paused = null;
            bool waits = _paused is { } p && DateTime.UtcNow - p > TimeSpan.FromSeconds(Testing ? 1 : 60); var o = Said("running"); o["progress"] = now.Progress is { } f ? Math.Clamp(f, 0, .999) : null; o["eta"] = now.State == Is.Printing && now.Left is > 0 ? now.Left : null; o["detail"] = now.State == Is.Paused ? "Paused" + (now.Detail.Length > 0 ? ": " + now.Detail : "") : now.Detail; o["asks"] = waits ? now.Detail.Length > 0 ? now.Detail : "It is paused and waits for you" : ""; if (first && now.Ran is > 0) o["elapsed"] = now.Ran; Show(_job!, o); return;
        }
        if (_job == null) return; string job = _job; _job = null;
        // Some printers never say "finished": they are simply ready again, with the whole file behind them.
        if (now.State == Is.Done || now.State == Is.Idle && Math.Max(_far, now.Progress ?? 0) >= .99) { var o = Said("done"); o["asks"] = ""; Show(job, o); }
        else if (now.State == Is.Failed) { var o = Said("failed"); o["asks"] = ""; o["detail"] = now.Detail.Length > 0 ? now.Detail : "The printer stopped with an error"; Show(job, o); }
        else Forget(job); // stopped by hand, by somebody who knows
    }
    JsonObject Said(string state) => new() { ["title"] = _name.Length > 0 ? _name : "3D print", ["icon"] = "print", ["state"] = state };
    static string Title(string file) => Regex.Replace(One(file.Replace('\\', '/').Split('/')[^1], 80), @"(\.gcode)?\.(gcode|bgcode|gco|g|3mf)$", "", RegexOptions.IgnoreCase).Replace('_', ' ').Trim();
    protected static double? N(JsonNode? o, string k) => o is JsonObject x ? Hub.Num(x, k) : null; protected static string S(JsonNode? o, string k) => o is JsonObject x ? Hub.Str(x, k) ?? "" : "";
    protected static string Plainly(Exception e) => e switch
    {
        HttpRequestException { InnerException: SocketException s } => Plainly(s), SocketException { SocketErrorCode: SocketError.ConnectionRefused } => "It refused the connection", SocketException { SocketErrorCode: SocketError.HostNotFound or SocketError.NoData } => "There is nothing with that name on your network", SocketException or TaskCanceledException or TimeoutException => "It did not answer. Is it on?",
        HttpRequestException { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden } => "It did not accept the key", HttpRequestException { StatusCode: HttpStatusCode.NotFound } => "Something else answers at that address", HttpRequestException { StatusCode: { } c } => $"It answered with error {(int)c}", JsonException => "Something else answers at that address", _ => e.Message
    };
    protected override string Explain(Exception e) => Plainly(e);
}

/// <summary>Klipper (Moonraker), OctoPrint and Prusa's own PrusaLink, which all answer over plain HTTP.</summary>
sealed class WebPrinter(Machine m, Hub hub, string key) : Printer(m, hub)
{
    public static bool Valid(string host) => host.Length is > 0 and < 200 && Uri.TryCreate(Address(host), UriKind.Absolute, out var u) && u.Scheme is "http" or "https" && u.Host.Length > 0 && u.UserInfo.Length == 0 && u.Query.Length == 0 && u.Fragment.Length == 0 && !host.Any(char.IsWhiteSpace);
    static string Address(string host) => (host.Contains("://", StringComparison.Ordinal) ? host : "http://" + host).TrimEnd('/') + "/";

    protected override async Task Talk(CancellationToken off)
    {
        if (!Valid(M.Host)) throw new IOException("That is not an address"); var at = new Uri(Address(M.Host)); if (M.Kind == "klipper" && at.IsDefaultPort && !Regex.IsMatch(M.Host, @":\d+/?$")) at = new UriBuilder(at) { Port = at.Scheme == "http" ? 7125 : 443 }.Uri;
        // No way round by another address: a redirect could carry the key somewhere else.
        using var h = new SocketsHttpHandler { AllowAutoRedirect = false, UseProxy = false, UseCookies = false, ConnectTimeout = TimeSpan.FromSeconds(6), PreAuthenticate = true }; if (M.Kind == "prusa") h.Credentials = new CredentialCache { { at, "Digest", new NetworkCredential("maker", key) } };
        using var web = new HttpClient(h) { BaseAddress = at, Timeout = TimeSpan.FromSeconds(10), MaxResponseContentBufferSize = 2_000_000 }; if (key.Length > 0) web.DefaultRequestHeaders.TryAddWithoutValidation("X-Api-Key", key); int miss = 0;
        while (true)
        {
            try { var now = M.Kind switch { "klipper" => await Klipper(web, off), "prusa" => await Prusa(web, off), _ => await Octo(web, off) }; miss = 0; Connected(); Track(now); }
            catch (Exception e) when (!off.IsCancellationRequested && Good && ++miss < 4 && e is HttpRequestException { StatusCode: null } or TaskCanceledException) { off.ThrowIfCancellationRequested(); } // a busy printer misses a beat now and then
            await Task.Delay(Busy ? Every : Seldom, off);
        }
    }
    static async Task<JsonNode?> Get(HttpClient web, string path, CancellationToken off) { using var r = await web.GetAsync(path, off); if ((int)r.StatusCode is >= 300 and < 400) throw new HttpRequestException(null, null, HttpStatusCode.NotFound); r.EnsureSuccessStatusCode(); return r.StatusCode == HttpStatusCode.NoContent ? null : JsonNode.Parse(await r.Content.ReadAsStringAsync(off)); }

    static async Task<Look> Klipper(HttpClient web, CancellationToken off)
    {
        if ((await Get(web, "printer/objects/query?print_stats&display_status&virtual_sdcard", off) as JsonObject)?["result"]?["status"] is not JsonObject s) throw new JsonException(); var p = s["print_stats"]; double? far = N(s["display_status"], "progress") is > 0 and { } d ? d : N(s["virtual_sdcard"], "progress"), ran = N(p, "print_duration"); string say = One(S(p, "message"), 90);
        // Klipper gives no time of its own, so this is how long the rest takes at the pace so far.
        double? left = far is > .03 && ran is > 60 ? ran * (1 - far) / far : null; return S(p, "state") switch { "printing" => new(Is.Printing, S(p, "filename"), far, left, "", ran), "paused" => new(Is.Paused, S(p, "filename"), far, null, say), "complete" => new(Is.Done), "error" => new(Is.Failed, Detail: say), "cancelled" => new(Is.Stopped), _ => new(Is.Idle) };
    }
    static async Task<Look> Octo(HttpClient web, CancellationToken off)
    {
        if (await Get(web, "api/job", off) is not JsonObject o || Hub.Str(o, "state") is not { } state) throw new JsonException(); var p = o["progress"]; var f = (o["job"] as JsonObject)?["file"];
        // Its "completion" is described as a percentage and shown as a fraction, so this counts the file itself, which cannot be read two ways.
        double? far = N(p, "filepos") is { } at && N(f, "size") is > 0 and { } size ? at / size : N(p, "completion") is { } c ? c / 100 : null; string name = S(f, "display") is { Length: > 0 } n ? n : S(f, "name");
        return state.ToLowerInvariant() switch { var s when s.StartsWith("offline after error", StringComparison.Ordinal) || s.StartsWith("error", StringComparison.Ordinal) => new(Is.Failed, Detail: One(S(o, "error"), 90)), var s when s.StartsWith("offline", StringComparison.Ordinal) => new(Is.Failed, Detail: "OctoPrint lost the printer"), "paused" or "pausing" => new(Is.Paused, name, far), "cancelling" => new(Is.Stopped), var s when s.StartsWith("printing", StringComparison.Ordinal) || s is "finishing" or "resuming" || s.StartsWith("starting", StringComparison.Ordinal) => new(Is.Printing, name, far, N(p, "printTimeLeft"), "", N(p, "printTime")), _ => new(Is.Idle, Progress: far) };
    }
    string _file = ""; double _of = -1;
    async Task<Look> Prusa(HttpClient web, CancellationToken off)
    {
        if (await Get(web, "api/v1/status", off) is not JsonObject o || o["printer"] is not JsonObject pr) throw new JsonException(); var j = o["job"]; double id = N(j, "id") ?? -1; string state = S(pr, "state");
        if (j != null && id != _of) { _of = id; _file = ""; if (await Get(web, "api/v1/job", off) is JsonObject job) _file = S(job["file"], "display_name") is { Length: > 0 } n ? n : S(job["file"], "name"); }
        double? far = N(j, "progress") / 100; return state switch { "PRINTING" => new(Is.Printing, _file, far, N(j, "time_remaining"), "", N(j, "time_printing")), "PAUSED" => new(Is.Paused, _file, far), "ATTENTION" => j != null ? new(Is.Paused, _file, far, null, "The printer needs attention") : new(Is.Idle), "FINISHED" => new(Is.Done), "STOPPED" => new(Is.Stopped), "ERROR" => new(Is.Failed), "BUSY" when j != null => new(Is.Printing, _file, far), _ => new(Is.Idle, Progress: far) };
    }
}

/// <summary>Bambu Lab printers, straight on the home network: the printer itself sends how far it is, over MQTT inside TLS. Nothing goes through Bambu's cloud.</summary>
sealed class Bambu(Machine m, Hub hub, string key, string serial, string pin, Action<string> pinned) : Printer(m, hub)
{
    string _pin = pin;
    public static bool Valid(string serial) => Regex.IsMatch(serial, "^[A-Za-z0-9]{8,24}$");
    protected override async Task Talk(CancellationToken off)
    {
        if (!Valid(serial)) throw new IOException("The serial number is missing"); var at = new Uri("tcp://" + M.Host); string? print = null; using var tcp = new TcpClient(); using (var c = CancellationTokenSource.CreateLinkedTokenSource(off)) { c.CancelAfter(8000); try { await tcp.ConnectAsync(at.Host, at.Port > 0 ? at.Port : 8883, c.Token); } catch (OperationCanceledException) when (!off.IsCancellationRequested) { throw new TimeoutException(); } }
        // The printer signs its own certificate. The first one seen is remembered, and another one later gets no access code.
        using var s = new SslStream(tcp.GetStream(), false, (_, cert, _, _) => { print = cert == null ? null : Convert.ToHexString(SHA256.HashData(cert.GetRawCertData())); return print != null && (_pin.Length == 0 || print == _pin); });
        try { await s.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = serial }, off).WaitAsync(TimeSpan.FromSeconds(10), off); } catch (System.Security.Authentication.AuthenticationException) { throw new IOException(print != null && _pin.Length > 0 && print != _pin ? "Another device answers at that address, so nothing was sent. If the printer was reset, take it off this list and add it again" : "It answers, but not the way a Bambu printer does"); }
        async Task Send(byte head, byte[] body) { var l = new List<byte> { head }; int n = body.Length; do { int b = n % 128; n /= 128; l.Add((byte)(n > 0 ? b | 128 : b)); } while (n > 0); l.AddRange(body); await s.WriteAsync(l.ToArray(), off); await s.FlushAsync(off); }
        static byte[] T(string x) { var b = Encoding.UTF8.GetBytes(x); return [(byte)(b.Length >> 8), (byte)b.Length, .. b]; }
        await Send(0x10, [.. T("MQTT"), 4, 0xC2, 0, 60, .. T("finishbell-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(4))), .. T("bblp"), .. T(key)]); var (k, a) = await Read(s, off); if (k >> 4 != 2 || a.Length < 2) throw new IOException("It answers, but not the way a Bambu printer does"); if (a[1] != 0) throw new IOException("It did not accept the access code");
        if (_pin.Length == 0) pinned(_pin = print!); await Send(0x82, [0, 1, .. T($"device/{serial}/report"), 0]); await Send(0x30, [.. T($"device/{serial}/request"), .. Encoding.UTF8.GetBytes("""{"pushing":{"sequence_id":"0","command":"pushall","version":1,"push_target":1}}""")]);
        using var ping = new Timer(_ => { try { _ = Send(0xC0, []).ContinueWith(t => t.Exception, TaskScheduler.Default); } catch (Exception e) when (e is ObjectDisposedException or InvalidOperationException) { } }, null, 30_000, 30_000); var all = new JsonObject(); Connected();
        while (true)
        {
            (k, a) = await Read(s, off); if (k >> 4 != 3 || a.Length < 2) continue; int n = (a[0] << 8 | a[1]) + 2 + ((k & 6) != 0 ? 2 : 0); if (n >= a.Length) continue; JsonObject? o; try { o = JsonNode.Parse(a.AsSpan(n)) as JsonObject; } catch (JsonException) { continue; } if (o?["print"] is not JsonObject p) continue;
            foreach (var x in new[] { "gcode_state", "mc_percent", "mc_remaining_time", "subtask_name", "gcode_file", "print_error", "layer_num", "total_layer_num" }) if (p[x] is { } v) all[x] = v.DeepClone(); // smaller models send only what changed
            string st = S(all, "gcode_state"), name = S(all, "subtask_name") is { Length: > 0 } sn ? sn : S(all, "gcode_file"); double err = N(all, "print_error") ?? 0; string code = err > 0 ? $"Error {(long)err >> 16:X4}-{(long)err & 0xFFFF:X4}" : "", layer = N(all, "layer_num") is > 0 and { } ln && N(all, "total_layer_num") is > 0 and { } ll ? $"Layer {ln:0} of {ll:0}" : "";
            Track(st switch { "RUNNING" => new(Is.Printing, name, N(all, "mc_percent") / 100, N(all, "mc_remaining_time") * 60, layer), "PREPARE" or "SLICING" => new(Is.Printing, name, null, null, "Getting ready"), "PAUSE" => new(Is.Paused, name, N(all, "mc_percent") / 100, null, code), "FINISH" => new(Is.Done), "FAILED" => err == 0x0300400C ? new(Is.Stopped) : new(Is.Failed, Detail: code), _ => new(Is.Idle) }); // 0300-400C: cancelled at the printer
        }
    }
    static async Task<(byte, byte[])> Read(SslStream s, CancellationToken off)
    {
        using var c = CancellationTokenSource.CreateLinkedTokenSource(off); c.CancelAfter(TimeSpan.FromSeconds(75)); var one = new byte[1]; try
        {
            await s.ReadExactlyAsync(one, c.Token); byte head = one[0]; int n = 0, f = 1; do { await s.ReadExactlyAsync(one, c.Token); n += (one[0] & 127) * f; f *= 128; if (n > 2_000_000 || f > 1 << 28) throw new IOException("It sent something strange"); } while ((one[0] & 128) != 0); var b = new byte[n]; await s.ReadExactlyAsync(b, c.Token); return (head, b);
        }
        catch (OperationCanceledException) when (!off.IsCancellationRequested) { throw new TimeoutException(); } catch (EndOfStreamException) { throw new IOException("The printer ended the connection"); }
    }
}
