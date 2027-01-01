using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Finishbell.Services;

/// <summary>
/// The weather for one place, from Open-Meteo. Off until switched on. What is sent is the town typed in Settings, once, to find it on the map,
/// and then its position rounded to about a kilometre, every half hour.
/// </summary>
sealed class Weather(Hub hub, Settings set)
{
    public sealed record Now(double Temp, int Code, bool Day, double High, double Low, DateTime At);
    static readonly string Test = Environment.GetEnvironmentVariable("FINISHBELL_WEATHER") ?? "";
    static string Forecast => Test.Length > 0 ? Test : "https://api.open-meteo.com"; static string Places => Test.Length > 0 ? Test : "https://geocoding-api.open-meteo.com";
    readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(12), MaxResponseContentBufferSize = 1 << 20 };
    Now? _now; DateTime _next; bool _busy; string _for = "";

    bool On => set.Weather && set.WeatherName.Length > 0;
    /// <summary>What to show, or nothing once it is too old to be true.</summary>
    public Now? Current => On && _now is { } n && DateTime.UtcNow - n.At < TimeSpan.FromHours(3) ? n : null;

    public void Follow() { string f = On ? Where : ""; if (f == _for) return; _for = f; _now = null; _next = default; }
    string Where => string.Create(CultureInfo.InvariantCulture, $"latitude={set.WeatherLat:0.##}&longitude={set.WeatherLon:0.##}");

    /// <summary>Once a second. Nobody at the PC: nothing to ask for.</summary>
    public void Tick(bool gone)
    {
        if (!On || _busy || gone || DateTime.UtcNow < _next) return; _busy = true; string f = _for = Where;
        _ = Task.Run(async () =>
        {
            Now? n = null;
            try
            {
                var o = JsonNode.Parse(await _http.GetStringAsync($"{Forecast}/v1/forecast?{f}&current=temperature_2m,weather_code,is_day&daily=temperature_2m_max,temperature_2m_min&timezone=auto&forecast_days=1"));
                if (o?["current"] is JsonObject c && Hub.Num(c, "temperature_2m") is { } t && Hub.Num(c, "weather_code") is { } w)
                    n = new(t, (int)w, Hub.Num(c, "is_day") != 0, First(o, "temperature_2m_max") ?? t, First(o, "temperature_2m_min") ?? t, DateTime.UtcNow);
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException) { Log.Write("weather: " + e.Message); }
            hub.Post(() => { _busy = false; if (f != _for) { _next = default; return; } _next = DateTime.UtcNow.AddMinutes(n == null ? 5 : 30); if (n != null) { _now = n; hub.Touch(); } });
        });
    }
    static double? First(JsonNode o, string k) => o["daily"]?[k] is JsonArray { Count: > 0 } a && a[0] is JsonValue v && v.TryGetValue(out double d) ? d : null;

    /// <summary>Places with that name, for choosing the right one. Null when the service could not be reached.</summary>
    public async Task<JsonArray?> Find(string name)
    {
        try
        {
            string lang = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
            var o = JsonNode.Parse(await _http.GetStringAsync($"{Places}/v1/search?name={Uri.EscapeDataString(name)}&count=5&language={lang}&format=json"));
            return new JsonArray([.. (o?["results"] as JsonArray ?? []).OfType<JsonObject>().Where(r => Hub.Num(r, "latitude") != null && Hub.Num(r, "longitude") != null).Select(r => (JsonNode)new JsonObject
            {
                ["name"] = Hub.Clip(Hub.Str(r, "name"), 60), ["where"] = Hub.Clip(string.Join(", ", new[] { Hub.Str(r, "admin1"), Hub.Str(r, "country") }.Where(x => !string.IsNullOrEmpty(x) && x != Hub.Str(r, "name"))), 80),
                ["lat"] = Math.Round(Hub.Num(r, "latitude")!.Value, 2), ["lon"] = Math.Round(Hub.Num(r, "longitude")!.Value, 2),
            })]);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException) { Log.Write("weather: " + e.Message); return null; }
    }

    bool Fahrenheit => set.WeatherUnit == "f" || set.WeatherUnit != "c" && !RegionInfo.CurrentRegion.IsMetric;
    public string Degrees(double c) => $"{Math.Round(Fahrenheit ? c * 9 / 5 + 32 : c, MidpointRounding.AwayFromZero) + 0:0}°"; // + 0: never "-0"

    /// <summary>The weather codes of the World Meteorological Organization, in a word or two.</summary>
    public static string Words(int code, bool day) => code switch
    {
        0 => day ? "Sunny" : "Clear", 1 => day ? "Mostly sunny" : "Mostly clear", 2 => "Partly cloudy", 3 => "Cloudy", 45 or 48 => "Fog", 51 or 53 or 55 => "Drizzle", 56 or 57 or 66 or 67 => "Freezing rain",
        61 => "Light rain", 63 => "Rain", 65 => "Heavy rain", 71 => "Light snow", 73 or 77 => "Snow", 75 => "Heavy snow", 80 or 81 => "Showers", 82 => "Heavy showers", 85 or 86 => "Snow showers", 95 or 96 or 99 => "Thunderstorm", _ => "",
    };
    /// <summary>Which of the island's own drawings fits: sun, moon, part, cloud, fog, rain, snow or storm.</summary>
    public static string Mark(int code, bool day) => code switch { 0 or 1 => day ? "sun" : "moon", 2 => day ? "part" : "cloud", 45 or 48 => "fog", >= 51 and <= 67 or >= 80 and <= 82 => "rain", >= 71 and <= 77 or 85 or 86 => "snow", >= 95 => "storm", _ => "cloud" };
}
