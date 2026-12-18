"use strict";
const zlib = require('zlib');
const MAX_ASSET = 40 * 1024 * 1024;
const DEFAULT_BASE = 'https://assetdelivery.good3d.xyz';
async function get(id, { fetchImpl = globalThis.fetch, base = process.env.RENDER_ASSET_FALLBACK_BASE ?? DEFAULT_BASE } = {}) {
  if (!base) throw Error('Fallback asset delivery is disabled');
  if (!/^\d+$/.test(String(id))) throw Error('Invalid fallback asset id');
  const origin = new URL(base);
  if (origin.protocol !== 'https:' || origin.username || origin.password || origin.port && origin.port !== '443') throw Error('Fallback asset delivery must use HTTPS');
  let url = new URL('/v1/asset/', origin); url.searchParams.set('id', String(id));
  for (let hop = 0; hop < 6; hop++) {
    if (url.protocol !== 'https:' || url.username || url.password || url.port && url.port !== '443' ||
        !(url.hostname === origin.hostname || url.hostname.endsWith('.rbxcdn.com') || url.hostname === 'assetdelivery.roblox.com' || url.hostname === 'contentdelivery.roblox.com')) throw Error('Unsupported fallback asset redirect');
                                                                                
                                                                        
    const response = await fetchImpl(url.href, { redirect: 'manual', credentials: 'omit', signal: AbortSignal.timeout(20000),
      headers: { 'User-Agent': 'Roblox/WinInetRobloxApp', Accept: '*/*' } });
    if (response.status >= 300 && response.status < 400 && response.headers.get('location')) {
      url = new URL(response.headers.get('location'), url); continue;
    }
    if (!response.ok) throw Error('Fallback asset delivery HTTP ' + response.status);
    if (/^text\/html(?:;|$)/i.test(response.headers.get('content-type') || '')) throw Error('Fallback returned an HTML page');
    if (Number(response.headers.get('content-length')) > MAX_ASSET) throw Error('Fallback asset exceeds the size limit');
    const chunks = []; let length = 0;
    for await (const chunk of response.body || []) {
      length += chunk.length;
      if (length > MAX_ASSET) throw Error('Fallback asset exceeds the size limit');
      chunks.push(Buffer.from(chunk));
    }
    let bytes = Buffer.concat(chunks);
    if (bytes[0] === 0x1f && bytes[1] === 0x8b) bytes = zlib.gunzipSync(bytes, { maxOutputLength: MAX_ASSET });
    if (!bytes.length) throw Error('Fallback returned an empty asset');
    const head = bytes.toString('utf8', 0, 256).trimStart();
    if (/^(?:<!doctype html|<html)/i.test(head)) throw Error('Fallback returned an HTML page');
    if (head.startsWith('{')) {
      let json; try { json = JSON.parse(bytes.toString('utf8')); } catch {}
      if (Array.isArray(json?.errors) && json.errors.length) throw Error('Fallback returned an asset error');
    }
    return bytes;
  }
  throw Error('Fallback asset redirect limit reached');
}
module.exports = { get, DEFAULT_BASE, MAX_ASSET };
