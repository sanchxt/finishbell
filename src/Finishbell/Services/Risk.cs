using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Finishbell.Services;

/// <summary>
/// Says in one line what is hard to undo about something an agent asks for. It reads the command the way a shell would, so a word that is
/// only text ("echo rm -rf") does not count, and it never says that something is safe: no line only means that nothing known was found.
/// </summary>
static partial class Risk
{
    /// <param name="Level">1: good to know. 2: hard or impossible to undo.</param>
    public readonly record struct Say(int Level, string Line);

    public static Say? Of(string tool, JsonObject input, string cwd)
    {
        string? S(string k) => Hub.Str(input, k); string file = S("file_path") ?? S("notebook_path") ?? "";
        try
        {
            return tool switch
            {
                "Bash" or "PowerShell" or "Monitor" when S("command") is { } c => Command(c, tool == "PowerShell" || Power().IsMatch(c), cwd),
                "Edit" or "Write" or "NotebookEdit" when file.Length > 0 => File(file, cwd),
                "apply_patch" when S("command") is { } p => Worst(Patch().Matches(p).Select(m => m.Groups[1].Value.StartsWith('D') ? new Say(1, $"Deletes {Short(m.Groups[2].Value.Trim())}") : File(m.Groups[2].Value.Trim(), cwd))),
                _ when tool.StartsWith("mcp__", StringComparison.Ordinal) => Named(tool.Split("__")[^1]), _ => null,
            };
        }
        catch (Exception e) when (e is ArgumentException or IndexOutOfRangeException or InvalidOperationException or RegexMatchTimeoutException) { Log.Write("risk: " + e.Message); return null; }
    }
    static Say? Worst(IEnumerable<Say?> l) { Say? w = null; foreach (var s in l) if (s is { } x && x.Level > (w?.Level ?? 0)) w = x; return w; }

    [GeneratedRegex(@"\b(Get|Set|New|Remove|Clear|Copy|Move|Start|Stop|Restart|Invoke|Test|Select|Where|ForEach|Out|Write|Format|Import|Export|Add|Register|Unregister|Expand|Compress|Rename)-[A-Z][A-Za-z]+\b|\$env:|\$_\b|\$null\b")] private static partial Regex Power();
    [GeneratedRegex(@"^\*\*\* (Add|Update|Delete) File: (.+)$", RegexOptions.Multiline)] private static partial Regex Patch();
    static Say? Named(string leaf)
    {
        // The words it is made of: "delete_rows" and "deleteRows" say so, "undelete" and "dropdown" do not.
        var words = Regex.Matches(leaf, "[A-Z]?[a-z]+|[A-Z]+(?![a-z])").Select(m => m.Value.ToLowerInvariant()).ToList();
        if (words.Find(w => w is "delete" or "remove" or "destroy" or "drop" or "purge" or "wipe" or "erase") is { } a) return new(2, $"By its name, this tool can {a} something");
        return words.Find(w => w is "send" or "publish" or "post" or "deploy" or "pay" or "transfer" or "purchase" or "merge") is { } b ? new(1, $"By its name, this tool can {b} something outside this PC") : null;
    }

    // ---- files ----

    [GeneratedRegex(@"(^|[\\/])(\.env(\.(?!example|sample|template)[\w-]+)*|id_(rsa|ed25519|ecdsa|dsa)|[\w.-]+\.(pem|pfx|p12|ppk|kdbx)|\.npmrc|\.pypirc|\.netrc|_netrc|\.git-credentials|credentials(\.json)?|Login Data|\.aws[\\/]\w+|\.ssh[\\/](?!known_hosts)\w+|secrets?\.(json|ya?ml|toml|env))$", RegexOptions.IgnoreCase)] private static partial Regex Secret();
    [GeneratedRegex(@"(^|[\\/])(\.bashrc|\.bash_profile|\.profile|\.zshrc|(Microsoft\.PowerShell_)?profile\.ps1|\.git[\\/]hooks[\\/][\w-]+|\.husky[\\/][\w-]+)$", RegexOptions.IgnoreCase)] private static partial Regex Starts();
    [GeneratedRegex(@"(^|[\\/])\.(claude[\\/]settings(\.local)?\.json|claude\.json|codex[\\/](config\.toml|hooks\.json)|cursor[\\/](hooks|mcp)\.json|gemini[\\/]settings\.json)$|(^|[\\/])\.mcp\.json$", RegexOptions.IgnoreCase)] private static partial Regex Own();

    static Say? File(string f, string cwd)
    {
        if (Own().IsMatch(f)) return new(2, "Changes what coding agents may do or run on this PC"); if (Starts().IsMatch(f)) return new(2, $"{Leaf(f)} runs by itself later, so this decides what runs then");
        if (Secret().IsMatch(f)) return new(1, $"{Leaf(f)} may hold passwords or keys"); if (Regex.IsMatch(f, @"(^|[\\/])\.github[\\/]workflows[\\/]", RegexOptions.IgnoreCase)) return new(1, "Changes what GitHub runs after a push");
        return Outside(f, cwd) ? new(1, "Changes a file outside this project") : null;
    }
    static bool Outside(string f, string cwd)
    {
        if (cwd.Length < 4) return false; f = Win32(f); cwd = Win32(cwd).TrimEnd('\\'); if (!Path.IsPathRooted(f)) f = Path.Combine(cwd, f); f = Path.GetFullPath(f); string temp = Path.GetTempPath().TrimEnd('\\');
        return !(f + "\\").StartsWith(cwd + "\\", StringComparison.OrdinalIgnoreCase) && !f.StartsWith(temp, StringComparison.OrdinalIgnoreCase);
    }
    /// <summary>/d/work and D:/work are the same place.</summary>
    static string Win32(string p) => (p is ['/', _, '/', ..] && char.IsAsciiLetter(p[1]) ? p[1] + ":" + p[2..] : p).Replace('/', '\\');
    static string Leaf(string p) { p = p.TrimEnd('\\', '/'); return p[(p.LastIndexOfAny(['\\', '/']) + 1)..]; }
    static string Short(string p) => p.Length <= 46 ? p : "…" + p[^45..];

    // ---- reading a command line ----

    sealed class Word { public string Text = ""; public bool Dynamic, Quoted; }
    sealed class Cmd { public readonly List<Word> Words = []; public Cmd? Before; public readonly List<string> Inner = []; public string Doc = ""; public readonly List<string> Into = []; }

    static List<Cmd> Read(string s, bool power)
    {
        var all = new List<Cmd>(); var c = new Cmd(); Word? w = null; int i = 0; bool into = false; var docs = new List<(string End, bool Dash, Cmd For)>(); s = s.Replace("\r\n", "\n");
        void Flush() { if (w == null) return; if (into) c.Into.Add(w.Text); else c.Words.Add(w); w = null; into = false; }
        void Next(bool pipe) { Flush(); into = false; var old = c; if (c.Words.Count > 0 || c.Inner.Count > 0) all.Add(c); c = new Cmd { Before = pipe ? old : null }; }
        int Close(int from, char open, char shut) { int d = 1, k = from; char q = '\0'; for (; k < s.Length; k++) { char x = s[k]; if (q != 0) { if (x == q) q = '\0'; else if (x == '\\' && q == '"' && !power) k++; } else if (x is '\'' or '"') q = x; else if (x == '\\' && !power) k++; else if (x == open) d++; else if (x == shut && --d == 0) return k; } return s.Length; }
        while (i < s.Length)
        {
            char x = s[i];
            if (x == '\n')
            {
                Next(false); i++;
                foreach (var (end, dash, to) in docs) { var b = new StringBuilder(); while (i < s.Length) { int e = s.IndexOf('\n', i); if (e < 0) e = s.Length; string l = s[i..e]; i = Math.Min(s.Length, e + 1); if ((dash ? l.TrimStart('\t') : l).TrimEnd() == end) break; b.Append(l).Append('\n'); } to.Doc += b; }
                docs.Clear(); continue;
            }
            if (char.IsWhiteSpace(x)) { Flush(); i++; continue; }
            if (x == '#' && w == null) { while (i < s.Length && s[i] != '\n') i++; continue; }
            if (power && x == '@' && i + 2 < s.Length && s[i + 1] is '\'' or '"' && s[i + 2] == '\n') { string end = "\n" + s[i + 1] + "@"; int e = s.IndexOf(end, i, StringComparison.Ordinal); if (e < 0) e = s.Length; w ??= new() { Quoted = true }; w.Text += s[Math.Min(i + 3, e)..e]; i = Math.Min(s.Length, e + 3); continue; }
            if (x == '\\' && !power && i + 1 < s.Length) { char n = s[i + 1]; if (n == '\n') { i += 2; continue; } w ??= new(); if (char.IsLetterOrDigit(n) || n is '.' or '_') { w.Text += x; i++; } else { w.Text += n; i += 2; } continue; } // a Windows path keeps its slashes
            if (x == '`' && power) { if (i + 1 < s.Length && s[i + 1] == '\n') { i += 2; continue; } w ??= new(); if (i + 1 < s.Length) w.Text += s[i + 1]; i += 2; continue; }
            if (x == '`') { int e = s.IndexOf('`', i + 1); if (e < 0) e = s.Length; w ??= new(); w.Dynamic = true; c.Inner.Add(s[(i + 1)..e]); w.Text += s[i..Math.Min(s.Length, e + 1)]; i = e + 1; continue; }
            if (x == '\'') { int e = s.IndexOf('\'', i + 1); if (e < 0) e = s.Length; w ??= new(); w.Quoted = true; w.Text += s[(i + 1)..e]; i = e + 1; continue; }
            if (x == '"')
            {
                w ??= new(); w.Quoted = true; i++;
                while (i < s.Length && s[i] != '"')
                {
                    if (s[i] == '\\' && !power && i + 1 < s.Length && s[i + 1] is '"' or '\\' or '$' or '`') { w.Text += s[i + 1]; i += 2; continue; }
                    if (power && s[i] == '`' && i + 1 < s.Length) { w.Text += s[i + 1]; i += 2; continue; }
                    if (s[i] == '$' && i + 1 < s.Length && s[i + 1] == '(') { int e = Close(i + 2, '(', ')'); c.Inner.Add(s[(i + 2)..e]); w.Dynamic = true; w.Text += s[i..Math.Min(s.Length, e + 1)]; i = e + 1; continue; }
                    if (s[i] == '`') { int e = s.IndexOf('`', i + 1); if (e < 0) e = s.Length; c.Inner.Add(s[(i + 1)..e]); w.Dynamic = true; w.Text += s[i..Math.Min(s.Length, e + 1)]; i = e + 1; continue; }
                    if (s[i] == '$') w.Dynamic = true; w.Text += s[i++];
                }
                i++; continue;
            }
            if (x == '$')
            {
                w ??= new(); w.Dynamic = true;
                if (i + 1 < s.Length && s[i + 1] is '(' or '{') { bool run = s[i + 1] == '('; int e = Close(i + 2, s[i + 1], run ? ')' : '}'); if (run) c.Inner.Add(s[(i + 2)..e]); w.Text += s[i..Math.Min(s.Length, e + 1)]; i = e + 1; continue; }
                w.Text += x; i++; continue;
            }
            if (x == '<' && !power)
            {
                if (s.AsSpan(i).StartsWith("<<<")) { Flush(); i += 3; continue; }
                if (s.AsSpan(i).StartsWith("<<")) { Flush(); i += 2; bool dash = i < s.Length && s[i] == '-'; if (dash) i++; while (i < s.Length && s[i] is ' ' or '\t') i++; int a = i; while (i < s.Length && !char.IsWhiteSpace(s[i]) && s[i] is not (';' or '|' or '&' or ')' or '>')) i++; docs.Add((s[a..i].Trim('\'', '"', '\\'), dash, c)); continue; }
                if (i + 1 < s.Length && s[i + 1] == '(') { int e = Close(i + 2, '(', ')'); c.Inner.Add(s[(i + 2)..e]); w ??= new(); w.Dynamic = true; w.Text += "<(" + s[(i + 2)..e] + ")"; i = e + 1; continue; }
                Flush(); i++; continue;
            }
            if (x == '>') { if (w != null && w.Text is "1" or "2" or "*" && !w.Quoted) w = null; Flush(); i++; bool more = i < s.Length && s[i] == '>'; if (more) i++; if (i < s.Length && s[i] == '|') i++; if (i < s.Length && s[i] == '&') { i++; while (i < s.Length && (char.IsDigit(s[i]) || s[i] == '-')) i++; continue; } while (i < s.Length && s[i] is ' ' or '\t') i++; into = !more; if (more) { w = null; into = true; c.Into.Add(">>"); } continue; }
            if (x == '|') { bool or = i + 1 < s.Length && s[i + 1] == '|'; Next(!or); i += or || i + 1 < s.Length && s[i + 1] == '&' ? 2 : 1; continue; }
            if (x == '&') { if (i + 1 < s.Length && s[i + 1] == '>') { i++; continue; } Next(false); i += i + 1 < s.Length && s[i + 1] == '&' ? 2 : 1; continue; }
            if (x == ';') { Next(false); i++; continue; }
            if (x == '(' || x == ')') { if (w != null && x == '(' && !power) { w.Text += x; i++; continue; } if (power) { if (x == '(') { int e = Close(i + 1, '(', ')'); c.Inner.Add(s[(i + 1)..e]); w ??= new(); w.Dynamic = true; w.Text += s[i..Math.Min(s.Length, e + 1)]; i = e + 1; continue; } } Next(false); i++; continue; }
            if (power && x is '{' or '}') { if (x == '{') { int e = Close(i + 1, '{', '}'); c.Inner.Add(s[(i + 1)..e]); Flush(); i = e + 1; continue; } i++; continue; }
            w ??= new(); w.Text += x; i++;
        }
        Next(false); return all;
    }

    // ---- judging one ----

    static readonly HashSet<string> Prefix = new(StringComparer.OrdinalIgnoreCase) { "do", "then", "else", "elif", "if", "while", "until", "!", "{", "}", "time", "nohup", "command", "builtin", "exec", "nice", "stdbuf", "&", "return", "not" };
    static readonly HashSet<string> ShellNames = new(StringComparer.OrdinalIgnoreCase) { "bash", "sh", "zsh", "dash", "ksh", "powershell", "pwsh", "cmd", "iex", "invoke-expression" };
    static readonly HashSet<string> Gets = new(StringComparer.OrdinalIgnoreCase) { "curl", "wget", "iwr", "irm", "invoke-webrequest", "invoke-restmethod" };
    /// <summary>Folders that a build or an install makes again. Clearing them is everyday work.</summary>
    [GeneratedRegex(@"^(node_modules|dist|build|out|target|bin|obj|\.next|\.nuxt|\.turbo|\.cache|\.parcel-cache|\.vite|\.svelte-kit|\.output|__pycache__|\.pytest_cache|\.mypy_cache|\.ruff_cache|\.gradle|coverage|\.nyc_output|\.venv|venv|tmp|temp|\.tmp|logs?)$", RegexOptions.IgnoreCase)] private static partial Regex Remade();

    static Say? Command(string text, bool power, string cwd, int depth = 0)
    {
        if (depth > 4) return null; var found = new List<Say?>(); var cmds = Read(text, power); string here = cwd;
        foreach (var c in cmds)
        {
            foreach (var inner in c.Inner) found.Add(Command(inner, power, here, depth + 1));
            foreach (var f in c.Into) if (f.Length > 2 && f != ">>" && !Regex.IsMatch(f, @"^(/dev/|nul$|\$null$|\$)", RegexOptions.IgnoreCase)) found.Add(Own().IsMatch(f) || Starts().IsMatch(f) ? File(f, here) : null);
            var w = c.Words.ToList(); bool admin = false;
            while (w.Count > 0 && !w[0].Quoted && (Prefix.Contains(w[0].Text) || Regex.IsMatch(w[0].Text, @"^[A-Za-z_]\w*=") || w[0].Text is "env" or "sudo" or "doas" or "gsudo" or "xargs" or "timeout"))
            {
                string p = w[0].Text; w.RemoveAt(0); if (p is "sudo" or "doas" or "gsudo") admin = true;
                if (p is "sudo" or "env" or "xargs" or "timeout" or "nice" or "gsudo") while (w.Count > 0 && (w[0].Text.StartsWith('-') || p == "timeout" && Regex.IsMatch(w[0].Text, @"^\d+[smh]?$"))) { bool takes = w[0].Text is "-u" or "-g" or "-n" or "-P" or "-I" or "-L" or "-k" or "-s"; w.RemoveAt(0); if (takes && w.Count > 0) w.RemoveAt(0); }
            }
            if (admin) found.Add(new(1, "Runs with administrator rights")); if (w.Count == 0) continue;
            if (power && w.Count > 2 && w[0].Text.StartsWith('$') && w[1].Text is "=" or "+=") { w.RemoveRange(0, 2); if (w.Count == 0) continue; }
            string name = Regex.Replace(Leaf(w[0].Text), @"\.(exe|cmd|bat|ps1|com)$", "", RegexOptions.IgnoreCase).ToLowerInvariant(); var a = w.Skip(1).ToList();
            if (name is "cd" or "set-location" or "pushd" && a.Count > 0) { here = a[^1].Dynamic ? "" : Path.IsPathRooted(Win32(a[^1].Text)) ? Win32(a[^1].Text) : here.Length > 0 ? Path.Combine(here, Win32(a[^1].Text)) : ""; continue; }
            found.Add(Judge(name, w[0], a, c, here, power, depth));
        }
        return Worst(found);
    }

    static Say? Judge(string name, Word first, List<Word> a, Cmd c, string cwd, bool power, int depth)
    {
        bool Has(params string[] f) => a.Any(x => !x.Quoted && f.Contains(x.Text, StringComparer.Ordinal)); bool Flag(string letters) => a.Any(x => Regex.IsMatch(x.Text, "^-[A-Za-z]*[" + letters + "]"));
        bool Is(int i, params string[] v) => i < a.Count && v.Contains(a[i].Text, StringComparer.OrdinalIgnoreCase); string rest = string.Join(' ', a.Select(x => x.Text)); bool Rest(string rx) => Regex.IsMatch(rest, rx, RegexOptions.IgnoreCase); var plain = a.Where(x => !x.Text.StartsWith('-')).ToList();

        // A download that goes straight into a shell runs whatever the server sends.
        bool shell = ShellNames.Contains(name);
        if (shell && c.Before is { } b && Names(b).Any(Gets.Contains) && !plain.Any(p => !p.Quoted && Regex.IsMatch(p.Text, @"\.(sh|ps1|cmd|bat)$"))) return new(2, "Downloads a script and runs it right away, unseen");
        if (shell && c.Inner.Any(t => Read(t, power).Any(x => Names(x).Any(Gets.Contains)))) return new(2, "Downloads a script and runs it right away, unseen");
        if (name is "iex" or "invoke-expression" or "eval" && (a.Any(x => x.Dynamic) || a.Count == 0)) return new(1, "Runs text that is only put together while it runs, so it cannot be checked here");
        if (shell)
        {
            if (name is "powershell" or "pwsh" && a.Any(x => Regex.IsMatch(x.Text, @"^-e(nc?|ncodedcommand)?$|^-enc", RegexOptions.IgnoreCase))) return new(2, "Runs a command that is hidden in an encoded form");
            int at = a.FindIndex(x => name == "cmd" ? x.Text.Equals("/c", StringComparison.OrdinalIgnoreCase) || x.Text.Equals("/k", StringComparison.OrdinalIgnoreCase) || x.Text.Equals("//c", StringComparison.OrdinalIgnoreCase) : name is "powershell" or "pwsh" ? Regex.IsMatch(x.Text, "^-c(ommand)?$", RegexOptions.IgnoreCase) : Regex.IsMatch(x.Text, "^-[a-z]*c$"));
            if (at >= 0 && at + 1 < a.Count) return Command(name is "powershell" or "pwsh" or "cmd" ? string.Join(' ', a.Skip(at + 1).Select(x => x.Text)) : a[at + 1].Text, name is "powershell" or "pwsh" or "cmd", cwd, depth + 1);
            return c.Doc.Length > 0 ? Command(c.Doc, false, cwd, depth + 1) : null;
        }

        switch (name)
        {
            case "rm" or "rmdir" or "rd" or "del" or "erase" or "ri" or "remove-item" or "unlink" or "shred" or "rimraf" or "trash" or "npx" when name != "npx" || Is(0, "rimraf"):
                if (name == "trash") return null; if (name == "npx") a = [.. a.Skip(1)]; if (Rest(@"^(-\w+ )*(HK(LM|CU|CR)|HKEY_|Registry::)")) return new(2, "Deletes keys from the Windows registry"); if (Rest(@"\bEnv:|\bVariable:|\bFunction:")) return null;
                bool cmdly = a.Any(x => Regex.IsMatch(x.Text, "^/[sSqQfF]$")), deep = name is "rimraf" or "npx" || name is "rm" && a.Any(x => Regex.IsMatch(x.Text, "^-[a-zA-Z]{0,4}[rR][a-zA-Z]{0,4}$") && !Regex.IsMatch(x.Text, "^-(fo|er|co|pa|li|in|ex|wh|ve)", RegexOptions.IgnoreCase)) || a.Any(x => x.Text is "--recursive" || Regex.IsMatch(x.Text, "^/[sS]$")) || name is "ri" or "remove-item" or "rm" or "del" or "rd" or "rmdir" && a.Any(x => x.Text.Length > 1 && x.Text[0] == '-' && x.Text.Length > 3 && "-recurse".StartsWith(x.Text, StringComparison.OrdinalIgnoreCase)) || name is "ri" or "remove-item" && a.Any(x => x.Text.Equals("-r", StringComparison.OrdinalIgnoreCase));
                var what = a.Where(x => !(x.Text.StartsWith('-') && !x.Quoted) && !(cmdly && Regex.IsMatch(x.Text, "^/[a-zA-Z]$"))).SelectMany(x => power && !x.Quoted ? x.Text.Split(',') : [x.Text]).Where(t => t.Length > 0 && !(power && t is "SilentlyContinue" or "Ignore" or "Stop" or "Continue")).ToList();
                if (what.Count == 0 && c.Before != null) return new(2, "Deletes everything the step before it finds");
                return Delete(what, deep, name is "rmdir" or "rd" && !deep, cwd);
            case "find" when Rest(@"\s-delete\b"): return new(2, "Deletes every file it finds");
            case "find" when a.FindIndex(x => x.Text is "-exec" or "-execdir" or "-ok") is >= 0 and var at: { var sub = string.Join(' ', a.Skip(at + 1).TakeWhile(x => x.Text is not (";" or "+")).Select(x => x.Text)); return Regex.IsMatch(sub, @"^(sudo )?(rm|del|shred|unlink)\b") ? new(2, "Deletes everything it finds") : Command(sub, power, cwd, depth + 1); }
            case "git": return Git(a, cwd);
            case "format" when plain.Any(x => Regex.IsMatch(x.Text, "^[A-Za-z]:$")): case "format-volume" or "clear-disk" or "initialize-disk" or "remove-partition" or "diskpart": return new(2, "Erases a drive");
            case var n when n.StartsWith("mkfs", StringComparison.Ordinal): return new(2, "Erases a drive");
            case "dd" when Rest(@"\bof=(/dev/(?!null|stdout|zero)|\\\\)"): return new(2, "Writes straight onto a drive and erases what is there");
            case "robocopy" when Rest(@"(^|\s)/(mir|purge)\b"): return new(2, "Deletes files in the target that are not in the source");
            case "rsync" when Rest(@"(^|\s)--del(ete\S*)?\b"): return new(2, "Deletes files in the target that are not in the source");
            case "shutdown" when !Rest(@"^[/-]a\b"): case "restart-computer" or "stop-computer" or "reboot" or "poweroff" or "halt": return new(2, "Shuts down or restarts this PC");
            case "taskkill" or "stop-process" or "pkill" or "killall" or "kill" or "spps": return name == "kill" && (Has("-l") || Is(0, "-0")) ? null : new(1, "Closes programs without asking them to save");
            case "reg" when Is(0, "delete"): return new(2, "Deletes keys from the Windows registry"); case "reg" when Is(0, "add", "import", "restore"): return new(1, "Changes the Windows registry");
            case "remove-itemproperty" or "clear-itemproperty" when Rest(@"\b(HK(LM|CU|CR):|HKEY_|Registry::)"): return new(2, "Deletes values from the Windows registry");
            case "set-itemproperty" or "new-itemproperty" or "sp" when Rest(@"\b(HK(LM|CU|CR):|HKEY_|Registry::)"): return new(1, "Changes the Windows registry");
            case "schtasks" when Rest(@"/create\b"): case "register-scheduledtask" or "new-service": case "sc" when Is(0, "create", "config"): case "crontab" when !Has("-l"): return new(1, "Sets up something that keeps running later");
            case "set-mppreference" or "add-mppreference": case "netsh" when Rest(@"\b(advfirewall|firewall)\b"): case "set-netfirewallprofile" or "disable-netfirewallrule" or "new-netfirewallrule" or "set-netfirewallrule": return new(2, "Changes how Windows protects this PC");
            case "set-executionpolicy" when Rest(@"\b(bypass|unrestricted)\b") && !Rest(@"-Scope\s+Process\b"): return new(2, "Lets any PowerShell script run on this PC");
            case "icacls" when Rest(@"/(grant|reset|setowner|inheritance)"): case "takeown" or "set-acl": case "chown" when Flag("R"): return new(1, "Changes who may open these files"); case "chmod" when Rest(@"\b(0?777|a\+rwx)\b"): return new(1, "Lets everyone change these files");
            case "start-process" or "saps" when Rest(@"-Verb\s+RunAs\b"): case "runas": return new(1, "Runs with administrator rights");
            case "docker" or "podman": if (Is(0, "system", "volume") && Is(1, "prune", "rm") && (Is(0, "volume") || Rest("--volumes"))) return new(2, "Deletes Docker volumes with the data in them"); if (Is(0, "compose") && Rest(@"^compose\b.*\sdown\b.*\s(-v|--volumes)\b")) return new(2, "Deletes this project’s Docker volumes with the data in them"); if (Rest(@"^(system|image|container|builder) prune\b")) return new(1, "Deletes unused Docker images and containers"); return Is(0, "push") ? new(2, "Uploads an image to a registry") : null;
            case "docker-compose" when Rest(@"^(.*\s)?down\b.*\s(-v|--volumes)\b"): return new(2, "Deletes this project’s Docker volumes with the data in them");
            case "npm" or "pnpm" or "yarn" or "bun": return Rest("--dry-run") ? null : plain.Count > 0 && plain[0].Text == "publish" ? new(2, "Publishes this package for others to install") : plain.Count > 0 && plain[0].Text == "unpublish" ? new(2, "Takes a published package offline") : plain.Count > 0 && plain[0].Text is "i" or "install" or "add" && Has("-g", "--global") ? new(1, "Installs something for the whole PC") : null;
            case "cargo" or "poetry" or "uv" when Is(0, "publish"): return Rest("--dry-run") ? null : new(2, "Publishes this package for others to install"); case "twine" when Is(0, "upload"): case "gem" when Is(0, "push"): case "dotnet" when Is(0, "nuget") && Is(1, "push"): return new(2, "Publishes this package for others to install");
            case "winget" or "choco" or "scoop" or "apt" or "apt-get" or "brew": return Is(0, "uninstall", "remove", "purge") ? new(1, "Uninstalls a program") : Is(0, "install", "upgrade") ? new(1, "Installs programs on this PC") : null; case "msiexec": return new(1, Rest(@"(^|\s)/x") ? "Uninstalls a program" : "Installs a program on this PC");
            case "gh":
                if (Is(0, "repo") && Is(1, "delete")) return new(2, "Deletes a repository on GitHub"); if (Is(0, "release") && Is(1, "delete")) return new(2, "Deletes a release on GitHub"); if (Is(0, "release") && Is(1, "create")) return new(2, "Publishes a release on GitHub"); if (Is(0, "pr") && Is(1, "merge")) return new(2, "Merges a pull request on GitHub");
                if (Is(0, "repo") && Is(1, "edit") && Rest("--visibility[ =]public") || Is(0, "repo") && Is(1, "create") && Has("--public")) return new(2, "Makes a repository public"); if (Is(0, "api") && Rest(@"(-X|--method)[ =]?DELETE\b")) return new(2, "Deletes something on GitHub"); return Is(1, "create", "comment", "close", "reopen", "review") && Is(0, "pr", "issue") ? new(1, "Posts to GitHub under your name") : null;
            case "terraform" or "tofu" or "pulumi" or "cdk": return Is(0, "destroy") || Rest(@"^apply\b.*\s-destroy\b") ? new(2, "Takes down live infrastructure") : Is(0, "apply", "up", "deploy") ? new(2, "Changes live infrastructure") : null;
            case "kubectl" when Is(0, "delete", "drain"): return new(2, "Deletes things from a live cluster"); case "helm" when Is(0, "uninstall", "delete"): return new(2, "Deletes things from a live cluster"); case "kubectl" when Is(0, "apply", "scale", "rollout", "patch"): case "helm" when Is(0, "install", "upgrade"): return new(1, "Changes a live cluster");
            case "aws" when Rest(@"\bs3\s+(rb|rm)\b|\b(delete|terminate)-[a-z-]+"): case "gcloud" or "az" when Rest(@"\b(delete|purge)\b"): return new(2, "Deletes things in your cloud account");
            case "vercel" when Has("--prod", "--production"): case "netlify" when Is(0, "deploy") && Has("--prod", "-p"): case "wrangler" when Is(0, "deploy", "publish"): case "fly" or "flyctl" or "firebase" or "railway" when Is(0, "deploy", "up"): return new(2, "Puts this version online");
            case "prisma" or "drizzle-kit" or "supabase" or "rails" or "rake" or "bunx" or "pnpx" or "npx": return Rest(@"\bmigrate reset\b|--force-reset|--accept-data-loss|\bdb(:| )(drop|reset|schema:load)\b|\bdb:migrate:reset\b") ? new(2, "Empties the database and builds it again") : name is "npx" or "bunx" or "pnpx" && a.SkipWhile(x => x.Text is "-y" or "--yes").ToList() is { Count: > 1 } r && r[0].Text is "vercel" or "wrangler" or "netlify" or "firebase" ? Judge(r[0].Text, r[0], [.. r.Skip(1)], c, cwd, power, depth) : null;
            case "psql" or "mysql" or "mariadb" or "sqlite3" or "sqlcmd" or "mongosh" or "redis-cli" or "duckdb" or "clickhouse-client": return Data(rest + "\n" + c.Doc + "\n" + (c.Before is { } from ? string.Join(' ', from.Words.Select(x => x.Text)) : "")); case "dropdb": return new(2, "Deletes a database");
            case "python" or "python3" or "py" or "node" or "bun" or "deno" or "ruby" or "perl" or "php": { string code = (a.FindIndex(x => x.Text is "-c" or "-e" or "--eval" or "-p" or "-r" or "eval") is >= 0 and var ev && ev + 1 < a.Count ? a[ev + 1].Text : "") + "\n" + c.Doc; return Regex.IsMatch(code, @"\b(rmtree|removedirs|rm_rf|rimraf)\b|\b(os\.(remove|unlink)|\.unlink(Sync)?\(|rm(dir)?Sync\(|fs\.(promises\.)?rm(dir)?\()", RegexOptions.IgnoreCase) ? new(2, "Contains code that deletes files") : Data(code); }
            case "curl" or "wget" or "iwr" or "irm" or "invoke-webrequest" or "invoke-restmethod" or "scp" or "rclone" or "nc" or "ncat":
                bool sends = name is "scp" && plain.Count > 1 && Regex.IsMatch(plain[^1].Text, @"^[^\\/]{2,}:") || name == "curl" && Rest(@"(^|\s)(-T|--upload-file)\b|(^|\s)(-F|--form|-d|--data(-\w+)?)[ =]?\S*@") || Rest(@"-InFile\b") || name == "rclone" && Is(0, "copy", "sync", "move") && Regex.IsMatch(plain[^1].Text, @"^[^\\/]{2,}:");
                if (name == "rclone" && Is(0, "sync", "delete", "purge")) return new(2, "Deletes files in the target that are not in the source"); if (Rest(@"(-X|--request|-Method)[ =]?DELETE\b")) return new(2, $"Asks {Host(rest)} to delete something");
                bool secret = a.Any(x => Secret().IsMatch(Regex.Replace(x.Text, @"^.*?[@=]", ""))) || c.Before is { } pre && pre.Words.Any(x => Secret().IsMatch(x.Text)); return secret ? new(2, $"Sends a file that may hold passwords or keys to {Host(rest)}") : sends ? new(1, $"Sends a file to {Host(rest)}") : null;
            case "clear-recyclebin": return new(2, "Empties the Recycle Bin"); case "vssadmin" when Is(0, "delete"): case "wbadmin" when Is(0, "delete"): return new(2, "Deletes backups of this PC"); case "clear-content" or "truncate" when !Rest(@"-s\s*\+"): return new(1, "Empties a file");
        }
        // PowerShell can call .NET directly.
        if (power && Regex.IsMatch(first.Text + rest, @"\[(System\.)?IO\.(File|Directory)\]::Delete\(|\.Delete\(", RegexOptions.IgnoreCase)) return new(2, "Contains code that deletes files");
        if (a.FirstOrDefault(x => Secret().IsMatch(x.Text)) is { } key && name is "cat" or "type" or "get-content" or "gc" or "less" or "more" or "head" or "tail" or "bat" or "grep" or "rg" or "select-string" or "cp" or "copy" or "copy-item" or "source" or "base64" or "xxd" or "strings") return new(1, $"Reads {Leaf(key.Text)}, which may hold passwords or keys");
        return null;
    }
    static IEnumerable<string> Names(Cmd c) { for (var x = c; x != null; x = x.Before) { var w = x.Words.SkipWhile(v => Prefix.Contains(v.Text) || v.Text is "sudo" || Regex.IsMatch(v.Text, @"^\w+=")).FirstOrDefault(); if (w != null) yield return Regex.Replace(Leaf(w.Text), @"\.exe$", ""); } }
    static string Host(string s) => (Regex.Match(s, @"https?://(?:[^/\s@]*@)?([^/\s:'""]+)") is { Success: true } web ? web : Regex.Match(s, @"(?:^|\s)(?:\w+@)?([\w.-]{3,}):")) is { Success: true } m ? Short(m.Groups[1].Value) : "another computer";

    static Say? Delete(List<string> what, bool deep, bool emptyOnly, string cwd)
    {
        if (what.Count == 0 || emptyOnly) return null; Say? worst = null; string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (var t in what)
        {
            string p = t.Trim().TrimEnd('/', '\\'), n = Win32(p).TrimEnd('\\'); if (n.EndsWith("\\*", StringComparison.Ordinal)) n = n[..^2]; else if (n.EndsWith("\\*.*", StringComparison.Ordinal)) n = n[..^4]; bool all = p is "*" or "*.*" or "." or "./*" or ".\\*" or "./" or "$PWD" or "$(pwd)"; Say s;
            if (t.Trim() is "/" or "/*" or "\\" || Regex.IsMatch(n, @"^[A-Za-z]:?$") && t.IndexOfAny([':', '/']) >= 0 && !n.EndsWith("\\.", StringComparison.Ordinal) && (n.Length == 2 || t.StartsWith('/'))) s = new(2, "Deletes everything on a whole drive");
            else if (Regex.IsMatch(n, @"^(~|\$HOME|\$\{HOME\}|\$env:USERPROFILE|%USERPROFILE%|\$env:HOME)$", RegexOptions.IgnoreCase) || n.Equals(home, StringComparison.OrdinalIgnoreCase)) s = new(2, "Deletes everything in your user folder");
            else if (Regex.IsMatch(n, @"^[A-Za-z]:\\(Windows|Program Files( \(x86\))?|Users|ProgramData)$", RegexOptions.IgnoreCase)) s = new(2, "Deletes files Windows needs");
            else if (all && deep) s = new(2, "Deletes everything in the folder it runs in");
            else if (!deep) s = new(1, Regex.IsMatch(t, @"^[$%(`]") && !t.Contains('/') && !t.Contains('\\') ? "Deletes files that are only known while it runs" : all || p.Contains('*') ? $"Deletes every file matching {Short(t)}, not to the Recycle Bin" : what.Count > 1 ? $"Deletes {what.Count} files, not to the Recycle Bin" : $"Deletes {Short(Leaf(t))}, not to the Recycle Bin");
            else if (Leaf(p) is var leaf && Remade().IsMatch(leaf) && !p.Contains("..") && !Regex.IsMatch(n, @"^([A-Za-z]:|\\|~|\$)", RegexOptions.IgnoreCase)) continue; // made again by the next build
            else if (n.Contains(".git", StringComparison.OrdinalIgnoreCase) && Leaf(n).Equals(".git", StringComparison.OrdinalIgnoreCase)) s = new(2, "Deletes this project’s whole git history");
            else if (Regex.IsMatch(t, @"^[$""{%(`]")) s = new(2, $"Deletes a folder that is only known while it runs: {Short(t)}");
            else s = new(2, $"Deletes {Short(t)} and everything in it, not to the Recycle Bin");
            if (s.Level > (worst?.Level ?? 0) || s.Level == 2 && s.Line.StartsWith("Deletes everything", StringComparison.Ordinal)) worst = s;
        }
        return worst;
    }

    static Say? Git(List<Word> a, string cwd)
    {
        while (a.Count > 0 && a[0].Text.StartsWith('-')) a = [.. a.Skip(a[0].Text is "-C" or "-c" or "--git-dir" or "--work-tree" ? 2 : 1)]; if (a.Count == 0) return null;
        string sub = a[0].Text; var r = a.Skip(1).Select(x => x.Text).ToList(); bool Has(params string[] f) => r.Any(f.Contains); bool Flag(char f) => r.Any(x => x.Length > 1 && x[0] == '-' && x[1] != '-' && x.Contains(f)); var plain = r.Where(x => !x.StartsWith('-')).ToList();
        switch (sub)
        {
            case "push":
                if (Has("--dry-run", "-n")) return null; if (Has("--delete", "-d") || plain.Skip(1).Any(x => x.StartsWith(':'))) return new(2, "Deletes a branch or tag on the server"); if (Has("--mirror")) return new(2, "Makes the server an exact copy, and deletes what is only there");
                if (Has("--force") || Flag('f') || r.Any(x => x.StartsWith("--force-with-lease", StringComparison.Ordinal)) || plain.Skip(1).Any(x => x.StartsWith('+'))) return new(2, "Overwrites the branch on the server. Commits that are only there are lost"); return new(1, "Sends your commits to the server");
            case "reset" when Has("--hard", "--merge"): return new(2, "Throws away changes that are not committed");
            case "clean" when (Flag('f') || Has("--force")) && !Flag('n') && !Has("--dry-run"): return new(2, Flag('x') ? "Deletes every file git does not track, ignored ones like .env too" : "Deletes every file git does not track");
            case "checkout" when Has("--", ".") || Flag('f') || Has("--force"): return new(2, "Throws away changes that are not committed"); case "switch" when Has("--discard-changes", "--force") || Flag('f'): return new(2, "Throws away changes that are not committed");
            case "restore" when !Has("--staged", "-S") || Has("--worktree", "-W"): return new(2, "Throws away changes that are not committed");
            case "branch" when Flag('D') || Has("--delete") && Has("--force"): return new(2, "Deletes a branch, even if it was never merged"); case "stash" when plain.Count > 0 && plain[0] is "drop" or "clear": return new(2, "Deletes stashed changes");
            case "filter-branch" or "filter-repo": return new(2, "Rewrites the project’s history"); case "reflog" when plain.Count > 0 && plain[0] is "expire" or "delete": return new(2, "Deletes git’s own safety net"); case "worktree" when plain.Count > 0 && plain[0] == "remove" && (Flag('f') || Has("--force")): return new(2, "Deletes a working copy with its uncommitted changes");
            case "tag" when Flag('d') || Has("--delete"): return new(1, "Deletes a tag"); case "config" when Has("--global", "--system"): return plain.Count > 1 ? new(1, "Changes git’s settings for every project") : null; case "commit" when Has("--no-verify", "-n"): return new(1, "Skips the project’s own checks before the commit");
        }
        return null;
    }

    static Say? Data(string sql)
    {
        if (Regex.IsMatch(sql, @"\bdrop\s+(table|database|schema|collection|view|index|column)\b|\btruncate\s+(table\s+)?[\w""`.]+\s*(;|,|$|cascade|restart)|\bflush(all|db)\b|\.dropDatabase\(|\.drop\(\)|\.deleteMany\(\s*(\{\s*\})?\s*\)|\bclient\.flush", RegexOptions.IgnoreCase | RegexOptions.Multiline)) return new(2, "Deletes data from a database");
        foreach (Match m in Regex.Matches(sql, @"\bdelete\s+from\s+[\w""`.\[\]]+([^;]*)", RegexOptions.IgnoreCase)) return Regex.IsMatch(m.Groups[1].Value, @"\bwhere\b", RegexOptions.IgnoreCase) ? new(1, "Deletes rows from a database") : new(2, "Deletes every row of a database table");
        foreach (Match m in Regex.Matches(sql, @"\bupdate\s+[\w""`.\[\]]+\s+set\b([^;]*)", RegexOptions.IgnoreCase)) if (!Regex.IsMatch(m.Groups[1].Value, @"\bwhere\b", RegexOptions.IgnoreCase)) return new(2, "Changes every row of a database table");
        return null;
    }
}
