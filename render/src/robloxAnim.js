'use strict';





const zlib = require('zlib');
const { store } = require('./export3d');

const REMOTE = /^\d+DAY-[0-9a-f]+$/i;   

async function fetchBuf(url) {
  const res = await fetch(url, { headers: { 'accept-encoding': 'gzip' } });
  if (!res.ok) throw new Error(`${url} http ${res.status}`);
  let buf = Buffer.from(await res.arrayBuffer());
  if (buf[0] === 0x1f && buf[1] === 0x8b) buf = zlib.gunzipSync(buf);
  return buf;
}



function centreObj(text) {
  const lines = text.split('\n');
  const v = [];
  for (const l of lines) if (l.startsWith('v ')) { const p = l.split(/\s+/); v.push([+p[1], +p[2], +p[3]]); }
  if (!v.length) return text;
  const c = [0, 1, 2].map(k => (Math.min(...v.map(p => p[k])) + Math.max(...v.map(p => p[k]))) / 2);
  let i = 0;
  return lines.map(l => {
    if (!l.startsWith('v ')) return l;
    const p = l.split(/\s+/); p[1] = (v[i][0] - c[0]).toFixed(6); p[2] = (v[i][1] - c[1]).toFixed(6); p[3] = (v[i][2] - c[2]).toFixed(6); i++;
    return p.join(' ');
  }).join('\n');
}

async function cdnContent(id) {
  for (let i = 0; i < 8; i++) {
    try { return await fetchBuf(`https://t${i}.rbxcdn.com/${id}`); } catch {  }
  }
  throw new Error('cdn content ' + id + ' not found');
}


async function manifest(assetId, dir) {
  const meta = await fetch(`https://thumbnails.roblox.com/v1/asset-thumbnail-animated?assetId=${assetId}`).then(r => r.json()).catch(() => null);
  if (meta?.state !== 'Completed' || !meta.imageUrl) return null;
  const m = JSON.parse((await fetchBuf(meta.imageUrl)).toString('utf8'));
  if (!m.frames?.length || !m.partobjs) return null;

  const hashes = new Map();
  const local = async id => {
    if (!hashes.has(id)) hashes.set(id, store(dir, await cdnContent(id)));
    return hashes.get(id);
  };
  for (const t of Object.values(m.textures || {})) if (REMOTE.test(t.content)) t.content = await local(t.content);
  for (const part of Object.values(m.partobjs)) {
    
    for (const [name, f] of Object.entries(part.files || {})) {
      if (typeof f === 'string' && REMOTE.test(f)) part.files[name] = await local(f);
      else if (typeof f?.content === 'string' && REMOTE.test(f.content)) {
        const raw = await cdnContent(f.content);
        f.content = store(dir, name === 'scene.obj' ? Buffer.from(centreObj(raw.toString('utf8'))) : raw);
      }
    }
    const mtl = part.files?.['scene.mtl'];
    if (mtl && typeof mtl.content === 'string') {
      const ids = [...new Set(mtl.content.match(/\d+DAY-[0-9a-f]+/gi) || [])];
      for (const id of ids) mtl.content = mtl.content.replace(new RegExp(id, 'g'), await local(id));
    }
  }
  return m;
}


const frameCache = new Map();
async function frames(assetId) {
  const id = String(assetId);
  if (!frameCache.has(id)) {
    const p = (async () => {
      const meta = await fetch(`https://thumbnails.roblox.com/v1/asset-thumbnail-animated?assetId=${id}`).then(r => r.json()).catch(() => null);
      if (meta?.state !== 'Completed' || !meta.imageUrl) return null;
      const m = JSON.parse((await fetchBuf(meta.imageUrl)).toString('utf8'));
      return m.frames?.length ? m.frames : null;
    })();
    frameCache.set(id, p);
    p.catch(() => frameCache.delete(id));
  }
  return frameCache.get(id);
}

module.exports = { manifest, frames };
