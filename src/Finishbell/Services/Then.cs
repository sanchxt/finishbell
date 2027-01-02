using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Finishbell.Services;

/// <summary>What to do once a job is finished: "open", "sleep", "shutdown", "queue" or "scene:Name".</summary>
static class Then
{
    public static bool Valid(string t) => t is "" or "open" or "sleep" or "shutdown" or "queue" || t.StartsWith("scene:", StringComparison.Ordinal) && Scenes.Valid(t[6..]);
    public static string Label(string t) => t switch { "open" => "open it", "sleep" => "sleep", "shutdown" => "shut down", "queue" => "start the queue", _ when t.StartsWith("scene:", StringComparison.Ordinal) => "open " + t[6..], _ => "nothing" };

    // Opening these would run them, which nobody meant by "open it when it is done".
    static readonly HashSet<string> Runs = new(StringComparer.OrdinalIgnoreCase) { ".exe", ".msi", ".msix", ".msixbundle", ".appx", ".appinstaller", ".bat", ".cmd", ".com", ".scr", ".pif", ".ps1", ".psm1", ".vbs", ".vbe", ".js", ".jse", ".wsf", ".wsh", ".hta", ".lnk", ".url", ".reg", ".jar", ".cpl", ".msc", ".chm", ".iso", ".img", ".vhd", ".vhdx", ".py", ".pyw", ".application", ".gadget", ".inf", ".scf", ".settingcontent-ms", ".library-ms", ".search-ms" };
    public static void Open(string path)
    {
        if (Directory.Exists(path)) Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { path } });
        else if (!File.Exists(path)) return;
        else if (Runs.Contains(Path.GetExtension(path)) || Win.ShellExecuteW(0, "open", path, null, null, 1) <= 32) Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { "/select,", path } });
    }

    /// <summary>Not forced: an app with unsaved work can still hold it up.</summary>
    public static void Power(bool off)
    {
        Log.Write(off ? "shutting down, as asked" : "sleeping, as asked"); if (Environment.GetEnvironmentVariable("FINISHBELL_TEST") == "1") return;
        if (off) Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "shutdown.exe"), "/s /t 0") { CreateNoWindow = true, UseShellExecute = false }); else Task.Run(() => SetSuspendState(false, false, false));
    }
    [DllImport("powrprof.dll")] static extern bool SetSuspendState(bool hibernate, bool force, bool noWake);
}

/// <summary>Brings the island back if it ever crashes, but gives up when it keeps crashing.</summary>
static class Recover
{
    static string FileName => Path.Combine(Settings.Data, "crashes.txt");
    public static void Arm()
    {
        // This covers errors in our own code. A crash inside a graphics driver ends the process before anything here can run;
        // Windows' own RegisterApplicationRestart was tried for that and did not bring the app back.
        AppDomain.CurrentDomain.UnhandledException += (_, _) => { if (!Again()) return; Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--recovered") { UseShellExecute = false }); Environment.Exit(1); };
    }
    static bool Again()
    {
        try
        {
            var now = DateTime.UtcNow; var l = (File.Exists(FileName) ? File.ReadAllLines(FileName) : []).Where(x => DateTime.TryParse(x, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out var t) && now - t < TimeSpan.FromMinutes(10)).ToList();
            if (l.Count >= 3) { Log.Write("crashed too often, staying closed"); return false; }
            l.Add(now.ToString("o")); File.WriteAllLines(FileName, l); return true;
        }
        catch (IOException) { return false; }
    }
}
