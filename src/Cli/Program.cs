using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

static class Program
{
    public static readonly string Home = Environment.GetEnvironmentVariable("FINISHBELL_HOME") is string h && h.Length > 0 ? h : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Finishbell");
    /// <summary>The app may keep its things in another folder, and leaves a note where.</summary>
    public static string Data { get { try { string f = Path.Combine(Home, "data-folder.txt"); if (File.Exists(f) && File.ReadAllText(f).Trim() is string d && Directory.Exists(d)) return d; } catch { } return Home; } }

    static int Main(string[] a)
    {
        try
        {
            // Hooks must be invisible: whatever goes wrong here, the agent carries on as if we were not installed.
            if (a.Length >= 2 && a[0] == "hook") { try { Hook(a[1], a.Length > 2 ? a[2] : ""); } catch { } return 0; }
            // Started by a browser for our extension: Chrome names the extension, Firefox the file that lists us.
            if (a.Length >= 1 && (a[0].StartsWith("chrome-extension://", StringComparison.Ordinal) || a.Length >= 2 && a[1] == "extension@finishbell.local")) return Browser.Serve();
            if (a.Length == 0) { if (Console.IsInputRedirected) return 0; Help(); return 0; }
            switch (a[0].ToLowerInvariant())
            {
                case "help": case "-h": case "--help": case "/?": Help(); return 0;
                case "timer": return Timer(a);
                case "post": case "done": case "fail": return PostCmd(a);
                case "open": return Say(Send("POST", "/v1/open", "{}", 3000));
                case "check": return Say(Send("POST", "/v1/check", "{}", 3000));
                case "awake": return Awake(a);
                case "status": return Say(Send("GET", "/v1/ping", null, 3000));
                case "run": return Run(true);
                case "shell": return Shell.Follow(a.Length > 1 ? a[1] : "");
                case "scene": return Scene(a);
                default: return Run(false);
            }
        }
        catch (Exception e) { Console.Error.WriteLine("finishbell: " + e.Message); return 1; }
    }

    static int Awake(string[] a)
    {
        string t = a.Length > 1 ? a[1].ToLowerInvariant() : "on"; double hours = 0; var m = Regex.Match(t, @"^(\d+(?:\.\d+)?)(h|m)?$");
        if (t == "on") hours = 1000; else if (m.Success) hours = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) / (m.Groups[2].Value == "m" ? 60 : 1); else if (t != "off") { Console.Error.WriteLine("finishbell: use 4h, 90m, on or off"); return 2; }
        return Say(Send("POST", "/v1/awake", "{\"hours\":" + hours.ToString("0.###", CultureInfo.InvariantCulture) + "}", 3000));
    }

    static void Help()
    {
        Console.WriteLine(@"
  Put anything you are waiting on into the island.

    finishbell <command>                 run it and show its progress
    finishbell run --title ""Trailer"" <command>
    finishbell run --then sleep <command>
                                        when it is done: open, sleep, shutdown or ""scene:Name""
    finishbell timer 10m [name]          start a timer (90s, 10m, 1h30m)

  Before you leave:

    finishbell check                     will everything get done? battery, updates, disk
    finishbell awake 4h                  keep the PC awake; also 90m, on, off

  Scenes, the windows you have open and where they are:

    finishbell scene save <name>         also: open <name>, close, list

  From your own scripts:

    finishbell post <id> --title ""Export"" --progress 0.4 --detail ""Scene 3""
    finishbell done <id>
    finishbell fail <id> --detail ""Out of disk space""

  The command's output, exit code and Ctrl+C work exactly as without it.
  If Finishbell is not running, the command simply runs.
");
    }

    // ---- talking to the island ----

    public static string Send(string method, string path, string body, int timeout)
    {
        string info; try { info = File.ReadAllText(Path.Combine(Home, "api.json")); } catch { return null; }
        string token = Between(info, "\"token\":\"", "\""); int port, pid;
        // Closed for now: say so at once, because some agents wait for their hooks.
        if (int.TryParse(Digits(info, "\"pid\":"), out pid)) try { Process.GetProcessById(pid).Dispose(); } catch (ArgumentException) { return null; }
        if (token == null || !int.TryParse(Digits(info, "\"port\":"), out port)) return null;
        try
        {
            using (var c = new TcpClient(AddressFamily.InterNetwork))
            {
                var ar = c.BeginConnect("127.0.0.1", port, null, null); if (!ar.AsyncWaitHandle.WaitOne(700)) return null; c.EndConnect(ar);
                c.NoDelay = true; var s = c.GetStream(); s.ReadTimeout = timeout; byte[] b = body == null ? new byte[0] : Encoding.UTF8.GetBytes(body);
                byte[] head = Encoding.ASCII.GetBytes(method + " " + path + " HTTP/1.1\r\nHost: 127.0.0.1\r\nAuthorization: Bearer " + token + "\r\nContent-Type: application/json\r\nContent-Length: " + b.Length + "\r\n\r\n");
                s.Write(head, 0, head.Length); s.Write(b, 0, b.Length);
                var ms = new MemoryStream(); var buf = new byte[8192]; int n; while ((n = s.Read(buf, 0, buf.Length)) > 0) ms.Write(buf, 0, n);
                string r = Encoding.UTF8.GetString(ms.ToArray()); int i = r.IndexOf("\r\n\r\n", StringComparison.Ordinal);
                return i > 0 && r.StartsWith("HTTP/1.1 2", StringComparison.Ordinal) ? r.Substring(i + 4) : null;
            }
        }
        catch (IOException) { return null; }
        catch (SocketException) { return null; }
    }
    static int Say(string r) { if (r == null) { Console.Error.WriteLine("Finishbell is not running."); return 1; } return 0; }
    static string Between(string s, string a, string b) { int i = s.IndexOf(a, StringComparison.Ordinal); if (i < 0) return null; i += a.Length; int j = s.IndexOf(b, i, StringComparison.Ordinal); return j < 0 ? null : s.Substring(i, j - i); }
    static string Digits(string s, string a) { int i = s.IndexOf(a, StringComparison.Ordinal); if (i < 0) return ""; i += a.Length; int j = i; while (j < s.Length && char.IsDigit(s[j])) j++; return s.Substring(i, j - i); }

    public static string Q(string s)
    {
        var b = new StringBuilder("\"");
        foreach (char c in s) if (c == '"' || c == '\\') b.Append('\\').Append(c); else if (c < 32 || char.IsSurrogate(c)) b.Append("\\u").Append(((int)c).ToString("x4")); else b.Append(c);
        return b.Append('"').ToString();
    }
    public static string N(double d) { return d.ToString("0.####", CultureInfo.InvariantCulture); }

    // ---- agent hooks ----

    static void Hook(string agent, string name)
    {
        // Taken now: looking up the agent's window below swaps consoles, and Windows may swap this handle along with it.
        var o = Console.OpenStandardOutput();
        string ev; using (var r = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false))) ev = r.ReadToEnd().Trim();
        if (agent != "statusline") { var quiet = Encoding.ASCII.GetBytes(Quiet(agent, name, ev)); o.Write(quiet, 0, quiet.Length); o.Flush(); }
        if (ev.Length == 0 || ev[0] != '{') return;
        if (agent == "statusline") { Send("POST", "/v1/statusline", ev, 1500); PreviousStatusLine(ev); return; }

        var env = new StringBuilder("{\"agent\":").Append(Q(agent)).Append(",\"name\":").Append(Q(name)).Append(",\"entry\":").Append(Q(Environment.GetEnvironmentVariable("CLAUDE_CODE_ENTRYPOINT") ?? "")).Append(",\"chain\":[");
        var chain = Native.Ancestors(); uint host = 0;
        for (int i = 0; i < chain.Count; i++)
        {
            if (i > 0) env.Append(','); env.Append('[').Append(chain[i].Key).Append(',').Append(Q(chain[i].Value)).Append(']');
            if (host == 0 && (chain[i].Value.Equals(agent, StringComparison.OrdinalIgnoreCase) || chain[i].Value == "node" || chain[i].Value == "bun" || chain[i].Value == "agy")) host = chain[i].Key;
        }
        env.Append("],\"console\":").Append(Native.TerminalOf(host)).Append(",\"event\":").Append(ev).Append('}');
        bool ask = ev.IndexOf("\"PermissionRequest\"", StringComparison.Ordinal) >= 0;
        string res = Send("POST", "/v1/hook", env.ToString(), ask ? 595000 : 1500);
        if (ask && res != null && res.IndexOf("hookSpecificOutput", StringComparison.Ordinal) >= 0)
        { var b = Encoding.UTF8.GetBytes(res); o.Write(b, 0, b.Length); o.Flush(); }
    }

    /// <summary>
    /// What an agent expects to read when we have nothing to add. Cursor stops the tool if the answer is not JSON, and
    /// Antigravity skips its own check of a tool if it gets any answer at all, so each needs exactly its own kind of silence.
    /// </summary>
    static string Quiet(string agent, string name, string ev)
    {
        if (name == "") name = Regex.Match(ev, "\"hook_?event_?name\"\\s*:\\s*\"(\\w+)\"", RegexOptions.IgnoreCase).Groups[1].Value;
        if (agent == "cursor" || agent == "claude" && ev.Contains("\"cursor_version\"")) return name.Equals("beforeSubmitPrompt", StringComparison.OrdinalIgnoreCase) ? "{\"continue\":true}" : "{}";
        if (agent == "antigravity") return name == "PreToolUse" ? "" : name == "Stop" ? "{\"decision\":\"\"}" : "{}";
        return "";
    }

    /// <summary>Runs the status line the user had before, so theirs keeps showing exactly as it did.</summary>
    static void PreviousStatusLine(string input)
    {
        string f = Path.Combine(Data, "statusline.json"); if (!File.Exists(f)) return;
        var m = Regex.Match(File.ReadAllText(f), "\"command\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\""); if (!m.Success) return;
        string cmd = Regex.Unescape(m.Groups[1].Value); string bash = Environment.GetEnvironmentVariable("CLAUDE_CODE_GIT_BASH_PATH") ?? @"C:\Program Files\Git\bin\bash.exe";
        var si = File.Exists(bash) ? new ProcessStartInfo(bash, "-c \"" + cmd.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"") : new ProcessStartInfo("powershell.exe", "-NoProfile -Command \"" + cmd.Replace("\"", "\\\"") + "\"");
        si.UseShellExecute = false; si.RedirectStandardInput = true; si.CreateNoWindow = true;
        using (var p = Process.Start(si)) { var b = new UTF8Encoding(false).GetBytes(input); p.StandardInput.BaseStream.Write(b, 0, b.Length); p.StandardInput.Close(); p.WaitForExit(4000); }
    }

    // ---- small commands ----

    static int Timer(string[] a)
    {
        var m = a.Length > 1 ? Regex.Match(a[1], @"^(?:(\d+)h)?(?:(\d+)m(?:in)?)?(?:(\d+)s?)?$", RegexOptions.IgnoreCase) : Match.Empty; double s = 0;
        if (m.Success) { double g(int i) { return m.Groups[i].Success ? double.Parse(m.Groups[i].Value) : 0; } s = g(1) * 3600 + g(2) * 60 + g(3); if (Regex.IsMatch(a[1], @"^\d+$")) s = g(3) * 60; }
        if (s < 1) { Console.Error.WriteLine("Try: finishbell timer 10m"); return 2; }
        return Say(Send("POST", "/v1/timer", "{\"seconds\":" + N(s) + (a.Length > 2 ? ",\"title\":" + Q(string.Join(" ", a, 2, a.Length - 2)) : "") + "}", 3000));
    }

    static int PostCmd(string[] a)
    {
        if (a.Length < 2) { Console.Error.WriteLine("Try: finishbell post export --title \"Export\" --progress 0.4"); return 2; }
        var b = new StringBuilder("{\"id\":" + Q(a[1])); if (a[0] == "done") b.Append(",\"state\":\"done\""); if (a[0] == "fail") b.Append(",\"state\":\"failed\"");
        for (int i = 2; i + 1 < a.Length; i += 2)
        {
            string k = a[i].TrimStart('-'), v = a[i + 1]; double d;
            if (k == "progress" || k == "eta") { bool pct = v.EndsWith("%"); if (!double.TryParse(v.TrimEnd('%'), NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return 2; if (k == "progress" && (pct || d > 1)) d /= 100; b.Append(",\"" + k + "\":" + N(d)); }
            else if (Array.IndexOf(new[] { "title", "detail", "icon", "state", "log" }, k) >= 0) b.Append(",\"" + k + "\":" + Q(v));
            else if (k == "preview" || k == "open") b.Append(",\"" + k + "\":" + Q(Path.GetFullPath(v)));
            else { Console.Error.WriteLine("Unknown option --" + k); return 2; }
        }
        return Say(Send("POST", "/v1/activities", b.Append('}').ToString(), 3000));
    }

    static int Scene(string[] a)
    {
        string op = a.Length > 1 ? a[1].ToLowerInvariant() : "list", name = a.Length > 2 ? string.Join(" ", a, 2, a.Length - 2) : "";
        if (Array.IndexOf(new[] { "save", "open", "close", "list" }, op) < 0 || (op == "open" && name == "")) { Console.Error.WriteLine("Try: finishbell scene save Work"); return 2; }
        string r = op == "list" ? Send("GET", "/v1/scenes", null, 5000) : Send("POST", "/v1/scenes", "{\"op\":" + Q(op) + ",\"name\":" + Q(name) + "}", 15000);
        if (r == null) { Console.Error.WriteLine(Send("GET", "/v1/ping", null, 3000) == null ? "Finishbell is not running." : op == "open" ? "There is no scene called \"" + name + "\"." : "That did not work. Scene names use letters, numbers, spaces, - and _, and each can be used once."); return 1; }
        if (op == "list") foreach (Match m in Regex.Matches(Between(r, "\"names\":[", "]") ?? "", "\"((?:[^\"\\\\]|\\\\.)*)\"")) Console.WriteLine(Regex.Unescape(m.Groups[1].Value));
        return 0;
    }

    // ---- run ----

    public struct Tok { public int At, End; public string V; }
    public static List<Tok> Tokens(string s)
    {
        var l = new List<Tok>(); int i = 0;
        while (i < s.Length)
        {
            while (i < s.Length && char.IsWhiteSpace(s[i])) i++; if (i >= s.Length) break;
            var t = new Tok { At = i }; var b = new StringBuilder(); bool q = false;
            while (i < s.Length && (q || !char.IsWhiteSpace(s[i]))) { if (s[i] == '"') q = !q; else b.Append(s[i]); i++; }
            t.End = i; t.V = b.ToString(); l.Add(t);
        }
        return l;
    }

    static int Run(bool explicitRun)
    {
        // Work on the raw command line, so the command gets its own quoting back untouched.
        string raw = Environment.CommandLine; var t = Tokens(raw); int k = explicitRun ? 2 : 1; string title = null, icon = null, then = null;
        for (; explicitRun && k < t.Count; )
        {
            if (t[k].V == "--") { k++; break; }
            if (t[k].V == "--title" && k + 1 < t.Count) { title = t[k + 1].V; k += 2; }
            else if (t[k].V == "--icon" && k + 1 < t.Count) { icon = t[k + 1].V; k += 2; }
            else if (t[k].V == "--then" && k + 1 < t.Count) { then = t[k + 1].V; k += 2; }
            else break;
        }
        if (k >= t.Count) { Help(); return 2; }
        string exeName = t[k].V, rest = raw.Substring(t[k].End), file, args; string baseName = Regex.Replace(Leaf(exeName), @"\.\w{1,4}$", "").ToLowerInvariant();
        string found = Which(exeName), id = "run-" + Process.GetCurrentProcess().Id; bool blender = baseName == "blender" && found != null;
        if (blender)
        {
            string add = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(typeof(Program).Assembly.Location)) ?? "", "blender", "finishbell_progress.py");
            for (int j = k + 1; j < t.Count; j++)
                if (File.Exists(add) && Array.IndexOf(new[] { "-a", "--render-anim", "-f", "--render-frame", "-s", "--frame-start", "-e", "--frame-end" }, t[j].V) >= 0)
                { rest = raw.Substring(t[k].End, t[j].At - t[k].End) + "--python \"" + add + "\" " + raw.Substring(t[j].At); break; }
        }
        if (found != null && !found.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) && !found.EndsWith(".bat", StringComparison.OrdinalIgnoreCase)) { file = found; args = rest.TrimStart(); }
        else { file = Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe"; args = "/d /s /c \"" + (t.Count == k + 1 && found == null ? exeName : raw.Substring(t[k].At)) + "\""; }

        string line = exeName.Contains(" ") && found == null ? exeName : baseName + rest; title = title ?? Title(baseName, line, t, k); icon = icon ?? Icon(line.ToLowerInvariant());
        bool piped = Console.IsOutputRedirected; var parse = new Parser { Ffmpeg = baseName == "ffmpeg" };
        Func<string, string> job = extra => "{\"id\":" + Q(id) + ",\"title\":" + Q(title) + ",\"icon\":" + Q(icon) + ",\"key\":" + Q(Key(Environment.CurrentDirectory, line)) + ",\"pid\":" + Process.GetCurrentProcess().Id + ",\"window\":" + Native.OwnTerminal() + extra + "}";

        var si = new ProcessStartInfo(file, args) { UseShellExecute = false };
        si.EnvironmentVariables["FINISHBELL_JOB"] = id; if (piped) { si.RedirectStandardOutput = true; si.RedirectStandardError = true; }
        Console.CancelKeyPress += (s, e) => e.Cancel = true; // the command gets Ctrl+C too and decides for itself
        if (!piped) Native.Mark();
        Process p; try { p = Process.Start(si); } catch (System.ComponentModel.Win32Exception e) { Console.Error.WriteLine(exeName + ": " + e.Message); return 127; }
        Thread o = null, r = null; if (piped) { o = Tee(p.StandardOutput.BaseStream, Console.OpenStandardOutput(), parse); r = Tee(p.StandardError.BaseStream, Console.OpenStandardError(), parse); }

        string again = ",\"again\":{\"command\":" + Q(raw.Substring(t[k].At).Trim()) + ",\"dir\":" + Q(Environment.CurrentDirectory) + ",\"shell\":\"cmd\"}"; var ask = new Asking();
        bool ok = Send("POST", "/v1/activities", job(",\"state\":\"running\"" + again + (then == null ? "" : ",\"then\":" + Q(then))), 1500) != null; string last = ""; int beat = 0;
        while (!p.WaitForExit(ok ? 350 : 2000))
        {
            if (!piped) parse.Screen(Native.Screen(60));
            string x = ",\"asks\":" + Q(piped ? ask.Look(parse.Open(), null) : ask.Look(Native.AtCursor, parse.Last(8))) + (blender ? "" : (parse.Progress >= 0 ? ",\"progress\":" + N(Math.Min(0.99, parse.Progress)) : "") + ",\"detail\":" + Q(parse.Detail ?? ""));
            if (x != last || ++beat % 20 == 0) { last = x; ok = Send("POST", "/v1/activities", job(x), 1500) != null; }
        }
        p.WaitForExit(); if (piped) { o.Join(2000); r.Join(2000); } else parse.Screen(Native.Screen(60));
        int code = p.ExitCode; string made = null; if (code == 0 && baseName == "ffmpeg") try { made = Path.GetFullPath(t[t.Count - 1].V); if (!File.Exists(made)) made = null; } catch (Exception e) when (e is ArgumentException || e is NotSupportedException || e is PathTooLongException) { made = null; }
        Send("POST", "/v1/activities", job(",\"state\":" + (code == 0 ? "\"done\"" + (made == null ? "" : ",\"open\":" + Q(made)) : "\"failed\",\"detail\":" + Q(code == unchecked((int)0xC000013A) ? "Cancelled" : code < -1000 ? "Crashed" : parse.Why() ?? "Exit code " + code) + ",\"log\":" + Q(parse.Tail()))), 1500);
        return code;
    }

    /// <summary>The same command in the same folder. That is what "usually takes 6 minutes" is about.</summary>
    public static string Key(string dir, string line) { return dir.TrimEnd('\\', '/').ToLowerInvariant() + "|" + line.Trim(); }

    static Thread Tee(Stream from, Stream to, Parser p)
    {
        var th = new Thread(() =>
        {
            var b = new byte[4096]; int n; var dec = Console.OutputEncoding.GetDecoder(); var c = new char[8192];
            try { while ((n = from.Read(b, 0, b.Length)) > 0) { to.Write(b, 0, n); to.Flush(); int m = dec.GetChars(b, 0, n, c, 0); p.Feed(new string(c, 0, m)); } } catch (IOException) { }
        }) { IsBackground = true }; th.Start(); return th;
    }

    static string Which(string name)
    {
        var ext = Path.HasExtension(name) ? new[] { "" } : (Environment.GetEnvironmentVariable("PATHEXT") ?? ".EXE;.CMD;.BAT").Split(';');
        var dirs = name.IndexOfAny(new[] { '\\', '/' }) >= 0 ? new[] { "" } : (Environment.CurrentDirectory + ";" + Environment.GetEnvironmentVariable("PATH")).Split(';');
        foreach (var d in dirs) foreach (var e in ext) try { string f = Path.Combine(d.Trim('"'), name + e); if (File.Exists(f)) return Path.GetFullPath(f); } catch (ArgumentException) { }
        return null;
    }

    /// <summary>The last part of a path. Unlike Path, it accepts anything, because a command line can hold any character.</summary>
    public static string Leaf(string s) { s = s.TrimEnd('\\', '/'); return s.Substring(s.LastIndexOfAny(new[] { '\\', '/' }) + 1); }

    public static string Title(string exe, string line, List<Tok> t, int k)
    {
        for (int i = k + 1; i < t.Count; i++) { string v = t[i].V; if (exe == "blender" && v.EndsWith(".blend", StringComparison.OrdinalIgnoreCase)) { string f = Leaf(v); return f.Substring(0, f.Length - 6); } }
        if (exe == "ffmpeg" && t.Count > k + 1) return Leaf(t[t.Count - 1].V);
        var w = Tokens(line); var b = new List<string>(); foreach (var x in w) { if (b.Count >= 3 || x.V.StartsWith("-") || x.V == "&&" || x.V == "|") break; b.Add(b.Count == 0 || x.V.Length < 4 ? x.V : Leaf(x.V)); }
        return b.Count > 0 ? string.Join(" ", b) : exe;
    }

    public static string Icon(string l)
    {
        if (Regex.IsMatch(l, @"^blender\b")) return "blender"; if (Regex.IsMatch(l, @"\b(ffmpeg|handbrakecli|remotion|melt|aerender)\b")) return "video";
        if (Regex.IsMatch(l, @"\b(test|jest|vitest|pytest|playwright)\b")) return "test"; if (Regex.IsMatch(l, @"\b(install|add|restore|pull)\b")) return "package";
        if (Regex.IsMatch(l, @"\b(yt-dlp|curl|wget|aria2c|clone|download)\b")) return "download"; if (Regex.IsMatch(l, @"\b(push|publish|deploy|upload|rsync|rclone)\b")) return "upload";
        if (Regex.IsMatch(l, @"\btrain")) return "train"; if (Regex.IsMatch(l, @"\b(build|make|cmake|cargo|gradle|msbuild|compile|tsc|webpack|vite)\b")) return "build"; return "task";
    }
}

/// <summary>Finds progress in whatever a tool prints, without knowing the tool.</summary>
class Parser
{
    public bool Ffmpeg; public double Progress = -1; public string Detail; double _dur; readonly List<string> _lines = new List<string>(); readonly StringBuilder _cur = new StringBuilder();
    static readonly Regex Dur = new Regex(@"Duration:\s*(\d+):(\d+):(\d+\.?\d*)"), Time = new Regex(@"time=\s*(\d+):(\d+):(\d+\.?\d*).*?(?:speed=\s*([\d.]+x))?", RegexOptions.RightToLeft),
        Pct = new Regex(@"(?<![\d.])(100(?:\.0+)?|\d{1,2}(?:\.\d+)?)\s?%", RegexOptions.RightToLeft), Frac = new Regex(@"(?<![\d/.:-])(\d{1,7})\s?(?:/|of)\s?(\d{1,7})(?![\d/.:-])", RegexOptions.RightToLeft);

    static readonly Regex Fps = new Regex(@"PROGRESS:\s*Frame Rate:\s*([\d.]+)"), AeFrame = new Regex(@"PROGRESS:\s*[\d:;]+\s*\((\d+)\)"), Size = new Regex(@"(?<![\d.])(\d+(?:\.\d+)?)\s?(?:[kKMG]i?B)?\s?/\s?(\d+(?:\.\d+)?)\s?[kKMG]i?B\b", RegexOptions.RightToLeft);
    static readonly Regex Bad = new Regex(@"\b(error|fatal|exception|undefined|cannot|can't|could not|couldn't|not found|no such file|denied|failed|failure|panic(ked)?|out of memory|unable to|unexpected)\b", RegexOptions.IgnoreCase), Count = new Regex(@"\b(0 (errors?|failures?|failed)|\d+ (errors?|warnings?)( generated)?\.?$|npm (ERR!|error) (code|errno|A complete log))", RegexOptions.IgnoreCase);
    double _fps;

    public void Clear() { lock (_lines) { _lines.Clear(); _cur.Clear(); _dur = _fps = 0; Progress = -1; Detail = null; } }

    /// <summary>The line that most likely says what went wrong, so nobody has to scroll for it.</summary>
    public string Why()
    {
        lock (_lines)
        {
            string pick = null; int best = 0;
            foreach (var x in _lines)
            {
                string l = Regex.Replace(x.Trim(), @"^(npm (ERR!|error)\s*|\[[^\]]{1,20}\]\s*|[>|│✖×✗]+\s*)+", ""); if (l.Length < 6 || Count.IsMatch(l) || !Bad.IsMatch(l)) continue;
                int score = Regex.IsMatch(l, @"\b(error|fatal|exception|panic(ked)?)\b\s*(\[?\w*\]?)?\s*:", RegexOptions.IgnoreCase) || Regex.IsMatch(l, @"^\w*(Error|Exception):") ? 3 : Regex.IsMatch(l, @"^\s*at ") ? 1 : 2;
                if (score > best) { best = score; pick = l; } // the first of the strongest kind: later errors usually follow from it
            }
            return pick == null ? null : pick.Length > 110 ? pick.Substring(0, 109) + "…" : pick;
        }
    }

    public void Feed(string s)
    {
        lock (_lines)
        {
            foreach (char c in s) if (c == '\n' || c == '\r') { Line(_cur.ToString()); _cur.Clear(); } else _cur.Append(c);
            if (_cur.Length > 2) Read(_cur.ToString());
        }
    }
    void Line(string l) { l = Regex.Replace(l, @"\x1B\[[0-9;?]*[A-Za-z]|\x1B\][^\a]*\a", "").TrimEnd(); if (l.Length == 0) return; _lines.Add(l); if (_lines.Count > 60) _lines.RemoveAt(0); Read(l); }
    public void Screen(List<string> rows) { if (rows == null) return; lock (_lines) { _lines.Clear(); _lines.AddRange(rows); foreach (var r in rows) { var d = Dur.Match(r); if (d.Success) _dur = Sec(d); } for (int i = rows.Count - 1; i >= 0 && i >= rows.Count - 12; i--) if (Read(rows[i])) return; } }
    static double Sec(Match m) { return double.Parse(m.Groups[1].Value) * 3600 + double.Parse(m.Groups[2].Value) * 60 + double.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture); }

    bool Read(string l)
    {
        var d = Dur.Match(l); if (d.Success) { _dur = Sec(d); return false; }
        var fr = Fps.Match(l); if (fr.Success) { _fps = double.Parse(fr.Groups[1].Value, CultureInfo.InvariantCulture); return false; }
        var ae = AeFrame.Match(l); if (ae.Success) { double n = double.Parse(ae.Groups[1].Value), all = _dur * _fps; Detail = "Frame " + ae.Groups[1].Value; if (all >= 1) Progress = Math.Min(1, n / all); return true; }
        var t = Time.Match(l); if (t.Success && _dur > 0) { Progress = Math.Min(1, Sec(t) / _dur); var sp = Regex.Match(l, @"speed=\s*([\d.]+)x"); Detail = sp.Success ? sp.Groups[1].Value + "x speed" : null; return true; }
        if (Ffmpeg) { var f = Regex.Match(l, @"frame=\s*(\d+)"); if (f.Success) Detail = "Frame " + f.Groups[1].Value; return f.Success; } // its closing statistics are full of percentages
        var p = Pct.Match(l); if (p.Success) { Progress = double.Parse(p.Groups[1].Value, CultureInfo.InvariantCulture) / 100; Detail = Words(l); return true; }
        var z = Size.Match(l); if (z.Success) { double a = double.Parse(z.Groups[1].Value, CultureInfo.InvariantCulture), b = double.Parse(z.Groups[2].Value, CultureInfo.InvariantCulture); if (b > 0 && a <= b) { Progress = a / b; Detail = Words(l); return true; } }
        foreach (Match f in Frac.Matches(l)) { double a = double.Parse(f.Groups[1].Value), b = double.Parse(f.Groups[2].Value); if (b >= 3 && a <= b) { Progress = a / b; Detail = Words(l); return true; } }
        return false;
    }
    /// <summary>The readable part of a progress line: no bars, no numbers standing alone.</summary>
    static string Words(string l) { var m = Regex.Match(l, @"[A-Za-z][A-Za-z' ]{2,40}(?:\s\d+\s?(?:/|of)\s?\d+)?"); return m.Success ? m.Value.Trim() : null; }
    /// <summary>A line that has no end yet, which is where questions stand.</summary>
    public string Open() { lock (_lines) return Regex.Replace(_cur.ToString(), @"\x1B\[[0-9;?]*[A-Za-z]", ""); }
    public List<string> Last(int n) { lock (_lines) { int k = Math.Min(n, _lines.Count); return _lines.GetRange(_lines.Count - k, k); } }
    public string Tail() { lock (_lines) { int n = Math.Min(20, _lines.Count); return string.Join("\n", _lines.GetRange(_lines.Count - n, n)); } }
}

/// <summary>Recognises a command that waits for an answer: a question at the cursor that has not changed for a few seconds.</summary>
class Asking
{
    const RegexOptions I = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    static readonly Regex Asks = new Regex(@"[\[(]\s*y(es)?\s*[/|,]\s*n(o)?\b[^\])]{0,20}[\])]|\[Y\] Yes\b.*\[N\] No\b|\b(password|passphrase|passcode|pin|otp|verification code|one-time code|username|user name|e-?mail)\b[^:?]{0,60}[:?]\s*$|\bpress\s+(any key|\[?(enter|return)\]?)\b|\b(do you want|would you like|are you sure|ok to proceed|overwrite|continue|proceed|replace|install|update|delete|remove)\b[^?]{0,90}\?\s*([\[(][^\])]{1,16}[\])])?\s*[:>]?\s*$", I);
    static readonly Regex Picks = new Regex(@"\b(use (the )?arrow.?keys|use up and down|space to (select|toggle)|press <?(space|enter)>? to (select|confirm))\b|^\s*(\?|\u25C6)\s\S.*[\u203A\u00BB:?]\s*(-.*)?$", I);
    string _text = ""; readonly Stopwatch _still = Stopwatch.StartNew();

    /// <param name="row">What stands on the line of the cursor.</param>
    /// <param name="tail">The last lines on screen, for menus that leave the cursor below them.</param>
    /// <returns>The question, or an empty string.</returns>
    public string Look(string row, List<string> tail)
    {
        row = (row ?? "").Trim(); string all = row + "\n" + (tail == null ? "" : string.Join("\n", tail)); if (all != _text) { _text = all; _still.Restart(); }
        string said = row.Length > 0 && Asks.IsMatch(row) ? row : null; if (said == null && tail != null) foreach (var l in tail) if (Picks.IsMatch(l)) said = l.Trim();
        if (said == null || _still.ElapsedMilliseconds < 3000) return ""; return said.Length > 120 ? "\u2026" + said.Substring(said.Length - 119) : said;
    }
}

/// <summary>
/// Started by a browser for the extension, and ended with it. Messages come and go as a length in four bytes and then JSON. They are passed on
/// as they are; the app decides what an extension may do.
/// </summary>
static class Browser
{
    static readonly string Me = Process.GetCurrentProcess().Id.ToString(CultureInfo.InvariantCulture);
    public static int Serve()
    {
        var i = Console.OpenStandardInput(); var o = Console.OpenStandardOutput(); bool over = false;
        var back = new Thread(() =>
        {
            while (!over)
            {
                string r = Program.Send("POST", "/v1/browser/next", "{\"host\":\"" + Me + "\"}", 40000);
                if (r == null) { Thread.Sleep(3000); continue; } // the app is closed for now
                if (r.IndexOf("\"op\"", StringComparison.Ordinal) >= 0) Say(o, r);
            }
        }) { IsBackground = true }; back.Start(); Say(o, "{\"op\":\"hello\"}");
        byte[] len = new byte[4];
        while (Fill(i, len))
        {
            int n = BitConverter.ToInt32(len, 0); if (n <= 0 || n > 1 << 20) break; var b = new byte[n]; if (!Fill(i, b)) break;
            Program.Send("POST", "/v1/browser", "{\"host\":\"" + Me + "\",\"msg\":" + Encoding.UTF8.GetString(b) + "}", 5000);
        }
        over = true; Program.Send("POST", "/v1/browser", "{\"host\":\"" + Me + "\",\"gone\":true}", 3000); return 0;
    }
    static bool Fill(Stream s, byte[] b) { int k = 0; while (k < b.Length) { int n = s.Read(b, k, b.Length - k); if (n <= 0) return false; k += n; } return true; }
    static void Say(Stream o, string json) { var b = Encoding.UTF8.GetBytes(json); try { lock (o) { o.Write(BitConverter.GetBytes(b.Length), 0, 4); o.Write(b, 0, b.Length); o.Flush(); } } catch (IOException) { } }
}

/// <summary>
/// One per terminal window, started by the profile script. The shell says when a command starts and ends;
/// only the ones that are still going after a while are shown, and everything stays out of the command's way.
/// </summary>
static class Shell
{
    const RegexOptions I = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    // Things you use rather than wait for: shells, editors, viewers, agents, servers and watchers.
    static readonly Regex Uses = new Regex(@"^(powershell|pwsh|cmd|bash|sh|zsh|fish|wsl|ssh|mosh|telnet|tmux|screen|vim?|nvim|nano|emacs|micro|hx|less|more|man|top|htop|btop|nvtop|lazygit|lazydocker|k9s|fzf|yazi|ranger|claude|codex|kilo|kilocode|opencode|aider|gemini|copilot|cursor-agent|agy|antigravity|droid|qwen|amp|goose|crush|kiro-cli|grok|auggie|orca|finishbell|psql|mysql|redis-cli|mongosh|code|cursor|notepad|explorer|start|ii|pause|read-host|read|enter-pssession|out-gridview|ngrok|cloudflared|nodemon|live-server|http-server|jupyter|uvicorn|gunicorn|hypercorn|streamlit|gradio|ollama|scrcpy|ffplay|mpv|adb\s+(logcat|shell)|exit)\b(?!-)", I);
    static readonly Regex Bare = new Regex(@"^(python3?|py|node|irb|php|lua|r|sqlite3|deno|bun|ghci|iex|julia|dotnet-script)(\s+-i)?\s*$", I);
    static readonly Regex Serves = new Regex(@"^(npm|pnpm|yarn|bun|deno|npx|bunx|turbo|nx|make|task|just)\b.*(\s|:)(dev|start|serve|server|watch|preview|storybook)\b|^(npx\s+|bunx\s+)?(next|vite|astro|nuxt|remix|gatsby|expo|wrangler|webpack)(\s+(dev|serve|start|preview)\b|\s*$)|(\s|^)--watch(All)?\b|\bGet-Content\b.*\s-Wait\b|^(tail|journalctl|kubectl|docker|podman)\b.*\s(-f|--follow)\b|^docker(\s+|-)compose\s+up\b(?!.*\s(-d|--detach)\b)|^(docker|podman)\s+(run|exec)\b.*\s-(it|ti|i|t)\b|^(docker|podman)\s+attach\b|\b(flask|rails|artisan|hugo|jekyll|mkdocs|php|ng)\s+(run|s|serve|server|-S)\b|\brunserver\b|\bhttp\.server\b|^git\s+(commit(?!.*\s-m)|rebase\s+-i|log|diff|show|add\s+-p)\b|^gh\s+(run\s+watch|auth)\b", I);

    public static bool Skip(string line)
    {
        string l = Regex.Replace(line.Trim(), @"^((&|sudo|time|command|exec|env)\s+|\w+=\S*\s+|\$env:\w+\s*=\s*[^;]+;\s*)+", ""); var t = Program.Tokens(l); if (t.Count == 0) return true;
        string first = Regex.Replace(Program.Leaf(t[0].V.Trim('\'')), @"\.(exe|cmd|bat|ps1)$", "", I); l = first + l.Substring(t[0].End); return Uses.IsMatch(l) || Bare.IsMatch(l) || Serves.IsMatch(l);
    }

    static int After()
    {
        try { var m = Regex.Match(File.ReadAllText(Path.Combine(Program.Data, "settings.json")), "\"trackAfterSeconds\"\\s*:\\s*(\\d+)"); if (m.Success) return Math.Max(1, int.Parse(m.Groups[1].Value)); }
        catch (IOException) { } catch (UnauthorizedAccessException) { } catch (OverflowException) { }
        return 20;
    }

    public static int Follow(string shell)
    {
        uint pid; if (!uint.TryParse(shell, out pid) || !Console.IsInputRedirected) return 2;
        bool stopped = false; Console.CancelKeyPress += (s, e) => { e.Cancel = true; stopped = true; }; // Ctrl+C is meant for the command
        var said = new Queue<string>(); bool over = false; var bell = new AutoResetEvent(false);
        new Thread(() =>
        {
            using (var r = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false))) { string l; while ((l = r.ReadLine()) != null) { lock (said) said.Enqueue(l); bell.Set(); } }
            over = true; bell.Set();
        }) { IsBackground = true }.Start();

        var parse = new Parser(); var ask = new Asking(); string kind = Native.Ancestors() is var up && up.Count > 0 ? up[0].Value.ToLowerInvariant() : "", again = ""; string line = null, whole = "", dir = "", id = null, last = ""; int n = 0, after = 20, beat = 0; bool shown = false, skip = false; var clock = new Stopwatch();
        Func<string, string> job = x => { var t = Program.Tokens(line); string b = Regex.Replace(Program.Leaf(t[0].V), @"\.\w{1,4}$", "").ToLowerInvariant(); return "{\"id\":" + Program.Q(id) + ",\"title\":" + Program.Q(Program.Title(b, line, t, 0)) + ",\"icon\":" + Program.Q(Program.Icon(line.ToLowerInvariant())) + (dir == "" ? "" : ",\"key\":" + Program.Q(Program.Key(dir, whole))) + ",\"pid\":" + pid + ",\"window\":" + Native.OwnTerminal() + x + "}"; };
        while (!over)
        {
            // Asleep until the shell says something, or until a command has run long enough to matter.
            bell.WaitOne(line == null || skip ? Timeout.Infinite : shown ? 500 : (int)Math.Max(50, after * 1000 - clock.ElapsedMilliseconds));
            while (true)
            {
                string m; lock (said) m = said.Count > 0 ? said.Dequeue() : null; if (m == null) break; if (m.Length < 3) continue; string v = m.Substring(2);
                if (m[0] == 'D') dir = v.Trim();
                else if (m[0] == 'S' || m[0] == 'R')
                {
                    if (m[0] == 'S') try { var two = v.Split(' '); v = Encoding.UTF8.GetString(Convert.FromBase64String(two[0])); dir = two.Length > 1 ? Encoding.UTF8.GetString(Convert.FromBase64String(two[1])) : ""; } catch (FormatException) { continue; } else v = Regex.Replace(v, @"^\s*\d+\*?\s+", "");
                    again = Regex.IsMatch(kind, "^(powershell|pwsh|bash)$") && v.Length < 7000 ? ",\"again\":{\"command\":" + Program.Q(v.Trim()) + ",\"dir\":" + Program.Q(dir) + ",\"shell\":" + Program.Q(kind) + "}" : "";
                    line = whole = Regex.Replace(v, @"\s+", " ").Trim(); if (line.Length == 0) { line = null; continue; }
                    // The part after "cd somewhere;" is the one worth naming.
                    var parts = Regex.Split(line, @"\s*(?:&&|;)\s*"); foreach (var p in parts) if (p.Length > 0 && !Regex.IsMatch(p, @"^(cd|pushd|popd|set-location|sl|clear|cls|\$\w+\s*=|export|source|\.)\b?", I)) { line = p; break; }
                    skip = Skip(line); after = After(); stopped = shown = false; last = ""; id = "sh-" + pid + "-" + ++n; parse.Clear(); parse.Ffmpeg = line.StartsWith("ffmpeg", StringComparison.OrdinalIgnoreCase); clock.Restart(); if (!skip) Native.Mark();
                }
                else if (m[0] == 'E' && line != null)
                {
                    int code; int.TryParse(v.Trim(), out code);
                    // A push may start builds on GitHub. Only the folder is passed on, and only matters if following them is switched on.
                    if (code == 0 && dir != "" && Regex.IsMatch(whole, @"\bgit(\.exe)?\b.*\spush\b", I)) Program.Send("POST", "/v1/folder", "{\"dir\":" + Program.Q(Regex.Replace(dir, "^/([a-zA-Z])(/|$)", "$1:/")) + "}", 1500);
                    if (shown)
                    {
                        parse.Screen(Native.Screen(60));
                        // Stopped by you: nothing to report.
                        if (stopped || code == 130 || code == unchecked((int)0xC000013A)) Program.Send("DELETE", "/v1/activities/" + id, null, 1500);
                        else Program.Send("POST", "/v1/activities", job(code == 0 ? ",\"state\":\"done\"" : ",\"state\":\"failed\",\"detail\":" + Program.Q(parse.Why() ?? "Exit code " + code) + ",\"log\":" + Program.Q(parse.Tail())), 1500);
                    }
                    line = null; shown = false;
                }
            }
            if (line == null || skip || stopped || clock.ElapsedMilliseconds < after * 1000L) continue;
            parse.Screen(Native.Screen(60));
            string now = ",\"asks\":" + Program.Q(ask.Look(Native.AtCursor, parse.Last(8))) + (parse.Progress >= 0 ? ",\"progress\":" + Program.N(Math.Min(0.99, parse.Progress)) : "") + ",\"detail\":" + Program.Q(parse.Detail ?? "");
            if (!shown) { shown = Program.Send("POST", "/v1/activities", job(",\"state\":\"running\"" + again + ",\"elapsed\":" + Program.N(clock.Elapsed.TotalSeconds) + now), 1500) != null; if (!shown) { after += 30; continue; } last = now; }
            else if (now != last || ++beat % 40 == 0) { last = now; Program.Send("POST", "/v1/activities", job(now), 1500); }
        }
        return 0;
    }
}

static class Native
{
    [StructLayout(LayoutKind.Sequential)] struct COORD { public short X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct INFO { public COORD Size, Cursor; public short Attr; public short L, T, R, B; public COORD Max; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct PE { public uint dwSize, cntUsage, pid; public IntPtr heap; public uint mod, threads, ppid; public int pri; public uint flags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string exe; }
    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateFileW(string n, uint a, uint s, IntPtr sec, uint c, uint f, IntPtr t);
    [DllImport("kernel32")] static extern bool GetConsoleScreenBufferInfo(IntPtr h, out INFO i);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern bool ReadConsoleOutputCharacterW(IntPtr h, [Out] char[] b, int n, COORD at, out int read);
    [DllImport("kernel32")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32")] static extern IntPtr GetConsoleWindow();
    [DllImport("kernel32")] static extern bool FreeConsole();
    [DllImport("kernel32")] static extern bool AttachConsole(uint pid);
    [DllImport("user32")] static extern IntPtr GetAncestor(IntPtr h, uint f);
    [DllImport("kernel32")] static extern IntPtr CreateToolhelp32Snapshot(uint f, uint p);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern bool Process32FirstW(IntPtr h, ref PE p);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern bool Process32NextW(IntPtr h, ref PE p);

    /// <summary>This process's ancestors, nearest first.</summary>
    public static List<KeyValuePair<uint, string>> Ancestors()
    {
        var all = new Dictionary<uint, KeyValuePair<uint, string>>(); var l = new List<KeyValuePair<uint, string>>(); IntPtr s = CreateToolhelp32Snapshot(2, 0); var e = new PE { dwSize = (uint)Marshal.SizeOf(typeof(PE)) };
        if (Process32FirstW(s, ref e)) do all[e.pid] = new KeyValuePair<uint, string>(e.ppid, e.exe); while (Process32NextW(s, ref e)); CloseHandle(s);
        uint p = (uint)Process.GetCurrentProcess().Id; KeyValuePair<uint, string> v; var seen = new HashSet<uint>();
        while (all.TryGetValue(p, out v) && seen.Add(p) && l.Count < 16) { p = v.Key; KeyValuePair<uint, string> par; if (!all.TryGetValue(p, out par)) break; string n = par.Value; if (n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) n = n.Substring(0, n.Length - 4); l.Add(new KeyValuePair<uint, string>(p, n)); }
        return l;
    }

    static long Root() { IntPtr c = GetConsoleWindow(); if (c == IntPtr.Zero) return 0; IntPtr r = GetAncestor(c, 3); return (r == IntPtr.Zero ? c : r).ToInt64(); }
    static long _own = -1; public static long OwnTerminal() { return _own >= 0 ? _own : _own = Root(); }

    /// <summary>The terminal window an agent runs in. Borrows its console for a moment, then lets go.</summary>
    public static long TerminalOf(uint pid)
    {
        if (pid == 0) return 0; long own = Root(); FreeConsole(); if (!AttachConsole(pid)) return own; long w = Root(); FreeConsole(); return w;
    }

    static int _from; static bool _scrolled; static readonly HashSet<string> _before = new HashSet<string>();
    public static void Mark()
    {
        _before.Clear(); var l = Screen(200); if (l != null) foreach (var s in l) _before.Add(s); _scrolled = false;
        IntPtr h = CreateFileW("CONOUT$", 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero); if (h == new IntPtr(-1)) return; INFO i; if (GetConsoleScreenBufferInfo(h, out i)) _from = i.Cursor.Y; CloseHandle(h);
    }

    /// <summary>
    /// Reads the text already on screen above the cursor. The command keeps the real console, so its colours,
    /// progress bars and prompts are untouched; nothing is piped.
    /// </summary>
    public static string AtCursor = "";
    public static List<string> Screen(int rows)
    {
        AtCursor = "";
        IntPtr h = CreateFileW("CONOUT$", 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero); if (h == new IntPtr(-1)) return null;
        try
        {
            INFO i; if (!GetConsoleScreenBufferInfo(h, out i)) return null; var l = new List<string>(); var b = new char[i.Size.X];
            // Text from before this command does not count. Until the buffer scrolls its row says so; after that, its wording does.
            if (i.Cursor.Y >= i.Size.Y - 1 || i.Cursor.Y < _from) _scrolled = true; int first = Math.Max(_scrolled ? 0 : _from, i.Cursor.Y - rows);
            for (int y = first; y <= i.Cursor.Y; y++) { int n; if (!ReadConsoleOutputCharacterW(h, b, b.Length, new COORD { Y = (short)y }, out n)) break; string s = new string(b, 0, n).TrimEnd(); if (y == i.Cursor.Y && i.Cursor.X > 0) AtCursor = s; if (s.Length > 0 && !(_scrolled && _before.Contains(s))) l.Add(s); }
            return l;
        }
        finally { CloseHandle(h); }
    }
}
