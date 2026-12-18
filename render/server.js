'use strict';







const http = require('http'); const fs = require('fs'); const path = require('path'); const crypto = require('crypto');
const avatar = require('./src/avatar'); const ex = require('./src/export3d'); const exAnim = require('./src/exportAnimated');

const OUT = process.env.RENDER_OUT || path.join(__dirname, 'out');
const FILES = path.join(OUT, 'files'), INDEX = path.join(OUT, 'index');
fs.mkdirSync(FILES, { recursive: true }); fs.mkdirSync(INDEX, { recursive: true });
const PORT = +(process.env.RENDER_PORT || 5098);
const RENDERER_VERSION = 'ryzontemp-20261208-v53b-headshot';
const camera = require('./src/thumbnailCamera');
const CLIENT_DIR = process.env.RBX_CLIENT_DIR || path.join(__dirname, 'content', 'native-0712'); 
let _pack; const nativePack = () => _pack ??= require('./src/shaderpack').read(path.join(CLIENT_DIR, 'shaders', 'shaders_glsl3.pack')); 

const canon = v => Array.isArray(v) ? '[' + v.map(canon).join(',') + ']' : v && typeof v === 'object' ? '{' + Object.keys(v).sort().map(k => JSON.stringify(k) + ':' + canon(v[k])).join(',') + '}' : JSON.stringify(v);
// Uploaded (site-made) assets live in cache/local and can be replaced under the same id, so their file stamps are part
// of the key: a changed upload renders again instead of reusing the picture of the old file.
const LOCAL = path.join(process.env.RENDER_CACHE || path.join(__dirname, 'cache'), 'local');
function localStamps(o, out = new Set()) {
  if (Array.isArray(o)) { for (const v of o) localStamps(v, out); return out; }
  if (o && typeof o === 'object') { for (const [k, v] of Object.entries(o)) { if ((k === 'id' || k === 'assetId') && /^\d+$/.test(String(v))) out.add(String(v)); else localStamps(v, out); } }
  return out;
}
const key = (kind, o) => {
  let stamp = '';
  for (const id of [...localStamps(o)].sort()) { try { const st = fs.statSync(path.join(LOCAL, id + '.bin')); stamp += id + ':' + st.size + ':' + Math.floor(st.mtimeMs) + ';'; } catch {} }
  return crypto.createHash('sha1').update(RENDERER_VERSION + kind + canon(o) + stamp).digest('hex');
};
const inflight = new Map();
async function once(k, fn) {
  const f = path.join(INDEX, k); if (fs.existsSync(f)) return fs.readFileSync(f, 'utf8');
  if (inflight.has(k)) return inflight.get(k);
  const p = (async () => { const h = await require('./src/assets').withAssetAudit(fn); fs.writeFileSync(f, h); return h; })();
  inflight.set(k, p); try { return await p; } finally { inflight.delete(k); }
}



const texHash = new Map();
function spriteOf(name) {
  if (texHash.has(name)) return texHash.get(name);
  const dds = require('./src/dds');
  const file = path.join(require('./src/content').dir(), 'textures2', 'particles', name);
  const img = dds.decode(fs.readFileSync(file));
  // fire_main's RGB is only a dark preview of its alpha (rgb ~ 0.48 a): the flame is the alpha shape, coloured by Fire.Color
  if (name === 'fire_main.dds') for (let i = 0; i < img.data.length; i += 4) img.data[i] = img.data[i + 1] = img.data[i + 2] = 255;
  const png = img.png();
  const h = crypto.createHash('md5').update(png).digest('hex');
  fs.writeFileSync(path.join(FILES, h), png);
  texHash.set(name, h);
  return h;
}
async function texFor(e) {
  if (e.kind === 'sparkles') return spriteOf('sparkles_main.dds');
  if (e.kind === 'fire') return spriteOf('fire_main.dds');
  if (e.kind === 'smoke') return spriteOf('smoke_main.dds');
  if (e.kind === 'particle') {
    if (e.tex) { try { const img = await avatar.loadImage(e.tex); if (img) { const png = img.png(); const h = crypto.createHash('md5').update(png).digest('hex'); fs.writeFileSync(path.join(FILES, h), png); return h; } } catch {  } }
    return spriteOf('sparkles_main.dds');
  }
  return spriteOf('sparkles_main.dds');
}
async function writeFx(manifestHash, fx) {
  if (!fx || !fx.length) return;
  const emitters = [];
  for (const e of fx) emitters.push({ ...e, tex: await texFor(e) });
  fs.writeFileSync(path.join(INDEX, manifestHash + '.fx'), JSON.stringify({ emitters }));
}




const forHeadshot = d => ({ ...d, assets: (d.assets || []).filter(a => ![19, 51].includes(a.assetType?.id ?? a.assetTypeId)) });

async function thumbnailEmotePose(id, time, r6 = false) {
 const pose=await require('./src/pose').emotePoseAt(String(id), Number.isFinite(+time) && time !== null ? +time : NaN, r6);
 if(!pose)throw new Error('Emote animation could not be loaded');
 return pose;
}

async function build3d(description) {
  return once(key('3d', description), async () => {
    const emote = description.thumbnailEmote ? await thumbnailEmotePose(description.thumbnailEmote, description.thumbnailEmoteTime, !isR15(description)) : null;
    const a = !emote ? await avatar.buildAvatar(description) : isR15(description) ? await avatar.buildR15(description, emote) : await avatar.buildR6(description, emote);
    const w = ex.write(a, FILES); if (w.headExtents) fs.writeFileSync(path.join(INDEX, w.manifestHash + '.head'), w.headExtents.join(',')); if (w.bodyCamera) fs.writeFileSync(path.join(INDEX, w.manifestHash + '.bodycamera'), JSON.stringify(w.bodyCamera)); if (w.headCamera) fs.writeFileSync(path.join(INDEX, w.manifestHash + '.headcamera'), JSON.stringify(w.headCamera)); if (w.headBox) fs.writeFileSync(path.join(INDEX, w.manifestHash + '.headbox'), w.headBox.join(',')); await writeFx(w.manifestHash, a.fx); return w.manifestHash;
  });
}


// Idle and pose animations now read AnimationContent as well as AnimationId (newer packs only have the former), so
// renders that take a pose from one are keyed apart from the ones made before.
const poseSource = d => (d?.assets || []).some(a => [51, 56].includes(a.assetType?.id ?? a.assetTypeId)) ? { poseSource: 2 } : {};
async function build3dPosed(description) {
  return once(key('3dposed', { ...description, ...poseSource(description) }), async () => {
    const info = description.thumbnailEmote ? {pose:await thumbnailEmotePose(description.thumbnailEmote, description.thumbnailEmoteTime),fallback:false} : await require('./src/pose').thumbnailPoseInfo(description);
    const a = await avatar.buildR15(description, info.pose);
    a.thumbnailFallback = info.fallback;
    const w = ex.write(a, FILES); if (w.headExtents) fs.writeFileSync(path.join(INDEX, w.manifestHash + '.head'), w.headExtents.join(',')); if (w.bodyCamera) fs.writeFileSync(path.join(INDEX, w.manifestHash + '.bodycamera'), JSON.stringify(w.bodyCamera)); if (w.headCamera) fs.writeFileSync(path.join(INDEX, w.manifestHash + '.headcamera'), JSON.stringify(w.headCamera)); if (w.headBox) fs.writeFileSync(path.join(INDEX, w.manifestHash + '.headbox'), w.headBox.join(',')); await writeFx(w.manifestHash, a.fx); return w.manifestHash;
  });
}



async function buildAnimated(description, animation) {
  return once(key('anim3d', { description, animation }), async () => {
    const a = await avatar.buildAnimatedR15(description, animation ? String(animation) : null);
    if ((a.frames || []).length > 1 || !animation) return exAnim.write(a, FILES).manifestHash;
    try {
      const m = await require('./src/robloxAnim').manifest(String(animation), FILES);
      if (m) return ex.store(FILES, Buffer.from(JSON.stringify(m)));
    } catch (e) { console.warn('roblox animation', animation, e.message); }
    return exAnim.write(a, FILES).manifestHash;
  });
}
const isR15 = d => String(d?.playerAvatarType || '').toUpperCase() === 'R15';

async function buildItem3d(assetId, assetTypeId, opts) {
  return once(key('item3d', { assetId, assetTypeId, ...(opts?.textureKey ? { tex: opts.textureKey } : {}), parts: 5, ...(assetTypeId >= 27 && assetTypeId <= 31 ? { bodyPartTexture: 1 } : {}) }), async () => {
    const a = await avatar.buildAsset(assetId, assetTypeId, opts);
    const w = ex.write(a, FILES);
    await writeFx(w.manifestHash, a.fx);
    return w.manifestHash;
  });
}

const CONTENT = process.env.RENDER_CONTENT || path.join(__dirname, 'content');
let teeTemplate;
function loadTee() {
  if (teeTemplate) return teeTemplate;
  const { Img } = require('./src/image');
  const tee = Img.decode(fs.readFileSync(path.join(CONTENT, 'tshirt-template.png')));
  const isBody = p => p[3] > 200 && p[0] > 245 && p[1] > 245 && p[2] > 245;
  const px = (x, y) => { const i = (y * tee.w + x) * 4; return [tee.data[i], tee.data[i + 1], tee.data[i + 2], tee.data[i + 3]]; };
  let y0 = -1, y1 = -1, x0 = -1, x1 = -1;
  for (let y = 0; y < tee.h; y++) if (isBody(px(tee.w >> 1, y))) { if (y0 < 0) y0 = y; y1 = y; }
  for (let x = 0; x < tee.w; x++) if (isBody(px(x, tee.h >> 1))) { if (x0 < 0) x0 = x; x1 = x; }
  return (teeTemplate = { tee, torso: { x0, y0, x1: x1 + 1, y1: y1 + 1 } });
}

function teeComposite(graphic) {
  const { tee, torso } = loadTee();
  const { Img } = require('./src/image');
  const bounds = graphic.alphaBounds();
  if (!bounds) return new Img(tee.w, tee.h, Uint8ClampedArray.from(tee.data));
  const art = graphic.crop(bounds.x0, bounds.y0, bounds.x1, bounds.y1);
  const side = Math.round(tee.w * 0.6);
  const scale = Math.min(side / art.w, side / art.h);
  const w = Math.max(1, Math.round(art.w * scale)), h = Math.max(1, Math.round(art.h * scale));
  const cx = (torso.x0 + torso.x1) / 2, cy = (torso.y0 + torso.y1) / 2;
  return new Img(tee.w, tee.h, Uint8ClampedArray.from(tee.data)).blit(art, Math.round(cx - w / 2), Math.round(cy - h / 2), w, h);
}

let audioTemplate;
function audioImage() {
  if (!audioTemplate) {
    const png = fs.readFileSync(path.join(CONTENT, 'audio-template.png'));
    audioTemplate = crypto.createHash('md5').update(png).digest('hex');
    fs.writeFileSync(path.join(FILES, audioTemplate), png);
  }
  return audioTemplate;
}

function teeImage(base64) {
  const { Img } = require('./src/image');
  const png = teeComposite(Img.decode(Buffer.from(base64, 'base64'))).png();
  const h = crypto.createHash('md5').update(png).digest('hex'); fs.writeFileSync(path.join(FILES, h), png); return h;
}

async function itemImage(assetId) {
  const { parse } = require('./src/rbxm'); const assets = require('./src/assets'); const { Img } = require('./src/image');
  const m = parse(await assets.get(assetId)); const x = m.all.find(i => i.ClassName === 'Decal' || i.ClassName === 'ShirtGraphic');
  const url = x && (x.props.Texture || x.props.Graphic || x.props.TextureContent || x.props.GraphicContent); if (!url) throw new Error('item has no image');
  let img = Img.decode(await assets.get(url));
  if (x.ClassName === 'ShirtGraphic') img = teeComposite(img);
  const png = img.png(); const h = crypto.createHash('md5').update(png).digest('hex'); fs.writeFileSync(path.join(FILES, h), png); return h;
}



// Roblox's public thumbnails, asked for in batches (one call per 100 ids within 60ms) and retried while Roblox is still
// rendering them or rate-limiting, since one request per item gets throttled on a busy page.
const thumbQueues = new Map();
function robloxThumbnailMeta(assetId, px) {
  let q = thumbQueues.get(px);
  if (!q) { q = { waiters: new Map(), timer: null }; thumbQueues.set(px, q); }
  return new Promise((resolve, reject) => {
    if (!q.waiters.has(assetId)) q.waiters.set(assetId, []);
    q.waiters.get(assetId).push({ resolve, reject });
    if (q.waiters.size >= 100) { clearTimeout(q.timer); flushThumbs(px); }
    else if (!q.timer) q.timer = setTimeout(() => flushThumbs(px), 60);
  });
}
async function flushThumbs(px) {
  const q = thumbQueues.get(px); thumbQueues.delete(px); clearTimeout(q.timer);
  let pending = [...q.waiters.keys()];
  const found = new Map();
  for (let attempt = 0; attempt < 4 && pending.length; attempt++) {
    if (attempt) await new Promise(r => setTimeout(r, 1500 * attempt));
    try {
      const res = await fetch(`https://thumbnails.roblox.com/v1/assets?assetIds=${pending.join(',')}&size=${px}x${px}&format=Png`);
      if (res.status === 429 || res.status >= 500) continue;
      const meta = await res.json();
      for (const item of meta?.data || []) if (item.state === 'Completed' || item.state === 'Blocked' || item.state === 'Error') found.set(String(item.targetId), item);
      pending = pending.filter(id => !found.has(id));
    } catch { /* network: try again */ }
  }
  for (const [id, waiters] of q.waiters) for (const w of waiters) w.resolve(found.get(id) || null);
}

async function robloxThumbnail(assetId, size) {
  if (!/^\d+$/.test(assetId)) throw new Error('bad asset id');
  const px = [150, 420, 720].find(s => s >= size) || 720;
  const item = await robloxThumbnailMeta(String(assetId), px);
  if (item?.state !== 'Completed' || !/^https:\/\/[a-z0-9.-]+\.rbxcdn\.com\//.test(item.imageUrl || '')) throw new Error('no public thumbnail for ' + assetId);
  const res = await fetch(item.imageUrl); if (!res.ok) throw new Error('thumbnail http ' + res.status);
  const png = Buffer.from(await res.arrayBuffer()); if (png[0] !== 0x89) throw new Error('thumbnail is not a PNG');
  const h = crypto.createHash('md5').update(png).digest('hex'); fs.writeFileSync(path.join(FILES, h), png); return h;
}




let browser; const POOL = +(process.env.RENDER_POOL || 3);
async function launch() {
  if (browser && browser.isConnected()) return browser;
  const { chromium } = require('playwright');
  
  browser = await chromium.launch({ args: ['--use-angle=swiftshader', '--enable-unsafe-swiftshader', '--enable-webgl', '--ignore-gpu-blocklist'] });
  browser.on('disconnected', () => { browser = null; for (const pool of pools) { pool.idle.length = 0; pool.live = 0; } });
  return browser;
}

const pools = [];
function makePool(pathname, fn) {
  const pool = { idle: [], waiting: [], live: 0 }; pools.push(pool);
  async function newPage() {
    const p = await (await launch()).newPage();
    await p.goto(`http://127.0.0.1:${PORT}${pathname}`); await p.waitForFunction('window.__ready || window.__error', null, { timeout: 30000 });
    const err = await p.evaluate('window.__error'); if (err) { p.close().catch(() => {}); throw new Error(pathname + ': ' + err); }
    return p;
  }
  async function acquire() {
    while (pool.idle.length) { const p = pool.idle.pop(); if (!p.isClosed()) return p; pool.live--; }
    if (pool.live < POOL) { pool.live++; try { return await newPage(); } catch (e) { pool.live--; throw e; } }
    return new Promise(res => pool.waiting.push(res)).then(() => acquire());
  }
  function release(p, broken) {
    if (broken || p.isClosed()) { pool.live--; p.close().catch(() => {}); } else pool.idle.push(p);
    const w = pool.waiting.shift(); if (w) w();
  }
  const warm = () => Promise.all(Array.from({ length: POOL }, () => acquire())).then(ps => ps.forEach(p => release(p)));
  return Object.assign(async function draw(query) {
    for (let attempt = 0; ; attempt++) {
      const p = await acquire(); let ok = false;
      try { const url = await p.evaluate(([f, q]) => window[f](q), [fn, query]); ok = true; return Buffer.from(url.slice(url.indexOf(',') + 1), 'base64'); }
      catch (e) { if (attempt >= 1) throw e; }
      finally { release(p, !ok); }
    }
  }, { warm });
}
const draw = makePool('/render2d', 'render2d'), drawNative = makePool('/native', 'renderNative');



const NATIVE = process.env.RENDER_NATIVE !== '0';




const BUNDLE_CAMERA = { yaw: -20.5, pitch: 0.625, fov: 67.5, distance: 1.08, height: 0.337 };
function bundleCamera(manifest) {
  const a = JSON.parse(fs.readFileSync(path.join(FILES, manifest), 'utf8')).aabb, c = BUNDLE_CAMERA, rad = Math.PI / 180;
  const target = [(a.min.x + a.max.x) / 2, (a.min.y + a.max.y) / 2 + c.height, (a.min.z + a.max.z) / 2];
  const distance = Math.hypot(a.max.x - a.min.x, a.max.y - a.min.y, a.max.z - a.min.z) / 2 * c.distance / Math.sin(c.fov * rad / 2);
  const dir = [Math.sin(c.yaw * rad) * Math.cos(c.pitch * rad), Math.sin(c.pitch * rad), -Math.cos(c.yaw * rad) * Math.cos(c.pitch * rad)];
  return [...target.map((v, i) => v + dir[i] * distance), ...target, c.fov].join(',');
}

async function build2d(description, type, size, item, bundle = false, cameraSettings = {}) {
  
  if (type === 'AvatarHeadshot') description = forHeadshot(description);
  // body bundles stand still; animation bundles take their pose (or idle) animation's thumbnail pose, as Roblox's do
  const animated = bundle && isR15(description) && (description.assets || []).some(a => [51, 56].includes(a.assetType?.id ?? a.assetTypeId));
  if (bundle && !animated) description = { ...description, assets: (description.assets || []).filter(a => { const t = a.assetType?.id ?? a.assetTypeId; return t < 48 || t > 61; }) };
  const manifest = item ? await buildItem3d(item.assetId, item.assetTypeId, item)
    : (animated || !bundle) && isR15(description) && type === 'Avatar' ? await build3dPosed(description) : await build3d(description);
  cameraSettings = camera.normalize(cameraSettings);
  return once(key('2d', { description, ...poseSource(description), item: item && { ...item, localTexture: undefined, parts: 5, ...(item.assetTypeId >= 27 && item.assetTypeId <= 31 ? { bodyPartTexture: 1 } : {}) }, type, size, native: NATIVE, bundle, cameraSettings }), async () => {
    const hf = path.join(INDEX, manifest + '.head'); const head = fs.existsSync(hf) ? '&head=' + fs.readFileSync(hf, 'utf8') : ''; const bf = path.join(INDEX, manifest + '.headbox'); const hb = fs.existsSync(bf) ? '&hb=' + fs.readFileSync(bf, 'utf8') : '';
    
    const dolly = !item && isR15(description) && type === 'Avatar' ? '&dolly=1.056' : '';
    const fxFile = path.join(INDEX, manifest + '.fx'); let fx = '';
    if (fs.existsSync(fxFile)) { const b = fs.readFileSync(fxFile); const h = crypto.createHash('md5').update(b).digest('hex'); fs.writeFileSync(path.join(FILES, h), b); fx = '&fx=' + h; }
    
    
    
    const mannequin = item && [17, 27, 28, 29, 30, 31, 79].includes(item.assetTypeId);
    let explicitCamera = '';
    if (!item) {
      const man = JSON.parse(fs.readFileSync(path.join(FILES, manifest), 'utf8'));
      const cf = path.join(INDEX, manifest + '.headcamera');
      let base;
      if (type === 'AvatarHeadshot') {
        if (!fs.existsSync(bf)) throw new Error('Missing thumbnail head extents');
        if (!fs.existsSync(hf)) throw new Error('Missing visible head mesh extents');
        const box = fs.readFileSync(bf, 'utf8').split(',').map(Number);
        const mesh = fs.readFileSync(hf, 'utf8').split(',').map(Number);
        base = camera.siteHeadshot(mesh, box.slice(0,3), isR15(description) ? 'R15' : 'R6');
      } else if (bundle) {
        const values = bundleCamera(manifest).split(',').map(Number);
        base = { position: values.slice(0,3), target: values.slice(3,6), fov: values[6] };
      } else {
        const p = ['x','y','z'].map(k=>man.camera.position[k]);
        const direction = ['x','y','z'].map(k=>man.camera.direction[k]);
        const centre = ['x','y','z'].map(k=>(man.aabb.min[k]+man.aabb.max[k])/2);
                                                                                
                                                                
        const distance = Math.hypot(...p.map((v,k)=>v-centre[k]));
        base = { position: p, target: p.map((v,k)=>v-direction[k]*distance), fov: man.camera.fov };
      }
      explicitCamera = '&camera=' + camera.serialize(camera.customize(base, cameraSettings));
    }
    const profile = bundle ? '&profile=Bundle' : mannequin ? '&profile=Mannequin' : '';
    const nativeShot = NATIVE && (mannequin || !item && (type === 'Avatar' || type === 'AvatarHeadshot'));
    let png;
    if (nativeShot) {
      png = await drawNative(`m=${manifest}&type=${type}&s=${size}${profile}${explicitCamera}${type === 'AvatarHeadshot' ? hb : ''}`);
      if (fx) {
                                                                                  
        const base = crypto.createHash('md5').update(png).digest('hex');
        fs.writeFileSync(path.join(FILES, base), png);
        png = await draw(`m=${manifest}&type=${type}&s=${size}${fx}${explicitCamera}&base=${base}`);
      }
    } else png = await draw(`m=${manifest}&type=${type}&s=${size}${profile}${head}${hb}${dolly}${fx}${explicitCamera}`);
    const h = crypto.createHash('md5').update(png).digest('hex'); fs.writeFileSync(path.join(FILES, h), png); return h;
  });
}

const json = (s, code, o) => { if (s.headersSent) { if (!s.writableEnded) s.end(); return; } s.writeHead(code, { 'content-type': 'application/json' }); s.end(JSON.stringify(o)); };                                                                  
process.on('uncaughtException', e => console.error('uncaught', e));
process.on('unhandledRejection', e => console.error('unhandled', e));
const body = q => new Promise((res, rej) => { let b = ''; q.on('data', c => { b += c; if (b.length > 1e6) q.destroy(); }); q.on('end', () => { try { res(JSON.parse(b || '{}')); } catch (e) { rej(e); } }); });

http.createServer(async (q, s) => {
  const u = new URL(q.url, 'http://x');
  try {
    if (q.method === 'GET' && u.pathname.startsWith('/files/')) {
      const h = path.basename(u.pathname); const f = path.join(FILES, h);
      if (!/^[0-9a-f]{32}$/.test(h) || !fs.existsSync(f)) { s.writeHead(404); return s.end(); }
      const b = fs.readFileSync(f); const type = b[0] === 0x89 ? 'image/png' : b[0] === 0x7b ? 'application/json' : 'text/plain';
      s.writeHead(200, { 'content-type': type, 'cache-control': 'public, max-age=31536000, immutable', 'access-control-allow-origin': '*' }); return s.end(b);
    }
    if (q.method === 'GET' && u.pathname === '/particleCurves.js') { s.writeHead(200, { 'content-type': 'text/javascript' }); return s.end(fs.readFileSync(path.join(__dirname, 'src', 'particleCurves.js'))); }
    if (q.method === 'GET' && (u.pathname.startsWith('/three/') || u.pathname === '/render2d')) {
      const f = u.pathname === '/render2d' ? path.join(__dirname, 'src', 'render2d.html') : path.join(__dirname, 'node_modules', 'three', path.normalize(u.pathname.slice(7)).replace(/^(\.\.[/\\])+/, ''));
      if (!fs.existsSync(f)) { s.writeHead(404); return s.end(); }
      s.writeHead(200, { 'content-type': f.endsWith('.html') ? 'text/html' : 'text/javascript' }); return s.end(fs.readFileSync(f));
    }
    if (q.method === 'POST' && u.pathname === '/v1/convert-place') { 
      const parts = []; let size = 0;
      for await (const part of q) { size += part.length; if (size > 210e6) { s.writeHead(413); return s.end(); } parts.push(part); }
      
      require('./src/place2xml').convertTo(Buffer.concat(parts), b => { if (!s.headersSent) s.writeHead(200, { 'content-type': 'application/xml' }); s.write(b); });
      return s.end();
    }
    if (q.method === 'GET' && u.pathname === '/v1/character-model') { 
      const charmodel = require('./src/charmodel');
      const xml = await charmodel.build(charmodel.describe(u.searchParams), avatar.r15Helpers());
      s.writeHead(200, { 'content-type': 'application/xml' }); return s.end(xml);
    }
    if (q.method === 'GET' && u.pathname === '/v1/accessory-model') { 
      const xml = await require('./src/accessory').build(String(u.searchParams.get('id') || ''));
      s.writeHead(200, { 'content-type': 'application/xml' }); return s.end(xml);
    }
    
    if (q.method === 'GET' && u.pathname === '/native') { s.writeHead(200, { 'content-type': 'text/html' }); return s.end(fs.readFileSync(path.join(__dirname, 'native', 'native.html'))); }
    if (q.method === 'GET' && u.pathname === '/native/shader') {
      const r = require('./src/shaderpack').variants(nativePack(), u.searchParams.get('name')).find(v => v.mask === +u.searchParams.get('mask'));
      if (!r) { s.writeHead(404); return s.end(); }
      s.writeHead(200, { 'content-type': 'text/plain' }); return s.end(r.source());
    }
    if (q.method === 'GET' && u.pathname === '/native/sky') { 
      const set = u.searchParams.get('set') === 'indoor' ? 'indoor512' : 'sky512', face = u.searchParams.get('face');
      if (!['bk', 'dn', 'ft', 'lf', 'rt', 'up'].includes(face)) { s.writeHead(404); return s.end(); }
      const img = require('./src/dds').decode(fs.readFileSync(path.join(CLIENT_DIR, 'PlatformContent', 'pc', 'textures', 'sky', `${set}_${face}.tex`)));
      s.writeHead(200, { 'content-type': 'image/png', 'cache-control': 'max-age=86400' }); return s.end(img.png());
    }
    if (q.method === 'GET' && u.pathname === '/native/brdf') { 
      s.writeHead(200, { 'content-type': 'application/octet-stream' }); return s.end(fs.readFileSync(path.join(CLIENT_DIR, 'PlatformContent', 'pc', 'textures', 'brdfLUT.dds')).subarray(148));
    }
    if (q.method === 'POST' && u.pathname === '/v1/avatar-3d') { const b = await body(q); return json(s, 200, { hash: b.posed && isR15(b.description) ? await build3dPosed(b.description) : await build3d(b.description) }); } 
    if (q.method === 'POST' && u.pathname === '/v1/avatar-2d') {
      const b = await body(q); const type = b.type === 'AvatarHeadshot' ? 'AvatarHeadshot' : 'Avatar';
      const size = Math.min(Math.max(parseInt(b.size) || 420, 48), 720);
      let settings;
      try { settings = camera.normalize(b.customization?.camera || b.camera || {}); } catch (e) { return json(s, 400, { error: e.message }); }
      return json(s, 200, { hash: await build2d(b.customization?.emoteSourceAssetId ? {...b.description,thumbnailEmote:b.customization.emoteSourceAssetId,thumbnailEmoteTime:Number.isFinite(b.customization.emoteTime)?b.customization.emoteTime:null} : b.description, type, size, null, b.bundle === true && type === 'Avatar', settings) });
    }
    if (q.method === 'POST' && u.pathname === '/v1/animated-3d') {
      const b = await body(q); return json(s, 200, { hash: await buildAnimated(b.description, b.animation) });
    }
    if (q.method === 'POST' && u.pathname === '/v1/background-image') {
      const b = await body(q);
      const image = await require('./src/profileBackground').originalImage(b.assetId);
      s.writeHead(200, {'content-type': image.contentType, 'cache-control': 'no-store'});
      return s.end(image.bytes);
    }
    { const sm = q.method === 'GET' && u.pathname.match(/^\/v1\/scene\/([a-z0-9-]+)$/); if (sm) { const r = await require('./src/scene').scene(sm[1], FILES); return json(s, 200, { hash: r.hash }); } }
    if (q.method === 'POST' && u.pathname === '/v1/avatar-studio') { const b=await body(q); if(!b.description||typeof b.description!=='object')return json(s,400,{error:'description required'}); return json(s,200,await require('./src/assets').withAssetAudit(()=>require('./src/studio')(b.description,b.emote,FILES,b.preview===true,texFor))); }
    if (q.method === 'POST' && u.pathname === '/v1/asset-3d') { const b = await body(q); return json(s, 200, { hash: await buildItem3d(String(b.assetId), +b.assetTypeId) }); }
    if (q.method === 'POST' && u.pathname === '/v1/asset-2d') {
      const b = await body(q); const t = +b.assetTypeId; const size = Math.min(Math.max(parseInt(b.size) || 420, 48), 720);
      const id = String(b.assetId);
      const item = { assetId: id, assetTypeId: t };
      if (typeof b.textureBase64 === 'string' && b.textureBase64) {
        item.localTexture = b.textureBase64;
        item.textureKey = crypto.createHash('md5').update(b.textureBase64).digest('hex');
      }
      try {
        
        if (!item.localTexture && (t === 11 || t === 12)) await require('./src/assets').get(id);
        if (t === 3) return json(s, 200, { hash: audioImage() });
        if (t === 2 && item.localTexture) return json(s, 200, { hash: await once(key('itemimg', { a: id, tex: item.textureKey, tee: 2 }), () => teeImage(item.localTexture)) });
        if (t === 18 || t === 2) return json(s, 200, { hash: await once(key('itemimg', { a: id }), () => itemImage(id)) });
        return json(s, 200, { hash: await build2d(null, 'Asset', size, item) });
      } catch (e) {
        console.warn('item', id, e.message);
        return json(s, 200, { hash: await once(key('rbxthumb', { id, size }), () => robloxThumbnail(id, size)) });
      }
    }
    if (q.method === 'POST' && u.pathname === '/v1/image') { 
      const b = await body(q); const id = String(b.assetId); if (!/^\d+$/.test(id)) return json(s, 400, { error: 'bad asset id' });
      return json(s, 200, { hash: await once(key('image', { id }), async () => {
        const { Img } = require('./src/image'); const png = Img.decode(await require('./src/assets').get(id)).png();
        const h = crypto.createHash('md5').update(png).digest('hex'); fs.writeFileSync(path.join(FILES, h), png); return h; }) });
    }
    if (u.pathname === '/health') return json(s, 200, { ok: true, version: RENDERER_VERSION, native: NATIVE, clothingTexture: true });
    json(s, 404, { error: 'not found' });
  } catch (e) { console.error(e); json(s, e.statusCode || 500, { error: String(e.message || e).slice(0, 300), ...(e.code === 'ASSET_UNAVAILABLE' ? { code: e.code, assets: e.assets } : {}) }); }
}).listen(PORT, '127.0.0.1', () => {
  console.log('render service on', PORT);
  
  for (const d of NATIVE ? [draw, drawNative] : [draw]) d.warm().catch(e => console.error('warm-up failed', e.message));
});

for (const sig of ['SIGTERM', 'SIGINT']) process.on(sig, () => { const b = browser; browser = null; Promise.resolve(b && b.close()).catch(() => {}).finally(() => process.exit(0)); setTimeout(() => process.exit(0), 3000).unref(); });

