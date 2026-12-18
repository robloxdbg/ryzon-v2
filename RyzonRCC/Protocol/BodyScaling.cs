using RyzonRCC.World;

namespace RyzonRCC.Protocol;

// Body type and proportion scaling as the 0.742 engine computes it (tables and formula read from
// 0.742 Studio: static tables at RVA 5c4f40-5c5e18, formula at 503dd40). A part's factor blends its
// "normal" and "slender" entry by the proportion value, fades that in by the body type value, and
// divides out whatever the mesh was already built with (its AvatarPartScaleType).
public static class BodyScaling
{
    static readonly Dictionary<string, (float X, float Y, float Z)> ClassicNormal = new(StringComparer.Ordinal)
    {
        ["Head"] = (0.9420f, 0.9420f, 0.9420f),
        ["UpperTorso"] = (1.0330f, 1.3090f, 1.1400f),
        ["LowerTorso"] = (1.0330f, 1.3090f, 1.1400f),
        ["LeftUpperArm"] = (1.1290f, 1.3420f, 1.1320f),
        ["LeftLowerArm"] = (1.1290f, 1.3420f, 1.1320f),
        ["LeftHand"] = (1.0660f, 1.1740f, 1.2310f),
        ["RightUpperArm"] = (1.1290f, 1.3420f, 1.1320f),
        ["RightLowerArm"] = (1.1290f, 1.3420f, 1.1320f),
        ["RightHand"] = (1.0660f, 1.1740f, 1.2310f),
        ["LeftUpperLeg"] = (1.0230f, 1.5060f, 1.0230f),
        ["LeftLowerLeg"] = (1.0230f, 1.5060f, 1.0230f),
        ["LeftFoot"] = (1.0790f, 1.2670f, 1.1290f),
        ["RightUpperLeg"] = (1.0230f, 1.5060f, 1.0230f),
        ["RightLowerLeg"] = (1.0230f, 1.5060f, 1.0230f),
        ["RightFoot"] = (1.0790f, 1.2670f, 1.1290f),
    };
    static readonly Dictionary<string, (float X, float Y, float Z)> ClassicSlender = new(StringComparer.Ordinal)
    {
        ["Head"] = (0.8963f, 0.9420f, 0.8963f),
        ["UpperTorso"] = (0.9053f, 1.2042f, 1.0133f),
        ["LowerTorso"] = (0.9857f, 1.0046f, 1.0133f),
        ["LeftUpperArm"] = (1.0036f, 1.2079f, 1.0062f),
        ["LeftLowerArm"] = (1.0036f, 1.2079f, 1.0062f),
        ["LeftHand"] = (0.9476f, 1.1740f, 1.0942f),
        ["RightUpperArm"] = (1.0036f, 1.2079f, 1.0062f),
        ["RightLowerArm"] = (1.0036f, 1.2079f, 1.0062f),
        ["RightHand"] = (0.9476f, 1.1740f, 1.0942f),
        ["LeftUpperLeg"] = (0.9761f, 1.4009f, 0.9093f),
        ["LeftLowerLeg"] = (0.9761f, 1.3005f, 0.9093f),
        ["LeftFoot"] = (1.0296f, 1.1333f, 1.0036f),
        ["RightUpperLeg"] = (0.9761f, 1.4009f, 0.9093f),
        ["RightLowerLeg"] = (0.9761f, 1.3005f, 0.9093f),
        ["RightFoot"] = (1.0296f, 1.1333f, 1.0036f),
    };
    static readonly Dictionary<string, (float X, float Y, float Z)> RthroNormal = new(StringComparer.Ordinal)
    {
        ["Head"] = (0.6250f, 0.6250f, 0.6250f),
        ["UpperTorso"] = (0.9862f, 1.2285f, 1.0823f),
        ["LowerTorso"] = (0.9862f, 1.2285f, 1.0823f),
        ["LeftUpperArm"] = (0.8921f, 1.4684f, 1.0331f),
        ["LeftLowerArm"] = (0.8921f, 1.4684f, 1.0331f),
        ["LeftHand"] = (0.7194f, 1.0341f, 0.8326f),
        ["RightUpperArm"] = (0.8921f, 1.4684f, 1.0331f),
        ["RightLowerArm"] = (0.8921f, 1.4684f, 1.0331f),
        ["RightHand"] = (0.7194f, 1.0341f, 0.8326f),
        ["LeftUpperLeg"] = (1.0225f, 1.2285f, 0.9470f),
        ["LeftLowerLeg"] = (1.0225f, 1.2285f, 0.9470f),
        ["LeftFoot"] = (0.7123f, 1.0493f, 1.0741f),
        ["RightUpperLeg"] = (1.0225f, 1.2285f, 0.9470f),
        ["RightLowerLeg"] = (1.0225f, 1.2285f, 0.9470f),
        ["RightFoot"] = (0.7123f, 1.0493f, 1.0741f),
    };
    static readonly Dictionary<string, (float X, float Y, float Z)> RthroSlender = new(StringComparer.Ordinal)
    {
        ["Head"] = (0.5947f, 0.6250f, 0.5947f),
        ["UpperTorso"] = (0.8643f, 1.1302f, 0.9620f),
        ["LowerTorso"] = (0.9410f, 0.9428f, 0.9620f),
        ["LeftUpperArm"] = (0.7929f, 1.3217f, 0.9183f),
        ["LeftLowerArm"] = (0.7929f, 1.3217f, 0.9183f),
        ["LeftHand"] = (0.6395f, 1.0341f, 0.7401f),
        ["RightUpperArm"] = (0.7929f, 1.3217f, 0.9183f),
        ["RightLowerArm"] = (0.7929f, 1.3217f, 0.9183f),
        ["RightHand"] = (0.6395f, 1.0341f, 0.7401f),
        ["LeftUpperLeg"] = (0.9757f, 1.1428f, 0.8418f),
        ["LeftLowerLeg"] = (0.9757f, 1.0609f, 0.8418f),
        ["LeftFoot"] = (0.6796f, 0.9386f, 0.9548f),
        ["RightUpperLeg"] = (0.9757f, 1.1428f, 0.8418f),
        ["RightLowerLeg"] = (0.9757f, 1.0609f, 0.8418f),
        ["RightFoot"] = (0.6796f, 0.9386f, 0.9548f),
    };

    // 0 classic, 1 ProportionsNormal, 2 ProportionsSlender.
    public static int TypeOf(WorldInstance? part) =>
        part?.Children.FirstOrDefault(c => c.ClassName == "StringValue" && c.Props.GetValueOrDefault("Name") as string == "AvatarPartScaleType")
            ?.Props.GetValueOrDefault("Value") as string switch { "ProportionsNormal" => 1, "ProportionsSlender" => 2, _ => 0 };

    public static Vec3Val Factor(string? part, int type, float bodyType, float proportion)
    {
        var normal = (type == 0 ? ClassicNormal : RthroNormal).GetValueOrDefault(part ?? "", (1f, 1f, 1f));
        var slender = (type == 0 ? ClassicSlender : RthroSlender).GetValueOrDefault(part ?? "", (1f, 1f, 1f));
        var built = type == 1 ? normal : type == 2 ? slender : (1f, 1f, 1f);
        float One(float n, float s, float b) => ((n + (s - n) * proportion - 1f) * bodyType + 1f) / b;
        return new Vec3Val(One(normal.Item1, slender.Item1, built.Item1), One(normal.Item2, slender.Item2, built.Item2),
            One(normal.Item3, slender.Item3, built.Item3));
    }
}
