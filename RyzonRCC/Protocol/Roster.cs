namespace RyzonRCC.Protocol;

             
                                                                                                                    
                                                                                                                     
                                                                                                                
                 
              
public static class Roster
{
    sealed record Member(Replicator Rep, uint PlayerId, byte[] PlayerPacket, uint CharacterId, byte[] CharacterPacket);

    static readonly Dictionary<byte, Member> Members = new();
    static readonly SemaphoreSlim Gate = new(1, 1);

    public static async Task EnterAsync(Replicator rep, uint playerId, byte[] playerPacket, uint characterId,
        byte[] characterPacket, Func<uint, uint, byte[]> setCharacter)
    {
        await Gate.WaitAsync();
        try
        {
            if (rep.IsDisconnected) return;
            var me = new Member(rep, playerId, playerPacket, characterId, characterPacket);
            foreach (var other in Members.Values.ToList())
            {
                await Introduce(me, other.Rep, setCharacter);
                await Introduce(other, rep, setCharacter);
            }
            Members[rep.PeerId] = me;
            Log.Info($"Roster: {Members.Count} player(s) see each other");
        }
        finally { Gate.Release(); }
    }

    static async Task Introduce(Member who, Replicator to, Func<uint, uint, byte[]> setCharacter)
    {
        await to.SendRawAsync(who.PlayerPacket);
        await to.SendRawAsync(who.CharacterPacket);
        await to.SendRawAsync(setCharacter(who.PlayerId, who.CharacterId));
        to.Observe(who.PlayerId, who.CharacterId);
    }

    public static async Task RespawnedAsync(Replicator rep, uint characterId, byte[] characterPacket,
        Func<uint, byte[]> delete, Func<uint, uint, byte[]> setCharacter)
    {
        await Gate.WaitAsync();
        try
        {
            if (!Members.TryGetValue(rep.PeerId, out var me) || me.Rep != rep) return;
            var fresh = me with { CharacterId = characterId, CharacterPacket = characterPacket };
            Members[rep.PeerId] = fresh;
            foreach (var other in Members.Values.Where(m => m.Rep != rep).ToList())
            {
                await other.Rep.SendRawAsync(delete(me.CharacterId));
                await other.Rep.SendRawAsync(characterPacket);
                await other.Rep.SendRawAsync(setCharacter(me.PlayerId, characterId));
                other.Rep.Observe(me.PlayerId, characterId);
            }
        }
        finally { Gate.Release(); }
    }

                                                                                                               
    public static async Task RelayAsync(Replicator from, byte[] packet)
    {
        List<Replicator> others;
        await Gate.WaitAsync();
        try { others = Members.Values.Where(m => m.Rep != from).Select(m => m.Rep).ToList(); }
        finally { Gate.Release(); }
        foreach (var other in others) await other.SendRawAsync(packet);
    }

    public static async Task LeaveAsync(Replicator rep, Func<uint, byte[]> delete)
    {
        await Gate.WaitAsync();
        try
        {
            if (!Members.TryGetValue(rep.PeerId, out var me) || me.Rep != rep) return;
            Members.Remove(rep.PeerId);
            foreach (var other in Members.Values.ToList())
            {
                await other.Rep.SendRawAsync(delete(me.CharacterId));
                await other.Rep.SendRawAsync(delete(me.PlayerId));
            }
        }
        finally { Gate.Release(); }
    }
}
