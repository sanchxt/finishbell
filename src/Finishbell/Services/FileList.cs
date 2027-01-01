using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Finishbell.Services;

enum Only { All, Apps, Files, Folders, Images }

/// <summary>
/// The names of all files and folders on this PC's own drives, for searching. Only names, dates and where they are: no file is ever opened.
/// The list lives on disk and is in memory only while somebody searches. Windows keeps a log of changes for every drive, which says in a few
/// milliseconds which folders to read again, so nothing has to be watched.
/// </summary>
sealed class FileList(Settings set, Func<bool> busy)
{
    /// <summary>One line of text with every name in small letters, and next to it what belongs to each. New things are only ever added at the end; what is out of date is left out when it is saved.</summary>
    sealed class Store
    {
        public byte[] Text = new byte[1 << 20], Caps = new byte[1 << 17], Kind = new byte[1 << 15]; public int[] At = new int[1 << 15], Dir = new int[1 << 15]; public ushort[] Day = new ushort[1 << 15]; public int Used, Count;
        public int[] Up = new int[1 << 12], Name = new int[1 << 12], First = new int[1 << 12], Len = new int[1 << 12]; public ulong[] Id = new ulong[1 << 12]; public byte[] Class = new byte[1 << 12], Vol = new byte[1 << 12]; public int Dirs;
        public readonly List<Volume> Volumes = []; public int Stale; public bool Changed;
        public Dictionary<(byte, ulong), int>? ById; public Dictionary<int, int> ByName = [];

        /// <summary>Grows in small steps once it is large, and has the copy it grew out of cleared away at once: a first reading would otherwise hold more than twice what it needs.</summary>
        static void Room<T>(ref T[] a, int n)
        {
            if (a.Length >= n) return; bool large = a.Length > 1 << 22; Array.Resize(ref a, Math.Max(n, (int)Math.Min(a.Length * (large ? 5L : 6L) / 4, Array.MaxLength))); if (large) GC.Collect(2, GCCollectionMode.Forced, false);
        }
        /// <summary>Small letters go in the text; where a letter was a capital is kept apart, so the real name can be put back together.</summary>
        int Put(ReadOnlySpan<char> s)
        {
            Room(ref Text, Used + s.Length * 3 + 1); Room(ref Caps, (Text.Length >> 3) + 1); int at = Used, u = Used; var t = Text; Span<byte> four = stackalloc byte[4];
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i]; if (c < 0x80) { if (c is >= 'A' and <= 'Z') { Caps[u >> 3] |= (byte)(1 << (u & 7)); c |= ' '; } t[u++] = (byte)c; continue; }
                char low = char.ToLowerInvariant(c); if (low != c && char.ToUpperInvariant(low) == c) { Caps[u >> 3] |= (byte)(1 << (u & 7)); c = low; }
                Rune r; if (char.IsHighSurrogate(c) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1])) r = new(c, s[++i]); else if (!Rune.TryCreate(c, out r)) r = Rune.ReplacementChar; int n = r.EncodeToUtf8(four); four[..n].CopyTo(t.AsSpan(u)); u += n;
            }
            t[u++] = (byte)'\n'; Used = u; return at;
        }
        public ReadOnlySpan<byte> Low(int at) { var s = Text.AsSpan(at); return s[..s.IndexOf((byte)'\n')]; }
        public string Real(int at)
        {
            var low = Low(at); var b = new StringBuilder(low.Length); for (int i = 0; i < low.Length;) { Rune.DecodeFromUtf8(low[i..], out var r, out int n); if ((Caps[(at + i) >> 3] >> ((at + i) & 7) & 1) != 0) r = Rune.ToUpperInvariant(r); b.Append(r); i += n; } return b.ToString();
        }
        public int NewDir(int up, int name, ulong id, byte cls, byte vol)
        {
            int n = Dirs + 1; Room(ref Up, n); Room(ref Name, n); Room(ref First, n); Room(ref Len, n); Room(ref Id, n); Room(ref Class, n); Room(ref Vol, n); int d = Dirs++; Up[d] = up; Name[d] = name; First[d] = Len[d] = 0; Id[d] = id; Class[d] = cls; Vol[d] = vol; if (ById != null) { ById[(vol, id)] = d; ByName[name] = d; } return d;
        }
        public int Add(ReadOnlySpan<char> name, int dir, ushort day, byte kind) { int n = Count + 1; Room(ref At, n + 1); Room(ref Dir, n); Room(ref Day, n); Room(ref Kind, n); int i = Count; At[i] = Put(name); At[i + 1] = Used; Dir[i] = dir; Day[i] = day; Kind[i] = kind; Count = n; return At[i]; }
        public bool Current(int i) { int d = Dir[i]; return (uint)(i - First[d]) < (uint)Len[d]; }
        public bool Alive(int d) { for (int n = 0; d >= 0 && n < 200; d = Up[d], n++) if ((Class[d] & Dead) != 0) return false; return true; }
        public string PathOf(int d) { if (Up[d] < 0) return Volumes[Vol[d]].Root; string p = PathOf(Up[d]); return (p.EndsWith('\\') ? p : p + "\\") + Real(Name[d]); }
        public void Index() { if (ById != null) return; ById = new(Dirs); ByName = new(Dirs); for (int d = 0; d < Dirs; d++) if ((Class[d] & Dead) == 0 && Alive(d)) { ById[(Vol[d], Id[d])] = d; ByName[Name[d]] = d; } }
    }
    sealed class Volume { public string Root = ""; public uint Serial; public ulong Journal; public long Seen; public long Read; public int Dir = -1; public readonly HashSet<ulong> Since = []; public bool Again, Here; }
    const byte Dead = 0x80; const int Version = 3;

    static string FileName => Path.Combine(Settings.Data, "names.dat"); static string SinceFile => Path.Combine(Settings.Data, "names-since.dat"); static bool Testing => Environment.GetEnvironmentVariable("FINISHBELL_TEST") == "1";
    /// <summary>In tests only this folder is read, as if it were the whole PC.</summary>
    static string? Pretend => Testing ? Environment.GetEnvironmentVariable("FINISHBELL_FIND_ROOT") : null;
    Store? _s; readonly Lock _l = new(); Task _work = Task.CompletedTask; bool _open; DateTime _closed, _looked; volatile bool _stop; public bool Reading { get; private set; } public int Count => _s?.Count ?? 0;
    public event Action? Changed;

    // ---- from outside ----

    /// <summary>A search begins: the list is loaded, or read for the first time, and then brought up to date. Returns at once.</summary>
    public void Open() { lock (_l) { _open = true; Queue(() => { Load(); Update(); }); } }
    public void Close() { lock (_l) { _open = false; _closed = DateTime.UtcNow; } }
    public void Stop() => _stop = true;
    public void Forget() { lock (_l) Queue(() => { _s = null; foreach (var f in new[] { FileName, SinceFile }) try { File.Delete(f); } catch (IOException) { } if (_open) { Load(); Update(); } }); }
    void Queue(Action a) => _work = _work.ContinueWith(_ => { if (_stop) return; try { a(); } catch (Exception e) { Log.Write("names: " + e); Reading = false; } }, TaskScheduler.Default);

    /// <summary>Once a second. Lets go of the memory some time after the last search, and now and then notes what changed.</summary>
    public void Tick()
    {
        if (!_work.IsCompleted) return; var now = DateTime.UtcNow;
        lock (_l)
        {
            if (!_open && _s != null && now - _closed > TimeSpan.FromSeconds(Testing ? 3 : 45)) Queue(() => { if (_open) return; if (_s is { Changed: true }) Save(); _s = null; _looked = now; GC.Collect(2, GCCollectionMode.Aggressive, true, true); });
            else if (!_open && _s == null && now - _looked > TimeSpan.FromMinutes(20)) { _looked = now; if (set.Search && File.Exists(FileName)) Queue(Note); }
        }
    }

    // ---- on disk ----

    void Load()
    {
        if (_s != null) return; var s = new Store();
        try
        {
            using var f = new FileStream(FileName, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, FileOptions.SequentialScan); using var r = new BinaryReader(f);
            if (r.ReadInt32() != Version || r.ReadString() != Key()) throw new InvalidDataException("made by another version or for other folders");
            for (int n = r.ReadInt32(); n > 0; n--) s.Volumes.Add(new() { Root = r.ReadString(), Serial = r.ReadUInt32(), Journal = r.ReadUInt64(), Seen = r.ReadInt64(), Read = r.ReadInt64(), Dir = r.ReadInt32() });
            T[] Get<T>(int n) where T : unmanaged { var a = GC.AllocateUninitializedArray<T>(n); f.ReadExactly(MemoryMarshal.AsBytes(a.AsSpan())); return a; }
            s.Used = r.ReadInt32(); s.Count = r.ReadInt32(); s.Dirs = r.ReadInt32(); s.Text = Get<byte>(s.Used + 64); s.Caps = Get<byte>((s.Used >> 3) + 16); s.Kind = Get<byte>(s.Count); s.At = Get<int>(s.Count + 1); s.Dir = Get<int>(s.Count); s.Day = Get<ushort>(s.Count);
            s.Up = Get<int>(s.Dirs); s.Name = Get<int>(s.Dirs); s.First = Get<int>(s.Dirs); s.Len = Get<int>(s.Dirs); s.Id = Get<ulong>(s.Dirs); s.Class = Get<byte>(s.Dirs); s.Vol = Get<byte>(s.Dirs); if (r.ReadInt32() != Version) throw new InvalidDataException("not complete"); _s = s; ReadSince(s); Changed?.Invoke();
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or OverflowException) { if (e is not FileNotFoundException and not DirectoryNotFoundException) Log.Write("names: " + e.Message); _s = new Store(); }
    }
    static string Roots() => Pretend ?? ""; string Key() => Roots() + "|" + string.Join("|", set.SearchSkip);

    void Save()
    {
        if (_s is not { } all) return; var s = all.Stale > 0 ? Tidied(all) : all; lock (_saving) Write(s, Key()); s.Changed = false; _s = s;
    }
    static void Write(Store s, string key)
    {
        Directory.CreateDirectory(Settings.Data);
        using (var f = new FileStream(FileName + ".tmp", FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20)) using (var w = new BinaryWriter(f))
        {
            w.Write(Version); w.Write(key); w.Write(s.Volumes.Count); foreach (var v in s.Volumes) { w.Write(v.Root); w.Write(v.Serial); w.Write(v.Journal); w.Write(v.Seen); w.Write(v.Read); w.Write(v.Dir); }
            void Put<T>(T[] a, int n) where T : unmanaged { w.Flush(); if (a.Length < n) Array.Resize(ref a, n); f.Write(MemoryMarshal.AsBytes(a.AsSpan(0, n))); }
            w.Write(s.Used); w.Write(s.Count); w.Write(s.Dirs); Put(s.Text, s.Used + 64); Put(s.Caps, (s.Used >> 3) + 16); Put(s.Kind, s.Count); Put(s.At, s.Count + 1); Put(s.Dir, s.Count); Put(s.Day, s.Count); Put(s.Up, s.Dirs); Put(s.Name, s.Dirs); Put(s.First, s.Dirs); Put(s.Len, s.Dirs); Put(s.Id, s.Dirs); Put(s.Class, s.Dirs); Put(s.Vol, s.Dirs); w.Write(Version);
        }
        File.Move(FileName + ".tmp", FileName, true); WriteSince(s.Volumes);
    }

    /// <summary>A copy without everything that is out of date.</summary>
    static Store Tidy(Store o)
    {
        var s = new Store { Text = new byte[o.Used + 64], Caps = new byte[(o.Used >> 3) + 16] }; s.Volumes.AddRange(o.Volumes); var to = new int[o.Dirs]; Array.Fill(to, -1); var name = new Dictionary<int, int>();
        // Folders first get their new numbers, those further up before those inside them.
        int Map(int d) { if (to[d] >= 0) return to[d]; int up = o.Up[d] < 0 ? -1 : Map(o.Up[d]); return to[d] = s.NewDir(up, -1, o.Id[d], o.Class[d], o.Vol[d]); }
        for (int d = 0; d < o.Dirs; d++) if (o.Alive(d)) { Map(d); if (o.Up[d] >= 0) name[o.Name[d]] = to[d]; }
        for (int d = 0; d < o.Dirs; d++)
        {
            if (to[d] < 0) continue; int n = to[d]; s.First[n] = s.Count; for (int i = o.First[d], e = i + o.Len[d]; i < e; i++) { int at = s.Add(o.Real(o.At[i]), n, o.Day[i], o.Kind[i]); if (name.TryGetValue(o.At[i], out int c)) s.Name[c] = at; }
            s.Len[n] = s.Count - s.First[n];
        }
        for (int d = 0; d < s.Dirs; d++) if (s.Up[d] >= 0 && s.Name[d] < 0) { s.Name[d] = 0; s.Class[d] |= Dead; } // not in the folder it says it is in
        foreach (var v in s.Volumes) v.Dir = v.Dir >= 0 ? to[v.Dir] : -1; return s;
    }

    // ---- reading the drives ----

    static List<(string Root, uint Serial)> Drives()
    {
        if (Pretend is { } p) return [(p, 1)]; var l = new List<(string, uint)>();
        foreach (var d in DriveInfo.GetDrives()) try { if (d.DriveType == DriveType.Fixed && d.IsReady && GetVolumeInformationW(d.Name, 0, 0, out uint n, 0, 0, 0, 0)) l.Add((d.Name, n)); } catch (IOException) { } return l;
    }

    void Update()
    {
        if (_s is not { } s) return; var here = Drives(); foreach (var v in s.Volumes) { v.Here = here.Any(h => h == (v.Root, v.Serial)); lock (s) if (v.Dir >= 0) s.Class[v.Dir] = (byte)(v.Here ? s.Class[v.Dir] & ~Dead : s.Class[v.Dir] | Dead); }
        foreach (var (root, serial) in here) if (!s.Volumes.Any(v => v.Root == root && v.Serial == serial)) s.Volumes.Add(new() { Root = root, Serial = serial, Here = true });
        var all = s.Volumes.Where(v => v.Here).ToList(); foreach (var v in all) if (v.Dir >= 0) Look(v); var read = all.Where(v => v.Dir < 0 || v.Again || v.Journal == 0 && DateTime.UtcNow - new DateTime(v.Read, DateTimeKind.Utc) > TimeSpan.FromHours(Testing ? 0 : 12)).ToList();
        int n = 0; foreach (var v in all.Except(read)) n += Refresh(s, v); if (n > 0) { s.Changed = true; Changed?.Invoke(); }
        if (read.Count == 0) return; Reading = true; Changed?.Invoke(); var sw = System.Diagnostics.Stopwatch.StartNew();
        // One disk after the other would take longest, and two drives on one hard disk at once would only make its head jump. They all share the list, which can already be searched.
        var t = read.GroupBy(v => Disk(v.Root)).Select(g => new Thread(() => { foreach (var v in g) try { var one = System.Diagnostics.Stopwatch.StartNew(); ReadAll(s, v, g.Key.Spins ? 1 : 3); if (_stop) return; Log.Write($"names: {v.Root} took {one.Elapsed.TotalSeconds:n0} s"); if (one.Elapsed.TotalSeconds > 20) lock (_saving) Write(Tidied(s), Key()); } catch (Exception e) { Log.Write("names: " + e); } }) { IsBackground = true }).ToList(); t.ForEach(x => x.Start()); t.ForEach(x => x.Join());
        Reading = false; if (_stop) return; Log.Write($"names: read {s.Count:n0} in {s.Dirs:n0} folders in {sw.Elapsed.TotalSeconds:n0} s"); Save(); Changed?.Invoke();
    }

    readonly Lock _saving = new();
    static Store Tidied(Store s) { lock (s) return Tidy(s); }

    void ReadAll(Store s, Volume v, int hands)
    {
        var (journal, next, _) = Journal(v.Root); int root, old = v.Dir; lock (s) { s.ById = null; root = s.NewDir(-1, -1, Identity(v.Root), (byte)(old >= 0 ? Dead : 0), (byte)s.Volumes.IndexOf(v)); }
        // Read for the first time, it can be searched while it grows. Read again, the old list stays in use until the new one is complete.
        if (old < 0) v.Dir = root; if (Walk(s, v, root, hands)) { lock (s) if (old >= 0) { s.Class[old] |= Dead; s.Class[root] &= 0x7F; s.Stale += s.Count / 2; } v.Dir = root; v.Journal = journal; v.Seen = next; v.Read = DateTime.UtcNow.Ticks; v.Again = false; v.Since.Clear(); s.Changed = true; }
    }

    /// <summary>Reads a folder and everything inside it, people's own things before those of Windows and programs.</summary>
    bool Walk(Store s, Volume v, int from, int hands = 1)
    {
        var q = new PriorityQueue<int, int>(); q.Enqueue(from, 0); int n = 0, at = 0;
        void Hand()
        {
            var buf = new List<byte[]>(); var found = new List<int>(); bool back = false; SetThreadPriority(GetCurrentThread(), -1);
            while (!_stop)
            {
                if (back == _open) { back = !back; SetThreadPriority(GetCurrentThread(), back ? 0x10000 : 0x20000); if (back) GC.Collect(2, GCCollectionMode.Aggressive, true, true); } // while nobody waits for it, everything else on the PC may use the disk first
                while (busy() && !_stop) Thread.Sleep(1000); int d, k; lock (q) { while (!q.TryDequeue(out d, out _)) { if (at == 0 || _stop) { Monitor.PulseAll(q); return; } Monitor.Wait(q, 500); } at++; k = ++n; } if ((k & 1023) == 0) Changed?.Invoke(); // the others may still find more
                try { string path; lock (s) path = s.PathOf(d); found.Clear(); if (List(path, buf, out int used)) lock (s) Take(s, v, d, path, buf, used, found); }
                finally { lock (q) { foreach (int c in found) q.Enqueue(c, (s.Class[c] & 3) * 10_000_000 + k); at--; Monitor.PulseAll(q); } }
            }
        }
        if (hands == 1) Hand(); else { var t = Enumerable.Range(0, hands).Select(_ => new Thread(() => { try { Hand(); } catch (Exception e) { Log.Write("names: " + e); } }) { IsBackground = true }).ToList(); t.ForEach(x => x.Start()); t.ForEach(x => x.Join()); }
        return !_stop;
    }
    /// <summary>Which disk a drive is on, and whether that is one with a head that has to move.</summary>
    static (int Number, bool Spins) Disk(string root)
    {
        if (root.Length > 3) return (-1, false); using var h = CreateFileW(@"\\.\" + root[..2], 0, 7, 0, 3, 0, 0); var b = new byte[12]; int n = !h.IsInvalid && DeviceIoControl(h, 0x2D1080, null, 0, b, 12, out _, 0) ? BitConverter.ToInt32(b, 4) : -root[0];
        return (n, h.IsInvalid || !DeviceIoControl(h, 0x2D1400, [7, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0], 12, b, 12, out int got, 0) || got < 9 || b[8] != 0);
    }

    /// <summary>Only the folders something was made, renamed or deleted in.</summary>
    int Refresh(Store s, Volume v)
    {
        if (v.Since.Count == 0) return 0; lock (s) s.Index(); int n = 0; var buf = new List<byte[]>(); var found = new List<int>();
        foreach (ulong id in v.Since.ToList())
        {
            if (_stop) return n; int d; string path; lock (s) { if (!s.ById!.TryGetValue(((byte)s.Volumes.IndexOf(v), id), out d) || !s.Alive(d)) continue; path = s.PathOf(d); } // a new folder is found through the one it is in
            found.Clear(); if (!List(path, buf, out int used)) continue; lock (s) Take(s, v, d, path, buf, used, found); n++; foreach (int c in found) Walk(s, v, c);
        }
        v.Since.Clear(); return n;
    }

    static bool List(string path, List<byte[]> buf, out int used)
    {
        used = 0; using var h = CreateFileW(Long(path), 1, 7, 0, 3, 0x02000000, 0); if (h.IsInvalid) return false;
        for (; ; used++) { if (buf.Count <= used) buf.Add(GC.AllocateUninitializedArray<byte>(1 << 16)); if (!GetFileInformationByHandleEx(h, used == 0 ? 11 : 10, buf[used], 1 << 16)) return true; } // from the start, then on
    }
    static string Long(string p) => p.Length < 240 || p.StartsWith(@"\\") ? p : @"\\?\" + p;
    static ulong Identity(string path) { using var h = CreateFileW(path, 0, 7, 0, 3, 0x02000000, 0); return !h.IsInvalid && GetFileInformationByHandle(h, out var i) ? (ulong)i.IndexHigh << 32 | i.IndexLow : 0; }
    static readonly long Zero = new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc).ToFileTimeUtc();

    void Take(Store s, Volume v, int dir, string path, List<byte[]> buf, int used, List<int> found)
    {
        byte vol = s.Vol[dir], cls = (byte)(s.Class[dir] & 3); bool root = s.Up[dir] < 0; s.Stale += s.Len[dir]; int first = s.Count, name; HashSet<int>? was = null;
        if (s.ById != null && s.Len[dir] > 0) { was = []; for (int i = s.First[dir], e = i + s.Len[dir]; i < e; i++) if ((s.Kind[i] & 1) != 0 && s.ByName.Remove(s.At[i], out int c) && s.Up[c] == dir) was.Add(c); }
        for (int b = 0; b < used; b++)
        {
            var x = buf[b].AsSpan();
            for (int o = 0; ;)
            {
                int step = MemoryMarshal.Read<int>(x[o..]), len = MemoryMarshal.Read<int>(x[(o + 60)..]); uint a = MemoryMarshal.Read<uint>(x[(o + 56)..]); long wrote = MemoryMarshal.Read<long>(x[(o + 24)..]); ulong id = MemoryMarshal.Read<ulong>(x[(o + 96)..]); var n = MemoryMarshal.Cast<byte, char>(x.Slice(o + 104, len)); bool isDir = (a & 0x10) != 0;
                if (!(n is "." or "..") && !(root && (n.Equals("$Recycle.Bin", StringComparison.OrdinalIgnoreCase) || n.Equals("System Volume Information", StringComparison.OrdinalIgnoreCase))))
                {
                    name = s.Add(n, dir, (ushort)Math.Clamp((wrote - Zero) / TimeSpan.TicksPerDay, 0, 65535), (byte)((isDir ? 1 : 0) | ((a & 6) != 0 ? 2 : 0)));
                    if (isDir)
                    {
                        // Links to other places would show everything twice, or go round in circles. Folders of OneDrive are links too, of a kind that is fine, unless they are only in the cloud.
                        uint tag = (a & 0x400) != 0 ? MemoryMarshal.Read<uint>(x[(o + 64)..]) : 0; bool into = (tag == 0 || (tag & 0xFFFF0FFF) == 0x9000001A) && (a & 0x40000) == 0 && !Skipped(path, n); byte c = Math.Max(cls, ClassOf(s.Low(name), root, a));
                        if (s.ById != null && s.ById.TryGetValue((vol, id), out int old)) { s.Up[old] = dir; s.Name[old] = name; s.ByName[name] = old; s.Class[old] = c; was?.Remove(old); if (s.Len[old] == 0 && into) found.Add(old); } else if (into) found.Add(s.NewDir(dir, name, id, c, vol)); else s.NewDir(dir, name, id, c, vol);
                    }
                }
                if (step == 0) break; o += step;
            }
        }
        s.First[dir] = first; s.Len[dir] = s.Count - first; if (was != null) foreach (int c in was) { s.Class[c] |= Dead; s.ById!.Remove((vol, s.Id[c])); }
    }
    bool Skipped(string path, ReadOnlySpan<char> n) { if (set.SearchSkip.Count == 0) return false; string p = Path.Combine(path, n.ToString()); foreach (var k in set.SearchSkip) if (k.Equals(p, StringComparison.OrdinalIgnoreCase)) return true; return false; }

    /// <summary>0: somebody's own. 1: of programs. 2: of Windows, hidden, or made by tools for themselves. The higher, the further down it is shown.</summary>
    static byte ClassOf(ReadOnlySpan<byte> n, bool root, uint a)
    {
        if (root && (n.SequenceEqual("windows"u8) || n.SequenceEqual("windows.old"u8) || n.SequenceEqual("recovery"u8) || n.SequenceEqual("perflogs"u8) || n.SequenceEqual("msocache"u8))) return 2;
        if (root && (n.StartsWith("program files"u8) || n.SequenceEqual("programdata"u8)) || n.SequenceEqual("appdata"u8)) return 1; if ((a & 6) != 0 || n.Length > 0 && n[0] is (byte)'.' or (byte)'$') return 2;
        return n.SequenceEqual("node_modules"u8) || n.SequenceEqual("__pycache__"u8) || n.SequenceEqual("site-packages"u8) || n.SequenceEqual("obj"u8) || n.SequenceEqual("venv"u8) || n.SequenceEqual("temp"u8) || n.SequenceEqual("cache"u8) || n.SequenceEqual("caches"u8) || n.EndsWith("cache"u8) && n.Length < 20 ? (byte)2 : (byte)0;
    }

    // ---- what changed since ----

    static (ulong Id, long Next, long First) Journal(string root)
    {
        using var h = CreateFileW(root, 0, 7, 0, 3, 0x02000000, 0); var b = new byte[80]; if (h.IsInvalid || !DeviceIoControl(h, 0x900f4, null, 0, b, 80, out _, 0)) return default;
        return (BitConverter.ToUInt64(b, 0), BitConverter.ToInt64(b, 16), BitConverter.ToInt64(b, 8));
    }
    /// <summary>Asks Windows in which folders something was made, renamed or deleted. Without that log, or when it no longer reaches back far enough, the drive is read again.</summary>
    static void Look(Volume v)
    {
        if (v.Journal == 0) return; var (id, next, first) = Journal(v.Root); if (id != v.Journal || v.Seen < first || v.Seen > next) { v.Again = true; return; } if (next == v.Seen) return;
        using var h = CreateFileW(v.Root, 0, 7, 0, 3, 0x02000000, 0); var ask = new byte[40]; var b = new byte[1 << 16]; BitConverter.TryWriteBytes(ask.AsSpan(8), 0x3300); BitConverter.TryWriteBytes(ask.AsSpan(32), id); long at = v.Seen;
        while (at < next)
        {
            BitConverter.TryWriteBytes(ask.AsSpan(0), at); if (!DeviceIoControl(h, 0x903ab, ask, 40, b, b.Length, out int got, 0)) { Log.Write($"names: the log of {v.Root} could not be read ({Marshal.GetLastWin32Error()})"); v.Again = true; return; }
            for (int o = 8; o + 60 <= got;) { int len = BitConverter.ToInt32(b, o); if (len < 60) break; if (BitConverter.ToUInt16(b, o + 4) == 2) v.Since.Add(BitConverter.ToUInt64(b, o + 16)); o += len; }
            long to = BitConverter.ToInt64(b, 0); if (got <= 8 || to <= at) break; at = to;
        }
        v.Seen = next;
    }
    /// <summary>Between searches only this is done: it writes down which folders changed, before Windows drops the oldest part of its log.</summary>
    void Note()
    {
        if (_s != null) return; var l = new List<Volume>();
        using (var f = File.OpenRead(FileName)) using (var r = new BinaryReader(f)) { if (r.ReadInt32() != Version || r.ReadString() != Key()) return; for (int n = r.ReadInt32(); n > 0; n--) l.Add(new() { Root = r.ReadString(), Serial = r.ReadUInt32(), Journal = r.ReadUInt64(), Seen = r.ReadInt64(), Read = r.ReadInt64(), Dir = r.ReadInt32() }); }
        ReadSince(l); var here = Drives(); foreach (var v in l) if (here.Contains((v.Root, v.Serial))) Look(v); WriteSince(l);
    }
    static void ReadSince(Store s) => ReadSince(s.Volumes);
    static void ReadSince(List<Volume> l)
    {
        try
        {
            if (!File.Exists(SinceFile)) return; using var f = File.OpenRead(SinceFile); using var r = new BinaryReader(f); if (r.ReadInt32() != Version) return;
            for (int n = r.ReadInt32(); n > 0; n--) { uint serial = r.ReadUInt32(); ulong j = r.ReadUInt64(); long seen = r.ReadInt64(); bool again = r.ReadBoolean(); var v = l.FirstOrDefault(x => x.Serial == serial && x.Journal == j); if (v != null && seen >= v.Seen) { v.Seen = seen; v.Again |= again; } else v = null; for (int k = r.ReadInt32(); k > 0; k--) { ulong id = r.ReadUInt64(); v?.Since.Add(id); } }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write("names: " + e.Message); foreach (var v in l) v.Again = true; }
    }
    static void WriteSince(List<Volume> l)
    {
        using (var f = File.Create(SinceFile + ".tmp")) using (var w = new BinaryWriter(f)) { w.Write(Version); w.Write(l.Count); foreach (var v in l) { w.Write(v.Serial); w.Write(v.Journal); w.Write(v.Seen); w.Write(v.Again); w.Write(v.Since.Count); foreach (var i in v.Since) w.Write(i); } } File.Move(SinceFile + ".tmp", SinceFile, true);
    }

    // ---- searching ----

    public readonly record struct Hit(string Path, string Name, bool Dir, int Score, int Day);
    static readonly HashSet<string> Pictures = new(StringComparer.Ordinal) { "jpg", "jpeg", "png", "gif", "webp", "bmp", "tif", "tiff", "heic", "heif", "avif", "svg", "psd", "raw", "cr2", "nef", "arw", "dng", "ico" };
    public static bool IsPicture(string name) => Pictures.Contains(Path.GetExtension(name).TrimStart('.').ToLowerInvariant());
    static bool Picture(ReadOnlySpan<byte> n) { int d = n.LastIndexOf((byte)'.'); if (d < 0 || n.Length - d is < 4 or > 5) return false; Span<char> c = stackalloc char[4]; int k = n.Length - d - 1; for (int i = 0; i < k; i++) c[i] = (char)n[d + 1 + i]; return Pictures.GetAlternateLookup<ReadOnlySpan<char>>().Contains(c[..k]); }
    static bool Fits(Only o, byte kind, ReadOnlySpan<byte> n) => o switch { Only.Files => (kind & 1) == 0, Only.Folders => (kind & 1) != 0, Only.Images => (kind & 1) == 0 && Picture(n), _ => true };

    /// <summary>The best matches. Every word has to be in the name or in one of the folders above it, and at least one in the name itself.</summary>
    public List<Hit> Find(string text, Only only, int top, CancellationToken stop)
    {
        Store? s = _s; if (s == null) return []; var words = text.ToLowerInvariant().Split([' ', '\\', '/', '"'], StringSplitOptions.RemoveEmptyEntries).Select(w => w.StartsWith("*.") ? w[1..] : w).Distinct().Take(8)
            .Select(w => Encoding.UTF8.GetBytes(w.Length > 1 && w[0] == '.' ? w + "\n" : w)).OrderByDescending(w => w.Length).ToArray(); // ".pdf" is how the name ends
        int count; byte[] t, caps, kind; int[] at, dir; ushort[] day; lock (s) { count = s.Count; t = s.Text; caps = s.Caps; kind = s.Kind; at = s.At; dir = s.Dir; day = s.Day; } if (count == 0) return []; int today = (int)((DateTime.UtcNow.ToFileTimeUtc() - Zero) / TimeSpan.TicksPerDay);
        int parts = count < 20000 ? 1 : Math.Clamp(Environment.ProcessorCount / 2, 1, 4); var heaps = new PriorityQueue<int, int>[parts];
        Parallel.For(0, parts, new ParallelOptions { MaxDegreeOfParallelism = parts }, p =>
        {
            var heap = heaps[p] = new(); int from = (int)((long)count * p / parts), to = (int)((long)count * (p + 1) / parts); int least = int.MinValue;
            void Keep(int i, int score) { if (heap.Count >= top && score <= least) return; if (!s.Current(i) || !s.Alive(dir[i])) return; heap.Enqueue(i, score); if (heap.Count > top) heap.Dequeue(); heap.TryPeek(out _, out least); }
            if (words.Length == 0) { for (int i = from; i < to; i++) { if (day[i] > today + 1 || (kind[i] & 2) != 0 || (s.Class[dir[i]] & 3) != 0 || heap.Count >= top && day[i] <= least) continue; if (Fits(only, kind[i], t.AsSpan(at[i], at[i + 1] - at[i] - 1))) Keep(i, day[i]); } return; }
            for (int w = 0; w < Math.Min(words.Length, 3); w++)
            {
                int i = from, pos = at[from], end = at[to]; var word = words[w].AsSpan();
                while (pos < end)
                {
                    if (stop.IsCancellationRequested) return; int k = t.AsSpan(pos, end - pos).IndexOf(word); if (k < 0) break; int hit = pos + k; while (at[i + 1] <= hit) i++;
                    var name = t.AsSpan(at[i], at[i + 1] - at[i]); pos = at[i + 1]; if (!Fits(only, kind[i], name[..^1])) continue; int score = Worth(name, hit - at[i], word, caps, at[i]); bool all = true;
                    for (int o = 0; o < words.Length && all; o++)
                    {
                        if (o == w) continue; int q = name.IndexOf(words[o]); if (q >= 0) { if (o < w) { all = false; break; } score += Worth(name, q, words[o], caps, at[i]) / 4; continue; } // already found through that word
                        all = false; for (int d = dir[i], n = 0; d >= 0 && n < 64; d = s.Up[d], n++) if (s.Up[d] >= 0 && s.Low(s.Name[d]).IndexOf(words[o]) >= 0) { all = true; score -= 120; break; }
                    }
                    if (!all) continue; int age = today - day[i]; int c = s.Class[dir[i]] & 3; if ((kind[i] & 2) != 0) c = 2;
                    score += (age < 2 ? 110 : age < 14 ? 85 : age < 60 ? 55 : age < 365 ? 25 : 0) - (c == 2 ? 900 : c == 1 ? 260 : 0) - Math.Min(name.Length, 90) + ((kind[i] & 1) != 0 ? 45 : 0); Keep(i, score);
                }
            }
        });
        if (stop.IsCancellationRequested) return []; var best = heaps.SelectMany(h => h.UnorderedItems).OrderByDescending(x => x.Priority).Take(top).ToList(); var r = new List<Hit>(best.Count);
        lock (s) foreach (var (i, score) in best) { string n = s.Real(at[i]), d = s.PathOf(dir[i]); r.Add(new(Path.Combine(d, n), n, (kind[i] & 1) != 0, score, day[i])); } return r;
    }
    /// <summary>For when nothing has that name: every word has to begin a word of the name, with a slip of the finger in it. Only names are compared, not the folders above.</summary>
    public List<Hit> Near(string text, Only only, int top, CancellationToken stop)
    {
        Store? s = _s; if (s == null) return []; var words = text.ToLowerInvariant().Split([' ', '\\', '/', '"', '.', '-', '_'], StringSplitOptions.RemoveEmptyEntries).Distinct().Take(6).Select(Encoding.UTF8.GetBytes).OrderByDescending(w => w.Length).ToArray();
        if (words.Length == 0 || words[0].Length is < 5 or > 40) return []; // with four letters nearly everything is close
        int count; byte[] t, kind; int[] at, dir; ushort[] day; lock (s) { count = s.Count; t = s.Text; kind = s.Kind; at = s.At; dir = s.Dir; day = s.Day; } if (count == 0) return []; int today = (int)((DateTime.UtcNow.ToFileTimeUtc() - Zero) / TimeSpan.TicksPerDay);
        // The slips of one word in a name, the best place counts. Short words have to be right.
        static int Least(ReadOnlySpan<byte> w, ReadOnlySpan<byte> name)
        {
            int best = -1; for (int i = 0; i < name.Length; i++) { int k = name[i..].IndexOf(w[0]); if (k < 0) break; i += k; if (i > 0 && Letter(name[i - 1])) continue; int n = w.Length < 4 ? name[i..].StartsWith(w) ? 0 : -1 : Services.Find.Slips(w, name[i..]); if (n >= 0 && (best < 0 || n < best)) best = n; if (best == 0) break; }
            return best;
        }
        int parts = count < 20000 ? 1 : Math.Clamp(Environment.ProcessorCount / 2, 1, 4); var heaps = new PriorityQueue<int, int>[parts];
        Parallel.For(0, parts, new ParallelOptions { MaxDegreeOfParallelism = parts }, p =>
        {
            var heap = heaps[p] = new(); int from = (int)((long)count * p / parts), to = (int)((long)count * (p + 1) / parts);
            for (int i = from; i < to; i++)
            {
                if ((i & 4095) == 0 && stop.IsCancellationRequested) return; int c = s.Class[dir[i]] & 3; if (c == 2 || (kind[i] & 2) != 0) continue; // what tools keep for themselves would only be in the way here
                var name = t.AsSpan(at[i], at[i + 1] - at[i] - 1); int sum = Least(words[0], name); if (sum < 0) continue; for (int o = 1; o < words.Length && sum >= 0; o++) { int n = Least(words[o], name); sum = n < 0 ? -1 : sum + n; } if (sum < 0 || !Fits(only, kind[i], name)) continue;
                int age = today - day[i], score = 400 - sum * 120 - (c == 1 ? 260 : 0) + (age < 14 ? 85 : age < 60 ? 55 : age < 365 ? 25 : 0) - Math.Min(name.Length, 90) + ((kind[i] & 1) != 0 ? 45 : 0);
                if (heap.Count >= top && heap.TryPeek(out _, out int least) && score <= least || !s.Current(i) || !s.Alive(dir[i])) continue; heap.Enqueue(i, score); if (heap.Count > top) heap.Dequeue();
            }
        });
        if (stop.IsCancellationRequested) return []; var best = heaps.SelectMany(h => h.UnorderedItems).OrderByDescending(x => x.Priority).Take(top).ToList(); var r = new List<Hit>(best.Count);
        lock (s) foreach (var (i, score) in best) { string n = s.Real(at[i]), d = s.PathOf(dir[i]); r.Add(new(Path.Combine(d, n), n, (kind[i] & 1) != 0, score, day[i])); } return r;
    }
    /// <summary>A whole name is worth more than its beginning, that more than the beginning of a word inside it, and that more than somewhere in the middle.</summary>
    static int Worth(ReadOnlySpan<byte> name, int hit, ReadOnlySpan<byte> word, byte[] caps, int at)
    {
        int best = 0; for (; hit >= 0;)
        {
            int after = hit + word.Length, dot = name.LastIndexOf((byte)'.'); if (dot <= 0) dot = name.Length - 1; bool ends = after >= name.Length || !Letter(name[after]);
            int v = hit == 0 ? after == dot || after == name.Length - 1 ? 1000 : ends ? 760 : 700 : !Letter(name[hit - 1]) || (caps[(at + hit) >> 3] >> ((at + hit) & 7) & 1) != 0 && (caps[(at + hit - 1) >> 3] >> ((at + hit - 1) & 7) & 1) == 0 ? ends ? 560 : 500 : 250;
            if (v > best) best = v; if (best >= 500) break; int k = name[(hit + 1)..].IndexOf(word); if (k < 0) break; hit += k + 1;
        }
        return best;
    }
    static bool Letter(byte b) => b >= 0x80 || b is >= (byte)'a' and <= (byte)'z' or >= (byte)'0' and <= (byte)'9';

    [StructLayout(LayoutKind.Sequential, Pack = 4)] struct FILEINFO { public uint Attributes; public long Created, Used, Wrote; public uint Serial, SizeHigh, SizeLow, Links, IndexHigh, IndexLow; }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern SafeFileHandle CreateFileW(string p, uint access, uint share, nint sec, uint how, uint flags, nint t);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetFileInformationByHandleEx(SafeFileHandle h, int what, [Out] byte[] b, int n);
    [DllImport("kernel32.dll")] static extern bool GetFileInformationByHandle(SafeFileHandle h, out FILEINFO i);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool DeviceIoControl(SafeFileHandle h, uint code, byte[]? i, int il, [Out] byte[] o, int ol, out int got, nint ov);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool GetVolumeInformationW(string root, nint name, int nameLen, out uint serial, nint max, nint flags, nint fs, int fsLen);
    [DllImport("kernel32.dll")] static extern nint GetCurrentThread(); [DllImport("kernel32.dll")] static extern bool SetThreadPriority(nint t, int p);
}
