using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using Microsoft.Win32;

namespace Finishbell.Services;

/// <summary>Takes everything back out: agent config entries, autostart, PATH, shortcut and files. Backups of agent config stay.</summary>
static class Uninstall
{
    const string Key = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Finishbell", Marker = "installed.txt";

    /// <summary>Asks a running copy to close and waits until it has.</summary>
    public static void QuitRunning()
    {
        string me = Environment.ProcessPath!;
        try
        {
            var i = JsonNode.Parse(File.ReadAllText(Path.Combine(Settings.Home, "api.json")))!; using var c = new HttpClient(new SocketsHttpHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(3) };
            using var q = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{i["port"]}/v1/quit") { Content = new StringContent("{}") }; q.Headers.Add("Authorization", "Bearer " + i["token"]); c.Send(q).Dispose();
        }
        catch (Exception e) when (e is IOException or HttpRequestException or TaskCanceledException or System.Text.Json.JsonException) { }
        // An open settings window is a copy of its own. It holds nothing that is not saved yet.
        var rest = Others(me).Select(p => (uint)p.Id).ToHashSet(); Win.EnumWindows((h, _) => { Win.GetWindowThreadProcessId(h, out uint pid); if (rest.Contains(pid) && Win.ClassName(h) == "FinishbellSettings") Win.PostMessageW(h, Win.WM_CLOSE, 0, 0); return true; }, 0);
        for (int n = 0; n < 40 && Others(me).Any(); n++) Thread.Sleep(100);
        foreach (var p in Others(me)) try { p.Kill(); p.WaitForExit(2000); } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
    }
    static List<Process> Others(string exe) => [.. Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe)).Where(p => p.Id != Environment.ProcessId && Win.ProcessPath((uint)p.Id).Equals(exe, StringComparison.OrdinalIgnoreCase))];

    public static int Run(bool silent)
    {
        string dir = AppContext.BaseDirectory.TrimEnd('\\'), marker = Path.Combine(dir, Marker);
        if (!File.Exists(marker)) { if (!silent) Win.MessageBoxW(0, "This copy was not installed by the installer. You can simply delete its folder.", App.Name, 0x40); return 1; }
        if (!silent && Win.MessageBoxW(0, "Remove Finishbell?\n\nYour coding agents, creative apps and your terminal go back to how they were.", App.Name, 0x1 | 0x20) != 1) return 1;
        QuitRunning(); Lid.Restore(); Connect.DisconnectAll();
        using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true)) k?.DeleteValue(App.Name, false);
        using (var k = Registry.CurrentUser.OpenSubKey("Environment", true))
            if (k?.GetValue("Path", null, RegistryValueOptions.DoNotExpandEnvironmentNames) is string path)
            {
                var parts = path.Split(';'); var keep = parts.Where(x => !x.TrimEnd('\\').Equals(Path.Combine(dir, "bin"), StringComparison.OrdinalIgnoreCase)).ToArray();
                if (keep.Length < parts.Length) { k.SetValue("Path", string.Join(';', keep), k.GetValueKind("Path")); SendMessageTimeoutW(0xFFFF, 0x1A, 0, "Environment", 2, 2000, out _); }
            }
        Registry.CurrentUser.DeleteSubKeyTree(Key, false);
        File.Delete(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Finishbell.lnk"));
        foreach (var d in new[] { Path.Combine(Settings.Home, "update"), Path.Combine(dir, ".update") }) try { if (Directory.Exists(d)) Directory.Delete(d, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        foreach (var f in new[] { "api.json", "settings.json", "statusline.json", "log.txt", "history.json", "last-scene.json", "crashes.txt", "usual.json", "running.dat", "windows.json", "windows-before.json", "lid.txt" }) try { File.Delete(Path.Combine(Settings.Home, f)); } catch (IOException) { }
        try { Directory.Delete(Path.Combine(Settings.Home, "webview"), true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }

        // Only files the installer wrote are removed, then folders if that left them empty. This program goes last, from a helper that waits for it.
        var files = File.ReadAllLines(marker).Append(Marker).Select(f => Path.Combine(dir, f)).Concat(Directory.GetFiles(dir, "*.replaced-*", SearchOption.AllDirectories)).ToList();
        var bat = Path.Combine(Path.GetTempPath(), $"finishbell-remove-{Environment.ProcessId}.cmd");
        var l = new List<string> { "@echo off", "chcp 65001 >nul", "ping -n 3 127.0.0.1 >nul" };
        l.AddRange(files.Select(f => $"del /f /q \"{f.Replace("%", "%%")}\" 2>nul")); foreach (var d in Directory.GetDirectories(dir, "*", SearchOption.AllDirectories).OrderByDescending(d => d.Length).Append(dir)) l.Add($"rd \"{d.Replace("%", "%%")}\" 2>nul");
        l.Add("del \"%~f0\""); File.WriteAllLines(bat, l);
        Process.Start(new ProcessStartInfo("cmd.exe", $"/d /c \"\"{bat}\"\"") { CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = Path.GetTempPath() });
        if (!silent) Win.MessageBoxW(0, "Finishbell has been removed.", App.Name, 0x40);
        return 0;
    }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern nint SendMessageTimeoutW(nint h, uint m, nint w, string l, uint f, uint t, out nint r);
}
