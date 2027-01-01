using Finishbell.Services;

namespace Finishbell;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write("fatal: " + e.ExceptionObject);
        TaskScheduler.UnobservedTaskException += (_, e) => { Log.Write("task: " + e.Exception); e.SetObserved(); };
        if (args is [['-', ..], ..] and not ["--recovered" or "--moved", ..]) DataFolder.Settle(false);
        if (args is ["--settings", ..]) return SettingsWindow.Run(args);
        if (args is ["--quit", ..]) { Uninstall.QuitRunning(); return 0; }
        if (args is ["--disconnect-all", ..]) { Connect.DisconnectAll(); return 0; }
        if (args is ["--uninstall", ..]) return Uninstall.Run(args.Contains("--silent"));
        using var one = new Mutex(true, @"Local\Finishbell." + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Settings.Home.ToLowerInvariant())))[..12], out bool first);
        // After a crash the old copy may need a moment to let go.
        if (!first && args is ["--recovered" or "--moved", ..]) try { first = one.WaitOne(15000); } catch (AbandonedMutexException) { first = true; }
        if (!first) return 0; DataFolder.Settle(true);
        if (args is ["--recovered", ..]) Log.Write("started again after a crash");
        Recover.Arm(); new App().Run();
        return 0;
    }
}
