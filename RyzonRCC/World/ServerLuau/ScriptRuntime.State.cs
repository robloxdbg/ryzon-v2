using RyzonRCC.Protocol;

namespace RyzonRCC.World.ServerLuau;

                                                                                                                     
                                                                        
public sealed partial class ScriptRuntime
{
    sealed class State
    {
        public readonly Dictionary<string, object?> Attributes = new(StringComparer.Ordinal);
        public readonly Dictionary<string, bool> Tags = new(StringComparer.Ordinal);
        public readonly Dictionary<string, object?> Props = new(StringComparer.Ordinal);
    }

    readonly System.Runtime.CompilerServices.ConditionalWeakTable<SInst, State> _state = new();
    readonly Dictionary<byte, SInst> _stateRemotes = new();

    void SetState(SInst x, string kind, string name, object? value)
    {
        var s = _state.GetOrCreateValue(x);
        if (kind == "a") s.Attributes[name] = value;
        else if (kind == "g") s.Tags[name] = value is true;
        else s.Props[name] = value;
        foreach (byte peer in x.KnownBy.ToArray()) SendState(x, peer, kind, name, value);
    }

    SInst? StateRemote(byte peer)
    {
        if (_stateRemotes.TryGetValue(peer, out var known) && !known.Destroyed) return known;
        var found = _insts.Values.FirstOrDefault(r => r.OwnerPeer == peer && r.ClassName == "RemoteEvent" &&
                                                      r.Name == PlayerScriptsBuilder.StateBridgeRemoteName);
        if (found is not null) _stateRemotes[peer] = found;
        return found;
    }

    void SendState(SInst x, byte peer, string kind, string name, object? value)
    {
        if (!_peers.ContainsKey(peer) || StateRemote(peer) is not { } remote || Wire(x, peer) == 0) return;
                                                                                                                  
        if (kind == "a" && (name == "_lemonadedUniqueId" || name.StartsWith("RBX", StringComparison.Ordinal))) return;
                                                                     
        if (value is UDimVal udim) value = new Dictionary<object, object?> { ["__udim"] = new object?[] { (double)udim.Scale, (double)udim.Offset } };
        if (_stateBatch is not null) { _stateBatch.Add(new object?[] { x, kind, name, value }); return; }
        var update = new Dictionary<object, object?> { ["t"] = x, ["k"] = kind, ["n"] = name };
        if (value is not null) update["v"] = value;
        WriteRemoteEvent(remote, peer, "OnClientEvent", w => WriteTuple(w, peer, [update]));
    }

                                                                                                                  
    void SendAllState(SInst x, byte peer)
    {
        if (x.Data.Props.ContainsKey("SavedFont")) SendFonts(peer, [x]);
        _state.TryGetValue(x, out var s);
        if (_schema.TryGet(x.ClassName, out var cls))
            foreach (var p in cls.Props)
                if (NetSchema.RefByBridge(x.ClassName, p.Type) && x.Data.Props.GetValueOrDefault(p.Name) is uint reference &&
                    _insts.GetValueOrDefault(reference) is { } target) SendState(x, peer, "p", p.Name, target);
        if (x.Data.Props.ContainsKey("AttributesSerialize"))
            foreach (var (name, value) in SavedAttributes(x))
                if (name is string key && (s is null || !s.Attributes.ContainsKey(key))) SendState(x, peer, "a", key, value);
        if (x.Data.Props.GetValueOrDefault("SavedTags") is string saved)
            foreach (var tag in saved.Split('\0', StringSplitOptions.RemoveEmptyEntries))
                if (s is null || !s.Tags.ContainsKey(tag)) SendState(x, peer, "g", tag, true);
        if (s is null) return;
        foreach (var (name, value) in s.Attributes) if (value is not null) SendState(x, peer, "a", name, value);
        foreach (var (name, value) in s.Tags) SendState(x, peer, "g", name, value);
        foreach (var (name, value) in s.Props) SendState(x, peer, "p", name, value);
    }

                                                                                               
                                                                                    
    void SendFonts(byte peer, IReadOnlyList<SInst> texts)
    {
        if (!_peers.ContainsKey(peer) || StateRemote(peer) is not { } remote) return;
        foreach (var batch in texts.Where(x => Wire(x, peer) != 0).Chunk(150))
        {
            var list = batch.Select(x => (object?)new object?[] { x, x.Data.Props["SavedFont"] }).ToArray();
            var update = new Dictionary<object, object?> { ["t"] = batch[0], ["k"] = "F", ["n"] = "FontFace", ["v"] = list };
            WriteRemoteEvent(remote, peer, "OnClientEvent", w => WriteTuple(w, peer, [update]));
        }
    }

    void SendJoinState(byte peer, HashSet<SInst> justSent)
    {
        var texts = _insts.Values.Where(x => x.KnownBy.Contains(peer) && !justSent.Contains(x) && x.Data.Props.ContainsKey("SavedFont")).ToList();
        SendFonts(peer, texts);
        Log.Info($"ScriptRuntime: fonts of {texts.Count} texts to peer {peer}");
        _stateBatch = new List<object?>();
        foreach (var x in _insts.Values.ToList())
        {
            if (!x.KnownBy.Contains(peer) || justSent.Contains(x)) continue;
            if (!_state.TryGetValue(x, out _) && !x.Data.Props.ContainsKey("AttributesSerialize") && !x.Data.Props.ContainsKey("SavedTags") &&
                !NetSchema.RefByBridge(x.ClassName, PropType.Ref)) continue;
            SendAllState(x, peer);
        }
        var batch = _stateBatch;
        _stateBatch = null;
        if (batch.Count == 0 || StateRemote(peer) is not { } remote) return;
        foreach (var part in batch.Chunk(200))
        {
            var update = new Dictionary<object, object?> { ["t"] = remote, ["k"] = "B", ["n"] = "saved state", ["v"] = part.ToArray() };
            WriteRemoteEvent(remote, peer, "OnClientEvent", w => WriteTuple(w, peer, [update]));
        }
        Log.Info($"ScriptRuntime: {batch.Count} saved attributes, tags and values to peer {peer}");
    }

    List<object?>? _stateBatch;
    public const string HeldMark = "RyzonHeld";

                                                                                                                      
    void ReleaseScripts(byte peer)
    {
        if (!_peers.ContainsKey(peer)) return;
        int count = 0;
        foreach (var x in _insts.Values.Where(i => i.OwnerPeer == peer && i.Data.Props.ContainsKey(HeldMark)).ToList())
        {
            x.Data.Props.Remove(HeldMark);
            x.Data.Props["Disabled"] = false;
            ReplicateProp(x, "Disabled", false);
            count++;
        }
        if (count > 0) Log.Info($"ScriptRuntime: switched on {count} scripts of peer {peer}");
    }

                                                                                                       
    void ReleaseScriptsSoon(byte peer) => _ = Task.Delay(1500).ContinueWith(_ => Post(() => ReleaseScripts(peer)));

                                                                                                
    static bool CarriedByBridge(SInst x, string key) =>
        x.ClassName == "Lighting" && key is "ClockTime" or "TimeOfDay" or "Brightness" or "Ambient" or "OutdoorAmbient" or "FogEnd" or "FogStart" or "FogColor" or "ExposureCompensation" ||
        x.ClassName == "Player" && key is "Team" or "Neutral" or "TeamColor" ||
        key == "FontFace" && IsTextClass(x);
}
