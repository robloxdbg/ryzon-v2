using RyzonRCC.World;

namespace RyzonRCC.Protocol;

                                                                                                                   
                                                                                                                 
public static class R15Look
{
    public static readonly string[] BodyParts =
    [
        "UpperTorso", "LowerTorso", "LeftUpperArm", "LeftLowerArm", "LeftHand", "RightUpperArm", "RightLowerArm", "RightHand",
        "LeftUpperLeg", "LeftLowerLeg", "LeftFoot", "RightUpperLeg", "RightLowerLeg", "RightFoot",
    ];

    static string? Name(WorldInstance x) => x.Props.GetValueOrDefault("Name") as string;
    static bool IsPart(WorldInstance x) => x.ClassName is "Part" or "MeshPart";

    static IEnumerable<WorldInstance> All(WorldInstance x)
    {
        yield return x;
        foreach (var c in x.Children)
            foreach (var d in All(c)) yield return d;
    }

    static WorldInstance Copy(WorldInstance x)
    {
        var copy = new WorldInstance { Id = x.Id, ClassName = x.ClassName, ParentId = x.ParentId, Referent = x.Referent };
        foreach (var (k, v) in x.Props) copy.Props[k] = v;
        foreach (var c in x.Children) copy.Children.Add(Copy(c));
        return copy;
    }

                                                                                                                 
                                                                                                                    
    static WorldInstance Borrow(WorldInstance x)
    {
        var copy = new WorldInstance { Id = x.Id, ClassName = x.ClassName, ParentId = x.ParentId };
        foreach (var (k, v) in x.Props) copy.Props[k] = v;
        foreach (var c in x.Children) copy.Children.Add(Borrow(c));
        return copy;
    }

    static Vec3Val? Original(WorldInstance x, string name) =>
        x.Children.FirstOrDefault(c => c.ClassName == "Vector3Value" && Name(c) == name)?.Props.GetValueOrDefault("Value") as Vec3Val;

                                                                                                                          
    // meshType is BodyScaling.TypeOf of whatever is being sized.
    public static Vec3Val Factor(Appearance look, string? part, int meshType = 0)
    {
        if (part == "HumanoidRootPart") return new Vec3Val(1, 1, 1);
        var worn = part == "Head" ? new Vec3Val(look.HeadScale, look.HeadScale, look.HeadScale)
            : new Vec3Val(look.WidthScale, look.HeightScale, look.DepthScale);
        return Times(worn, BodyScaling.Factor(part, meshType, look.BodyTypeScale, look.ProportionScale));
    }

    static Vec3Val Times(Vec3Val a, Vec3Val b) => new(a.X * b.X, a.Y * b.Y, a.Z * b.Z);

    static void Wear(WorldInstance part, WorldInstance source, bool layered)
    {
        var mesh = (source.Props.GetValueOrDefault("MeshId") ?? source.Props.GetValueOrDefault("MeshID") ?? source.Props.GetValueOrDefault("MeshContent")) as string;
        if (string.IsNullOrEmpty(mesh) || source.Props.GetValueOrDefault("size") is not Vec3Val size) return;
        part.Props["MeshId"] = Appearance.Normalise(mesh);
        part.Props.Remove("MeshContent");
        part.Props["size"] = size;
        part.Props["InitialSize"] = source.Props.GetValueOrDefault("InitialSize") as Vec3Val ?? size;
        if ((source.Props.GetValueOrDefault("TextureID") ?? source.Props.GetValueOrDefault("TextureContent")) is string texture && texture.Length > 0)
            part.Props["TextureID"] = Appearance.Normalise(texture);
        else part.Props.Remove("TextureID");
        part.Children.RemoveAll(c => c.ClassName == "Vector3Value" && Name(c) == "OriginalSize");
        part.Children.AddRange(source.Children.Where(c => c.ClassName == "Vector3Value" && Name(c) == "OriginalSize").Select(Borrow));
        part.Children.RemoveAll(c => c.ClassName == "StringValue" && Name(c) == "AvatarPartScaleType");
        part.Children.AddRange(source.Children.Where(c => c.ClassName == "StringValue" && Name(c) == "AvatarPartScaleType").Select(Borrow));
        foreach (var attachment in source.Children.Where(c => c.ClassName == "Attachment"))
        {
            part.Children.RemoveAll(c => c.ClassName == "Attachment" && Name(c) == Name(attachment));
            part.Children.Add(Borrow(attachment));
        }
        part.Children.AddRange(source.Children.Where(c => c.ClassName == "SurfaceAppearance").Select(Borrow));
        part.Children.RemoveAll(c => c.ClassName == "WrapTarget");
        if (!layered) return;
        if (source.Props.GetValueOrDefault("HasSkinnedMesh") is { } skinned) part.Props["HasSkinnedMesh"] = skinned;
        foreach (var cage in source.Children.Where(c => c.ClassName == "WrapTarget").Select(Borrow))
        {
            if (cage.Props.GetValueOrDefault("CageMeshId") is string url && url.Length > 0)
                cage.Props["CageMeshId"] = cage.Props["CageMeshContent"] = Appearance.Normalise(url);
            part.Children.Add(cage);
        }
    }

    public static WorldInstance Dress(WorldInstance template, Appearance look)
    {
        var rig = Copy(template);
        var parts = All(rig).Where(IsPart).Where(p => Name(p) is not null).GroupBy(p => Name(p)!).ToDictionary(g => g.Key, g => g.First());
        foreach (var (name, source) in look.Body)
        {
            if (!parts.TryGetValue(name, out var part)) continue;
            if (name == "Head" && part.ClassName == "Part")
            {
                part.ClassName = "MeshPart";
                part.Props.Remove("shape");
                part.Props.Remove("formFactorRaw");
            }
            if (part.ClassName != "MeshPart") continue;
            Wear(part, source, look.Layered);
                                                                                      
            if (name == "Head") part.Children.RemoveAll(c => c.ClassName is "Decal" or "SpecialMesh");
        }

        if (look.HeadMesh is { } worn && parts.TryGetValue("Head", out var plain) && plain.ClassName == "Part")
        {
            plain.Children.RemoveAll(c => c.ClassName == "SpecialMesh");
            var mesh = Borrow(worn);
            mesh.Props["Name"] = "Mesh";
            foreach (var key in new[] { "MeshId", "TextureId" })
                if (mesh.Props.GetValueOrDefault(key) is string url && url.Length > 0) mesh.Props[key] = Appearance.Normalise(url);
            plain.Children.Add(mesh);
        }

        foreach (var (name, part) in parts)
        {
            if (part.Props.GetValueOrDefault("size") is not Vec3Val size) continue;
            var factor = Factor(look, name, BodyScaling.TypeOf(part));
            part.Props["size"] = Times(Original(part, "OriginalSize") ?? size, factor);
            foreach (var a in part.Children.Where(c => c.ClassName == "Attachment"))
            {
                if (a.Props.GetValueOrDefault("CFrame") is not CFrameVal at) continue;
                var p = Times(Original(a, "OriginalPosition") ?? new Vec3Val(at.X, at.Y, at.Z), factor);
                a.Props["CFrame"] = at with { X = p.X, Y = p.Y, Z = p.Z };
            }
        }

                                                                                     
        var byReferent = All(rig).Where(i => !string.IsNullOrEmpty(i.Referent)).GroupBy(i => i.Referent).ToDictionary(g => g.Key, g => g.First());
        var joints = new List<(WorldInstance Motor, WorldInstance From, WorldInstance To)>();
        foreach (var owner in parts.Values)
            foreach (var motor in owner.Children.Where(c => c.ClassName == "Motor6D"))
            {
                if (motor.Props.GetValueOrDefault("Part0") is not PendingRef zero || !byReferent.TryGetValue(zero.Referent, out var from)) continue;
                var to = motor.Props.GetValueOrDefault("Part1") is PendingRef one && byReferent.TryGetValue(one.Referent, out var other) ? other : owner;
                CFrameVal? At(WorldInstance part) => part.Children.FirstOrDefault(c => c.ClassName == "Attachment" && Name(c) == Name(motor) + "RigAttachment")?.Props.GetValueOrDefault("CFrame") as CFrameVal;
                if (At(from) is { } c0) motor.Props["C0"] = c0;
                if (At(to) is { } c1) motor.Props["C1"] = c1;
                joints.Add((motor, from, to));
            }
        if (!parts.TryGetValue("HumanoidRootPart", out var root) || root.Props.GetValueOrDefault("CFrame") is not CFrameVal) return rig;
        var placed = new HashSet<WorldInstance> { root };
        for (bool moved = true; moved;)
        {
            moved = false;
            foreach (var (motor, from, to) in joints)
            {
                if (!placed.Contains(from) || placed.Contains(to) || from.Props.GetValueOrDefault("CFrame") is not CFrameVal at
                    || motor.Props.GetValueOrDefault("C0") is not CFrameVal c0 || motor.Props.GetValueOrDefault("C1") is not CFrameVal c1) continue;
                to.Props["CFrame"] = R15Rig.Mul(R15Rig.Mul(at, c0), R15Rig.Inverse(c1));
                placed.Add(to);
                moved = true;
            }
        }
        var feet = parts.Values.Where(p => Name(p) is "LeftFoot" or "RightFoot" && placed.Contains(p))
            .Select(p => ((CFrameVal)p.Props["CFrame"]).Y - ((Vec3Val)p.Props["size"]).Y / 2).ToList();
        if (feet.Count > 0 && root.Props.GetValueOrDefault("size") is Vec3Val rootSize)
            foreach (var humanoid in All(rig).Where(i => i.ClassName == "Humanoid"))
                humanoid.Props["HipHeight"] = Math.Max(0.1f, ((CFrameVal)root.Props["CFrame"]).Y - rootSize.Y / 2 - feet.Min());
        return rig;
    }
}
