using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using RyzonRCC.Transport;

namespace RyzonRCC.World;

public sealed record CFrameVal(
    float X, float Y, float Z,
    float R00 = 1, float R01 = 0, float R02 = 0,
    float R10 = 0, float R11 = 1, float R12 = 0,
    float R20 = 0, float R21 = 0, float R22 = 1);

public sealed record Vec2Val(float X, float Y);
public sealed record Vec3Val(float X, float Y, float Z);
public sealed record UDimVal(float Scale, int Offset);
public sealed record UDim2Val(float XS, int XO, float YS, int YO);
public sealed record NumberRangeVal(float Min, float Max);
public sealed record BufferVal(byte[] Bytes);
public sealed record Rect2DVal(float MinX, float MinY, float MaxX, float MaxY);
public sealed record Color3Val(float R, float G, float B);
public sealed record Color3u8Val(byte R, byte G, byte B);
internal sealed record PendingRef(string Referent);

public sealed class WorldInstance
{
    public uint Id { get; set; }
    public string ClassName { get; set; } = "";
    public string Referent { get; set; } = "";
    public uint ParentId { get; set; }
    public Dictionary<string, object> Props { get; } = new(StringComparer.Ordinal);
    public List<WorldInstance> Children { get; } = new();
}

public sealed class PlaceWorld
{
    public Dictionary<string, uint> ServiceIds { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, WorldInstance> ServiceData { get; } = new(StringComparer.Ordinal);
                                                                                                                                                  
    public List<WorldInstance> SystemInstances { get; } = new();
                                                          
    public List<WorldInstance> ReplicatedInstances { get; } = new();
    public List<ScriptSourceEntry> ScriptSources { get; } = new();
    // The terrain's 16-cell chunks (see TerrainReplication), edited by Terrain:Fill* at runtime. Guard with TerrainLock.
    public Dictionary<(int X, int Y, int Z), int[]> TerrainChunks { get; set; } = new();
    public readonly object TerrainLock = new();
    int _terrainVersion, _blocksVersion = -1;
    List<byte[]> _terrainBlocks = new();
    public void TerrainChanged() { lock (TerrainLock) _terrainVersion++; }
    // Voxels ready to send after the Terrain instance, rebuilt after edits so late joiners see the current terrain.
    public List<byte[]> TerrainBlocks
    {
        get
        {
            lock (TerrainLock)
            {
                if (_blocksVersion != _terrainVersion)
                {
                    _terrainBlocks = TerrainReplication.BuildBlocks(TerrainChunks, SpawnPoint.X, SpawnPoint.Y, SpawnPoint.Z);
                    _blocksVersion = _terrainVersion;
                }
                return _terrainBlocks;
            }
        }
    }
                                                                                                                      
                                                                                                                                             
    public List<WorldInstance> JoinDataInstances { get; } = new();
                                                                                                            
    public List<WorldInstance> ServerScripts { get; } = new();
                                                                                                                       
                                                                        
    public List<WorldInstance> ServerOnlyInstances { get; } = new();
                                                                                                        
    public Dictionary<string, uint> ServerServiceIds { get; } = new(StringComparer.Ordinal);
    public Dictionary<uint, string> RemoteFunctionsById { get; } = new();
    public Dictionary<uint, string> RemoteEventsById { get; } = new();
    public Dictionary<string, uint> RemoteEventIdsByName { get; } = new(StringComparer.Ordinal);
    public uint RbxGeneralChannelId { get; set; }
    public uint RbxSystemChannelId { get; set; }
    public Vec3Val SpawnPoint { get; set; } = new(0, 12, 80);
    public uint NextId { get; private set; } = 0x10000;

    public uint AllocId() => NextId++;
}

             
                                                                            
              
public static class PlaceLoader
{
    static readonly HashSet<string> SupportedWorldClasses = new(StringComparer.Ordinal)
    {
                                
        "Model", "Actor", "Folder", "Configuration", "Team",
        "Part", "WedgePart", "CornerWedgePart", "TrussPart",
        "Seat", "VehicleSeat", "SpawnLocation", "MeshPart", "UnionOperation", "IntersectOperation", "Terrain",
        // Replicated since the schema has them (Schema.cs, from 0.742's API dump).
        "Rotate", "RotateP", "RotateV", "VelocityMotor", "RigidConstraint", "NoCollisionConstraint", "SpringConstraint",
        "CylindricalConstraint", "PrismaticConstraint", "AngularVelocity", "VectorForce", "BodyAngularVelocity", "ForceField",
        "Dialog", "DialogChoice", "DoubleConstrainedValue", "IntConstrainedValue", "EchoSoundEffect", "FlangeSoundEffect",
        "ChorusSoundEffect", "TremoloSoundEffect", "CompressorSoundEffect", "UIFlexItem", "UIPageLayout", "ColorGradingEffect",
        "SelectionSphere", "MaterialVariant",
                                      
        "Humanoid", "Animator", "HumanoidDescription", "Accessory", "CharacterMesh",
        "Motor6D", "Motor", "Weld", "ManualWeld", "WeldConstraint", "Snap", "Glue",
        "Attachment", "RopeConstraint", "RodConstraint", "BallSocketConstraint", "HingeConstraint",
        "BodyVelocity", "BodyPosition", "BodyGyro", "BodyForce",
        "BodyColors", "Shirt", "Pants", "ShirtGraphic",
                                           
        "SpecialMesh", "BlockMesh", "CylinderMesh", "SurfaceAppearance",
        "Decal", "Texture", "Sky", "Atmosphere", "Clouds",
        "BloomEffect", "BlurEffect", "ColorCorrectionEffect", "SunRaysEffect", "DepthOfFieldEffect",
        "PointLight", "SpotLight", "SurfaceLight",
        "ParticleEmitter", "Beam", "Trail", "Fire", "Smoke", "Sparkles", "Highlight", "SelectionBox",
                
        "Sound", "SoundGroup", "ReverbSoundEffect", "EqualizerSoundEffect", "DistortionSoundEffect", "PitchShiftSoundEffect",
        "AnimationController", "Bone", "ConeHandleAdornment", "Hat",
                                         
        "Tool", "HopperBin", "ClickDetector", "ProximityPrompt",
        "StarterPlayerScripts", "StarterCharacterScripts",
        "Script", "LocalScript", "ModuleScript",
        "RemoteEvent", "RemoteFunction", "UnreliableRemoteEvent", "BindableEvent", "BindableFunction",
        "Animation", "KeyframeSequence", "Keyframe", "Pose",
        "StringValue", "IntValue", "NumberValue", "BoolValue", "ObjectValue",
        "Color3Value", "Vector3Value", "CFrameValue", "BrickColorValue",
              
        "ScreenGui", "BillboardGui", "SurfaceGui",
        "Frame", "ScrollingFrame", "ViewportFrame",
        "TextLabel", "TextButton", "TextBox",
        "ImageLabel", "ImageButton",
        "UICorner", "UIStroke", "UIGradient", "UIListLayout", "UIGridLayout",
        "UIPadding", "UIAspectRatioConstraint", "UIScale", "UITextSizeConstraint", "UISizeConstraint", "CanvasGroup",
    };

                 
                                                                                                                      
                                                                                                                       
                                                                                                                     
                                                                                                                     
                                                                                                       
                  
    static void FrameForDefaultCamera(PlaceWorld world)
    {
                                                                                                                  
        if (!Protocol.DebugFlags.On("RYZON_FORCE_FRAMING")) return;
        var sp = world.SpawnPoint;
        var target = new Vec3Val(0f, -6f, -16f);                                                        
        float dx = target.X - sp.X, dy = target.Y - sp.Y, dz = target.Z - sp.Z;
        int moved = 0;
        foreach (var inst in world.ReplicatedInstances)
        {
                                                                                                        
            if (!inst.Props.ContainsKey("size") || inst.Props.GetValueOrDefault("CFrame") is not CFrameVal cf) continue;
            inst.Props["CFrame"] = cf with { X = cf.X + dx, Y = cf.Y + dy, Z = cf.Z + dz };
            moved++;
        }
        world.SpawnPoint = target;
        Log.Info($"PlaceLoader: framed for the default camera: world moved by ({dx}, {dy}, {dz}), {moved} parts, spawn now {target}");
    }

    static bool IsBasePart(string className) => className is "Part" or "WedgePart" or "CornerWedgePart" or "IntersectOperation"
        or "TrussPart" or "Seat" or "VehicleSeat" or "SpawnLocation" or "MeshPart" or "UnionOperation";

    static readonly string[] CoreServices =
    [
        "Workspace", "Players", "Lighting", "StarterGui", "StarterPack", "StarterPlayer",
        "ReplicatedFirst", "ReplicatedStorage", "RobloxReplicatedStorage", "SoundService",
        "MaterialService", "Teams", "JointsService", "Chat", "TextChatService",
        "InsertService", "LocalizationService", "MarketplaceService", "BadgeService",
        "LogService", "PolicyService", "ProximityPromptService", "TeleportService",
        "TestService", "VRService", "SocialService", "FriendService",
        "AvatarSettings", "CSGDictionaryService",
        "PlayerHydrationService", "VoiceChatService", "AvatarChatService",
        "CaptureService", "SafetyService", "ExperienceAuthService",
        "FeatureRestrictionManager", "AssetService"
    ];

    public static PlaceWorld Load(string? placeFile)
    {
        var world = new PlaceWorld();
        foreach (var svc in CoreServices)
            world.ServiceIds[svc] = world.AllocId();

        if (string.IsNullOrEmpty(placeFile) || !File.Exists(placeFile))
        {
            Log.Warn($"PlaceLoader: place file not found ({placeFile}), using empty baseplate");
            AddFallbackBaseplate(world);
            PlayerScriptsBuilder.Populate(world);
            return world;
        }

        var sw = System.Diagnostics.Stopwatch.StartNew();
        var refMap = new Dictionary<string, uint>(StringComparer.Ordinal);
        var pendingRefs = new List<(WorldInstance Inst, string PropName, string TargetRef)>();
        var topItems = new List<WorldInstance>();

        if (IsBinaryPlace(placeFile))
        {
            topItems.AddRange(BinaryPlaceReader.Load(placeFile));
        }
        else
        {
            var doc = XDocument.Load(placeFile);
            if (doc.Root is not null)
            {
                foreach (var el in doc.Root.Elements("Item"))
                    topItems.Add(ParseItem(el));
            }
        }

        var phases = new System.Text.StringBuilder();
        long mark = 0;
        void Phase(string name) { var now = sw.ElapsedMilliseconds; phases.Append($" {name}={now - mark}ms"); mark = now; }
        Phase("parse");
        CarryClientScripts(topItems);
        CarryParticles(topItems);
        Phase("carry");

                                                                    
        var replicatedRoots = new HashSet<string>(StringComparer.Ordinal)
        {
            "Workspace", "Lighting", "StarterGui", "StarterPack", "StarterPlayer",
            "ReplicatedFirst", "ReplicatedStorage", "SoundService", "Teams", "MaterialService"
        };

                                                                                                                
        var batchSources = new List<byte[]>();
        void CollectBatchSources(WorldInstance node)
        {
            if (!SupportedWorldClasses.Contains(node.ClassName)) return;
            if (node.ClassName is "LocalScript" or "ModuleScript" &&
                node.Props.TryGetValue("Source", out var srcObj) && srcObj is string srcStr && srcStr.Length > 0)
            {
                batchSources.Add(Encoding.UTF8.GetBytes(srcStr));
            }
            foreach (var c in node.Children) CollectBatchSources(c);
        }
        foreach (var svc in topItems)
        {
            if (!replicatedRoots.Contains(svc.ClassName)) continue;
            foreach (var child in svc.Children) CollectBatchSources(child);
        }
        if (batchSources.Count > 0)
            LuauCompiler.PrewarmBatch(batchSources);
        Phase("compile");

        var spawnCandidates = new List<(Vec3Val Pos, bool Enabled)>();
        foreach (var svc in topItems)
        {
            if (!replicatedRoots.Contains(svc.ClassName)) continue;
            if (!world.ServiceIds.TryGetValue(svc.ClassName, out uint svcId)) continue;
            svc.Id = svcId;
            world.ServiceData[svc.ClassName] = svc;
            if (!string.IsNullOrEmpty(svc.Referent)) refMap[svc.Referent] = svcId;

            foreach (var child in svc.Children)
                CollectTree(world, child, svcId, refMap, pendingRefs, spawnCandidates);
        }
        Phase("tree");

        foreach (var svc in topItems)
        {
            if (svc.ClassName is not ("ServerScriptService" or "ServerStorage")) continue;
            svc.Id = world.AllocId();
            world.ServerServiceIds[svc.ClassName] = svc.Id;
            world.ServiceData[svc.ClassName] = svc;
            if (!string.IsNullOrEmpty(svc.Referent)) refMap[svc.Referent] = svc.Id;
            foreach (var child in svc.Children)
                CollectServerOnly(world, child, svc.Id, refMap, pendingRefs);
        }
        Phase("server");

                                                                              
        foreach (var (inst, prop, targetRef) in pendingRefs)
        {
            if (refMap.TryGetValue(targetRef, out uint tid))
                inst.Props[prop] = tid;
        }

                                                                                                       
                                                                          
        if (Protocol.DebugFlags.On("RYZON_DEBUG_ANCHOR_WORLD"))
        {
            int anchored = 0;
            foreach (var inst in world.ReplicatedInstances)
            {
                if (!IsBasePart(inst.ClassName)) continue;
                inst.Props["Anchored"] = true;
                anchored++;
            }
            Log.Info($"PlaceLoader: DEBUG forced Anchored=true on {anchored} base parts");
        }

                                                                                                                      
        var preferredSpawn = spawnCandidates.FirstOrDefault(s => s.Enabled);
        if (preferredSpawn.Pos is not null)
        {
            world.SpawnPoint = preferredSpawn.Pos;
        }
        else if (spawnCandidates.Count > 0)
        {
            world.SpawnPoint = spawnCandidates[0].Pos;
        }
        else
        {
            world.SpawnPoint = ComputeFallbackSpawn(world);
        }

        var savedTerrain = topItems.FirstOrDefault(i => i.ClassName == "Workspace")?.Children
            .FirstOrDefault(i => i.ClassName == "Terrain");
        if (savedTerrain?.Props.GetValueOrDefault("SmoothGrid") is byte[] grid)
        {
            try
            {
                world.TerrainChunks = TerrainReplication.Decode(grid);
                world.TerrainChanged();
                Log.Info($"Terrain: {world.TerrainBlocks.Count} network blocks, {world.TerrainBlocks.Sum(b => b.Length) / 1024} KB");
            }
            catch (InvalidDataException e) { Log.Warn($"Terrain not sent: {e.Message}"); }
        }

                                                                                                     
                                                                                                
        if (Protocol.DebugFlags.On("RYZON_DEBUG_JOINPROBE"))
        {
            var sp = world.SpawnPoint;
            void Probe(string name, float x, float y, float z, float sx, float sy, float sz, byte r, byte g, byte b)
            {
                var p = new WorldInstance
                {
                    Id = world.AllocId(),
                    ClassName = "Part",
                    ParentId = world.ServiceIds["Workspace"]
                };
                p.Props["Name"] = name;
                p.Props["Anchored"] = true;
                p.Props["CanCollide"] = false;
                p.Props["Material"] = 256;
                p.Props["size"] = new Vec3Val(sx, sy, sz);
                p.Props["CFrame"] = new CFrameVal(x, y, z);
                p.Props["Color3uint8"] = new Color3u8Val(r, g, b);
                world.ReplicatedInstances.Add(p);
            }
            Probe("JoinProbeUp", sp.X, sp.Y + 20, sp.Z, 300, 1, 300, 255, 64, 64);
            Probe("JoinProbeFront", sp.X, sp.Y, sp.Z + 40, 300, 300, 1, 64, 255, 64);
            Probe("JoinProbeBack", sp.X, sp.Y, sp.Z - 40, 300, 300, 1, 64, 64, 255);
            Log.Info($"PlaceLoader: DEBUG join probe slabs added around {sp}");
        }

                                                                                                 
                                                        
        if (Protocol.DebugFlags.On("RYZON_DEBUG_ONEPART"))
        {
            int before = world.ReplicatedInstances.Count;
            world.ReplicatedInstances.RemoveAll(i =>
                !(i.Props.TryGetValue("Name", out var n) && n is string s && s == "Base"));
            foreach (var inst in world.ReplicatedInstances)
            {
                Log.Info($"PlaceLoader: DEBUG part {inst.ClassName} id=0x{inst.Id:x} parent=0x{inst.ParentId:x} props={inst.Props.Count}");
                foreach (var kv in inst.Props.OrderBy(k => k.Key, StringComparer.Ordinal))
                    Log.Info($"PlaceLoader: DEBUG   {kv.Key} = {kv.Value} ({kv.Value?.GetType().Name})");
            }
            Log.Info($"PlaceLoader: DEBUG kept only the Base part ({before} -> {world.ReplicatedInstances.Count})");
        }

        Phase("spawn+terrain");
        FrameForDefaultCamera(world);
        Phase("camera");
        MoveScriptsToJoinData(world);
        Phase("joindata");
        PlayerScriptsBuilder.Populate(world);
        Phase("playerscripts");
        Log.Info($"PlaceLoader: phases{phases}");
        Log.Info($"PlaceLoader: loaded {world.ReplicatedInstances.Count} instances ({world.ScriptSources.Count} script sources, " +
                 $"{world.JoinDataInstances.Count} join-data instances, {world.ServerScripts.Count} server Scripts) " +
                 $"from {Path.GetFileName(placeFile)} in {sw.ElapsedMilliseconds}ms (spawn={world.SpawnPoint})");
        if (_hidden is { Count: > 0 })
        {
            Log.Info("PlaceLoader: not sent to clients (class: roots/instances): " +
                     string.Join(", ", _hidden.OrderByDescending(kv => kv.Value.Hidden).Select(kv => $"{kv.Key}: {kv.Value.Roots}/{kv.Value.Hidden}")));
            _hidden = null;
        }
        return world;
    }

    static Vec3Val ComputeFallbackSpawn(PlaceWorld world)
    {
                                                                                          
        var parts = new List<(CFrameVal Cf, Vec3Val Size, float Area)>();
        foreach (var inst in world.ReplicatedInstances)
        {
            if (!IsBasePart(inst.ClassName)) continue;
            if (inst.Props.TryGetValue("CanCollide", out var cc) && cc is bool ccb && !ccb) continue;
            if (inst.Props.TryGetValue("CFrame", out var cfo) && cfo is CFrameVal cf &&
                inst.Props.TryGetValue("size", out var szo) && szo is Vec3Val v)
            {
                parts.Add((cf, v, v.X * v.Z));
            }
        }
        if (parts.Count == 0) return new Vec3Val(0f, 6f, 0f);

                                                                       
        var ground = parts.OrderByDescending(p => p.Area).First();
        float groundTop = ground.Cf.Y + ground.Size.Y * 0.5f;

                                                                                                      
                                                                           
        var probes = new (float X, float Z)[]
        {
            (30f, -10f),
            (0f, 0f),
            (ground.Cf.X, ground.Cf.Z),
            (ground.Cf.X + 40f, ground.Cf.Z),
            (ground.Cf.X - 40f, ground.Cf.Z),
            (ground.Cf.X, ground.Cf.Z + 40f),
            (ground.Cf.X, ground.Cf.Z - 40f),
            (0f, 40f),
            (40f, 0f),
            (-40f, 0f),
            (0f, -40f),
        };

        Vec3Val best = new(ground.Cf.X, groundTop + 4f, ground.Cf.Z);
        float bestHeightAboveGround = float.MaxValue;

        foreach (var (px, pz) in probes)
        {
            if (MathF.Abs(px - ground.Cf.X) > ground.Size.X * 0.45f ||
                MathF.Abs(pz - ground.Cf.Z) > ground.Size.Z * 0.45f)
                continue;

            float topY = groundTop;
            foreach (var (cf, v, _) in parts)
            {
                if (MathF.Abs(cf.X - px) <= v.X * 0.5f + 2f && MathF.Abs(cf.Z - pz) <= v.Z * 0.5f + 2f)
                    topY = MathF.Max(topY, cf.Y + v.Y * 0.5f);
            }
            float delta = topY - groundTop;
            if (delta < bestHeightAboveGround)
            {
                bestHeightAboveGround = delta;
                best = new Vec3Val(px, topY + 4f, pz);
                if (delta <= 8f) break;                             
            }
        }
        return best;
    }

    static void CollectTree(
        PlaceWorld world,
        WorldInstance node,
        uint parentId,
        Dictionary<string, uint> refMap,
        List<(WorldInstance, string, string)> pendingRefs,
        List<(Vec3Val Pos, bool Enabled)> spawns)
    {
                                                                                                         
        if (!SupportedWorldClasses.Contains(node.ClassName)) { NoteHidden(node); CollectServerOnly(world, node, parentId, refMap, pendingRefs); return; }

                                                                                                           
        if (node.ClassName == "ManualWeld") node.ClassName = "Weld";
        else if (node.ClassName == "Hat") node.ClassName = "Accessory";                                                   

        node.Id = world.AllocId();
        node.ParentId = parentId;
        if (!string.IsNullOrEmpty(node.Referent)) refMap[node.Referent] = node.Id;

                                                                    
        NormalizeProperties(node, pendingRefs);

                                                                                                         
        if (node.ClassName == "Script")
        {
            world.ServerScripts.Add(node);
            foreach (var child in node.Children)
                CollectServerOnly(world, child, node.Id, refMap, pendingRefs);
            return;
        }

                                                                                
        if (node.ClassName == "RemoteEvent" && node.Props.TryGetValue("Name", out var reName) && reName is string res)
            world.RemoteEventsById[node.Id] = res;
        else if (node.ClassName == "RemoteFunction" && node.Props.TryGetValue("Name", out var rfName) && rfName is string rfs)
            world.RemoteFunctionsById[node.Id] = rfs;

                                                                                                              
        if (node.ClassName is "LocalScript" or "ModuleScript")
            CompileClientScript(world, node);

        if (node.ClassName == "SpawnLocation" && node.Props.TryGetValue("CFrame", out var cfObj) && cfObj is CFrameVal cf)
        {
            float halfH = node.Props.TryGetValue("size", out var szObj) && szObj is Vec3Val sz ? sz.Y * 0.5f : 0.5f;
            bool enabled = !node.Props.TryGetValue("Enabled", out var enObj) || enObj is not bool en || en;
            spawns.Add((new Vec3Val(cf.X, cf.Y + halfH + 3.5f, cf.Z), enabled));
        }

        world.ReplicatedInstances.Add(node);

        int directChildren = 0;
        foreach (var child in node.Children)
        {
            if (!SupportedWorldClasses.Contains(child.ClassName)) { NoteHidden(child); CollectServerOnly(world, child, node.Id, refMap, pendingRefs); continue; }
                                                                                                                
            if (child.ClassName != "Script") directChildren++;
            CollectTree(world, child, node.Id, refMap, pendingRefs, spawns);
        }
        if (directChildren > 0) node.Props["numExpectedDirectChildren"] = directChildren;
    }

                                                                                                                       
    [ThreadStatic] static Dictionary<string, (int Roots, int Hidden)>? _hidden;

    static int SubtreeSize(WorldInstance n) { int s = 1; foreach (var c in n.Children) s += SubtreeSize(c); return s; }

    static void NoteHidden(WorldInstance node)
    {
        _hidden ??= new(StringComparer.Ordinal);
        var (roots, hidden) = _hidden.GetValueOrDefault(node.ClassName);
        _hidden[node.ClassName] = (roots + 1, hidden + SubtreeSize(node));
    }

    // Client-side containers: a ModuleScript under one of these is meant to run on a client once a script clones
    // the container somewhere replicated (a GUI given to PlayerGui, a Tool given to a Backpack).
    static bool IsClientContainer(string className) => className is "LocalScript" or "ScreenGui" or "BillboardGui"
        or "SurfaceGui" or "Tool" or "HopperBin" or "StarterGear" or "PlayerGui";

    static void CollectServerOnly(PlaceWorld world, WorldInstance node, uint parentId,
        Dictionary<string, uint> refMap, List<(WorldInstance, string, string)> pendingRefs, bool clientSide = false)
    {
        if (node.ClassName == "ManualWeld") node.ClassName = "Weld";
        else if (node.ClassName == "Hat") node.ClassName = "Accessory";                                                   
        node.Id = world.AllocId();
        node.ParentId = parentId;
        if (!string.IsNullOrEmpty(node.Referent)) refMap[node.Referent] = node.Id;
        NormalizeProperties(node, pendingRefs);
        world.ServerOnlyInstances.Add(node);
        // A LocalScript kept in ServerStorage (or a ModuleScript inside a GUI or Tool there) reaches clients when a
        // game script clones it into PlayerGui or a Backpack. The client finds a script's body by the 16-byte
        // bytecode key in Source, among the sources it got in the join data; a key it never got kicks it with
        // "There was a problem receiving data" (260). So compile these now and send their bytecode with the
        // join data. Other server-only ModuleScripts stay off the wire: they are the game's server code.
        if (node.ClassName == "LocalScript" || (node.ClassName == "ModuleScript" && clientSide))
            CompileClientScript(world, node);
        bool childrenClientSide = clientSide || IsClientContainer(node.ClassName);
        foreach (var child in node.Children)
            CollectServerOnly(world, child, node.Id, refMap, pendingRefs, childrenClientSide);
    }

    static void NormalizeProperties(WorldInstance inst, List<(WorldInstance, string, string)> pendingRefs)
    {
                                                          
        if (inst.Props.TryGetValue("BrickColor", out var bcObj) && bcObj is int bc && !inst.Props.ContainsKey("Color3uint8"))
        {
            var (r, g, b) = BrickColors.ToRgb(bc);
            inst.Props["Color3uint8"] = new Color3u8Val(r, g, b);
        }
                                      
        if (inst.Props.TryGetValue("FormFactor", out var ff) && !inst.Props.ContainsKey("formFactorRaw"))
            inst.Props["formFactorRaw"] = ff;
                                                     
        if (inst.ClassName is "Decal" or "Texture")
        {
            if (inst.Props.TryGetValue("Texture", out var tex) && tex is string ts && !string.IsNullOrEmpty(ts))
                inst.Props["TextureContent"] = RewriteUrl(ts);
        }
                                         
        if (inst.ClassName == "Sound")
        {
            if (inst.Props.TryGetValue("SoundId", out var sid) && sid is string ss && !string.IsNullOrEmpty(ss))
                inst.Props["AudioContent"] = RewriteUrl(ss);
        }
                                            
        if (inst.ClassName == "Tool")
        {
            if (inst.Props.TryGetValue("TextureId", out var tid) && tid is string ts && !string.IsNullOrEmpty(ts))
                inst.Props["TextureContent"] = RewriteUrl(ts);
        }
        // Content-only saves (newer Studio): fill the ContentId names the 0.742 client reads.
        foreach (var (content, legacyName) in new[] { ("MeshContent", "MeshId"), ("AnimationContent", "AnimationId"), ("ImageContent", "Image") })
            if (inst.Props.GetValueOrDefault(content) is string { Length: > 0 } cu && !(inst.Props.GetValueOrDefault(legacyName) is string { Length: > 0 }))
                inst.Props[legacyName] = cu;
        string? textureName = inst.ClassName switch
        {
            "MeshPart" => "TextureID",
            "SpecialMesh" or "FileMesh" => "TextureId",
            "ParticleEmitter" or "Beam" or "Trail" => "Texture",
            _ => null,
        };
        if (textureName is not null && inst.Props.GetValueOrDefault("TextureContent") is string { Length: > 0 } tc
            && !(inst.Props.GetValueOrDefault(textureName) is string { Length: > 0 }))
            inst.Props[textureName] = tc;
        foreach (var (content, legacyName) in new[] { ("HoverImageContent", "HoverImage"), ("PressedImageContent", "PressedImage") })
            if (inst.Props.GetValueOrDefault(content) is string { Length: > 0 } iu && !(inst.Props.GetValueOrDefault(legacyName) is string { Length: > 0 }))
                inst.Props[legacyName] = iu;
        foreach (var ck in new[]
        {
            "SkyboxBk", "SkyboxDn", "SkyboxFt", "SkyboxLf", "SkyboxRt", "SkyboxUp",
            "SunTextureId", "MoonTextureId", "MeshId", "TextureId", "TextureID", "AssetId",
            "ShirtTemplate", "PantsTemplate", "Graphic", "AnimationId", "Image", "HoverImage", "PressedImage",
            "ColorMap", "NormalMap", "RoughnessMap", "MetalnessMap", "TexturePack", "Texture"
        })
        {
            if (inst.Props.TryGetValue(ck, out var cv) && cv is string cs && !string.IsNullOrEmpty(cs))
                inst.Props[ck] = RewriteUrl(cs);
        }
                                         
        // 0.742 replicates these instead of the saved names (Full-API-Dump: CornerRadius and RenderFidelity are NotReplicated).
        if (inst.ClassName == "UICorner" && inst.Props.TryGetValue("CornerRadius", out var corner) && corner is not null)
            foreach (var key in new[] { "TopLeftRadius", "TopRightRadius", "BottomLeftRadius", "BottomRightRadius" })
                if (!inst.Props.ContainsKey(key)) inst.Props[key] = corner;
        if (inst.ClassName == "MeshPart" && inst.Props.TryGetValue("RenderFidelity", out var fidelity) && fidelity is not null && !inst.Props.ContainsKey("RenderFidelityReplicate"))
            inst.Props["RenderFidelityReplicate"] = fidelity;

        if (inst.ClassName == "Humanoid" && inst.Props.TryGetValue("Health", out var hp) && !inst.Props.ContainsKey("Health_XML"))
            inst.Props["Health_XML"] = hp;

                                      
        foreach (var kv in inst.Props.ToList())
        {
            if (kv.Value is PendingRef pr)
            {
                inst.Props.Remove(kv.Key);
                if (!string.IsNullOrEmpty(pr.Referent) && pr.Referent != "null")
                    pendingRefs.Add((inst, kv.Key, pr.Referent));
            }
        }
    }

    internal static string RewriteUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return "";
                                                                                                               
        int idx = url.IndexOf("id=", StringComparison.OrdinalIgnoreCase);
        if (idx >= 0 && url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
        {
            int start = idx + 3;
            int end = start;
            while (end < url.Length && char.IsDigit(url[end])) end++;
            if (end > start) return "rbxassetid://" + url[start..end];
        }
        return url;
    }

    internal static WorldInstance ParseItem(XElement el)
    {
        var inst = new WorldInstance
        {
            ClassName = (string?)el.Attribute("class") ?? "",
            Referent = (string?)el.Attribute("referent") ?? ""
        };
        var propsEl = el.Element("Properties");
        if (propsEl is not null)
        {
            foreach (var p in propsEl.Elements())
            {
                string tag = p.Name.LocalName;
                string name = (string?)p.Attribute("name") ?? "";
                if (string.IsNullOrEmpty(name)) continue;

                switch (tag)
                {
                    case "ProtectedString":
                                                                                                                    
                        inst.Props[name] = p.Value;
                        break;
                    case "BinaryString" when name == "AttributesSerialize":
                        if (p.Value.Trim().Length > 0) inst.Props["AttributesSerialize"] = p.Value.Trim();
                        break;
                    case "BinaryString" when name == "MaterialColors":
                        if (p.Value.Trim().Length > 0)
                            try { inst.Props[name] = Convert.FromBase64String(p.Value.Trim()); }
                            catch (FormatException) { }
                        break;
                    case "BinaryString" when name == "Tags":
                        if (p.Value.Trim().Length > 0)
                            try { inst.Props["SavedTags"] = Encoding.UTF8.GetString(Convert.FromBase64String(p.Value.Trim())); }
                            catch (FormatException) { }
                        break;
                    case "bool":
                        inst.Props[name] = string.Equals(p.Value.Trim(), "true", StringComparison.OrdinalIgnoreCase);
                        break;
                    case "int":
                    case "token":
                        if (int.TryParse(p.Value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int iv))
                            inst.Props[name] = iv;
                        break;
                    case "int64":
                        if (long.TryParse(p.Value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long lv))
                            inst.Props[name] = lv;
                        break;
                    case "float":
                        if (float.TryParse(p.Value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float fv))
                            inst.Props[name] = fv;
                        break;
                    case "double":
                        if (double.TryParse(p.Value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double dv))
                            inst.Props[name] = dv;
                        break;
                    case "string":
                        inst.Props[name] = p.Value;
                        break;
                    case "Ref":
                        inst.Props[name] = new PendingRef(p.Value.Trim());
                        break;
                    case "Font":
                                                                                                                    
                        if (name == "FontFace" && p.Element("Family")?.Element("url")?.Value is { Length: > 0 } family)
                            inst.Props["SavedFont"] = $"{family.Trim()}|{p.Element("Weight")?.Value.Trim()}|{p.Element("Style")?.Value.Trim()}";
                        break;
                    case "Color3uint8":
                        if (uint.TryParse(p.Value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out uint cu))
                            inst.Props[name] = new Color3u8Val((byte)((cu >> 16) & 0xFF), (byte)((cu >> 8) & 0xFF), (byte)(cu & 0xFF));
                        break;
                    case "Color3":
                        inst.Props[name] = ParseColor3(p);
                        break;
                    case "Vector2":
                        inst.Props[name] = new Vec2Val(F(p, "X"), F(p, "Y"));
                        break;
                    case "Vector3":
                        inst.Props[name] = new Vec3Val(F(p, "X"), F(p, "Y"), F(p, "Z"));
                        break;
                    case "UDim":
                        inst.Props[name] = new UDimVal(F(p, "S"), I(p, "O"));
                        break;
                    case "UDim2":
                        inst.Props[name] = new UDim2Val(F(p, "XS"), I(p, "XO"), F(p, "YS"), I(p, "YO"));
                        break;
                    case "NumberRange":
                    {
                        var parts = p.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                        if (parts.Length >= 2 &&
                            float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float rmin) &&
                            float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float rmax))
                            inst.Props[name] = new NumberRangeVal(rmin, rmax);
                        break;
                    }
                    case "Rect2D":
                    {
                        var minEl = p.Element("min");
                        var maxEl = p.Element("max");
                        if (minEl is not null && maxEl is not null)
                            inst.Props[name] = new Rect2DVal(F(minEl, "X"), F(minEl, "Y"), F(maxEl, "X"), F(maxEl, "Y"));
                        break;
                    }
                    case "CoordinateFrame":
                        inst.Props[name] = new CFrameVal(
                            F(p, "X"), F(p, "Y"), F(p, "Z"),
                            F(p, "R00", 1), F(p, "R01"), F(p, "R02"),
                            F(p, "R10"), F(p, "R11", 1), F(p, "R12"),
                            F(p, "R20"), F(p, "R21"), F(p, "R22", 1));
                        break;
                    case "Content":
                    {
                        var url = p.Element("url")?.Value.Trim() ?? "";
                        inst.Props[name] = url;
                        // Newer Studio saves MeshContent / TextureContent / AnimationContent / ImageContent only; the 0.742
                        // client knows them by their ContentId names (as BinaryPlaceReader maps them). Without this every
                        // MeshPart of an XML place reached clients with no mesh.
                        string? legacy = (inst.ClassName, name) switch
                        {
                            (_, "AnimationContent") => "AnimationId",
                            (_, "MeshContent") => "MeshId",
                            ("MeshPart", "TextureContent") => "TextureID",
                            (_, "ImageContent") => "Image",
                            _ => null,
                        };
                        if (legacy is not null && url.Length > 0 && !(inst.Props.GetValueOrDefault(legacy) is string { Length: > 0 }))
                            inst.Props[legacy] = url;
                        break;
                    }
                }
            }
        }
        foreach (var childEl in el.Elements("Item"))
            inst.Children.Add(ParseItem(childEl));
        return inst;
    }

                                                                                                                      
                                                                                                                
                                                                     
    static void CarryClientScripts(List<WorldInstance> topItems)
    {
        var workspace = topItems.FirstOrDefault(i => i.ClassName == "Workspace");
        var scripts = topItems.FirstOrDefault(i => i.ClassName == "StarterPlayer")?.Children
            .FirstOrDefault(i => i.ClassName == "StarterPlayerScripts");
        if (workspace is null || scripts is null) return;
        static string Name(WorldInstance i) => i.Props.GetValueOrDefault("Name") as string ?? i.ClassName;
        static string Quote(string s) => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", " ").Replace("\r", " ") + "\"";
        var carried = new List<WorldInstance>();
        void Walk(WorldInstance node, string path)
        {
            foreach (var child in node.Children)
            {
                if (child.ClassName == "Script" && child.Props.GetValueOrDefault("RunContext") is int context && context == 2 &&
                    child.Props.GetValueOrDefault("Disabled") is not true && child.Props.GetValueOrDefault("Source") is string source && source.Length > 0)
                {
                    var copy = new WorldInstance { ClassName = "LocalScript", Referent = "" };
                    copy.Props["Name"] = "RunContext_" + (carried.Count + 1);
                    copy.Props["Source"] = "local script={Name=" + Quote(Name(child)) + ",Parent=" + path + "}; " + source;
                    carried.Add(copy);
                }
                Walk(child, path + ":WaitForChild(" + Quote(Name(child)) + ")");
            }
        }
        Walk(workspace, "game:GetService(\"Workspace\")");
        scripts.Children.AddRange(carried);
    }

    // Older places save VelocitySpread instead of SpreadAngle, and the sequence properties of
    // particle emitters cannot be replicated, so a client script applies them.
    static void CarryParticles(List<WorldInstance> topItems)
    {
        int looks = 0;
        void Walk(WorldInstance node)
        {
            foreach (var child in node.Children)
            {
                Walk(child);
                if (child.ClassName is "Fire" or "Smoke")
                    foreach (var (name, value) in Protocol.Effects.Props(child))
                        child.Props[name] = value;
                if (child.ClassName != "ParticleEmitter") continue;
                if (!child.Props.ContainsKey("SpreadAngle") && child.Props.GetValueOrDefault("VelocitySpread") is float spread)
                    child.Props["SpreadAngle"] = new Vec2Val(spread, spread);
                // Each emitter carries its own settings: many emitters share a name but not a look.
                var look = Protocol.Effects.Look(child);
                if (look.Length == 0) continue;
                var value2 = new WorldInstance { ClassName = "StringValue", Referent = "" };
                value2.Props["Name"] = Protocol.Effects.LookName;
                value2.Props["Value"] = look;
                child.Children.Add(value2);
                looks++;
            }
        }
        foreach (var item in topItems) Walk(item);
        if (looks > 0) Log.Info($"PlaceLoader: {looks} particle emitters carry their own settings");
    }

    static float F(XElement parent, string childName, float def = 0f)
    {
        var c = parent.Element(childName);
        if (c is null) return def;
        var text = c.Value.Trim();
        if (text == "INF") return float.PositiveInfinity;
        if (text == "-INF") return float.NegativeInfinity;
        return float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : def;
    }

    static int I(XElement parent, string childName, int def = 0)
    {
        var c = parent.Element(childName);
        if (c is null) return def;
        return int.TryParse(c.Value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : def;
    }

    static Color3Val ParseColor3(XElement p)
    {
        if (p.Element("R") is not null)
            return new Color3Val(F(p, "R"), F(p, "G"), F(p, "B"));
        if (uint.TryParse(p.Value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out uint packed))
            return new Color3Val(((packed >> 16) & 0xFF) / 255f, ((packed >> 8) & 0xFF) / 255f, (packed & 0xFF) / 255f);
        return new Color3Val(0, 0, 0);
    }

                 
                                                                                                           
                                                                                                                     
                                                                                                 
                                                                                                    
                  
    static void CompileClientScript(PlaceWorld world, WorldInstance inst)
    {
        string name = inst.Props.GetValueOrDefault("Name") as string ?? inst.ClassName;
        if (!inst.Props.TryGetValue("Source", out var sourceObj) || sourceObj is not string source || source.Length == 0)
        {
            Log.Warn($"PlaceLoader: {inst.ClassName} '{name}' has no Source; sent without a body");
            inst.Props["Source"] = new byte[16];
            return;
        }

        inst.Props["ServerSource"] = source;                                                                                  
        var compiled = LuauCompiler.Compile(name, Encoding.UTF8.GetBytes(source));
        if (compiled is null)
        {
            Log.Warn($"PlaceLoader: {inst.ClassName} '{name}' did not compile; sent without a body");
            inst.Props["Source"] = new byte[16];
            return;
        }

        var key = Crypto.Blake2b(compiled, 16);
        if (!world.ScriptSources.Any(e => e.Key.AsSpan().SequenceEqual(key)))
            world.ScriptSources.Add(new ScriptSourceEntry(key, PlayerScriptsBuilder.BytecodeEntryType, compiled));
        inst.Props["Source"] = key;
        if (!inst.Props.TryGetValue("ScriptGuid", out var guidObj) || guidObj is not string gs || string.IsNullOrEmpty(gs))
            inst.Props["ScriptGuid"] = "{" + Guid.NewGuid().ToString().ToUpperInvariant() + "}";
                                                                                                                    
        inst.Props.Remove("isPlayerScript");
    }

                 
                                                                                                                     
                                                                                                                    
                                                                                                                    
                                                                                                   
                  
    static void MoveScriptsToJoinData(PlaceWorld world)
    {
        var scriptIds = world.ReplicatedInstances
            .Where(i => i.ClassName is "LocalScript" or "ModuleScript")
            .Select(i => i.Id)
            .ToHashSet();
        if (scriptIds.Count == 0) return;

        var byId = world.ReplicatedInstances.ToDictionary(i => i.Id);
        var serviceIds = world.ServiceIds.Values.ToHashSet();
        var joinIds = new HashSet<uint>();
        foreach (uint scriptId in scriptIds)
        {
            if (!byId.TryGetValue(scriptId, out var cur)) continue;
            while (cur is not null && !serviceIds.Contains(cur.Id))
            {
                joinIds.Add(cur.Id);
                cur = byId.GetValueOrDefault(cur.ParentId);
            }
        }

                                                                                                                       
                                                                                                             
        var inScript = new HashSet<uint>(scriptIds);
        foreach (var inst in world.ReplicatedInstances)
            if (inScript.Contains(inst.ParentId) && !IsBasePart(inst.ClassName))
            {
                inScript.Add(inst.Id);
                joinIds.Add(inst.Id);
            }

                                                                                                                        
                                                                                 
        var shared = new[] { "SoundService", "ReplicatedStorage", "ReplicatedFirst", "Lighting" }
            .Where(world.ServiceIds.ContainsKey).Select(name => world.ServiceIds[name]).ToHashSet();
        foreach (var inst in world.ReplicatedInstances)
            if (shared.Contains(inst.ParentId) && inst.ClassName != "Model" && !IsBasePart(inst.ClassName))
            {
                shared.Add(inst.Id);
                joinIds.Add(inst.Id);
            }

        foreach (var inst in world.ReplicatedInstances)
            if (joinIds.Contains(inst.Id)) world.JoinDataInstances.Add(inst);
        world.ReplicatedInstances.RemoveAll(i => joinIds.Contains(i.Id));
        Log.Info($"PlaceLoader: {scriptIds.Count} client scripts and {joinIds.Count - scriptIds.Count} containers move " +
                 "into the join data so their bytecode is bound");
    }

    static void AddFallbackBaseplate(PlaceWorld world)
    {
        var basePart = new WorldInstance
        {
            Id = world.AllocId(),
            ClassName = "Part",
            ParentId = world.ServiceIds["Workspace"]
        };
        basePart.Props["Name"] = "Baseplate";
        basePart.Props["Anchored"] = true;
        basePart.Props["CanCollide"] = true;
        basePart.Props["size"] = new Vec3Val(512, 2, 512);
        basePart.Props["CFrame"] = new CFrameVal(0, -1, 0);
        basePart.Props["Color3uint8"] = new Color3u8Val(99, 95, 98);
        basePart.Props["Material"] = 256;
        world.ReplicatedInstances.Add(basePart);
        world.SpawnPoint = new Vec3Val(0, 6, 0);
    }

    static bool IsBinaryPlace(string path)
    {
        using var stream = File.OpenRead(path);
        Span<byte> header = stackalloc byte[8];
        int read = stream.Read(header);
        return read == header.Length && header.SequenceEqual("<roblox!"u8);
    }
}
