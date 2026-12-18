'use strict';



const fs = require('fs'); const path = require('path'); const zlib = require('zlib');

const CACHE = process.env.RENDER_CACHE || path.join(__dirname, '..', 'cache');
const inflight = new Map();
const audits = new (require('node:async_hooks').AsyncLocalStorage)();





const ASSET_BASE = (process.env.RENDER_ASSET_BASE || '').replace(/\/$/, '');
const ASSET_BOTAUTH = process.env.RENDER_ASSET_BOTAUTH || '';

let _cookie;
function authHeaders() {
  if (_cookie === undefined) {
    try { _cookie = process.env.RBX_COOKIE_FILE ? fs.readFileSync(process.env.RBX_COOKIE_FILE, 'utf8').trim().replace(/^\.ROBLOSECURITY=/, '').replace(/;$/, '') : ''; if (/[\r\n;]/.test(_cookie)) throw new Error('Cookie file must contain one value'); } catch { _cookie = ''; }
  }
  return _cookie ? { Cookie: '.ROBLOSECURITY=' + _cookie } : {};
}

function idOf(url) {
  if (typeof url === 'number') return String(url);
  const s = String(url || '').replace(/\s+/g, ''); 
  let m = s.match(/[?&]id=(\d+)/i) || s.match(/rbxassetid:\/\/(\d+)/i) || s.match(/^(\d+)$/) || s.match(/\/asset\/(\d+)/);
  return m ? m[1] : null;
}

async function getUntracked(urlOrId) {
  const id = idOf(urlOrId); if (!id) throw new Error('not an asset id: ' + urlOrId);
  const local = path.join(CACHE, 'local', id + '.bin'); if (fs.existsSync(local)) return fs.readFileSync(local);
  const file = path.join(CACHE, 'assets', id + '.bin'); if (fs.existsSync(file)) return fs.readFileSync(file);
  if (inflight.has(id)) return inflight.get(id);
  const p = (async () => {
    try {
    if (process.env.RENDER_ASSET_CONTENT_BASE) {
      const base = process.env.RENDER_ASSET_CONTENT_BASE.replace(/\/$/, '');
      let res = await fetch(`${base}/${id}`);
      if (res.status === 503 && process.env.RENDER_ASSET_CONTENT_FALLBACK_BASE) {
        const fallback = process.env.RENDER_ASSET_CONTENT_FALLBACK_BASE.replace(/\/$/, '');
        res = await fetch(`${fallback}/${id}`);
      }
      if (!res.ok) throw new Error('asset ' + id + ' http ' + res.status);
      let buf = Buffer.from(await res.arrayBuffer());
      if (buf[0] === 0x1f && buf[1] === 0x8b) buf = zlib.gunzipSync(buf);
      fs.mkdirSync(path.dirname(file), { recursive: true }); fs.writeFileSync(file, buf);
      return buf;
    }
    if (ASSET_BASE) {
      
      const res = await fetch(`${ASSET_BASE}/asset/?id=${id}`, { headers: ASSET_BOTAUTH ? { 'bot-auth': ASSET_BOTAUTH } : {} });
      if (!res.ok) throw new Error('asset ' + id + ' http ' + res.status);
      let buf = Buffer.from(await res.arrayBuffer());
      if (buf[0] === 0x1f && buf[1] === 0x8b) buf = zlib.gunzipSync(buf);
      fs.mkdirSync(path.dirname(file), { recursive: true }); fs.writeFileSync(file, buf);
      return buf;
    }
    
    
    
    
    if (!authHeaders().Cookie) {
      // assetdelivery now answers 401 to anonymous callers, so ask the mirror first and skip a wasted round trip
      try {
        const buf = await require('./assetDeliveryFallback').get(id);
        fs.mkdirSync(path.dirname(file), { recursive: true }); fs.writeFileSync(file, buf);
        return buf;
      } catch {}
    }
    const url = 'https://assetdelivery.roblox.com/v2/assetId/' + id;
    let meta = await fetch(url, { headers: authHeaders(), redirect: 'error' }).then(r => r.json());
    const loc = meta?.locations?.[0]?.location; if (!loc) throw new Error('asset ' + id + ': ' + JSON.stringify(meta?.errors || meta).slice(0, 200));
    const res = await fetch(loc); if (!res.ok) throw new Error('asset ' + id + ' http ' + res.status);
    let buf = Buffer.from(await res.arrayBuffer());
    if (buf[0] === 0x1f && buf[1] === 0x8b) buf = zlib.gunzipSync(buf);
    fs.mkdirSync(path.dirname(file), { recursive: true }); fs.writeFileSync(file, buf);
    fs.writeFileSync(path.join(CACHE, 'assets', id + '.json'), JSON.stringify({ assetTypeId: meta.assetTypeId }));
    return buf;
    } catch (primaryError) {
      if (['EACCES', 'EPERM', 'ENOSPC'].includes(primaryError?.code)) throw primaryError;
      const buf = await require('./assetDeliveryFallback').get(id);
      fs.mkdirSync(path.dirname(file), { recursive: true }); fs.writeFileSync(file, buf);
      console.warn('asset', id, 'fetched from fallback asset delivery');
      return buf;
    }
  })();
  inflight.set(id, p); try { return await p; } finally { inflight.delete(id); }
}

async function get(urlOrId) {
  try { return await getUntracked(urlOrId); }
  catch (error) { audits.getStore()?.add(idOf(urlOrId) || String(urlOrId)); throw error; }
}

async function withAssetAudit(fn) {
  const missing = new Set();
  return audits.run(missing, async () => {
    const value = await fn();
    if (missing.size) {
      const error = new Error('Required asset data unavailable: ' + [...missing].join(', '));
      error.code = 'ASSET_UNAVAILABLE'; error.statusCode = 503; error.assets = [...missing];
      throw error;
    }
    return value;
  });
}

function typeOf(id) { try { return JSON.parse(fs.readFileSync(path.join(CACHE, 'assets', idOf(id) + '.json'))).assetTypeId; } catch { return null; } }

module.exports = { get, idOf, typeOf, CACHE, withAssetAudit };
