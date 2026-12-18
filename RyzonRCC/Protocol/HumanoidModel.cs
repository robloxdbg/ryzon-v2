using RyzonRCC.World;

namespace RyzonRCC.Protocol;

// A whole character model for an Appearance, as Players:CreateHumanoidModelFromDescription builds one: the R15 rig dressed
// by R15Look (or Roblox's R6 rig), body colours, clothing, face, scale values and accessories welded at their attachments.
// Humanoid:ApplyDescription builds one too and copies its look onto the existing character.
public static class HumanoidModel
{
    static string? Name(WorldInstance x) => x.Props.GetValueOrDefault("Name") as string;

    static IEnumerable<WorldInstance> All(WorldInstance x)
    {
        yield return x;
        foreach (var c in x.Children)
            foreach (var d in All(c)) yield return d;
    }

    static WorldInstance Node(string cls, string name, params (string Key, object Value)[] props)
    {
        var x = new WorldInstance { ClassName = cls, Referent = "RYZ" + Guid.NewGuid().ToString("N") };
        x.Props["Name"] = name;
        foreach (var (k, v) in props) x.Props[k] = v;
        return x;
    }

    // Accessories are copied with fresh referents, so two of the same item can't collide with each other or the rig.
    static WorldInstance Fresh(WorldInstance x)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        WorldInstance Copy(WorldInstance s)
        {
            var c = new WorldInstance { ClassName = s.ClassName, Referent = "RYZ" + Guid.NewGuid().ToString("N") };
            if (!string.IsNullOrEmpty(s.Referent)) map[s.Referent] = c.Referent;
            foreach (var (k, v) in s.Props) c.Props[k] = v;
            foreach (var child in s.Children) c.Children.Add(Copy(child));
            return c;
        }
        var root = Copy(x);
        foreach (var n in All(root))
            foreach (var (k, v) in n.Props.ToList())
                if (v is PendingRef pr) { if (map.TryGetValue(pr.Referent, out var to)) n.Props[k] = new PendingRef(to); else n.Props.Remove(k); }
        return root;
    }

    static CFrameVal Rot(float x, float y, float z, float r00, float r01, float r02, float r10, float r11, float r12, float r20, float r21, float r22) =>
        new(x, y, z, r00, r01, r02, r10, r11, r12, r20, r21, r22);

    // Roblox's default R6 character (the parts, joints and attachments the classic rig has had since 2016).
    static WorldInstance R6()
    {
        var model = Node("Model", "Character");
        WorldInstance Part(string name, float sx, float sy, float sz, float y, float x = 0)
        {
            var p = Node("Part", name, ("size", new Vec3Val(sx, sy, sz)), ("CFrame", new CFrameVal(x, y, 0)),
                ("Anchored", false), ("CanCollide", false), ("formFactorRaw", 0), ("BottomSurface", 0), ("TopSurface", 0));
            model.Children.Add(p);
            return p;
        }
        var root = Part("HumanoidRootPart", 2, 2, 1, 3);
        root.Props["Transparency"] = 1f;
        root.Props["CanCollide"] = true;
        var torso = Part("Torso", 2, 2, 1, 3);
        torso.Props["CanCollide"] = true;
        var head = Part("Head", 2, 1, 1, 4.5f);
        head.Props["CanCollide"] = true;
        var larm = Part("Left Arm", 1, 2, 1, 3, -1.5f);
        var rarm = Part("Right Arm", 1, 2, 1, 3, 1.5f);
        var lleg = Part("Left Leg", 1, 2, 1, 1, -0.5f);
        var rleg = Part("Right Leg", 1, 2, 1, 1, 0.5f);
        head.Children.Add(Node("SpecialMesh", "Mesh", ("MeshType", 0), ("Scale", new Vec3Val(1.25f, 1.25f, 1.25f))));
        head.Children.Add(Node("Decal", "face", ("Texture", "rbxasset://textures/face.png"), ("Face", 5)));

        void Attach(WorldInstance part, string name, float x, float y, float z) => part.Children.Add(Node("Attachment", name, ("CFrame", new CFrameVal(x, y, z))));
        Attach(root, "RootAttachment", 0, 0, 0);
        Attach(head, "FaceCenterAttachment", 0, 0, 0); Attach(head, "FaceFrontAttachment", 0, 0, -0.6f);
        Attach(head, "HairAttachment", 0, 0.6f, 0); Attach(head, "HatAttachment", 0, 0.6f, 0);
        Attach(torso, "NeckAttachment", 0, 1, 0); Attach(torso, "BodyFrontAttachment", 0, 0, -0.5f); Attach(torso, "BodyBackAttachment", 0, 0, 0.5f);
        Attach(torso, "LeftCollarAttachment", -1, 1, 0); Attach(torso, "RightCollarAttachment", 1, 1, 0);
        Attach(torso, "WaistFrontAttachment", 0, -1, -0.5f); Attach(torso, "WaistCenterAttachment", 0, -1, 0); Attach(torso, "WaistBackAttachment", 0, -1, 0.5f);
        Attach(larm, "LeftShoulderAttachment", 0, 1, 0); Attach(larm, "LeftGripAttachment", 0, -1, 0);
        Attach(rarm, "RightShoulderAttachment", 0, 1, 0); Attach(rarm, "RightGripAttachment", 0, -1, 0);
        Attach(lleg, "LeftFootAttachment", 0, -1, 0); Attach(rleg, "RightFootAttachment", 0, -1, 0);

        void Joint(WorldInstance owner, string name, WorldInstance p0, WorldInstance p1, CFrameVal c0, CFrameVal c1) =>
            owner.Children.Add(Node("Motor6D", name, ("Part0", new PendingRef(p0.Referent)), ("Part1", new PendingRef(p1.Referent)),
                ("C0", c0), ("C1", c1), ("MaxVelocity", 0.1f)));
        var flat = Rot(0, 0, 0, -1, 0, 0, 0, 0, 1, 0, 1, 0);
        Joint(root, "RootJoint", root, torso, flat, flat);
        Joint(torso, "Neck", torso, head, flat with { Y = 1 }, flat with { Y = -0.5f });
        Joint(torso, "Right Shoulder", torso, rarm, Rot(1, 0.5f, 0, 0, 0, 1, 0, 1, 0, -1, 0, 0), Rot(-0.5f, 0.5f, 0, 0, 0, 1, 0, 1, 0, -1, 0, 0));
        Joint(torso, "Left Shoulder", torso, larm, Rot(-1, 0.5f, 0, 0, 0, -1, 0, 1, 0, 1, 0, 0), Rot(0.5f, 0.5f, 0, 0, 0, -1, 0, 1, 0, 1, 0, 0));
        Joint(torso, "Right Hip", torso, rleg, Rot(1, -1, 0, 0, 0, 1, 0, 1, 0, -1, 0, 0), Rot(0.5f, 1, 0, 0, 0, 1, 0, 1, 0, -1, 0, 0));
        Joint(torso, "Left Hip", torso, lleg, Rot(-1, -1, 0, 0, 0, -1, 0, 1, 0, 1, 0, 0), Rot(-0.5f, 1, 0, 0, 0, -1, 0, 1, 0, 1, 0, 0));
        model.Children.Add(Node("Humanoid", "Humanoid", ("RigType", 0), ("Health_XML", 100f), ("MaxHealth", 100f), ("HipHeight", 0f)));
        model.Props["PrimaryPart"] = new PendingRef(root.Referent);
        return model;
    }

    // Null when an R15 model is wanted and no R15 rig is installed.
    public static WorldInstance? Build(Appearance look, bool r15)
    {
        WorldInstance model;
        if (r15)
        {
            if (R15Rig.Template is not { } template) return null;
            model = R15Look.Dress(template, look);
            model.Props["Name"] = "Character";
            if (All(model).FirstOrDefault(p => p.ClassName is "Part" or "MeshPart" && Name(p) == "HumanoidRootPart") is { } hrp)
                model.Props["PrimaryPart"] = new PendingRef(hrp.Referent);
        }
        else
        {
            model = R6();
            if (look.HeadMesh is { } worn && model.Children.First(c => Name(c) == "Head") is var head)
            {
                head.Children.RemoveAll(c => c.ClassName == "SpecialMesh");
                var mesh = Fresh(worn);
                mesh.Props["Name"] = "Mesh";
                foreach (var key in new[] { "MeshId", "TextureId" })
                    if (mesh.Props.GetValueOrDefault(key) is string url && url.Length > 0) mesh.Props[key] = Appearance.Normalise(url);
                head.Children.Add(mesh);
            }
        }

        var parts = All(model).Where(p => p.ClassName is "Part" or "MeshPart" && Name(p) is not null)
            .GroupBy(p => Name(p)!).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        foreach (var (name, part) in parts)
        {
            if (name == "HumanoidRootPart") { part.Props["Transparency"] = 1f; continue; }
            part.Props["Color3uint8"] = look.ColorOf(r15 ? R15Rig.ColorSlot(name) : name);
        }
        if (parts.TryGetValue("Head", out var faceOn) && look.Face is { } face)
            foreach (var decal in faceOn.Children.Where(c => c.ClassName == "Decal" && Name(c) == "face"))
            {
                decal.Props.Remove("TextureContent");
                decal.Props["Texture"] = face;
            }

        var humanoid = model.Children.FirstOrDefault(c => c.ClassName == "Humanoid");
        if (humanoid is not null)
        {
            humanoid.Props["RigType"] = r15 ? 1 : 0;
            if (r15)
                foreach (var (name, value) in new[] { ("BodyWidthScale", look.WidthScale), ("BodyHeightScale", look.HeightScale),
                    ("BodyDepthScale", look.DepthScale), ("HeadScale", look.HeadScale), ("BodyTypeScale", look.BodyTypeScale),
                    ("BodyProportionScale", look.ProportionScale) })
                {
                    humanoid.Children.RemoveAll(c => c.ClassName == "NumberValue" && Name(c) == name);
                    humanoid.Children.Add(Node("NumberValue", name, ("Value", (double)value)));
                }
            if (!humanoid.Children.Any(c => c.ClassName == "Animator")) humanoid.Children.Add(Node("Animator", "Animator"));
        }

        Color3Val Tint(string slot) { var c = look.ColorOf(slot); return new Color3Val(c.R / 255f, c.G / 255f, c.B / 255f); }
        model.Children.RemoveAll(c => c.ClassName is "BodyColors" or "Shirt" or "Pants" or "ShirtGraphic");
        model.Children.Add(Node("BodyColors", "Body Colors", ("HeadColor3", Tint("Head")), ("LeftArmColor3", Tint("Left Arm")),
            ("LeftLegColor3", Tint("Left Leg")), ("RightArmColor3", Tint("Right Arm")), ("RightLegColor3", Tint("Right Leg")),
            ("TorsoColor3", Tint("Torso"))));
        if (look.Shirt is not null) model.Children.Add(Node("Shirt", "Shirt", ("ShirtTemplate", look.Shirt)));
        if (look.Pants is not null) model.Children.Add(Node("Pants", "Pants", ("PantsTemplate", look.Pants)));
        if (look.TShirt is not null) model.Children.Add(Node("ShirtGraphic", "Shirt Graphic", ("Graphic", look.TShirt)));

        // Each accessory's Handle sits where its attachment meets the body's attachment of the same name, held by an
        // AccessoryWeld (Part0 the handle, Part1 the body part), as Humanoid:AddAccessory does.
        var bodyAttachments = new Dictionary<string, (WorldInstance Part, CFrameVal Local)>(StringComparer.Ordinal);
        foreach (var (_, part) in parts)
            foreach (var a in part.Children.Where(c => c.ClassName == "Attachment"))
                if (Name(a) is { } an && !an.EndsWith("RigAttachment", StringComparison.Ordinal) && a.Props.GetValueOrDefault("CFrame") is CFrameVal at)
                    bodyAttachments.TryAdd(an, (part, at));
        foreach (var worn in look.Accessories)
        {
            var accessory = Fresh(worn);
            if (accessory.ClassName is "Hat" or "Accoutrement") accessory.ClassName = "Accessory";
            var handle = accessory.Children.FirstOrDefault(c => c.ClassName is "Part" or "MeshPart" && Name(c) == "Handle");
            if (handle is null) continue;
            foreach (var key in new[] { "MeshId", "TextureID" })
                if (handle.Props.GetValueOrDefault(key) is string url && url.Length > 0) handle.Props[key] = Appearance.Normalise(url);
            foreach (var mesh in handle.Children.Where(c => c.ClassName == "SpecialMesh"))
                foreach (var key in new[] { "MeshId", "TextureId" })
                    if (mesh.Props.GetValueOrDefault(key) is string url && url.Length > 0) mesh.Props[key] = Appearance.Normalise(url);
            handle.Props["Anchored"] = false;
            handle.Props["CanCollide"] = false;
            handle.Props["Massless"] = true;
            handle.Children.RemoveAll(c => c.ClassName is "Weld" or "WeldConstraint" or "ManualWeld" or "Motor6D");

            var own = handle.Children.FirstOrDefault(c => c.ClassName == "Attachment" && Name(c) is { } n && bodyAttachments.ContainsKey(n));
            WorldInstance body; CFrameVal c0, c1;
            if (own is not null)
            {
                (body, c1) = bodyAttachments[Name(own)!];
                c0 = own.Props.GetValueOrDefault("CFrame") as CFrameVal ?? new CFrameVal(0, 0, 0);
            }
            else if (parts.TryGetValue("Head", out var headPart))
            {
                // Old hats with no attachment hang from AttachmentPoint, half a stud above the head's centre.
                body = headPart;
                c0 = accessory.Props.GetValueOrDefault("AttachmentPoint") as CFrameVal ?? new CFrameVal(0, 0, 0);
                c1 = new CFrameVal(0, 0.5f, 0);
            }
            else continue;
            if (r15)
            {
                var factor = R15Look.Factor(look, Name(body), BodyScaling.TypeOf(handle));
                c0 = c0 with { X = c0.X * factor.X, Y = c0.Y * factor.Y, Z = c0.Z * factor.Z };
                if (handle.Props.GetValueOrDefault("size") is Vec3Val size)
                    handle.Props["size"] = new Vec3Val(size.X * factor.X, size.Y * factor.Y, size.Z * factor.Z);
            }
            if (body.Props.GetValueOrDefault("CFrame") is CFrameVal bodyAt)
                handle.Props["CFrame"] = R15Rig.Mul(R15Rig.Mul(bodyAt, c1), R15Rig.Inverse(c0));
            handle.Children.Add(Node("Weld", "AccessoryWeld", ("Part0", new PendingRef(handle.Referent)), ("Part1", new PendingRef(body.Referent)),
                ("C0", c0), ("C1", c1)));
            model.Children.Add(accessory);
        }
        return model;
    }
}
