using System.Text;
using Google.Protobuf;

namespace Rbx.Api.Site;

/// <summary>
/// The app's Charts page and a chart's detail page. Both are protobuf. Like <see cref="HomeFeed"/> they are built from a response
/// recorded from Roblox (Site/charts-page.bin, Site/charts-sort-detail.bin): the page layout, filter pills and card templates are kept,
/// the list of games in every chart and the game details block are replaced with this site's own experiences.
/// </summary>
public static class ChartsFeed
{
    sealed record F(int Field, int Wire, byte[] Data, ulong Val);

    static readonly Lazy<byte[]> PageRaw = new(() => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Site", "charts-page.bin")));
    static readonly Lazy<byte[]> DetailRaw = new(() => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Site", "charts-sort-detail.bin")));

    static List<F>? TryParse(byte[] b)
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

    static List<F> Parse(byte[] b) => TryParse(b)!;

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
    static F Str(int field, string v) => Bytes(field, Encoding.UTF8.GetBytes(v));
    static F Var(int field, long v) => new(field, 0, [], (ulong)v);
    static F? First(List<F> l, int field) => l.FirstOrDefault(f => f.Field == field);
    static void Replace(List<F> l, int field, byte[] data) { var i = l.FindIndex(f => f.Field == field); l[i] = Bytes(field, data); }

    /// <summary>The details block: one entry per game, the same one the home page carries.</summary>
    static F Details(IReadOnlyList<HomeFeed.Game> games) =>
        Bytes(2, Write(games.Select(g => Bytes(2, Write([Str(1, g.Id.ToString()), Bytes(2, Write([
            Var(1, g.Id), Str(2, g.Name), Var(4, g.PlaceId), Var(7, g.Players), Var(8, g.Up), Var(9, g.Down),
            Str(22, "Maturity: Minimal"), Str(23, "minimal")]))])))));

    /// <summary>A chart's own record: its title and ids (field 1, 4) are kept, the game list (repeated field 2) is replaced.</summary>
    static byte[] SortWith(byte[] sort, IReadOnlyList<HomeFeed.Game> games, string? id = null, string? title = null)
    {
        var f = Parse(sort); var o = new List<F>(); var added = false;
        foreach (var x in f)
        {
            if (x.Field == 2 && x.Wire == 2)
            {
                if (!added) { o.AddRange(games.Select(g => Bytes(2, Write([Str(1, g.Id.ToString())])))); added = true; }
                continue;
            }
            if (x.Field == 1 && title is not null) o.Add(Str(1, title));
            else if (x.Field == 4 && id is not null) o.Add(Str(4, id));
            else o.Add(x);
        }
        return Write(o);
    }

    static string? IdOf(List<F> sort) => First(sort, 4) is { } f ? Encoding.UTF8.GetString(f.Data) : null;
    static string? TitleOf(List<F> sort) => First(sort, 1) is { } f ? Encoding.UTF8.GetString(f.Data) : null;

    /// <summary>The page: every chart carries <paramref name="games"/> (re-ordered per chart by <paramref name="order"/>).</summary>
    public static byte[] Page(IReadOnlyList<HomeFeed.Game> games, Func<string, IReadOnlyList<HomeFeed.Game>> order)
    {
        var top = Parse(PageRaw.Value);
        var wrapper = Parse(First(top, 1)!.Data);
        var body = Parse(First(wrapper, 2)!.Data);
        var inner = Parse(First(body, 800)!.Data);
        for (var i = 0; i < inner.Count; i++)
        {
            if (inner[i].Field != 1) continue;
            var item = Parse(inner[i].Data);
            if (First(item, 2) is not { } meta) continue;
            var m = Parse(meta.Data);
            if (First(m, 1) is not { } m1) continue;
            List<F> m1f; try { m1f = Parse(m1.Data); } catch (Exception) { continue; }
            if (First(m1f, 11) is not { } sortF) continue;
            var sort = Parse(sortF.Data);
            var sortId = IdOf(sort) ?? "";
            Replace(m1f, 11, SortWith(sortF.Data, order(sortId)));
            Replace(m, 1, Write(m1f));
            Replace(item, 2, Write(m));
            inner[i] = Bytes(1, Write(item));
        }
        Replace(body, 800, Write(inner));
        Replace(wrapper, 2, Write(body));
        Replace(top, 1, Write(wrapper));
        var at = top.FindIndex(f => f.Field == 2);
        top.RemoveAll(f => f.Field == 2);
        top.Insert(at, Details(games));
        return Write(top);
    }

    /// <summary>A chart's detail page, named and filled for <paramref name="sortId"/>.</summary>
    public static byte[] Detail(string sortId, string title, IReadOnlyList<HomeFeed.Game> games)
    {
        var top = Parse(DetailRaw.Value);
        var wrapper = Parse(First(top, 1)!.Data);
        var head = Parse(First(wrapper, 1)!.Data);
        var ti = head.FindIndex(f => f.Field == 3);
        if (ti >= 0) head[ti] = Str(3, title);
        Replace(wrapper, 1, Write(head));
        var body = Parse(First(wrapper, 2)!.Data);
        Replace(body, 11, SortWith(First(body, 11)!.Data, games, sortId, title));
        Replace(wrapper, 2, Write(body));
        Replace(top, 1, Write(wrapper));
        var at = top.FindIndex(f => f.Field == 2);
        top.RemoveAll(f => f.Field == 2);
        top.Insert(at, Details(games));
        return Write(top);
    }

    /// <summary>The chart ids and titles the recorded page has, in order.</summary>
    public static IReadOnlyList<(string Id, string Title)> Sorts()
    {
        var top = Parse(PageRaw.Value);
        var body = Parse(First(Parse(First(top, 1)!.Data), 2)!.Data);
        var found = new List<(string, string)>();
        foreach (var x in Parse(First(body, 800)!.Data).Where(f => f.Field == 1))
        {
            var item = Parse(x.Data);
            if (First(item, 2) is not { } meta) continue;
            var m = Parse(meta.Data);
            if (First(m, 1) is not { } m1) continue;
            try { if (First(Parse(m1.Data), 11) is { } s) { var sort = Parse(s.Data); if (IdOf(sort) is { } id) found.Add((id, TitleOf(sort) ?? id)); } } catch (Exception) { }
        }
        return found;
    }
}
