using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Finishbell.Services;

[GeneratedComInterface, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
partial interface IMMDeviceEnumerator { [PreserveSig] int EnumAudioEndpoints(int flow, int mask, out nint devs); [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice dev); }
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

    public float Nudge(float d)
    {
        try
        {
            Open(); if (_vol == null) return 0;
            _vol.GetMasterVolumeLevelScalar(out float v); if (d == 0) return v;
            v = Math.Clamp(MathF.Round((v + d) * 100) / 100, 0, 1); _vol.SetMasterVolumeLevelScalar(v, Guid.Empty); _vol.GetMute(out int mute); if (mute != 0 && d > 0) _vol.SetMute(0, Guid.Empty);
            return v;
        }
        catch { _vol = null; return 0; }
    }
}
