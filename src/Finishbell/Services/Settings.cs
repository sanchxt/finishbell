using System.Text.Json;
using System.Text.Json.Serialization;

namespace Finishbell.Services;

sealed class Settings
{
    public string Display { get; set; } = "primary";      // "primary", "cursor", or a device name such as \\.\DISPLAY2
    public bool CountWeek { get; set; } = true;           // hours per kind of work, for the weekly card
    public string Edge { get; set; } = "top";             // "top" or "bottom"; at the bottom it sits above the taskbar
    public double Along { get; set; } = 0.5;              // where on that edge: 0 is the left end, 1 the right
    public int OffsetY { get; set; } = 8;
    public string Idle { get; set; } = "sliver";          // "sliver" or "hidden"
    public bool HoverOpens { get; set; } = true;
    public bool OpenOnRequest { get; set; } = true;
    public int WaitSeconds { get; set; } = 60;            // how long a permission request is held for an answer here
    public bool AskWhenAgentFocused { get; set; }          // false: leave it to the agent when its window is already in front
    public bool HideInFullscreen { get; set; } = true;
    public bool HideFromCapture { get; set; }
    public bool Sounds { get; set; } public string Sound { get; set; } = "bell"; // one of Chime's, or "windows" for the system's own
    public DateTime? Muted { get; set; }                   // no sounds until then, in UTC; MaxValue until unmuted by hand
    public bool Hotkeys { get; set; } = true;
    public bool Media { get; set; } = true;
    public bool ScrollVolume { get; set; } = true;
    public int TrackAfterSeconds { get; set; } = 20;       // a terminal command this long is worth showing; read by the shell helper too
    public List<Machine> Machines { get; set; } = [];     // others whose work shows here; what is secret about them is in machines.dat
    public List<string> RecipesOff { get; set; } = [];     // recipes that are not to be used
    public bool WatchApps { get; set; } = true;            // percentages in window titles, Media Encoder, HandBrake
    public bool WatchCloud { get; set; } = true;           // files on their way into OneDrive, Dropbox or iCloud
    public bool WatchDownloads { get; set; } = true; public bool WatchInstalls { get; set; } = true;
    public bool Away { get; set; } = true; public int AwayMinutes { get; set; } = 5;
    public bool Phone { get; set; }                        // off until asked for, like everything that uses the internet
    public string PhoneServer { get; set; } = "https://ntfy.sh"; public string PhoneTopic { get; set; } = "";
    public bool PhoneNames { get; set; } public bool PhoneAlways { get; set; }
    public bool PhoneProgress { get; set; } public bool PhoneButtons { get; set; } public bool PhonePicture { get; set; } // one silent notice with the progress; Stop and Run again on notices; the finished picture with it
    public bool PhoneAnswer { get; set; }                  // Allow and Deny buttons on the notice; shows the whole command there
    public bool Chat { get; set; } public bool ChatNames { get; set; } public bool ChatAlways { get; set; } // the same notices in Discord, Slack or Telegram; the addresses are in chat.dat
    public bool LearnTimes { get; set; } = true;           // remembers how long repeated work takes, on this PC only
    public bool Github { get; set; }                       // follow builds after a push; uses the internet through your own gh
    public bool Lyrics { get; set; } public bool LyricsPill { get; set; } // timed lyrics from lrclib.net; also in the closed pill
    public bool UpdateCheck { get; set; } public bool UpdateAuto { get; set; } // look once a day; install by itself when nothing is running
    public string UpdateTold { get; set; } = ""; public string UpdateTried { get; set; } = ""; public string LastVersion { get; set; } = "";
    public bool PhoneView { get; set; } public bool PhoneDo { get; set; } public bool PhoneAgents { get; set; } public bool PhoneScreen { get; set; } public bool PhoneKeys { get; set; } // what the phone page may do beyond looking; its code is in machines.dat
    // a page for the phone, on your own network
    public bool Shelf { get; set; }                        // files parked on the island
    public bool KeepAwake { get; set; } = true;            // no sleep while something you wait for is running
    public int AwakeBattery { get; set; }                  // on battery: 0 never, otherwise down to this many percent
    public bool AwakeLid { get; set; }                     // a closed lid too, while plugged in
    public bool WarnTrouble { get; set; } = true;          // a waiting restart, an empty battery, a full drive
    public bool WarnShutdown { get; set; } = true;         // Windows asks before it shuts down running work
    public bool Pickup { get; set; } = true;               // what a restart cut off, and the windows from before
    public bool WatchStuck { get; set; } = true; public int StuckMinutes { get; set; } = 10;
    public bool ExplainRisk { get; set; } = true;          // one line about what cannot be undone, on approvals
    public bool ResumeLimits { get; set; }                 // agents that stop at a usage limit go on by themselves afterwards
    // The card when nothing is running: every part has a switch
    public bool HomeClock { get; set; } = true; public bool HomeDate { get; set; } = true; public bool HomeBattery { get; set; } = true; public bool HomeTimers { get; set; } = true; public bool HomeScenes { get; set; } = true;
    public bool Weather { get; set; } public string WeatherName { get; set; } = ""; public double WeatherLat { get; set; } public double WeatherLon { get; set; } // from open-meteo.com
    public bool WeatherBusy { get; set; } = true; public string WeatherUnit { get; set; } = "auto";      // "c", "f", or what this country uses
    // The card on the desktop: what it shows, whether it lies above other windows, and how far it is from which corner
    public bool Widget { get; set; } public bool WidgetWeather { get; set; } = true; public bool WidgetTime { get; set; } = true; public bool WidgetEvents { get; set; } = true; public bool WidgetOnTop { get; set; }
    public string WidgetDisplay { get; set; } = "primary"; public double WidgetX { get; set; } = 24; public double WidgetY { get; set; } = 24; public bool WidgetRight { get; set; } = true; public bool WidgetBottom { get; set; }
    public bool Calendar { get; set; } public int CalendarHours { get; set; } = 24; public int CalendarCount { get; set; } = 2; // the links themselves are in calendars.dat
    public bool Send { get; set; } public string SendFolder { get; set; } = ""; // files and text between this PC and a phone; "" is Downloads\Finishbell
    public string SendPhotos { get; set; } = ""; public bool SendOpen { get; set; } // another folder for photos and videos; show what arrived in its folder
    public int SendMinutes { get; set; } = 10; public bool SendAsk { get; set; } // how long a link works; ask before every file that comes in
    public bool PopVolume { get; set; } = true; public bool PopBrightness { get; set; } = true; public bool PopMic { get; set; } = true; public bool PopPower { get; set; } = true; public bool PopBluetooth { get; set; } = true;
    public int PopLow { get; set; } = 20;                  // say so when the battery falls to this many percent; 0 never
    public double PopSeconds { get; set; } = 2; public bool HideWindowsVolume { get; set; } // Windows has no switch for its own volume pop-up
    public bool Search { get; set; } = true; public string SearchKeys { get; set; } = "Ctrl+Shift+Space"; // opens the search from anywhere
    public bool SearchFiles { get; set; } = true; public bool SearchInside { get; set; } = true; public bool SearchSums { get; set; } = true; public bool SearchDo { get; set; } = true; public bool SearchLearn { get; set; } = true; // files and folders, words in documents, calculating, settings and actions, what you usually choose
    public string SearchWeb { get; set; } = "google"; public List<string> SearchSkip { get; set; } = []; // "google", "bing", "duckduckgo" or ""; folders that are left out
    public bool Welcomed { get; set; }

    [JsonIgnore] public static string Home { get; } = Environment.GetEnvironmentVariable("FINISHBELL_HOME") is { Length: > 0 } h
        ? h : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Finishbell");
    /// <summary>Where everything else is kept. Usually the same folder, but the user may choose another.</summary>
    [JsonIgnore] public static string Data { get; internal set; } = Home;
    static string File => Path.Combine(Data, "settings.json");

    public static Settings Load()
    {
        try { return JsonSerializer.Deserialize(System.IO.File.ReadAllText(File), Json.Default.Settings) ?? new(); }
        catch { return new(); }
    }

    public void Save()
    {
        Directory.CreateDirectory(Data);
        var tmp = File + ".tmp";
        System.IO.File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json.Default.Settings));
        System.IO.File.Move(tmp, File, true);
    }
}

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(Settings))] [JsonSerializable(typeof(Scene))] [JsonSerializable(typeof(Opened))] [JsonSerializable(typeof(List<Entry>), TypeInfoPropertyName = "ListEntry")]
partial class Json : JsonSerializerContext;

static class Log
{
    static readonly Lock L = new();
    public static void Write(string s)
    {
        try
        {
            lock (L)
            {
                Directory.CreateDirectory(Settings.Data);
                var f = Path.Combine(Settings.Data, "log.txt");
                if (new FileInfo(f) is { Exists: true, Length: > 512 * 1024 }) File.Move(f, f + ".old", true);
                File.AppendAllText(f, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {s}\n");
            }
        }
        catch { }
    }
}
