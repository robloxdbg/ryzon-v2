namespace Rbx.Api.Catalog;









public static class Taxonomy
{
    public static readonly IReadOnlyDictionary<int, string> AssetTypes = new Dictionary<int, string>
    {
        [2] = "TShirt", [3] = "Audio", [8] = "Hat", [10] = "Model", [11] = "Shirt", [12] = "Pants", [13] = "Decal",
        [17] = "Head", [18] = "Face", [19] = "Gear", [38] = "Plugin", [40] = "MeshPart",
        [41] = "HairAccessory", [42] = "FaceAccessory", [43] = "NeckAccessory", [44] = "ShoulderAccessory",
        [45] = "FrontAccessory", [46] = "BackAccessory", [47] = "WaistAccessory",
        [24] = "Animation", [48] = "ClimbAnimation", [49] = "DeathAnimation", [50] = "FallAnimation", [51] = "IdleAnimation",
        [52] = "JumpAnimation", [53] = "RunAnimation", [54] = "SwimAnimation", [55] = "WalkAnimation", [56] = "PoseAnimation",
        [61] = "EmoteAnimation", [62] = "Video", [78] = "Mood", [79] = "DynamicHead",
        [64] = "TShirtAccessory", [65] = "ShirtAccessory", [66] = "PantsAccessory", [67] = "JacketAccessory",
        [68] = "SweaterAccessory", [69] = "ShortsAccessory", [70] = "LeftShoeAccessory", [71] = "RightShoeAccessory",
        [72] = "DressSkirtAccessory", [92] = "ProfileBackground",
    };

    
    public static readonly IReadOnlyDictionary<int, int> AssetToCategory = new Dictionary<int, int>
    {
        [8] = 11, [41] = 11, [42] = 11, [43] = 11, [44] = 11, [45] = 11, [46] = 11, [47] = 11, [19] = 11,
        [53] = 12, [55] = 12, [50] = 12, [52] = 12, [51] = 12, [54] = 12, [48] = 12, [61] = 12,
        [18] = 4, [17] = 4, [12] = 3, [11] = 3, [2] = 3, [64] = 3, [65] = 3, [66] = 3, [67] = 3, [68] = 3, [69] = 3,
        [70] = 3, [71] = 3, [72] = 3, [3] = 9, [62] = 14, [13] = 8, [10] = 6, [40] = 10, [38] = 7,
    };

    
    public static readonly IReadOnlyDictionary<int, int> AssetToSubcategory = new Dictionary<int, int>
    {
        [8] = 54, [41] = 20, [42] = 21, [43] = 22, [44] = 23, [45] = 24, [46] = 25, [47] = 26, [19] = 5,
        [53] = 33, [55] = 35, [50] = 30, [52] = 32, [51] = 31, [54] = 34, [48] = 28, [61] = 39,
        [18] = 10, [17] = 15, [12] = 57, [11] = 56, [2] = 55, [64] = 58, [65] = 59, [66] = 60, [67] = 61, [68] = 62,
        [69] = 63, [70] = 64, [71] = 64, [72] = 65, [3] = 16, [62] = 41, [13] = 8, [10] = 6, [40] = 18, [38] = 7,
    };

    
    public static readonly IReadOnlyDictionary<int, string> CategoryNames = new Dictionary<int, string>
    {
        [3] = "Clothing", [4] = "BodyParts", [6] = "Models", [7] = "Plugins", [8] = "Decals", [9] = "Audio",
        [10] = "MeshParts", [11] = "Accessories", [12] = "AvatarAnimations", [14] = "Videos",
    };

    public static bool IsKnownAssetType(int id) => AssetTypes.ContainsKey(id);
    public static IEnumerable<int> AssetTypesInCategory(int category) => AssetToCategory.Where(kv => kv.Value == category).Select(kv => kv.Key);
    public static IEnumerable<int> AssetTypesInSubcategory(int sub) => AssetToSubcategory.Where(kv => kv.Value == sub).Select(kv => kv.Key);
}
