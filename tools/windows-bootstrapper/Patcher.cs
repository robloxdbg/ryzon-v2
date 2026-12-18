using System.Diagnostics;
using System.IO;

namespace Ryzon.Bootstrapper;

/// <summary>Starts the game through RyzonLauncher.exe, the launch code Ryzon already ships (see Installer.WriteLauncher):
/// it starts the player paused, points it at Ryzon in memory until the ticket redeem is sent, and brands its windows.
/// The bootstrapper hands it the Play link exactly as the previous installer did.</summary>
public static class Patcher
{
    public static void Log(string line)
    {
        try { Directory.CreateDirectory(Settings.Dir); File.AppendAllText(Path.Combine(Settings.Dir, "bootstrapper.log"), $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {line}\r\n"); } catch { }
    }

    /// <summary>Runs the launcher with the link (none opens the app). Returns the launcher process, or null if it didn't start.</summary>
    public static Process? StartLauncher(string link)
    {
        Installer.FixBaseUrl();
        Installer.WriteLauncher();
        var psi = new ProcessStartInfo(Installer.LauncherExe)
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Installer.VersionDir,
        };
        if (link.Length > 0) psi.ArgumentList.Add(link);
        Log($"launch {Installer.Version}: RyzonLauncher.exe{(link.Length > 0 ? " (Play link)" : " (app)")}");
        return Process.Start(psi);
    }

    static (bool Running, bool Shown) Player()
    {
        bool running = false, shown = false;
        foreach (var p in Process.GetProcessesByName("RobloxPlayerBeta"))
            using (p)
                try
                {
                    if (!(p.MainModule?.FileName ?? "").StartsWith(Installer.VersionDir, StringComparison.OrdinalIgnoreCase) || p.HasExited) continue;
                    running = true;
                    if (p.MainWindowHandle != IntPtr.Zero) shown = true;
                }
                catch { }
        return (running, shown);
    }

    /// <summary>Waits until the player from our version folder shows a window (the game is starting), the launcher gives
    /// up, or the timeout passes. True when the player is up.</summary>
    public static async Task<bool> WaitForPlayer(Process launcher, TimeSpan timeout, CancellationToken ct)
    {
        var until = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < until && !ct.IsCancellationRequested)
        {
            var (running, shown) = Player();
            if (shown) return true;
            // The launcher finishes as soon as the ticket redeem is sent, possibly before the window appears: that's
            // fine while the player runs. Gone with no player means the launch failed.
            if (launcher.HasExited && !running)
            {
                Log($"launcher exited with code {launcher.ExitCode} and no player is running");
                return false;
            }
            await Task.Delay(250, ct);
        }
        return !ct.IsCancellationRequested;
    }
}
