using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

// Ryzon's own scripts in every game: Site/game-addons/nexus-dynamics.rbxmx (Nexus Dynamics, built by
// tools/game-addons/build_nexus.py) goes into the place's ServerScriptService, with this site's staff as its ranks and
// the staff and pink badge attributes for the player list. The game server gets a copy of the place file with it
// (Uploads/addon-places, one file per place version and staff list); the place's own versions are never changed.
// GameAddons:Nexus = false turns it off. GameAddons:NexusRanks maps Toolbox departments to Nexus ranks (5 Owner,
// 4 Developer, 3 Admin, 2 Mod, 1 VIP); a staff account with no listed department gets the "*" rank.
public static class GameAddons
{
    static readonly string AddonFile = Path.Combine(AppContext.BaseDirectory, "Site", "game-addons", "nexus-dynamics.rbxmx");
    const string Placeholder = "--[[RYZON_STAFF]] { ranks = {}, admins = {}, colors = {} }";
    static readonly SemaphoreSlim Gate = new(1, 1);

    static readonly Dictionary<string, int> DefaultRanks = new() { ["admins"] = 5, ["moderators"] = 3, ["*"] = 2 };

    // The staff table the RyzonStaff ModuleScript returns.
    public static async Task<string> StaffLuaAsync(AppDb db, IConfiguration config)
    {
        var map = config.GetSection("GameAddons:NexusRanks").GetChildren()
            .Where(c => int.TryParse(c.Value, out _)).ToDictionary(c => c.Key, c => int.Parse(c.Value!));
        if (map.Count == 0) map = DefaultRanks;
        var staff = await db.Users.AsNoTracking().Where(u => u.IsAdmin).OrderBy(u => u.Id).ToListAsync();
        var colors = await BadgeColors.AllAsync(db);
        var sb = new StringBuilder("{ ranks = {");
        foreach (var u in staff)
        {
            var roles = StaffGate.RolesOf(u);
            var rank = roles.Select(r => map.GetValueOrDefault(r)).DefaultIfEmpty(0).Max();
            if (rank == 0) rank = map.GetValueOrDefault("*");
            if (rank > 0) sb.Append($" [\"{u.Id}\"] = {Math.Clamp(rank, 1, 5)},");
        }
        sb.Append(" }, admins = {");
        foreach (var u in staff) sb.Append($" [\"{u.Id}\"] = true,");
        sb.Append(" }, colors = {");
        foreach (var (id, color) in colors.OrderBy(kv => kv.Key)) sb.Append($" [\"{id}\"] = \"{color}\",");
        sb.Append(" } }");
        return sb.ToString();
    }

    // The place file to start a game server with: a copy with the add-ons in it, or the original when they are off,
    // missing, or the place isn't an XML place.
    public static async Task<string?> PlaceForAsync(string? placeFile, AppDb db, IConfiguration config, ILogger log)
    {
        if (placeFile is null || !config.GetValue("GameAddons:Nexus", true) || !File.Exists(placeFile) || !File.Exists(AddonFile)) return placeFile;
        try
        {
            var staff = await StaffLuaAsync(db, config);
            var info = new FileInfo(placeFile);
            var addonInfo = new FileInfo(AddonFile);
            var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
                $"{info.FullName}|{info.Length}|{info.LastWriteTimeUtc.Ticks}|{addonInfo.Length}|{addonInfo.LastWriteTimeUtc.Ticks}|{staff}")))[..32].ToLowerInvariant();
            var dir = Path.Combine(Path.GetFullPath(config["Uploads:Dir"] ?? Path.Combine(AppContext.BaseDirectory, "uploads")), "addon-places");
            var target = Path.Combine(dir, key + ".rbxlx");
            if (File.Exists(target)) return target;
            await Gate.WaitAsync();
            try
            {
                if (File.Exists(target)) return target;
                Directory.CreateDirectory(dir);
                var addon = AddonItem(staff);
                if (addon is null) return placeFile;
                var temp = target + ".tmp";
                if (!Inject(placeFile, temp, addon)) { File.Delete(temp); return placeFile; }
                File.Move(temp, target, true);
                Prune(dir, target);
                return target;
            }
            finally { Gate.Release(); }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log.LogWarning(e, "game add-ons could not be added to {Place}; starting it without them", placeFile);
            return placeFile;
        }
    }

    // The add-on's <Item> (without the <roblox> wrapper), with this server's staff table.
    static byte[]? AddonItem(string staff)
    {
        var text = File.ReadAllText(AddonFile);
        var start = text.IndexOf("<Item", StringComparison.Ordinal);
        var end = text.LastIndexOf("</roblox>", StringComparison.Ordinal);
        if (start < 0 || end < start || !text.Contains(Placeholder)) return null;
        // The staff table is digits, quotes and #hex only, so it needs no XML escaping.
        return Encoding.UTF8.GetBytes(text[start..end].Replace(Placeholder, staff));
    }

    // Copies the place, inserting the add-on as the first child of ServerScriptService (or in a new ServerScriptService
    // right after <roblox ...> when the place has none). Streams, so a big place isn't read into memory.
    static bool Inject(string from, string to, byte[] addon)
    {
        using var input = File.OpenRead(from);
        var head = new byte[8];
        if (input.Read(head, 0, 8) < 8 || Encoding.ASCII.GetString(head) == "<roblox!") return false; // binary place
        input.Position = 0;
        var sss = Find(input, "<Item class=\"ServerScriptService\""u8.ToArray(), 0);
        long at;
        byte[] insert;
        if (sss >= 0 && Find(input, "</Properties>"u8.ToArray(), sss) is var props and >= 0)
        {
            at = props + "</Properties>".Length;
            insert = addon;
        }
        else
        {
            var rootTag = Find(input, "<roblox"u8.ToArray(), 0);
            if (rootTag < 0) return false;
            var close = Find(input, ">"u8.ToArray(), rootTag);
            if (close < 0) return false;
            at = close + 1;
            insert = [.. "<Item class=\"ServerScriptService\" referent=\"RYZNXSSS\"><Properties><string name=\"Name\">ServerScriptService</string></Properties>"u8.ToArray(),
                .. addon, .. "</Item>"u8.ToArray()];
        }
        using var output = File.Create(to);
        input.Position = 0;
        Copy(input, output, at);
        output.Write(insert);
        input.CopyTo(output);
        return true;
    }

    static void Copy(Stream input, Stream output, long count)
    {
        var buffer = new byte[1 << 20];
        while (count > 0)
        {
            var n = input.Read(buffer, 0, (int)Math.Min(buffer.Length, count));
            if (n <= 0) throw new IOException("place file ended early");
            output.Write(buffer, 0, n);
            count -= n;
        }
    }

    // Offset of the first match at or after `from`, or -1.
    static long Find(Stream s, byte[] pattern, long from)
    {
        var buffer = new byte[(1 << 20) + pattern.Length];
        var carry = 0;
        s.Position = from;
        var baseOffset = from;
        while (true)
        {
            var n = s.Read(buffer, carry, buffer.Length - carry);
            if (n <= 0) return -1;
            var len = carry + n;
            var i = buffer.AsSpan(0, len).IndexOf(pattern);
            if (i >= 0) return baseOffset + i;
            carry = Math.Min(pattern.Length - 1, len);
            Array.Copy(buffer, len - carry, buffer, 0, carry);
            baseOffset += len - carry;
        }
    }

    // Keeps the newest 200 copies (old place versions and staff lists).
    static void Prune(string dir, string keep)
    {
        foreach (var f in new DirectoryInfo(dir).GetFiles("*.rbxlx").OrderByDescending(f => f.LastWriteTimeUtc).Skip(200))
            if (f.FullName != keep) try { f.Delete(); } catch (IOException) { }
    }
}
