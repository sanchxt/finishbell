using Windows.Media.Control;
using Windows.Storage.Streams;
using Sess = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;

namespace Finishbell.Services;

/// <summary>Follows whatever Windows considers media: Spotify, Apple Music, a browser tab, anything.</summary>
sealed class Media(Hub hub, Action follow)
{
    GlobalSystemMediaTransportControlsSessionManager? _mgr; Sess? _cur;
    readonly Dictionary<Sess, DateTime> _playedAt = []; readonly Lock _lock = new();
    string _lastKey = ""; int _artVersion; bool _off;

    public async Task Start()
    {
        try
        {
            _mgr = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            _mgr.SessionsChanged += (_, _) => Pick(); _mgr.CurrentSessionChanged += (_, _) => Pick();
            Pick();
        }
        catch (Exception e) { Log.Write("media: " + e.Message); }
    }

    public void Enable(bool on) { _off = !on; Pick(); }

    readonly HashSet<string> _hooked = [];
    readonly List<Sess> _keep = [];

    void Pick()
    {
        if (_mgr == null) return;
        try
        {
            Sess? best = null;
            if (!_off)
            {
                var all = _mgr.GetSessions(); DateTime top = DateTime.MinValue;
                lock (_lock)
                {
                    foreach (var s in all)
                    {
                        if (!_keep.Contains(s)) { _keep.Add(s); s.PlaybackInfoChanged += (x, _) => { Pick(); }; s.MediaPropertiesChanged += (x, _) => { if (Same(x)) Task.Run(() => Load(x)); }; s.TimelinePropertiesChanged += (x, _) => { if (Same(x)) Timeline(x); }; }
                        bool playing = Playing(s);
                        if (playing && !_playedAt.ContainsKey(s)) _playedAt[s] = DateTime.UtcNow; else if (!playing) _playedAt.Remove(s);
                        if (playing && _playedAt[s] > top) { top = _playedAt[s]; best = s; }
                    }
                    foreach (var gone in _keep.Where(k => !all.Contains(k)).ToList()) { _keep.Remove(gone); _playedAt.Remove(gone); }
                }
                // Nothing playing: stay with the one just paused, so play works from here.
                best ??= _cur != null && all.Contains(_cur) ? _cur : _mgr.GetCurrentSession();
            }
            _cur = best;
            if (best == null) { hub.Post(() => { if (hub.Media != null) { hub.Media = null; hub.Touch(); } }); _lastKey = ""; return; }
            _ = Load(best);
        }
        catch (Exception e) { Log.Write("media pick: " + e.Message); }
    }

    bool Same(Sess s) => _cur != null && _cur.Equals(s);
    static bool Playing(Sess s) { try { return s.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing; } catch { return false; } }

    async Task Load(Sess s)
    {
        try
        {
            var p = await s.TryGetMediaPropertiesAsync(); var info = s.GetPlaybackInfo(); if (p == null || info?.Controls is not { } c) return; // the player is just closing
            string app = s.SourceAppUserModelId ?? "", key = $"{app}|{p.Title}|{p.Artist}|{p.AlbumTitle}";
            bool playing = info.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            byte[]? art = null; bool fresh = key != _lastKey;
            if (p.Thumbnail != null) try { art = await Read(p.Thumbnail); } catch { }
            if (!Same(s)) return;
            _lastKey = key;
            string title = p.Title ?? "", artist = p.Artist ?? "", album = p.AlbumTitle ?? ""; bool apple = AppleMusic.Is(app);
            if (apple && album.Length == 0 && artist.IndexOf(" — ", StringComparison.Ordinal) is > 0 and var cut) { album = artist[(cut + 3)..]; artist = artist[..cut]; } // it puts both in one field
            hub.Post(() =>
            {
                var m = hub.Media ??= new MediaState();
                bool was = m.Playing; if (playing || fresh) { if (_held && !fresh && !was) m.PositionAt = _jumped = DateTime.UtcNow; _held = false; }
                m.Title = title; m.Artist = artist; m.Album = album; m.AppId = app; m.App = Friendly(app); m.Playing = playing; m.Rate = info.PlaybackRate ?? 1;
                m.CanNext = c.IsNextEnabled; m.CanPrev = c.IsPreviousEnabled || apple; m.CanSeek = c.IsPlaybackPositionEnabled || apple; m.CanToggle = c.IsPlayPauseToggleEnabled || c.IsPauseEnabled || c.IsPlayEnabled;
                if (playing || was) m.LastActive = DateTime.UtcNow;
                if (art != null ? m.Art == null || !art.AsSpan().SequenceEqual(m.Art) : fresh && m.Art != null) { m.Art = art; m.ArtVersion = ++_artVersion; }
                if (fresh && title.Length > 0 && playing) hub.Say("media", artist.Length > 0 ? $"{title}  ·  {artist}" : title, Phase.Running);
                follow(); hub.Touch();
            });
            Timeline(s);
        }
        catch (Exception e) { Log.Write("media load: " + e.Message); }
    }

    void Timeline(Sess s)
    {
        try
        {
            var t = s.GetTimelineProperties(); if (t == null) return;
            var dur = t.EndTime - t.StartTime; var pos = t.Position - t.StartTime; var at = t.LastUpdatedTime.UtcDateTime;
            // Some players leave the timestamp at its zero value.
            if (at < DateTime.UtcNow.AddDays(-1) || at > DateTime.UtcNow.AddMinutes(1)) at = DateTime.UtcNow;
            bool apple = AppleMusic.Is(s.SourceAppUserModelId ?? "");
            hub.Post(() =>
            {
                if (hub.Media is not { } m) return; double ahead = (m.Now - pos - (m.Playing ? DateTime.UtcNow - at : TimeSpan.Zero)).TotalSeconds;
                // Reports sent before a jump took effect would throw the bar back for a moment.
                if (DateTime.UtcNow - _jumped < TimeSpan.FromSeconds(3) && Math.Abs(ahead) > 2.5) return;
                // Apple Music rounds down to whole seconds, so being up to a second ahead of it is being right.
                // Moved while paused, it does go there, but keeps showing the old place until it plays again.
                if (apple && _held && !m.Playing && m.Duration == dur) return;
                if (apple && m.Duration == dur && ahead is >= 0 and < 1.1) return;
                if (apple && m.Playing) pos += TimeSpan.FromSeconds(0.5);
                m.Duration = dur; m.Position = pos; m.PositionAt = at; follow(); hub.Touch();
            });
        }
        catch { }
    }

    static async Task<byte[]?> Read(IRandomAccessStreamReference r)
    {
        using var s = await r.OpenReadAsync(); if (s.Size is 0 or > 12_000_000) return null;
        using var rd = new DataReader(s); await rd.LoadAsync((uint)s.Size);
        var b = new byte[rd.UnconsumedBufferLength]; rd.ReadBytes(b); return b;
    }

    async void Do(Func<Sess, Windows.Foundation.IAsyncOperation<bool>> f) { try { if (_cur is { } s) await f(s); } catch (Exception e) { Log.Write("media cmd: " + e.Message); } }
    public void Toggle()
    {
        // Show the result at once; the player confirms a moment later.
        if (hub.Media is { } m) { var now = m.Now; m.Playing = !m.Playing; m.Position = now; m.PositionAt = DateTime.UtcNow; m.LastActive = DateTime.UtcNow; hub.Touch(); }
        Do(s => s.TryTogglePlayPauseAsync());
    }
    public void Next() => Do(s => s.TrySkipNextAsync());
    public void Prev()
    {
        if (_cur is { } a && AppleMusic.Is(a.SourceAppUserModelId ?? "") && a.GetPlaybackInfo()?.Controls?.IsPreviousEnabled == false) { Task.Run(AppleMusic.Back); return; }
        Do(s => s.TrySkipPreviousAsync());
    }
    DateTime _jumped; bool _held;
    public void Seek(double f)
    {
        if (hub.Media is not { } m || m.Duration <= TimeSpan.Zero) return;
        var to = m.Duration * Math.Clamp(f, 0, 1); m.Position = to; m.PositionAt = _jumped = DateTime.UtcNow; hub.Touch(); if (_cur is not { } c) return; _held = !m.Playing; if (AppleMusic.Is(m.AppId)) m.PositionAt += TimeSpan.FromSeconds(1.2); // it takes this long to go on playing
        void Ask() => Do(s => s.TryChangePlaybackPositionAsync((to + s.GetTimelineProperties().StartTime).Ticks));
        if (AppleMusic.Is(m.AppId)) Task.Run(() => { if (!AppleMusic.Seek(f)) { Log.Write("apple music: its slider was not found"); Ask(); } }); else Ask();
        _ = Task.Delay(3200).ContinueWith(_ => { if (Same(c)) Timeline(c); }); // if the player did not follow, the bar goes back to the truth
    }

    public static string Friendly(string id)
    {
        string l = id.ToLowerInvariant();
        foreach (var (k, v) in new[] { ("spotify", "Spotify"), ("applemusic", "Apple Music"), ("itunes", "iTunes"), ("chrome", "Chrome"), ("msedge", "Edge"), ("edge", "Edge"), ("firefox", "Firefox"), ("brave", "Brave"), ("opera", "Opera"), ("vivaldi", "Vivaldi"), ("zunemusic", "Media Player"), ("vlc", "VLC"), ("tidal", "TIDAL"), ("arc", "Arc") })
            if (l.Contains(k)) return v;
        var n = Path.GetFileNameWithoutExtension(id.Split('!')[0].Split('\\')[^1]); return n.Length is > 0 and < 30 ? n : "Media";
    }
}
