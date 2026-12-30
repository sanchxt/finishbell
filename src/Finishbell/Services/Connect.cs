using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Finishbell;

namespace Finishbell.Services;

/// <summary>
/// Adds and removes this app's entries in other tools' config. It only ever touches entries that point at
/// its own helper, keeps a dated backup, and refuses to write a file it could not fully understand.
/// </summary>
static class Connect
{
    static string Profile => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    public static string ClaudeHome => Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR") is { Length: > 0 } d ? d : Path.Combine(Profile, ".claude");
    public static string CodexHome => Environment.GetEnvironmentVariable("CODEX_HOME") is { Length: > 0 } d ? d : Path.Combine(Profile, ".codex");
    public static string ClaudeFile => Path.Combine(ClaudeHome, "settings.json");
    public static string CodexFile => Path.Combine(CodexHome, "hooks.json");
    static string KiloHome => Environment.GetEnvironmentVariable("KILO_CONFIG_DIR") is { Length: > 0 } d ? d : Path.Combine(Profile, ".config", "kilo");
    static string KiloFile => Path.Combine(KiloHome, "plugin", "finishbell.js");
    public static string Helper => Path.Combine(AppContext.BaseDirectory, "bin", "finishbell.exe");
    // ---- where the other agents keep their settings ----
    static string AgentRoot => Environment.GetEnvironmentVariable("FINISHBELL_AGENT_ROOT") is { Length: > 0 } d ? d : Profile;
    static string Under(string env, params string[] path) => Environment.GetEnvironmentVariable("FINISHBELL_AGENT_ROOT") is not { Length: > 0 } && Environment.GetEnvironmentVariable(env) is { Length: > 0 } d ? d : Path.Combine([AgentRoot, .. path]);
    static string CursorFile => Path.Combine(AgentRoot, ".cursor", "hooks.json");
    static string AntigravityFile => Path.Combine(AgentRoot, ".gemini", "config", "hooks.json");
    static string CopilotHome => Under("COPILOT_HOME", ".copilot");
    static string CopilotFile => Path.Combine(CopilotHome, "hooks", "finishbell.json");
    static string GeminiFile => Path.Combine(AgentRoot, ".gemini", "settings.json");
    static string QwenFile => Path.Combine(AgentRoot, ".qwen", "settings.json");
    static string OpenCodeHome => Under("OPENCODE_CONFIG_DIR", ".config", "opencode");
    static string OpenCodeFile => Path.Combine(OpenCodeHome, "plugins", "finishbell.js");
    static string DroidHooks => Path.Combine(AgentRoot, ".factory", "hooks.json");
    static string DroidFile => Path.Combine(AgentRoot, ".factory", "settings.json");
    static bool Folder(params string[] path) => Directory.Exists(Path.Combine([AgentRoot, .. path]));

    static string BlenderRoot => Environment.GetEnvironmentVariable("FINISHBELL_BLENDER_ROOT") is { Length: > 0 } d ? d : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Blender Foundation", "Blender");
    static string ShellRoot(Environment.SpecialFolder f) => Environment.GetEnvironmentVariable("FINISHBELL_SHELL_ROOT") is { Length: > 0 } d ? d : Environment.GetFolderPath(f);
    static string BashFile => Path.Combine(ShellRoot(Environment.SpecialFolder.UserProfile), ".bashrc");
    /// <summary>Windows PowerShell always; PowerShell 7 when it is there. Each has its own profile.</summary>
    static string[] PowerFiles()
    {
        string docs = ShellRoot(Environment.SpecialFolder.MyDocuments), seven = Path.Combine(docs, "PowerShell"); bool has = Directory.Exists(seven) || (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';').Any(p => p.Length > 0 && File.Exists(Path.Combine(p.Trim('"'), "pwsh.exe")));
        return [Path.Combine(docs, "WindowsPowerShell", "profile.ps1"), .. has ? new[] { Path.Combine(seven, "profile.ps1") } : []];
    }
    static bool HasBash => File.Exists(BashFile) || File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Git", "bin", "bash.exe")) || File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Git", "bin", "bash.exe"));
    // ---- creative and AI tools that load a file of ours ----

    static string Ours(params string[] path) => Path.Combine([AppContext.BaseDirectory, .. path]);
    static string Documents => Environment.GetEnvironmentVariable("FINISHBELL_TOOLS_ROOT") is { Length: > 0 } d ? Path.Combine(d, "Documents") : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
    static string UnrealDir => Path.Combine(Documents, "UnrealEngine", "Python"); // Unreal runs init_unreal.py from here in every project
    static bool HasUnreal
    {
        get
        {
            if (Directory.Exists(Path.Combine(Documents, "Unreal Projects")) || Directory.Exists(Path.Combine(Documents, "UnrealEngine"))) return true; if (Environment.GetEnvironmentVariable("FINISHBELL_TOOLS_ROOT") is { Length: > 0 }) return false;
            using var a = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\EpicGames\Unreal Engine"); using var b = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Epic Games\Unreal Engine\Builds"); return a?.GetSubKeyNames().Length > 0 || b?.ValueCount > 0;
        }
    }
    static IEnumerable<string> HoudiniDirs() => Directory.Exists(Documents) ? Directory.GetDirectories(Documents, "houdini*").Where(d => double.TryParse(Path.GetFileName(d)[7..], System.Globalization.CultureInfo.InvariantCulture, out double v) && v >= 18) : [];
    static string HoudiniFile(string d) => Path.Combine(d, "packages", "finishbell.json");

    /// <summary>
    /// ComfyUI can be anywhere. Its own app writes down where it put it; the portable version is found in the usual places or while it runs.
    /// Folders found once are remembered, so that it can be disconnected again when it is closed.
    /// </summary>
    static List<string> ComfyDirs()
    {
        var l = new List<string>(); string known = Path.Combine(Settings.Home, "comfyui.txt"), test = Environment.GetEnvironmentVariable("FINISHBELL_TOOLS_ROOT") ?? "";
        void Try(string? d) { try { if (d is { Length: > 3 } && File.Exists(Path.Combine(d, "main.py")) && Directory.Exists(Path.Combine(d, "custom_nodes")) && Directory.Exists(Path.Combine(d, "comfy")) && !l.Contains(Path.GetFullPath(d), StringComparer.OrdinalIgnoreCase)) l.Add(Path.GetFullPath(d)); } catch (Exception e) when (e is ArgumentException or NotSupportedException or IOException) { } }
        try { if (File.Exists(known)) foreach (var d in File.ReadAllLines(known)) Try(d); } catch (IOException) { }
        int before = l.Count;
        if (test.Length > 0) Try(Path.Combine(test, "ComfyUI"));
        else
        {
            string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            foreach (var f in new[] { Path.Combine(roaming, "Comfy Desktop", "installations.json"), Path.Combine(roaming, "ComfyUI", "config.json") })
                try { if (File.Exists(f)) foreach (var o in JsonNode.Parse(File.ReadAllText(f)) switch { JsonArray a => a.OfType<JsonObject>(), JsonObject one => [one], _ => [] }) foreach (var k in new[] { "installPath", "basePath" }) if (Hub.Str(o, k) is { Length: > 3 } d) { Try(d); Try(Path.Combine(d, "ComfyUI")); } }
                catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
            foreach (var r in DriveInfo.GetDrives().Where(d => d is { DriveType: DriveType.Fixed, IsReady: true }).Select(d => d.RootDirectory.FullName).Concat([home, Documents, Path.Combine(home, "Downloads"), Path.Combine(home, "Desktop")])) foreach (var n in new[] { "ComfyUI", @"ComfyUI_windows_portable\ComfyUI" }) Try(Path.Combine(r, n));
            // A portable one that runs now: its Python sits in a folder beside it, or inside it.
            foreach (var exe in Watch.PathsOf("python")) for (var (p, i) = (Path.GetDirectoryName(exe), 0); p is { Length: > 3 } && i < 4; p = Path.GetDirectoryName(p), i++) { Try(p); Try(Path.Combine(p, "ComfyUI")); }
        }
        if (l.Count > before) try { File.WriteAllLines(known, l); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return l;
    }
    static string ComfyNode(string d) => Path.Combine(d, "custom_nodes", "finishbell");
    public static string PythonPackage => Ours("python");

    const string AddonName = "finishbell_progress.py";

    // Status events run in the background so they never slow the agent; only a permission request is waited on.
    static readonly string[] ClaudeEvents = ["SessionStart", "UserPromptSubmit", "PreToolUse", "PostToolUse", "PostToolUseFailure", "Notification", "Stop", "StopFailure", "SessionEnd", "PermissionRequest"];
    static readonly string[] CodexEvents = ["SessionStart", "UserPromptSubmit", "PreToolUse", "PostToolUse", "Stop", "SessionEnd", "PermissionRequest"];

    // These agents wait for each hook, so they are asked for as few moments as the island needs.
    static readonly string[] CursorEvents = ["sessionStart", "beforeSubmitPrompt", "preToolUse", "afterAgentResponse", "stop", "sessionEnd"];
    static readonly string[] AntigravityEvents = ["SessionStart", "PreInvocation", "PreToolUse", "Stop"];
    static readonly string[] CopilotEvents = ["sessionStart", "userPromptSubmitted", "preToolUse", "postToolUse", "agentStop", "errorOccurred", "notification", "sessionEnd"];
    static readonly string[] GeminiEvents = ["SessionStart", "BeforeAgent", "BeforeTool", "AfterTool", "AfterAgent", "Notification", "SessionEnd"];
    static readonly string[] DroidEvents = ["SessionStart", "UserPromptSubmit", "PreToolUse", "PostToolUse", "Notification", "Stop", "SessionEnd"];

    public static JsonObject Status() => new()
    {
        ["cursor"] = One(Folder(".cursor"), Reads(CursorFile, o => Any(o["hooks"])), CursorFile),
        ["antigravity"] = One(Folder(".gemini", "config") || Folder(".gemini", "antigravity") || Folder(".antigravity"), Reads(AntigravityFile, o => o["finishbell"] != null), AntigravityFile),
        ["copilot"] = One(Directory.Exists(CopilotHome), File.Exists(CopilotFile), CopilotFile),
        ["gemini"] = One(File.Exists(GeminiFile), Has(GeminiFile), GeminiFile),
        ["opencode"] = One(Directory.Exists(OpenCodeHome), File.Exists(OpenCodeFile), OpenCodeFile),
        ["qwen"] = One(Folder(".qwen"), Has(QwenFile), QwenFile),
        ["droid"] = One(Folder(".factory"), Has(DroidFile) || Reads(DroidHooks, Any), DroidFile),
        ["claude"] = new JsonObject { ["found"] = Directory.Exists(ClaudeHome), ["on"] = Has(ClaudeFile), ["file"] = ClaudeFile, ["limits"] = HasStatusLine() },
        ["codex"] = new JsonObject { ["found"] = Directory.Exists(CodexHome), ["on"] = Has(CodexFile), ["file"] = CodexFile },
        ["kilo"] = new JsonObject { ["found"] = Directory.Exists(KiloHome), ["on"] = File.Exists(KiloFile), ["file"] = KiloFile },
        ["powershell"] = new JsonObject { ["found"] = true, ["on"] = PowerFiles().Any(HasLine), ["file"] = string.Join(", ", PowerFiles()) },
        ["bash"] = new JsonObject { ["found"] = HasBash, ["on"] = HasLine(BashFile), ["file"] = BashFile },
        ["comfyui"] = ComfyDirs() is var c && c.Count > 0 ? One(true, c.Any(d => Directory.Exists(ComfyNode(d))), string.Join(", ", c)) : One(false, false, ""),
        ["unreal"] = One(HasUnreal, File.Exists(Path.Combine(UnrealDir, "finishbell_unreal.py")), UnrealDir),
        ["houdini"] = One(HoudiniDirs().Any(), HoudiniDirs().Any(d => File.Exists(HoudiniFile(d))), string.Join(", ", HoudiniDirs())),
        ["python"] = new JsonObject { ["found"] = Directory.Exists(PythonPackage), ["file"] = PythonPackage },
        ["browser"] = new JsonObject { ["found"] = Directory.Exists(Browsers.Extension), ["on"] = Browsers.On, ["file"] = Browsers.Extension },
        ["blender"] = new JsonObject { ["found"] = BlenderDirs().Any(), ["on"] = BlenderDirs().Any(d => File.Exists(AddonPath(d))), ["file"] = string.Join(", ", BlenderDirs().Select(d => "Blender " + Path.GetFileName(d))) },
    };

    public static void Set(string what, bool on)
    {
        switch (what)
        {
            case "claude": Edit(ClaudeFile, o => Hooks(o, on ? ClaudeEvents : [], ClaudeHook)); if (!on) StatusLine(false); break;
            case "claude-limits": StatusLine(on); break;
            case "browser": Browsers.Connect(on); break;
            case "codex": Edit(CodexFile, o => Hooks(o, on ? CodexEvents : [], CodexHook)); break;
            case "kilo": Plugin(KiloFile, "kilo", on); break;
            case "opencode": Plugin(OpenCodeFile, "opencode", on); break;
            case "cursor": Edit(CursorFile, o => { if (on && o["version"] == null) o["version"] = 1; Flat(o, on ? CursorEvents : [], _ => new JsonObject { ["command"] = Bare(Helper) + " hook cursor", ["timeout"] = 5 }); if (o["hooks"] == null && o.Count == 1 && o["version"] != null) o.Remove("version"); }); break;
            case "antigravity": Edit(AntigravityFile, o => { o.Remove("finishbell"); if (on) o["finishbell"] = Bundle(); }); break;
            case "copilot":
                // Copilot reads every file in this folder, so this one is ours alone.
                if (!on) { if (File.Exists(CopilotFile)) File.Delete(CopilotFile); break; }
                var c = new JsonObject(); foreach (var ev in CopilotEvents) c[ev] = new JsonArray(new JsonObject { ["type"] = "command", ["exec"] = Helper, ["args"] = new JsonArray("hook", "copilot", ev), ["timeoutSec"] = 5 });
                Directory.CreateDirectory(Path.GetDirectoryName(CopilotFile)!); File.WriteAllText(CopilotFile, new JsonObject { ["version"] = 1, ["hooks"] = c }.ToJsonString(Neat)); break;
            case "gemini": Edit(GeminiFile, o => Hooks(o, on ? GeminiEvents : [], _ => new JsonObject { ["type"] = "command", ["command"] = Bare(Helper) + " hook gemini", ["timeout"] = 5000 })); break; // milliseconds here
            case "qwen": Edit(QwenFile, o => Hooks(o, on ? ClaudeEvents : [], ev => { var h = ClaudeHook(ev); h["args"] = new JsonArray("hook", "qwen"); return h; })); break;
            case "droid":
                // An event listed in hooks.json replaces the same one in settings.json, so each goes where yours already are.
                string[] there = []; if (File.Exists(DroidHooks)) Edit(DroidHooks, o => { Groups(o, [], DroidHook); there = [.. DroidEvents.Where(o.ContainsKey)]; Groups(o, on ? there : [], DroidHook); });
                Edit(DroidFile, o => Hooks(o, on ? [.. DroidEvents.Except(there)] : [], DroidHook)); break;
            case "powershell":
                if (on && Blocked()) throw new InvalidDataException("Windows blocks PowerShell scripts on this PC, so its profile cannot load. To allow your own scripts, run this in PowerShell and try again: Set-ExecutionPolicy -Scope CurrentUser RemoteSigned");
                string ps = ForShell("finishbell.ps1", "$env:LOCALAPPDATA", '\\'); foreach (var f in PowerFiles()) Line(f, on ? $"if (Test-Path -LiteralPath \"{ps}\") {{ . \"{ps}\" }} {Mark}" : null); break;
            case "bash": string sh = ForShell("finishbell.bash", "$LOCALAPPDATA", '/'); Line(BashFile, on ? $"[ -f \"{sh}\" ] && . \"{sh}\" {Mark}" : null); break;
            case "blender":
                foreach (var d in BlenderDirs())
                {
                    if (on) { Directory.CreateDirectory(Path.GetDirectoryName(AddonPath(d))!); File.Copy(Path.Combine(AppContext.BaseDirectory, "blender", AddonName), AddonPath(d), true); }
                    else File.Delete(AddonPath(d));
                }
                break;
            case "comfyui":
                foreach (var d in ComfyDirs())
                {
                    string n = ComfyNode(d);
                    if (on) { Directory.CreateDirectory(n); File.Copy(Ours("comfyui", "__init__.py"), Path.Combine(n, "__init__.py"), true); continue; }
                    // Only what we and Python put there is taken away again.
                    if (!Directory.Exists(n)) continue; File.Delete(Path.Combine(n, "__init__.py")); string cache = Path.Combine(n, "__pycache__"); if (Directory.Exists(cache)) Directory.Delete(cache, true); if (!Directory.EnumerateFileSystemEntries(n).Any()) Directory.Delete(n);
                }
                break;
            case "unreal":
                string add = Path.Combine(UnrealDir, "finishbell_unreal.py"), init = Path.Combine(UnrealDir, "init_unreal.py");
                if (on) { Directory.CreateDirectory(UnrealDir); File.Copy(Ours("unreal", "finishbell_unreal.py"), add, true); }
                if (on || File.Exists(init)) Line(init, on ? $"import finishbell_unreal  {Mark}" : null); // yours is kept, with one line more
                if (!on) File.Delete(add); break;
            case "houdini":
                foreach (var d in HoudiniDirs())
                    if (on) { Directory.CreateDirectory(Path.GetDirectoryName(HoudiniFile(d))!); File.WriteAllText(HoudiniFile(d), new JsonObject { ["env"] = new JsonArray(new JsonObject { ["HOUDINI_PATH"] = new JsonObject { ["value"] = Ours("houdini").Replace('\\', '/'), ["method"] = "prepend" } }) }.ToJsonString(Neat)); }
                    else File.Delete(HoudiniFile(d));
                break;
            default: throw new ArgumentException("unknown connection " + what);
        }
    }

    /// <summary>After an update: files of ours that other programs load are brought up to date where they are in use. Settings files are left as they are.</summary>
    public static void Refresh()
    {
        void Copy(string to, string text) { if (!File.Exists(to) || File.ReadAllText(to) == text) return; File.WriteAllText(to, text); Log.Write("refreshed " + to); }
        foreach (var (to, text) in Copies()) try { Copy(to, text()); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write("refresh: " + e.Message); }
        try { if (Browsers.On) Browsers.Connect(true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write("refresh browsers: " + e.Message); } // a new version may know the extension under more names
    }
    static IEnumerable<(string To, Func<string> Text)> Copies()
    {
        yield return (KiloFile, () => PluginText("kilo")); yield return (OpenCodeFile, () => PluginText("opencode")); yield return (Path.Combine(UnrealDir, "finishbell_unreal.py"), () => File.ReadAllText(Ours("unreal", "finishbell_unreal.py")));
        foreach (var d in BlenderDirs()) yield return (AddonPath(d), () => File.ReadAllText(Ours("blender", AddonName)));
        foreach (var d in ComfyDirs()) yield return (Path.Combine(ComfyNode(d), "__init__.py"), () => File.ReadAllText(Ours("comfyui", "__init__.py")));
    }

    /// <summary>So that no config is left pointing at a program that is gone.</summary>
    public static void DisconnectAll()
    {
        foreach (var w in new[] { "claude", "codex", "cursor", "antigravity", "copilot", "gemini", "opencode", "qwen", "droid", "kilo", "blender", "comfyui", "unreal", "houdini", "powershell", "bash", "browser" }) try { Set(w, false); } catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { Log.Write("disconnect: " + e.Message); }
    }

    /// <summary>Kilo and OpenCode load every file in their plugin folder, so this never edits a file of the user's.</summary>
    static void Plugin(string file, string ours, bool on)
    {
        if (!on) { if (File.Exists(file)) File.Delete(file); return; } Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, PluginText(ours));
    }
    static string PluginText(string ours) => File.ReadAllText(Ours(ours, "finishbell.js")).Replace("\"__HELPER__\"", JsonValue.Create(Helper).ToJsonString());
    static readonly JsonSerializerOptions Neat = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, TypeInfoResolver = Json.Default };
    static JsonObject One(bool found, bool on, string file) => new() { ["found"] = found, ["on"] = on, ["file"] = file };

    /// <summary>Antigravity keeps hooks in named bundles. This one is ours. Its tool hooks sit one level deeper than the rest.</summary>
    static JsonObject Bundle()
    {
        var b = new JsonObject();
        foreach (var ev in AntigravityEvents) { var h = new JsonObject { ["type"] = "command", ["command"] = Bare(Helper, true) + " hook antigravity " + ev, ["timeout"] = 5 }; b[ev] = new JsonArray(ev == "PreToolUse" ? new JsonObject { ["matcher"] = "", ["hooks"] = new JsonArray(h) } : h); }
        return b;
    }
    static JsonObject DroidHook(string ev) => new() { ["type"] = "command", ["command"] = Bare(Helper, true) + " hook droid", ["timeout"] = 5 };

    static IEnumerable<string> BlenderDirs() => Directory.Exists(BlenderRoot) ? Directory.GetDirectories(BlenderRoot).Where(d => double.TryParse(Path.GetFileName(d), System.Globalization.CultureInfo.InvariantCulture, out double v) && v >= 3.6) : [];
    static string AddonPath(string dir) => Path.Combine(dir, "scripts", "startup", AddonName);

    static JsonObject ClaudeHook(string ev)
    {
        // Exec form: no shell in between, so nothing in the path needs quoting.
        var h = new JsonObject { ["type"] = "command", ["command"] = Helper, ["args"] = new JsonArray("hook", "claude") };
        if (ev == "PermissionRequest") h["timeout"] = 600; else if (ev is not "SessionEnd") h["async"] = true;
        return h;
    }
    /// <summary>
    /// Codex hands the line to PowerShell, or to cmd on some setups. A path without spaces or quotes means the same
    /// in both, so a folder like "John Doe" is written in its short form; "&amp;" is the fallback where Windows has no short names.
    /// </summary>
    static string Bare(string path, bool cmd = false)
    {
        static bool Plain(string p) => p.All(c => char.IsAsciiLetterOrDigit(c) || c is '\\' or ':' or '.' or '-' or '_' or '~');
        if (Plain(path)) return path;
        // Only the folder is shortened: the program keeps its name, so its entries can be recognised later.
        var b = new char[600]; uint n = Win.GetShortPathNameW(Path.GetDirectoryName(path)!, b, 600); string d = new(b, 0, (int)Math.Min(n, 599));
        if (n is > 0 and < 599 && Plain(d)) return Path.Combine(d, Path.GetFileName(path));
        return cmd ? $"\"{path}\"" : "& '" + path.Replace("'", "''") + "'";
    }
    static JsonObject CodexHook(string ev)
    {
        var h = new JsonObject { ["type"] = "command", ["command"] = Bare(Helper) + " hook codex" };
        if (ev == "PermissionRequest") h["timeout"] = 600; else if (ev is not "SessionEnd") { h["async"] = true; h["timeout"] = 10; } else h["timeout"] = 3;
        return h;
    }

    static bool Ours(JsonNode? hook) => hook is JsonObject h && Hub.Str(h, "command") is { } c && c.Contains("finishbell.exe", StringComparison.OrdinalIgnoreCase)
        && (c.Contains(" hook ", StringComparison.Ordinal) || h["args"] is JsonArray { Count: > 0 } a && a[0]?.GetValueKind() == JsonValueKind.String && a[0]!.GetValue<string>() == "hook");

    static void Hooks(JsonObject root, string[] events, Func<string, JsonObject> make)
    {
        if (root["hooks"] is not null and not JsonObject) throw new InvalidDataException("\"hooks\" is not an object");
        if (root["hooks"] is not JsonObject hooks) { if (events.Length == 0) return; root["hooks"] = hooks = []; }
        Groups(hooks, events, make); if (events.Length == 0 && hooks.Count == 0) root.Remove("hooks");
    }

    /// <summary>Cursor lists its hooks directly under each event.</summary>
    static void Flat(JsonObject root, string[] events, Func<string, JsonObject> make)
    {
        if (root["hooks"] is not null and not JsonObject) throw new InvalidDataException("\"hooks\" is not an object");
        if (root["hooks"] is not JsonObject hooks) { if (events.Length == 0) return; root["hooks"] = hooks = []; }
        foreach (var ev in hooks.Select(e => e.Key).ToList()) if (hooks[ev] is JsonArray l && l.Any(Ours)) { foreach (var h in l.Where(Ours).ToList()) l.Remove(h); if (l.Count == 0) hooks.Remove(ev); }
        foreach (var ev in events) { if (hooks[ev] is not null and not JsonArray) throw new InvalidDataException($"hooks.{ev} is not a list"); if (hooks[ev] is not JsonArray l) hooks[ev] = l = []; l.Add(make(ev)); }
        if (events.Length == 0 && hooks.Count == 0) root.Remove("hooks");
    }

    static void Groups(JsonObject hooks, string[] events, Func<string, JsonObject> make)
    {
        // Remove ours first, so connecting twice or after moving the app never leaves duplicates.
        foreach (var ev in hooks.Select(e => e.Key).ToList())
        {
            if (hooks[ev] is not JsonArray groups) continue; bool touched = false;
            foreach (var g in groups.OfType<JsonObject>().ToList())
                if (g["hooks"] is JsonArray list && list.Any(Ours))
                {
                    foreach (var h in list.Where(Ours).ToList()) list.Remove(h); touched = true; if (list.Count == 0) groups.Remove(g);
                }
            if (touched && groups.Count == 0) hooks.Remove(ev);
        }
        foreach (var ev in events)
        {
            if (hooks[ev] is not null and not JsonArray) throw new InvalidDataException($"hooks.{ev} is not a list");
            if (hooks[ev] is not JsonArray groups) hooks[ev] = groups = [];
            groups.Add(new JsonObject { ["hooks"] = new JsonArray(make(ev)) });
        }
    }

    /// <summary>Whether any entry points at our helper, in either layout.</summary>
    static bool Any(JsonNode? hooks) => hooks is JsonObject h && h.Any(e => e.Value is JsonArray a && a.Any(x => Ours(x) || x is JsonObject g && g["hooks"] is JsonArray l && l.Any(Ours)));
    static bool Reads(string file, Func<JsonObject, bool> test) { try { return File.Exists(file) && JsonNode.Parse(File.ReadAllText(file)) is JsonObject o && test(o); } catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return false; } }

    static bool Has(string file) => Reads(file, o => Any(o["hooks"]));

    // ---- Claude's usage limits only reach a status line, so ours wraps whatever is there and passes it through ----

    static bool HasStatusLine() { try { return Hub.Str(JsonNode.Parse(File.ReadAllText(ClaudeFile))?["statusLine"], "command")?.Contains("finishbell.exe") == true; } catch { return false; } }

    static void StatusLine(bool on)
    {
        if (on == HasStatusLine()) return; var keep = Path.Combine(Settings.Home, "statusline.json");
        if (on)
            Edit(ClaudeFile, o =>
            {
                Directory.CreateDirectory(Settings.Home); File.WriteAllText(keep, (o["statusLine"] ?? new JsonObject()).ToJsonString());
                var next = o["statusLine"]?.DeepClone() as JsonObject ?? new JsonObject { ["type"] = "command" };
                next["command"] = $"\"{Helper.Replace('\\', '/')}\" hook statusline"; o["statusLine"] = next;
            });
        else
            Edit(ClaudeFile, o =>
            {
                JsonNode? old = null; try { old = JsonNode.Parse(File.ReadAllText(keep)); } catch { }
                if (old is JsonObject { Count: > 0 }) o["statusLine"] = old; else o.Remove("statusLine");
            });
    }

    // ---- one line in a shell's own startup file ----

    const string Mark = "# Added by Finishbell";

    /// <summary>The path as that shell should see it. Under the user's own folder it goes through a variable, so a name like José never has to be spelled out.</summary>
    static string ForShell(string file, string local, char slash)
    {
        string p = Path.Combine(AppContext.BaseDirectory, "shell", file), root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (p.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase)) p = local + p[root.Length..]; else if (p.Contains('$') || p.Contains('`')) throw new InvalidDataException("Finishbell's own folder has a character in its name that a shell would misread.");
        if (!p.All(char.IsAscii)) throw new InvalidDataException("Finishbell's own folder has a character in its name that a shell could misread."); return p.Replace('\\', slash);
    }
    static bool HasLine(string f) { try { return File.Exists(f) && Decode(File.ReadAllBytes(f)).Text.Contains(Mark, StringComparison.Ordinal); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; } }
    /// <summary>These files come in any encoding. Latin-1 maps every byte to itself, so what is not ours goes back exactly as it was.</summary>
    static (string Text, Encoding Enc) Decode(byte[] b) { var e = b is [0xFF, 0xFE, ..] ? Encoding.Unicode : b is [0xFE, 0xFF, ..] ? Encoding.BigEndianUnicode : Encoding.Latin1; return (e.GetString(b), e); }

    static void Line(string file, string? line)
    {
        bool exists = File.Exists(file); var raw = exists ? File.ReadAllBytes(file) : []; var (text, enc) = Decode(raw); string nl = text.Contains("\r\n") || !exists && !file.EndsWith("bashrc", StringComparison.Ordinal) ? "\r\n" : "\n";
        string kept = string.Concat(System.Text.RegularExpressions.Regex.Split(text, "(?<=\n)").Where(l => !l.Contains(Mark, StringComparison.Ordinal))), next = kept;
        if (line != null) next = kept + (kept.Length > 0 && !kept.EndsWith('\n') ? nl : "") + line + nl; if (next == text) return;
        if (exists) { var dir = Path.Combine(Settings.Home, "backups"); Directory.CreateDirectory(dir); File.Copy(file, Path.Combine(dir, $"{Path.GetFileName(Path.GetDirectoryName(file))}-{Path.GetFileName(file)}.{DateTime.Now:yyyyMMdd-HHmmssfff}.bak"), false); }
        else Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        if (next.Trim().Length == 0 && line == null) { if (exists && kept.Length == 0) File.Delete(file); else File.WriteAllBytes(file, enc.GetBytes(next)); }
        else try { File.WriteAllBytes(file, enc.GetBytes(next)); } catch { if (exists) File.WriteAllBytes(file, raw); throw; }
        Log.Write("edited " + file);
    }

    /// <summary>With scripts switched off, a profile would only greet every new window with an error.</summary>
    static bool Blocked()
    {
        foreach (var (root, key, name) in new[] { (Microsoft.Win32.Registry.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\PowerShell", "ExecutionPolicy"), (Microsoft.Win32.Registry.CurrentUser, @"SOFTWARE\Policies\Microsoft\Windows\PowerShell", "ExecutionPolicy"), (Microsoft.Win32.Registry.CurrentUser, @"SOFTWARE\Microsoft\PowerShell\1\ShellIds\Microsoft.PowerShell", "ExecutionPolicy"), (Microsoft.Win32.Registry.LocalMachine, @"SOFTWARE\Microsoft\PowerShell\1\ShellIds\Microsoft.PowerShell", "ExecutionPolicy") })
            using (var k = root.OpenSubKey(key)) if (k?.GetValue(name) is string v && !v.Equals("Undefined", StringComparison.OrdinalIgnoreCase)) return v.Equals("Restricted", StringComparison.OrdinalIgnoreCase) || v.Equals("AllSigned", StringComparison.OrdinalIgnoreCase);
        return true; // never set: Windows' own default is Restricted
    }

    // ---- careful file editing ----

    static void Edit(string file, Action<JsonObject> change)
    {
        bool exists = File.Exists(file); string text = ""; bool bom = false;
        if (exists) { var raw = File.ReadAllBytes(file); bom = raw is [0xEF, 0xBB, 0xBF, ..]; text = new UTF8Encoding(false, true).GetString(raw, bom ? 3 : 0, raw.Length - (bom ? 3 : 0)); }
        JsonObject root;
        try { root = text.Trim().Length == 0 ? [] : JsonNode.Parse(text) as JsonObject ?? throw new JsonException(); }
        catch (JsonException) { throw new InvalidDataException($"{file} is not plain JSON, so it was left alone."); }
        string before = root.ToJsonString(); change(root); if (root.ToJsonString() == before) return;
        if (!exists && root.Count == 0) return;

        if (exists)
        {
            var dir = Path.Combine(Settings.Home, "backups"); Directory.CreateDirectory(dir);
            File.Copy(file, Path.Combine(dir, $"{Path.GetFileName(Path.GetDirectoryName(file))}-{Path.GetFileName(file)}.{DateTime.Now:yyyyMMdd-HHmmssfff}.bak"), false);
        }
        else Directory.CreateDirectory(Path.GetDirectoryName(file)!);

        var ind = text.Split('\n').Skip(1).Select(l => l[..(l.Length - l.TrimStart(' ', '\t').Length)]).FirstOrDefault(l => l.Length > 0) ?? "  ";
        var opt = new JsonSerializerOptions { WriteIndented = true, IndentCharacter = ind[0], IndentSize = Math.Min(ind.Length, 8), NewLine = text.Contains("\r\n") ? "\r\n" : "\n", Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, TypeInfoResolver = Json.Default };
        string outText = root.ToJsonString(opt) + (text.EndsWith('\n') || !exists ? opt.NewLine : "");
        _ = JsonNode.Parse(outText);
        // Written in place, not swapped, so a file that is a link into someone's dotfiles stays a link.
        try { File.WriteAllText(file, outText, new UTF8Encoding(bom)); }
        catch { if (exists) File.WriteAllText(file, text, new UTF8Encoding(bom)); throw; }
        Log.Write("edited " + file);
    }
}
