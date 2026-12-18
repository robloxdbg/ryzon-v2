using System.Globalization;
using System.Text;
using Google.Protobuf;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

// The game page of the phone apps. iOS 2.742 draws it from the server: POST
// apis/experience-details-api/v2/universes/{universeId}/experience-details answers an ExperienceDetailsPageResponse
// (roblox.apppageplatform.experiencedetails.v1beta1) as application/x-protobuf, and without it the app shows only the
// play button and "Something went wrong".
[ApiController]
public class ExperienceDetailsController(AppDb db) : ControllerBase
{
    [HttpPost("/_h/apis/experience-details-api/v2/universes/{universeId:long}/experience-details")]
    public async Task<IActionResult> Page(long universeId)
    {
        Response.Headers.CacheControl = "no-store";
        var e = await db.Experiences.AsNoTracking().Where(x => x.Id == universeId).Select(x => new
        {
            x.Id, x.RootPlaceId, x.Name, x.Description, x.CreatorType, x.CreatorTargetId, x.Genre, x.MaxPlayers, x.CreatedAt, x.UpdatedAt, x.Visits,
            Up = db.ExperienceVotes.Count(v => v.ExperienceId == x.Id && v.Up), Down = db.ExperienceVotes.Count(v => v.ExperienceId == x.Id && !v.Up),
            Favorites = db.ExperienceFavorites.Count(f => f.ExperienceId == x.Id),
        }).FirstOrDefaultAsync(HttpContext.RequestAborted);
        // Roblox's answer for a universe that does not exist.
        if (e is null) return new ContentResult { StatusCode = 404, Content = "Experience not found.", ContentType = "text/plain; charset=utf-8" };

        var group = e.CreatorType == CreatorType.Group;
        var creator = group
            ? await db.Groups.AsNoTracking().Where(g => g.Id == e.CreatorTargetId).Select(g => new { g.Name, g.HasVerifiedBadge }).FirstOrDefaultAsync()
            : await db.Users.AsNoTracking().Where(u => u.Id == e.CreatorTargetId).Select(u => new { Name = u.Username, u.HasVerifiedBadge }).FirstOrDefaultAsync();
        var data = HttpContext.RequestServices.GetRequiredService<CreatorStore>().Read(e.Id);
        var maturity = CreatorHubController.Maturities.Contains(data.ContentMaturity) ? data.ContentMaturity : "Minimal";
        var page = ExperienceDetailsPage.Build(new ExperienceDetailsPage.Universe(e.Id, e.RootPlaceId, e.Name, e.Description,
            group ? "Group" : "User", e.CreatorTargetId, creator?.Name ?? "", creator?.HasVerifiedBadge ?? false,
            Occupancy.For(HttpContext)(e.Id, e.RootPlaceId), e.Up, e.Down, e.Genre, e.MaxPlayers, e.CreatedAt, e.UpdatedAt, e.Favorites, e.Visits,
            maturity, data.PromotionalText, data.Tags));
        return File(page, "application/x-protobuf");
    }
}

// The page is Roblox's own response for a universe with no media, game passes or songs (captured from apis.roblox.com
// on 2026-12-17, Site/experience-details.bin). Its page entries are pointed at the universe asked for; its hydration
// data (the UniverseData, the creator and the maturity label) is rebuilt from Ryzon's; its templates and localized
// literals are Roblox's, unchanged.
public static class ExperienceDetailsPage
{
    static readonly Lazy<byte[]> Raw = new(() => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Site", "experience-details.bin")));

    // What the captured page names: its universe, root place and creator.
    const string CapturedUniverse = "2753915549", CapturedPlace = "7116289933", CapturedCreator = "User_2736168090";

    // The bar that holds the play button on phones. Roblox's template outlines it (stroke-default); in the app that outline
    // is a stray rectangle around the buttons, plain to see on the light themes, so the bar is sent without it.
    static readonly byte[] ActionBarOutlined = Encoding.UTF8.GetBytes("col size-full-0 auto-y gap-small bg-surface-0 align-x-center padding-x-medium padding-top-medium stroke-default");
    static readonly Dictionary<string, string> ActionBarStyle = new()
    {
        ["col size-full-0 auto-y gap-small bg-surface-0 align-x-center padding-x-medium padding-top-medium stroke-default"] =
            "col size-full-0 auto-y gap-small bg-surface-0 align-x-center padding-x-medium padding-top-medium",
    };

    public sealed record Universe(long Id, long PlaceId, string Name, string Description, string CreatorType, long CreatorId, string CreatorName,
        bool CreatorVerified, int Players, long Up, long Down, string? Genre, int MaxPlayers, DateTime Created, DateTime Updated, long Favorites,
        long Visits, string Maturity, string? Promo, IReadOnlyList<string> Tags);

    readonly record struct F(int Field, int Wire, byte[] Data, ulong Val);

    public static byte[] Build(Universe u)
    {
        var id = u.Id.ToString(CultureInfo.InvariantCulture);
        var creatorKey = $"{u.CreatorType}_{u.CreatorId}";
        var swap = new Dictionary<string, string> { [CapturedUniverse] = id, [CapturedPlace] = u.PlaceId.ToString(CultureInfo.InvariantCulture), [CapturedCreator] = creatorKey };
        var top = Parse(Raw.Value) ?? throw new InvalidDataException("experience-details.bin is not a protobuf message");
        for (var i = 0; i < top.Count; i++)
        {
            var f = top[i];
            if (f.Field == 1) top[i] = f with { Data = Swap(f.Data, swap, 0) };   // page entries
            else if (f.Field == 3 && f.Data.AsSpan().IndexOf(ActionBarOutlined) >= 0) top[i] = f with { Data = Swap(f.Data, ActionBarStyle, 0) };
            else if (f.Field == 2)                                                  // hydration data
                top[i] = f with
                {
                    Data = Write(Parse(f.Data)!.Select(h => h.Field switch
                    {
                        2 => Entry(2, id, UniverseData(u)),
                        3 => Entry(3, creatorKey, Creator(u)),
                        16 => Entry(16, id, Maturity(u.Maturity)),
                        _ => h with { Data = Swap(h.Data, swap, 0) },
                    }).ToList()),
                };
        }
        return Write(top);
    }

    static F Entry(int type, string key, byte[] value) => Bytes(type, Write([Str(1, key), Bytes(2, value)]));

    // UniverseData (roblox.apppageplatform.shared.v1beta1) with the fields Roblox's page sends: id, name, description,
    // rootPlaceId, creatorType, creatorId, playerCount, totalUpVotes, totalDownVotes, isVoiceSupported, isCameraSupported,
    // localizedFiatPrice, genreL1, genreL2, maximumServerSize, createdDate, updatedDate, favoriteCount, totalVisits,
    // isOfficiallyLicensed, refundPolicyText, refundArticleId, promotionalText, and the tags.
    static byte[] UniverseData(Universe u)
    {
        var fields = new List<F>
        {
            Var(1, u.Id), Str(2, u.Name), Str(3, u.Description), Var(4, u.PlaceId), Str(5, u.CreatorType), Var(6, u.CreatorId),
            Var(7, u.Players), Var(8, u.Up), Var(9, u.Down), Var(10, 0), Var(11, 0), Str(12, ""), Str(13, u.Genre ?? ""), Str(14, ""),
            Var(15, u.MaxPlayers), Str(16, Date(u.Created)), Str(17, Date(u.Updated)), Var(18, u.Favorites), Var(19, u.Visits),
            Var(24, 0), Str(25, ""), Str(26, ""), Str(29, u.Promo ?? ""), Var(31, 0),
        };
        fields.AddRange(u.Tags.Select(t => Str(33, t)));
        return Write(fields);
    }

    static string Date(DateTime t) => t.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    // The creator as the attribution row reads it: type, id, name, and the verified badge when there is one.
    static byte[] Creator(Universe u)
    {
        var fields = new List<F> { Str(1, u.CreatorType), Var(2, u.CreatorId), Str(3, u.CreatorName) };
        if (u.CreatorVerified) fields.Add(Var(4, 1));
        return Write(fields);
    }

    // The maturity label. Roblox gives a Minimal experience with no content descriptors the "Suitable for everyone" one.
    static byte[] Maturity(string maturity)
    {
        var fields = new List<F> { Str(1, maturity), Str(2, "Maturity: " + maturity) };
        if (maturity == "Minimal") fields.Add(Bytes(5, Write([Str(1, "all-ages-suitable-for-everyone"), Str(2, "Suitable for everyone"), Var(3, 1)])));
        return Write(fields);
    }

    // Every string in a message (and the messages inside it) that is exactly one of the map's keys becomes its value.
    // A part with nothing to change keeps its bytes as they were.
    static byte[] Swap(byte[] data, IReadOnlyDictionary<string, string> map, int depth)
    {
        if (depth > 48 || Parse(data) is not { } fields) return data;
        var changed = false;
        for (var i = 0; i < fields.Count; i++)
        {
            if (fields[i].Wire != 2) continue;
            var d = fields[i].Data;
            byte[]? now = null;
            foreach (var (from, to) in map)
                if (d.AsSpan().SequenceEqual(Encoding.UTF8.GetBytes(from))) { now = Encoding.UTF8.GetBytes(to); break; }
            now ??= Swap(d, map, depth + 1);
            if (!ReferenceEquals(now, d)) { fields[i] = fields[i] with { Data = now }; changed = true; }
        }
        return changed ? Write(fields) : data;
    }

    static List<F>? Parse(byte[] b)
    {
        if (b.Length == 0) return null;
        try
        {
            var o = new List<F>(); var s = new CodedInputStream(b); uint tag;
            while ((tag = s.ReadTag()) != 0)
            {
                var field = (int)(tag >> 3);
                switch ((int)(tag & 7))
                {
                    case 0: o.Add(new F(field, 0, [], s.ReadUInt64())); break;
                    case 1: o.Add(new F(field, 1, BitConverter.GetBytes(s.ReadFixed64()), 0)); break;
                    case 2: o.Add(new F(field, 2, s.ReadBytes().ToByteArray(), 0)); break;
                    case 5: o.Add(new F(field, 5, BitConverter.GetBytes(s.ReadFixed32()), 0)); break;
                    default: return null;
                }
            }
            return s.IsAtEnd ? o : null;
        }
        catch (InvalidProtocolBufferException) { return null; }
    }

    static byte[] Write(IEnumerable<F> fields)
    {
        using var ms = new MemoryStream(); var o = new CodedOutputStream(ms);
        foreach (var f in fields)
        {
            o.WriteTag(f.Field, (WireFormat.WireType)f.Wire);
            switch (f.Wire)
            {
                case 0: o.WriteUInt64(f.Val); break;
                case 1: o.WriteFixed64(BitConverter.ToUInt64(f.Data)); break;
                case 2: o.WriteBytes(ByteString.CopyFrom(f.Data)); break;
                case 5: o.WriteFixed32(BitConverter.ToUInt32(f.Data)); break;
            }
        }
        o.Flush(); return ms.ToArray();
    }

    static F Bytes(int field, byte[] data) => new(field, 2, data, 0);
    static F Str(int field, string v) => Bytes(field, Encoding.UTF8.GetBytes(v));
    static F Var(int field, long v) => new(field, 0, [], (ulong)v);
}
