import http from 'node:http';
import {createHash, timingSafeEqual} from 'node:crypto';
import {createRequire} from 'node:module';
import {pathToFileURL} from 'node:url';
import {installEngine} from './browser-engine.mjs';
import {startTurn} from './turn.mjs';
import {NativeVoiceRoom} from './native-room.mjs';

const require = createRequire(import.meta.url);
// A deployed relay points RYZON_PLAYWRIGHT at the renderer's installed playwright package (C:\ryzon\render\node_modules\playwright).
const {chromium} = require(process.env.RYZON_PLAYWRIGHT || '../../render/node_modules/playwright');
const idPattern = /^[a-zA-Z0-9_-]{1,80}$/;
const positiveId = value => Number.isSafeInteger(value) && value > 0;
const validPosition = value => value === null || (Array.isArray(value) && value.length === 3 && value.every(Number.isFinite));
const fail = (status, code) => { const error = new Error(code); error.status = status; throw error; };
const hash = value => createHash('sha256').update(value).digest();

export async function startRelay({key, port = 0, executablePath, turnHost = '127.0.0.1', turnPort = 0, advertisedAddress = '127.0.0.1', onError} = {}) {
  if (typeof key !== 'string' || key.length < 32) throw new Error('A control key of at least 32 characters is required.');
  const expected = hash(`Bearer ${key}`);
  const browser = await chromium.launch({headless: true, executablePath, ignoreDefaultArgs: ['--mute-audio'], args: [
    '--autoplay-policy=no-user-gesture-required', '--disable-features=WebRtcHideLocalIpsWithMdns',
  ]});
  const page = await browser.newPage();
  await page.goto('about:blank');
  const turn = await startTurn({host: turnHost, port: turnPort, advertisedAddress});
  await page.evaluate(installEngine, {iceServers: [{urls: `stun:${turnHost}:${turn.port}`} ]});
  const rooms = new Map();
  const peerOwners = new Map();
                                                                                       
  let queue = Promise.resolve();
  const forgetPeers = prefix => {
    const removed = [];
    for (const [owner, endpoints] of peerOwners) if (owner.startsWith(prefix)) {
      removed.push(...endpoints); peerOwners.delete(owner);
    }
    for (const endpoint of removed) if (![...peerOwners.values()].some(values => values.includes(endpoint))) {
      const [ip, port] = endpoint.split(':'); turn.removePeer(ip, Number(port));
    }
  };
  const execute = async (method, body) => {
    const result = await page.evaluate(({method, body}) => window.voiceEngine[method](body), {method, body});
                                                                          
    if (result?.sdp) {
      const owner = `${body.roomId}/${body.participantId}/${method}`;
      forgetPeers(owner);
      const endpoints = [];
      for (const line of result.sdp.split(/\r?\n/)) {
        const match = line.match(/^a=candidate:\S+ \d+ udp \d+ ([\d.]+) (\d+) typ (?:host|srflx)/i);
        if (match) {turn.allowPeer(match[1], Number(match[2])); endpoints.push(`${match[1]}:${match[2]}`);}
      }
      peerOwners.set(owner, endpoints);
    }
    if (method === 'remove' || method === 'reset') forgetPeers(`${body.roomId}/${body.participantId}/`);
    if (method === 'closeRoom') forgetPeers(`${body.roomId}/`);
    return result ?? {};
  };
  const revokeRoom = room => {for (const participant of room.participants.values()) turn.revoke(participant.turnUsername);};
  async function dispatch(method, parts, body) {
    if (parts[0] !== 'rooms' || !idPattern.test(parts[1] ?? '')) fail(404, 'not_found');
    const roomId = parts[1];
    if (parts.length === 2 && method === 'POST') {
      if (rooms.has(roomId)) fail(409, 'room_exists');
      if (rooms.size >= 32) fail(429, 'room_limit');
      rooms.set(roomId, {participants: new Map(), expires: Date.now() + 300000,
        native: new NativeVoiceRoom(roomId, (method, path, body) => dispatch(method, path.split('/').filter(Boolean), body))});
      return {};
    }
    const room = rooms.get(roomId);
    if (!room) fail(404, 'room_not_found');
    if (parts.length === 2 && method === 'DELETE') {
      revokeRoom(room);
      await execute('closeRoom', {roomId});
      rooms.delete(roomId);
      return {};
    }
    if (parts.length === 2 && method === 'PATCH') {
      room.expires = Date.now() + 300000;
      for (const participant of room.participants.values()) participant.ice.expires = turn.renew(participant.turnUsername);
      return {};
    }
    if (parts[2] === 'native' && method === 'POST') {
      if (parts.length === 4 && parts[3] === 'tick') {
        await room.native.tick();
        return {events: room.native.drain()};
      }
      if (parts.length === 6 && parts[3] === 'participants' && parts[5] === 'events') {
        if (!room.participants.has(parts[4]) || typeof body.event !== 'string' || body.event.length > 100) fail(400, 'invalid_native_event');
        await room.native.handle(parts[4], body.event, body.args);
        return {events: room.native.drain()};
      }
      fail(404, 'not_found');
    }
    if (parts[2] !== 'participants' || !idPattern.test(parts[3] ?? '')) fail(404, 'not_found');
    const participantId = parts[3];
    const participant = room.participants.get(participantId);
    if (parts.length === 4 && method === 'POST') {
      if (participant) fail(409, 'participant_exists');
      if (room.participants.size >= 32) fail(429, 'participant_limit');
                                                                                    
      if (body.consented !== true || body.authorized !== true) fail(403, 'voice_not_authorized');
      if (!positiveId(body.userId) || !validPosition(body.position ?? null)) fail(400, 'invalid_participant');
      if ([...room.participants.values()].some(p => p.userId === body.userId)) fail(409, 'user_already_joined');
      if (body.muted !== undefined && typeof body.muted !== 'boolean') fail(400, 'invalid_mute');
      const blocked = body.blocked ?? [];
      if (!Array.isArray(blocked) || blocked.length > 1000 || !blocked.every(positiveId)) fail(400, 'invalid_blocks');
      const ice = turn.issueCredentials();
      try {await execute('join', {roomId, participantId, userId: body.userId, position: body.position ?? null, muted: body.muted ?? true, blocked});}
      catch (error) {turn.revoke(ice.username); throw error;}
      const configuration = {iceServers: [{urls: ice.urls, username: ice.username, credential: ice.credential}], expires: ice.expires};
      room.participants.set(participantId, {userId: body.userId, turnUsername: ice.username, ice: configuration});
      room.native.register(participantId, {...room.participants.get(participantId), muted: body.muted ?? true});
      return configuration;
    }
    if (!participant) fail(404, 'participant_not_found');
    if (parts.length === 4 && method === 'DELETE') {
      turn.revoke(participant.turnUsername);
      await execute('remove', {roomId, participantId});
      room.participants.delete(participantId);
      room.native.unregister(participantId);
      return {};
    }
    if (parts.length === 4 && method === 'PATCH') {
      if (body.consented === false || body.authorized === false) {
        turn.revoke(participant.turnUsername);
        await execute('remove', {roomId, participantId});
        room.participants.delete(participantId);
        room.native.unregister(participantId);
        return {};
      }
      if (body.position !== undefined && !validPosition(body.position)) fail(400, 'invalid_position');
      if (body.muted !== undefined && typeof body.muted !== 'boolean') fail(400, 'invalid_mute');
      if (body.blocked !== undefined && (!Array.isArray(body.blocked) || body.blocked.length > 1000 || !body.blocked.every(positiveId))) fail(400, 'invalid_blocks');
      if (body.mutedUsers !== undefined && (!Array.isArray(body.mutedUsers) || body.mutedUsers.length > 1000 || !body.mutedUsers.every(positiveId))) fail(400, 'invalid_mutes');
      const updated = await execute('update', {roomId, participantId, position: body.position, muted: body.muted, blocked: body.blocked, mutedUsers: body.mutedUsers});
      room.native.update(participantId, body);
      return updated;
    }
    if (parts.length !== 5) fail(404, 'not_found');
    const operation = parts[4];
    if (operation === 'status' && method === 'GET') return execute('status', {roomId, participantId});
    if (method !== 'POST') fail(405, 'method_not_allowed');
    if (operation === 'reset') {
      await execute('reset', {roomId, participantId});
      turn.revoke(participant.turnUsername);
      const ice = turn.issueCredentials();
      participant.turnUsername = ice.username;
      participant.ice = {iceServers: [{urls: ice.urls, username: ice.username, credential: ice.credential}], expires: ice.expires};
      room.native.update(participantId, {muted: true});
      return participant.ice;
    }
    if (operation === 'turn') {
      participant.ice.expires = turn.renew(participant.turnUsername);
      return participant.ice;
    }
    if (operation === 'ice') {
      const c = body.candidate;
      if (!['publisher', 'subscriber'].includes(body.target) || (c !== null && (!c || typeof c !== 'object' ||
        typeof c.candidate !== 'string' || c.candidate.length > 2048 || typeof c.sdpMid !== 'string' || c.sdpMid.length > 32 ||
        !Number.isInteger(c.sdpMLineIndex) || c.sdpMLineIndex < 0 || c.sdpMLineIndex > 31))) fail(400, 'invalid_ice_candidate');
      return execute('ice', {roomId, participantId, target: body.target,
        candidate: c === null ? null : {candidate: c.candidate, sdpMid: c.sdpMid, sdpMLineIndex: c.sdpMLineIndex}});
    }
    if (operation === 'publish' || operation === 'answer') {
      if (typeof body.sdp !== 'string' || body.sdp.length > 100000 || !body.sdp.startsWith('v=0')) fail(400, 'invalid_sdp');
      return execute(operation, {roomId, participantId, sdp: body.sdp});
    }
    if (operation === 'subscribe') {
      if (!Array.isArray(body.publisherIds) || body.publisherIds.length < 1 || body.publisherIds.length > 31 ||
        new Set(body.publisherIds).size !== body.publisherIds.length ||
        body.publisherIds.some(id => !room.participants.has(id) || id === participantId)) fail(400, 'invalid_publishers');
      return execute('subscribe', {roomId, participantId, publisherIds: body.publisherIds});
    }
    fail(404, 'not_found');
  }
  const server = http.createServer(async (request, response) => {
    response.setHeader('Content-Type', 'application/json');
    response.setHeader('Cache-Control', 'no-store');
    try {
      if (!timingSafeEqual(expected, hash(request.headers.authorization ?? ''))) fail(401, 'unauthorized');
      if (request.headers.origin) fail(403, 'browser_control_forbidden');
      let size = 0;
      const chunks = [];
      for await (const chunk of request) {
        size += chunk.length;
        if (size > 131072) fail(413, 'body_too_large');
        chunks.push(chunk);
      }
      let body;
      try { body = JSON.parse(Buffer.concat(chunks).toString() || '{}'); } catch { fail(400, 'invalid_json'); }
      if (!body || typeof body !== 'object' || Array.isArray(body)) fail(400, 'invalid_json');
      const parts = new URL(request.url, 'http://localhost').pathname.split('/').filter(Boolean);
      const work = queue.then(() => dispatch(request.method, parts, body));
      queue = work.catch(() => {});
      const result = await work;
      response.writeHead(200).end(JSON.stringify(result));
    } catch (error) {
      onError?.(error);
                                                                   
      response.writeHead(error.status ?? 422).end(JSON.stringify({error: error.status ? error.message : 'voice_operation_failed'}));
    }
  });
  server.requestTimeout = 15000;
  server.headersTimeout = 10000;
  try {
    await new Promise((resolve, reject) => { server.once('error', reject); server.listen(port, '127.0.0.1', resolve); });
  } catch (error) { await turn.close(); await browser.close(); throw error; }
  const timer = setInterval(() => {
    queue = queue.then(async () => {
      for (const [id, room] of rooms) if (room.expires < Date.now()) {
        revokeRoom(room);
        await execute('closeRoom', {roomId: id});
        rooms.delete(id);
      }
    }).catch(() => {});
  }, 10000);
  timer.unref();
  return {port: server.address().port, browser, turnStats: () => turn.stats(), async close() {
    clearInterval(timer);
    await new Promise(resolve => server.close(resolve));
    await queue;
    await turn.close();
    await browser.close();
  }};
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  const relay = await startRelay({key: process.env.RYZON_VOICE_CONTROL_KEY,
    port: Number(process.env.RYZON_VOICE_PORT ?? 5210), executablePath: process.env.RYZON_CHROMIUM_PATH,
    turnHost: process.env.RYZON_VOICE_TURN_BIND ?? '127.0.0.1', turnPort: Number(process.env.RYZON_VOICE_TURN_PORT ?? 0),
    advertisedAddress: process.env.RYZON_VOICE_TURN_ADDRESS ?? '127.0.0.1'});
  console.log(`Voice relay control listening on 127.0.0.1:${relay.port}; native RCC integration is required.`);
  for (const signal of ['SIGINT', 'SIGTERM']) process.once(signal, async () => { await relay.close(); process.exit(0); });
}
