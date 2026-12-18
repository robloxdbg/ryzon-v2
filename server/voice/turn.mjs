                                                                                
                                                                         
                                                                              
import dgram from 'node:dgram';
import net from 'node:net';
import {createHash, createHmac, randomBytes, timingSafeEqual} from 'node:crypto';

const MAGIC = 0x2112a442;
const realm = 'ryzon-voice';
const A = {username: 6, integrity: 8, error: 9, channel: 12, lifetime: 13, peer: 18,
  data: 19, realm: 20, nonce: 21, relayed: 22, transport: 25, mapped: 32, fingerprint: 0x8028};
function attribute(type, bytes) {
  const result = Buffer.alloc(4 + Math.ceil(bytes.length / 4) * 4);
  result.writeUInt16BE(type); result.writeUInt16BE(bytes.length, 2); bytes.copy(result, 4);
  return result;
}
function integer(value) { const bytes = Buffer.alloc(4); bytes.writeUInt32BE(value); return bytes; }
function address(ip, port) {
  const bytes = Buffer.alloc(8); bytes[1] = 1; bytes.writeUInt16BE(port ^ (MAGIC >>> 16), 2);
  ip.split('.').forEach((n, i) => { bytes[i + 4] = Number(n) ^ ((MAGIC >>> (24 - 8 * i)) & 255); });
  return bytes;
}
function decodeAddress(value) {
  if (!value || value.length !== 8 || value[1] !== 1) return null;
  return {address: [...value.subarray(4)].map((n, i) => n ^ ((MAGIC >>> (24 - 8 * i)) & 255)).join('.'),
    port: value.readUInt16BE(2) ^ (MAGIC >>> 16)};
}
function crc32(bytes) {
  let crc = 0xffffffff;
  for (const byte of bytes) { crc ^= byte; for (let j = 0; j < 8; ++j) crc = (crc >>> 1) ^ (crc & 1 ? 0xedb88320 : 0); }
  return (crc ^ 0xffffffff) >>> 0;
}
function packet(method, messageClass, transaction, attributes, key) {
  const body = Buffer.concat(attributes);
  const header = Buffer.alloc(20);
  header.writeUInt16BE((method & 15) | ((method & 0x70) << 1) | ((method & 0xf80) << 2) |
    ((messageClass & 1) << 4) | ((messageClass & 2) << 7));
  header.writeUInt16BE(body.length + (key ? 24 : 0), 2);
  header.writeUInt32BE(MAGIC, 4); transaction.copy(header, 8);
  let result = Buffer.concat([header, body]);
  if (key) result = Buffer.concat([result, attribute(A.integrity, createHmac('sha1', key).update(result).digest())]);
  result.writeUInt16BE(result.length - 20 + 8, 2);
  return Buffer.concat([result, attribute(A.fingerprint, integer((crc32(result) ^ 0x5354554e) >>> 0))]);
}
function parse(bytes) {
  if (bytes.length < 20 || bytes[0] & 0xc0 || bytes.readUInt32BE(4) !== MAGIC) return null;
  const length = bytes.readUInt16BE(2);
  if (length % 4 || bytes.length !== length + 20) return null;
  const type = bytes.readUInt16BE();
  const attrs = [];
  for (let offset = 20; offset < bytes.length;) {
    if (offset + 4 > bytes.length) return null;
    const kind = bytes.readUInt16BE(offset), size = bytes.readUInt16BE(offset + 2);
    if (offset + 4 + size > bytes.length) return null;
    attrs.push({type: kind, offset, value: bytes.subarray(offset + 4, offset + 4 + size)});
    offset += 4 + Math.ceil(size / 4) * 4;
  }
  const fingerprint = attrs.find(a => a.type === A.fingerprint);
  if (fingerprint && (fingerprint.value.length !== 4 || fingerprint.offset + 8 !== bytes.length ||
    fingerprint.value.readUInt32BE() !== ((crc32(bytes.subarray(0, fingerprint.offset)) ^ 0x5354554e) >>> 0))) return null;
  return {method: (type & 15) | ((type >>> 1) & 0x70) | ((type >>> 2) & 0xf80),
    messageClass: ((type >>> 4) & 1) | ((type >>> 7) & 2), transaction: bytes.subarray(8, 20), attrs};
}

export async function startTurn({host = '127.0.0.1', port = 0, advertisedAddress = '127.0.0.1'} = {}) {
  if (net.isIP(advertisedAddress) !== 4) throw new Error('TURN requires an explicit IPv4 advertised address.');
  const socket = dgram.createSocket('udp4');
  const allocations = new Map(), credentials = new Map(), peers = new Set();
  const nonceKey = randomBytes(32);
  const stats = {allocations: 0, authenticatedRequests: 0, deniedPeers: 0, forwardedPackets: 0};
  const endpoint = info => `${info.address}:${info.port}`;
  const get = (message, type) => message.attrs.find(a => a.type === type)?.value;
  const nonce = info => {
    const bucket = Math.floor(Date.now() / 600000);
    return `${bucket}:${createHmac('sha256', nonceKey).update(`${bucket}:${endpoint(info)}`).digest('base64url')}`;
  };
  const nonceValid = (text, info) => {
    const [bucket] = text.split(':');
    if (!/^\d{1,12}$/.test(bucket) || Math.abs(Number(bucket) - Math.floor(Date.now() / 600000)) > 1) return false;
    const expected = Buffer.from(`${bucket}:${createHmac('sha256', nonceKey).update(`${bucket}:${endpoint(info)}`).digest('base64url')}`);
    const actual = Buffer.from(text);
    return actual.length === expected.length && timingSafeEqual(actual, expected);
  };
  function send(bytes, info) { socket.send(bytes, info.port, info.address, () => {}); }
  function error(message, info, code, key) {
    const bytes = Buffer.from([0, 0, Math.floor(code / 100), code % 100]);
    const attributes = [attribute(A.error, bytes)];
    if (code === 401 || code === 438) attributes.push(attribute(A.realm, Buffer.from(realm)), attribute(A.nonce, Buffer.from(nonce(info))));
    send(packet(message.method, 3, message.transaction, attributes, key), info);
  }
  function authenticate(bytes, message, info) {
    const username = get(message, A.username)?.toString();
    const credential = credentials.get(username);
    const integrity = message.attrs.find(a => a.type === A.integrity);
    if (!integrity || !credential || credential.expires < Date.now() || get(message, A.realm)?.toString() !== realm) {
      error(message, info, 401); return null;
    }
    if (!nonceValid(get(message, A.nonce)?.toString() ?? '', info)) {error(message, info, 438); return null;}
    const input = Buffer.from(bytes.subarray(0, integrity.offset));
    input.writeUInt16BE(integrity.offset + 24 - 20, 2);
    const expected = createHmac('sha1', credential.key).update(input).digest();
    if (integrity.value.length !== expected.length || !timingSafeEqual(expected, integrity.value)) {
      error(message, info, 401); return null;
    }
                                                                                           
    if (message.attrs.some(a => a.offset > integrity.offset && a.type !== A.fingerprint)) {
      error(message, info, 400, credential.key); return null;
    }
    ++stats.authenticatedRequests;
    return {username, ...credential};
  }
  function closeAllocation(id) {
    const allocation = allocations.get(id);
    if (!allocation) return;
    allocations.delete(id);
    allocation.socket.close();
  }
  function budget(allocation, bytes) {
    const second = Math.floor(Date.now() / 1000);
    if (allocation.second !== second) { allocation.second = second; allocation.bytes = 0; allocation.packets = 0; }
    allocation.bytes += bytes; ++allocation.packets;
    return allocation.bytes <= 262144 && allocation.packets <= 1000;
  }
  function allowed(allocation, peer) {
    return peer && peers.has(endpoint(peer)) && (allocation.permissions.get(peer.address) ?? 0) > Date.now();
  }
  function forward(allocation, data, peer) {
    if (!allowed(allocation, peer) || !budget(allocation, data.length)) {++stats.deniedPeers; return;}
    allocation.socket.send(data, peer.port, peer.address, () => {});
    ++stats.forwardedPackets;
  }
  async function handle(bytes, info) {
    const id = endpoint(info);
    let allocation = allocations.get(id);
    if (bytes.length >= 4 && (bytes[0] & 0xc0) === 0x40) {
      const channel = allocation?.channels.get(bytes.readUInt16BE());
      const size = bytes.readUInt16BE(2);
      if (channel && channel.expires > Date.now() && size <= bytes.length - 4) forward(allocation, bytes.subarray(4, 4 + size), channel);
      return;
    }
    const message = parse(bytes);
    if (!message) return;
    if (message.method === 6 && message.messageClass === 1) {
      const data = get(message, A.data);
      if (allocation && data) forward(allocation, data, decodeAddress(get(message, A.peer)));
      return;
    }
    if (message.messageClass !== 0) return;
    if (message.method === 1) {
      send(packet(1, 2, message.transaction, [attribute(A.mapped, address(info.address, info.port))]), info);
      return;
    }
    const auth = authenticate(bytes, message, info);
    if (!auth) return;
    if (allocation && allocation.username !== auth.username) {error(message, info, 441, auth.key); return;}
    if (message.method === 3) {
      const transport = get(message, A.transport);
      if (transport?.length !== 4 || transport[0] !== 17) {error(message, info, 442, auth.key); return;}
      if (!allocation) {
        if (allocations.size >= 64 || [...allocations.values()].filter(a => a.username === auth.username).length >= 4) {error(message, info, 486, auth.key); return;}
        const relaySocket = dgram.createSocket('udp4');
        allocation = {socket: relaySocket, username: auth.username, permissions: new Map(), channels: new Map(), expires: Date.now() + 300000};
                                                                                              
        allocations.set(id, allocation);
        try {
          await new Promise((resolve, reject) => {relaySocket.once('error', reject); relaySocket.bind(0, host, resolve);});
        } catch {closeAllocation(id); error(message, info, 508, auth.key); return;}
        relaySocket.on('error', () => closeAllocation(id));
        relaySocket.on('message', (data, peer) => {
          if (!allowed(allocation, peer) || !budget(allocation, data.length)) return;
          const channel = [...allocation.channels.entries()].find(([, c]) => c.address === peer.address && c.port === peer.port && c.expires > Date.now());
          if (channel) {
            const header = Buffer.alloc(4); header.writeUInt16BE(channel[0]); header.writeUInt16BE(data.length, 2);
            send(Buffer.concat([header, data]), info);
          } else send(packet(7, 1, randomBytes(12), [attribute(A.peer, address(peer.address, peer.port)), attribute(A.data, data)]), info);
          ++stats.forwardedPackets;
        });
        ++stats.allocations;
      }
      if (!allocation.socket.address().port) return;
      send(packet(3, 2, message.transaction, [attribute(A.lifetime, integer(300)),
        attribute(A.relayed, address(advertisedAddress, allocation.socket.address().port)),
        attribute(A.mapped, address(info.address, info.port))], auth.key), info);
      return;
    }
    if (!allocation) {error(message, info, 437, auth.key); return;}
    if (message.method === 4) {
      const lifetime = get(message, A.lifetime);
      if (lifetime && lifetime.length !== 4) {error(message, info, 400, auth.key); return;}
      const seconds = lifetime ? Math.min(300, lifetime.readUInt32BE()) : 300;
      allocation.expires = Math.min(auth.expires, Date.now() + seconds * 1000);
      send(packet(4, 2, message.transaction, [attribute(A.lifetime, integer(seconds))], auth.key), info);
      if (seconds === 0) closeAllocation(id);
      return;
    }
    if (message.method === 8 || message.method === 9) {
      const targets = message.attrs.filter(a => a.type === A.peer).map(a => decodeAddress(a.value));
      if (!targets.length || targets.some(peer => !peer || ![...peers].some(endpoint => endpoint.startsWith(peer.address + ':')))) {
        ++stats.deniedPeers; error(message, info, 403, auth.key); return;
      }
      if (message.method === 9) {
        const channel = get(message, A.channel);
        const number = channel?.length === 4 ? channel.readUInt16BE() : 0;
        const peer = targets[0];
        const previous = allocation.channels.get(number);
        if (targets.length !== 1 || number < 0x4000 || number > 0x7fff || !peers.has(endpoint(peer)) ||
          (previous && (previous.address !== peer.address || previous.port !== peer.port)) ||
          [...allocation.channels.entries()].some(([n, c]) => n !== number && c.address === peer.address && c.port === peer.port)) {
          error(message, info, 400, auth.key); return;
        }
        allocation.channels.set(number, {...peer, expires: Date.now() + 600000});
      }
      for (const peer of targets) allocation.permissions.set(peer.address, Date.now() + 300000);
      send(packet(message.method, 2, message.transaction, [], auth.key), info);
      return;
    }
    error(message, info, 400, auth.key);
  }
                                                                                     
  let queue = Promise.resolve();
  let pending = 0, second = 0, requests = 0;
  socket.on('message', (bytes, info) => {
    const now = Math.floor(Date.now() / 1000);
    if (now !== second) {second = now; requests = 0;}
    if (bytes.length > 65507 || pending >= 256 || ++requests > 20000) return;
    ++pending;
    queue = queue.then(() => handle(bytes, info)).catch(() => {}).finally(() => {--pending;});
  });
  await new Promise((resolve, reject) => {socket.once('error', reject); socket.bind(port, host, resolve);});
  const timer = setInterval(() => {
    for (const [id, allocation] of allocations) if (allocation.expires < Date.now() || !credentials.has(allocation.username)) closeAllocation(id);
    for (const [id, credential] of credentials) if (credential.expires < Date.now()) credentials.delete(id);
  }, 1000);
  timer.unref();
  return {
    port: socket.address().port,
    issueCredentials(ttlSeconds = 300) {
      if (credentials.size >= 128) throw new Error('turn_credential_limit');
      const username = randomBytes(18).toString('base64url');
      const credential = randomBytes(24).toString('base64url');
      const expires = Date.now() + Math.min(3600, Math.max(30, ttlSeconds)) * 1000;
      credentials.set(username, {key: createHash('md5').update(`${username}:${realm}:${credential}`).digest(), expires});
      return {username, credential, urls: [`turn:${advertisedAddress}:${socket.address().port}?transport=udp`], expires};
    },
    revoke(username) {credentials.delete(username); for (const [id, a] of allocations) if (a.username === username) closeAllocation(id);},
    renew(username) {const c = credentials.get(username); if (!c) throw new Error('turn_credentials_expired'); c.expires = Date.now() + 300000; return c.expires;},
    allowPeer(ip, port) {if (net.isIP(ip) !== 4 || !Number.isInteger(port) || port < 1 || port > 65535) throw new Error('invalid_media_peer'); peers.add(`${ip}:${port}`);},
    removePeer(ip, port) {peers.delete(`${ip}:${port}`);},
    stats() {return {...stats, activeAllocations: allocations.size, allowedPeers: peers.size};},
    async close() {clearInterval(timer); await queue; for (const id of [...allocations.keys()]) closeAllocation(id); await new Promise(resolve => socket.close(resolve));},
  };
}
