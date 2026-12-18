using System.Windows;

namespace Ryzon.Bootstrapper;

public partial class App : Application
{
    public static string[] Args { get; private set; } = [];

    protected override async void OnStartup(StartupEventArgs e)
    {
        Args = e.Args;
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        base.OnStartup(e);

        if (e.Args.Contains("--uninstall"))
        {
            var quiet = e.Args.Contains("--quiet");
            if (quiet || MessageBox.Show("Remove Ryzon and the downloaded game files from this PC?", "Uninstall Ryzon", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            {
                Installer.Uninstall();
                if (!quiet) MessageBox.Show("Ryzon was removed.", "Uninstall Ryzon", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            Shutdown(); return;
        }
        // Diagnostics without UI or launching anything: which build is live, whether it is installed, and the launcher in place.
        if (e.Args.Contains("--check"))
        {
            try
            {
                await Installer.Refresh(CancellationToken.None);
                Patcher.Log($"check: setup={Installer.SetupHost} live={Installer.Version} installed={Installer.IsInstalled} dir={Installer.VersionDir}");
                if (e.Args.Contains("--install")) await Installer.EnsureInstalled((p, t, d) => { }, CancellationToken.None);
                if (Installer.IsInstalled) { Installer.WriteLauncher(); Patcher.Log($"check: launcher at {Installer.LauncherExe}, {new System.IO.FileInfo(Installer.LauncherExe).Length} bytes"); }
            }
            catch (Exception ex) { Patcher.Log("check failed: " + ex.Message); }
            Shutdown(); return;
        }
        if (e.Args.Contains("--brand"))
        {
            try
            {
                await Installer.Refresh(CancellationToken.None);
                if (Installer.IsInstalled) Branding.Apply(true);
                Patcher.Log($"brand: {Installer.VersionDir} installed={Installer.IsInstalled}");
            }
            catch (Exception ex) { Patcher.Log("brand failed: " + ex.Message); }
            Shutdown(); return;
        }
        if (e.Args.Contains("--settings")) { new SettingsWindow().Show(); ShutdownMode = ShutdownMode.OnLastWindowClose; return; }

        // Which client build is live, and whether a newer bootstrapper is published (then it takes over with these arguments).
        try { await Installer.Refresh(CancellationToken.None); }
        catch (Exception ex) { MessageBox.Show(ex.Message, "Ryzon", MessageBoxButton.OK, MessageBoxImage.Warning); Shutdown(); return; }
        if (await Installer.SelfUpdate(CancellationToken.None)) { Shutdown(); return; }

        // Mica splash only while the client is being downloaded (first install or a new build); every launch then uses the
        // Corestrap-style "Starting Ryzon" dialog.
        if (!Installer.IsInstalled)
        {
            var splash = new SplashWindow();
            splash.Show();
            if (!await splash.Completed) { Shutdown(); return; }
        }
        new LaunchWindow().Show();
    }
}
