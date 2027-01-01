using System.Collections.Concurrent;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Finishbell.Render;

namespace Finishbell.Services;

/// <summary>
/// Files and text between this PC and a phone, over your own network and without anything to install. Nothing listens until a link is asked for here.
/// A link is secret, belongs to the first phone that opens it, and ends by itself. It is plain HTTP, so it is meant for networks you trust.
/// </summary>
sealed class Send(Hub hub, Settings set, Shelf shelf, Func<nint> window, Action<string> open)
{
    const int DefaultPort = 47823, MaxText = 64 << 10, MaxFiles = 500; static bool Testing => Environment.GetEnvironmentVariable("FINISHBELL_TEST") == "1";

    public sealed class Item { public readonly string Id = Live.NewKey(); public required string Name; public string Path = "", Text = ""; public long Size; public bool Taken; }
    internal sealed class Batch { public required (string Name, long Size, long At)[] Files; public readonly HashSet<int> Started = []; public long Total, Done; public int Ready; public string Last = ""; public readonly string Job = "phone-" + Live.NewKey()[..6]; public DateTime Said; }
    /// <summary>One link, from the moment it is shown until it ends. Touched on the UI thread only.</summary>
    public sealed class Link
    {
        public readonly string Key = Live.NewKey(); public readonly CancellationTokenSource End = new(); public readonly DateTime Started = DateTime.UtcNow; public DateTime Ends; public IPAddress? Phone; public readonly List<Item> Items = []; public int Busy;
        public string Note = ""; public DateTime NoteUntil; public List<(string Name, string Url)> Addresses = []; public int At; public bool[,]? Code; public string Url => Addresses.Count > 0 ? Addresses[At % Addresses.Count].Url : "";
        internal readonly Dictionary<string, Batch> Batches = []; internal TcpListener? Ear;
    }
    public Link? Now { get; private set; }
    readonly ConcurrentDictionary<IPAddress, int> _wrong = []; readonly List<string> _texts = [], _old = []; int _open;

    // ---- on this PC ----

    /// <summary>Shows a link, or goes back to the one that is there. Returns what is wrong, if anything.</summary>
    public string? Start(IEnumerable<string>? files = null, string? text = null)
    {
        if (!set.Send) return "Sending to a phone is off. Switch it on in Settings";
        if (Now == null)
        {
            var l = new Link(); string bad = ""; var where = Testing ? IPAddress.Loopback : IPAddress.Any; // tests never ask for a hole in the firewall
            foreach (int p in new[] { DefaultPort, 0 }) try { var e = new TcpListener(where, p) { ExclusiveAddressUse = true }; e.Start(); l.Ear = e; break; } catch (SocketException e) { bad = e.Message; }
            if (l.Ear == null) { Log.Write("send: " + bad); return "This PC does not let Finishbell listen: " + bad; }
            l.Addresses = Found(((IPEndPoint)l.Ear.LocalEndpoint).Port, l.Key); if (l.Addresses.Count == 0) { l.Ear.Stop(); return "This PC is not on a home network or Wi-Fi"; }
            _wrong.Clear(); l.Code = Qr.Make(l.Url); Now = l; hub.Link = l; Extend(l); _ = Accept(l); Log.Write($"send: link open at {l.Addresses[0].Name}");
        }
        string? no = files == null ? null : Add(files); if (!string.IsNullOrEmpty(text)) AddText(text); hub.Touch(); open("send"); return no;
    }
    public void Stop(string why = "closed")
    {
        if (Now is not { } l) return; Now = null; hub.Link = null; l.End.Cancel(); l.Ear?.Stop(); _old.Add(l.Key); if (_old.Count > 50) _old.RemoveAt(0); foreach (var b in l.Batches.Values) Broke(b, "The link was closed before it was all here"); hub.Untell("sendask", true); Log.Write("send: " + why); hub.Touch();
    }
    void Extend(Link l) => l.Ends = DateTime.UtcNow.AddMinutes(Math.Clamp(set.SendMinutes, 1, 120));
    void Broke(Batch b, string why) { if (b.Said != default && b.Ready < b.Files.Length) hub.Upsert(b.Job, new() { ["detail"] = why, ["state"] = "failed" }); }
    void Tell(string text, Phase p) { if (Now is { } l) { l.Note = text; l.NoteUntil = DateTime.UtcNow.AddSeconds(4); } hub.Say("send", text, p); hub.Touch(); }
    public void Tick()
    {
        if (Now is { Busy: 0 } k) foreach (var (id, b) in k.Batches.Where(x => x.Value.Said != default && DateTime.UtcNow - x.Value.Said > TimeSpan.FromSeconds(Testing ? 3 : 45)).ToList()) { k.Batches.Remove(id); Broke(b, $"Your phone stopped after {b.Ready} of {b.Files.Length}"); } // its page was closed in between
        if (Now is { } l && (!set.Send || l.Busy == 0 && l.Ends < DateTime.UtcNow)) Stop(set.Send ? "the time was up" : "switched off");
    }
    public void NextAddress() { if (Now is { } l && l.Phone == null) { l.At = (l.At + 1) % l.Addresses.Count; l.Code = Qr.Make(l.Url); hub.Touch(); } }

    string? Add(IEnumerable<string> files)
    {
        if (Now is not { } l) return null; int skipped = 0;
        foreach (var f in files)
            try { var i = new FileInfo(f); if (!i.Exists || l.Items.Count >= MaxFiles) { skipped++; continue; } l.Items.RemoveAll(x => x.Path.Equals(i.FullName, StringComparison.OrdinalIgnoreCase)); l.Items.Insert(0, new() { Name = i.Name, Path = i.FullName, Size = i.Length }); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { skipped++; }
        Extend(l); hub.Touch(); return skipped == 0 ? null : "Only files can be sent. Folders were left out";
    }
    void AddText(string t) { if (Now is not { } l) return; if (t.Length > MaxText / 4) { Tell("That text is too long to send", Phase.Failed); return; } l.Items.RemoveAll(x => x.Text == t); l.Items.Insert(0, new() { Name = Hub.Clip(t.ReplaceLineEndings(" ").Trim(), 60)!, Text = t, Size = t.Length }); Extend(l); hub.Touch(); }
    public void AddClipboard()
    {
        var (files, text) = Clip.Get(window()); if (files.Count > 0) { if (Add(files) is { } no) Tell(no, Phase.Failed); } else if (!string.IsNullOrWhiteSpace(text)) AddText(text); else Tell("No text or files on the clipboard", Phase.Failed);
    }
    public void Remove(Item i) { if (Now?.Items.Remove(i) == true) hub.Touch(); }
    /// <summary>Windows' own window for choosing files, on a thread of its own so that the island keeps moving.</summary>
    public void Pick()
    {
        var t = new Thread(() => { var l = Ask(); if (l.Count > 0) hub.Post(() => Start(l)); }) { IsBackground = true }; t.SetApartmentState(ApartmentState.STA); t.Start();
    }

    // ---- where the phone finds it ----

    static List<(string, string)> Found(int port, string key)
    {
        string U(object ip) => $"http://{ip}:{port}/{key}/"; if (Testing) return [("This PC", U("127.0.0.1")), ("Other", U("127.0.0.3"))]; var l = new List<(int Rank, string Name, string Url)>();
        foreach (var n in NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback))
        {
            var p = n.GetIPProperties(); foreach (var ip in p.UnicastAddresses.Select(u => u.Address).Where(i => i.AddressFamily == AddressFamily.InterNetwork && Live.Private(i)))
            {
                bool tail = ip.GetAddressBytes() is [100, ..]; if (!tail && !p.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any))) continue; // virtual switches lead nowhere
                bool air = n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211; l.Add((tail ? 2 : air ? 0 : 1, tail ? "Tailscale" : air ? "Wi-Fi" : "your home network", U(ip)));
            }
        }
        return [.. l.OrderBy(x => x.Rank).Select(x => (x.Name, x.Url))];
    }

    // ---- what the phone asks for ----

    Task<T> Ui<T>(Func<T> f) { var t = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously); hub.Post(() => { try { t.SetResult(f()); } catch (Exception e) { t.SetException(e); } }); return t.Task; }

    async Task Accept(Link l)
    {
        while (!l.End.IsCancellationRequested)
            try { var c = await l.Ear!.AcceptTcpClientAsync(l.End.Token); if (Interlocked.Increment(ref _open) > 24) { Interlocked.Decrement(ref _open); c.Dispose(); continue; } _ = Task.Run(async () => { try { await Serve(l, c); } finally { Interlocked.Decrement(ref _open); } }); }
            catch (Exception e) when (e is ObjectDisposedException or InvalidOperationException or OperationCanceledException) { return; } catch (SocketException) { if (l.End.IsCancellationRequested) return; await Task.Delay(200); }
    }

    /// <summary>A connection whose every read and write has to get somewhere within half a minute, and that dies with its link.</summary>
    sealed class Wire(NetworkStream s, CancellationToken end) : IDisposable
    {
        readonly CancellationTokenSource _c = CancellationTokenSource.CreateLinkedTokenSource(end); byte[] _head = []; int _at;
        CancellationToken Soon(int seconds) { _c.CancelAfter(TimeSpan.FromSeconds(seconds)); return _c.Token; }
        public async Task<string[]?> Head()
        {
            var b = new byte[16384]; int n = 0, e; var t = Soon(10); while ((e = b.AsSpan(0, n).IndexOf("\r\n\r\n"u8)) < 0) { if (n == b.Length) return null; int k = await s.ReadAsync(b.AsMemory(n), t); if (k == 0) return null; n += k; }
            _head = b[(e + 4)..n]; return Encoding.ASCII.GetString(b, 0, e).Split("\r\n");
        }
        public async ValueTask<int> Read(Memory<byte> m)
        {
            if (_at < _head.Length) { int k = Math.Min(m.Length, _head.Length - _at); _head.AsMemory(_at, k).CopyTo(m); _at += k; return k; } return await s.ReadAsync(m, Soon(30));
        }
        public async ValueTask<int> Left(Memory<byte> m) => await s.ReadAsync(m, Soon(2));
        public async Task<byte[]?> Whole(long size, int most) { if (size < 0 || size > most) return null; var b = new byte[size]; int n = 0; while (n < b.Length) { int k = await Read(b.AsMemory(n)); if (k == 0) return null; n += k; } return b; }
        public async Task Write(ReadOnlyMemory<byte> m) => await s.WriteAsync(m, Soon(30));
        public async Task Reply(int code, string type, byte[] b, string more = "")
        {
            await Write(Encoding.ASCII.GetBytes($"HTTP/1.1 {code} {(code == 200 ? "OK" : "No")}\r\nContent-Type: {type}\r\nContent-Length: {b.Length}\r\n{Guard}{more}Connection: close\r\n\r\n")); await Write(b);
        }
        public Task Say(int code, JsonObject o) => Reply(code, "application/json", Encoding.UTF8.GetBytes(o.ToJsonString())); public Task No(int code, string why) => Say(code, new() { ["error"] = why });
        public void Dispose() => _c.Dispose();
    }
    const string Guard = "Cache-Control: no-store\r\nReferrer-Policy: no-referrer\r\nX-Content-Type-Options: nosniff\r\nX-Frame-Options: DENY\r\nContent-Security-Policy: default-src 'none'; img-src 'self'; connect-src 'self'; style-src 'unsafe-inline'; script-src 'unsafe-inline'; base-uri 'none'; form-action 'none'\r\n";

    async Task Serve(Link l, TcpClient c)
    {
        using (c)
        try
        {
            if ((c.Client.RemoteEndPoint as IPEndPoint)?.Address is not { } from || !Live.Private(from) || _wrong.GetValueOrDefault(from) >= 20) return; if (from.IsIPv4MappedToIPv6) from = from.MapToIPv4();
            using var w = new Wire(c.GetStream(), l.End.Token); await Answer(l, w, from);
            // What is still on its way is read and dropped, or the phone would never see why it was refused.
            c.Client.Shutdown(SocketShutdown.Send); var rest = new byte[65536]; for (int i = 0; i < 256 && await w.Left(rest) > 0; i++) { }
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or SocketException or ObjectDisposedException) { }
        catch (Exception e) { Log.Write("send: " + e); }
    }

    async Task Answer(Link l, Wire w, IPAddress from)
    {
        if (await w.Head() is not { } head) return; var first = head[0].Split(' '); if (first.Length < 2) return; string verb = first[0]; var q = first[1].Split('?'); var p = q[0].Split('/');
        if (p.Length < 3 || !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(p[1]), Encoding.ASCII.GetBytes(l.Key))) { if (p.Length > 1 && !await Ui(() => _old.Contains(p[1])) && p[1] is not ("favicon.ico" or "apple-touch-icon.png" or "apple-touch-icon-precomposed.png")) _wrong.AddOrUpdate(from, 1, (_, n) => n + 1); await w.Reply(404, "text/plain", "This link has ended."u8.ToArray()); return; }
        // The first phone that opens the link keeps it.
        if (!await Ui(() => { if (l.Phone == null) { l.Phone = from; Extend(l); Log.Write("send: a phone opened the link"); hub.Touch(); } return l.Phone.Equals(from); })) { await w.Reply(403, "text/plain", "Another phone already uses this link. Ask for a new one at the PC."u8.ToArray()); return; }
        long size = head.Select(h => h.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase) && long.TryParse(h[15..].Trim(), out long n) ? n : -1).Max();
        switch (verb, p[2])
        {
            case ("GET", ""): using (var m = new MemoryStream()) { using var html = typeof(Send).Assembly.GetManifestResourceStream("send.html")!; html.CopyTo(m); await w.Reply(200, "text/html; charset=utf-8", m.ToArray()); } break;
            case ("GET", "now"): await w.Say(200, await Ui(() => new JsonObject { ["pc"] = Environment.MachineName, ["left"] = Math.Max(0, Math.Round((l.Ends - DateTime.UtcNow).TotalSeconds)), ["items"] = new JsonArray([.. l.Items.Select(i => (JsonNode)new JsonObject { ["id"] = i.Id, ["name"] = i.Name, ["size"] = i.Size, ["text"] = i.Text.Length > 0 ? i.Text : null, ["pic"] = Picture(i) != null })]) })); break;
            case ("GET", "get") when p.Length > 3: await Give(l, w, p[3], q.Length > 1 && q[1] == "show"); break;
            case ("POST", "text"):
                if (await w.Whole(size, MaxText) is not { } tb) { await w.No(413, "That text is too long"); break; }
                string t = Encoding.UTF8.GetString(tb).Trim(); if (t.Length > 0) await Ui(() => { Extend(l); Said(t); return 0; }); await w.Say(200, []); break;
            case ("POST", "batch"): await Begin(l, w, await w.Whole(size, 256 << 10)); break;
            case ("POST", "put") when p.Length > 4 && int.TryParse(p[4], out int at): await Take(l, w, p[3], at, size); break;
            default: await w.Reply(404, "text/plain", []); break;
        }
    }

    // ---- from the PC to the phone ----

    /// <summary>Only these are ever shown in the page itself; everything else can only be saved.</summary>
    static string? Picture(Item i) => i.Size > 40 << 20 ? null : Path.GetExtension(i.Path).ToLowerInvariant() switch { ".jpg" or ".jpeg" => "image/jpeg", ".png" => "image/png", ".gif" => "image/gif", ".webp" => "image/webp", _ => null };

    async Task Give(Link l, Wire w, string id, bool show)
    {
        var i = await Ui(() => l.Items.FirstOrDefault(x => x.Id == id && x.Path.Length > 0)); if (i == null || show && Picture(i) == null) { await w.No(404, "That file is no longer offered"); return; }
        FileStream f; try { f = new(i.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 17, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { await w.No(404, "The PC can no longer read that file"); return; }
        string job = "phone-" + id[..6]; bool told = false; var said = DateTime.UtcNow;
        using (f)
        {
            long size = f.Length, done = 0; await Ui(() => { l.Busy++; return 0; });
            try
            {
                await w.Write(Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: {(show ? Picture(i) : "application/octet-stream")}\r\nContent-Length: {size}\r\nContent-Disposition: {(show ? "inline" : "attachment")}; filename*=UTF-8''{Uri.EscapeDataString(i.Name)}\r\n{Guard}Connection: close\r\n\r\n"));
                var b = new byte[1 << 17]; while (done < size) { int k = await f.ReadAsync(b.AsMemory(0, (int)Math.Min(b.Length, size - done)), l.End.Token); if (k == 0) throw new IOException("the file became shorter"); await w.Write(b.AsMemory(0, k)); done += k; if (!show && DateTime.UtcNow - said > TimeSpan.FromMilliseconds(told ? 200 : 700)) { told = true; said = DateTime.UtcNow; double at = Math.Min(.99, done / (double)size); hub.Post(() => hub.Upsert(job, new() { ["title"] = i.Name, ["detail"] = "To your phone", ["icon"] = "phone", ["progress"] = at })); } }
                if (!show) hub.Post(() => { i.Taken = true; if (told) hub.Upsert(job, new() { ["title"] = $"{i.Name} is on your phone", ["state"] = "done" }); else Tell($"{i.Name} is on your phone", Phase.Done); hub.Touch(); });
            }
            catch (Exception) when (told) { hub.Post(() => hub.Upsert(job, new() { ["title"] = i.Name, ["detail"] = "It stopped before it was all there", ["state"] = "failed" })); throw; }
            finally { hub.Post(() => { l.Busy--; Extend(l); }); }
        }
    }

    // ---- from the phone to the PC ----

    /// <summary>What was written or pasted on the phone. It waits on a card: nothing is opened or put on the clipboard by itself.</summary>
    void Said(string t)
    {
        if (hub.Notices.All(n => n.Key != "sendtext")) _texts.Clear(); _texts.Remove(t); _texts.Insert(0, t); if (_texts.Count > 6) _texts.RemoveAt(6);
        var n = new Notice { Key = "sendtext", Title = "From your phone", Icon = "\uE8EA", Priority = 76 };
        foreach (var x in _texts) { bool link = Hub.Web(x); n.Rows.Add(new("t" + n.Rows.Count, Hub.Clip(x.ReplaceLineEndings(" "), 200)!, link ? "Opens in your browser" : x.Length > 60 ? $"{x.Length} characters" : "", link ? "Open" : "Copy", () => { if (link) Win.ShellExecuteW(0, null, x, null, null, 1); else { Clip.Set(window(), x); hub.Say("note:sendtext", "Copied. Paste it anywhere", Phase.Done); } })); }
        hub.Tell(n, false); hub.Say("note:sendtext", Hub.Clip(t.ReplaceLineEndings(" "), 60)!, Phase.Done);
    }

    async Task Begin(Link l, Wire w, byte[]? body)
    {
        (string, long, long)[]? files = null; try { if (body != null && JsonNode.Parse(body) is JsonArray { Count: > 0 and <= MaxFiles } a) files = [.. a.Select(x => (Clean(Hub.Str(x, "name") ?? ""), (long)Math.Clamp(Hub.Num(x, "size") ?? -1, -1, 1e15), (long)Math.Clamp(Hub.Num(x, "at") ?? 0, 0, 4e12)))]; } catch (JsonException) { }
        if (files == null || files.Any(f => f.Item2 < 0)) { await w.No(400, $"That did not work. Up to {MaxFiles} files go at once"); return; }
        var b = new Batch { Files = files, Total = files.Sum(f => f.Item2) }; string folder = Folder();
        try { Directory.CreateDirectory(folder); if (new DriveInfo(Path.GetPathRoot(Path.GetFullPath(folder))!).AvailableFreeSpace - (200L << 20) < b.Total) { await w.No(507, "There is not enough room on the PC"); return; } } catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { Log.Write("send: " + e.Message); await w.No(507, "The PC cannot save to its folder for files from your phone"); return; }
        if (set.SendAsk)
        {
            var yes = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            await Ui(() =>
            {
                hub.Untell("sendask", true); string what = files.Length == 1 ? "a file" : $"{files.Length} files"; var n = new Notice { Key = "sendask", Title = $"Your phone wants to send {what}", Icon = "\uE8EA", Priority = 95, Dismiss = "Decline", Gone = () => yes.TrySetResult(false) };
                foreach (var f in files.Take(files.Length > 4 ? 3 : 4)) n.Rows.Add(new("f" + n.Rows.Count, f.Item1, Size(f.Item2))); if (files.Length > 4) n.Rows.Add(new("rest", $"And {files.Length - 3} more", $"{Size(b.Total)} in all"));
                n.Rows.Add(new("yes", files.Length == 1 ? "Save it" : "Save them", "In " + Path.GetFileName(folder.TrimEnd('\\')), "Accept", () => { hub.Untell("sendask"); yes.TrySetResult(true); })); hub.Tell(n); open("note:sendask"); return 0;
            });
            using var late = l.End.Token.Register(() => yes.TrySetResult(false)); bool ok = await Task.WhenAny(yes.Task, Task.Delay(50_000)) == yes.Task && yes.Task.Result; if (!ok) { await Ui(() => { hub.Untell("sendask"); return 0; }); await w.No(403, "The PC said no, or nobody answered"); return; }
        }
        string id = Live.NewKey(); await Ui(() => { l.Batches[id] = b; Extend(l); return 0; }); await w.Say(200, new() { ["id"] = id });
    }

    async Task Take(Link l, Wire w, string id, int at, long size)
    {
        // Only what was announced, once, and in the size that was announced.
        var b = await Ui(() => l.Batches.GetValueOrDefault(id) is { } x && at >= 0 && at < x.Files.Length && x.Files[at].Size == size && x.Started.Add(at) ? x : null); if (b == null) { await w.No(409, "That file was not announced, or it is already here"); return; }
        var f = b.Files[at]; string folder = Folder(f.Name), part = Path.Combine(folder, $"~{Live.NewKey()[..8]}.finishbell"); long got = 0; await Ui(() => { l.Busy++; return 0; }); string what = b.Files.Length == 1 ? f.Name : $"{b.Files.Length} files from your phone";
        void Show(bool now) { if (!now && DateTime.UtcNow - b.Said < TimeSpan.FromMilliseconds(200)) return; b.Said = DateTime.UtcNow; double p = b.Total == 0 ? 0 : Math.Min(.99, b.Done / (double)b.Total); hub.Post(() => hub.Upsert(b.Job, new() { ["title"] = what, ["detail"] = b.Files.Length == 1 ? "From your phone" : f.Name, ["icon"] = "phone", ["progress"] = p })); }
        try
        {
            Show(true);
            using (var o = new FileStream(part, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 17, true))
            {
                var m = new byte[1 << 17]; while (got < size) { int k = await w.Read(m.AsMemory(0, (int)Math.Min(m.Length, size - got))); if (k == 0) throw new IOException("the phone went away"); await o.WriteAsync(m.AsMemory(0, k), l.End.Token); got += k; Interlocked.Add(ref b.Done, k); Show(false); }
            }
            string to = Put(part, folder, f.Name);
            // The same mark a browser leaves, so Windows is as careful with it as with any download.
            try { File.WriteAllText(to + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\n"); } catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException) { }
            if (f.At > 0) try { File.SetLastWriteTimeUtc(to, DateTimeOffset.FromUnixTimeMilliseconds(f.At).UtcDateTime); } catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { }
            await Ui(() =>
            {
                b.Ready++; b.Last = to; if (set.Shelf) shelf.Put(to); if (b.Ready < b.Files.Length) return 0;
                hub.Upsert(b.Job, new() { ["title"] = b.Files.Length == 1 ? Path.GetFileName(to) : what, ["detail"] = "", ["note"] = "From your phone", ["open"] = to, ["state"] = "done" }); l.Batches.Remove(id); Reveal(to); return 0;
            });
            await w.Say(200, []);
        }
        catch (Exception e)
        {
            try { File.Delete(part); } catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
            Interlocked.Add(ref b.Done, -got); hub.Post(() => { b.Started.Remove(at); hub.Upsert(b.Job, new() { ["title"] = what, ["detail"] = l.End.IsCancellationRequested ? "The link was closed before it was all here" : e is IOException or OperationCanceledException ? "It stopped before it was all here" : e.Message, ["state"] = "failed" }); });
            if (e is UnauthorizedAccessException) { await w.No(507, "The PC cannot save to its folder for files from your phone"); return; } throw;
        }
        finally { hub.Post(() => { l.Busy--; Extend(l); }); }
    }

    /// <summary>Gives the finished file its name, or the next free one: nothing that is already there is ever replaced.</summary>
    static string Put(string part, string folder, string name)
    {
        string stem = Path.GetFileNameWithoutExtension(name), ext = Path.GetExtension(name); for (int i = 1; ; i++) { string to = Path.Combine(folder, i == 1 ? name : $"{stem} ({i}){ext}"); if (File.Exists(to) || Directory.Exists(to)) continue; try { File.Move(part, to, false); return to; } catch (IOException) when (i < 10_000 && File.Exists(to)) { } }
    }

    /// <summary>A name from outside may only ever be a name: no folders, nothing Windows treats specially, nothing that hides the real ending.</summary>
    internal static string Clean(string s)
    {
        s = s[(s.LastIndexOfAny(['/', '\\']) + 1)..]; var b = new StringBuilder(); foreach (char c in s) if (!char.IsControl(c) && !(char.GetUnicodeCategory(c) is System.Globalization.UnicodeCategory.Format && c != '\u200D')) b.Append("<>:\"|?*".Contains(c) ? '_' : c); s = b.ToString().Trim().TrimEnd('.', ' '); if (s.Length == 0) s = "file";
        string stem = s.Split('.')[0].TrimEnd().ToUpperInvariant(); if (stem is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$" || stem.Length == 4 && stem[..3] is "COM" or "LPT" && (char.IsDigit(stem[3]) || stem[3] is '¹' or '²' or '³')) s = "_" + s;
        if (s.Length > 120) { string e = Path.GetExtension(s); if (e.Length > 20) e = ""; int cut = 120 - e.Length; if (char.IsHighSurrogate(s[cut - 1])) cut--; s = s[..cut].TrimEnd('.', ' ') + e; } return s;
    }
    static readonly HashSet<string> Films = new(StringComparer.OrdinalIgnoreCase) { ".mp4", ".mov", ".m4v", ".mkv", ".webm", ".avi", ".3gp", ".hevc", ".mts" };
    public string Folder(string name) { if (set.SendPhotos.Length == 0 || !FileList.IsPicture(name) && !Films.Contains(Path.GetExtension(name))) return Folder(); Directory.CreateDirectory(set.SendPhotos); return set.SendPhotos; }
    /// <summary>Shows what arrived, when that is switched on.</summary>
    void Reveal(string file) { if (!set.SendOpen) return; Log.Write("shows " + file); if (Environment.GetEnvironmentVariable("FINISHBELL_TEST") != "1") System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"/select,\"{file}\"")); }
    public string Folder() => set.SendFolder.Length > 0 ? set.SendFolder : Path.Combine(Watch.Downloads(), App.Name);
    public static string Size(long b) => b >= 1L << 30 ? $"{b / (double)(1L << 30):0.0} GB" : b >= 1 << 20 ? $"{b >> 20} MB" : $"{Math.Max(b > 0 ? 1 : 0, b >> 10)} KB";

    // ---- small print ----

    static List<string> Ask()
    {
        const int room = 1 << 16; nint b = Marshal.AllocHGlobal(room * 2), t = Marshal.StringToHGlobalUni("Send to your phone"), filter = Marshal.StringToHGlobalUni("All files\0*.*\0\0"); Marshal.WriteInt16(b, 0);
        try
        {
            var o = new OPENFILENAME { Size = Marshal.SizeOf<OPENFILENAME>(), Filter = filter, File = b, MaxFile = room, Title = t, Flags = 0x200 | 0x80000 | 0x1000 | 0x800 | 0x8 | 0x4 }; // several, Explorer's look, must exist, leave the current folder alone
            if (!GetOpenFileNameW(ref o)) return []; var l = (Marshal.PtrToStringUni(b, room) ?? "").Split("\0\0")[0].Split('\0'); return l.Length == 1 ? [l[0]] : [.. l.Skip(1).Select(f => Path.Combine(l[0], f))];
        }
        finally { Marshal.FreeHGlobal(b); Marshal.FreeHGlobal(t); Marshal.FreeHGlobal(filter); }
    }
    [StructLayout(LayoutKind.Sequential)] struct OPENFILENAME { public int Size; public nint Owner, Instance, Filter, CustomFilter; public int MaxCustFilter, FilterIndex; public nint File; public int MaxFile; public nint FileTitle; public int MaxFileTitle; public nint InitialDir, Title; public int Flags; public short FileOffset, FileExtension; public nint DefExt, CustData, Hook, TemplateName, Reserved; public int Reserved2, FlagsEx; }
    [DllImport("comdlg32.dll", CharSet = CharSet.Unicode)] static extern bool GetOpenFileNameW(ref OPENFILENAME o);
}
