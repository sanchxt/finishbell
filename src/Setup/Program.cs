using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace FinishbellSetup
{
    /// <summary>Installs for the current user only: no administrator prompt, no services, nothing outside the user's profile.</summary>
    static class Program
    {
        [STAThread]
        static int Main(string[] a)
        {
            string dir = Given(a, "/dir=") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Finishbell");
            if (a.Contains("/update", StringComparer.OrdinalIgnoreCase)) return Update(Path.GetFullPath(dir), Given(a, "/result="));
            if (a.Contains("/silent", StringComparer.OrdinalIgnoreCase)) { try { Installer.Run(Path.GetFullPath(dir), _ => { }); return 0; } catch (Exception e) { Console.Error.WriteLine(e.Message); return 1; } }
            Application.EnableVisualStyles(); Application.Run(new Window(Path.GetFullPath(dir))); return 0;
        }
        static string Given(string[] a, string name) => a.Where(x => x.StartsWith(name, StringComparison.OrdinalIgnoreCase)).Select(x => x.Substring(name.Length).Trim('"')).FirstOrDefault();

        /// <summary>Started by a running Finishbell. Whatever happens, some copy is running again at the end, and it can read what came of this.</summary>
        static int Update(string dir, string result)
        {
            string said = "ok"; try { Installer.Run(dir, _ => { }, true); } catch (Exception e) { said = "failed\r\n" + e.Message; }
            try { if (result != null) File.WriteAllText(result, said); } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
            // If the old copy never closed, this second one notices and leaves.
            try { using (Process.Start(new ProcessStartInfo(Path.Combine(dir, "Finishbell.exe")) { UseShellExecute = false, WorkingDirectory = dir })) { } } catch (System.ComponentModel.Win32Exception) { return 2; }
            return said == "ok" ? 0 : 1;
        }
    }

    static class Installer
    {
        public const string Key = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Finishbell", Marker = "installed.txt";

        /// <summary>
        /// Everything is unpacked next to the old files first, while the old copy still runs. Only then does it close and the files change places,
        /// and if that goes wrong half way they change back.
        /// </summary>
        public static void Run(string dir, Action<double> progress, bool update = false)
        {
            string marker = Path.Combine(dir, Marker), exe = Path.Combine(dir, "Finishbell.exe"), fresh = Path.Combine(dir, ".update"); bool had = File.Exists(marker);
            if (Directory.Exists(dir) && !had && Directory.EnumerateFileSystemEntries(dir).Any(x => x != fresh)) throw new IOException(dir + " already holds other files, so nothing was installed there.");
            if (update && !had) throw new IOException("There is nothing to update in " + dir + ".");
            Directory.CreateDirectory(dir); if (Directory.Exists(fresh)) Directory.Delete(fresh, true);

            var before = had ? File.ReadAllLines(marker) : new string[0]; var now = new List<string>(); long size = 0;
            try
            {
                using (var s = typeof(Program).Assembly.GetManifestResourceStream("app.zip")) using (var z = new ZipArchive(s))
                {
                    long total = z.Entries.Sum(e => e.Length), done = 0; var buf = new byte[1 << 17];
                    foreach (var e in z.Entries.Where(e => e.Name.Length > 0))
                    {
                        string rel = e.FullName.Replace('/', '\\'), to = Path.GetFullPath(Path.Combine(fresh, rel)); if (!to.StartsWith(fresh + "\\", StringComparison.OrdinalIgnoreCase)) throw new IOException("bad archive");
                        Directory.CreateDirectory(Path.GetDirectoryName(to));
                        using (var i = e.Open()) using (var o = File.Create(to)) { int n; while ((n = i.Read(buf, 0, buf.Length)) > 0) { o.Write(buf, 0, n); done += n; progress((double)done / total); } }
                        now.Add(rel); size += e.Length;
                    }
                }
                if (File.Exists(exe)) { try { using (var p = Process.Start(new ProcessStartInfo(exe, "--quit") { UseShellExecute = false })) p.WaitForExit(20000); } catch (System.ComponentModel.Win32Exception) { } }
                Swap(dir, fresh, now);
            }
            finally { try { Directory.Delete(fresh, true); } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { } }
            File.WriteAllLines(marker, now);
            foreach (var old in before.Except(now, StringComparer.OrdinalIgnoreCase).Select(x => Path.Combine(dir, x)).Concat(Directory.GetFiles(dir, "*.replaced-*", SearchOption.AllDirectories))) Delete(old);

            if (update)
            {
                // Someone who removed the shortcut or the PATH entry meant it. Only the version in Windows' list of apps has to follow.
                using (var k = Registry.CurrentUser.OpenSubKey(Key, true)) if (k != null && dir.Equals(k.GetValue("InstallLocation") as string, StringComparison.OrdinalIgnoreCase)) { k.SetValue("DisplayVersion", typeof(Program).Assembly.GetName().Version.ToString(3)); k.SetValue("EstimatedSize", (int)(size / 1024)); }
                return;
            }

            string link = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Finishbell.lnk");
            dynamic sh = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")); dynamic l = sh.CreateShortcut(link); l.TargetPath = exe; l.WorkingDirectory = dir; l.Description = "See what you are waiting on"; l.Save();

            using (var k = Registry.CurrentUser.CreateSubKey("Environment"))
            {
                string bin = Path.Combine(dir, "bin"), path = k.GetValue("Path", "", RegistryValueOptions.DoNotExpandEnvironmentNames) as string ?? "";
                if (!path.Split(';').Any(x => x.TrimEnd('\\').Equals(bin, StringComparison.OrdinalIgnoreCase)))
                { k.SetValue("Path", path.Length == 0 ? bin : path.TrimEnd(';') + ";" + bin, RegistryValueKind.ExpandString); IntPtr r; SendMessageTimeout((IntPtr)0xFFFF, 0x1A, IntPtr.Zero, "Environment", 2, 2000, out r); }
            }
            using (var k = Registry.CurrentUser.CreateSubKey(Key))
            {
                k.SetValue("DisplayName", "Finishbell"); k.SetValue("DisplayIcon", exe); k.SetValue("DisplayVersion", typeof(Program).Assembly.GetName().Version.ToString(3)); k.SetValue("InstallLocation", dir); k.SetValue("Publisher", "Finishbell");
                k.SetValue("UninstallString", "\"" + exe + "\" --uninstall"); k.SetValue("QuietUninstallString", "\"" + exe + "\" --uninstall --silent"); k.SetValue("EstimatedSize", (int)(size / 1024)); k.SetValue("NoModify", 1); k.SetValue("NoRepair", 1);
            }
        }

        static void Delete(string f) { try { File.Delete(f); } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { } }

        /// <summary>A running program cannot be overwritten, but it can step aside: a helper may still be waiting on an agent.</summary>
        static void Swap(string dir, string fresh, List<string> files)
        {
            string aside = ".replaced-" + DateTime.Now.Ticks; var moved = new Stack<string>();
            try
            {
                foreach (var rel in files)
                {
                    string to = Path.Combine(dir, rel); Directory.CreateDirectory(Path.GetDirectoryName(to)); if (File.Exists(to)) Move(to, to + aside);
                    moved.Push(to); Move(Path.Combine(fresh, rel), to);
                }
            }
            catch
            {
                foreach (var to in moved) try { if (File.Exists(to)) File.Delete(to); if (File.Exists(to + aside)) Move(to + aside, to); } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
                throw;
            }
        }
        /// <summary>A virus scanner may be reading the file just now, so it gets a few tries.</summary>
        static void Move(string from, string to)
        {
            for (int n = 0; ; n++) try { File.Move(from, to); return; } catch (Exception e) when (n < 20 && (e is IOException || e is UnauthorizedAccessException)) { Thread.Sleep(100); }
        }
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr SendMessageTimeout(IntPtr h, uint m, IntPtr w, string l, uint f, uint t, out IntPtr r);
    }

    /// <summary>One small dark window whose button is the island: press it and it becomes the progress bar.</summary>
    sealed class Window : Form
    {
        readonly string _dir; readonly System.Windows.Forms.Timer _t = new System.Windows.Forms.Timer { Interval = 8 }; readonly Stopwatch _w = Stopwatch.StartNew(); double _last;
        double _goal, _p, _wide, _wideV, _press; bool _busy, _done, _hover, _hoverX; string _error; float _k = 1;
        static readonly Color Back = Color.FromArgb(13, 13, 14), Ink = Color.FromArgb(245, 245, 247), Soft = Color.FromArgb(152, 152, 159);

        public Window(string dir)
        {
            _dir = dir; Text = "Finishbell Setup"; FormBorderStyle = FormBorderStyle.None; StartPosition = FormStartPosition.CenterScreen; BackColor = Back; DoubleBuffered = true; Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); KeyPreview = true;
            using (var g = CreateGraphics()) _k = g.DpiX / 96f; ClientSize = new Size((int)(460 * _k), (int)(300 * _k));
            int round = 2; DwmSetWindowAttribute(Handle, 33, ref round, 4); int dark = 1; DwmSetWindowAttribute(Handle, 20, ref dark, 4);
            _t.Tick += (s, e) => Step(); _t.Start();
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape && !_busy) Close(); if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space) Go(); };
        }
        [DllImport("dwmapi")] static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int n);
        [DllImport("user32")] static extern bool ReleaseCapture(); [DllImport("user32")] static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, IntPtr l);

        RectangleF Pill { get { float w = (float)(150 + _wide * 170 - _press * 6), h = 46; return new RectangleF(230 - w / 2, 206, w, h); } }
        static RectangleF X => new RectangleF(418, 10, 32, 32);

        void Step()
        {
            double t = _w.Elapsed.TotalSeconds, dt = Math.Min(.03, t - _last); _last = t; double goal = _busy ? 1 : 0;
            _wideV += ((goal - _wide) * 190 - _wideV * 21) * dt; _wide += _wideV * dt; _p += (_goal - _p) * Math.Min(1, dt * 9); _press *= Math.Exp(-dt * 14);
            if (_busy && _goal >= 1 && _p > .995) { _busy = false; _done = true; } Invalidate();
        }

        void Go()
        {
            if (_busy) return; _press = 1; if (_done) { Process.Start(new ProcessStartInfo(Path.Combine(_dir, "Finishbell.exe")) { UseShellExecute = false, WorkingDirectory = _dir }); Close(); return; }
            _busy = true; _error = null; _goal = _p = 0;
            new Thread(() => { try { Installer.Run(_dir, v => _goal = v * .97); _goal = 1; } catch (Exception e) { BeginInvoke((Action)(() => { _error = e.Message; _busy = false; _goal = _p = 0; })); } }) { IsBackground = true }.Start();
        }

        PointF At(MouseEventArgs e) => new PointF(e.X / _k, e.Y / _k);
        protected override void OnMouseMove(MouseEventArgs e) { _hover = Pill.Contains(At(e)); _hoverX = X.Contains(At(e)); }
        protected override void OnMouseDown(MouseEventArgs e) { if (e.Button != MouseButtons.Left) return; if (Pill.Contains(At(e))) Go(); else if (X.Contains(At(e))) { if (!_busy) Close(); } else { ReleaseCapture(); SendMessage(Handle, 0xA1, (IntPtr)2, IntPtr.Zero); } }

        static GraphicsPath Round(RectangleF r, float d) { d = Math.Min(d, Math.Min(r.Width, r.Height)); var p = new GraphicsPath(); p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90); p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90); p.CloseFigure(); return p; }
        static Font F(string face, float px, FontStyle st = FontStyle.Regular) => new Font(face, px, st, GraphicsUnit.Pixel);

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.ScaleTransform(_k, _k); g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.AntiAlias; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            using (var mid = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center }) using (var ink = new SolidBrush(Ink)) using (var soft = new SolidBrush(Soft)) using (var dark = new SolidBrush(Back))
            using (var big = F("Segoe UI Variable Display Semib", 32)) using (var txt = F("Segoe UI Variable Text", 14.5f)) using (var btn = F("Segoe UI Variable Text Semibold", 15))
            {
                using (var pen = new Pen(_hoverX ? Ink : Soft, 1.4f)) { g.DrawLine(pen, 429, 21, 439, 31); g.DrawLine(pen, 439, 21, 429, 31); }
                g.DrawString(_done ? "Ready." : "Finishbell", big, ink, new RectangleF(0, 62, 460, 46), mid);
                g.DrawString(_error ?? (_done ? "It lives at the top of your screen." : _busy ? "Installing" : "See what you’re waiting on.\nInstalls just for you. No administrator rights needed."), txt, soft, new RectangleF(40, 112, 380, 60), mid);
                var r = Pill;
                if (_wide > .02) { float h = (float)(46 - 38 * Math.Min(1, _wide)); r = new RectangleF(r.X, r.Y + (46 - h) / 2, r.Width, h); }
                bool bar = _wide > .5;
                using (var p = Round(r, 46)) using (var b = new SolidBrush(bar ? Color.FromArgb(44, 44, 47) : _hover ? Color.White : Ink)) g.FillPath(b, p);
                if (bar) { var f = r; f.Width = Math.Max(f.Height, (float)(r.Width * _p)); using (var p = Round(f, 46)) g.FillPath(ink, p); }
                else if (_wide < .25) g.DrawString(_done ? "Open it" : _error != null ? "Try again" : "Install", btn, dark, r, mid);
            }
        }
    }
}
