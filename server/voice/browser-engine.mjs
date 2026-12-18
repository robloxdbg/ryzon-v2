                                                                                 
export function installEngine(configuration) {
  const rooms = new Map();
  let audio;
  let silentOutput;
  const context = async () => {
    audio ??= new AudioContext({sampleRate: 48000});
    if (!silentOutput) {
      silentOutput = audio.createGain();
      silentOutput.gain.value = 0;
      silentOutput.connect(audio.destination);
    }
    if (audio.state === 'suspended') await audio.resume();
    return audio;
  };
  const lookup = (roomId, participantId) => {
    const room = rooms.get(roomId);
    const participant = room?.get(participantId);
    if (!participant) throw new Error('participant_not_found');
    return {room, participant};
  };
  function allowed(source, target) {
    if (source.id === target.id || source.muted || !source.position || !target.position) return false;
    if (target.mutedUsers.includes(source.userId)) return false;
    if (source.blocked.includes(target.userId) || target.blocked.includes(source.userId)) return false;
    const distance = Math.hypot(...source.position.map((v, i) => v - target.position[i]));
    return distance <= 80;
  }
  function refresh(room) {
    for (const target of room.values()) {
      for (const route of target.routes) {
        const source = room.get(route.publisherId);
        route.gain.gain.value = source && allowed(source, target) ? 1 : 0;
      }
    }
  }
  function closeRoutes(participant) {
    participant.subscriber?.close();
    participant.subscriber = null;
    for (const route of participant.routes) {
      route.source.disconnect();
      route.gain.disconnect();
      route.stream.getTracks().forEach(track => track.stop());
    }
    participant.routes = [];
  }
  async function gather(pc) {
    if (pc.iceGatheringState === 'complete') return;
    await new Promise((resolve, reject) => {
      const done = () => {
        if (pc.iceGatheringState !== 'complete') return;
        clearTimeout(timer);
        pc.removeEventListener('icegatheringstatechange', done);
        resolve();
      };
      const timer = setTimeout(() => {
        pc.removeEventListener('icegatheringstatechange', done);
        reject(new Error('ice_gathering_timeout'));
      }, 10000);
      pc.addEventListener('icegatheringstatechange', done);
      done();
    });
  }
  const peer = () => new RTCPeerConnection({bundlePolicy: 'max-bundle', ...configuration});
  async function remove({roomId, participantId}) {
    const {room, participant} = lookup(roomId, participantId);
                                                             
    for (const target of room.values()) {
      for (const route of target.routes) {
        if (route.publisherId === participantId) route.gain.gain.value = 0;
      }
    }
    closeRoutes(participant);
    participant.publisher?.close();
    participant.playback?.pause();
    if (participant.playback) participant.playback.srcObject = null;
    participant.track?.stop();
    room.delete(participantId);
    if (!room.size) rooms.delete(roomId);
  }
  window.voiceEngine = {
    async join({roomId, participantId, userId, position, muted, blocked}) {
      let room = rooms.get(roomId);
      if (!room) rooms.set(roomId, room = new Map());
      if (room.has(participantId)) throw new Error('participant_exists');
      room.set(participantId, {id: participantId, userId, position, muted, blocked, mutedUsers: [], routes: [], pendingIce: {publisher: [], subscriber: []}});
      return {};
    },
    async update({roomId, participantId, position, muted, blocked, mutedUsers}) {
      const {room, participant} = lookup(roomId, participantId);
      if (position !== undefined) participant.position = position;
      if (muted !== undefined) participant.muted = muted;
      if (blocked !== undefined) participant.blocked = blocked;
      if (mutedUsers !== undefined) participant.mutedUsers = mutedUsers;
      refresh(room);
      return {};
    },
    async publish({roomId, participantId, sdp}) {
      const {participant} = lookup(roomId, participantId);
      if (participant.publisher) throw new Error('publisher_exists');
      const pc = peer();
      participant.publisher = pc;
      pc.ontrack = event => {
        if (event.track.kind !== 'audio') return;
        participant.track = event.track;
                                                                                  
        const playback = participant.playback = new Audio();
        playback.srcObject = new MediaStream([event.track]);
        playback.volume = 0;
        playback.play().catch(() => {});
      };
      try {
        await pc.setRemoteDescription({type: 'offer', sdp});
        for (const candidate of participant.pendingIce.publisher.splice(0)) await pc.addIceCandidate(candidate);
        if (pc.getTransceivers().length !== 1 || !participant.track) throw new Error('one_audio_track_required');
        await pc.setLocalDescription(await pc.createAnswer());
        await gather(pc);
        return {type: 'answer', sdp: pc.localDescription.sdp};
      } catch (error) {
        pc.close();
        participant.playback?.pause();
        if (participant.playback) participant.playback.srcObject = null;
        participant.publisher = null;
        participant.track = null;
        throw error;
      }
    },
    async subscribe({roomId, participantId, publisherIds}) {
      const {room, participant} = lookup(roomId, participantId);
      closeRoutes(participant);
      const pc = peer();
      participant.subscriber = pc;
      try {
        const ctx = await context();
        for (const id of publisherIds) {
          const sourceParticipant = room.get(id);
          if (!sourceParticipant?.track || id === participantId) throw new Error('publisher_not_found');
          const source = ctx.createMediaStreamSource(new MediaStream([sourceParticipant.track]));
          const gain = ctx.createGain();
          gain.gain.value = allowed(sourceParticipant, participant) ? 1 : 0;
          const destination = ctx.createMediaStreamDestination();
          source.connect(gain).connect(destination);
          gain.connect(silentOutput);
          const stream = destination.stream;
          const transceiver = pc.addTransceiver(stream.getAudioTracks()[0], {direction: 'sendonly', streams: [stream]});
          participant.routes.push({publisherId: id, source, gain, stream, transceiver});
        }
        await pc.setLocalDescription(await pc.createOffer());
        await gather(pc);
        const sections = pc.localDescription.sdp.split(/\r?\nm=/).slice(1);
        const mapping = participant.routes.map((route, i) => ({
          publisherId: route.publisherId,
          userId: room.get(route.publisherId).userId,
          mid: route.transceiver.mid,
          ssrc: Number(sections[i]?.match(/(?:^|\r?\n)a=ssrc:(\d+)/)?.[1]) || null,
        }));
        if (mapping.some(item => item.ssrc === null)) throw new Error('ssrc_mapping_missing');
        return {type: 'offer', sdp: pc.localDescription.sdp, mapping};
      } catch (error) {
        closeRoutes(participant);
        throw error;
      }
    },
    async answer({roomId, participantId, sdp}) {
      const {participant} = lookup(roomId, participantId);
      if (!participant.subscriber) throw new Error('subscription_not_found');
      await participant.subscriber.setRemoteDescription({type: 'answer', sdp});
      for (const candidate of participant.pendingIce.subscriber.splice(0)) await participant.subscriber.addIceCandidate(candidate);
      return {};
    },
    async ice({roomId, participantId, target, candidate}) {
      const {participant} = lookup(roomId, participantId);
      const pc = participant[target];
      if (pc?.remoteDescription) await pc.addIceCandidate(candidate);
      else {
        if (participant.pendingIce[target].length >= 64) throw new Error('ice_queue_full');
        participant.pendingIce[target].push(candidate);
      }
      return {};
    },
    async reset({roomId, participantId}) {
      const {room, participant} = lookup(roomId, participantId);
      for (const target of room.values()) {
        for (const route of target.routes) if (route.publisherId === participantId) route.gain.gain.value = 0;
      }
      closeRoutes(participant);
      participant.publisher?.close();
      participant.publisher = null;
      participant.playback?.pause();
      if (participant.playback) participant.playback.srcObject = null;
      participant.track?.stop();
      participant.track = null;
      participant.muted = true;
      participant.pendingIce = {publisher: [], subscriber: []};
      return {};
    },
    remove,
    async closeRoom({roomId}) {
      const room = rooms.get(roomId);
      if (room) for (const id of [...room.keys()]) await remove({roomId, participantId: id});
      return {};
    },
    async status({roomId, participantId}) {
      const {participant} = lookup(roomId, participantId);
      const stats = participant.publisher ? [...(await participant.publisher.getStats()).values()] : [];
      return {publisher: participant.publisher?.connectionState ?? null,
        subscriber: participant.subscriber?.connectionState ?? null, routes: participant.routes.length,
        muted: participant.muted,
        audioState: audio?.state, audioTime: audio?.currentTime,
        trackMuted: participant.track?.muted,
        gains: participant.routes.map(route => route.gain.gain.value),
        inbound: stats.filter(s => s.type === 'inbound-rtp' && s.kind === 'audio').map(s => ({packets: s.packetsReceived, bytes: s.bytesReceived, samples: s.totalSamplesReceived, energy: s.totalAudioEnergy}))};
    },
  };
}
