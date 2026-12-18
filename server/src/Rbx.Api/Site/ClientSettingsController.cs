using Microsoft.AspNetCore.Mvc;

namespace Rbx.Api.Site;






[ApiController]
public class ClientSettingsController(IConfiguration config) : ControllerBase
{
    static readonly string[] Applications = ["PCDesktopClient", "PCClientBootstrapper", "PCStudioBootstrapper", "MacClientBootstrapper", "PCStudioApp", "SamsungAndroidApp", "GoogleAndroidTVApp", "iOSApp"];
    // Phones ask by these names. shortcut: both get the Samsung build's captured flags, capture their own if a flag turns out to differ.
    static string AndroidAlias(string name) => name.Equals("GoogleAndroidApp", StringComparison.OrdinalIgnoreCase) || name.Equals("AndroidApp", StringComparison.OrdinalIgnoreCase) ? "SamsungAndroidApp" : name;
    static readonly string[] ClientBinaries = ["WindowsPlayer", "MacPlayer"];
    
    
    static readonly Dictionary<string, string[]> CompressedDictionaries = new(StringComparer.OrdinalIgnoreCase)
    {
        ["PCDesktopClient"] = ["c90a6b9d38912a3dc3a74561177c0fcdab8212ba1951b3256a25a9751efb153f",
            "3274c4fe58582a02c0acdd9dd5463043c248ff1045b054f59923a70665a8ca79"],
        ["MacDesktopClient"] = ["c90a6b9d38912a3dc3a74561177c0fcdab8212ba1951b3256a25a9751efb153f",
            "3274c4fe58582a02c0acdd9dd5463043c248ff1045b054f59923a70665a8ca79"],
        // iOS app 2.742: asks only for settings-compressed/application/iOSApp/<dictionary hash>.dcz and shows a connection
        // error when that fails. Its flags start as a copy of PCDesktopClient.json (same 742 engine, proven against the RCC).
        ["iOSApp"] = ["c90a6b9d38912a3dc3a74561177c0fcdab8212ba1951b3256a25a9751efb153f",
            "3274c4fe58582a02c0acdd9dd5463043c248ff1045b054f59923a70665a8ca79"],
    };
    static readonly string[] MobileBinaries = ["AppAndroidTeleV1.720.1157"];

    [HttpGet("/_h/clientsettings/v2/settings/application/{name}")]
    [HttpGet("/_h/clientsettingscdn/v2/settings/application/{name}")]
    public IActionResult Settings(string name) => SettingsFile(Applications, AndroidAlias(name));

    // The older form some 0.742 code paths still use: ?applicationName=PCDesktopClient, same body.
    [HttpGet("/_h/clientsettings/v1/settings/application")]
    [HttpGet("/_h/clientsettingscdn/v1/settings/application")]
    public IActionResult SettingsV1([FromQuery] string? applicationName) => string.IsNullOrEmpty(applicationName) ? NotFound() : SettingsFile(Applications, AndroidAlias(applicationName));

    
    
    
    [HttpGet("/_h/clientsettings/v2/settings-compressed/application/{name}/{hash}.dcz")]
    [HttpGet("/_h/clientsettingscdn/v2/settings-compressed/application/{name}/{hash}.dcz")]
    // Roblox puts some PCs in test groups ("buckets") that the app keeps asking by; every group gets the same settings.
    [HttpGet("/_h/clientsettings/v2/settings-compressed/application/{name}/bucket/{bucket}/{hash}.dcz")]
    [HttpGet("/_h/clientsettingscdn/v2/settings-compressed/application/{name}/bucket/{bucket}/{hash}.dcz")]
    public IActionResult CompressedSettings(string name, string hash)
    {
        var app = CompressedDictionaries.Keys.FirstOrDefault(a => a.Equals(name, StringComparison.OrdinalIgnoreCase));
        var root = config["Pages:Root"];
        if (app is null || string.IsNullOrEmpty(root)) return NotFound();
        var known = hash.ToLowerInvariant();
        if (!System.Text.RegularExpressions.Regex.IsMatch(known, "^[0-9a-f]{64}$")) return NotFound();
        var path = Path.GetFullPath(Path.Combine(root, "client-settings", "compressed", app, known + ".dcz"));
        return System.IO.File.Exists(path) ? PhysicalFile(path, "application/octet-stream") : NotFound();
    }

    [HttpGet("/_h/clientsettings/v2/client-version/{name}")]
    [HttpGet("/_h/clientsettingscdn/v2/client-version/{name}")]
    public IActionResult ClientVersion(string name)
    {
        // Studio's version is the one tools/studio-package/build_studio.py last published.
        if (name.Equals("WindowsStudio64", StringComparison.OrdinalIgnoreCase))
        {
            var studio = Path.Combine(config["Deploy:Root"] ?? @"C:\ryzon-local\deploy", "studio.json");
            Response.Headers.CacheControl = "no-cache";
            return System.IO.File.Exists(studio) ? PhysicalFile(studio, "application/json") : NotFound();
        }
        return SettingsFile(ClientBinaries, name, "client-version");
    }

    [HttpGet("/_h/clientsettings/v1/mobile-client-version/{name}")]
    [HttpGet("/_h/clientsettingscdn/v1/mobile-client-version/{name}")]
    public IActionResult MobileBinaryVersion(string name) => SettingsFile(MobileBinaries, name, "mobile-client-version");

    
    IActionResult SettingsFile(string[] allowed, string name, string folder = "")
    {
        var known = allowed.FirstOrDefault(a => a.Equals(name, StringComparison.OrdinalIgnoreCase));
        var root = config["Pages:Root"];
        if (known is null || string.IsNullOrEmpty(root)) return NotFound();
        var path = Path.GetFullPath(Path.Combine(root, "client-settings", folder, known + ".json"));
        return System.IO.File.Exists(path) ? PhysicalFile(path, "application/json") : NotFound();
    }

    
    [HttpGet("/_h/clientsettings/v1/mobile-client-version")]
    [HttpGet("/_h/clientsettingscdn/v1/mobile-client-version")]
    public IActionResult MobileClientVersion() =>
        Content("""{"data":{"UpgradeAction":"None"}}""", "application/json"); 

    
    [HttpGet("/_h/clientsettings/v2/ota-version/{name}")]
    [HttpGet("/_h/clientsettingscdn/v2/ota-version/{name}")]
    public IActionResult OtaVersion(string name) => Ok(Array.Empty<object>());

    [HttpGet("/_h/clientsettings/v2/user-channel")]
    [HttpGet("/_h/clientsettingscdn/v2/user-channel")]
    public IActionResult UserChannel() => Ok(new { channelName = "LIVE" });
}
