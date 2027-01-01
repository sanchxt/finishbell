using System.Security.AccessControl;
using System.Security.Principal;

namespace Finishbell.Services;

/// <summary>
/// Where the app keeps what it remembers. That can be any folder on this PC. Two things always stay in the usual one, because the add-ons,
/// the finishbell command and browsers look for them there: how to reach the app, and a note that says where the rest is.
/// </summary>
static class DataFolder
{
    static string Pointer => Path.Combine(Settings.Home, "data-folder.txt"); static string Plan => Path.Combine(Settings.Home, "data-move.txt");
    // Only what is listed here is ever copied or removed, so nothing else in that folder can be touched.
    static readonly string[] Files = ["settings.json", "statusline.json", "log.txt", "log.txt.old", "history.json", "last-scene.json", "crashes.txt", "usual.json", "running.dat", "windows.json", "windows-before.json", "lid.txt", "week.json", "calendars.dat", "comfyui.txt", "picks.json", "names.dat", "names-since.dat"], Folders = ["backups", "scenes"], Throwaway = ["webview", "update"];
    /// <summary>Something the user has to know about the folder, from this start.</summary>
    public static string Problem { get; private set; } = ""; public static bool Moved { get; private set; }
    public static bool Elsewhere => !Same(Settings.Data, Settings.Home);

    /// <summary>Before anything else reads or writes. Carries out a move that was asked for, then points everything at the right folder.</summary>
    public static void Settle(bool main)
    {
        string now = Read(Pointer) ?? Settings.Home; Settings.Data = now;
        if (main && Read(Plan) is { } to) { try { File.Delete(Plan); if (!Same(now, to)) { Move(now, to); Settings.Data = to; Moved = true; Log.Write($"data folder: moved from {now} to {to}"); } } catch (Exception e) when (Ordinary(e)) { Problem = "Your data stayed where it was: " + e.Message; Log.Write("data folder: " + e.Message); } return; }
        if (Same(now, Settings.Home)) return; for (int i = 0; main && i < 40 && !Directory.Exists(now); i++) Thread.Sleep(250); // a drive may need a moment after signing in
        if (Directory.Exists(now)) return; Settings.Data = Path.Combine(Settings.Home, "until-it-is-back"); if (main) { Problem = $"{now} is not there. Until it is back, the usual settings are used"; Log.Write("data folder: " + Problem); }
    }
    static string? Read(string f) { try { return File.Exists(f) && File.ReadAllText(f).Trim() is { Length: > 2 } s && Path.IsPathFullyQualified(s) ? s : null; } catch (Exception e) when (Ordinary(e)) { return null; } }
    static bool Ordinary(Exception e) => e is IOException or UnauthorizedAccessException or System.Security.SecurityException or InvalidDataException or NotSupportedException;
    static bool Same(string a, string b) => string.Equals(Path.TrimEndingDirectorySeparator(a), Path.TrimEndingDirectorySeparator(b), StringComparison.OrdinalIgnoreCase);
    static bool Under(string p, string dir) => Same(p, dir) || p.StartsWith(Path.TrimEndingDirectorySeparator(dir) + "\\", StringComparison.OrdinalIgnoreCase);

    /// <summary>Looks at a folder somebody chose. Returns where the data would really go, or what is wrong. Found: there is data of Finishbell in it already.</summary>
    public static (string Folder, string? Wrong, bool Found) Look(string chosen)
    {
        chosen = chosen.Trim().Trim('"'); if (chosen.Length == 0) return (Settings.Home, null, File.Exists(Path.Combine(Settings.Home, "settings.json")));
        (string, string?, bool) No(string why) => (chosen, why, false);
        try
        {
            if (!Path.IsPathFullyQualified(chosen) || chosen.Length < 3 || chosen[1] != ':' || chosen.Length > 180) return No("Choose a folder on a drive of this PC"); chosen = Path.GetFullPath(chosen);
            var d = new DriveInfo(chosen[..1]); if (d.DriveType is not (DriveType.Fixed or DriveType.Removable) || !d.IsReady) return No("Choose a folder on a drive of this PC");
            foreach (var bad in new[] { Environment.GetFolderPath(Environment.SpecialFolder.Windows), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), AppContext.BaseDirectory }) if (bad.Length > 0 && Under(chosen, bad)) return No("Programs are kept there. Choose a folder of your own");
            if (Same(chosen, Settings.Home)) return (Settings.Home, null, File.Exists(Path.Combine(Settings.Home, "settings.json"))); if (Under(chosen, Settings.Home)) return No("That is inside the usual folder");
            // A folder with other things in it gets one of its own inside, so nobody's files are mixed up with ours.
            bool Ours(string p) => File.Exists(Path.Combine(p, "settings.json")) && File.Exists(Path.Combine(p, "log.txt")); if (!Ours(chosen) && Directory.Exists(chosen) && Directory.EnumerateFileSystemEntries(chosen).Any()) chosen = Path.Combine(chosen, "Finishbell");
            if (Same(chosen, Settings.Data)) return (chosen, null, false); if (Ours(chosen)) return (chosen, null, true); if (Directory.Exists(chosen) && Directory.EnumerateFileSystemEntries(chosen).Any()) return No("There is already something else in " + chosen);
            bool fresh = !Directory.Exists(chosen); Make(chosen); string t = Path.Combine(chosen, "test.tmp"); File.WriteAllText(t, "x"); File.Delete(t); if (fresh) Directory.Delete(chosen);
            long need = Sizes(Settings.Data) + 200_000_000; if (d.AvailableFreeSpace < need) return No($"That drive needs {need / 1_000_000} MB free"); return (chosen, null, false);
        }
        catch (Exception e) when (Ordinary(e) || e is ArgumentException) { return No("Windows does not let Finishbell write there"); }
    }
    static long Sizes(string dir) => All(dir).Sum(f => new FileInfo(f).Length);
    static IEnumerable<string> All(string dir) => Files.Select(f => Path.Combine(dir, f)).Where(File.Exists).Concat(Folders.Select(f => Path.Combine(dir, f)).Where(Directory.Exists).SelectMany(d => Directory.EnumerateFiles(d, "*", SearchOption.AllDirectories)));

    /// <summary>For the next start. Use: what is in that folder already is used as it is, and nothing is copied.</summary>
    public static void Ask(string to, bool use) { Directory.CreateDirectory(Settings.Home); if (use) Point(to); else Write(Plan, to); }
    static void Point(string to) { if (Same(to, Settings.Home)) File.Delete(Pointer); else Write(Pointer, to); }
    static void Write(string f, string s) { File.WriteAllText(f + ".tmp", s); File.Move(f + ".tmp", f, true); }

    /// <summary>On drives other than the one with Windows, new folders can often be read by every account of the PC. This one is only for its owner.</summary>
    static void Make(string dir)
    {
        if (Directory.Exists(dir)) return;
        try
        {
            var s = new DirectorySecurity(); s.SetAccessRuleProtection(true, false); using var me = WindowsIdentity.GetCurrent();
            foreach (var who in new[] { me.User!, new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null) }) s.AddAccessRule(new(who, FileSystemRights.FullControl, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            if (Path.GetDirectoryName(dir) is { } up) Directory.CreateDirectory(up); new DirectoryInfo(dir).Create(s);
        }
        catch (Exception e) when (e is IOException or NotSupportedException or InvalidOperationException or PrivilegeNotHeldException) { Directory.CreateDirectory(dir); } // FAT has no owners
    }

    static void Move(string from, string to)
    {
        var files = All(from).ToList(); var made = new List<string>(); bool fresh = !Directory.Exists(to); Make(to);
        try
        {
            foreach (var f in files)
            {
                string t = Path.Combine(to, Path.GetRelativePath(from, f)); Directory.CreateDirectory(Path.GetDirectoryName(t)!); if (File.Exists(t)) { if (!Same(to, Settings.Home)) throw new InvalidDataException(t + " is already there"); File.Delete(t); }
                made.Add(t); File.Copy(f, t); if (new FileInfo(t).Length != new FileInfo(f).Length) throw new IOException("a copy of " + Path.GetFileName(f) + " was not complete");
            }
            Point(to);
        }
        catch { foreach (var t in made) try { File.Delete(t); } catch (Exception e) when (Ordinary(e)) { } if (fresh) try { Directory.Delete(to, true); } catch (Exception e) when (Ordinary(e)) { } throw; }
        Clear(from, true);
    }
    /// <summary>Removes what the app wrote in a folder, and the folder itself if that left it empty. All: also the scenes and the copies of other programs' settings, which an uninstall leaves to their owner.</summary>
    public static void Clear(string dir, bool all)
    {
        foreach (var f in Files) try { File.Delete(Path.Combine(dir, f)); } catch (Exception e) when (Ordinary(e)) { }
        foreach (var f in all ? Folders.Concat(Throwaway) : Throwaway) for (int i = 0; i < 10; i++) try { string d = Path.Combine(dir, f); if (Directory.Exists(d)) Directory.Delete(d, true); break; } catch (Exception e) when (Ordinary(e)) { Thread.Sleep(200); } // the browser engine of a closed settings window lets go a little later
        try { if (!Same(dir, Settings.Home) && Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir); } catch (Exception e) when (Ordinary(e)) { }
    }
}
