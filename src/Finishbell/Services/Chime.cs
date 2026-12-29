using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace Finishbell.Services;

enum Moment { Done, Ask, Failed }

/// <summary>The sounds. They are worked out here from a few numbers each, so there are no audio files to carry or to license.</summary>
static class Chime
{
    const int Rate = 44100;
    /// <param name="Root">The first note of "done", in Hz.</param>
    /// <param name="Attack">Seconds until a note is at its loudest.</param>
    /// <param name="Glide">How far below its pitch a note starts, as a share of it.</param>
    /// <param name="Partials">What a note is made of: pitch as a multiple, loudness, seconds until it has faded to about a third.</param>
    /// <param name="Done">Semitones above the root, one per note.</param>
    sealed record Voice(double Root, double Attack, double Glide, double Gap, (double Ratio, double Level, double Fade)[] Partials, int[] Done);

    static readonly Dictionary<string, Voice> Voices = new()
    {
        ["bell"] = new(784, .003, 0, .13, [(.5, .22, .5), (1, 1, .42), (2, .42, .26), (2.76, .16, .14), (5.4, .06, .05)], [0, 5]),
        ["marimba"] = new(523.25, .002, 0, .11, [(1, 1, .17), (3.93, .22, .05), (9.2, .05, .015)], [0, 7]),
        ["glass"] = new(880, .022, 0, .10, [(1, 1, .38), (1.003, .6, .38), (2.001, .12, .2)], [0, 4, 7]),
        ["musicbox"] = new(1046.5, .001, 0, .10, [(1, 1, .3), (3, .2, .09), (6.2, .09, .03)], [0, 4, 12]),
        ["drop"] = new(587.33, .004, .45, .12, [(1, 1, .075), (2, .12, .04)], [0, 7]),
    };
    public static bool Known(string? name) => name == "windows" || name != null && Voices.ContainsKey(name);
    /// <summary>What was played last and how many so far, for tests.</summary>
    public static string Last { get; private set; } = ""; public static int Count { get; private set; }

    static readonly Lock L = new();
    static readonly Dictionary<(string, Moment), byte[]> Made = []; // pinned, and kept: Windows goes on reading one while it plays

    public static void Play(string name, Moment m) => Task.Run(() =>
    {
        lock (L)
        {
            bool ok;
            if (!Voices.TryGetValue(name, out var v)) ok = PlaySoundW(m switch { Moment.Done => "SystemAsterisk", Moment.Failed => "SystemHand", _ => "SystemNotification" }, 0, 0x10000 | Async | NoDefault);
            else
            {
                if (!Made.TryGetValue((name, m), out var wav)) Made[(name, m)] = wav = Make(v, m);
                ok = PlaySoundW(Marshal.UnsafeAddrOfPinnedArrayElement(wav, 0), 0, Memory | Async | NoDefault);
            }
            if (ok) { Last = $"{name} {m}"; Count++; } else Log.Write($"sound: could not play {name} {m}");
        }
    });

    /// <summary>One sound as a complete .wav: up when done, up-down-up when asking, low and down when it failed.</summary>
    static byte[] Make(Voice v, Moment m)
    {
        int[] notes = m switch { Moment.Done => v.Done, Moment.Ask => [5, 2, 5], _ => [-5, -8] }; double gap = m == Moment.Failed ? v.Gap * 1.4 : v.Gap;
        double fade = v.Partials.Max(p => p.Fade); var a = new double[(int)((gap * (notes.Length - 1) + fade * 5 + .2) * Rate)];
        for (int n = 0; n < notes.Length; n++)
        {
            double f = v.Root * Math.Pow(2, notes[n] / 12.0); int from = (int)(n * gap * Rate); double loud = n == notes.Length - 1 ? 1 : .8;
            foreach (var (ratio, level, last) in v.Partials)
            {
                double phase = 0, step = 2 * Math.PI * f * ratio / Rate; int end = Math.Min(a.Length, from + (int)(last * 5 * Rate));
                for (int i = from; i < end; i++)
                {
                    double t = (double)(i - from) / Rate; phase += step * (1 - v.Glide * Math.Exp(-t / .03));
                    a[i] += loud * level * Math.Min(1, t / v.Attack) * Math.Exp(-t / last) * Math.Sin(phase);
                }
            }
        }
        // A little room around it. Backwards, so that an echo is never echoed.
        ReadOnlySpan<(double After, double Level)> room = [(.041, .16), (.073, .11), (.127, .07)];
        for (int i = a.Length - 1; i >= 0; i--) foreach (var (after, level) in room) if (i - (int)(after * Rate) is >= 0 and var j) a[i] += a[j] * level;

        // The same loudness for all of them, by the loudest 50 ms; peaks stay well clear of the limit.
        int window = Rate / 20; double sum = 0, most = 0, peak = 0;
        for (int i = 0; i < a.Length; i++) { sum += a[i] * a[i]; if (i >= window) sum -= a[i - window] * a[i - window]; most = Math.Max(most, sum); peak = Math.Max(peak, Math.Abs(a[i])); }
        double gain = Math.Min(.11 / Math.Sqrt(most / window), .5 / peak); int tail = Rate / 20;

        var b = GC.AllocateArray<byte>(44 + a.Length * 2, pinned: true); var s = b.AsSpan();
        "RIFF"u8.CopyTo(s); BinaryPrimitives.WriteInt32LittleEndian(s[4..], b.Length - 8); "WAVEfmt "u8.CopyTo(s[8..]); BinaryPrimitives.WriteInt32LittleEndian(s[16..], 16);
        BinaryPrimitives.WriteInt16LittleEndian(s[20..], 1); BinaryPrimitives.WriteInt16LittleEndian(s[22..], 1); BinaryPrimitives.WriteInt32LittleEndian(s[24..], Rate); BinaryPrimitives.WriteInt32LittleEndian(s[28..], Rate * 2);
        BinaryPrimitives.WriteInt16LittleEndian(s[32..], 2); BinaryPrimitives.WriteInt16LittleEndian(s[34..], 16); "data"u8.CopyTo(s[36..]); BinaryPrimitives.WriteInt32LittleEndian(s[40..], a.Length * 2);
        for (int i = 0; i < a.Length; i++) BinaryPrimitives.WriteInt16LittleEndian(s[(44 + i * 2)..], (short)(a[i] * gain * Math.Min(1, (a.Length - 1.0 - i) / tail) * short.MaxValue));
        return b;
    }

    const uint Async = 1, NoDefault = 2, Memory = 4;
    [DllImport("winmm.dll", CharSet = CharSet.Unicode)] static extern bool PlaySoundW(string s, nint m, uint f);
    [DllImport("winmm.dll")] static extern bool PlaySoundW(nint s, nint m, uint f);
}
