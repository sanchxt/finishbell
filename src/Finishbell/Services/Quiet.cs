namespace Finishbell.Services;

/// <summary>
/// Judges whether a program has finished, from one reading a second of what it uses. Nothing here looks at the program itself, so recorded
/// runs can be played through it. It would rather be late than wrong: how long it has to be quiet depends on what has been seen so far.
/// </summary>
sealed class Quiet
{
    /// <param name="Cpu">Processor cores in use.</param> <param name="Gpu">Percent of the graphics card.</param> <param name="Io">Bytes a second, files and network.</param>
    /// <param name="Front">Somebody has it in front.</param> <param name="Bar">Its own progress, where it shows one.</param> <param name="News">It has just opened a window.</param>
    /// <param name="Full">The whole PC is busy, so a program may get next to nothing of it and still be working.</param>
    public readonly record struct Look(double Cpu, double Gpu, double Io, bool Front = false, double? Bar = null, bool News = false, bool Full = false);
    public enum Say { Waiting, Working, Checking, Done }

    sealed class Channel(double floor, double low, double high, double sure)
    {
        readonly Queue<double> _last = new(); readonly List<double> _busy = []; int _n; public double Level, Now;
        public void Take(double v) { _last.Enqueue(v); if (_last.Count > 3) _last.Dequeue(); Now = _last.Average(); }
        /// <summary>How much it uses while it works: most of the time at least, so that a short peak says nothing.</summary>
        public void Learn() { if (Now < floor || _n > 60 && Now < Level * 0.35) return; // once it is known, a hum afterwards must not be taken for work
             _busy.Add(Now); if (_busy.Count > 600) _busy.RemoveAt(0); if (_n++ % 5 == 0 || _busy.Count < 20) { var s = _busy.Order().ToList(); Level = s[(int)(s.Count * 0.6)]; } }
        /// <summary>Next to nothing. Never more than a little in absolute terms either: the last step of big work often runs on a single core.</summary>
        public bool Silent(bool beside) => Now < (beside ? high : Math.Clamp(Level * low, floor, high));
        /// <summary>Two seconds in a row, or one that is far above it: a single twitch is not work.</summary>
        public bool Strong { get { double t = Math.Max(floor * 1.5, Math.Min(Level * 0.6, sure)), a = _last.Last(), b = _last.Count > 1 ? _last.ElementAt(_last.Count - 2) : 0; return a >= t && b >= t || a >= t * 3; } }
        public bool Much => Level >= sure * 0.5;
        public bool Calm(double most) => Now < Math.Max(floor, Math.Min(Level * 0.35, most)); public double Spread => _last.Count < 3 ? 1 : _last.Max() - _last.Min();
    }
    readonly Channel _cpu = new(0.08, 0.2, 0.3, 0.7), _gpu = new(4, 0.2, 12, 30), _io = new(400_000, 0.1, 2_000_000, 20_000_000);

    /// <summary>The longest pause in the middle of work, here and in earlier runs of the same program.</summary>
    public double Lull, Known; public double Worked, Still; public bool Careful; public double Needs { get; private set; } public bool Sure { get; private set; }
    /// <summary>How long ago it really stopped, once it is done.</summary>
    public double Since => Still; public bool Begun => _begun;
    double _short, _free, _pause, _blip, _hum, _sinceSwitch = 1e9, _clock, _quietAt; bool? _front; bool _begun; double? _bar; double _barGone = -1e9, _news = -1e9;

    public Say Step(in Look l, double dt)
    {
        // The PC slept, or this thread did not get a turn for a while: what was not seen does not count as quiet.
        if (dt > 6) { Still = _hum = 0; return _begun ? Say.Working : Say.Waiting; }
        _clock += dt; _cpu.Take(l.Cpu); _gpu.Take(l.Gpu); _io.Take(l.Io); if (_front is { } f && f != l.Front) _sinceSwitch = 0; else _sinceSwitch += dt; _front = l.Front; if (l.News) _news = _clock;
        if (_bar is { } was && (l.Bar is null or >= 0.995 || l.Bar < was - 0.3) && was >= 0.93) _barGone = _clock; if (l.Bar != null || _barGone == _clock) _bar = l.Bar;
        // When the card or the disk carries the work, the little the processor does beside it says nothing.
        bool beside = _gpu.Much || _io.Level > 3_000_000 && _cpu.Level < 0.5, silent = _cpu.Silent(beside) && _gpu.Silent(false) && _io.Silent(false), strong = _cpu.Strong || _gpu.Strong || _io.Strong;
        if (silent && l.Full && l.Cpu > 0.01) { if (Still > 0) _quietAt += dt; } // starved rather than done: this second says nothing
        else if (silent) { if (Still == 0) _quietAt = _clock; Still += dt; _blip = 0; if (!_begun) Worked = Math.Max(0, Worked - dt * 0.5); }
        else
        {
            _cpu.Learn(); _gpu.Learn(); _io.Learn(); Worked += _begun ? dt : l.Cpu >= 1.5 || l.Gpu >= 30 || l.Io >= 10_000_000 ? dt * 4 : l.Cpu >= (l.Full ? 0.15 : 0.5) || l.Gpu >= 15 || l.Io >= 2_000_000 ? dt * 2.5 : dt; _blip += dt; if (l.Full) _short += dt; else _free += dt;
            // A program at rest twitches now and then: it saves, it tidies up. That neither starts the clock again nor adds to it.
            if (strong || _blip >= 4) { if (_begun && Still > 2 && l.Bar is null) _pause = Math.Max(_pause, Still); Still = 0; }
            // It was a pause in the middle of work only if work is what came after it. Saving for two seconds is not.
            if (_blip >= 7 && _pause > 0) { Lull = Math.Max(Lull, _pause); _pause = 0; }
        }
        // Some never come to rest and keep humming. Far below what the work took, and steady, for long: that is the end as well.
        bool hums = !silent && Worked > 20 && _cpu.Calm(0.7) && _gpu.Calm(12) && _io.Calm(2_000_000) && _cpu.Spread < 0.4; _hum = hums || silent ? _hum + (l.Full ? 0 : dt) : strong && !_cpu.Calm(0.7) ? 0 : _hum;
        if (!_begun) { if (Worked < 30) return Say.Waiting; _begun = true; Still = _hum = 0; }

        // Light work says little when it ends. It is only light if it could have had more: on a busy PC everything looks light.
        bool weak = _short < _free && _cpu.Level < 0.5 && _gpu.Level < 15 && _io.Level < 3_000_000, ended = _barGone >= _quietAt - 20, news = _news >= _quietAt - 8;
        double q = weak ? 75 : 30; if (_sinceSwitch - Still < 20) q = 150; // many programs slow down as soon as somebody looks at another window
        q = Math.Max(q, Math.Max(Lull * 2.5, Math.Min(Known, 240) * 2) + 5);
        if (ended) q = Math.Max(6, Lull * 1.2); else if (news && !weak) q = Math.Max(12, Lull * 1.5 + 3); else if (l.Bar is { } b and < 0.93) q = 1200; // its own bar stands still in the middle: paused, not done
        if (Careful) q = Math.Max(q, 180); Needs = q = Math.Min(q, 1200); Sure = ended || news && !weak;
        if (Still >= q || _hum >= Math.Max(q * 4, 180) && l.Bar is null or >= 0.93) return Say.Done;
        return Still > 3 ? Say.Checking : Say.Working;
    }
}
