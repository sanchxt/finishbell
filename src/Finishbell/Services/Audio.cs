using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Finishbell.Services;

[GeneratedComInterface, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
partial interface IMMDeviceEnumerator { [PreserveSig] int EnumAudioEndpoints(int flow, int mask, out nint devs); [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice dev); [PreserveSig] int GetDevice(nint id, out nint dev); [PreserveSig] int RegisterEndpointNotificationCallback(nint c); [PreserveSig] int UnregisterEndpointNotificationCallback(nint c); }
[GeneratedComInterface, Guid("7991EEC9-7E89-4D85-8390-6C703CEC60C0")]
partial interface IMMNotificationClient { [PreserveSig] int OnDeviceStateChanged(nint id, int state); [PreserveSig] int OnDeviceAdded(nint id); [PreserveSig] int OnDeviceRemoved(nint id); [PreserveSig] int OnDefaultDeviceChanged(int flow, int role, nint id); [PreserveSig] int OnPropertyValueChanged(nint id, nint key); }
[GeneratedComInterface, Guid("657804FA-D6AD-4496-8A60-352752AF4F89")]
partial interface IAudioEndpointVolumeCallback { [PreserveSig] int OnNotify(nint data); }
[GeneratedComInterface, Guid("D666063F-1587-4E43-81F1-B948E807363F")]
partial interface IMMDevice { [PreserveSig] int Activate(in Guid iid, int ctx, nint p, out nint obj); }
[GeneratedComInterface, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064")]
partial interface IAudioMeterInformation { [PreserveSig] int GetPeakValue(out float peak); }
[GeneratedComInterface, Guid("5CDF2C82-841E-4546-9722-0CF74078229A")]
partial interface IAudioEndpointVolume
{
    void RegisterControlChangeNotify(nint n); void UnregisterControlChangeNotify(nint n); void GetChannelCount(out uint c);
    void SetMasterVolumeLevel(float db, in Guid ctx); void SetMasterVolumeLevelScalar(float v, in Guid ctx); void GetMasterVolumeLevel(out float db); void GetMasterVolumeLevelScalar(out float v);
    void SetChannelVolumeLevel(uint c, float db, in Guid ctx); void SetChannelVolumeLevelScalar(uint c, float v, in Guid ctx); void GetChannelVolumeLevel(uint c, out float db); void GetChannelVolumeLevelScalar(uint c, out float v);
    void SetMute(int m, in Guid ctx); void GetMute(out int m);
}

/// <summary>System volume, and a loudness reading that makes the sound bars follow the actual music.</summary>
sealed partial class Audio
{
    [LibraryImport("ole32.dll")] private static partial int CoCreateInstance(in Guid cls, nint outer, int ctx, in Guid iid, out nint obj);
    static readonly StrategyBasedComWrappers Wrap = new();
    IAudioMeterInformation? _meter; IAudioEndpointVolume? _vol; DateTime _got;
    public readonly float[] Levels = new float[5];
    float _peakMax = 0.3f, _prev, _hit; double _t; long _last;

    static T Get<T>(nint p) { var o = (T)Wrap.GetOrCreateObjectForComInstance(p, CreateObjectFlags.None); Marshal.Release(p); return o; }

    void Open()
    {
        // The default device can change at any time (headphones), so refresh the handles now and then.
        if (_meter != null && DateTime.UtcNow - _got < TimeSpan.FromSeconds(5)) return;
        _got = DateTime.UtcNow; _meter = null; _vol = null;
        if (CoCreateInstance(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"), 0, 1, typeof(IMMDeviceEnumerator).GUID, out nint p) < 0) return;
        if (Get<IMMDeviceEnumerator>(p).GetDefaultAudioEndpoint(0, 1, out var dev) < 0) return;
        if (dev.Activate(typeof(IAudioMeterInformation).GUID, 1, 0, out p) >= 0) _meter = Get<IAudioMeterInformation>(p);
        if (dev.Activate(typeof(IAudioEndpointVolume).GUID, 1, 0, out p) >= 0) _vol = Get<IAudioEndpointVolume>(p);
    }

    public void Sample(bool playing)
    {
        long now = Environment.TickCount64; float dt = Math.Clamp((now - _last) / 1000f, 0.005f, 0.1f); if (now - _last < 12) return; _last = now;
        float peak = 0;
        if (playing) try { Open(); _meter?.GetPeakValue(out peak); } catch { _meter = null; }
        _peakMax = MathF.Max(MathF.Max(peak, 0.02f), _peakMax * (1 - 0.12f * dt));
        float v = peak / _peakMax; _hit = MathF.Max(_hit * (1 - 7 * dt), MathF.Max(0, v - _prev) * 2.2f); _prev = v; _t += dt;
        for (int i = 0; i < 5; i++)
        {
            float wob = 0.5f + 0.5f * MathF.Sin((float)_t * (5.1f + i * 1.9f) + i * 2.1f), mid = 1 - MathF.Abs(i - 2) * 0.13f;
            float target = peak < 0.0005f ? 0.12f : Math.Clamp((0.10f + 0.85f * v * (0.25f + 0.75f * wob) + 0.4f * _hit * (0.5f + 0.5f * MathF.Sin(i * 2.4f + (float)_t * 1.3f))) * mid, 0.14f, 1);
            Levels[i] += (target - Levels[i]) * (target > Levels[i] ? MathF.Min(1, 26 * dt) : MathF.Min(1, 11 * dt));
        }
    }

    public bool Off { get { try { Open(); if (_vol == null) return false; _vol.GetMute(out int m); return m != 0; } catch { _vol = null; return false; } } }
    public float Nudge(float d)
    {
        try
        {
            Open(); if (_vol == null) return 0;
            _vol.GetMasterVolumeLevelScalar(out float v); if (d == 0) return v;
            v = Math.Clamp(MathF.Round((v + d) * 100) / 100, 0, 1); _vol.SetMasterVolumeLevelScalar(v, Us); _vol.GetMute(out int mute); if (mute != 0 && d > 0) _vol.SetMute(0, Us);
            return v;
        }
        catch { _vol = null; return 0; }
    }

    public float To(float to)
    {
        try { Open(); if (_vol == null) return 0; to = Math.Clamp(MathF.Round(to * 100) / 100, 0, 1); _vol.SetMasterVolumeLevelScalar(to, Us); _vol.GetMute(out int mute); if (mute != 0 && to > 0) _vol.SetMute(0, Us); return to; }
        catch { _vol = null; return 0; }
    }

    /// <summary>The other way round of what it is now. Returns the volume, and whether it is silent.</summary>
    public (float Volume, bool Off) Mute()
    {
        try { Open(); if (_vol == null) return (0, true); _vol.GetMute(out int m); _vol.SetMute(m == 0 ? 1 : 0, Us); _vol.GetMasterVolumeLevelScalar(out float v); return (v, m == 0); } catch { _vol = null; return (0, true); }
    }

    // ---- hearing about changes that were made elsewhere ----

    static readonly Guid Us = new("6E0E2F0B-3C52-4B1E-9B57-0F4D5B6A7C11"); // goes along with our own changes, so they are not announced back to us

    /// <summary>Windows calls this for every change of volume or mute, also for its own keys. Nothing is asked for in between.</summary>
    [GeneratedComClass] internal sealed partial class VolumeEar(Action<float, bool> heard) : IAudioEndpointVolumeCallback
    {
        public int OnNotify(nint data) { if (data != 0 && Marshal.PtrToStructure<Guid>(data) != Us) heard(BitConverter.Int32BitsToSingle(Marshal.ReadInt32(data, 20)), Marshal.ReadInt32(data, 16) != 0); return 0; }
    }
    [GeneratedComClass] internal sealed partial class DeviceEar(Action changed) : IMMNotificationClient
    {
        public int OnDeviceStateChanged(nint id, int state) => 0; public int OnDeviceAdded(nint id) => 0; public int OnDeviceRemoved(nint id) => 0; public int OnPropertyValueChanged(nint id, nint key) => 0;
        public int OnDefaultDeviceChanged(int flow, int role, nint id) { changed(); return 0; }
    }

    sealed class Hook { public IAudioEndpointVolume? On; public nint Ear; public float Last = -1; public bool Off; }
    IMMDeviceEnumerator? _devices; nint _deviceEar; Hook _out = new(), _mic = new(); int _round; readonly Lock _hooks = new();
    /// <summary>Tells about volume and microphone changes until the app ends. The calls come on Windows' own threads.</summary>
    public void Listen(Action<float, bool> volume, Action<bool> mic) => Task.Run(() =>
    {
        try
        {
            if (CoCreateInstance(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"), 0, 1, typeof(IMMDeviceEnumerator).GUID, out nint p) < 0) return; _devices = Get<IMMDeviceEnumerator>(p);
            void Hooks()
            {
                lock (_hooks)
                {
                    _out = Attach(_out, 0, 1, (h, v, off) => { bool news = MathF.Abs(h.Last - v) > 0.001f || h.Off != off; h.Last = v; h.Off = off; if (news) volume(v, off); });
                    _mic = Attach(_mic, 1, 2, (h, _, off) => { bool news = h.Off != off; h.Off = off; if (news) mic(off); }); // the one for calls
                }
            }
            // Windows says it once for every role, and not from inside that call may anything be changed.
            _deviceEar = Ptr<IMMNotificationClient>(new DeviceEar(() => { int r = Interlocked.Increment(ref _round); _ = Task.Delay(300).ContinueWith(_ => { if (r == _round) try { Hooks(); } catch (Exception e) { Log.Write("audio: " + e.Message); } }); }));
            _devices.RegisterEndpointNotificationCallback(_deviceEar); Hooks();
        }
        catch (Exception e) { Log.Write("audio: " + e.Message); }
    });
    Hook Attach(Hook old, int flow, int role, Action<Hook, float, bool> heard)
    {
        if (old is { On: { } was, Ear: not 0 }) { try { was.UnregisterControlChangeNotify(old.Ear); } catch (COMException) { } Marshal.Release(old.Ear); } var h = new Hook();
        if (_devices!.GetDefaultAudioEndpoint(flow, role, out var dev) < 0 || dev.Activate(typeof(IAudioEndpointVolume).GUID, 1, 0, out nint p) < 0) return h; // no microphone, for example
        h.On = Get<IAudioEndpointVolume>(p); h.On.GetMasterVolumeLevelScalar(out h.Last); h.On.GetMute(out int m); h.Off = m != 0; h.Ear = Ptr<IAudioEndpointVolumeCallback>(new VolumeEar((v, off) => heard(h, v, off))); h.On.RegisterControlChangeNotify(h.Ear); return h;
    }
    static nint Ptr<T>(object o) { nint u = Wrap.GetOrCreateComInterfaceForObject(o, CreateComInterfaceFlags.None); try { Marshal.ThrowExceptionForHR(Marshal.QueryInterface(u, typeof(T).GUID, out nint p)); return p; } finally { Marshal.Release(u); } }
    /// <summary>For tests: what would happen if Windows said this about the microphone.</summary>
    public bool PretendMic(bool off)
    {
        nint d = Marshal.AllocHGlobal(32); try { Marshal.StructureToPtr(Guid.Empty, d, false); Marshal.WriteInt32(d, 16, off ? 1 : 0); Marshal.WriteInt32(d, 20, BitConverter.SingleToInt32Bits(1)); Marshal.WriteInt32(d, 24, 1); if (_mic.Ear == 0) return false; unsafe { return ((delegate* unmanaged<nint, nint, int>)(*(void***)_mic.Ear)[3])(_mic.Ear, d) == 0; } } finally { Marshal.FreeHGlobal(d); }
    }
}
