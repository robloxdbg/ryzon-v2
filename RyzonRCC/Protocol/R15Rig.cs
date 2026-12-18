using System.Numerics;
using RyzonRCC.World;

namespace RyzonRCC.Protocol;

             
                                                                                                                
                                                                                                          
              
public static class R15Rig
{
    static readonly Lazy<WorldInstance?> Loaded = new(Load);

    public static WorldInstance? Template => Loaded.Value;

    public static long PlaceId;

                                                                                                               
                                                                                                                    
    public static bool EnabledHere
    {
        get
        {
            var list = Environment.GetEnvironmentVariable("RYZON_R15_PLACES") ?? "13,14";
            if (list.Trim().Equals("all", StringComparison.OrdinalIgnoreCase)) return true;
            return list.Split([',', ' '], StringSplitOptions.RemoveEmptyEntries).Any(p => long.TryParse(p, out var id) && id == PlaceId);
        }
    }

    static WorldInstance? Load()
    {
        var path = Environment.GetEnvironmentVariable("RYZON_R15_RIG");
        if (string.IsNullOrEmpty(path))
            foreach (var candidate in new[]
            {
                Path.Combine(AppContext.BaseDirectory, "content", "characterR15.rbxm"),
            })
                if (File.Exists(candidate)) { path = candidate; break; }
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
        {
            Log.Warn("R15Rig: characterR15.rbxm not found (set RYZON_R15_RIG); R15 players get the R6 rig");
            return null;
        }
        try
        {
            var model = BinaryPlaceReader.Load(path).FirstOrDefault(i => i.ClassName == "Model");
            if (model?.Children.Any(c => c.Props.GetValueOrDefault("Name") as string == "HumanoidRootPart") != true)
            {
                Log.Warn($"R15Rig: {path} has no character model");
                return null;
            }
            Log.Info($"R15Rig: loaded {path}");
            return model;
        }
        catch (Exception e)
        {
            Log.Warn($"R15Rig: {path}: {e.Message}");
            return null;
        }
    }

                                                                                              
    public static string ColorSlot(string part) => part switch
    {
        "Head" => "Head",
        "UpperTorso" or "LowerTorso" => "Torso",
        "LeftUpperArm" or "LeftLowerArm" or "LeftHand" => "Left Arm",
        "RightUpperArm" or "RightLowerArm" or "RightHand" => "Right Arm",
        "LeftUpperLeg" or "LeftLowerLeg" or "LeftFoot" => "Left Leg",
        "RightUpperLeg" or "RightLowerLeg" or "RightFoot" => "Right Leg",
        _ => "Torso",
    };

                                                                                                                       

    public static CFrameVal Mul(CFrameVal a, CFrameVal b) => new(
        a.X + a.R00 * b.X + a.R01 * b.Y + a.R02 * b.Z,
        a.Y + a.R10 * b.X + a.R11 * b.Y + a.R12 * b.Z,
        a.Z + a.R20 * b.X + a.R21 * b.Y + a.R22 * b.Z,
        a.R00 * b.R00 + a.R01 * b.R10 + a.R02 * b.R20, a.R00 * b.R01 + a.R01 * b.R11 + a.R02 * b.R21, a.R00 * b.R02 + a.R01 * b.R12 + a.R02 * b.R22,
        a.R10 * b.R00 + a.R11 * b.R10 + a.R12 * b.R20, a.R10 * b.R01 + a.R11 * b.R11 + a.R12 * b.R21, a.R10 * b.R02 + a.R11 * b.R12 + a.R12 * b.R22,
        a.R20 * b.R00 + a.R21 * b.R10 + a.R22 * b.R20, a.R20 * b.R01 + a.R21 * b.R11 + a.R22 * b.R21, a.R20 * b.R02 + a.R21 * b.R12 + a.R22 * b.R22);

    public static CFrameVal Inverse(CFrameVal a) => new(
        -(a.R00 * a.X + a.R10 * a.Y + a.R20 * a.Z),
        -(a.R01 * a.X + a.R11 * a.Y + a.R21 * a.Z),
        -(a.R02 * a.X + a.R12 * a.Y + a.R22 * a.Z),
        a.R00, a.R10, a.R20, a.R01, a.R11, a.R21, a.R02, a.R12, a.R22);

    public static Vector3 Position(CFrameVal c) => new(c.X, c.Y, c.Z);
}
