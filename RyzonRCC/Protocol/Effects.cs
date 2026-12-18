using System.Globalization;
using System.Text;
using RyzonRCC.World;

namespace RyzonRCC.Protocol;

// Fire, smoke, particles and lights worn on accessories.
public static class Effects
{
    public const string LookName = "RyzonLook";

    public static bool IsEffect(string className) =>
        className is "ParticleEmitter" or "Fire" or "Smoke" or "Sparkles" or "PointLight" or "SpotLight" or "SurfaceLight";

    // Saved files use older property names than the ones that go over the network.
    static readonly (string Saved, string Name)[] Renames =
    [
        ("heat_xml", "Heat"), ("size_xml", "Size"), ("opacity_xml", "Opacity"), ("riseVelocity_xml", "RiseVelocity"),
    ];

    // Emitter properties that the network schema does not carry; a client script sets them.
    static readonly string[] ClientSide =
    [
        "Acceleration", "Brightness", "Orientation", "Shape", "ShapeInOut", "ShapeStyle", "ShapePartial",
        "FlipbookLayout", "FlipbookMode", "FlipbookStartRandom", "FlipbookFramerate", "WindAffectsDrag",
    ];

    public static List<(string Name, object Val)> Props(WorldInstance effect)
    {
        var props = new List<(string Name, object Val)>();
        foreach (var (key, value) in effect.Props)
        {
            if (value is null || value is PendingRef) continue;
            var name = key; // keep saved *_xml names: 0.742 replicates those, not Size/Heat
            props.Add((name, value is string s && name == "Texture" ? Appearance.Normalise(s) : value));
        }
        if (!effect.Props.ContainsKey("Name")) props.Add(("Name", effect.ClassName));
        return props;
    }

    // One "Property|kind|data" line per value, read back by the RyzonEffects client script.
    public static string Look(WorldInstance emitter)
    {
        if (emitter.ClassName != "ParticleEmitter") return "";
        var text = new StringBuilder();
        foreach (var (key, value) in emitter.Props)
        {
            if (key.StartsWith("SavedSequence.", StringComparison.Ordinal) && value is string expression)
                text.Append(key["SavedSequence.".Length..]).Append("|S|").Append(expression).Append('\n');
            else if (ClientSide.Contains(key))
            {
                var encoded = value switch
                {
                    bool b => "b|" + (b ? "1" : "0"),
                    int or uint or long or float or double => "n|" + Convert.ToString(value, CultureInfo.InvariantCulture),
                    Vec3Val v => FormattableString.Invariant($"v|{v.X},{v.Y},{v.Z}"),
                    NumberRangeVal r => FormattableString.Invariant($"r|{r.Min},{r.Max}"),
                    _ => null,
                };
                if (encoded is not null) text.Append(key).Append('|').Append(encoded).Append('\n');
            }
        }
        return text.ToString();
    }

    // LocalScripts cannot loadstring, so the sequence expressions are picked apart by pattern.
    public const string ClientLua = """
local function numbers(text)
	local list = {}
	for item in string.gmatch(text, "[^,]+") do table.insert(list, tonumber(item)) end
	return list
end

local function sequence(text)
	local keys = {}
	if string.sub(text, 1, 6) == "Number" then
		for body in string.gmatch(text, "NumberSequenceKeypoint%.new%(([^%)]*)%)") do
			local n = numbers(body)
			table.insert(keys, NumberSequenceKeypoint.new(n[1], n[2], n[3]))
		end
		return NumberSequence.new(keys)
	end
	for time, rgb in string.gmatch(text, "ColorSequenceKeypoint%.new%(([^,]+),Color3%.new%(([^%)]*)%)") do
		local c = numbers(rgb)
		table.insert(keys, ColorSequenceKeypoint.new(tonumber(time), Color3.new(c[1], c[2], c[3])))
	end
	return ColorSequence.new(keys)
end

local function apply(value)
	if value.Name ~= "RyzonLook" or not value:IsA("StringValue") then return end
	local emitter = value.Parent
	if not emitter or not emitter:IsA("ParticleEmitter") then return end
	for line in string.gmatch(value.Value, "[^\n]+") do
		local property, kind, data = string.match(line, "^([^|]+)|(%a)|(.*)$")
		if property then
			pcall(function()
				if kind == "S" then
					emitter[property] = sequence(data)
				elseif kind == "b" then
					emitter[property] = data == "1"
				elseif kind == "n" then
					emitter[property] = tonumber(data)
				elseif kind == "v" then
					local n = numbers(data)
					emitter[property] = Vector3.new(n[1], n[2], n[3])
				elseif kind == "r" then
					local n = numbers(data)
					emitter[property] = NumberRange.new(n[1], n[2])
				end
			end)
		end
	end
end

workspace.DescendantAdded:Connect(apply)
for _, value in ipairs(workspace:GetDescendants()) do apply(value) end
""";
}
