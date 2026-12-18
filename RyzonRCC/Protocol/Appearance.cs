using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using RyzonRCC.World;

namespace RyzonRCC.Protocol;

                                                                                                                                            
public sealed class Appearance
{
    public Dictionary<string, Color3u8Val> Colors { get; } = new(StringComparer.Ordinal);
    public string? Shirt, Pants, TShirt, Face;
                                                                                                 
    public bool R15;
    // Layered clothing and skinned meshes. On trial for one account while it is proven on real clients.
    public bool Layered;
    // A worn head that is a mesh on a Part (such as Headless) rather than a MeshPart.
    public WorldInstance? HeadMesh;
    public List<WorldInstance> Accessories { get; } = new();
    // Worn animation pack: Animate state name (idle, jump, ...) to animation id.
    public Dictionary<string, string> Animations { get; } = new(StringComparer.Ordinal);
    // The emote wheel from the avatar editor: slot (1-8), emote asset (catalog id) and its name.
    public List<(int Slot, long AssetId, string Name)> Emotes { get; } = [];
                                                                                   
    public Dictionary<string, WorldInstance> Body { get; } = new(StringComparer.Ordinal);
    public float WidthScale = 1, HeightScale = 1, DepthScale = 1, HeadScale = 1;
    public float BodyTypeScale, ProportionScale;

                                                                       
    public static string Api = "http://127.0.0.1:12000";

    static readonly HttpClient Http = new(new HttpClientHandler { AutomaticDecompression = System.Net.DecompressionMethods.All }) { Timeout = TimeSpan.FromSeconds(8) };
    static readonly System.Collections.Concurrent.ConcurrentDictionary<long, byte[]> Assets = new();

    static readonly (string Part, string Key, int Default)[] Parts =
    [
        ("Head", "headColorId", 24), ("Torso", "torsoColorId", 23), ("Left Arm", "leftArmColorId", 24),
        ("Right Arm", "rightArmColorId", 24), ("Left Leg", "leftLegColorId", 119), ("Right Leg", "rightLegColorId", 119),
    ];

    public Color3u8Val ColorOf(string part) => Colors.TryGetValue(part, out var c) ? c : Rgb(Parts.FirstOrDefault(p => p.Part == part).Default);

    static Color3u8Val Rgb(int brickColor)
    {
        var (r, g, b) = BrickColors.ToRgb(brickColor == 0 ? 194 : brickColor);
        return new Color3u8Val(r, g, b);
    }

                                                                                                                       
    public static async Task<Appearance> LoadAsync(string api, long userId)
    {
        var look = new Appearance();
        api = api.TrimEnd('/');
        try
        {
            using var doc = JsonDocument.Parse(await Http.GetStringAsync($"{api}/_h/avatar/v1/users/{userId}/avatar"));
            look.R15 = doc.RootElement.TryGetProperty("playerAvatarType", out var kind) && kind.GetString() == "R15";
            if (doc.RootElement.TryGetProperty("bodyColors", out var colors))
                foreach (var (part, key, def) in Parts)
                    look.Colors[part] = Rgb(colors.TryGetProperty(key, out var v) ? v.GetInt32() : def);
            if (doc.RootElement.TryGetProperty("scales", out var scales))
            {
                float Scale(string key) => scales.TryGetProperty(key, out var v) && v.GetSingle() is var f && f is >= 0.5f and <= 2f ? f : 1f;
                (look.WidthScale, look.HeightScale, look.DepthScale, look.HeadScale) = (Scale("width"), Scale("height"), Scale("depth"), Scale("head"));
                float Blend(string key) => scales.TryGetProperty(key, out var v) && v.GetSingle() is var f && f is >= 0f and <= 1f ? f : 0f;
                (look.BodyTypeScale, look.ProportionScale) = (Blend("bodyType"), Blend("proportion"));
            }
            if (doc.RootElement.TryGetProperty("emotes", out var emotes) && emotes.ValueKind == JsonValueKind.Array)
                foreach (var e in emotes.EnumerateArray())
                    if (e.TryGetProperty("assetId", out var eid) && eid.TryGetInt64(out var emoteId) && e.TryGetProperty("position", out var pos)
                        && pos.TryGetInt32(out var slot) && slot is >= 1 and <= 8 && look.Emotes.Count < 8)
                        look.Emotes.Add((slot, emoteId, e.TryGetProperty("assetName", out var n) && n.GetString() is { Length: > 0 } name ? name : $"Emote {emoteId}"));
            if (!doc.RootElement.TryGetProperty("assets", out var assets)) return look;
            var wanted = assets.EnumerateArray()
                .Select(a => (Id: a.GetProperty("id").GetInt64(), Type: a.GetProperty("assetType").GetProperty("id").GetInt32()))
                .Where(a => a.Type is 2 or 8 or 11 or 12 or 17 or 18 or >= 27 and <= 31 or >= 41 and <= 47 or >= 64 and <= 72 or 79 or >= 48 and <= 56)
                .Take(32).ToList();
            await look.FillAsync(api, wanted, $"user {userId}");
            // Layered clothing needs a cage on the body it wraps. A default blocky body has none, so it keeps the rigid look.
            look.Layered = userId == 5 && new[] { "UpperTorso", "LowerTorso", "LeftUpperArm", "RightUpperArm" }
                .All(n => look.Body.TryGetValue(n, out var part) && part.Children.Any(c => c.ClassName == "WrapTarget"));
        }
        catch (Exception e) { Log.Warn($"avatar of user {userId}: {e.Message}"); }
        return look;
    }

    // Downloads the worn assets (id, asset type) in parallel and puts each on.
    async Task FillAsync(string api, IReadOnlyList<(long Id, int Type)> wanted, string whose)
    {
        var files = await Task.WhenAll(wanted.Select(a => AssetAsync(api, a.Id,
            a.Type is 17 or 79 ? "&assetResolutionMode=MPHA&expectedAssetType=DynamicHead" : "")));
        for (int i = 0; i < wanted.Count; i++)
        {
            if (files[i] is not { } file) continue;
            try { Add(wanted[i].Type, file); }
            catch (Exception e) { Log.Warn($"avatar asset {wanted[i].Id} of {whose}: {e.Message}"); }
        }
    }

    // A HumanoidDescription as scripts set it (Players:CreateHumanoidModelFromDescription, Humanoid:ApplyDescription):
    // {r15, colors:{Head:[r,g,b],...}, scales:{width,...}, assets:[[id,type],...]} with colors 0-255.
    public static async Task<Appearance> FromDescriptionAsync(JsonElement spec)
    {
        var look = new Appearance { R15 = spec.TryGetProperty("r15", out var r) && r.ValueKind == JsonValueKind.True };
        if (spec.TryGetProperty("colors", out var colors) && colors.ValueKind == JsonValueKind.Object)
            foreach (var c in colors.EnumerateObject())
                if (c.Value.ValueKind == JsonValueKind.Array && c.Value.GetArrayLength() == 3)
                    look.Colors[c.Name] = new Color3u8Val((byte)Math.Clamp(c.Value[0].GetDouble(), 0, 255),
                        (byte)Math.Clamp(c.Value[1].GetDouble(), 0, 255), (byte)Math.Clamp(c.Value[2].GetDouble(), 0, 255));
        if (spec.TryGetProperty("scales", out var scales) && scales.ValueKind == JsonValueKind.Object)
        {
            float Get(string key, float def, float min, float max) =>
                scales.TryGetProperty(key, out var v) && v.TryGetDouble(out var d) ? Math.Clamp((float)d, min, max) : def;
            (look.WidthScale, look.HeightScale, look.DepthScale, look.HeadScale) =
                (Get("width", 1, 0.1f, 10), Get("height", 1, 0.1f, 10), Get("depth", 1, 0.1f, 10), Get("head", 1, 0.1f, 10));
            (look.BodyTypeScale, look.ProportionScale) = (Get("bodyType", 0, 0, 1), Get("proportion", 0, 0, 1));
        }
        var wanted = new List<(long, int)>();
        if (spec.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            foreach (var a in assets.EnumerateArray())
                if (a.ValueKind == JsonValueKind.Array && a.GetArrayLength() == 2 && a[0].TryGetInt64(out var id) && id > 0 && a[1].TryGetInt32(out var type))
                    wanted.Add((id, type));
        await look.FillAsync(Api.TrimEnd('/'), wanted.Distinct().Take(48).ToList(), "a HumanoidDescription");
        return look;
    }

    // The avatar JSON scripts read (Players:GetHumanoidDescriptionFromUserId, GetCharacterAppearanceInfoAsync).
    // Null when the user doesn't exist.
    public static async Task<string?> AvatarJsonAsync(long userId)
    {
        using var reply = await Http.GetAsync($"{Api.TrimEnd('/')}/_h/avatar/v1/users/{userId}/avatar");
        if (reply.StatusCode is System.Net.HttpStatusCode.NotFound or System.Net.HttpStatusCode.BadRequest) return null;
        reply.EnsureSuccessStatusCode();
        return await reply.Content.ReadAsStringAsync();
    }

    static async Task<byte[]?> AssetAsync(string api, long id, string query = "")
    {
        if (Assets.TryGetValue(id, out var cached)) return cached;
        try
        {
            var bytes = await Http.GetByteArrayAsync($"{api}/_h/assetdelivery/v1/asset?id={id}&dontRedirect=true{query}");
            if (bytes.Length > 2 && bytes[0] == 0x1f && bytes[1] == 0x8b)
            {
                using var unpacked = new MemoryStream();
                using (var gzip = new GZipStream(new MemoryStream(bytes), CompressionMode.Decompress)) gzip.CopyTo(unpacked);
                bytes = unpacked.ToArray();
            }
            if (Assets.Count < 500) Assets[id] = bytes;
            return bytes;
        }
        catch (Exception e) { Log.Warn($"avatar asset {id}: {e.Message}"); return null; }
    }

    void Add(int type, byte[] file)
    {
        var items = Read(file);
        WorldInstance? Find(IEnumerable<WorldInstance> list, params string[] classes)
        {
            foreach (var x in list)
            {
                if (classes.Contains(x.ClassName)) return x;
                if (Find(x.Children, classes) is { } deeper) return deeper;
            }
            return null;
        }
        string? Content(string cls, string prop) =>
            Find(items, cls) is { } x && x.Props.GetValueOrDefault(prop) is string url && url.Length > 0 ? Normalise(url) : null;

        WorldInstance? Part(IEnumerable<WorldInstance> list, string name)
        {
            foreach (var x in list)
            {
                if (x.ClassName == "MeshPart" && x.Props.GetValueOrDefault("Name") as string == name) return x;
                if (Part(x.Children, name) is { } deeper) return deeper;
            }
            return null;
        }

        switch (type)
        {
            case 17: case 79:
                if (Part(items, "Head") is { } head) Body["Head"] = head;
                else HeadMesh = Find(items, "SpecialMesh");
                break;
            case >= 27 and <= 31:
                var folder = items.FirstOrDefault(i => i.Props.GetValueOrDefault("Name") as string == "R15ArtistIntent")
                    ?? items.FirstOrDefault(i => i.Props.GetValueOrDefault("Name") as string == "R15Fixed");
                if (folder is null) break;
                foreach (var part in folder.Children.Where(c => c.ClassName == "MeshPart"))
                    if (part.Props.GetValueOrDefault("Name") is string n && R15Look.BodyParts.Contains(n)) Body[n] = part;
                break;
            case >= 48 and <= 56:
                foreach (var set in items.Where(i => i.Props.GetValueOrDefault("Name") as string == "R15Anim"))
                    foreach (var state in set.Children)
                        if (state.Props.GetValueOrDefault("Name") is string stateName
                            && Find(state.Children, "Animation") is { } animation
                            && animation.Props.GetValueOrDefault("AnimationId") is string animationUrl && animationUrl.Length > 0)
                            Animations[stateName] = Normalise(animationUrl);
                break;
            case 11: Shirt = Content("Shirt", "ShirtTemplate"); break;
            case 12: Pants = Content("Pants", "PantsTemplate"); break;
            case 2: TShirt = Content("ShirtGraphic", "Graphic"); break;
            case 18: Face = Content("Decal", "Texture"); break;
            default:
                if (Find(items, "Accessory", "Hat", "Accoutrement") is { } accessory) Accessories.Add(accessory);
                break;
        }
    }

    // A model asset's top-level instances, fetched through the site's assetdelivery (require(assetId), InsertService).
    // Null when the asset can't be fetched; throws when it isn't a model file.
    public static List<WorldInstance>? LoadModel(long id)
    {
        var bytes = AssetAsync(Api, id).GetAwaiter().GetResult();
        return bytes is null ? null : Read(bytes);
    }

    // The same without blocking a thread while the file downloads (the game server fetches script-loaded models this way).
    // A mesh asset's size (its vertices' bounds, in studs), for MeshParts made from a MeshId; null if it can't be read.
    public static async Task<Vec3Val?> MeshSizeAsync(long id)
    {
        var bytes = await AssetAsync(Api, id).ConfigureAwait(false);
        return bytes is null ? null : MeshBounds(bytes);
    }

    // Roblox mesh files: text 1.00/1.01, binary 2.00 to 5.00 (header size, then vertices whose first 12 bytes are the
    // position) and 6.00/7.00 chunks (an uncompressed COREMESH chunk). 1.00 positions are at half scale.
    public static Vec3Val? MeshBounds(byte[] b)
    {
        int nl = Array.IndexOf(b, (byte)'\n');
        if (nl < 8 || nl > 32) return null;
        var head = Encoding.ASCII.GetString(b, 0, nl).Trim();
        if (!head.StartsWith("version ")) return null;
        var ver = head[8..];
        float minX = float.MaxValue, minY = float.MaxValue, minZ = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue, maxZ = float.MinValue;
        void Add(float x, float y, float z)
        {
            if (!float.IsFinite(x) || !float.IsFinite(y) || !float.IsFinite(z)) return;
            minX = Math.Min(minX, x); minY = Math.Min(minY, y); minZ = Math.Min(minZ, z);
            maxX = Math.Max(maxX, x); maxY = Math.Max(maxY, y); maxZ = Math.Max(maxZ, z);
        }
        void Verts(int at, int count, int stride)
        {
            for (int i = 0; i < count && at + i * stride + 12 <= b.Length; i++)
            {
                int o = at + i * stride;
                Add(BitConverter.ToSingle(b, o), BitConverter.ToSingle(b, o + 4), BitConverter.ToSingle(b, o + 8));
            }
        }
        try
        {
            int p = nl + 1;
            if (ver is "1.00" or "1.01")
            {
                float scale = ver == "1.00" ? 0.5f : 1f;
                var text = Encoding.ASCII.GetString(b, p, b.Length - p);
                var lines = text.Split('\n');
                if (lines.Length < 2) return null;
                // Each face's vertices: [px,py,pz][nx,ny,nz][u,v,w]; every third bracket is a position.
                var m = Regex.Matches(lines[1], @"\[([^\]]*)\]");
                for (int i = 0; i + 2 < m.Count; i += 3)
                {
                    var f = m[i].Groups[1].Value.Split(',');
                    if (f.Length < 3) continue;
                    float P(int k) => float.Parse(f[k], System.Globalization.CultureInfo.InvariantCulture) * scale;
                    Add(P(0), P(1), P(2));
                }
            }
            else if (ver == "2.00")
            {
                int hs = BitConverter.ToUInt16(b, p), stride = b[p + 2];
                int verts = (int)BitConverter.ToUInt32(b, p + 4);
                Verts(p + hs, verts, stride);
            }
            else if (ver is "3.00" or "3.01")
            {
                int hs = BitConverter.ToUInt16(b, p), stride = b[p + 2];
                int verts = (int)BitConverter.ToUInt32(b, p + 8);
                Verts(p + hs, verts, stride);
            }
            else if (ver is "4.00" or "4.01" or "5.00")
            {
                int hs = BitConverter.ToUInt16(b, p);
                int verts = (int)BitConverter.ToUInt32(b, p + 4);
                Verts(p + hs, verts, 40);
            }
            else if (ver.StartsWith("6.") || ver.StartsWith("7."))
            {
                while (p + 16 <= b.Length)
                {
                    var type = Encoding.ASCII.GetString(b, p, 8);
                    uint cv = BitConverter.ToUInt32(b, p + 8);
                    int size = (int)BitConverter.ToUInt32(b, p + 12);
                    int data = p + 16;
                    if (type == "COREMESH" && cv == 1)
                    {
                        int verts = (int)BitConverter.ToUInt32(b, data);
                        Verts(data + 4, verts, 40);
                        break;
                    }
                    p = data + size;
                }
            }
        }
        catch (Exception) { return null; }
        if (minX > maxX) return null;
        return new Vec3Val(maxX - minX, maxY - minY, maxZ - minZ);
    }

    public static async Task<List<WorldInstance>?> LoadModelAsync(long id)
    {
        var bytes = await AssetAsync(Api, id).ConfigureAwait(false);
        return bytes is null ? null : Read(bytes);
    }

    static List<WorldInstance> Read(byte[] file)
    {
        if (file.AsSpan().StartsWith("<roblox!"u8))
        {
            var temp = Path.GetTempFileName();
            try { File.WriteAllBytes(temp, file); return BinaryPlaceReader.Load(temp).ToList(); }
            finally { File.Delete(temp); }
        }
        var root = XDocument.Parse(Encoding.UTF8.GetString(file).TrimStart('﻿')).Root!;
        return root.Elements("Item").Select(PlaceLoader.ParseItem).ToList();
    }

                                                                                              
    // Roblox's free emotes (their Roblox asset ids, which assetdelivery serves): the wheel of a player who equipped none.
    public static readonly (int Slot, long AssetId, string Name)[] FreeEmotes =
    [
        (1, 3576686446, "Hello"), (2, 3360686498, "Stadium"), (3, 3360692915, "Tilt"), (4, 3576968026, "Shrug"),
        (5, 3360689775, "Salute"), (6, 3576823880, "Point2"), (7, 5915779043, "Applaud"),
    ];

    // HumanoidDescription's emote strings, as Roblox saves them: every emote as "Name^assetId^\" and each wheel slot as
    // "slot^Name\". Names are the keys, so "^" and "\" are dropped from them and repeated names are numbered.
    public static (string Emotes, string Equipped) EmoteData(IEnumerable<(int Slot, long AssetId, string Name)> emotes)
    {
        static string Clean(string s) => s.Replace("^", "").Replace("\\", "").Trim();
        var names = new Dictionary<long, string>(); var used = new HashSet<string>(StringComparer.Ordinal);
        var all = new System.Text.StringBuilder(); var equipped = new System.Text.StringBuilder();
        foreach (var (slot, id, raw) in emotes.OrderBy(e => e.Slot))
        {
            if (!names.TryGetValue(id, out var name))
            {
                var stem = Clean(raw) is { Length: > 0 } c ? c : $"Emote {id}";
                name = stem;
                for (int k = 2; !used.Add(name); k++) name = $"{stem} ({k})";
                names[id] = name;
                all.Append(name).Append('^').Append(id).Append("^\\");
            }
            equipped.Append(slot).Append('^').Append(name).Append('\\');
        }
        return (all.ToString(), equipped.ToString());
    }

    public static string Normalise(string url)
    {
        var id = Regex.Match(url, @"(?:[?&]id=|rbxassetid://)(\d+)", RegexOptions.IgnoreCase);
        return id.Success ? "rbxassetid://" + id.Groups[1].Value : url;
    }

                                                                                                                      

                                                                                                                          
    public static readonly Dictionary<string, (string Part, float X, float Y, float Z)> Sockets = new(StringComparer.Ordinal)
    {
        ["HatAttachment"] = ("Head", 0, 0.6f, 0), ["HairAttachment"] = ("Head", 0, 0.6f, 0),
        ["FaceFrontAttachment"] = ("Head", 0, 0, -0.6f), ["FaceCenterAttachment"] = ("Head", 0, 0, 0),
        ["NeckAttachment"] = ("Torso", 0, 1, 0), ["BodyFrontAttachment"] = ("Torso", 0, 0, -0.5f),
        ["BodyBackAttachment"] = ("Torso", 0, 0, 0.5f), ["LeftCollarAttachment"] = ("Torso", -1, 1, 0),
        ["RightCollarAttachment"] = ("Torso", 1, 1, 0), ["WaistFrontAttachment"] = ("Torso", 0, -1, -0.5f),
        ["WaistBackAttachment"] = ("Torso", 0, -1, 0.5f), ["WaistCenterAttachment"] = ("Torso", 0, -1, 0),
        ["LeftShoulderAttachment"] = ("Left Arm", 0, 1, 0), ["RightShoulderAttachment"] = ("Right Arm", 0, 1, 0),
        ["LeftGripAttachment"] = ("Left Arm", 0, -1, 0), ["RightGripAttachment"] = ("Right Arm", 0, -1, 0),
        ["LeftFootAttachment"] = ("Left Leg", 0, -1, 0), ["RightFootAttachment"] = ("Right Leg", 0, -1, 0),
    };
}
