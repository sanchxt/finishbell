using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using Finishbell.Island;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;

namespace Finishbell.Services;

/// <param name="Kind">power, mic, micoff, headphones or bluetooth.</param>
sealed record Pop(string Kind, string Text, (bool Plugged, int Percent)? Battery = null, bool Long = false);

/// <summary>
/// Small things worth a glance when they change: volume, brightness, the microphone, the charger, and what connects over Bluetooth.
/// Windows calls for every one of them, so nothing is looked at again and again.
/// </summary>
sealed class Pops(Hub hub, Settings set, Audio audio, Awake awake, View view)
{
    static bool Testing => Environment.GetEnvironmentVariable("FINISHBELL_TEST") == "1"; Func<nint> _window = () => 0;

    public void Start(Func<nint> window)
    {
        _window = window; audio.Listen((v, off) => hub.Post(() => { if (set.PopVolume) view.ShowLevel("volume", v, off); }), off => hub.Post(() => { if (set.PopMic) view.Show(off ? new("micoff", "Microphone muted") : new("mic", "Microphone on")); }));
        _was = awake.Battery(); Follow();
    }
    /// <summary>Follows the settings. Cheap to call often.</summary>
    public void Follow()
    {
        nint w = _window(); if (w == 0) return; if (set.PopBluetooth) Listen(); else Deaf();
        if (set.PopBrightness == (_notes.Count > 0)) return; if (!set.PopBrightness) { foreach (var n in _notes) UnregisterPowerSettingNotification(n); _notes.Clear(); _bright = -1; return; }
        foreach (var g in new[] { Brightness, Display }) { var id = g; if (RegisterPowerSettingNotification(w, ref id, 0) is not 0 and var n) _notes.Add(n); }
    }

    // ---- brightness ----

    static readonly Guid Brightness = new("8FFEE2C6-2D01-46BE-ADB9-398ADDC5B4FF"), Display = new("6FE69556-704A-47A0-8F24-C28D936FDA47");
    readonly List<nint> _notes = []; int _bright = -1; DateTime _brightAt, _quiet;

    /// <summary>From the window's own messages: a power setting changed, or the charger came or went.</summary>
    public void Power(nint what, nint data)
    {
        if (what == 0xA) { Charge(); return; } if (what != 0x8013 || data == 0) return; var id = Marshal.PtrToStructure<Guid>(data); int v = Marshal.ReadInt32(data, 20); Setting(id, v);
    }
    void Setting(Guid id, int v)
    {
        var now = DateTime.UtcNow; if (id == Display) { _quiet = now.AddSeconds(1.5); return; } if (id != Brightness || v is < 0 or > 100) return; // the screen dims before it goes dark, which nobody asked about
        // A key moves it in steps. A light sensor moves it a little at a time, and that should stay unnoticed.
        if (_bright < 0) { _bright = v; _brightAt = now; return; } bool step = Math.Abs(v - _bright) >= 4, showing = view.Popped?.StartsWith("brightness") == true; if (step || showing || now - _brightAt > TimeSpan.FromSeconds(0.3)) { _bright = v; _brightAt = now; }
        if (set.PopBrightness && (step || showing) && now > _quiet) view.ShowLevel("brightness", v / 100f, false);
    }

    // ---- charger and battery ----

    (bool Plugged, int Percent)? _was; bool _low;
    public void Tick() => Charge();
    void Charge()
    {
        var b = awake.Battery(); var was = _was; _was = b; if (b is not { } n) { _low = false; return; } if (n.Plugged || n.Percent > set.PopLow + 2) _low = false;
        if (was is { } o && o.Plugged != n.Plugged) { _quiet = DateTime.UtcNow.AddSeconds(2); if (set.PopPower) view.Show(new("power", !n.Plugged ? "On battery" : n.Percent >= 99 ? "Fully charged" : "Charging", n)); }
        if (!n.Plugged && set.PopLow > 0 && n.Percent <= set.PopLow && !_low) { _low = true; if (set.PopPower && was != null && hub.Notices.All(x => x.Key != "trouble")) view.Show(new("power", "Battery low", n, true)); }
    }

    // ---- Bluetooth ----

    // Battery of a Bluetooth device, as Windows itself keeps it. Not every device tells.
    const string Level = "{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2", Box = "System.Devices.Aep.ContainerId", Kind = "System.Devices.Aep.Bluetooth.Cod.Major";
    sealed class Device { public string Name = ""; public bool Sound, On; public bool? Said; public Guid Container; public int Round; }
    readonly List<DeviceWatcher> _ears = []; readonly Dictionary<string, Device> _devices = []; int _ready;
    public IEnumerable<string> Connected => _devices.Values.Where(d => d.On).Select(d => d.Name);

    void Listen()
    {
        if (_ears.Count > 0) return; _ready = 0;
        foreach (var what in new[] { BluetoothDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected), BluetoothLEDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected) })
            try
            {
                var w = DeviceInformation.CreateWatcher(what, [Box, Kind], DeviceInformationKind.AssociationEndpoint); bool all = false;
                w.Added += (_, i) => { string id = i.Id, name = i.Name; i.Properties.TryGetValue(Box, out var box); i.Properties.TryGetValue(Kind, out var kind); bool old = !all; hub.Post(() => Came(id, name, box as Guid? ?? default, kind is byte k ? k : kind is ushort u ? u : kind is uint x ? (int)x : kind is int y ? y : 0, old)); };
                w.Removed += (_, i) => { string id = i.Id; hub.Post(() => Went(id)); }; w.Updated += (_, _) => { }; w.EnumerationCompleted += (_, _) => { all = true; hub.Post(() => _ready++); }; w.Start(); _ears.Add(w);
            }
            catch (Exception e) { Log.Write("bluetooth: " + e.Message); } // a PC without it
    }
    void Deaf() { foreach (var w in _ears) try { w.Stop(); } catch (Exception e) { Log.Write("bluetooth: " + e.Message); } _ears.Clear(); _devices.Clear(); }

    void Came(string id, string name, Guid container, int kind, bool old)
    {
        // One device can appear twice, once for each kind of Bluetooth.
        if (name.Length == 0) return; if (!_devices.TryGetValue(id, out var d)) _devices[id] = d = new(); d.Name = Hub.Clip(name, 40)!; d.Container = container; d.Sound = kind == 4; d.On = true; if (old) { d.Said = true; return; } Settle(d);
    }
    void Went(string id) { if (_devices.TryGetValue(id, out var d) && d.On) { d.On = false; Settle(d); } }

    /// <summary>Says it once the connection has settled: many devices come, go and come back within a second.</summary>
    async void Settle(Device d)
    {
        int round = ++d.Round; await Task.Delay(1200); int? level = d.On ? await Battery(d.Container) : null;
        hub.Post(() =>
        {
            if (round != d.Round || d.Said == d.On) return; bool twin = _devices.Values.Any(x => x != d && x.Name == d.Name && x.On && x.Said == true); d.Said = d.On; if (!set.PopBluetooth || twin) return; Tell(d, level); if (d.On && level == null) Later(d, round);
        });
    }
    void Tell(Device d, int? level) => view.Show(new(d.Sound ? "headphones" : "bluetooth", d.On ? d.Name : $"{d.Name} disconnected", level is { } l ? (false, l) : null));
    /// <summary>Headphones often tell their battery only a few seconds after they connect. Worth adding while the pill is still there, or shortly after.</summary>
    async void Later(Device d, int round) { for (int i = 0; i < 3; i++) { await Task.Delay(1500); if (await Battery(d.Container) is { } l) { hub.Post(() => { if (round == d.Round && d.On) Tell(d, l); }); return; } } }

    internal static async Task<int?> Battery(Guid container)
    {
        if (container == default) return null;
        try { foreach (var i in await DeviceInformation.FindAllAsync($"System.Devices.ContainerId:=\"{{{container}}}\"", [Level], DeviceInformationKind.Device)) if (i.Properties.TryGetValue(Level, out var v) && v is byte b and <= 100) return b; } catch (Exception e) { Log.Write("bluetooth: " + e.Message); } return null;
    }

    // ---- small print ----

    /// <summary>For tests: what Windows would say.</summary>
    public bool Pretend(JsonObject o)
    {
        if (Hub.Num(o, "brightness") is { } b) Setting(Brightness, (int)b); if (o["dim"] != null) Setting(Display, 2); if (Hub.Num(o, "mic") is { } m) return audio.PretendMic(m == 0);
        if (Hub.Str(o, "bluetooth") is { } name) { if (Hub.Num(o, "on") == 1) Came("test:" + name, name, default, (int)(Hub.Num(o, "kind") ?? 0), false); else Went("test:" + name); } return true;
    }
    [DllImport("user32.dll")] static extern nint RegisterPowerSettingNotification(nint h, ref Guid id, int flags); [DllImport("user32.dll")] static extern bool UnregisterPowerSettingNotification(nint n);
}
