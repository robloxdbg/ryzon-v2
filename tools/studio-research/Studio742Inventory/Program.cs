using System.Diagnostics;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

if (args.Length < 2)
    throw new ArgumentException("Usage: Studio742Inventory <verified-742-Studio-or-Player.exe> <output-directory> [api-docs.json]");

var imagePath = Path.GetFullPath(args[0]);
var outputDirectory = Path.GetFullPath(args[1]);
var bytes = File.ReadAllBytes(imagePath);
var hash = Convert.ToHexString(SHA256.HashData(bytes));
bool isStudio = hash == "0DBF33F09B53ED29DC39D8FE95D32DFBB7BE3C05E7446168A8A9F2FBD17907E5";
bool isPlayer = hash == "11A30ADA177D15A9EC1C1DC30957B28B46839C9C6407E53BE6138D2F12F6F2FE";
if (!isStudio && !isPlayer) throw new InvalidDataException("Input does not match either pinned 0.742 image.");

using var reader = new PEReader(new MemoryStream(bytes, writable: false));
var headers = reader.PEHeaders;
var image = headers.PEHeader ?? throw new InvalidDataException("PE optional header is missing.");
Directory.CreateDirectory(outputDirectory);
var jsonOptions = new JsonSerializerOptions { WriteIndented = true };
void Save(string name, object value) => File.WriteAllText(
    Path.Combine(outputDirectory, name), JsonSerializer.Serialize(value, jsonOptions));

int ToFileOffset(uint rva)
{
    foreach (var section in headers.SectionHeaders)
        if (rva >= section.VirtualAddress && rva < section.VirtualAddress + section.SizeOfRawData)
            return checked(section.PointerToRawData + (int)rva - section.VirtualAddress);
    return -1;
}

uint ToRva(int offset)
{
    foreach (var section in headers.SectionHeaders)
        if (offset >= section.PointerToRawData && offset < section.PointerToRawData + section.SizeOfRawData)
            return checked((uint)(section.VirtualAddress + offset - section.PointerToRawData));
    throw new InvalidDataException("File offset is outside mapped sections.");
}

bool IsExecutable(uint rva) => headers.SectionHeaders.Any(section =>
    rva >= section.VirtualAddress && rva < section.VirtualAddress + section.VirtualSize
    && section.SectionCharacteristics.HasFlag(System.Reflection.PortableExecutable.SectionCharacteristics.MemExecute));

var functionRanges = new Dictionary<uint, uint>();
var exceptionDirectory = image.ExceptionTableDirectory;
var exceptionOffset = ToFileOffset((uint)exceptionDirectory.RelativeVirtualAddress);
if (exceptionOffset >= 0)
    for (var offset = exceptionOffset; offset + 12 <= exceptionOffset + exceptionDirectory.Size; offset += 12)
    {
        var begin = BitConverter.ToUInt32(bytes, offset);
        var end = BitConverter.ToUInt32(bytes, offset + 4);
        if (begin < end && IsExecutable(begin)) functionRanges[begin] = end;
    }

var typeNames = new HashSet<string>(StringComparer.Ordinal)
{
    "DataModel", "NetworkServer", "NetworkPeer", "NetworkSchema", "Replicator",
    "ServerReplicator", "ServerReplicatorBase", "ClientReplicator", "PhysicsSender",
    "PhysicsReceiver", "StudioTestService", "StudioTestServiceController",
    "StudioTestServiceDMBridgeForClient", "DomainAllowListChecker", "WebLoginController", "WebLoginProtocol", "NewWebView2Browser"
};
var types = new Dictionary<uint, NativeType>();
foreach (var prefix in new[] { ".?AV", ".?AU" })
{
    var pattern = Encoding.ASCII.GetBytes(prefix);
    var position = 0;
    while (position < bytes.Length)
    {
        var relative = bytes.AsSpan(position).IndexOf(pattern);
        if (relative < 0) break;
        var nameOffset = position + relative;
        position = nameOffset + pattern.Length;
        var terminator = bytes.AsSpan(nameOffset, Math.Min(2048, bytes.Length - nameOffset)).IndexOf((byte)0);
        if (terminator < 0 || nameOffset < 16) continue;
        var name = Encoding.ASCII.GetString(bytes, nameOffset, terminator);
        var simpleName = name[4..].Split('@')[0];
        if (simpleName.StartsWith('?')) continue;
        if (!typeNames.Contains(simpleName) && !name.Contains("@Network@RBX@@") && !name.Contains("@NetworkBase@RBX@@")) continue;
        var descriptor = ToRva(nameOffset - 16);
        types[descriptor] = new NativeType(name, simpleName, descriptor);
    }
}

var locators = new Dictionary<ulong, ObjectLocator>();
var dataSections = headers.SectionHeaders.Where(section =>
    section.SectionCharacteristics.HasFlag(System.Reflection.PortableExecutable.SectionCharacteristics.MemRead)
    && !section.SectionCharacteristics.HasFlag(System.Reflection.PortableExecutable.SectionCharacteristics.MemExecute)).ToArray();
foreach (var section in dataSections)
    for (var offset = section.PointerToRawData; offset + 24 <= section.PointerToRawData + section.SizeOfRawData; offset += 4)
    {
        if (BitConverter.ToUInt32(bytes, offset) != 1) continue;
        if (!types.TryGetValue(BitConverter.ToUInt32(bytes, offset + 12), out var type)) continue;
        var rva = ToRva(offset);
        if (BitConverter.ToUInt32(bytes, offset + 20) != rva) continue;
        var hierarchy = BitConverter.ToUInt32(bytes, offset + 16);
        if (ToFileOffset(hierarchy) < 0) continue;
        locators[image.ImageBase + rva] = new ObjectLocator(type, rva, BitConverter.ToUInt32(bytes, offset + 4));
    }

var tables = new List<VirtualTable>();
foreach (var section in dataSections)
    for (var offset = section.PointerToRawData; offset + 16 <= section.PointerToRawData + section.SizeOfRawData; offset += 8)
    {
        if (!locators.TryGetValue(BitConverter.ToUInt64(bytes, offset), out var locator)) continue;
        var functions = new List<NativeFunction>();
        for (var entry = offset + 8; entry + 8 <= section.PointerToRawData + section.SizeOfRawData && functions.Count < 512; entry += 8)
        {
            var address = BitConverter.ToUInt64(bytes, entry);
            if (address < image.ImageBase || address - image.ImageBase > uint.MaxValue) break;
            var rva = (uint)(address - image.ImageBase);
            if (!IsExecutable(rva)) break;
            functions.Add(new NativeFunction(functions.Count, $"0x{rva:X}", functionRanges.TryGetValue(rva, out var end) ? $"0x{end:X}" : null));
        }
        if (functions.Count > 0)
            tables.Add(new VirtualTable(locator.Type.Name, locator.Type.SimpleName, $"0x{ToRva(offset + 8):X}", locator.SubobjectOffset, functions));
    }

var version = FileVersionInfo.GetVersionInfo(imagePath).FileVersion;
Save("image.json", new
{
    File = Path.GetFileName(imagePath), Sha256 = hash, Version = version,
    Package = isStudio ? "version-9b554450a0fc4e65" : "version-cec3ad5889b447cf", ImageBase = $"0x{image.ImageBase:X}",
    EntryPointRva = $"0x{image.AddressOfEntryPoint:X}", ExceptionFunctionCount = functionRanges.Count,
    Sections = headers.SectionHeaders.Select(section => new
    {
        section.Name, Rva = $"0x{section.VirtualAddress:X}", section.VirtualSize,
        FileOffset = $"0x{section.PointerToRawData:X}", section.SizeOfRawData
    })
});
Save("network-types.json", types.Values.OrderBy(type => type.Name));
Save("network-vtables.json", tables.OrderBy(table => table.SimpleName).ThenBy(table => table.SubobjectOffset));

// Candidate RIP-relative LEA references. These are byte-pattern leads, not
// verified instruction references; validate their containing functions in Ghidra.
var stringTargets = new Dictionary<uint, string>();
foreach (var text in new[] { "trusted-domains-service/v1/checkUrl", "targetUrlCategory", "urlTrustCategory", "contextUrl",
    "ServerReplicator::sendNetworkSchemaDefinition", "ServerReplicator::OnReceive packet %d: %s",
    "[FLog::Network] Error on ServerReplicator::OnReceive: %s", "[FLog::Network] NetworkServer:Create",
    "[FLog::Network] NetworkServer:Destroy", "[FLog::Network] NetworkServer:Start",
    "[FLog::Network] NetworkServer:NewIncomingConnection", "Failed to start network server, port:%d, error:%s" })
{
    var pattern = Encoding.ASCII.GetBytes(text + "\0");
    int position = 0;
    while (position < bytes.Length)
    {
        int relative = bytes.AsSpan(position).IndexOf(pattern);
        if (relative < 0) break;
        int found = position + relative;
        stringTargets[ToRva(found)] = text;
        position = found + pattern.Length;
    }
}
var functionStarts = functionRanges.Keys.Order().ToArray();
var stringReferences = new List<object>();
var apiFunctions = new Dictionary<uint, string>();
foreach (var section in headers.SectionHeaders.Where(s => s.SectionCharacteristics.HasFlag(SectionCharacteristics.MemExecute)))
    for (int offset = section.PointerToRawData; offset + 7 <= section.PointerToRawData + section.SizeOfRawData; offset++)
    {
        if ((bytes[offset] & 0xf8) != 0x48 || bytes[offset + 1] != 0x8d || (bytes[offset + 2] & 0xc7) != 5) continue;
        uint instructionRva = checked((uint)(section.VirtualAddress + offset - section.PointerToRawData));
        long target = (long)instructionRva + 7 + BitConverter.ToInt32(bytes, offset + 3);
        if (target < 0 || target > uint.MaxValue || !stringTargets.TryGetValue((uint)target, out var text)) continue;
        int index = Array.BinarySearch(functionStarts, instructionRva);
        if (index < 0) index = ~index - 1;
        uint? function = index >= 0 && instructionRva < functionRanges[functionStarts[index]] ? functionStarts[index] : null;
        stringReferences.Add(new { Text = text, StringRva = $"0x{target:X}", InstructionRva = $"0x{instructionRva:X}",
            FunctionRva = function is { } f ? $"0x{f:X}" : null, Evidence = "Candidate RIP-relative LEA; validate disassembly." });
        if (function is { } start) apiFunctions.TryAdd(start, text);
    }
Save("api-string-references.json", stringReferences);
File.WriteAllLines(Path.Combine(outputDirectory, "decompile-api-targets.tsv"), apiFunctions.OrderBy(p => p.Key).Select(p =>
    $"ApiReference_{p.Key:X}\t0x{p.Key:X}\t0x{functionRanges[p.Key]:X}"));

if (args.Length >= 3)
{
    using var document = JsonDocument.Parse(File.ReadAllBytes(args[2]));
    Save("api-doc-root-keys.json", document.RootElement.EnumerateObject().Select(property => property.Name).ToArray());
}

Console.WriteLine($"Pinned {(isStudio ? "Studio" : "Player")} image {version}, {functionRanges.Count} exception-defined function ranges");
Console.WriteLine($"Found {stringTargets.Count} target API strings and {stringReferences.Count} candidate LEA references");
Console.WriteLine($"Mapped {types.Count} networking/simulation RTTI types and {tables.Count} virtual tables");
foreach (var table in tables.Where(table => typeNames.Contains(table.SimpleName) && table.SubobjectOffset == 0))
    Console.WriteLine($"{table.SimpleName}: table {table.Rva}, {table.Functions.Count} candidate entries");

record NativeType(string Name, string SimpleName, uint DescriptorRva);
record ObjectLocator(NativeType Type, uint Rva, uint SubobjectOffset);
record NativeFunction(int Slot, string Rva, string? EndRva);
record VirtualTable(string Name, string SimpleName, string Rva, uint SubobjectOffset, List<NativeFunction> Functions);
