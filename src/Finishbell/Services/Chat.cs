using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Finishbell.Services;

/// <summary>
/// The same short notices as on the phone, in a Discord or Slack channel or from your own Telegram bot. Off until switched on. The addresses are
/// as good as a password, so they are kept encrypted for this Windows account and never shown again.
/// </summary>
sealed class Chat(Settings set)
{
    static readonly HttpClient Http = new(new SocketsHttpHandler { AllowAutoRedirect = false, PooledConnectionLifetime = TimeSpan.FromMinutes(5) }) { Timeout = TimeSpan.FromSeconds(12) };
    static string FileName => Path.Combine(Settings.Data, "chat.dat"); JsonObject _to = []; bool _read; readonly Queue<DateTime> _sent = new(); readonly Lock _lock = new();
    public static readonly string[] Kinds = ["discord", "slack", "telegram"]; static string Name(string k) => k switch { "discord" => "Discord", "slack" => "Slack", _ => "Telegram" };

    JsonObject To() { lock (_lock) { if (!_read) { try { if (File.Exists(FileName)) _to = JsonNode.Parse(Sealed.Open(File.ReadAllBytes(FileName))) as JsonObject ?? []; } catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException or InvalidDataException) { Log.Write("chat: " + e.Message); if (e is not InvalidDataException && e is IOException or UnauthorizedAccessException) return []; } _read = true; } return _to; } }
    void Save() { lock (_lock) { if (!_read) return; if (_to.Count == 0) File.Delete(FileName); else { File.WriteAllBytes(FileName + ".tmp", Sealed.Close(Encoding.UTF8.GetBytes(_to.ToJsonString()))); File.Move(FileName + ".tmp", FileName, true); } } }

    /// <summary>What is connected, without anything that would let somebody use it.</summary>
    public JsonObject List() { var o = new JsonObject(); lock (_lock) foreach (var k in Kinds) if (To()[k] is JsonObject c) o[k] = new JsonObject { ["name"] = Hub.Str(c, "name") ?? "" }; return o; }

    static readonly Regex Discord = new(@"^https://(?:(?:canary|ptb)\.)?discord(?:app)?\.com/api/(?:v\d+/)?webhooks/\d{5,25}/[\w-]{20,120}$"), Slack = new(@"^https://hooks\.slack(?:-gov)?\.com/services/[A-Za-z0-9]+/[A-Za-z0-9]+/[A-Za-z0-9]+$"), Bot = new(@"^\d{5,16}:[\w-]{30,60}$");

    /// <returns>What is wrong with it, or null when it is connected.</returns>
    public async Task<string?> Set(string kind, string key)
    {
        key = key.Trim(); JsonObject c;
        switch (kind)
        {
            case "discord": if (!Discord.IsMatch(key)) return "That is not a Discord webhook address. It begins with https://discord.com/api/webhooks/"; c = new() { ["url"] = key, ["name"] = "A channel" }; break;
            case "slack": if (!Slack.IsMatch(key)) return "That is not a Slack webhook address. It begins with https://hooks.slack.com/services/"; c = new() { ["url"] = key, ["name"] = "A channel" }; break;
            case "telegram":
                if (!Bot.IsMatch(key)) return "That is not a bot token. BotFather gives you one that looks like 123456:ABC-DEF"; var (r, why) = await Ask($"https://api.telegram.org/bot{key}/getUpdates"); if (r == null) return why;
                var chat = (r["result"] as JsonArray ?? []).OfType<JsonObject>().Select(u => (u["message"] ?? u["channel_post"] ?? u["my_chat_member"])?["chat"] as JsonObject).LastOrDefault(x => x?["id"] != null); if (chat == null) return "Write anything to your bot in Telegram first, then connect again";
                c = new() { ["token"] = key, ["chat"] = chat["id"]!.ToJsonString(), ["name"] = Hub.Str(chat, "title") ?? Hub.Str(chat, "first_name") ?? Hub.Str(chat, "username") ?? "Your chat" }; break;
            default: return "Choose Discord, Slack or Telegram";
        }
        if (await Send(kind, c, "Finishbell is connected. Notices arrive here.") is { } bad) return bad; lock (_lock) { To()[kind] = c; } Save(); Log.Write("chat: connected " + kind); return null;
    }
    public void Remove(string kind) { lock (_lock) To().Remove(kind); Save(); }
    JsonObject? One(string kind) { lock (_lock) return To()[kind] as JsonObject; }
    public async Task<string?> Test(string kind) => One(kind) is { } c ? await Send(kind, c, "This is what a notice looks like.") : Name(kind) + " is not connected";

    public void Tell(string plain, string named, bool away)
    {
        if (!set.Chat || !away && !set.ChatAlways || To().Count == 0) return; var now = DateTime.UtcNow; lock (_lock) { while (_sent.Count > 0 && now - _sent.Peek() > TimeSpan.FromHours(1)) _sent.Dequeue(); if (_sent.Count >= 60) return; _sent.Enqueue(now); }
        string text = set.ChatNames ? named : plain; List<KeyValuePair<string, JsonNode?>> to; lock (_lock) to = [.. To()]; foreach (var (k, v) in to) if (v is JsonObject c) _ = Send(k, c, text);
    }

    async Task<string?> Send(string kind, JsonObject c, string text)
    {
        text = Hub.Clip(text, 1500)!; string url = Hub.Str(c, "url") ?? $"https://api.telegram.org/bot{Hub.Str(c, "token")}/sendMessage";
        // Nothing in a file name may ping a whole channel or turn into a link.
        JsonObject b = kind switch { "discord" => new() { ["content"] = Plain(text), ["allowed_mentions"] = new JsonObject { ["parse"] = new JsonArray() }, ["flags"] = 4 }, "slack" => new() { ["text"] = text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;"), ["mrkdwn"] = false, ["unfurl_links"] = false }, _ => new() { ["chat_id"] = JsonNode.Parse(Hub.Str(c, "chat") ?? "0"), ["text"] = text, ["link_preview_options"] = new JsonObject { ["is_disabled"] = true } } };
        var (ok, why) = await Ask(url, b, Name(kind)); if (ok == null) Log.Write($"chat: {kind}: {why}"); return ok == null ? why : null;
    }
    static string Plain(string s) => Regex.Replace(s, @"([\\*_`~|>#\[\]])", @"\$1");

    /// <summary>The address never ends up in a log or an answer, because it is the key itself.</summary>
    static async Task<(JsonObject? Answer, string? Why)> Ask(string url, JsonObject? body = null, string name = "Telegram")
    {
        if (Environment.GetEnvironmentVariable("FINISHBELL_TEST") == "1" && Environment.GetEnvironmentVariable("FINISHBELL_CHAT") is { Length: > 0 } fake) url = fake + "/" + url["https://".Length..]; string why = "";
        for (int i = 0; i < 3; i++)
        {
            if (i > 0) await Task.Delay(1500 * i);
            try
            {
                using var r = body == null ? await Http.GetAsync(url) : await Http.PostAsync(url, new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json")); string t = await r.Content.ReadAsStringAsync(); JsonObject? o = null; try { o = JsonNode.Parse(t) as JsonObject; } catch (JsonException) { }
                if (r.IsSuccessStatusCode) return (o ?? [], null);
                if (r.StatusCode == HttpStatusCode.TooManyRequests) { why = $"{name} says too many messages were sent"; double wait = Hub.Num(o, "retry_after") ?? Hub.Num(o?["parameters"], "retry_after") ?? r.Headers.RetryAfter?.Delta?.TotalSeconds ?? 2; if (wait > 30) break; await Task.Delay(TimeSpan.FromSeconds(wait)); continue; }
                why = (int)r.StatusCode is 401 or 403 or 404 or 410 ? $"{name} does not know this address any more. Connect it again" : $"{name} answered {(int)r.StatusCode}"; if ((int)r.StatusCode < 500) break;
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { why = name + " could not be reached"; }
        }
        return (null, why);
    }
}
