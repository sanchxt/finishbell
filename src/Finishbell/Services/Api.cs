using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Finishbell.Services;

sealed record ApiRequest(string Method, string Path, JsonObject Body, CancellationToken Gone);

/// <summary>
/// A tiny HTTP endpoint on 127.0.0.1. Every call needs the token from api.json, which only this Windows
/// account can read. Anything carrying browser headers is refused, so a web page cannot reach it.
/// </summary>
sealed class Api(Func<ApiRequest, Task<(int Code, JsonNode? Body)>> handle)
{
    public const int DefaultPort = 47811; const int MaxBody = 4 << 20;
    TcpListener _l = null!; public int Port { get; private set; } public string Token { get; private set; } = "";
    public static string InfoFile => Path.Combine(Settings.Home, "api.json");

    public void Start()
    {
        Directory.CreateDirectory(Settings.Home);
        try { Token = (string?)JsonNode.Parse(File.ReadAllText(InfoFile))?["token"] ?? ""; } catch { }
        if (Token.Length < 40) Token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        try { _l = new TcpListener(IPAddress.Loopback, DefaultPort); _l.ExclusiveAddressUse = true; _l.Start(); }
        catch (SocketException) { _l = new TcpListener(IPAddress.Loopback, 0); _l.Start(); }
        Port = ((IPEndPoint)_l.LocalEndpoint).Port;
        File.WriteAllText(InfoFile, new JsonObject { ["port"] = Port, ["token"] = Token, ["pid"] = Environment.ProcessId }.ToJsonString());
        _ = Accept();
    }

    async Task Accept()
    {
        while (true)
        {
            try { var c = await _l.AcceptTcpClientAsync(); _ = Task.Run(() => Serve(c)); }
            catch (ObjectDisposedException) { return; }
            catch (Exception e) { Log.Write("api: " + e.Message); await Task.Delay(200); }
        }
    }

    async Task Serve(TcpClient c)
    {
        using (c)
        try
        {
            c.NoDelay = true; var s = c.GetStream(); var buf = new byte[8192]; int n = 0, head = -1;
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            while (head < 0)
            {
                if (n == buf.Length) { if (n > 65536) return; Array.Resize(ref buf, n * 2); }
                int k = await s.ReadAsync(buf.AsMemory(n), limit.Token); if (k == 0) return;
                n += k; head = buf.AsSpan(0, n).IndexOf("\r\n\r\n"u8);
            }
            var lines = Encoding.ASCII.GetString(buf, 0, head).Split("\r\n"); var first = lines[0].Split(' '); if (first.Length < 2) return;
            var h = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var l in lines.Skip(1)) { int i = l.IndexOf(':'); if (i > 0) h[l[..i].Trim()] = l[(i + 1)..].Trim(); }

            string host = h.GetValueOrDefault("Host", "").Split(':')[0];
            string given = h.GetValueOrDefault("Authorization", ""); if (given.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) given = given[7..];
            if (h.ContainsKey("Origin") || h.ContainsKey("Sec-Fetch-Site") || host is not ("127.0.0.1" or "localhost")) { await Reply(s, 403, Err("not allowed from a browser")); return; }
            if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(given), Encoding.ASCII.GetBytes(Token))) { await Reply(s, 401, Err("missing or wrong token")); return; }

            if (h.ContainsKey("Transfer-Encoding")) { await Reply(s, 411, Err("send Content-Length")); return; }
            _ = int.TryParse(h.GetValueOrDefault("Content-Length", "0"), out int len);
            if (len is < 0 or > MaxBody) { await Reply(s, 413, Err("too large")); return; }
            var body = new byte[len]; int have = Math.Min(len, n - head - 4); Array.Copy(buf, head + 4, body, 0, have);
            while (have < len) { int k = await s.ReadAsync(body.AsMemory(have), limit.Token); if (k == 0) return; have += k; }
            JsonObject json;
            try { json = len == 0 ? [] : JsonNode.Parse(body, documentOptions: new JsonDocumentOptions { MaxDepth = 64 }) as JsonObject ?? []; }
            catch (JsonException) { await Reply(s, 400, Err("body is not JSON")); return; }

            // A held approval must end when the agent goes away or gets its answer elsewhere, so watch for the hang-up.
            using var gone = new CancellationTokenSource();
            var watch = Task.Run(async () => { try { var one = new byte[1]; while (await s.ReadAsync(one) > 0) { } } catch { } try { gone.Cancel(); } catch { } });
            var (code, res) = await handle(new(first[0], first[1].Split('?')[0], json, gone.Token));
            if (!gone.IsCancellationRequested) await Reply(s, code, res);
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or SocketException) { }
        catch (Exception e) { Log.Write("api serve: " + e); }
    }

    static JsonObject Err(string m) => new() { ["error"] = m };

    static async Task Reply(NetworkStream s, int code, JsonNode? body)
    {
        var b = body == null ? [] : Encoding.UTF8.GetBytes(body.ToJsonString());
        var head = Encoding.ASCII.GetBytes($"HTTP/1.1 {code} {(code < 300 ? "OK" : "Error")}\r\nContent-Type: application/json\r\nContent-Length: {b.Length}\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n");
        await s.WriteAsync(head); await s.WriteAsync(b); await s.FlushAsync();
    }
}
