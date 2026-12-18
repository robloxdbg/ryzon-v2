using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using Microsoft.Win32;

namespace Ryzon.Bootstrapper;

/// <summary>Installs Ryzon's client (0.742) from Ryzon's setup host under %LOCALAPPDATA%\Ryzon\Versions and keeps it current.</summary>
public static class Installer
{
    // Ryzon's setup host: "version" names the live client build (our 0.742 package, never Roblox's latest), next to its
    // packages, manifests and this bootstrapper (RobloxPlayerInstaller.exe). RYZON_SETUP_URL overrides it for testing.
    public static readonly string SetupHost = (Environment.GetEnvironmentVariable("RYZON_SETUP_URL") is { Length: > 0 } u ? u : "https://setup1.ryzon.wtf/").TrimEnd('/') + "/";
    public const string Scheme = "ryzonx-player";

    /// <summary>The client build in use: the setup host's live one once <see cref="Refresh"/> has run, else the newest installed.</summary>
    public static string Version { get; private set; } = NewestInstalled() ?? "";

    /// <summary>Asks the setup host which build is live. Offline, the installed build stays in use.</summary>
    public static async Task Refresh(CancellationToken ct)
    {
        try
        {
            var v = (await Http.GetStringAsync(SetupHost + "version", ct)).Trim();
            if (v.Length == 24 && v.StartsWith("version-") && v[8..].All(Uri.IsHexDigit)) Version = v;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { Patcher.Log("setup host unreachable, using the installed client: " + e.Message); }
        if (Version.Length == 0) throw new InvalidOperationException("Couldn't reach Ryzon's setup server to install the client. Check your connection and try again.");
    }

    static string? NewestInstalled()
    {
        try
        {
            var dir = Path.Combine(Settings.Dir, "Versions");
            if (!Directory.Exists(dir)) return null;
            return new DirectoryInfo(dir).EnumerateDirectories("version-*").Where(d => d.Name.Length == 24 && Complete(d.FullName))
                .OrderByDescending(d => d.LastWriteTimeUtc).Select(d => d.Name).FirstOrDefault();
        }
        catch { return null; }
    }

    // The old installer (ryzon-setup) marked finished versions with ".complete", this one with ".ryzon-complete".
    static bool Complete(string dir) => (File.Exists(Path.Combine(dir, ".ryzon-complete")) || File.Exists(Path.Combine(dir, ".complete")))
        && File.Exists(Path.Combine(dir, "RobloxPlayerBeta.exe"));

    // Package -> folder inside the version directory ("" = root).
    static readonly Dictionary<string, string> Targets = new(StringComparer.OrdinalIgnoreCase)
    {
        ["RobloxApp.zip"] = "",
        ["shaders.zip"] = "shaders",
        ["ssl.zip"] = "ssl",
        ["content-avatar.zip"] = @"content\avatar",
        ["content-configs.zip"] = @"content\configs",
        ["content-fonts.zip"] = @"content\fonts",
        ["content-sky.zip"] = @"content\sky",
        ["content-sounds.zip"] = @"content\sounds",
        ["content-textures2.zip"] = @"content\textures",
        ["content-models.zip"] = @"content\models",
        ["content-textures3.zip"] = @"PlatformContent\pc\textures",
        ["content-terrain.zip"] = @"PlatformContent\pc\terrain",
        ["content-platform-fonts.zip"] = @"PlatformContent\pc\fonts",
        ["content-platform-dictionaries.zip"] = @"PlatformContent\pc\shared_compression_dictionaries",
        ["extracontent-luapackages.zip"] = @"ExtraContent\LuaPackages",
        ["extracontent-translations.zip"] = @"ExtraContent\translations",
        ["extracontent-models.zip"] = @"ExtraContent\models",
        ["extracontent-textures.zip"] = @"ExtraContent\textures",
        ["extracontent-places.zip"] = @"ExtraContent\places",
        ["WebView2.zip"] = "",                                   // WebView2Loader.dll etc.
        ["WebView2RuntimeInstaller.zip"] = "WebView2RuntimeInstaller",
    };

    record Package(string Name, string Md5, long Size);

    public static string Root => Settings.Dir;
    public static string VersionDir => Path.Combine(Root, "Versions", Version);
    public static string PlayerExe => Path.Combine(VersionDir, "RobloxPlayerBeta.exe");
    public static bool IsInstalled => Version.Length > 0 && Complete(VersionDir);

    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(10) };

    static async Task<List<Package>> ReadManifest(CancellationToken ct)
    {
        var text = await Http.GetStringAsync($"{SetupHost}{Version}-rbxPkgManifest.txt", ct);
        var lines = text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        if (lines.Count == 0 || lines[0] != "v0") throw new InvalidDataException("Unexpected package manifest.");
        var list = new List<Package>();
        for (int i = 1; i + 3 < lines.Count + 0; i += 4)
            if (lines[i].EndsWith(".zip", StringComparison.OrdinalIgnoreCase) && long.TryParse(lines[i + 2], out var size))
                list.Add(new Package(lines[i], lines[i + 1], size));
        if (!list.Any(p => p.Name == "RobloxApp.zip")) throw new InvalidDataException("Manifest has no RobloxApp.zip.");
        return list;
    }

    /// <summary>Installs the client if it isn't there. progress(fraction 0..1, title, detail).</summary>
    public static async Task EnsureInstalled(Action<double, string, string> progress, CancellationToken ct, bool force = false)
    {
        if (IsInstalled && !force) return;
        progress(0, "Preparing Ryzon", "Checking the client package list…");
        var packages = (await ReadManifest(ct)).Where(p => Targets.ContainsKey(p.Name)).ToList();
        long total = packages.Sum(p => p.Size), done = 0;

        var tmp = Path.Combine(Root, "Downloads"); Directory.CreateDirectory(tmp);
        var stage = VersionDir + ".partial";
        if (Directory.Exists(stage)) Directory.Delete(stage, true);
        Directory.CreateDirectory(stage);

        foreach (var p in packages)
        {
            ct.ThrowIfCancellationRequested();
            var file = Path.Combine(tmp, $"{Version}-{p.Name}");
            // Reuse a finished download, otherwise fetch (and retry once on a bad checksum).
            for (int attempt = 0; ; attempt++)
            {
                if (!(File.Exists(file) && Md5(file) == p.Md5))
                {
                    using var res = await Http.GetAsync($"{SetupHost}{Version}-{p.Name}", HttpCompletionOption.ResponseHeadersRead, ct);
                    res.EnsureSuccessStatusCode();
                    await using var src = await res.Content.ReadAsStreamAsync(ct);
                    await using var dst = File.Create(file);
                    var buf = new byte[81920]; int n; long got = 0;
                    while ((n = await src.ReadAsync(buf, ct)) > 0)
                    {
                        await dst.WriteAsync(buf.AsMemory(0, n), ct); got += n;
                        progress((done + got) / (double)total * 0.9, "Downloading Ryzon", $"{p.Name}  ·  {(done + got) / 1048576} / {total / 1048576} MB");
                    }
                }
                if (Md5(file) == p.Md5) break;
                File.Delete(file);
                if (attempt >= 1) throw new InvalidDataException($"{p.Name} failed its checksum.");
            }
            done += p.Size;
            progress(done / (double)total * 0.9, "Installing Ryzon", $"Unpacking {p.Name}…");
            await Task.Run(() => Extract(file, Path.Combine(stage, Targets[p.Name])), ct);
        }

        File.WriteAllText(Path.Combine(stage, "AppSettings.xml"),
            "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\r\n<Settings>\r\n\t<ContentFolder>content</ContentFolder>\r\n\t<BaseUrl>http://www.ryzonx.xyz</BaseUrl>\r\n</Settings>\r\n");
        if (!File.Exists(Path.Combine(stage, "RobloxPlayerBeta.exe"))) throw new FileNotFoundException("RobloxPlayerBeta.exe is missing from the client package.");
        File.WriteAllText(Path.Combine(stage, ".ryzon-complete"), DateTime.UtcNow.ToString("O"));

        progress(0.95, "Finishing up", "Setting up Ryzon links…");
        if (Directory.Exists(VersionDir)) Directory.Delete(VersionDir, true);
        Directory.Move(stage, VersionDir);
        foreach (var p in packages) try { File.Delete(Path.Combine(tmp, $"{Version}-{p.Name}")); } catch { }
        // Older builds are no longer used (the servers speak the live one); remove them unless a player from one is running.
        foreach (var old in new DirectoryInfo(Path.Combine(Root, "Versions")).EnumerateDirectories("version-*"))
            if (!old.Name.Equals(Version, StringComparison.OrdinalIgnoreCase)) try { old.Delete(true); } catch { }
        System.Windows.Application.Current.Dispatcher.Invoke(() => Branding.Apply(true));
        progress(0.98, "Finishing up", "Checking Microsoft Edge WebView2…");
        await Task.Run(EnsureWebView2Runtime, ct);
        progress(1, "Ryzon is installed", "");
    }

    // The client's in-app pages need the WebView2 runtime; install it silently if Windows doesn't have it.
    static bool WebView2Present()
    {
        const string id = @"Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}";
        foreach (var path in new[] { $@"SOFTWARE\WOW6432Node\{id}", $@"SOFTWARE\{id}" })
        {
            using var k = Registry.LocalMachine.OpenSubKey(path); if (k?.GetValue("pv") is string v && v != "0.0.0.0" && v.Length > 0) return true;
            using var u = Registry.CurrentUser.OpenSubKey(path); if (u?.GetValue("pv") is string w && w != "0.0.0.0" && w.Length > 0) return true;
        }
        return false;
    }

    static void EnsureWebView2Runtime()
    {
        try
        {
            if (WebView2Present()) return;
            var setup = Directory.EnumerateFiles(Path.Combine(VersionDir, "WebView2RuntimeInstaller"), "*.exe").FirstOrDefault();
            if (setup is null) return;
            using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(setup, "/silent /install") { UseShellExecute = true, WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden });
            p?.WaitForExit(180000);
        }
        catch { }
    }

    static string Md5(string file)
    {
        using var s = File.OpenRead(file);
        return Convert.ToHexString(MD5.HashData(s)).ToLowerInvariant();
    }

    static void Extract(string zip, string dest)
    {
        Directory.CreateDirectory(dest);
        var full = Path.GetFullPath(dest) + Path.DirectorySeparatorChar;
        using var z = ZipFile.OpenRead(zip);
        foreach (var e in z.Entries)
        {
            var rel = e.FullName.Replace('\\', '/');
            var target = Path.GetFullPath(Path.Combine(dest, rel));
            if (!target.StartsWith(full, StringComparison.OrdinalIgnoreCase)) continue;   // zip-slip guard
            if (rel.EndsWith('/')) { Directory.CreateDirectory(target); continue; }
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            e.ExtractToFile(target, true);
        }
    }

    /// <summary>Copies this exe + icon into the Ryzon folder, registers ryzonx-player: (HKCU) and creates the Start menu entries.</summary>
    public static void SelfInstall()
    {
        Directory.CreateDirectory(Root);
        var exe = Path.Combine(Root, "RyzonBootstrapper.exe");
        var self = Environment.ProcessPath!;
        if (!string.Equals(Path.GetFullPath(self), exe, StringComparison.OrdinalIgnoreCase))
            try { File.Copy(self, exe, true); } catch { if (!File.Exists(exe)) exe = self; }
        var ico = Path.Combine(Root, "ryzon.ico");
        try
        {
            var res = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/Assets/ryzon.ico"));
            using var o = File.Create(ico); res.Stream.CopyTo(o);
        }
        catch { }
        using (var k = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{Scheme}"))
        {
            k.SetValue("", "URL:Ryzon Player"); k.SetValue("URL Protocol", "");
            using var ic = k.CreateSubKey("DefaultIcon"); ic.SetValue("", File.Exists(ico) ? ico : $"\"{exe}\",0");
            using var cmd = k.CreateSubKey(@"shell\open\command"); cmd.SetValue("", $"\"{exe}\" \"%1\"");
        }
        // Settings > Apps / appwiz.cpl entry
        using (var u = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\Ryzon"))
        {
            u.SetValue("DisplayName", "Ryzon"); u.SetValue("Publisher", "Ryzon");
            u.SetValue("DisplayVersion", typeof(Installer).Assembly.GetName().Version?.ToString(3) ?? "1.0.0");
            u.SetValue("DisplayIcon", File.Exists(ico) ? ico : exe); u.SetValue("InstallLocation", Root);
            u.SetValue("UninstallString", $"\"{exe}\" --uninstall"); u.SetValue("QuietUninstallString", $"\"{exe}\" --uninstall --quiet");
            u.SetValue("URLInfoAbout", "https://ryzonx.xyz");
            u.SetValue("NoModify", 1, RegistryValueKind.DWord); u.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            if (u.GetValue("EstimatedSize") is null && Directory.Exists(VersionDir))
                try { u.SetValue("EstimatedSize", (int)(new DirectoryInfo(VersionDir).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length) / 1024), RegistryValueKind.DWord); } catch { }
        }
        RemoveLegacyInstaller();
        // Start menu: "Ryzon Player" opens the app straight away (no arguments); settings are a separate entry.
        var programs = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
        Shortcut(Path.Combine(programs, "Ryzon Player.lnk"), exe, "", ico);
        Shortcut(Path.Combine(programs, "Ryzon Settings.lnk"), exe, "--settings", ico);
    }

    static void Shortcut(string lnk, string target, string args, string icon)
    {
        try
        {
            var shell = Type.GetTypeFromProgID("WScript.Shell");
            if (shell is null) return;
            dynamic sh = Activator.CreateInstance(shell)!;
            dynamic l = sh.CreateShortcut(lnk);
            l.TargetPath = target; l.Arguments = args; l.WorkingDirectory = Path.GetDirectoryName(target);
            if (File.Exists(icon)) l.IconLocation = icon;
            l.Save();
        }
        catch { }
    }

    /// <summary>Removes everything Ryzon put on this PC (files, Start menu, protocol, Add/Remove entry).</summary>
    public static void Uninstall()
    {
        // Stop Ryzon's own processes only (the game from our folder, other bootstrapper copies); a regular Roblox stays untouched.
        foreach (var n in new[] { "RyzonBootstrapper", "RyzonLauncher", "RobloxPlayerBeta", "msedgewebview2" })
            foreach (var p in System.Diagnostics.Process.GetProcessesByName(n))
            {
                if (p.Id == Environment.ProcessId) continue;
                try
                {
                    var path = p.MainModule?.FileName ?? "";
                    var cmdline = n == "msedgewebview2" ? "" : path;
                    if (n == "msedgewebview2") { p.Dispose(); continue; }   // shared runtime, never touched
                    if (path.StartsWith(Root, StringComparison.OrdinalIgnoreCase)) { p.Kill(); p.WaitForExit(5000); }
                }
                catch { }
            }
        var programs = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
        foreach (var l in new[] { "Ryzon Player.lnk", "Ryzon Settings.lnk" }) try { File.Delete(Path.Combine(programs, l)); } catch { }
        RemoveLegacyInstaller();
        try { Registry.CurrentUser.DeleteSubKeyTree($@"Software\Classes\{Scheme}", false); } catch { }
        try { Registry.CurrentUser.DeleteSubKeyTree(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\Ryzon", false); } catch { }
        // This exe may be running from the folder being removed: finish with a detached loop that retries for ~40 s until the folder is gone.
        try { Directory.Delete(Path.Combine(Root, "Versions"), true); } catch { }
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe",
            $"/c for /l %i in (1,1,40) do @(rmdir /s /q \"{Root}\" 2>nul & if not exist \"{Root}\" exit /b & ping -n 2 127.0.0.1 >nul)")
        { CreateNoWindow = true, UseShellExecute = false, WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden });
    }

    // The launch code that works (RyzonLauncher.exe, built from tools/launcher/launcherthingy.cpp: it starts the player
    // paused, rewrites roblox.com on each paused pass until the ticket redeem is sent, and brands its windows). It is
    // the same binary the previous installer shipped, embedded here unchanged and written into the version folder.
    public static string LauncherExe => Path.Combine(VersionDir, "RyzonLauncher.exe");

    public static void WriteLauncher()
    {
        using var res = typeof(Installer).Assembly.GetManifestResourceStream("RyzonLauncher.exe") ?? throw new FileNotFoundException("The Ryzon launcher is missing from this bootstrapper.");
        var bytes = new byte[res.Length]; res.ReadExactly(bytes);
        if (File.Exists(LauncherExe) && Convert.ToHexString(MD5.HashData(File.ReadAllBytes(LauncherExe))) == Convert.ToHexString(MD5.HashData(bytes))) return;
        try { File.WriteAllBytes(LauncherExe, bytes); }
        catch (IOException e) when (File.Exists(LauncherExe)) { Patcher.Log("launcher in use, the running one stays until the next launch: " + e.Message); }
    }

    // AppSettings.xml must point the client at Ryzon (an install made for the old ryzon.wtf domain is moved back).
    public static void FixBaseUrl()
    {
        var path = Path.Combine(VersionDir, "AppSettings.xml");
        try { if (File.Exists(path) && File.ReadAllText(path) is var t && t.Contains("www.ryzon.wtf")) File.WriteAllText(path, t.Replace("www.ryzon.wtf", "www.ryzonx.xyz")); } catch { }
    }

    /// <summary>When the setup host publishes a different bootstrapper, downloads it over the installed copy and restarts
    /// through it with the same arguments. Returns true when the caller should exit.</summary>
    public static async Task<bool> SelfUpdate(CancellationToken ct)
    {
        if (Environment.GetEnvironmentVariable("RYZON_BOOTSTRAPPER_UPDATED") == "1" || Version.Length == 0) return false;
        try
        {
            var lines = (await Http.GetStringAsync($"{SetupHost}{Version}-rbxInstallerPkgManifest.txt", ct)).Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
            if (lines.Count < 4 || lines[0] != "v0") return false;
            var want = lines[2].ToLowerInvariant();
            var self = Environment.ProcessPath!;
            if (Md5(self) == want) return false;
            Directory.CreateDirectory(Root);
            var exe = Path.Combine(Root, "RyzonBootstrapper.exe");
            var fresh = exe + ".new";
            using (var res = await Http.GetAsync(SetupHost + "RobloxPlayerInstaller.exe", ct))
            {
                res.EnsureSuccessStatusCode();
                await File.WriteAllBytesAsync(fresh, await res.Content.ReadAsByteArrayAsync(ct), ct);
            }
            if (Md5(fresh) != want) { File.Delete(fresh); Patcher.Log("self-update: the download didn't match the manifest"); return false; }
            // A running exe can be renamed but not overwritten.
            var old = exe + ".old";
            try { File.Delete(old); } catch { }
            if (File.Exists(exe)) File.Move(exe, old);
            File.Move(fresh, exe);
            Patcher.Log("self-update: installed the published bootstrapper, restarting through it");
            var psi = new System.Diagnostics.ProcessStartInfo(exe) { UseShellExecute = false };
            foreach (var a in App.Args) psi.ArgumentList.Add(a);
            psi.Environment["RYZON_BOOTSTRAPPER_UPDATED"] = "1";
            System.Diagnostics.Process.Start(psi);
            return true;
        }
        catch (Exception e) { Patcher.Log("self-update skipped: " + e.Message); return false; }
    }

    // What the previous installer (ryzon-setup, "RyzonSetup.exe") registered: its Add/Remove entry and shortcuts.
    // Its protocol key is the same one this bootstrapper takes over.
    static void RemoveLegacyInstaller()
    {
        try { Registry.CurrentUser.DeleteSubKeyTree(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\RyzonPlayer", false); } catch { }
        foreach (var dir in new[] { Environment.GetFolderPath(Environment.SpecialFolder.Programs), Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory) })
            try { var lnk = Path.Combine(dir, "Ryzon.lnk"); if (File.Exists(lnk)) File.Delete(lnk); } catch { }
        foreach (var name in new[] { "RyzonSetup.exe", "RyzonSetup.new.exe", "RyzonSetup.old.exe", "RyzonBootstrapper.exe.old" })
            try { var p = Path.Combine(Root, name); if (File.Exists(p) && !string.Equals(p, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase)) File.Delete(p); } catch { }
    }

    public static bool ProtocolRegistered
    {
        get { using var k = Registry.CurrentUser.OpenSubKey($@"Software\Classes\{Scheme}\shell\open\command"); return k?.GetValue("") is string s && s.Contains("RyzonBootstrapper"); }
    }
}
