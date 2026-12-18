using System.Collections.Concurrent;
using RyzonRCC.World;

namespace RyzonRCC.Protocol;

             
                                                                            
                                                                              
                                                                                      
              
public sealed class ChatManager
{
    public const int StatusUnknown = 1;
    public const int StatusSuccess = 2;
    public const int StatusSending = 3;
    public const int StatusTextFilterFailed = 4;
    public const int StatusFloodchecked = 5;
    public const int StatusInvalidPrivacySettings = 6;
    public const int StatusInvalidTextChannelPermissions = 7;
    public const int StatusMessageTooLong = 8;

    const int MaxMessageLength = 200;
    const int MaxMessagesPerWindow = 6;
    static readonly TimeSpan RateWindow = TimeSpan.FromSeconds(5);

    public sealed class Participant
    {
        public required byte PeerId { get; init; }
        public required long UserId { get; init; }
        public required string UserName { get; init; }
        public required string DisplayName { get; init; }
        public required uint PlayerId { get; init; }
        public required uint GeneralTextSourceId { get; init; }
        public required uint SystemTextSourceId { get; init; }
        public required Func<byte[], Task> SendAsync { get; init; }

        readonly object _rateLock = new();
        readonly Queue<DateTime> _recentSends = new();

        public bool TryConsumeRateLimit()
        {
            var now = DateTime.UtcNow;
            lock (_rateLock)
            {
                while (_recentSends.Count > 0 && now - _recentSends.Peek() > RateWindow)
                    _recentSends.Dequeue();
                if (_recentSends.Count >= MaxMessagesPerWindow)
                    return false;
                _recentSends.Enqueue(now);
                return true;
            }
        }
    }

    readonly NetSchema _schema;
    readonly PlaceWorld _world;
    readonly ConcurrentDictionary<byte, Participant> _participants = new();

    // Server scripts' view of chat (Player.Chatted, TextChatCommand.Triggered); null when scripts are off.
    public World.ServerLuau.ScriptRuntime? Runtime { get; set; }

    public ChatManager(NetSchema schema, PlaceWorld world)
    {
        _schema = schema;
        _world = world;
    }

                 
                                                                                  
                                                                                 
                  
    public async Task RegisterAsync(Participant newcomer)
    {
        var existing = _participants.Values.Where(p => p.PeerId != newcomer.PeerId).ToList();
        _participants[newcomer.PeerId] = newcomer;

        if (!_schema.TryGet("TextSource", out var tsCls))
            return;

                                                             
        if (existing.Count > 0)
        {
            var toNewcomer = BuildTextSourcesPacket(tsCls, existing);
            if (toNewcomer is not null)
            {
                try { await newcomer.SendAsync(toNewcomer); }
                catch (ObjectDisposedException) { _participants.TryRemove(newcomer.PeerId, out _); }                                
                catch (Exception ex) { Log.Warn($"ChatManager: failed sending existing TextSources to {newcomer.UserName}: {ex.Message}"); }
            }

                                                                   
            var toExisting = BuildTextSourcesPacket(tsCls, [newcomer]);
            if (toExisting is not null)
            {
                foreach (var peer in existing)
                {
                    try { await peer.SendAsync(toExisting); }
                    catch (ObjectDisposedException) { _participants.TryRemove(peer.PeerId, out _); }                                
                    catch (Exception ex) { Log.Warn($"ChatManager: failed replicating TextSource to {peer.UserName}: {ex.Message}"); }
                }
            }
        }
    }

                 
                                                                                           
                  
    public async Task UnregisterAsync(byte peerId)
    {
        if (!_participants.TryRemove(peerId, out var gone))
            return;

        var remaining = _participants.Values.ToList();
        if (remaining.Count == 0)
            return;

        var delPkt = BuildDeleteTextSourcesPacket(gone.GeneralTextSourceId, gone.SystemTextSourceId);
        if (delPkt is null)
            return;

        foreach (var peer in remaining)
        {
            try { await peer.SendAsync(delPkt); }
            catch (ObjectDisposedException) { _participants.TryRemove(peer.PeerId, out _); }                                
            catch (Exception ex) { Log.Warn($"ChatManager: failed deleting TextSource on {peer.UserName}: {ex.Message}"); }
        }
    }

                 
                                                                                                  
                                      
                                 
                                     
                                      
                                                                                                           
                                                                     
                                            
                                                        
                  
    public void HandleClientChatMessage(byte peerId, string endpointLabel, object?[] args)
    {
        if (args.Length < 5)
            return;

        if (!_participants.TryGetValue(peerId, out var sender))
        {
            Log.Warn($"[{endpointLabel}] [CHAT] Ignoring message from unregistered peer {peerId}");
            return;
        }

        string text = args[0] as string ?? "";
        string metadata = args[1] as string ?? "";
        string messageId = args[2] as string ?? "";
        uint requestedChannelId = args[4] is ValueTuple<byte, uint> ch ? ch.Item2 : 0u;
        if (requestedChannelId == 0)
            requestedChannelId = _world.RbxGeneralChannelId;

        long unixTs = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        string safeLogText = SanitizeForLog(text);

                                                                                                  
        if (_world.RbxGeneralChannelId == 0 || requestedChannelId != _world.RbxGeneralChannelId)
        {
            Log.Warn($"[{endpointLabel}] [CHAT] Rejected message from {sender.UserName} to unauthorized channel 0x{requestedChannelId:x}");
            SendStatusToSender(sender, text, metadata, messageId, requestedChannelId, unixTs, StatusInvalidTextChannelPermissions);
            return;
        }

        if (text.Length > MaxMessageLength)
        {
            Log.Warn($"[{endpointLabel}] [CHAT] Rejected oversized message ({text.Length} chars) from {sender.UserName}");
            SendStatusToSender(sender, text[..MaxMessageLength], metadata, messageId, _world.RbxGeneralChannelId, unixTs, StatusMessageTooLong);
            return;
        }

        if (!sender.TryConsumeRateLimit())
        {
            Log.Warn($"[{endpointLabel}] [CHAT] Floodchecked message from {sender.UserName}");
            SendStatusToSender(sender, text, metadata, messageId, _world.RbxGeneralChannelId, unixTs, StatusFloodchecked);
            return;
        }

        string unfiltered = text;
        text = ChatFilter.Apply(text);
        Log.Info($"[{endpointLabel}] [CHAT] {sender.UserName}: {safeLogText} (msgId={SanitizeForLog(messageId)}, ch=0x{_world.RbxGeneralChannelId:x}, src=0x{sender.GeneralTextSourceId:x})");

        // Server scripts see the message first (Player.Chatted, as on Roblox unfiltered); a chat command (/e wave, a game's
        // own command) runs its Triggered there and, like on Roblox, is not shown to anyone.
        if (Runtime is { } runtime)
            runtime.ClientChat(peerId, unfiltered, sender.GeneralTextSourceId, deliver =>
            {
                if (deliver) Deliver(sender, text, metadata, messageId, unixTs);
                else Log.Info($"[{endpointLabel}] [CHAT] {sender.UserName} ran a chat command; not delivered");
            });
        else
            Deliver(sender, text, metadata, messageId, unixTs);
    }

    void Deliver(Participant sender, string text, string metadata, string messageId, long unixTs)
    {
        // A real server sets the prefix to the speaker's display name; the chat window shows it before the message.
        var pkt = BuildServerToClientMessagePacket(
            text: text,
            prefixText: string.IsNullOrEmpty(sender.DisplayName) ? sender.UserName : sender.DisplayName,
            metadata: metadata,
            messageId: messageId,
            textSourceId: sender.GeneralTextSourceId,
            textChannelId: _world.RbxGeneralChannelId,
            unixTimestamp: unixTs,
            status: StatusSuccess);

        if (pkt is null)
            return;

        foreach (var peer in _participants.Values)
        {
            _ = SendSafeAsync(peer, pkt);
        }
    }

    void SendStatusToSender(Participant sender, string text, string metadata, string messageId, uint channelId, long unixTs, int status)
    {
        var pkt = BuildServerToClientMessagePacket(
            text: text,
            prefixText: "",
            metadata: metadata,
            messageId: messageId,
            textSourceId: sender.GeneralTextSourceId,
            textChannelId: channelId,
            unixTimestamp: unixTs,
            status: status);
        if (pkt is not null)
            _ = SendSafeAsync(sender, pkt);
    }

    static async Task SendSafeAsync(Participant peer, byte[] pkt)
    {
        try { await peer.SendAsync(pkt); }
        catch (ObjectDisposedException) { }                                
        catch (Exception ex) { Log.Warn($"ChatManager: send to {peer.UserName} failed: {ex.Message}"); }
    }

                 
                                                                                             
                                      
                                                                                             
                  
    public byte[]? BuildServerToClientMessagePacket(
        string text,
        string prefixText,
        string metadata,
        string messageId,
        uint textSourceId,
        uint textChannelId,
        long unixTimestamp,
        int status)
    {
        if (!_world.ServiceIds.TryGetValue("TextChatService", out uint tcsId) ||
            !_schema.TryGet("TextChatService", out var tcsCls))
            return null;

        // 0.742 clients take messages from ServerToClientMessageReplicateSignalV2 (a Dictionary), as a real 0.742 server
        // sends them; the older 8-argument signal reaches the client but no message is delivered from it.
        if (_schema.TryGetEnumId("TextChatMessageStatus", out ushort statusEnum))
        {
            var v2 = new NetWriter(320);
            v2.WriteU8(0x83);
            v2.WriteU8(0x07);
            v2.WriteRef(tcsId);
            v2.WriteU16LE(tcsCls.GlobalEventIdx("ServerToClientMessageReplicateSignalV2"));
            v2.WriteVarInt(9);
            void Str(string key, string value) { v2.WriteString(key); v2.WriteU8(PropType.String); v2.WriteString(value); }
            void Ref(string key, uint id) { v2.WriteString(key); v2.WriteU8(PropType.Ref); v2.WriteRef(id); }
            Str("text", text);
            // The text in the reader's language; Ryzon doesn't translate, so it is the text itself. Bubble chat draws this
            // field: an empty one gave empty bubbles.
            Str("translation", text);
            Str("prefixText", prefixText);
            Str("metadata", metadata);
            Str("messageId", messageId);
            Ref("textSource", textSourceId);
            Ref("textChannel", textChannelId);
            v2.WriteString("timestamp"); v2.WriteU8(PropType.Int64); v2.WriteZigZag64(unixTimestamp * 1000);
            v2.WriteString("status"); v2.WriteU8(PropType.Enum); v2.WriteU16LE(statusEnum); v2.WriteVarInt((ulong)(uint)status);
            v2.WriteU8(0x00);
            return v2.ToArray();
        }

        ushort eventId = tcsCls.GlobalEventIdx("ServerToClientMessageReplicateSignal");
        var w = new NetWriter(256);
        w.WriteU8(0x83);
        w.WriteU8(0x07);
        w.WriteRef(tcsId);
        w.WriteU16LE(eventId);
        w.WriteString(text);
        w.WriteString(prefixText);
        w.WriteString(metadata);
        w.WriteString(messageId);
        w.WriteRef(textSourceId);
        w.WriteRef(textChannelId);
        w.WriteZigZag64(unixTimestamp * 1000);   // int64 (Unix ms), as the schema declares it
        w.WriteVarInt((ulong)(uint)status);
        w.WriteU8(0x00);
        return w.ToArray();
    }

    byte[]? BuildTextSourcesPacket(SchemaClass tsCls, IEnumerable<Participant> participants)
    {
        if (_world.RbxGeneralChannelId == 0 && _world.RbxSystemChannelId == 0)
            return null;

        var w = new NetWriter(256);
        w.WriteU8(0x83);
        int count = 0;

        foreach (var p in participants)
        {
            if (_world.RbxGeneralChannelId != 0 && p.GeneralTextSourceId != 0)
            {
                WriteTextSourceInstance(w, tsCls, p.GeneralTextSourceId, _world.RbxGeneralChannelId, canSend: true, p.UserId, p.UserName);
                count++;
            }
            if (_world.RbxSystemChannelId != 0 && p.SystemTextSourceId != 0)
            {
                WriteTextSourceInstance(w, tsCls, p.SystemTextSourceId, _world.RbxSystemChannelId, canSend: false, p.UserId, p.UserName);
                count++;
            }
        }

        if (count == 0) return null;
        w.WriteU8(0x00);
        return w.ToArray();
    }

    static void WriteTextSourceInstance(
        NetWriter w, SchemaClass tsCls, uint id, uint channelId, bool canSend, long userId, string userName)
    {
        w.WriteU8(0x02);
        w.WriteRef(id);
        w.WriteU16LE(tsCls.Id);
        w.WriteU8(0xFF);                

        var props = new List<(SchemaProp Prop, object Val)>(3);
        if (tsCls.PropByName.TryGetValue("CanSend", out var pCanSend)) props.Add((pCanSend, canSend));
        if (tsCls.PropByName.TryGetValue("UserIdReplicated", out var pUid)) props.Add((pUid, userId));
        if (tsCls.PropByName.TryGetValue("Name", out var pName)) props.Add((pName, userName));
        props.Sort((a, b) => a.Prop.LocalIndex.CompareTo(b.Prop.LocalIndex));

        foreach (var (sp, val) in props)
        {
            w.WriteU8(sp.LocalIndex);
            switch (sp.Type)
            {
                case PropType.Bool:
                    w.WriteBool((bool)val);
                    break;
                case PropType.Int64:
                    w.WriteZigZag64((long)val);
                    break;
                case PropType.CachedName:
                    w.WriteCachedName((string)val);
                    break;
                case PropType.String:
                    w.WriteString((string)val);
                    break;
            }
        }

        w.WriteU8(0xFF);
        w.WriteRef(channelId);
    }

    static byte[]? BuildDeleteTextSourcesPacket(uint generalTsId, uint systemTsId)
    {
        if (generalTsId == 0 && systemTsId == 0) return null;
        var w = new NetWriter(32);
        w.WriteU8(0x83);
        if (generalTsId != 0)
        {
            w.WriteU8(0x01);
            w.WriteRef(generalTsId);
        }
        if (systemTsId != 0)
        {
            w.WriteU8(0x01);
            w.WriteRef(systemTsId);
        }
        w.WriteU8(0x00);
        return w.ToArray();
    }

    static string SanitizeForLog(string s) =>
        s.Replace('\r', ' ').Replace('\n', ' ');
}
