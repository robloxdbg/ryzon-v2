using System.Globalization;
using System.Numerics;
using System.Text;
using RyzonRCC.Protocol;

namespace RyzonRCC.World.ServerLuau;

public sealed partial class ScriptRuntime
{
    static readonly (string Name, int Id)[] NativeNames =
    [
        ("game", 1), ("cls", 2), ("name", 3), ("fullname", 4), ("parent", 5), ("setparent", 6), ("children", 7),
        ("find", 8), ("isa", 9), ("new", 10), ("clone", 11), ("destroy", 12), ("get", 13), ("set", 14),
        ("listen", 15), ("service", 16), ("call", 17), ("log", 18), ("loadscript", 19), ("fire", 20),
        ("invokereply", 21), ("bc", 22), ("epoch", 23), ("players", 24), ("dataread", 25), ("datawrite", 26),
        ("username", 27), ("userid", 28), ("badgeaward", 29), ("badgehas", 30), ("badgeinfo", 31), ("filtertext", 32),
        ("state", 33), ("invokeclient", 34), ("savedtagged", 35), ("loadasset", 36), ("assetready", 37),
        ("avatar", 38), ("humanoidmodel", 39), ("pathfind", 40), ("httpstart", 41), ("httppoll", 42), ("prompt", 43), ("animtrack", 44), ("animinfo", 45), ("terrain", 46), ("teleportevent", 47), ("meshsize", 48),
    ];

    static readonly Dictionary<string, string[]> ClassBases = new(StringComparer.Ordinal)
    {
        ["BasePart"] = ["Part", "WedgePart", "CornerWedgePart", "TrussPart", "Seat", "SpawnLocation", "MeshPart", "UnionOperation", "VehicleSeat", "Terrain"],
        ["PVInstance"] = ["Model", "Actor", "Part", "WedgePart", "CornerWedgePart", "TrussPart", "Seat", "SpawnLocation", "MeshPart", "UnionOperation", "VehicleSeat", "Workspace"],
        ["Model"] = ["Model", "Actor", "Workspace"],
        ["FormFactorPart"] = ["Part", "WedgePart", "CornerWedgePart", "SpawnLocation"],
        ["ValueBase"] = ["StringValue", "IntValue", "NumberValue", "BoolValue", "ObjectValue", "Color3Value", "Vector3Value", "CFrameValue", "BrickColorValue", "RayValue"],
        ["JointInstance"] = ["Weld", "Snap", "Motor6D", "Motor", "ManualWeld", "Glue", "Rotate"],
        ["LuaSourceContainer"] = ["Script", "LocalScript", "ModuleScript"],
        ["BaseScript"] = ["Script", "LocalScript"],
        ["Script"] = ["Script", "LocalScript"],
        ["BackpackItem"] = ["Tool", "HopperBin"],
        ["Light"] = ["PointLight", "SpotLight", "SurfaceLight"],
        ["GuiObject"] = ["Frame", "ScrollingFrame", "TextLabel", "TextButton", "TextBox", "ImageLabel", "ImageButton", "ViewportFrame"],
        ["LayerCollector"] = ["ScreenGui", "BillboardGui", "SurfaceGui"],
        ["BodyMover"] = ["BodyVelocity", "BodyPosition", "BodyGyro", "BodyForce", "BodyThrust", "BodyAngularVelocity", "RocketPropulsion"],
        ["DataModelMesh"] = ["SpecialMesh", "BlockMesh", "CylinderMesh"],
        ["FaceInstance"] = ["Decal", "Texture"],
        ["Clothing"] = ["Shirt", "Pants"],
        ["Constraint"] = ["RopeConstraint", "RodConstraint", "WeldConstraint"],
    };

                                                                                                                    

    // The script timeout is meant for Lua code that never yields. Engine calls (Clone, MakeJoints, ...) are native and fast
    // in Roblox but run in C# here, so the time they take is given back to the script instead of counting against it.
    static long _deadlineAt;

    static void SetDeadline(long ms)
    {
        _deadlineAt = ms > 0 ? Environment.TickCount64 + ms : 0;
        LuauNative.ryz_setdeadline(ms);
    }

    static int OnHostCall(IntPtr L, int fn)
    {
        var rt = _current;
        if (rt is null) return 0;
        long started = Environment.TickCount64;
        try
        {
            LuauNative.lua_checkstack(L, 40);
            return rt.HostCall(L, fn);
        }
        catch (Exception ex)
        {
            LuauNative.PushStr(L, ex is InvalidOperationException or ArgumentException ? ex.Message : $"{ex.GetType().Name}: {ex.Message}");
            return -1;
        }
        finally
        {
            long now = Environment.TickCount64, spent = now - started;
            if (spent > 500) Log.Warn($"ScriptRuntime: native {NativeNames.FirstOrDefault(n => n.Id == fn).Name ?? fn.ToString()} took {spent} ms");
            if (_deadlineAt > started && spent > 0) // not once it has already fired: the native side cleared it then
            {
                _deadlineAt += spent;
                LuauNative.ryz_setdeadline(Math.Max(1, _deadlineAt - now));
            }
        }
    }

    SInst? Arg(IntPtr L, int i)
    {
        if (LuauNative.lua_type(L, i) != LuauNative.TNUMBER) return null;
        var id = (uint)LuauNative.ToNum(L, i);
        return _insts.GetValueOrDefault(id) ?? _graveyard.GetValueOrDefault(id);
    }

    SInst ArgX(IntPtr L, int i) => Arg(L, i) ?? throw new InvalidOperationException("Instance is not available (destroyed)");

    string ArgS(IntPtr L, int i) => LuauNative.ToStr(L, i) ?? "";

    static void PushId(IntPtr L, SInst? x)
    {
        if (x is null || x.Destroyed) LuauNative.lua_pushnil(L);
        else LuauNative.lua_pushnumber(L, x.Id);
    }

    int HostCall(IntPtr L, int fn)
    {
        switch (fn)
        {
            case 1: LuauNative.lua_pushnumber(L, GameId); return 1;
            case 2: LuauNative.PushStr(L, ArgX(L, 1).ClassName); return 1;
            case 3: { var x = Arg(L, 1); LuauNative.PushStr(L, x?.Name ?? "<destroyed>"); return 1; }
            case 4: { var x = Arg(L, 1); LuauNative.PushStr(L, x is null ? "<destroyed>" : FullName(x)); return 1; }
            case 5: PushId(L, Arg(L, 1)?.Parent is { } par && par != _game ? par : (Arg(L, 1)?.Parent == _game ? _game : null)); return 1;
            case 6:
            {
                var x = ArgX(L, 1);
                var p = LuauNative.lua_type(L, 2) == LuauNative.TNIL ? null : ArgX(L, 2);
                if (p == _game && !x.IsService) throw new InvalidOperationException("Cannot parent to the DataModel");
                SetParent(x, p);
                return 0;
            }
            case 7:
            {
                var x = Arg(L, 1);
                var kids = x?.Children ?? new List<SInst>();
                LuauNative.lua_createtable(L, kids.Count, 0);
                int i = 1;
                foreach (var c in kids)
                {
                    if (c.Destroyed) continue;
                    LuauNative.lua_pushnumber(L, c.Id);
                    LuauNative.lua_rawseti(L, -2, i++);
                }
                return 1;
            }
            case 8:
            {
                var x = Arg(L, 1);
                string name = ArgS(L, 2);
                bool rec = LuauNative.ToBool(L, 3);
                PushId(L, x is null ? null : FindChild(x, name, rec));
                return 1;
            }
            case 9: { var x = Arg(L, 1); LuauNative.lua_pushboolean(L, x is not null && IsA(x, ArgS(L, 2)) ? 1 : 0); return 1; }
            case 10:
            {
                string cls = ArgS(L, 1);
                if (cls is "DataModel" or "Workspace" or "Players" || string.IsNullOrWhiteSpace(cls))
                    throw new InvalidOperationException($"Unable to create an Instance of type \"{cls}\"");
                LuauNative.lua_pushnumber(L, NewInstance(cls).Id);
                return 1;
            }
            case 11:
            {
                var x = ArgX(L, 1);
                if (x.IsService || (x.Data.Props.TryGetValue("Archivable", out var a) && a is false)) { LuauNative.lua_pushnil(L); return 1; }
                LuauNative.lua_pushnumber(L, CloneTree(x).Id);
                return 1;
            }
            case 12: { var x = Arg(L, 1); if (x is not null) Destroy(x); return 0; }
            case 13:
            {
                var x = Arg(L, 1);
                if (x is null) { LuauNative.lua_pushboolean(L, 0); return 1; }
                string prop = ArgS(L, 2);
                if (prop == "ServerAttributes") { LuauNative.lua_pushboolean(L, 1); return 1 + PushVal(L, SavedAttributes(x)); }
                if (prop == "ServerTags") { LuauNative.lua_pushboolean(L, 1); return 1 + PushVal(L, x.Data.Props.GetValueOrDefault("SavedTags") as string ?? ""); }
                if (!GetProp(x, prop, out var v)) { LuauNative.lua_pushboolean(L, 0); return 1; }
                // An enum property reads as its Enum item (part.Material == Enum.Material.Neon), never a bare number.
                if (v is double or EnumVal { Enum: null } && EnumNameOf(x, prop) is { } enumName) v = new EnumVal((int)Num(v), enumName);
                LuauNative.lua_pushboolean(L, 1);
                return 1 + PushVal(L, v);
            }
            case 14:
            {
                var x = ArgX(L, 1);
                string key = ArgS(L, 2);
                int i = 3;
                var v = ReadVal(L, ref i);
                if (x.ClassName == "Lighting" && key is "ClockTime" or "TimeOfDay") { SetClock(x, key, v); return 0; }
                long setAt = Environment.TickCount64;
                SetProp(x, key, v);
                if (Environment.TickCount64 - setAt > 300) Log.Warn($"ScriptRuntime: setting {x.ClassName}.{key} on '{x.Name}' ({Descendants(x).Count()} descendants) took {Environment.TickCount64 - setAt} ms");
                if (CarriedByBridge(x, key)) SetState(x, "p", key, v);
                return 0;
            }
            case 15:
            {
                var x = Arg(L, 1);
                if (x is null) return 0;
                string ev = ArgS(L, 2);
                _listen.Add((x.Id, ev));
                if (ev is "Touched" or "TouchEnded" && IsBasePart(x)) _touchWatch.Add(x.Id);
                return 0;
            }
            case 16: PushId(L, Service(ArgS(L, 1))); return 1;
            case 17:
            {
                var x = ArgX(L, 1);
                string method = ArgS(L, 2);
                var args = new List<object?>();
                int i = 3, top = LuauNative.lua_gettop(L);
                while (i <= top) args.Add(ReadVal(L, ref i));
                long callAt = Environment.TickCount64;
                bool found = CallMethod(x, method, args, out var results);
                if (Environment.TickCount64 - callAt > 300) Log.Warn($"ScriptRuntime: {x.ClassName}:{method} on '{x.Name}' took {Environment.TickCount64 - callAt} ms");
                if (!found)
                {
                    LuauNative.PushStr(L, "nomethod");
                    return 1;
                }
                LuauNative.PushStr(L, "ok");
                int n = 1;
                foreach (var r in results) n += PushVal(L, r);
                return n;
            }
            case 18:
            {
                int level = (int)LuauNative.ToNum(L, 1);
                string msg = ArgS(L, 2);
                if (level >= 2) Log.Warn("[Script] " + msg);
                else if (level == 1) Log.Warn("[Script] " + msg);
                else Log.Info("[Script] " + msg);
                return 0;
            }
            case 19:
            {
                var x = ArgX(L, 1);
                string src = x.Data.Props.GetValueOrDefault("Source") as string ?? x.Data.Props.GetValueOrDefault("ServerSource") as string ?? "";
                if (LuauNative.LoadChunk(L, "=" + FullName(x), src, 2)) return 1;
                string err = LuauNative.ToStr(L, -1) ?? "compile error";
                LuauNative.lua_settop(L, -2);
                LuauNative.lua_pushnil(L);
                LuauNative.PushStr(L, err);
                return 2;
            }
            case 20:
            {
                var remote = ArgX(L, 1);
                uint playerId = (uint)LuauNative.ToNum(L, 2);
                var vals = new List<object?>();
                int i = 3, top = LuauNative.lua_gettop(L);
                while (i <= top) vals.Add(ReadVal(L, ref i));
                foreach (var (peer, pj) in _peers)
                {
                    if (playerId != 0 && pj.PlayerId != playerId) continue;
                    WriteRemoteEvent(remote, peer, "OnClientEvent", w => WriteTuple(w, peer, vals));
                }
                return 0;
            }
            case 21:
            {
                var remote = ArgX(L, 1);
                byte peer = (byte)LuauNative.ToNum(L, 2);
                int inv = (int)LuauNative.ToNum(L, 3);
                bool ok = LuauNative.ToBool(L, 4);
                if (ok)
                {
                    var vals = new List<object?>();
                    int i = 5, top = LuauNative.lua_gettop(L);
                    while (i <= top) vals.Add(ReadVal(L, ref i));
                    WriteRemoteEvent(remote, peer, "RemoteOnInvokeSuccess", w =>
                    {
                        Replicator.WriteTypedValue(w, PropType.Int, inv);
                        WriteTuple(w, peer, vals);
                    });
                }
                else
                {
                    string msg = ArgS(L, 5);
                    WriteRemoteEvent(remote, peer, "RemoteOnInvokeError", w =>
                    {
                        Replicator.WriteTypedValue(w, PropType.Int, inv);
                        Replicator.WriteTypedValue(w, PropType.String, msg);
                    });
                }
                return 0;
            }
            case 22:
            {
                string mode = ArgS(L, 1);
                int n = mode switch
                {
                    "n" => BrickColors.IsKnown((int)LuauNative.ToNum(L, 2)) ? (int)LuauNative.ToNum(L, 2) : 194,
                    "s" => BrickColors.FromName(ArgS(L, 2)),
                    "c" => NearestFromFloats(LuauNative.ToNum(L, 2), LuauNative.ToNum(L, 3), LuauNative.ToNum(L, 4)),
                    "p" => BrickColors.PaletteAt((int)LuauNative.ToNum(L, 2)),
                    _ => BrickColors.Random(),
                };
                var (r, g, b) = BrickColors.ToRgb(n);
                LuauNative.lua_pushnumber(L, n);
                LuauNative.PushStr(L, BrickColors.NameOf(n));
                LuauNative.lua_pushnumber(L, r / 255.0);
                LuauNative.lua_pushnumber(L, g / 255.0);
                LuauNative.lua_pushnumber(L, b / 255.0);
                return 5;
            }
            case 23: LuauNative.lua_pushnumber(L, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0); return 1;
            case 24:
            {
                var players = _peers.Values.Select(p => _insts.GetValueOrDefault(p.PlayerId)).Where(p => p is not null).ToList();
                LuauNative.lua_createtable(L, players.Count, 0);
                int i = 1;
                foreach (var pl in players)
                {
                    LuauNative.lua_pushnumber(L, pl!.Id);
                    LuauNative.lua_rawseti(L, -2, i++);
                }
                return 1;
            }
            case 25:
            {
                var file = DataFile(ArgS(L, 1));
                if (file is null || !File.Exists(file)) { LuauNative.lua_pushnil(L); return 1; }
                LuauNative.PushStr(L, File.ReadAllText(file));
                return 1;
            }
            case 26:
            {
                var file = DataFile(ArgS(L, 1));
                if (file is not null)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                    File.WriteAllText(file + ".tmp", ArgS(L, 2), new UTF8Encoding(false));
                    File.Move(file + ".tmp", file, true);                                       
                    // The file name is a hash of the store's id; the id goes beside it so the Creator Dashboard can list stores.
                    var label = Path.ChangeExtension(file, ".name");
                    if (!File.Exists(label)) File.WriteAllText(label, ArgS(L, 1), new UTF8Encoding(false));
                }
                LuauNative.lua_pushboolean(L, file is null ? 0 : 1);
                return 1;
            }
            case 27:
            {
                var name = UserLookup.NameOf((long)LuauNative.ToNum(L, 1));
                if (name is null) LuauNative.lua_pushnil(L); else LuauNative.PushStr(L, name);
                return 1;
            }
            case 29:
            {
                long uid = (long)LuauNative.ToNum(L, 1), bid = (long)LuauNative.ToNum(L, 2);
                var (awarded, message, error) = Badges.Award(uid, bid);
                if (awarded)
                    foreach (var pj in _peers.Values) pj.Rep.SendBadgeAwarded(message ?? "", uid, bid);
                LuauNative.lua_pushboolean(L, awarded ? 1 : 0);
                if (error is null) LuauNative.lua_pushnil(L); else LuauNative.PushStr(L, error);
                return 2;
            }
            case 30:
            {
                var has = Badges.Has((long)LuauNative.ToNum(L, 1), (long)LuauNative.ToNum(L, 2));
                if (has is null) LuauNative.lua_pushnil(L); else LuauNative.lua_pushboolean(L, has.Value ? 1 : 0);
                return 1;
            }
            case 31:
            {
                var json = Badges.Info((long)LuauNative.ToNum(L, 1));
                if (json is null) LuauNative.lua_pushnil(L); else LuauNative.PushStr(L, json);
                return 1;
            }
            case 32:
                LuauNative.PushStr(L, ChatFilter.Apply(ArgS(L, 1)));
                return 1;
            case 33:
            {
                var x = Arg(L, 1);
                if (x is null) return 0;
                string kind = ArgS(L, 2), name = ArgS(L, 3);
                int i = 4;
                SetState(x, kind, name, ReadVal(L, ref i));
                return 0;
            }
            case 34:
            {
                                                                      
                var remote = ArgX(L, 1);
                uint playerId = (uint)LuauNative.ToNum(L, 2);
                int inv = (int)LuauNative.ToNum(L, 3);
                var vals = new List<object?>();
                int i = 4, top = LuauNative.lua_gettop(L);
                while (i <= top) vals.Add(ReadVal(L, ref i));
                bool sent = false;
                foreach (var (peer, pj) in _peers)
                {
                    if (pj.PlayerId != playerId || Wire(remote, peer) == 0) continue;
                    WriteRemoteEvent(remote, peer, "RemoteOnInvokeClient", w =>
                    {
                        Replicator.WriteTypedValue(w, PropType.Int, inv);
                        WriteTuple(w, peer, vals);
                    });
                    sent = true;
                }
                LuauNative.lua_pushboolean(L, sent ? 1 : 0);
                return 1;
            }
            case 36:
            {
                // loadasset(id): the model asset's top-level instances as fresh, unparented copies; or nil and why not.
                var roots = LoadAssetCopies((long)LuauNative.ToNum(L, 1), out var why);
                if (roots is null) { LuauNative.lua_pushnil(L); LuauNative.PushStr(L, why); return 2; }
                LuauNative.lua_createtable(L, roots.Count, 0);
                int n = 1;
                foreach (var r in roots) { LuauNative.lua_pushnumber(L, r.Id); LuauNative.lua_rawseti(L, -2, n++); }
                return 1;
            }
            case 37:
            {
                // assetready(id): starts the model download off the script thread; true once loadasset(id) will not wait on it.
                LuauNative.lua_pushboolean(L, AssetReady((long)LuauNative.ToNum(L, 1)) ? 1 : 0);
                return 1;
            }
            case 38:
            {
                // avatar(userId): the user's avatar JSON (avatar/v1/users/{id}/avatar), fetched off the script thread.
                // Returns false while it downloads (the caller sleeps and asks again), then the JSON, or nil and why.
                var (state, json) = AvatarJson((long)LuauNative.ToNum(L, 1));
                if (state == 0) { LuauNative.lua_pushboolean(L, 0); return 1; }
                if (state < 0) { LuauNative.lua_pushnil(L); LuauNative.PushStr(L, json ?? "HTTP 404 (Not Found)"); return 2; }
                LuauNative.PushStr(L, json!);
                return 1;
            }
            case 39:
            {
                // humanoidmodel(spec JSON): false while its assets download, then the new character Model's id, or nil and why.
                var (state, model, why) = HumanoidModelFor(LuauNative.ToStr(L, 1) ?? "{}");
                if (state == 0) { LuauNative.lua_pushboolean(L, 0); return 1; }
                if (state < 0 || model is null) { LuauNative.lua_pushnil(L); LuauNative.PushStr(L, why ?? "failed"); return 2; }
                LuauNative.lua_pushnumber(L, model.Id);
                return 1;
            }
            case 41:
            {
                // httpstart(api, method, url, headersJson, body): a request id (see ScriptRuntime.Http.cs).
                bool api = LuauNative.ToBool(L, 1);
                string? body = LuauNative.lua_type(L, 5) == LuauNative.TNIL ? null : LuauNative.ToStr(L, 5);
                LuauNative.lua_pushnumber(L, StartHttp(api, ArgS(L, 2), ArgS(L, 3), LuauNative.ToStr(L, 4), body));
                return 1;
            }
            case 42:
            {
                // httppoll(id): false while pending, else ok, status, statusMessage, body, headersJson, error.
                var a = PollHttp((long)LuauNative.ToNum(L, 1), out var pending);
                if (pending || a is null) { LuauNative.lua_pushboolean(L, 0); return 1; }
                LuauNative.lua_pushboolean(L, a.Ok ? 1 : 0);
                LuauNative.lua_pushnumber(L, a.Status);
                LuauNative.PushStr(L, a.StatusMessage);
                LuauNative.PushStr(L, a.Body);
                LuauNative.PushStr(L, System.Text.Json.JsonSerializer.Serialize(a.Headers));
                if (a.Error is null) LuauNative.lua_pushnil(L); else LuauNative.PushStr(L, a.Error);
                return 6;
            }
            case 46:
                return TerrainOp(L);
            case 48:
            {
                // meshsize(assetId): false while downloading, then x, y, z (the mesh's size), or nil if it isn't a mesh.
                long id = (long)LuauNative.ToNum(L, 1);
                var task = MeshSizes.GetOrAdd(id, i => Protocol.Appearance.MeshSizeAsync(i));
                if (!task.IsCompleted) { LuauNative.lua_pushboolean(L, 0); return 1; }
                var size = task.IsCompletedSuccessfully ? task.Result : null;
                if (size is null) { LuauNative.lua_pushnil(L); return 1; }
                LuauNative.lua_pushnumber(L, size.X); LuauNative.lua_pushnumber(L, size.Y); LuauNative.lua_pushnumber(L, size.Z);
                return 3;
            }
            case 47:
            {
                // teleportevent(kind, player, info[, state]): TeleportService.TeleportInProgress(player, info) or
                // Player.OnTeleportInternal(state, info, nil) to that player's client.
                string kind = ArgS(L, 1);
                var player = ArgX(L, 2);
                int i = 3;
                var info = ReadVal(L, ref i) as Dictionary<object, object?> ?? new();
                int state = LuauNative.lua_type(L, 4) == LuauNative.TNUMBER ? (int)LuauNative.ToNum(L, 4) : 0;
                void Table(NetWriter w, byte peer)
                {
                    var entries = info.Where(kv => kv.Key is string).ToList();
                    w.WriteVarInt((ulong)entries.Count);
                    foreach (var (key, val) in entries) { w.WriteString((string)key); WriteVariant(w, peer, val, 1); }
                }
                foreach (var (peer, pj) in _peers)
                {
                    if (pj.PlayerId != player.Id) continue;
                    if (kind == "progress" && Service("TeleportService") is { } ts)
                        WriteRemoteEvent(ts, peer, "TeleportInProgress", w => { w.WriteRef(Wire(player, peer)); Table(w, peer); });
                    else if (kind == "internal")
                        WriteRemoteEvent(player, peer, "OnTeleportInternal", w =>
                        {
                            w.WriteVarInt((ulong)state);
                            Table(w, peer);
                            w.WriteRef(0);
                        });
                }
                return 0;
            }
            case 45:
            {
                // animinfo(assetId): false while downloading, then the animation's timing JSON, or nil and why.
                var (state, json) = AnimationInfo((long)LuauNative.ToNum(L, 1));
                if (state == 0) { LuauNative.lua_pushboolean(L, 0); return 1; }
                if (state < 0) { LuauNative.lua_pushnil(L); LuauNative.PushStr(L, json ?? "failed"); return 2; }
                LuauNative.PushStr(L, json!);
                return 1;
            }
            case 44:
            {
                // animtrack(animator, animationId, playing, fade, weight, speed, timePosition, priority, looped, mask[, player]):
                // a server-played track update to every player (Replicator.SendAnimatorTrack).
                var animator = ArgX(L, 1);
                var anim = ArgS(L, 2);
                bool playing = LuauNative.ToBool(L, 3);
                float F(int i) => (float)LuauNative.ToNum(L, i);
                int priority = (int)LuauNative.ToNum(L, 8);
                bool looped = LuauNative.ToBool(L, 9);
                uint mask = (uint)LuauNative.ToNum(L, 10);
                if (!InWorkspace(animator)) return 0;
                uint only = LuauNative.lua_type(L, 11) == LuauNative.TNUMBER ? (uint)LuauNative.ToNum(L, 11) : 0;
                foreach (var pj in _peers.Values)
                {
                    if (only != 0 && pj.PlayerId != only) continue;
                    var r = pj.Rep.MapCanonicalToPeerId(animator.Id);
                    pj.Rep.SendAnimatorTrack(r != 0 ? r : animator.Id, anim, playing, F(4), F(5), F(6), F(7), priority, looped, mask);
                }
                return 0;
            }
            case 43:
            {
                // prompt(eventName, player, id, equip): opens that player's purchase prompt (MarketplaceService ...Requested).
                var ev = ArgS(L, 1);
                if (ev is not ("PromptGamePassPurchaseRequested" or "PromptProductPurchaseRequested" or "PromptPurchaseRequested"
                    or "PromptBundlePurchaseRequested" or "PromptPremiumPurchaseRequested")) return 0;
                var player = ArgX(L, 2);
                var pj = _peers.Values.FirstOrDefault(p => p.PlayerId == player.Id);
                pj?.Rep.SendPurchasePrompt(ev, pj.Rep.MapCanonicalToPeerId(player.Id) is var mapped and not 0 ? mapped : player.Id, (long)LuauNative.ToNum(L, 3), LuauNative.ToBool(L, 4));
                LuauNative.lua_pushboolean(L, pj is null ? 0 : 1);
                return 1;
            }
            case 40:
            {
                // pathfind(fx, fy, fz, tx, ty, tz, radius, height, canJump, spacing): { x, y, z, jump, ... } or nil.
                double N(int i) => LuauNative.ToNum(L, i);
                var path = FindPath(new((float)N(1), (float)N(2), (float)N(3)), new((float)N(4), (float)N(5), (float)N(6)),
                    (float)N(7), (float)N(8), LuauNative.ToBool(L, 9), (float)N(10));
                if (path is null) { LuauNative.lua_pushnil(L); return 1; }
                LuauNative.lua_createtable(L, path.Count * 4, 0);
                int n = 1;
                foreach (var (p, jump) in path)
                {
                    LuauNative.lua_pushnumber(L, p.X); LuauNative.lua_rawseti(L, -2, n++);
                    LuauNative.lua_pushnumber(L, p.Y); LuauNative.lua_rawseti(L, -2, n++);
                    LuauNative.lua_pushnumber(L, p.Z); LuauNative.lua_rawseti(L, -2, n++);
                    LuauNative.lua_pushnumber(L, jump ? 1 : 0); LuauNative.lua_rawseti(L, -2, n++);
                }
                return 1;
            }
            case 35:
            {
                var tagged = _insts.Values.Where(i => !i.Destroyed && i.Data.Props.ContainsKey("SavedTags")).ToList();
                LuauNative.lua_createtable(L, tagged.Count, 0);
                int n = 1;
                foreach (var t in tagged) { LuauNative.lua_pushnumber(L, t.Id); LuauNative.lua_rawseti(L, -2, n++); }
                return 1;
            }
            case 28:
            {
                var id = UserLookup.IdOf(ArgS(L, 1));
                if (id is null) LuauNative.lua_pushnil(L); else LuauNative.lua_pushnumber(L, id.Value);
                return 1;
            }
        }
        return 0;
    }

                                                                                                                                   
                                                                                                                            
    static string? DataFile(string store)
    {
        var dir = Environment.GetEnvironmentVariable("RYZON_DATASTORE_DIR");
        if (string.IsNullOrEmpty(dir)) return null;
        ulong a = 14695981039346656037UL, b = 1099511628211UL;
        foreach (var c in Encoding.UTF8.GetBytes(store))
        {
            a = unchecked((a ^ c) * 1099511628211UL);
            b = unchecked((b + c) * 14029467366897019727UL);
        }
        return Path.Combine(dir, $"{a:x16}{b:x16}.json");
    }

                                                                                                                          
                                                                                                 
    static Dictionary<object, object?> SavedAttributes(SInst x)
    {
        var result = new Dictionary<object, object?>();
        if (x.Data.Props.GetValueOrDefault("AttributesSerialize") is not string packed) return result;
        try
        {
            using var r = new BinaryReader(new MemoryStream(Convert.FromBase64String(packed)));
            string Str() => Encoding.UTF8.GetString(r.ReadBytes(r.ReadInt32()));
            for (uint n = r.ReadUInt32(); n > 0; n--)
            {
                string name = Str();
                object? v = r.ReadByte() switch
                {
                    0x02 => Str(),
                    0x03 => r.ReadByte() != 0,
                    0x05 => (double)r.ReadSingle(),
                    0x06 => r.ReadDouble(),
                    0x09 => new UDimVal(r.ReadSingle(), r.ReadInt32()),
                    0x0A => new UDim2Val(r.ReadSingle(), r.ReadInt32(), r.ReadSingle(), r.ReadInt32()),
                    0x0E => new BrickColorVal((int)r.ReadUInt32()),
                    0x0F => new Color3Val(r.ReadSingle(), r.ReadSingle(), r.ReadSingle()),
                    0x10 => new Vec2Val(r.ReadSingle(), r.ReadSingle()),
                    0x11 => new Vec3Val(r.ReadSingle(), r.ReadSingle(), r.ReadSingle()),
                    0x14 => SavedCFrame(r),
                    // Types the runtime has no value for yet are still read past, so the attributes after them survive.
                    0x15 => Skip(() => { r.ReadBytes(r.ReadInt32()); r.ReadUInt32(); }),            // EnumItem: enum name, value
                    0x17 => Skip(() => r.ReadBytes(r.ReadInt32() * 12)),                         // NumberSequence: time, value, envelope
                    0x19 => Skip(() => r.ReadBytes(r.ReadInt32() * 20)),                         // ColorSequence: time, r, g, b, envelope
                    0x1B => new NumberRangeVal(r.ReadSingle(), r.ReadSingle()),
                    0x1C => Skip(() => r.ReadBytes(16)),                                         // Rect: min, max
                    0x21 => SavedFontValue(r),
                    _ => null,
                };
                if (v is null) break;
                if (v != Skipped) result[name] = v;
            }
        }
        catch (Exception e) when (e is FormatException or IOException or ArgumentException) { Log.Warn($"attributes of {x.Name}: {e.Message}"); }
        return result;
    }

                                                                                                                 
    static readonly object Skipped = new();
    static object Skip(Action read) { read(); return Skipped; }

    static object? SavedCFrame(BinaryReader r)
    {
        float x = r.ReadSingle(), y = r.ReadSingle(), z = r.ReadSingle();
        byte id = r.ReadByte();
        if (id != 0)
            return BinaryPlaceReader.AxisRotation(id) is { } rot ? rot with { X = x, Y = y, Z = z } : null;                                             
        var m = new float[9];
        for (int i = 0; i < 9; i++) m[i] = r.ReadSingle();
        return new CFrameVal(x, y, z, m[0], m[1], m[2], m[3], m[4], m[5], m[6], m[7], m[8]);
    }

                                                                                                                              
    static bool IsTextClass(SInst x) => x.ClassName is "TextLabel" or "TextButton" or "TextBox";

    // A Font as the prelude sends it: { __font = { family, weight, style } } (the inner table arrives keyed 1, 2, 3).
    static bool TryFont(object? v, out string family, out int weight, out int style)
    {
        family = ""; weight = 400; style = 0;
        if (v is not Dictionary<object, object?> d || d.GetValueOrDefault("__font") is not { } inner) return false;
        object? At(int n) => inner switch
        {
            Dictionary<object, object?> t => t.GetValueOrDefault((double)n),
            object?[] arr => n <= arr.Length ? arr[n - 1] : null,
            _ => null,
        };
        if (At(1) is not string f) return false;
        family = f;
        if (At(2) is double w) weight = (int)w;
        if (At(3) is double st) style = (int)st;
        return true;
    }

    // TextLabel.FontFace: the place's saved FontFace ("family|weight|style"), else SourceSansPro Regular (the 0.742 default).
    static object FontOf(SInst x)
    {
        string family = "rbxasset://fonts/families/SourceSansPro.json";
        double weight = 400, style = 0;
        if (x.Data.Props.GetValueOrDefault("SavedFont") is string saved && saved.Split('|') is [var f, var w, var st])
        {
            family = f;
            if (double.TryParse(w, NumberStyles.Float, CultureInfo.InvariantCulture, out var wv)) weight = wv;
            style = st == "Italic" ? 1 : 0;
        }
        return new Dictionary<object, object?> { ["__font"] = new object?[] { family, weight, style } };
    }

    static object SavedFontValue(BinaryReader r)
    {
        double weight = r.ReadUInt16(), style = r.ReadByte();
        string family = Encoding.UTF8.GetString(r.ReadBytes(r.ReadInt32()));
        r.ReadBytes(r.ReadInt32());
        return new Dictionary<object, object?> { ["__font"] = new object?[] { family, weight, style } };
    }

    static int NearestFromFloats(double r, double g, double b)
    {
                                                     
        double s = r > 1 || g > 1 || b > 1 ? 1 : 255;
        return BrickColors.Nearest((byte)Math.Clamp(r * s, 0, 255), (byte)Math.Clamp(g * s, 0, 255), (byte)Math.Clamp(b * s, 0, 255));
    }

    string FullName(SInst x)
    {
        var parts = new List<string>();
        for (var p = x; p is not null && p != _game; p = p.Parent) parts.Add(p.Name);
        parts.Reverse();
        return string.Join(".", parts);
    }

    SInst? FindChild(SInst x, string name, bool recursive)
    {
        foreach (var c in x.Children)
            if (!c.Destroyed && c.Name == name) return c;
        if (recursive)
            foreach (var c in x.Children)
                if (FindChild(c, name, true) is { } d) return d;
        return null;
    }

    bool IsA(SInst x, string cls)
    {
        if (x.ClassName == cls || cls == "Instance") return true;
        if (ApiClasses.Known(x.ClassName)) return ApiClasses.IsA(x.ClassName, cls);
        if (ClassBases.TryGetValue(cls, out var subs) && subs.Contains(x.ClassName)) return true;
        if (cls == "ServiceProvider" || cls == "DataModel") return x == _game;
        return false;
    }

                                                                                                                    

    int PushVal(IntPtr L, object? v)
    {
        LuauNative.lua_checkstack(L, 20);
        void S(string s) => LuauNative.PushStr(L, s);
        void N(double d) => LuauNative.lua_pushnumber(L, d);
        switch (v)
        {
            case null: S("z"); return 1;
            case bool b: S("b"); LuauNative.lua_pushboolean(L, b ? 1 : 0); return 2;
            case double d: S("n"); N(d); return 2;
            case float f: S("n"); N(f); return 2;
            case int i: S("n"); N(i); return 2;
            case long l: S("n"); N(l); return 2;
            case byte by: S("n"); N(by); return 2;
            case string s: S("s"); S(s); return 2;
            case SInst x:
                if (x.Destroyed && !_insts.ContainsKey(x.Id) && !_graveyard.ContainsKey(x.Id)) { S("z"); return 1; }
                S("i"); N(x.Id); return 2;
            case Vec3Val v3: S("v3"); N(v3.X); N(v3.Y); N(v3.Z); return 4;
            case CFrameVal c:
                S("cf"); N(c.X); N(c.Y); N(c.Z); N(c.R00); N(c.R01); N(c.R02); N(c.R10); N(c.R11); N(c.R12); N(c.R20); N(c.R21); N(c.R22);
                return 13;
            case Color3Val c3: S("c3"); N(c3.R); N(c3.G); N(c3.B); return 4;
            case Color3u8Val c8: S("c3"); N(c8.R / 255.0); N(c8.G / 255.0); N(c8.B / 255.0); return 4;
            case BrickColorVal bc: S("bc"); N(bc.Number); return 2;
            case Vec2Val v2: S("v2"); N(v2.X); N(v2.Y); return 3;
            case NumberRangeVal range: S("nr"); N(range.Min); N(range.Max); return 3;
            case BufferVal buffer: S("bf"); S(Convert.ToHexString(buffer.Bytes)); return 2;
            case UDim2Val u2: S("u2"); N(u2.XS); N(u2.XO); N(u2.YS); N(u2.YO); return 5;
            case UDimVal u1: S("u1"); N(u1.Scale); N(u1.Offset); return 3;
            case EnumVal e: S("e"); N(e.Value); S(e.Enum ?? ""); return 3;
            case Dictionary<object, object?> t:
            {
                S("t"); N(t.Count);
                int n = 2;
                foreach (var (k, val) in t) { n += PushVal(L, k); n += PushVal(L, val); }
                return n;
            }
            case object?[] arr:
            {
                S("t"); N(arr.Length);
                int n = 2;
                for (int i = 0; i < arr.Length; i++) { n += PushVal(L, (double)(i + 1)); n += PushVal(L, arr[i]); }
                return n;
            }
            default: S("z"); return 1;
        }
    }

    object? ReadVal(IntPtr L, ref int i)
    {
        string tag = LuauNative.ToStr(L, i) ?? "z";
        int i0 = i;
        float F(int k) => (float)LuauNative.ToNum(L, i0 + k);
        object? v;
        switch (tag)
        {
            case "b": v = LuauNative.ToBool(L, i + 1); i += 2; return v;
            case "n": v = LuauNative.ToNum(L, i + 1); i += 2; return v;
            case "s": v = LuauNative.ToStr(L, i + 1) ?? ""; i += 2; return v;
            case "i": v = _insts.GetValueOrDefault((uint)LuauNative.ToNum(L, i + 1)); i += 2; return v;
            case "v3": v = new Vec3Val(F(1), F(2), F(3)); i += 4; return v;
            case "v2": v = new Vec2Val(F(1), F(2)); i += 3; return v;
            case "nr": v = new NumberRangeVal(F(1), F(2)); i += 3; return v;
            case "bf": v = new BufferVal(Convert.FromHexString(LuauNative.ToStr(L, i + 1) ?? "")); i += 2; return v;
            case "cf": v = new CFrameVal(F(1), F(2), F(3), F(4), F(5), F(6), F(7), F(8), F(9), F(10), F(11), F(12)); i += 13; return v;
            case "c3": v = new Color3Val(F(1), F(2), F(3)); i += 4; return v;
            case "bc": v = new BrickColorVal((int)LuauNative.ToNum(L, i + 1)); i += 2; return v;
            case "u2": v = new UDim2Val(F(1), (int)F(2), F(3), (int)F(4)); i += 5; return v;
            case "u1": v = new UDimVal(F(1), (int)F(2)); i += 3; return v;
            case "e":
            {
                string? name = LuauNative.ToStr(L, i + 2);
                v = new EnumVal((int)LuauNative.ToNum(L, i + 1), string.IsNullOrEmpty(name) ? null : name); i += 3; return v;
            }
            case "t":
            {
                int count = (int)LuauNative.ToNum(L, i + 1);
                i += 2;
                var t = new Dictionary<object, object?>();
                for (int k = 0; k < count; k++)
                {
                    var key = ReadVal(L, ref i);
                    var val = ReadVal(L, ref i);
                    if (key is not null) t[key] = val;
                }
                return t;
            }
            default: i += 1; return null;
        }
    }

                                                                                                                    

    static string Cap(string k) => k.Length == 0 ? k : char.ToUpperInvariant(k[0]) + k[1..];

    static double Num(object? v) => v switch
    {
        double d => d, float f => f, int i => i, long l => l, byte b => b, uint u => u, short s => s, bool bo => bo ? 1 : 0,
        string s => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var r) ? r : 0,
        EnumVal e => e.Value, BrickColorVal bc => bc.Number,
        _ => 0,
    };

    bool GetBool(SInst x, string key, bool fallback) =>
        x.Data.Props.TryGetValue(key, out var v) ? v switch { bool b => b, _ => Num(v) != 0 } : fallback;

    int GetInt(SInst x, string key, int fallback) =>
        x.Data.Props.TryGetValue(key, out var v) && v is not null ? (int)Num(v) : fallback;

    float GetFloat(SInst x, string key, float fallback) =>
        x.Data.Props.TryGetValue(key, out var v) && v is not null ? (float)Num(v) : fallback;

    int GetBrickColor(SInst x)
    {
        var P = x.Data.Props;
        if (P.TryGetValue("BrickColor", out var b) && b is not null) return (int)Num(b);
        if (P.TryGetValue("Color3uint8", out var c) && c is Color3u8Val c8) return BrickColors.Nearest(c8.R, c8.G, c8.B);
        return 194;
    }

    object? ToScript(object? v)
    {
        switch (v)
        {
            case null: return null;
            case uint u: return _insts.TryGetValue(u, out var x) ? x : null;
            case int or long or float or double or byte or short: return Num(v);
            case Color3u8Val c8: return new Color3Val(c8.R / 255f, c8.G / 255f, c8.B / 255f);
            case byte[]: return null;
            default: return v;
        }
    }

    static readonly System.Collections.Concurrent.ConcurrentDictionary<long, Task<Vec3Val?>> MeshSizes = new();

    // An attachment's (or bone's) frame in the world: its part's CFrame times its own.
    CFrameVal AttachmentWorld(SInst a)
    {
        var local = a.Data.Props.GetValueOrDefault("CFrame") as CFrameVal ?? new CFrameVal(0, 0, 0);
        for (var p = a.Parent; p is not null; p = p.Parent)
        {
            if (IsBasePart(p)) return Cf.Mul(GetCFrame(p), local);
            if (p.ClassName is not ("Bone" or "Attachment")) break;
            local = Cf.Mul(p.Data.Props.GetValueOrDefault("CFrame") as CFrameVal ?? new CFrameVal(0, 0, 0), local);
        }
        return local;
    }

    string? EnumNameOf(SInst x, string key)
    {
        if (!_schema.TryGet(x.ClassName, out var cls)) return null;
        if (!cls.PropByName.TryGetValue(key, out var p) && !cls.PropByName.TryGetValue(Cap(key), out p)
            && !(key.Length > 0 && cls.PropByName.TryGetValue(char.ToLowerInvariant(key[0]) + key[1..], out p)))
            return key switch { "Shape" when IsBasePart(x) => "PartType", "FloorMaterial" => "Material", "MembershipType" => "MembershipType", _ => null };
        return p.Type == PropType.Enum && p.EnumId is ushort id ? _schema.EnumName(id) : null;
    }

    bool GetProp(SInst x, string key, out object? v)
    {
        v = null;
        var P = x.Data.Props;
        switch (key)
        {
            case "Name": case "name": v = x.Name; return true;
            case "ClassName": case "className": v = x.ClassName; return true;
            case "Archivable": case "archivable": v = !(P.TryGetValue("Archivable", out var a) && a is false); return true;
        }
        if (key == "FontFace" && IsTextClass(x)) { v = FontOf(x); return true; }
        if (x == _game)
        {
            switch (key)
            {
                case "PlaceId": v = (double)_placeId; return true;
                case "GameId": case "CreatorId": case "PlaceVersion": case "CreatorType": v = 0.0; return true;
                case "JobId": v = "ryzon-" + _placeId; return true;
                case "PrivateServerId": v = ""; return true;
                case "PrivateServerOwnerId": v = 0.0; return true;
            }
        }
        if (IsBasePart(x))
        {
            switch (key)
            {
                case "CFrame": case "cframe": case "CoordinateFrame": v = GetCFrame(x); return true;
                case "Position": case "position":
                { var c = GetCFrame(x); v = new Vec3Val(c.X, c.Y, c.Z); return true; }
                case "Rotation": case "Orientation":
                {
                    var c = GetCFrame(x);
                    float ry = MathF.Asin(Math.Clamp(c.R02, -1, 1));
                    v = new Vec3Val(MathF.Atan2(-c.R12, c.R22) * 180 / MathF.PI, ry * 180 / MathF.PI, MathF.Atan2(-c.R01, c.R00) * 180 / MathF.PI);
                    return true;
                }
                case "Size": case "size": v = P.GetValueOrDefault("size") as Vec3Val ?? new Vec3Val(4, 1.2f, 2); return true;
                case "BrickColor": case "brickColor": v = new BrickColorVal(GetBrickColor(x)); return true;
                case "Color":
                {
                    var c8 = P.GetValueOrDefault("Color3uint8") as Color3u8Val;
                    if (c8 is null) { var (r, g, b) = BrickColors.ToRgb(GetBrickColor(x)); c8 = new Color3u8Val(r, g, b); }
                    v = new Color3Val(c8.R / 255f, c8.G / 255f, c8.B / 255f);
                    return true;
                }
                case "Velocity": case "velocity": case "AssemblyLinearVelocity":
                    if (_physics is not null && (x.HasBody || x.IsWorldPlace) && _physics.TryGetPose(x.Id, out _, out _, out var vel))
                        v = new Vec3Val(vel.X, vel.Y, vel.Z);
                    else v = P.GetValueOrDefault("Velocity") as Vec3Val ?? new Vec3Val(0, 0, 0);
                    return true;
                case "RotVelocity": case "AssemblyAngularVelocity":
                    v = P.GetValueOrDefault("RotVelocity") as Vec3Val ?? new Vec3Val(0, 0, 0); return true;
                case "Shape": case "shape": v = (double)GetInt(x, "shape", 1); return true;
                case "FormFactor": case "formFactor": v = (double)GetInt(x, "formFactorRaw", 1); return true;
                case "Material": v = (double)GetInt(x, "Material", 256); return true;
                case "Transparency": case "transparency": v = (double)GetFloat(x, "Transparency", 0); return true;
                case "Reflectance": case "reflectance": v = (double)GetFloat(x, "Reflectance", 0); return true;
                case "Anchored": case "anchored": v = GetBool(x, "Anchored", !x.IsPlace ? false : true); return true;
                case "CanCollide": case "canCollide": v = GetBool(x, "CanCollide", true); return true;
                case "CanTouch": v = GetBool(x, "CanTouch", true); return true;
                case "CanQuery": v = GetBool(x, "CanQuery", true); return true;
                case "Locked": case "locked": v = GetBool(x, "Locked", false); return true;
                case "Massless": v = GetBool(x, "Massless", false); return true;
                case "Elasticity": v = (double)GetFloat(x, "Elasticity", 0.5f); return true;
                case "Friction": v = (double)GetFloat(x, "Friction", 0.3f); return true;
                case "Mass": case "AssemblyMass": { var s = P.GetValueOrDefault("size") as Vec3Val ?? new Vec3Val(4, 1.2f, 2); v = (double)(s.X * s.Y * s.Z * 0.7f); return true; }
                case "TopSurface": v = (double)GetInt(x, "TopSurface", 0); return true;
                case "BottomSurface": v = (double)GetInt(x, "BottomSurface", 0); return true;
                case "FrontSurface": case "BackSurface": case "LeftSurface": case "RightSurface": v = (double)GetInt(x, key, 0); return true;
            }
        }
        switch (x.ClassName)
        {
            case "Humanoid":
                switch (key)
                {
                    case "Health": case "health": v = (double)GetFloat(x, "Health_XML", 100); return true;
                    case "MaxHealth": case "maxHealth": v = (double)GetFloat(x, "MaxHealth", 100); return true;
                    case "WalkSpeed": case "walkSpeed": v = (double)GetFloat(x, "WalkSpeed", 16); return true;
                    case "JumpPower": v = (double)GetFloat(x, "JumpPower", 50); return true;
                    case "JumpHeight": v = (double)GetFloat(x, "JumpHeight", 7.2f); return true;
                    case "HipHeight": v = (double)GetFloat(x, "HipHeight", 0); return true;
                    case "TargetPoint": v = x.Extra?.GetValueOrDefault("TargetPoint") as Vec3Val ?? new Vec3Val(0, 0, 0); return true;
                    case "Sit": case "Jump": case "PlatformStand": v = GetBool(x, key, false); return true;
                    // An Enum.HumanoidRigType item, so scripts comparing with Enum.HumanoidRigType.R15 see it (a plain number never equals one).
                    case "RigType":
                        v = new EnumVal(x.Data.Props.ContainsKey("RigType") ? GetInt(x, "RigType", 0) : x.Parent is not null && FindChild(x.Parent, "UpperTorso", false) is not null ? 1 : 0, "HumanoidRigType");
                        return true;
                    case "RootPart": v = x.Parent is null ? null : FindChild(x.Parent, "HumanoidRootPart", false); return true;
                    case "Torso": v = x.Parent is null ? null : FindChild(x.Parent, "Torso", false); return true;
                    case "MoveDirection": v = new Vec3Val(0, 0, 0); return true;
                    case "FloorMaterial": v = new EnumVal(256); return true;
                }
                break;
            case "Player":
                switch (key)
                {
                    case "Character": case "character": v = !_characterPending.Contains(x.Id) && P.TryGetValue("Character", out var ch) ? ToScript(ch) : null; return true;
                    case "UserId": case "userId": v = Num(P.GetValueOrDefault("UserId")); return true;
                    case "Neutral": case "neutral": v = GetBool(x, "Neutral", true); return true;
                    case "TeamColor": case "teamColor": v = new BrickColorVal(GetInt(x, "TeamColor", 194)); return true;
                    case "Team": case "team": v = TeamOf(x) is { } team ? ToScript(team) : null; return true;
                    case "AccountAge": v = (double)GetInt(x, "AccountAgeReplicate", 0); return true;
                    case "MembershipType": v = new EnumVal(GetInt(x, "MembershipTypeReplicate", 0)); return true;
                    case "HasVerifiedBadge": v = GetBool(x, "HasVerifiedBadge", false); return true;
                    case "DisplayName": v = P.GetValueOrDefault("DisplayName") as string ?? x.Name; return true;
                }
                break;
            case "HttpService":
                if (key is "HttpEnabled" && !P.ContainsKey(key)) { v = false; return true; }
                break;
            case "Lighting":
                if (key is "ClockTime") { v = ClockOf(x); return true; }
                if (key is "TimeOfDay") { v = TimeText(ClockOf(x)); return true; }
                break;
            case "Players":
                if (key is "RespawnTime" && !P.ContainsKey(key)) { v = 5.0; return true; }
                if (key is "CharacterAutoLoads" && !P.ContainsKey(key)) { v = true; return true; }
                if (key is "LocalPlayer" or "localPlayer") { v = null; return true; }
                if (key is "NumPlayers" or "numPlayers") { v = (double)_peers.Count; return true; }
                if (key is "MaxPlayers") { v = 50.0; return true; }
                break;
            case "Sound":
                switch (key)
                {
                    case "SoundId": case "soundId": v = P.GetValueOrDefault("SoundId") as string ?? P.GetValueOrDefault("AudioContent") as string ?? ""; return true;
                    case "Volume": v = (double)GetFloat(x, "Volume", 0.5f); return true;
                    case "Pitch": case "PlaybackSpeed": v = (double)GetFloat(x, "Pitch", 1); return true;
                    case "Looped": v = GetBool(x, "Looped", false); return true;
                    case "Playing": case "IsPlaying": case "isPlaying": v = GetBool(x, "PlayingReplicator", false); return true;
                    case "PlayOnRemove": v = x.Extra?.GetValueOrDefault("PlayOnRemove") is true; return true;
                    case "TimeLength": v = 1.0; return true;
                    case "TimePosition": v = 0.0; return true;
                }
                break;
            case "Tool":
                switch (key)
                {
                    case "Enabled": case "enabled": v = GetBool(x, "Enabled", true); return true;
                    case "RequiresHandle": v = GetBool(x, "RequiresHandle", true); return true;
                    case "CanBeDropped": v = GetBool(x, "CanBeDropped", true); return true;
                    case "Grip": v = P.GetValueOrDefault("Grip") as CFrameVal ?? new CFrameVal(0, 0, 0); return true;
                    case "ToolTip": v = P.GetValueOrDefault("ToolTip") as string ?? ""; return true;
                    case "TextureId": v = P.GetValueOrDefault("TextureId") as string ?? ""; return true;
                }
                break;
            case "Script": case "LocalScript": case "ModuleScript":
                if (key is "Disabled" or "disabled") { v = GetBool(x, "Disabled", false); return true; }
                if (key == "Enabled") { v = !GetBool(x, "Disabled", false); return true; }
                if (key == "Source") { v = P.GetValueOrDefault("Source") as string ?? P.GetValueOrDefault("ServerSource") as string ?? ""; return true; }
                break;
            case "Model":
                if (key is "PrimaryPart" or "primaryPart") { v = P.TryGetValue("PrimaryPart", out var pp) ? ToScript(pp) : null; return true; }
                break;
            case "Workspace":
                if (key is "CurrentCamera") { v = null; return true; }
                if (key is "DistributedGameTime") { v = _clock.Elapsed.TotalSeconds; return true; }
                if (key is "Gravity") { v = (double)(_physics?.Gravity ?? 196.2f); return true; }
                break;
            case "Decal": case "Texture":
                if (key is "Texture" or "texture") { v = P.GetValueOrDefault("Texture") as string ?? P.GetValueOrDefault("TextureContent") as string ?? ""; return true; }
                break;
            case "Explosion":
                switch (key)
                {
                    case "BlastRadius": v = (double)GetFloat(x, "BlastRadius", 4); return true;
                    case "BlastPressure": v = (double)GetFloat(x, "BlastPressure", 500000); return true;
                    case "DestroyJointRadiusPercent": v = (double)GetFloat(x, "DestroyJointRadiusPercent", 1); return true;
                    case "Position": v = P.GetValueOrDefault("Position") as Vec3Val ?? new Vec3Val(0, 0, 0); return true;
                    case "Visible": v = GetBool(x, "Visible", true); return true;
                }
                break;
        }
        if (x.ClassName is "Attachment" or "Bone" && key is "WorldPosition" or "WorldCFrame" or "WorldAxis" or "WorldSecondaryAxis"
            or "WorldOrientation" or "Orientation" or "Rotation")
        {
            var local = P.GetValueOrDefault("CFrame") as CFrameVal ?? new CFrameVal(0, 0, 0);
            var c = key is "Orientation" or "Rotation" ? local : AttachmentWorld(x);
            v = key switch
            {
                "WorldPosition" => new Vec3Val(c.X, c.Y, c.Z),
                "WorldCFrame" => c,
                "WorldAxis" => new Vec3Val(c.R00, c.R10, c.R20),
                "WorldSecondaryAxis" => new Vec3Val(c.R01, c.R11, c.R21),
                _ => new Vec3Val(MathF.Atan2(-c.R12, c.R22) * 180 / MathF.PI, MathF.Asin(Math.Clamp(c.R02, -1, 1)) * 180 / MathF.PI,
                    MathF.Atan2(-c.R01, c.R00) * 180 / MathF.PI),
            };
            return true;
        }
        // Constraints' read-only measurements, from where their attachments are now.
        if (key is "CurrentAngle" or "CurrentLength" or "CurrentDistance" or "CurrentPosition"
            && x.ClassName is "HingeConstraint" or "CylindricalConstraint" or "PrismaticConstraint" or "RopeConstraint"
                or "RodConstraint" or "SpringConstraint" or "BallSocketConstraint" or "UniversalConstraint")
        {
            var a0 = ToScript(P.GetValueOrDefault("Attachment0")) as SInst;
            var a1 = ToScript(P.GetValueOrDefault("Attachment1")) as SInst;
            if (a0 is null || a1 is null) { v = 0.0; return true; }
            var c0 = AttachmentWorld(a0);
            var c1 = AttachmentWorld(a1);
            var axis = new Vector3(c0.R00, c0.R10, c0.R20);
            var delta = new Vector3(c1.X - c0.X, c1.Y - c0.Y, c1.Z - c0.Z);
            if (key == "CurrentAngle")
            {
                var s0 = new Vector3(c0.R01, c0.R11, c0.R21);
                var s1 = new Vector3(c1.R01, c1.R11, c1.R21);
                v = (double)(MathF.Atan2(Vector3.Dot(Vector3.Cross(s0, s1), axis), Vector3.Dot(s0, s1)) * 180 / MathF.PI);
            }
            else if (key == "CurrentPosition") v = (double)Vector3.Dot(delta, axis);
            else v = (double)delta.Length();
            return true;
        }
        if (x.ClassName == "Attachment" && key is "Position" or "Axis" or "SecondaryAxis")
        {
            var at = P.GetValueOrDefault("CFrame") as CFrameVal ?? new CFrameVal(0, 0, 0);
            v = key == "Position" ? new Vec3Val(at.X, at.Y, at.Z)
                : key == "Axis" ? new Vec3Val(at.R00, at.R10, at.R20) : new Vec3Val(at.R01, at.R11, at.R21);
            return true;
        }
        if (IsValueBase(x) && key is "Value" or "value")
        {
            // Studio saves some value classes' Value as "value" (DoubleConstrainedValue, IntConstrainedValue, older files).
            if (P.TryGetValue("Value", out var val) || P.TryGetValue("value", out val)) { v = x.ClassName == "BrickColorValue" ? new BrickColorVal((int)Num(val)) : ToScript(val); return true; }
            v = x.ClassName switch
            {
                "StringValue" => "", "IntValue" or "NumberValue" or "DoubleConstrainedValue" or "IntConstrainedValue" => 0.0, "BoolValue" => false,
                "Vector3Value" => new Vec3Val(0, 0, 0), "CFrameValue" => new CFrameVal(0, 0, 0),
                "Color3Value" => new Color3Val(0, 0, 0), "BrickColorValue" => new BrickColorVal(194), _ => null,
            };
            return true;
        }

                                                      
        if (P.TryGetValue(key, out var raw) || P.TryGetValue(Cap(key), out raw))
        {
                                                                                           
            if (raw is int saved && _schema.TryGet(x.ClassName, out var owner) &&
                (owner.PropByName.TryGetValue(key, out var ep) || owner.PropByName.TryGetValue(Cap(key), out ep)) &&
                ep.Type == PropType.Enum && ep.EnumId is ushort enumId && _schema.EnumName(enumId) is { } enumName)
            {
                v = new EnumVal(saved, enumName);
                return true;
            }
            v = ToScript(raw);
            return true;
        }
        foreach (var (k, val) in P)
        {
            if (string.Equals(k, key, StringComparison.OrdinalIgnoreCase)) { v = ToScript(val); return true; }
        }
        if (x.Extra is not null && x.Extra.TryGetValue(key, out var ex)) { v = ex; return true; }
        if (_schema.TryGet(x.ClassName, out var cls) && (cls.PropByName.TryGetValue(key, out var sp) || cls.PropByName.TryGetValue(Cap(key), out sp)))
        {
            v = sp.Type switch
            {
                PropType.Bool => false,
                PropType.String or PropType.CachedName or PropType.ContentId or PropType.Content => "",
                PropType.Vector3 => new Vec3Val(0, 0, 0),
                PropType.CFrame => new CFrameVal(0, 0, 0),
                PropType.Color3 => new Color3Val(1, 1, 1),
                PropType.Ref => null,
                PropType.BrickColor => new BrickColorVal(194),
                PropType.Vector2 => new Vec2Val(0, 0),
                PropType.UDim => new UDimVal(0, 0),
                PropType.UDim2 => new UDim2Val(0, 0, 0, 0),
                PropType.NumberRange => new NumberRangeVal(0, 0),
                _ => 0.0,
            };
            return true;
        }
        // GUI layout results. A server lays out no GUI, so on Roblox these read as zero there (SurfaceGui scripts that
        // size bars from AbsoluteSize, read TextBounds or a layout's AbsoluteContentSize).
        if (key is "AbsoluteSize" or "AbsolutePosition" or "AbsoluteContentSize" or "AbsoluteCanvasSize" or "AbsoluteWindowSize"
            or "TextBounds" or "CanvasPosition" && IsGuiLike(x.ClassName))
        {
            v = new Vec2Val(0, 0);
            return true;
        }
        if (key is "AbsoluteRotation" or "TextFits" && IsGuiLike(x.ClassName)) { v = key == "TextFits" ? true : 0.0; return true; }
        return false;
    }

    static bool IsGuiLike(string c) => c.EndsWith("Gui", StringComparison.Ordinal) || c.StartsWith("UI", StringComparison.Ordinal)
        || c is "Frame" or "ScrollingFrame" or "TextLabel" or "TextButton" or "TextBox" or "ImageLabel" or "ImageButton"
        or "ViewportFrame" or "VideoFrame" or "CanvasGroup";

                                                                                                   
    double ClockOf(SInst lighting)
    {
        var p = lighting.Data.Props;
        if (p.GetValueOrDefault("ClockTime") is { } hours and not string) return Convert.ToDouble(hours, CultureInfo.InvariantCulture);
        return p.GetValueOrDefault("TimeOfDay") is string text ? HoursOf(text) : 14;
    }

    static double HoursOf(string text)
    {
        var parts = text.Split(':');
        double total = 0, unit = 1;
        foreach (var part in parts.Take(3))
        {
            if (double.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out var n)) total += n * unit;
            unit /= 60;
        }
        return ((total % 24) + 24) % 24;
    }

    static string TimeText(double hours)
    {
        int seconds = (int)Math.Round(hours * 3600) % 86400;
        return $"{seconds / 3600:00}:{seconds / 60 % 60:00}:{seconds % 60:00}";
    }

    void SetClock(SInst lighting, string key, object? v)
    {
        double hours = key == "TimeOfDay" ? HoursOf(v as string ?? "") : ((Num(v) % 24) + 24) % 24;
        lighting.Data.Props["ClockTime"] = (float)hours;
        lighting.Data.Props["TimeOfDay"] = TimeText(hours);
        SetState(lighting, "p", "ClockTime", hours);
        FireChanged(lighting, "ClockTime");
        FireChanged(lighting, "TimeOfDay");
    }

    object ConvertTo(byte type, object? v)
    {
        switch (type)
        {
            case PropType.Bool: return v is bool b ? b : v is not null && Num(v) != 0;
            case PropType.Int: return (int)Num(v);
            case PropType.Int64: return (long)Num(v);
            case PropType.Float: return (float)Num(v);
            case PropType.Double: return Num(v);
            case PropType.Enum: return (int)Num(v);
            case PropType.BrickColor: return v is BrickColorVal bc ? bc.Number : (int)Num(v);
            case PropType.String: case PropType.CachedName: case PropType.ContentId: case PropType.Content: case PropType.BinaryString:
                return v switch { string s => s, double d => d.ToString(CultureInfo.InvariantCulture), null => "", _ => v.ToString() ?? "" };
            case PropType.Vector3: return v as Vec3Val ?? throw new ArgumentException("Vector3 expected");
            case PropType.Vector2: return v as Vec2Val ?? throw new ArgumentException("Vector2 expected");
            case PropType.CFrame: return v as CFrameVal ?? throw new ArgumentException("CFrame expected");
            case PropType.Color3:
                return v switch
                {
                    Color3Val c => c,
                    BrickColorVal bcv => FromBrick(bcv.Number),
                    _ => throw new ArgumentException("Color3 expected"),
                };
            case PropType.Color3uint8:
                return v switch
                {
                    Color3Val c => new Color3u8Val(ToByte(c.R), ToByte(c.G), ToByte(c.B)),
                    BrickColorVal bcv => BrickRgb(bcv.Number),
                    _ => throw new ArgumentException("Color3 expected"),
                };
            case PropType.Ref: return v is SInst x ? x.Id : 0u;
            case PropType.UDim2: return v as UDim2Val ?? throw new ArgumentException("UDim2 expected");
            case PropType.UDim: return v as UDimVal ?? throw new ArgumentException("UDim expected");
            default: return v ?? throw new ArgumentException("value expected");
        }
    }

    static byte ToByte(float f) => (byte)Math.Clamp(MathF.Round(f * 255f), 0, 255);
    static Color3Val FromBrick(int n) { var (r, g, b) = BrickColors.ToRgb(n); return new Color3Val(r / 255f, g / 255f, b / 255f); }
    static Color3u8Val BrickRgb(int n) { var (r, g, b) = BrickColors.ToRgb(n); return new Color3u8Val(r, g, b); }

    object? ToStorageNatural(object? v) => v switch
    {
        SInst x => x.Id,
        BrickColorVal bc => bc.Number,
        EnumVal e => e.Value,
        Dictionary<object, object?> => null,
        _ => v,
    };

    void Store(SInst x, string storageKey, object value, string? changedName = null)
    {
        x.Data.Props[storageKey] = value;
        ReplicateProp(x, storageKey, value);
        FireChanged(x, changedName ?? storageKey);
    }

    void SetProp(SInst x, string key, object? v)
    {
        var P = x.Data.Props;
        if (key is "Part0" or "Part1" && IsJoint(x)) _jointsChanged.Add(x);
        switch (key)
        {
            case "Name": case "name":
                Store(x, "Name", v switch { string s => s, null => "", _ => Convert.ToString(v is double d ? (object)d : v, CultureInfo.InvariantCulture) ?? "" }, "Name");
                return;
            case "ClassName": case "className":
                throw new InvalidOperationException("ClassName is read-only");
            case "Archivable": case "archivable":
                P["Archivable"] = v is true; return;
        }
        if (key == "FontFace" && IsTextClass(x))
        {
            if (!TryFont(v, out var family, out var weight, out var style)) throw new ArgumentException("Font expected");
            P["SavedFont"] = $"{family}|{weight}|{(style == 1 ? "Italic" : "Normal")}";
            FireChanged(x, "FontFace");
            return;
        }
        if (IsBasePart(x))
        {
            switch (key)
            {
                case "CFrame": case "cframe": case "CoordinateFrame":
                    SetPose(x, v as CFrameVal ?? throw new ArgumentException("CFrame expected"));
                    FireChanged(x, "CFrame");
                    return;
                case "Position": case "position":
                {
                    var p = v as Vec3Val ?? throw new ArgumentException("Vector3 expected");
                    SetPose(x, Cf.WithPos(GetCFrame(x), p.X, p.Y, p.Z));
                    FireChanged(x, "Position");
                    return;
                }
                case "Size": case "size":
                {
                    var s = v as Vec3Val ?? throw new ArgumentException("Vector3 expected");
                    s = new Vec3Val(MathF.Max(0.05f, s.X), MathF.Max(0.05f, s.Y), MathF.Max(0.05f, s.Z));
                    Store(x, "size", s, "Size");
                    return;
                }
                case "BrickColor": case "brickColor":
                {
                    int n = v is BrickColorVal bc ? bc.Number : (int)Num(v);
                    P["BrickColor"] = n;
                    Store(x, "Color3uint8", BrickRgb(n), "BrickColor");
                    return;
                }
                case "Color":
                {
                    var c = v as Color3Val ?? throw new ArgumentException("Color3 expected");
                    var c8 = new Color3u8Val(ToByte(c.R), ToByte(c.G), ToByte(c.B));
                    P["BrickColor"] = BrickColors.Nearest(c8.R, c8.G, c8.B);
                    Store(x, "Color3uint8", c8, "Color");
                    return;
                }
                case "Velocity": case "velocity": case "AssemblyLinearVelocity":
                {
                    var vel = v as Vec3Val ?? throw new ArgumentException("Vector3 expected");
                    if (x.HasBody) _physics?.SetBodyPose(x.Id, null, null, new Vector3(vel.X, vel.Y, vel.Z));
                    Store(x, "Velocity", vel, "Velocity");
                    return;
                }
                case "RotVelocity": case "AssemblyAngularVelocity":
                    Store(x, "RotVelocity", v as Vec3Val ?? throw new ArgumentException("Vector3 expected"), "RotVelocity");
                    return;
                case "Shape": case "shape": Store(x, "shape", (int)Num(v), "Shape"); return;
                case "FormFactor": case "formFactor": Store(x, "formFactorRaw", (int)Num(v), "FormFactor"); return;
                case "Anchored": case "anchored":
                {
                    bool an = v is true;
                    Store(x, "Anchored", an, "Anchored");
                    if (an && x.HasBody && _physics is not null)
                    {
                        x.Data.Props["CFrame"] = GetCFrame(x);
                        _physics.RemoveBody(x.Id);
                        x.HasBody = false;
                    }
                    return;
                }
                case "Elasticity": case "Friction":
                    P[key] = (float)Num(v); return;
            }
        }
        switch (x.ClassName)
        {
            case "Humanoid":
                switch (key)
                {
                    case "Health": case "health":
                    {
                        float max = GetFloat(x, "MaxHealth", 100);
                        float old = GetFloat(x, "Health_XML", 100);
                        float h = Math.Clamp((float)Num(v), 0, max);
                        Store(x, "Health_XML", h, "Health");
                        if (h != old) Fire(x, "HealthChanged", (double)h);
                        if (old > 0 && h <= 0)
                        {
                            Fire(x, "Died");
                            foreach (var pj in _peers.Values)
                                if (pj.Rep.IsOwnHumanoid(x.Id)) pj.Rep.ScheduleRespawn();
                        }
                        return;
                    }
                    case "MaxHealth": case "maxHealth": Store(x, "MaxHealth", (float)Num(v), "MaxHealth"); return;
                    case "BreakJointsOnDeath":
                                                                                                                             
                        Store(x, "BreakJointsOnDeath", v is true, "BreakJointsOnDeath");
                        if (v is not true) Store(x, "RequiresNeck", false, "RequiresNeck");
                        return;
                    case "TargetPoint": (x.Extra ??= new())["TargetPoint"] = v as Vec3Val; return;
                    case "Jump": case "Sit": case "PlatformStand":
                        if (_schema.Get("Humanoid").PropByName.ContainsKey(key)) Store(x, key, v is true, key); else P[key] = v is true;
                        return;
                }
                break;
            case "Sound":
                switch (key)
                {
                    case "SoundId": case "soundId":
                    {
                        string id = v as string ?? "";
                        P["SoundId"] = id;
                        Store(x, "AudioContent", string.IsNullOrEmpty(id) ? "" : PlaceLoader.RewriteUrl(id), "SoundId");
                        return;
                    }
                    case "Playing": case "IsPlaying":
                        Store(x, "PlayingReplicator", v is true, "Playing"); return;
                    case "PlayOnRemove": (x.Extra ??= new())["PlayOnRemove"] = v is true; return;
                    case "PlaybackSpeed": Store(x, "Pitch", (float)Num(v), "PlaybackSpeed"); return;
                }
                break;
            case "Attachment":
                // World-space writes: back into the parent part's space.
                if (key is "WorldPosition" or "WorldCFrame" or "Orientation" or "WorldOrientation")
                {
                    var at = P.GetValueOrDefault("CFrame") as CFrameVal ?? new CFrameVal(0, 0, 0);
                    var partCf = x.Parent is { } owner && IsBasePart(owner) ? GetCFrame(owner) : new CFrameVal(0, 0, 0);
                    CFrameVal next;
                    if (key == "WorldCFrame") next = Cf.Mul(Cf.Inv(partCf), v as CFrameVal ?? throw new ArgumentException("CFrame expected"));
                    else if (key == "WorldPosition")
                    {
                        var p = v as Vec3Val ?? throw new ArgumentException("Vector3 expected");
                        var l = Cf.Mul(Cf.Inv(partCf), new CFrameVal(p.X, p.Y, p.Z));
                        next = Cf.WithPos(at, l.X, l.Y, l.Z);
                    }
                    else
                    {
                        var o = v as Vec3Val ?? throw new ArgumentException("Vector3 expected");
                        // Roblox orientation: Y, then X, then Z (degrees).
                        float rx = o.X * MathF.PI / 180, ry = o.Y * MathF.PI / 180, rz = o.Z * MathF.PI / 180;
                        var q = Quaternion.CreateFromYawPitchRoll(ry, rx, rz);
                        var m = Matrix4x4.CreateFromQuaternion(q);
                        var rot = new CFrameVal(0, 0, 0, m.M11, m.M21, m.M31, m.M12, m.M22, m.M32, m.M13, m.M23, m.M33);
                        if (key == "WorldOrientation") rot = Cf.Mul(Cf.Inv(partCf with { X = 0, Y = 0, Z = 0 }), rot);
                        next = Cf.WithPos(rot, at.X, at.Y, at.Z);
                    }
                    Store(x, "CFrame", next, key);
                    return;
                }
                if (key is "Position" or "Axis" or "SecondaryAxis")
                {
                    var given = v as Vec3Val ?? throw new ArgumentException("Vector3 expected");
                    var at = P.GetValueOrDefault("CFrame") as CFrameVal ?? new CFrameVal(0, 0, 0);
                    CFrameVal next;
                    if (key == "Position") next = Cf.WithPos(at, given.X, given.Y, given.Z);
                    else
                    {
                        var first = key == "Axis" ? new Vector3(given.X, given.Y, given.Z) : new Vector3(at.R00, at.R10, at.R20);
                        var second = key == "Axis" ? new Vector3(at.R01, at.R11, at.R21) : new Vector3(given.X, given.Y, given.Z);
                        if (first.LengthSquared() < 1e-6f) return;
                        first = Vector3.Normalize(first);
                        second -= first * Vector3.Dot(first, second);
                        if (second.LengthSquared() < 1e-6f) second = MathF.Abs(first.Y) < 0.9f ? Vector3.UnitY - first * first.Y : Vector3.UnitX - first * first.X;
                        second = Vector3.Normalize(second);
                        var third = Vector3.Cross(first, second);
                        next = new CFrameVal(at.X, at.Y, at.Z, first.X, second.X, third.X, first.Y, second.Y, third.Y, first.Z, second.Z, third.Z);
                    }
                    // A rig attachment's rotation only sets a ragdoll constraint's axes. Sent on, the player's client rebuilds the
                    // character's joints from it and the avatar stands twisted (games that then reset the motors lose the race).
                    if (key != "Position" && x.Data.Props.GetValueOrDefault("Name") is string rig && rig.EndsWith("RigAttachment", StringComparison.Ordinal))
                    {
                        P["CFrame"] = next;
                        FireChanged(x, key);
                        return;
                    }
                    Store(x, "CFrame", next, key);
                    return;
                }
                break;
            case "Tool":
                if (key is "TextureId" or "textureId")
                {
                    string t = v as string ?? "";
                    P["TextureId"] = t;
                    Store(x, "TextureContent", PlaceLoader.RewriteUrl(t), "TextureId");
                    return;
                }
                break;
            case "Decal": case "Texture":
                if (key is "Texture" or "texture")
                {
                    string t = v as string ?? "";
                    P["Texture"] = t;
                    Store(x, "TextureContent", PlaceLoader.RewriteUrl(t), "Texture");
                    return;
                }
                break;
            case "Script":
                if (key is "Disabled" or "disabled" or "Enabled")
                {
                    bool disabled = key == "Enabled" ? v is not true : v is true;
                    P["Disabled"] = disabled;
                    if (disabled) StopScript(x); else TryStartScript(x);
                    FireChanged(x, "Disabled");
                    return;
                }
                if (key == "Source") { P["Source"] = v as string ?? ""; return; }
                break;
            case "Player":
                if (key is "Character" or "character") { Store(x, "Character", v is SInst c ? c.Id : 0u, "Character"); return; }
                if (key is "TeamColor") { P["TeamColor"] = v is BrickColorVal tc ? tc.Number : (int)Num(v); FireChanged(x, "TeamColor"); FireChanged(x, "Team"); return; }
                if (key is "Team") { SetTeam(x, v as SInst); return; }
                if (key is "Neutral") { P["Neutral"] = v is true; SetState(x, "p", "Neutral", v is true); FireChanged(x, "Neutral"); FireChanged(x, "Team"); return; }
                break;
        }

                                                                                                                
        string? storage = null;
        SchemaProp? sp = null;
        if (_schema.TryGet(x.ClassName, out var cls))
        {
            if (cls.PropByName.TryGetValue(key, out sp)) storage = key;
            else if (cls.PropByName.TryGetValue(Cap(key), out sp)) storage = Cap(key);
            else
            {
                foreach (var p in cls.Props)
                    if (string.Equals(p.Name, key, StringComparison.OrdinalIgnoreCase)) { sp = p; storage = p.Name; break; }
            }
        }
        if (sp is not null && storage is not null && !NoReplicateProps.Contains(storage))
        {
            var value = ConvertTo(sp.Type, v);
            x.Data.Props[storage] = value;
            ReplicateProp(x, storage, value);
            if (IsValueBase(x) && storage is "Value" or "value")
            {
                if (Listening(x, "Changed")) Enqueue("ev", x.Id, "Changed", v);
                if (Listening(x, "Changed:Value")) Enqueue("ev", x.Id, "Changed:Value");
            }
            else FireChanged(x, storage);
            return;
        }
        storage = P.ContainsKey(key) ? key : P.ContainsKey(Cap(key)) ? Cap(key) : P.Keys.FirstOrDefault(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase)) ?? key;
        if (IsValueBase(x) && storage is "value") storage = "Value";
        var nat = ToStorageNatural(v);
        if (nat is null) P.Remove(storage); else P[storage] = nat;
        if (IsValueBase(x) && storage == "Value")
        {
            if (Listening(x, "Changed")) Enqueue("ev", x.Id, "Changed", v);
            if (Listening(x, "Changed:Value")) Enqueue("ev", x.Id, "Changed:Value");
        }
        else FireChanged(x, storage);
    }
}
