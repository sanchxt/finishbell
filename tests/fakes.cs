// Stand-ins, told apart by the name they are built under. gh: prints the answer the test left beside it. ollama: fetches a "model" in 16
// pieces at once, as the real one does, and keeps the true percentage in a file. usage: ollama.exe blobs truth-file. Anything else: a video
// editor that writes a growing file and holds it open. usage: <editor>.exe file seconds [cancel]
using System; using System.IO; using System.Threading;
static class Fake
{
    static int Main(string[] a)
    {
        string me = typeof(Fake).Assembly.Location, dir = Path.GetDirectoryName(me);
        if (Path.GetFileNameWithoutExtension(me) == "gh")
        {
            File.AppendAllText(Path.Combine(dir, "gh.log"), string.Join(" ", a).Replace("\n", " ") + "\n"); if (a[0] == "auth") return File.Exists(Path.Combine(dir, "signedin")) ? 0 : 1;
            Console.Write(File.ReadAllText(Path.Combine(dir, "gh.json"))); return 0;
        }
        if (Path.GetFileNameWithoutExtension(me) == "ollama")
        {
            string f0 = Path.Combine(a[0], "sha256-abc123"), f = f0 + "-partial"; const int P = 16, S = 20 << 20; long done = 0; var buf = new byte[32768]; new Random(1).NextBytes(buf);
            using (var o = File.Create(f)) { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("fsutil", "sparse setflag \"" + f + "\"") { UseShellExecute = false, CreateNoWindow = true }).WaitForExit(); o.SetLength((long)P * S); }
            var ts = new Thread[P];
            for (int i = 0; i < P; i++)
            {
                int n = i; Action<long> note = c => File.WriteAllText(f + "-" + n, "{\"N\":" + n + ",\"Offset\":" + (long)n * S + ",\"Size\":" + S + ",\"Completed\":" + c + "}"); note(0);
                ts[i] = new Thread(() => { using (var o = new FileStream(f, FileMode.Open, FileAccess.Write, FileShare.ReadWrite)) { o.Position = (long)n * S; for (int d = 0; d < S; d += buf.Length) { o.Write(buf, 0, buf.Length); Interlocked.Add(ref done, buf.Length); if (d % (1 << 20) == 0) Thread.Sleep(900 + n * 20); } } note(S); });
            }
            foreach (var t in ts) t.Start(); while (Interlocked.Read(ref done) < (long)P * S) { try { File.WriteAllText(a[1], (done / (double)((long)P * S)).ToString(System.Globalization.CultureInfo.InvariantCulture)); } catch (IOException) { } Thread.Sleep(200); }
            foreach (var t in ts) t.Join(); for (int i = 0; i < P; i++) File.Delete(f + "-" + i); File.Delete(f0); File.Move(f, f0); return 0;
        }
        using (var f = new FileStream(a[0], FileMode.Create, FileAccess.Write, FileShare.Read)) for (int i = 0; i < int.Parse(a[1]) * 2; i++) { f.Write(new byte[1 << 20], 0, 1 << 20); f.Flush(); Thread.Sleep(500); }
        if (a.Length > 2) File.Delete(a[0]); return 0;
    }
}
