using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

                                                                                                                          
sealed class PbField(int number, int wire, object value) { public int Number = number; public int Wire = wire; public object Value = value; }

static class PbTree
{
    static (ulong, int) Varint(byte[] b, int i) { ulong r = 0; int s = 0; while (true) { var c = b[i++]; r |= (ulong)(c & 127) << s; s += 7; if (c < 128) return (r, i); } }

    static bool Text(byte[] b)
    {
        string s; try { s = new UTF8Encoding(false, true).GetString(b); } catch { return false; }
        return s.All(c => c >= ' ' || c is '\n' or '\t');
    }

    static List<PbField>? TryParse(byte[] b)
    {
        var o = new List<PbField>(); int i = 0;
        try
        {
            while (i < b.Length)
            {
                var (t, n) = Varint(b, i); i = n; int f = (int)(t >> 3), w = (int)(t & 7);
                if (f == 0) return null;
                if (w == 0) { var (v, n2) = Varint(b, i); i = n2; o.Add(new PbField(f, w, v)); }
                else if (w == 2) { var (l, n2) = Varint(b, i); i = n2; if (i + (int)l > b.Length) return null; o.Add(new PbField(f, w, b[i..(i + (int)l)])); i += (int)l; }
                else if (w == 1) { o.Add(new PbField(f, w, b[i..(i + 8)])); i += 8; }
                else if (w == 5) { o.Add(new PbField(f, w, b[i..(i + 4)])); i += 4; }
                else return null;
            }
        }
        catch { return null; }
        return o;
    }

                                                                                                                         
    public static List<PbField> Parse(byte[] b)
    {
        var fields = TryParse(b) ?? [];
        foreach (var f in fields)
            if (f.Wire == 2 && f.Value is byte[] v && v.Length > 0 && !Text(v) && TryParse(v) is not null) f.Value = Parse(v);
        return fields;
    }

    public static byte[] Encode(List<PbField> fields)
    {
        using var ms = new MemoryStream();
        void Put(ulong n) { while (true) { var c = (byte)(n & 127); n >>= 7; if (n != 0) ms.WriteByte((byte)(c | 128)); else { ms.WriteByte(c); return; } } }
        foreach (var f in fields)
        {
            Put((ulong)(f.Number << 3 | f.Wire));
            switch (f.Value)
            {
                case ulong u: Put(u); break;
                case List<PbField> l: { var e = Encode(l); Put((ulong)e.Length); ms.Write(e); break; }
                case byte[] raw when f.Wire == 2: Put((ulong)raw.Length); ms.Write(raw); break;
                case byte[] raw: ms.Write(raw); break;
            }
        }
        return ms.ToArray();
    }

    public static bool Contains(List<PbField> l, string s) => l.Any(f => f.Value switch
    {
        byte[] b when f.Wire == 2 => Encoding.UTF8.GetString(b) == s,
        List<PbField> n => Contains(n, s),
        _ => false,
    });

    public static void Replace(List<PbField> l, Func<string, string?> map)
    {
        foreach (var f in l)
        {
            if (f.Value is List<PbField> n) Replace(n, map);
            else if (f.Wire == 2 && f.Value is byte[] b && b.Length > 0 && Text(b)) { var r = map(Encoding.UTF8.GetString(b)); if (r is not null) f.Value = Encoding.UTF8.GetBytes(r); }
        }
    }

                                                                                                      
    public static void Drop(List<PbField> l, string s)
    {
        l.RemoveAll(f => f.Value is List<PbField> n && n.Any(x => x.Value is byte[] b && x.Wire == 2 && Encoding.UTF8.GetString(b) == s));
        foreach (var f in l) if (f.Value is List<PbField> n) Drop(n, s);
    }
}

[ApiController]
public class CommunityPromptsController(AppDb db) : ControllerBase
{
    const string TemplateGroup = "33568905", TemplateUser = "89262109", TemplateUniverse = "6154874714";
    static readonly byte[] Template = System.IO.File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Site", "community-prompts.bin"));

    [HttpGet("/_h/apis/modals-api/v1/prompts")]
    public async Task<IActionResult> Prompts([FromQuery] string? entryPoint, [FromQuery] string? clientAttributes)
    {
        var empty = File(Array.Empty<byte>(), "application/x-protobuf");
        var me = HttpContext.CurrentUserOrNull();
        if (me is null || entryPoint != "CommunityPageOpen") return empty;
        long gid;
        try { gid = long.Parse(System.Text.Json.JsonDocument.Parse(clientAttributes ?? "{}").RootElement.GetProperty("groupId").GetString() ?? "0"); } catch { return empty; }
        var g = await db.Groups.AsNoTracking().FirstOrDefaultAsync(x => x.Id == gid);
        if (g is null || g.OwnerId != me.Id) return empty;
        var state = JsonNode.Parse(g.ConfigurationJson)!.AsObject();
        if (state["_completionDismissed"]?.GetValue<bool>() == true) return empty;

        var tree = PbTree.Parse(Template);
        if ((state["_forums"]?["categories"] as JsonArray)?.Count > 0) PbTree.Drop(tree, "CommunitySetupForumCard");
        if ((state["_announcements"] as JsonArray)?.Any(x => x?["published"]?.GetValue<bool>() ?? true) == true) PbTree.Drop(tree, "CommunityFirstAnnouncementCard");
        if (await GroupImageStore.CoverAssetIdAsync(db, gid) is not null) PbTree.Drop(tree, "CommunityCoverPhotoCard");
        var universe = await db.Set<Experience>().AsNoTracking().Where(u => u.CreatorType == CreatorType.Group && u.CreatorTargetId == gid).Select(u => (long?)u.Id).FirstOrDefaultAsync();
        if (universe is null) PbTree.Drop(tree, "CommunityFirstEventCard");
        string[] cards = ["CommunitySetupForumCard", "CommunityFirstAnnouncementCard", "CommunityFirstEventCard", "CommunityCoverPhotoCard"];
        if (!cards.Any(c => PbTree.Contains(tree, c))) return empty;
        PbTree.Replace(tree, s => s switch
        {
            TemplateGroup => gid.ToString(),
            TemplateUser => me.Id.ToString(),
            TemplateUniverse => universe?.ToString() ?? "0",
            _ => null,
        });
        return File(PbTree.Encode(tree), "application/x-protobuf");
    }

    [HttpPost("/_h/groups/v1/groups/{id:long}/completion/dismiss")]
    public async Task<IActionResult> Dismiss(long id)
    {
        var me = HttpContext.RequireUser();
        var g = await db.Groups.FirstOrDefaultAsync(x => x.Id == id && x.OwnerId == me.Id) ?? throw ApiException.NotFound();
        var state = JsonNode.Parse(g.ConfigurationJson)!.AsObject();
        state["_completionDismissed"] = true; g.ConfigurationJson = state.ToJsonString();
        await db.SaveChangesAsync();
        return NoContent();
    }
}
