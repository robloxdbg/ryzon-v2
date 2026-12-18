'use strict';






const crypto = require('crypto'); const fs = require('fs'); const path = require('path');

const f6 = x => { const s = (+(+x).toPrecision(6)).toString(); return s === '-0' ? '0' : s; }; 

function store(dir, buf) {
  const h = crypto.createHash('md5').update(buf).digest('hex');
  const file = path.join(dir, h); if (!fs.existsSync(file)) { fs.mkdirSync(dir, { recursive: true }); fs.writeFileSync(file, buf); }
  return h;
}

function write(avatar, dir) {
  const texHash = new Map(); const textures = [];
  const texOf = img => { if (!img) return null; if (!texHash.has(img)) { const h = store(dir, img.png()); texHash.set(img, h); textures.push(h); } return texHash.get(img); };
  let obj = '', mtl = ''; let vbase = 1; const min = [Infinity, Infinity, Infinity], max = [-Infinity, -Infinity, -Infinity];
  const mats = new Map();
  for (const g of avatar.groups) {
    const m = g.material; const tex = texOf(m.map);
    const key = JSON.stringify([m.kd, m.ks, tex, !!m.alpha]);
    let mname = mats.get(key);
    if (!mname) {
      mname = g.name + 'Mtl'; mats.set(key, mname);
      mtl += `newmtl ${mname}\nMaterial Color\nKa ${m.kd.map(f6).join(' ')} \nKd ${m.kd.map(f6).join(' ')} \nKs ${m.ks.map(f6).join(' ')} \n\nd 1\n\nNs 0\n\n`;
      if (tex) mtl += `map_Ka ${tex}\nmap_Kd ${tex}\nmap_d ${tex}\n\n`;
      if (m.alpha) mtl += 'rbx_alphamode transparent\n\n';
    }
    const G = g.geometry; const n = G.positions.length / 3;
    obj += `g ${g.name}\nusemtl ${mname}\n\n`;
    for (let i = 0; i < n; i++) {
      const p = [G.positions[i * 3], G.positions[i * 3 + 1], G.positions[i * 3 + 2]];
      for (let k = 0; k < 3; k++) { min[k] = Math.min(min[k], p[k]); max[k] = Math.max(max[k], p[k]); }
      const color = G.colors ? Array.from(G.colors.subarray(i * 4, i * 4 + 4), v => v / 255) : [1, 1, 1, 1];
      obj += `v ${p.map(f6).join(' ')} ${color.map(f6).join(' ')} \n`;
    }
    for (let i = 0; i < n; i++) obj += `vn ${f6(G.normals[i * 3])} ${f6(G.normals[i * 3 + 1])} ${f6(G.normals[i * 3 + 2])} \n`;
    for (let i = 0; i < n; i++) obj += `vt ${f6(G.uvs[i * 2])} ${f6(1 - G.uvs[i * 2 + 1])} \n`;
    for (let i = 0; i < G.indices.length; i += 3) { const a = G.indices[i] + vbase, b = G.indices[i + 1] + vbase, c = G.indices[i + 2] + vbase; obj += `f ${a}/${a}/${a} ${b}/${b}/${b} ${c}/${c}/${c} \n`; }
    obj += '\n'; vbase += n;
  }
  const objHash = store(dir, Buffer.from(obj)), mtlHash = store(dir, Buffer.from(mtl));
  
  
  const dir_ = [-0.40558, 0.40558, -0.819152], FOV = 70;
  const pm = [Infinity, Infinity, Infinity], px = [-Infinity, -Infinity, -Infinity];
  for (const p of avatar.parts || []) for (const sx of [-1, 1]) for (const sy of [-1, 1]) for (const sz of [-1, 1]) {
    const w = require('./cframe').point(p.cframe, [sx * p.size[0] / 2, sy * p.size[1] / 2, sz * p.size[2] / 2]);
    for (let k = 0; k < 3; k++) { pm[k] = Math.min(pm[k], w[k]); px[k] = Math.max(px[k], w[k]); }
  }
  const c = pm.map((x, k) => (x + px[k]) / 2); const d = Math.hypot(...px.map((x, k) => x - pm[k])) / 2 / Math.sin(FOV / 2 * Math.PI / 180);
  const r = v => +v.toPrecision(6);
  const cam = avatar.camera; 
  const manifest = {
    camera: cam ? { position: { x: r(cam.position[0]), y: r(cam.position[1]), z: r(cam.position[2]) }, direction: { x: r(cam.direction[0]), y: r(cam.direction[1]), z: r(cam.direction[2]) }, fov: r(cam.fov) }
      : { position: { x: r(c[0] + dir_[0] * d), y: r(c[1] + dir_[1] * d), z: r(c[2] + dir_[2] * d) }, direction: { x: dir_[0], y: dir_[1], z: dir_[2] }, fov: FOV },
    aabb: { min: { x: r(min[0]), y: r(min[1]), z: r(min[2]) }, max: { x: r(max[0]), y: r(max[1]), z: r(max[2]) } },
    mtl: mtlHash, obj: objHash, textures,
  };
  const manifestHash = store(dir, Buffer.from(JSON.stringify(manifest)));
  
  const hm = [Infinity, Infinity, Infinity], hx = [-Infinity, -Infinity, -Infinity];
  for (const g of avatar.groups.filter(g => g.head)) { const P = g.geometry.positions; for (let i = 0; i < P.length; i += 3) for (let k = 0; k < 3; k++) { hm[k] = Math.min(hm[k], P[i + k]); hx[k] = Math.max(hx[k], P[i + k]); } }
  const headExtents = isFinite(hm[0]) ? [...hm, ...hx].map(v => +v.toFixed(4)) : null;
  
  
  const CF = require('./cframe'); const headPart = (avatar.parts || []).find(p => p.isHeadPart);
  let headBox = null;
  if (headPart) {
    
    const HEAD = headPart.size; const inv = CF.inv(headPart.cframe), yMin = -HEAD[1] / 2; const bm = [Infinity, Infinity, Infinity], bx = [-Infinity, -Infinity, -Infinity];
    for (const p of (avatar.parts || []).filter(p => p.head)) for (const sx of [-1, 1]) for (const sy of [-1, 1]) for (const sz of [-1, 1]) {
      const sz_ = p === headPart ? HEAD : p.size; let w = CF.point(p.cframe, [sx * sz_[0] / 2, sy * sz_[1] / 2, sz * sz_[2] / 2]);
      if (p !== headPart) { const l = CF.point(inv, w); l[1] = Math.max(l[1], yMin); w = CF.point(headPart.cframe, l); }
      const r = CF.point(inv, w); 
      for (let k = 0; k < 3; k++) { bm[k] = Math.min(bm[k], r[k]); bx[k] = Math.max(bx[k], r[k]); }
    }
    headBox = [...headPart.cframe.p, ...bm, ...bx].map(v => +v.toFixed(4));
  }
  const headCamera = headPart ? require('./thumbnailCamera').headshot(avatar) : null;
  const bodyCamera = avatar.parts?.some(p => p.body && (p.part === 'Torso' || p.part === 'UpperTorso')) ? require('./thumbnailCamera').fullBody(avatar) : null;
  return { manifestHash, manifest, headExtents, headBox, headCamera, bodyCamera };
}

module.exports = { write, store, f6 };
