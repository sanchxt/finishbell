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
                case "attach": return Attach.Start(a); case "attached": return Attach.Follow(a);
                case "shell": return Shell.Follow(a.Length > 1 ? a[1] : "");
                case "scene": return Scene(a);
                case "knock": Send("POST", "/v1/machines", "{\"op\":\"knock\"}", 3000); return 0; // Linux on this PC has something to show
                case "queue": return Queue(a); case "recipe": case "recipes": return Recipe(a);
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
                                        when it is done: open, sleep, shutdown, queue or ""scene:Name""
    finishbell attach <name or number>   follow something that is already running
    finishbell timer 10m [name]          start a timer (90s, 10m, 1h30m)

  One after the other, for example overnight:

    finishbell queue add <command>       in this folder; also --title ""Name"" and --tries 3
    finishbell queue start               also --at 23:00, --after (what is running now), --end sleep
    finishbell queue                     what is in it; also stop, clear, remove 2

  For apps it does not know yet:

    finishbell recipe                    the recipes it has
    finishbell recipe test <file>        try one on a log: --log <file>, or --title ""Exporting 42%""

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

    public static string Send(string method, string path, string body, int timeout, bool refused = false)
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
                return i > 0 && (r.StartsWith("HTTP/1.1 2", StringComparison.Ordinal) || refused && r.StartsWith("HTTP/1.1 409", StringComparison.Ordinal)) ? r.Substring(i + 4) : null;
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

    /// <summary>The same as Send, but what the island says against it comes along.</summary>
    static string Try(string body) { string r = Send("POST", "/v1/queue", body, 5000, true); if (r == null) { Console.Error.WriteLine("Finishbell is not running."); return null; } string no = Between(r, "\"error\":\"", "\"}"); if (no != null) { Console.Error.WriteLine(Regex.Unescape(no) + "."); return null; } return r; }
    /// <summary>Shows the recipes, or tries one out on a log or on window titles.</summary>
    static int Recipe(string[] a)
    {
        if (a.Length < 2 || a[1] == "list")
        {
            string l = Send("GET", "/v1/recipes", null, 3000); if (l == null) { Console.Error.WriteLine("Finishbell is not running."); return 1; } bool any = false;
            foreach (Match m in Regex.Matches(l, "\\{\"id\":\"([^\"]*)\",\"name\":\"([^\"]*)\",\"about\":\"([^\"]*)\",\"shipped\":(\\w+),\"on\":(\\w+),\"problem\":\"([^\"]*)\"")) { any = true; Console.WriteLine("  " + (m.Groups[6].Length > 0 ? "broken" : m.Groups[5].Value == "true" ? "on" : "off").PadRight(8) + Regex.Unescape(m.Groups[1].Value).PadRight(22) + Regex.Unescape(m.Groups[6].Length > 0 ? m.Groups[6].Value : m.Groups[3].Value)); }
            if (!any) Console.WriteLine("There are no recipes."); return 0;
        }
        if (a[1] != "test" || a.Length < 3) { Console.Error.WriteLine("Try: finishbell recipe test my-app.json, with --log <file> or --title \"Exporting 42%\""); return 2; }
        string text, log = null; var titles = new List<string>(); try { text = File.ReadAllText(a[2]); } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException) { Console.Error.WriteLine(e.Message); return 1; }
        for (int i = 3; i < a.Length; i++) if (a[i] == "--log" && i + 1 < a.Length) log = Path.GetFullPath(a[++i]); else if (a[i] == "--title" && i + 1 < a.Length) titles.Add(Q(a[++i])); else { Console.Error.WriteLine("Unknown option " + a[i]); return 2; }
        string r = Send("POST", "/v1/recipes", "{\"recipe\":" + Q(text) + (log == null ? "" : ",\"log\":" + Q(log)) + ",\"titles\":[" + string.Join(",", titles) + "]}", 60000, true); if (r == null) { Console.Error.WriteLine("Finishbell is not running."); return 1; }
        string no = Between(r, "\"problem\":\"", "\""); if (!string.IsNullOrEmpty(no)) { Console.Error.WriteLine(Regex.Unescape(no) + "."); return 1; } Console.WriteLine(Regex.Unescape(Between(r, "\"text\":\"", "\"") ?? "")); return 0;
    }

    static int Queue(string[] a)
    {
        string op = a.Length > 1 ? a[1].ToLowerInvariant() : "list";
        if (op == "add")
        {
            string raw = Environment.CommandLine, title = "", tries = "1"; var t = Tokens(raw); int k = 3;
            for (; k + 1 < t.Count; k += 2) if (t[k].V == "--title") title = t[k + 1].V; else if (t[k].V == "--tries") tries = t[k + 1].V; else break; if (k < t.Count && t[k].V == "--") k++; int n;
            if (k >= t.Count || !int.TryParse(tries, out n)) { Console.Error.WriteLine("Try: finishbell queue add ffmpeg -i clip.mov clip.mp4"); return 2; }
            string cmd = raw.Substring(t[k].At).Trim(); int z = 2; while (z + 1 < a.Length && (a[z] == "--title" || a[z] == "--tries")) z += 2; if (z < a.Length && a[z] == "--") z++; if (z == a.Length - 1 && a[z].Contains(" ") && Which(a[z]) == null) cmd = a[z]; // the whole line in quotes, to keep && for later
            string r = Try("{\"op\":\"add\",\"command\":" + Q(cmd) + ",\"dir\":" + Q(Environment.CurrentDirectory) + ",\"title\":" + Q(title) + ",\"tries\":" + n + "}"); if (r == null) return 1;
            Console.WriteLine(r.IndexOf("\"on\":true", StringComparison.Ordinal) >= 0 ? "Added. It runs when its turn comes." : "Added. Start the queue with: finishbell queue start"); return 0;
        }
        if (op == "start")
        {
            var b = new StringBuilder("{\"op\":\"start\""); for (int i = 2; i < a.Length; i++) if (a[i] == "--after") b.Append(",\"after\":true"); else if ((a[i] == "--at" || a[i] == "--end") && i + 1 < a.Length) b.Append(",\"" + a[i].Substring(2) + "\":" + Q(a[++i] == "nothing" ? "" : a[i])); else { Console.Error.WriteLine("Unknown option " + a[i]); return 2; }
            return Try(b.Append('}').ToString()) == null ? 1 : 0;
        }
        if (op == "stop" || op == "pause") return Try("{\"op\":\"pause\"}") == null ? 1 : 0; if (op == "clear") return Try("{\"op\":\"clear\",\"all\":true}") == null ? 1 : 0;
        if (op != "list" && op != "remove") { Console.Error.WriteLine("Try: finishbell queue add <command>, start, stop, clear, remove 2, or nothing to see it"); return 2; }
        string l = Send("GET", "/v1/queue", null, 3000); if (l == null) { Console.Error.WriteLine("Finishbell is not running."); return 1; }
        var items = Regex.Matches(l, "\\{\"id\":\"(\\w+)\",\"command\":\"((?:[^\"\\\\]|\\\\.)*)\",\"dir\":\"((?:[^\"\\\\]|\\\\.)*)\",\"title\":\"((?:[^\"\\\\]|\\\\.)*)\",\"state\":\"(\\w+)\",\"why\":\"((?:[^\"\\\\]|\\\\.)*)\"");
        if (op == "remove") { int w; if (a.Length < 3 || !int.TryParse(a[2], out w) || w < 1 || w > items.Count) { Console.Error.WriteLine("Which one? finishbell queue shows their numbers."); return 2; } return Try("{\"op\":\"remove\",\"id\":" + Q(items[w - 1].Groups[1].Value) + "}") == null ? 1 : 0; }
        if (items.Count == 0) Console.WriteLine("The queue is empty. Add to it with: finishbell queue add <command>"); int at = 0; foreach (Match m in items) Console.WriteLine((++at).ToString().PadLeft(3) + "  " + m.Groups[5].Value.PadRight(8) + "  " + Regex.Unescape(m.Groups[2].Value) + (m.Groups[6].Length > 0 ? "   (" + Regex.Unescape(m.Groups[6].Value) + ")" : "")); return 0;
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
        var stop = new Stopping(id);
        Func<string, string> job = extra => "{\"id\":" + Q(id) + ",\"title\":" + Q(title) + ",\"icon\":" + Q(icon) + ",\"key\":" + Q(Key(Environment.CurrentDirectory, line)) + ",\"pid\":" + Process.GetCurrentProcess().Id + ",\"window\":" + Native.OwnTerminal() + extra + "}";

        var si = new ProcessStartInfo(file, args) { UseShellExecute = false };
        si.EnvironmentVariables["FINISHBELL_JOB"] = id; if (piped) { si.RedirectStandardOutput = true; si.RedirectStandardError = true; }
        Console.CancelKeyPress += (s, e) => e.Cancel = true; // the command gets Ctrl+C too and decides for itself
        if (!piped) Native.Mark();
        Process p; try { p = Process.Start(si); } catch (System.ComponentModel.Win32Exception e) { Console.Error.WriteLine(exeName + ": " + e.Message); return 127; }
        Thread o = null, r = null; if (piped) { o = Tee(p.StandardOutput.BaseStream, Console.OpenStandardOutput(), parse); r = Tee(p.StandardError.BaseStream, Console.OpenStandardError(), parse, true); }

        string again = ",\"again\":{\"command\":" + Q(raw.Substring(t[k].At).Trim()) + ",\"dir\":" + Q(Environment.CurrentDirectory) + ",\"shell\":\"cmd\"}"; var ask = new Asking();
        var bar = piped ? null : TaskbarBar.Here(); var began = DateTime.UtcNow;
        bool ok = Send("POST", "/v1/activities", job(",\"state\":\"running\",\"stop\":true" + again + (then == null ? "" : ",\"then\":" + Q(then))), 1500) != null; string last = ""; int beat = 0;
        while (!p.WaitForExit(ok ? 350 : 2000))
        {
            if (stop.Asked) stop.Go(() => Native.Descendants((uint)Process.GetCurrentProcess().Id));
            if (!piped) parse.Screen(Native.Screen(60));
            string x = ",\"asks\":" + Q(piped ? ask.Look(parse.Open(), null) : ask.Look(Native.AtCursor, parse.Last(8))) + (blender ? "" : (parse.Progress >= 0 ? ",\"progress\":" + N(Math.Min(0.99, parse.Progress)) : "") + ",\"detail\":" + Q(parse.Detail ?? ""));
            if (bar != null && DateTime.UtcNow - began > TimeSpan.FromSeconds(3)) bar.Show(parse.Progress, !x.StartsWith(",\"asks\":\"\""));
            if (x != last || ++beat % 20 == 0) { last = x; ok = Send("POST", "/v1/activities", job(x), 1500) != null; }
        }
        p.WaitForExit(); if (bar != null) bar.Clear(); if (piped) { o.Join(2000); r.Join(2000); } else parse.Screen(Native.Screen(60));
        int code = p.ExitCode; if (stop.Asked && code != 0) { Send("DELETE", "/v1/activities/" + id, null, 1500); return code; } // ended by you: nothing to report
        bool good = Good(baseName, code); string made = null; if (good && baseName == "ffmpeg") try { made = Path.GetFullPath(t[t.Count - 1].V); if (!File.Exists(made)) made = null; } catch (Exception e) when (e is ArgumentException || e is NotSupportedException || e is PathTooLongException) { made = null; }
        Send("POST", "/v1/activities", job(",\"state\":" + (good ? "\"done\"" + (made == null ? "" : ",\"open\":" + Q(made)) : "\"failed\",\"detail\":" + Q(code == unchecked((int)0xC000013A) ? "Cancelled" : code < -1000 ? "Crashed" : parse.Why() ?? "Exit code " + code) + ",\"log\":" + Q(parse.Tail()))), 1500);
        return code;
    }

    /// <summary>Robocopy says with a number up to 7 what it copied. Everything else means failure by anything but 0.</summary>
    public static bool Good(string name, int code) { return code == 0 || name.Equals("robocopy", StringComparison.OrdinalIgnoreCase) && code > 0 && code < 8; }

    /// <summary>The same command in the same folder. That is what "usually takes 6 minutes" is about.</summary>
    public static string Key(string dir, string line) { return dir.TrimEnd('\\', '/').ToLowerInvariant() + "|" + line.Trim(); }

    static Thread Tee(Stream from, Stream to, Parser p, bool errors = false)
    {
        var th = new Thread(() =>
        {
            var b = new byte[4096]; int n; var dec = Console.OutputEncoding.GetDecoder(); var c = new char[8192];
            try { while ((n = from.Read(b, 0, b.Length)) > 0) { to.Write(b, 0, n); to.Flush(); int m = dec.GetChars(b, 0, n, c, 0); p.Feed(new string(c, 0, m), errors); } } catch (IOException) { }
        }) { IsBackground = true }; th.Start(); return th;
    }

    static string Which(string name)
    {
        if (name.IndexOfAny(Path.GetInvalidPathChars()) >= 0) return null;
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
    public bool Ffmpeg; public string Detail; double _dur; readonly List<string> _lines = new List<string>(), _errors = new List<string>(); readonly StringBuilder _cur = new StringBuilder(), _curError = new StringBuilder();
    static readonly Regex Dur = new Regex(@"Duration:\s*(\d+):(\d+):(\d+\.?\d*)"), Time = new Regex(@"time=\s*(\d+):(\d+):(\d+\.?\d*).*?(?:speed=\s*([\d.]+x))?", RegexOptions.RightToLeft),
        Pct = new Regex(@"(?<![\d.])(100(?:\.0+)?|\d{1,2}(?:\.\d+)?)\s?%", RegexOptions.RightToLeft), Frac = new Regex(@"(?<![\d/.:-])(\d{1,7})\s?(?:/|of)\s?(\d{1,7})(?![\d/.:-])", RegexOptions.RightToLeft);

    static readonly Regex Fps = new Regex(@"PROGRESS:\s*Frame Rate:\s*([\d.]+)"), AeFrame = new Regex(@"PROGRESS:\s*[\d:;]+\s*\((\d+)\)"), Size = new Regex(@"(?<![\d.])(\d+(?:\.\d+)?)\s?(?:[kKMG]i?B)?\s?/\s?(\d+(?:\.\d+)?)\s?[kKMG]i?B\b", RegexOptions.RightToLeft);
    static readonly Regex Bad = new Regex(@"\b(\w*Error|\w*Exception|error|fatal|exception|undefined|cannot|can't|could not|couldn't|not found|no such file|denied|failed|failure|panic(ked)?|out of memory|unable to|unexpected)\b", RegexOptions.IgnoreCase), Count = new Regex(@"\b(0 (errors?|failures?|failed)|\d+ (errors?|warnings?)( generated)?\.?$|npm (ERR!|error) (code|errno|A complete log))", RegexOptions.IgnoreCase);
    double _fps, _told = -1, _guess = -1;
    /// <summary>What a program says outright, in the code terminals have for it, counts for more than anything read from its text.</summary>
    public double Progress { get { return _told >= 0 ? _told : _guess; } set { _guess = value; } }
    static readonly Regex Code = new Regex(@"\x1B\]9;4;(\d)(?:;(\d{1,3})?)?(?:\a|\x1B\\)", RegexOptions.RightToLeft), Codes = new Regex(@"\x1B\][^\a\x1B]*(?:\a|\x1B\\)|\x1B\[[0-9;?]*[A-Za-z]");
    /// <summary>1 is a percentage, 2 the same after an error, 4 while paused; 3 is "busy, no idea how far" and 0 the end of it.</summary>
    string Plain(string s)
    {
        if (s.IndexOf('\x1B') < 0) return s; var c = Code.Match(s);
        if (c.Success) { int kind = c.Groups[1].Value[0] - '0'; _told = (kind == 1 || kind == 2 || kind == 4) && c.Groups[2].Success ? Math.Min(100, int.Parse(c.Groups[2].Value)) / 100.0 : -1; }
        return Codes.Replace(s, "");
    }

    public void Clear() { lock (_lines) { _lines.Clear(); _errors.Clear(); _cur.Clear(); _curError.Clear(); _dur = _fps = 0; Progress = _told = -1; Detail = null; } }

    /// <summary>The line that most likely says what went wrong, so nobody has to scroll for it.</summary>
    public string Why()
    {
        lock (_lines)
        {
            string pick = null; int best = 0;
            foreach (var x in Kept())
            {
                string l = Regex.Replace(x.Trim(), @"^(npm (ERR!|error)\s*|\[[^\]]{1,20}\]\s*|[>|│✖×✗]+\s*)+", ""); if (l.Length < 6 || Count.IsMatch(l) || !Bad.IsMatch(l)) continue;
                int score = Regex.IsMatch(l, @"\b(error|fatal|exception|panic(ked)?)\b\s*(\[?\w*\]?)?\s*:", RegexOptions.IgnoreCase) || Regex.IsMatch(l, @"^\w*(Error|Exception):") ? 3 : Regex.IsMatch(l, @"^\s*at ") ? 1 : 2;
                if (score > best) { best = score; pick = l; } // the first of the strongest kind: later errors usually follow from it
            }
            return pick == null ? null : pick.Length > 110 ? pick.Substring(0, 109) + "…" : pick;
        }
    }

    /// <summary>Errors come down a pipe of their own, often long before the rest, which programs hold back until they end. So they are also kept apart.</summary>
    public void Feed(string s, bool errors = false)
    {
        lock (_lines)
        {
            var cur = errors ? _curError : _cur; foreach (char c in s) if (c == '\n' || c == '\r') { Line(cur.ToString(), errors); cur.Clear(); } else cur.Append(c);
            if (cur.Length > 2) Read(Plain(cur.ToString()));
        }
    }
    void Line(string l, bool error) { l = Plain(l).TrimEnd(); if (l.Length == 0) return; if (error) { _errors.Add(l); if (_errors.Count > 40) _errors.RemoveAt(0); } _lines.Add(l); if (_lines.Count > 150) _lines.RemoveAt(0); Read(l); }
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
    public string Open() { lock (_lines) return Codes.Replace((_cur.Length > 0 ? _cur : _curError).ToString(), ""); }
    public List<string> Last(int n) { lock (_lines) { int k = Math.Min(n, _lines.Count); return _lines.GetRange(_lines.Count - k, k); } }
    public string Tail() { lock (_lines) { var k = Kept(); int n = Math.Min(120, k.Count); return string.Join("\n", k.GetRange(k.Count - n, n)); } }
    /// <summary>The last lines, with the errors put at the end when everything else has pushed them out.</summary>
    List<string> Kept()
    {
        int from = Math.Max(0, _lines.Count - 120); if (_errors.Count == 0 || _lines.IndexOf(_errors[_errors.Count - 1], from) >= 0) return _lines;
        var all = new List<string>(_lines); all.AddRange(_errors); return all;
    }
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

        var parse = new Parser(); var ask = new Asking(); string kind = Native.Ancestors() is var up && up.Count > 0 ? up[0].Value.ToLowerInvariant() : "", again = ""; string line = null, whole = "", dir = "", id = null, last = ""; int n = 0, after = 20, beat = 0; bool shown = false, skip = false; var clock = new Stopwatch(); Stopping stop = null; DateTime began = DateTime.UtcNow;
        Func<string, string> job = x => { var t = Program.Tokens(line); string b = Regex.Replace(Program.Leaf(t[0].V), @"\.\w{1,4}$", "").ToLowerInvariant(); return "{\"id\":" + Program.Q(id) + ",\"title\":" + Program.Q(Program.Title(b, line, t, 0)) + ",\"icon\":" + Program.Q(Program.Icon(line.ToLowerInvariant())) + (dir == "" ? "" : ",\"key\":" + Program.Q(Program.Key(dir, whole))) + ",\"pid\":" + pid + ",\"window\":" + Native.OwnTerminal() + x + "}"; };
        while (!over)
        {
            // Asleep until the shell says something, or until a command has run long enough to matter.
            bell.WaitOne(line == null || skip ? Timeout.Infinite : shown ? 500 : (int)Math.Max(50, after * 1000 - clock.ElapsedMilliseconds));
            if (shown && stop != null && stop.Asked) { stopped = true; stop.Go(() => Native.Descendants(pid, began)); }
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
                    skip = Skip(line); after = After(); stopped = shown = false; last = ""; id = "sh-" + pid + "-" + ++n; began = DateTime.UtcNow; parse.Clear(); parse.Ffmpeg = line.StartsWith("ffmpeg", StringComparison.OrdinalIgnoreCase); clock.Restart(); if (!skip) Native.Mark();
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
                    line = null; shown = false; if (stop != null) { stop.Dispose(); stop = null; }
                }
            }
            if (line == null || skip || stopped || clock.ElapsedMilliseconds < after * 1000L) continue;
            parse.Screen(Native.Screen(60));
            string now = ",\"asks\":" + Program.Q(ask.Look(Native.AtCursor, parse.Last(8))) + (parse.Progress >= 0 ? ",\"progress\":" + Program.N(Math.Min(0.99, parse.Progress)) : "") + ",\"detail\":" + Program.Q(parse.Detail ?? "");
            if (!shown) { if (stop == null) stop = new Stopping(id); shown = Program.Send("POST", "/v1/activities", job(",\"state\":\"running\",\"stop\":true" + again + ",\"elapsed\":" + Program.N(clock.Elapsed.TotalSeconds) + now), 1500) != null; if (!shown) { after += 30; continue; } last = now; }
            else if (now != last || ++beat % 40 == 0) { last = now; Program.Send("POST", "/v1/activities", job(now), 1500); }
        }
        return 0;
    }
}

/// <summary>The Stop button in the island. First it is as if you pressed Ctrl+C; what ignores that for a while is ended.</summary>
class Stopping : IDisposable
{
    readonly EventWaitHandle _bell; bool _asked; readonly Stopwatch _since = new Stopwatch(); bool _ended;
    public Stopping(string id) { _bell = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\Finishbell-stop-" + id); }
    public bool Asked { get { return _asked = _asked || _bell.WaitOne(0); } }
    public void Go(Func<List<uint>> all)
    {
        if (!_since.IsRunning) { _since.Start(); if (Native.CtrlC()) return; } else if (_ended || _since.ElapsedMilliseconds < 8000) return;
        _ended = true; foreach (uint p in all()) try { using (var x = Process.GetProcessById((int)p)) x.Kill(); } catch (Exception e) when (e is ArgumentException || e is InvalidOperationException || e is System.ComponentModel.Win32Exception) { }
    }
    public void Dispose() { _bell.Dispose(); }
}

/// <summary>
/// Follows a program somebody already started. A console program is watched from inside its own console, which shows its progress and its
/// last words; anything with a window of its own is left to the app, which knows how to tell when a window is done.
/// </summary>
static class Attach
{
    static string Name(Process p) { try { return p.ProcessName; } catch (InvalidOperationException) { return ""; } }
    static string Since(Process p) { try { return p.StartTime.ToShortTimeString(); } catch (Exception e) when (e is System.ComponentModel.Win32Exception || e is InvalidOperationException) { return ""; } }

    public static int Start(string[] a)
    {
        string what = null, title = null, then = null; for (int i = 1; i < a.Length; i++) if (a[i] == "--title" && i + 1 < a.Length) title = a[++i]; else if (a[i] == "--then" && i + 1 < a.Length) then = a[++i]; else if (what == null) what = a[i]; else { Console.Error.WriteLine("Unknown option " + a[i]); return 2; }
        if (what == null) { Console.Error.WriteLine("Try: finishbell attach ffmpeg     or its number from Task Manager: finishbell attach 4128"); return 2; }
        var found = new List<Process>(); int id, me = Process.GetCurrentProcess().Id;
        if (int.TryParse(what, out id)) try { found.Add(Process.GetProcessById(id)); } catch (ArgumentException) { } else found.AddRange(Process.GetProcessesByName(Regex.Replace(Program.Leaf(what), @"\.exe$", "", RegexOptions.IgnoreCase)));
        found.RemoveAll(x => x.Id == me || x.HasExited); if (found.Count == 0) { Console.Error.WriteLine("Nothing called \"" + what + "\" is running."); return 1; }
        // Most programs with several processes have one that started the others, and that is the one to wait for.
        if (found.Count > 1) { var up = Native.Parents(); var ids = new HashSet<int>(); foreach (var x in found) ids.Add(x.Id); found.RemoveAll(x => { uint q; return up.TryGetValue((uint)x.Id, out q) && ids.Contains((int)q); }); }
        if (found.Count > 1) { Console.Error.WriteLine("There are " + found.Count + " of them. Which one?"); foreach (var x in found) Console.Error.WriteLine("  finishbell attach " + x.Id + "     since " + Since(x) + (x.MainWindowTitle.Length > 0 ? "  " + x.MainWindowTitle : "")); return 2; }
        var p = found[0]; string name = Name(p); if (Program.Send("GET", "/v1/ping", null, 3000) == null) { Console.Error.WriteLine("Finishbell is not running."); return 1; }
        if (p.MainWindowHandle != IntPtr.Zero && !Native.HasConsole((uint)p.Id))
        {
            string r = Program.Send("POST", "/v1/watch", "{\"pid\":" + p.Id + (title == null ? "" : ",\"title\":" + Program.Q(title)) + (then == null ? "" : ",\"then\":" + Program.Q(then)) + "}", 5000);
            if (r == null) { Console.Error.WriteLine("That window cannot be followed."); return 1; } Console.WriteLine("Following " + (title ?? name) + ". You will hear when it is done."); return 0;
        }
        // The rest happens out of sight, so this window can be closed.
        // Through the shell, it gets none of our handles: a script that waits for the end of our output must not wait for the helper.
        var si = new ProcessStartInfo(typeof(Program).Assembly.Location, "attached " + p.Id + " " + Convert.ToBase64String(Encoding.UTF8.GetBytes((title ?? "") + "\n" + (then ?? "")))) { UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden };
        using (var fine = new EventWaitHandle(false, EventResetMode.ManualReset, @"Local\Finishbell-attach-" + p.Id)) using (var x = Process.Start(si))
            for (int i = 0; !fine.WaitOne(100); i++) if (x.HasExited && !fine.WaitOne(0) || i > 100) { Console.Error.WriteLine(x.HasExited && x.ExitCode == 4 ? "It has just ended." : "Windows does not let that program be followed. It may run as administrator."); return 1; }
        Console.WriteLine("Following " + (title ?? name) + ". You will hear when it is done."); return 0;
    }

    public static int Follow(string[] a)
    {
        uint pid = uint.Parse(a[1]); var opt = Encoding.UTF8.GetString(Convert.FromBase64String(a[2])).Split('\n');
        IntPtr h = Native.Hold(pid); if (h == IntPtr.Zero) return 3;
        Process p; try { p = Process.GetProcessById((int)pid); } catch (ArgumentException) { return 4; }
        string name = Name(p), id = "at-" + pid, line = Native.CommandLine(h) ?? name; DateTime began; try { began = p.StartTime; } catch (Exception e) when (e is System.ComponentModel.Win32Exception || e is InvalidOperationException) { began = DateTime.Now; }
        var t = Program.Tokens(line); string title = opt[0].Length > 0 ? opt[0] : t.Count > 0 ? Program.Title(name.ToLowerInvariant(), name + line.Substring(t[0].End), Program.Tokens(name + line.Substring(t[0].End)), 0) : name;
        EventWaitHandle told; if (EventWaitHandle.TryOpenExisting(@"Local\Finishbell-attach-" + pid, out told)) using (told) told.Set(); bool over = false; bool seen = Native.Enter(pid, () => over = true); var parse = new Parser { Ffmpeg = name.Equals("ffmpeg", StringComparison.OrdinalIgnoreCase) }; var ask = new Asking();
        Func<string, string> job = x => "{\"id\":" + Program.Q(id) + ",\"title\":" + Program.Q(title) + ",\"icon\":" + Program.Q(Program.Icon((name + " " + line).ToLowerInvariant())) + ",\"pid\":" + Process.GetCurrentProcess().Id + ",\"window\":" + (seen ? Native.OwnTerminal() : p.MainWindowHandle.ToInt64()) + x + "}";
        bool ok = Program.Send("POST", "/v1/activities", job(",\"state\":\"running\",\"elapsed\":" + Program.N(Math.Max(1, (DateTime.Now - began).TotalSeconds)) + (opt[1].Length > 0 ? ",\"then\":" + Program.Q(opt[1]) : "")), 1500) != null; string last = ""; int beat = 0;
        while (!Native.Over(h, ok ? 400 : 2000) && !over)
        {
            if (seen) parse.Screen(Native.Screen(60)); string now = ",\"asks\":" + Program.Q(seen ? ask.Look(Native.AtCursor, parse.Last(8)) : "") + (parse.Progress >= 0 ? ",\"progress\":" + Program.N(Math.Min(0.99, parse.Progress)) : "") + ",\"detail\":" + Program.Q(parse.Detail ?? "");
            if (now != last || ++beat % 20 == 0) { last = now; ok = Program.Send("POST", "/v1/activities", job(now), 1500) != null; }
        }
        if (seen) parse.Screen(Native.Screen(60)); int code = Native.ExitCode(h);
        // Its window was closed, or somebody pressed Ctrl+C there: that is not news to anybody.
        if (over || code == unchecked((int)0xC000013A)) { Program.Send("DELETE", "/v1/activities/" + id, null, 1500); return 0; }
        Program.Send("POST", "/v1/activities", job(Program.Good(name, code) ? ",\"state\":\"done\"" : ",\"state\":\"failed\",\"detail\":" + Program.Q(code < -1000 ? "Crashed" : parse.Why() ?? "Exit code " + code) + ",\"log\":" + Program.Q(parse.Tail())), 1500); return 0;
    }
}

/// <summary>Windows Terminal shows progress on its tab and on the taskbar when a program asks for it. Most tools do not, so this does it for them.</summary>
sealed class TaskbarBar
{
    readonly IntPtr _out; string _last = ""; DateTime _at;
    TaskbarBar(IntPtr o) { _out = o; }
    public static TaskbarBar Here()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WT_SESSION")) || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("FINISHBELL_NO_TASKBAR"))) return null;
        uint mode; var h = GetStdHandle(-11); return GetConsoleMode(h, out mode) && SetConsoleMode(h, mode | 4) ? new TaskbarBar(h) : null;
    }
    public void Show(double progress, bool asks)
    {
        if (progress < 0) return; string now = (asks ? "4" : "1") + ";" + (int)Math.Round(Math.Min(1, progress) * 100); if (now == _last || DateTime.UtcNow - _at < TimeSpan.FromSeconds(1)) return; _last = now; _at = DateTime.UtcNow; Say(now);
    }
    public void Clear() { if (_last.Length > 0) Say("0;0"); }
    void Say(string s) { s = "\x1b]9;4;" + s + "\x1b\\"; uint n; WriteConsoleW(_out, s, (uint)s.Length, out n, IntPtr.Zero); }
    [DllImport("kernel32")] static extern IntPtr GetStdHandle(int n); [DllImport("kernel32")] static extern bool GetConsoleMode(IntPtr h, out uint m); [DllImport("kernel32")] static extern bool SetConsoleMode(IntPtr h, uint m); [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern bool WriteConsoleW(IntPtr h, string s, uint n, out uint w, IntPtr r);
}

static class Native
{
    // ---- other programs ----

    [DllImport("kernel32")] static extern bool GenerateConsoleCtrlEvent(uint what, uint group);
    [DllImport("kernel32")] static extern IntPtr OpenProcess(uint a, bool i, uint pid);
    [DllImport("kernel32")] static extern uint WaitForSingleObject(IntPtr h, uint ms);
    [DllImport("kernel32")] static extern bool GetExitCodeProcess(IntPtr h, out int code);
    delegate bool Ctrl(uint kind); [DllImport("kernel32")] static extern bool SetConsoleCtrlHandler(Ctrl c, bool add); static Ctrl _keep;
    [DllImport("ntdll")] static extern int NtQueryInformationProcess(IntPtr h, int what, IntPtr b, int n, out int got);
    /// <summary>Everything in this console hears it, as if it was typed there.</summary>
    public static bool CtrlC() { return GetConsoleWindow() != IntPtr.Zero && GenerateConsoleCtrlEvent(0, 0); }
    public static IntPtr Hold(uint pid) { return OpenProcess(0x101000, false, pid); }
    public static bool Over(IntPtr h, int ms) { return WaitForSingleObject(h, (uint)ms) == 0; }
    public static int ExitCode(IntPtr h) { int c; return GetExitCodeProcess(h, out c) ? c : 0; }
    public static string CommandLine(IntPtr h)
    {
        int n; IntPtr b = Marshal.AllocHGlobal(66000); try { if (NtQueryInformationProcess(h, 60, b, 66000, out n) != 0) return null; int len = Marshal.ReadInt16(b) & 0xFFFF; return Marshal.PtrToStringUni(Marshal.ReadIntPtr(b, IntPtr.Size), len / 2); } finally { Marshal.FreeHGlobal(b); }
    }
    /// <summary>Moves into the console of another program, to read what stands there. What is pressed there is not meant for us.</summary>
    public static bool Enter(uint pid, Action closed) { FreeConsole(); if (!AttachConsole(pid)) return false; _own = -1; _keep = k => { if (k >= 2) closed(); return true; }; SetConsoleCtrlHandler(_keep, true); return true; }
    public static bool HasConsole(uint pid) { FreeConsole(); bool yes = AttachConsole(pid); FreeConsole(); AttachConsole(uint.MaxValue); return yes; }
    public static Dictionary<uint, uint> Parents() { var d = new Dictionary<uint, uint>(); IntPtr s = CreateToolhelp32Snapshot(2, 0); var e = new PE { dwSize = (uint)Marshal.SizeOf(typeof(PE)) }; if (Process32FirstW(s, ref e)) do d[e.pid] = e.ppid; while (Process32NextW(s, ref e)); CloseHandle(s); return d; }
    /// <summary>What a process started, and what that started, but never ourselves. With a time, only what began after it.</summary>
    public static List<uint> Descendants(uint root, DateTime? since = null)
    {
        var up = Parents(); var l = new List<uint>(); var all = new Dictionary<uint, DateTime> { { root, since.HasValue ? since.Value.AddSeconds(-1) : Born(root) ?? DateTime.MinValue } }; uint me = (uint)Process.GetCurrentProcess().Id; bool more = true;
        while (more) { more = false; foreach (var k in up) { DateTime mother; DateTime? born; if (k.Key != me && k.Key != 0 && !all.ContainsKey(k.Key) && all.TryGetValue(k.Value, out mother) && (born = Born(k.Key)).HasValue && born.Value >= mother) { all.Add(k.Key, born.Value); l.Add(k.Key); more = true; } } } return l; // older than its parent: Windows has given an old number away again
    }
    static DateTime? Born(uint pid) { try { using (var p = Process.GetProcessById((int)pid)) return p.StartTime.ToUniversalTime(); } catch (Exception e) when (e is ArgumentException || e is InvalidOperationException || e is System.ComponentModel.Win32Exception) { return null; } }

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
