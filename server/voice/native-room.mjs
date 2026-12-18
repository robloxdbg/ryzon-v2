import {randomUUID} from 'node:crypto';

                                                                                 
                                                                                  
const validSdp = value => typeof value === 'string' && value.startsWith('v=0') && value.length <= 100000;
const integer = value => Number.isSafeInteger(value) && value >= 0;
const requireValue = (condition, code) => {if (!condition) throw new Error(code);};
export function unpackUserIds(value) {
  requireValue(value && typeof value.base64 === 'string' && value.base64.length <= 12000 &&
    /^(?:[A-Za-z0-9+/]{4})*(?:[A-Za-z0-9+/]{2}==|[A-Za-z0-9+/]{3}=)?$/.test(value.base64), 'invalid_binary_user_list');
  const bytes = Buffer.from(value.base64, 'base64');
  requireValue(bytes.length % 8 === 0, 'invalid_binary_user_list');
  const result = [];
  for (let offset = 0; offset < bytes.length; offset += 8) {
    const id = bytes.readBigInt64LE(offset);
    requireValue(id > 0n && id <= BigInt(Number.MAX_SAFE_INTEGER), 'invalid_user_id');
    result.push(Number(id));
  }
  return result;
}
export function packUserIds(ids) {
  const bytes = Buffer.alloc(ids.length * 8);
  ids.forEach((id, i) => {requireValue(integer(id) && id > 0, 'invalid_user_id'); bytes.writeBigInt64LE(BigInt(id), i * 8);});
  return {base64: bytes.toString('base64')};
}

export class NativeVoiceRoom {
  constructor(roomId, control) {
    this.roomId = roomId;
    this.control = control;
    this.sessionId = randomUUID();
    this.members = new Map();
    this.events = [];
    this.nextId = 1;
    this.nextTag = 1;
    this.dirty = false;
  }
  path(id, operation = '') {return `/rooms/${this.roomId}/participants/${id}${operation ? '/' + operation : ''}`;}
  emit(member, event, args) {
    requireValue(this.events.length < 256, 'native_event_queue_full');
    this.events.push({participantId: member.id, event, args});
  }
  register(id, record) {
    this.members.set(id, {id, userId: record.userId, nativeId: this.nextId++, ice: record.ice,
      muted: record.muted ?? true, mutedUsers: new Set(), joined: false, publishing: false,
      publishPending: false, generation: 0, subscriptionTag: null, subscriptionKey: '', subscriptionDirty: false});
  }
  unregister(id) {
    this.members.delete(id);
    this.events = this.events.filter(event => event.participantId !== id);
    this.dirty = true;
  }
  update(id, body) {
    const member = this.members.get(id);
    if (member && typeof body.muted === 'boolean') {
      member.muted = body.muted;
      for (const target of this.members.values()) if (target.joined) this.emit(target,
        'VoiceChatplayerMuteStatusChangedEvent', [member.userId, body.muted, this.sessionId]);
    }
  }
  drain() {return this.events.splice(0);}
  turnEvent(member) {
    const ice = member.ice.iceServers[0];
    this.emit(member, 'UserTurnAuth', [this.sessionId, ice.username, ice.credential,
      Math.max(1, Math.floor((member.ice.expires - Date.now()) / 1000)), ice.urls]);
  }
  async handle(id, name, args) {
    args = Array.isArray(args) ? [...args] : args;
    const member = this.members.get(id);
    requireValue(member && Array.isArray(args) && args.length <= 8, 'invalid_native_member');
    if (name === 'VoiceChatClientVoiceCapability' || name === 'VoiceChatClientVoiceCapabilityWithConfig') {
      requireValue(name.endsWith('WithConfig') ? args.length === 1 && integer(args[0]) : args.length === 0, 'invalid_capabilities');
      if (!member.joined) {
        member.joined = true;
        this.emit(member, 'JoinedVoice', [this.roomId, member.nativeId, this.sessionId, this.roomId]);
        this.turnEvent(member);
        this.emit(member, 'VoiceChatSubscriptionInitialBatchEmpty', [this.sessionId]);
        this.dirty = true;
      }
      return;
    }
    requireValue(member.joined, 'native_voice_not_joined');
    if (name === 'ClientRetryJoin' || name === 'ClientRetryJoinWithConfig') {
      requireValue(name === 'ClientRetryJoin' ? args.length === 0 : args.length === 1 && integer(args[0]), 'invalid_retry_capabilities');
      member.ice = await this.control('POST', this.path(id, 'reset'), {});
      member.publishing = false;
      member.publishPending = false;
      member.muted = true;
      member.subscriptionKey = '';
      for (const target of this.members.values()) {
        target.subscriptionTag = null;
        target.subscriptionAnswer = false;
      }
      this.events = this.events.filter(event => event.participantId !== id);
      this.emit(member, 'ReJoinedVoice', [this.roomId, member.nativeId, this.sessionId, this.roomId]);
      this.turnEvent(member);
      this.emit(member, 'VoiceChatSubscriptionInitialBatchEmpty', [this.sessionId]);
      this.dirty = true;
      return;
    }
    if (name === 'UpdateTurnAuthInfoRequest') {
      requireValue(args.length === 0, 'invalid_turn_request');
      member.ice = await this.control('POST', this.path(id, 'turn'), {});
      this.turnEvent(member);
      return;
    }
    if (name === 'PublishingHandshakeInitiated' || name === 'PublishingHandshakeInitiatedWithBothSdp') {
      const both = name.endsWith('WithBothSdp');
      const [sdp] = args;
      const mute = args[both ? 2 : 1], session = args[both ? 3 : 2];
      requireValue(args.length === (both ? 5 : 3) && validSdp(sdp) && (mute === 0 || mute === 1) && session === this.sessionId, 'invalid_publish_handshake');
      requireValue(!member.publishPending && !member.publishing, 'publish_already_started');
      await this.control('PATCH', this.path(id), {muted: mute === 1});
      const answer = await this.control('POST', this.path(id, 'publish'), {sdp});
      member.publishPending = true;
      ++member.generation;
      this.emit(member, 'PublishingHandshakeAcked', [answer.sdp, this.sessionId]);
      return;
    }
    if (name === 'SubscriptionHandshakeAckedWithBothSdp') {
      // eventTag, fullHandshakeAnswer, compressedSdpAnswer, usersToMute, sessionId, compressMode: the full SDP is all the SFU needs.
      requireValue(args.length === 6 && integer(args[5]), 'invalid_subscription_handshake');
      name = 'SubscriptionHandshakeAcked';
      args = [args[0], args[1], args[3], args[4]];
    }
    if (name === 'VoiceChatPlayerMuteStateChangedClientToServer') {
      requireValue(args.length === 1 && (args[0] === 0 || args[0] === 1), 'invalid_player_mute');
      await this.control('PATCH', this.path(id), {muted: args[0] === 1});
      return;
    }
    if (name === 'SubscriptionHandshakeAcked') {
      requireValue(args.length === 4 && integer(args[0]) && args[0] === member.subscriptionTag && validSdp(args[1]) && args[3] === this.sessionId, 'invalid_subscription_handshake');
      const requested = unpackUserIds(args[2]);
      const allowed = new Set([...this.members.values()].filter(m => m.id !== id && m.publishing).map(m => m.userId));
      requireValue(requested.every(userId => allowed.has(userId)), 'invalid_subscription_users');
      await this.control('POST', this.path(id, 'answer'), {sdp: args[1]});
      member.subscriptionAnswer = true;
      return;
    }
    if (name === 'PublishStateChange') {
      requireValue(args.length === 2 && (args[0] === 0 || args[0] === 1) && args[1] === this.sessionId, 'invalid_publish_mute');
      await this.control('PATCH', this.path(id), {muted: args[0] === 1});
      return;
    }
    if (name === 'SubscribeStateChange') {
      requireValue(args.length === 3 && (args[0] === 0 || args[0] === 1) && args[2] === this.sessionId, 'invalid_subscribe_mute');
      const users = unpackUserIds(args[1]);
      const present = new Set([...this.members.values()].map(m => m.userId));
      requireValue(users.every(userId => present.has(userId) && userId !== member.userId), 'invalid_mute_users');
      for (const userId of users) args[0] === 1 ? member.mutedUsers.add(userId) : member.mutedUsers.delete(userId);
      await this.control('PATCH', this.path(id), {mutedUsers: [...member.mutedUsers]});
      return;
    }
    if (name === 'RelayCandidatesGathered') {
      requireValue(args.length === 6 && [0, 1, 2].includes(args[0]) && typeof args[1] === 'string' && args[1].length <= 100000 &&
        typeof args[2] === 'boolean' && args[3] === this.sessionId && typeof args[4] === 'string' && integer(args[5]), 'invalid_native_ice');
      // VoiceControlPath.Join (2) has no peer connection on this SFU; only Publish (0) and Subscribe (1) carry media.
      if (args[0] === 2) return;
      const json = JSON.parse(args[1]);
      requireValue(Array.isArray(json.candidates) && json.candidates.length <= 64, 'invalid_native_ice');
      const target = args[0] === 0 ? 'publisher' : 'subscriber';
      for (const candidate of json.candidates) await this.control('POST', this.path(id, 'ice'), {target, candidate});
      if (args[2]) await this.control('POST', this.path(id, 'ice'), {target, candidate: null});
      return;
    }
                                                                              
    throw new Error('unsupported_native_voice_event');
  }
  async tick() {
    for (const member of this.members.values()) {
      if (!member.joined || (!member.publishPending && !member.subscriptionAnswer)) continue;
      const status = await this.control('GET', this.path(member.id, 'status'), {});
      if (member.publishPending && status.publisher === 'connected') {
        member.publishPending = false;
        member.publishing = true;
        this.emit(member, 'PublishingHandshakeCompleted', [this.sessionId]);
        this.dirty = true;
      }
      if (member.subscriptionAnswer && status.subscriber === 'connected') {
        this.emit(member, 'SubscriptionHandshakeCompleted', [this.sessionId, member.subscriptionTag]);
        member.subscriptionAnswer = false;
        member.subscriptionTag = null;
        if (member.subscriptionDirty) this.dirty = true;
      }
    }
    if (!this.dirty) return;
    this.dirty = false;
    for (const member of this.members.values()) {
      if (!member.joined) continue;
      const publishers = [...this.members.values()].filter(source => source.id !== member.id && source.publishing);
      const key = publishers.map(source => `${source.id}:${source.generation}`).join(',');
      if (member.subscriptionKey === key) continue;
      if (member.subscriptionTag !== null) {member.subscriptionDirty = true; continue;}
      member.subscriptionDirty = false;
      if (!publishers.length) {
        member.subscriptionKey = '';
                                                                                    
        continue;
      }
      const offer = await this.control('POST', this.path(member.id, 'subscribe'), {publisherIds: publishers.map(source => source.id)});
      const state = offer.mapping.map(mapping => {
        const source = this.members.get(mapping.publisherId);
        return {userId: source.userId, feed: {feedId: source.nativeId, isMuted: source.muted,
          tracks: [{mid: mapping.mid, mediaType: 'audio'}]}};
      });
      member.subscriptionKey = key;
      member.subscriptionTag = this.nextTag++;
      this.emit(member, 'SubscriptionHandshakeInitiated', [offer.sdp, JSON.stringify(state), true, this.sessionId, member.subscriptionTag]);
    }
  }
}
