using System.Text;
using Google.Protobuf;

namespace Rbx.Api.Site;

             
                                                                                                                                     
                                                                                                                                     
                                                                    
              
public static class HomeFeed
{
    sealed record F(int Field, int Wire, byte[] Data, ulong Val);

    static readonly Lazy<byte[]> Raw = new(() => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Site", "home-page.bin")));

    static List<F> Parse(byte[] b)
    {
        var o = new List<F>(); var s = new CodedInputStream(b); uint tag;
        while ((tag = s.ReadTag()) != 0)
        {
            var field = (int)(tag >> 3); var wire = (int)(tag & 7);
            switch (wire)
            {
                case 0: o.Add(new F(field, 0, [], s.ReadUInt64())); break;
                case 2: o.Add(new F(field, 2, s.ReadBytes().ToByteArray(), 0)); break;
                case 1: o.Add(new F(field, 1, BitConverter.GetBytes(s.ReadFixed64()), 0)); break;
                case 5: o.Add(new F(field, 5, BitConverter.GetBytes(s.ReadFixed32()), 0)); break;
                default: throw new InvalidOperationException("unsupported wire type");
            }
        }
        return o;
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
                case 2: o.WriteBytes(ByteString.CopyFrom(f.Data)); break;
                case 1: o.WriteFixed64(BitConverter.ToUInt64(f.Data)); break;
                case 5: o.WriteFixed32(BitConverter.ToUInt32(f.Data)); break;
            }
        }
        o.Flush(); return ms.ToArray();
    }

    static F Bytes(int field, byte[] data) => new(field, 2, data, 0);
                                                                                                                
    static string IdOf(F comp)
    {
        var s = new CodedInputStream(comp.Data); var tag = s.ReadTag();
        return tag >> 3 == 1 ? s.ReadString() : "";
    }

    // One universe as the tiles read it (UniverseData in the page's hydration content).
    public sealed record Game(long Id, long PlaceId, string Name, string Description, string CreatorType, long CreatorId, int Players,
        long Up, long Down, string? Genre, int MaxPlayers, DateTime Created, DateTime Updated, long Favorites, long Visits,
        string Maturity, string? Promo, long Video, IReadOnlyList<string> Tags, bool Locked);

    // A tile in Recommended For You. Sponsored tiles carry Roblox's Ad label with "Sponsored by <payer>".
    public sealed record Tile(long Id, bool Sponsored = false, string? Payer = null);

    public sealed record Curation(string Title, string Description, IReadOnlyList<(long Id, string? Badge)> Games);

    static F Str(int field, string v) => Bytes(field, Encoding.UTF8.GetBytes(v));
    static F Var(int field, long v) => new(field, 0, [], (ulong)v);

    const string Recommended = "100000000", Sponsored = "400000000";
    const string UserInfoKey = "user_info_widget";

    // The captured page with Ryzon's data: the sections Roblox shows (friends, the first rows of Recommended For You,
    // Continue, the curated row, the rest of Recommended For You, Favorites), each only when it has games, and the
    // universe data every tile reads (name, rating, players, maturity, promo text, hover video, tags).
    public static byte[] Build(IReadOnlyDictionary<long, Game> games, IReadOnlyList<Tile> recommended, IReadOnlyList<long> continueIds,
        IReadOnlyList<long> favoriteIds, Curation? curation, int friendCount, bool userInfo = false)
    {
        var top = Parse(Raw.Value);
        var wrapper = Parse(top.First(f => f.Field == 1).Data);
        var feed = Parse(wrapper.First(f => f.Field == 2).Data);
        var f41 = Parse(feed.First(f => f.Field == 41).Data);

        recommended = recommended.Where(t => games.ContainsKey(t.Id)).ToList();
        continueIds = continueIds.Where(games.ContainsKey).ToList();
        favoriteIds = favoriteIds.Where(games.ContainsKey).ToList();
        var curated = curation?.Games.Where(g => games.ContainsKey(g.Id)).ToList() ?? [];
        var shown = new HashSet<string> { "friends_carousel" };
        if (recommended.Count > 0) { shown.Add("recommended_for_you_grid-0"); shown.Add("recommended_for_you_grid-1"); }
        if (continueIds.Count > 0) shown.Add("continue_carousel");
        if (curated.Count > 0) shown.Add("curation_carousel");
        if (favoriteIds.Count > 0) shown.Add("favorites_carousel");

        var rebuilt = new List<F>();
        // The phone app (FFlagLuaAppSduiHomeUserInfo) draws the viewer's picture and name at the top of Home only when the
        // page has an entry for it: the captured page's own HomeUserInfoWidget template, which takes no data.
        var userInfoEntry = userInfo; var userInfoOrder = userInfo;
        foreach (var f in f41)
        {
            if (f.Field == 1 && userInfoEntry)
            {
                rebuilt.Add(Bytes(1, Write([Str(1, UserInfoKey), Bytes(2, Write([Str(2, "HomeUserInfoWidget")]))])));
                userInfoEntry = false;
            }
            if (f.Field == 2 && userInfoOrder) { rebuilt.Add(Str(2, UserInfoKey)); userInfoOrder = false; }
            if (f.Field == 1)
            {
                var id = IdOf(f);
                if (!shown.Contains(id)) continue;
                rebuilt.Add(id switch
                {
                    "friends_carousel" => WithFriendCount(f, friendCount),
                    "continue_carousel" => WithItems(f, continueIds.Take(40).Select(i => Item(games[i])), null, null),
                    "favorites_carousel" => WithItems(f, favoriteIds.Take(40).Select(i => Item(games[i])), null, null),
                    "curation_carousel" => WithItems(f, curated.Select(c => Item(games[c.Id], c.Badge)), curation!.Title, curation.Description),
                    _ => f,
                });
            }
            else if (f.Field == 2) { if (shown.Contains(Encoding.UTF8.GetString(f.Data))) rebuilt.Add(f); }
            else if (f.Field == 4) rebuilt.Add(Bytes(4, Collection(f, recommended, games)));
            else rebuilt.Add(f);
        }
        Replace(feed, 41, Write(rebuilt));
        Replace(wrapper, 2, Write(feed));
        Replace(top, 1, Write(wrapper));

        // The hydration content: one universe entry per game on the page.
        var at = top.FindIndex(f => f.Field == 2);
        top.RemoveAll(f => f.Field == 2);
        top.Insert(at, Bytes(2, Write(games.Values.Select(g => Bytes(2, Write([Str(1, g.Id.ToString()), Bytes(2, Universe(g))]))))));
        return Write(top);
    }

    // UniverseData (roblox.apppageplatform.shared.v1beta1), field by field.
    static byte[] Universe(Game g)
    {
        var age = g.Maturity == "Restricted" ? 17 : 0;
        var label = "Maturity: " + g.Maturity + (age > 0 ? $" • Ages {age}+" : "");
        var fields = new List<F>
        {
            Var(1, g.Id), Str(2, g.Name), Str(3, g.Description), Var(4, g.PlaceId), Str(5, g.CreatorType), Var(6, g.CreatorId),
            Var(7, g.Players), Var(8, g.Up), Var(9, g.Down),
        };
        if (g.Genre is { } genre) fields.Add(Str(13, genre));
        fields.AddRange([Var(15, g.MaxPlayers), Str(16, g.Created.ToString("o")), Str(17, g.Updated.ToString("o")), Var(18, g.Favorites), Var(19, g.Visits),
            Str(20, $"/games/{g.PlaceId}/{Slug(g.Name)}"), Var(21, age), Str(22, label), Str(23, g.Maturity), Var(27, g.Video)]);
        if (g.Promo is { Length: > 0 } promo) fields.Add(Str(29, promo));
        fields.AddRange(g.Tags.Select(t => Str(33, t)));
        return Write(fields);
    }

    static string Slug(string name)
    {
        var s = System.Text.RegularExpressions.Regex.Replace(name, "[^A-Za-z0-9]+", "-").Trim('-');
        return s.Length == 0 ? "unnamed" : s;
    }

    // A carousel item (ExperienceCarouselInputData.UniverseItem): the universe, its lock and its badge.
    static F Item(Game g, string? badge = null)
    {
        var fields = new List<F> { Str(1, g.Id.ToString()) };
        if (g.Locked) fields.Add(Var(5, 1));
        if (badge is not null) fields.Add(Str(10, badge));
        return Bytes(2, Write(fields));
    }

    // The Recommended For You collection: one UniverseItem per tile, sponsored ones flagged with their payer.
    static byte[] Collection(F captured, IReadOnlyList<Tile> tiles, IReadOnlyDictionary<long, Game> games)
    {
        var parts = Parse(captured.Data);
        var items = tiles.Select(t =>
        {
            var fields = new List<F> { Str(1, t.Id.ToString()) };
            if (t.Sponsored) fields.Add(Var(2, 1));
            if (games[t.Id].Locked) fields.Add(Var(5, 1));
            if (t.Sponsored && t.Payer is { Length: > 0 } payer) fields.Add(Str(14, payer));
            fields.Add(Str(25, t.Sponsored ? Sponsored : Recommended));
            fields.Add(Str(28, Guid.NewGuid().ToString()));
            return Bytes(1, Write([Bytes(2, Write(fields))]));
        });
        return Write([parts.First(p => p.Field == 1), Bytes(2, Write(items))]);
    }

    static void Replace(List<F> fields, int field, byte[] data)
    {
        var i = fields.FindIndex(f => f.Field == field);
        fields[i] = Bytes(field, data);
    }

                                                                                                                                    
    static F WithFriendCount(F comp, int count)
    {
        var parts = Parse(comp.Data);                                               
        var body = Parse(parts.First(p => p.Field == 2).Data);                                   
        var layout = Parse(body.First(b => b.Field == 1).Data);                      
        var row = Parse(layout.First(l => l.Field == 27).Data);               
        var i = row.FindIndex(r => r.Field == 5);
        if (i >= 0) row[i] = Var(5, count); else row.Add(Var(5, count));
        Replace(layout, 27, Write(row));
        Replace(body, 1, Write(layout));
        Replace(parts, 2, Write(body));
        return Bytes(1, Write(parts));
    }

    // A carousel's games (its sort's field 2 items), and its title and description when given.
    static F WithItems(F comp, IEnumerable<F> items, string? title, string? description)
    {
        var parts = Parse(comp.Data);
        var body = Parse(parts.First(p => p.Field == 2).Data);
        var layout = Parse(body.First(b => b.Field == 1).Data);
        var sort = Parse(layout.First(l => l.Field == 11).Data);
        var rebuilt = new List<F>();
        foreach (var f in sort)
        {
            if (f.Field == 2) continue;
            if (f.Field == 1 && title is not null) { rebuilt.Add(Str(1, title)); rebuilt.AddRange(items); continue; }
            if (f.Field == 7 && description is not null) { if (description.Length > 0) rebuilt.Add(Str(7, description)); continue; }
            rebuilt.Add(f);
            if (f.Field == 1) rebuilt.AddRange(items);
        }
        Replace(layout, 11, Write(rebuilt));
        Replace(body, 1, Write(layout));
        Replace(parts, 2, Write(body));
        return Bytes(1, Write(parts));
    }
}
