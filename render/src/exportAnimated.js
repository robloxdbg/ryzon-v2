'use strict';






const CF = require('./cframe');
const { Img, drawTri } = require('./image');
const { store, f6 } = require('./export3d');


function pack(textures) {
  if (textures.length === 1) return { img: textures[0], rects: new Map([[textures[0], { x: 0, y: 0, w: textures[0].w, h: textures[0].h }]]) };
  const w = Math.max(...textures.map(t => t.w)), h = textures.reduce((s, t) => s + t.h, 0);
  const img = new Img(w, h), rects = new Map(); let y = 0;
  for (const t of textures) {
    const p = [[0, y], [t.w, y], [t.w, y + t.h], [0, y + t.h]], uv = [[0, 0], [1, 0], [1, 1], [0, 1]];
    drawTri(img, [p[0], p[1], p[2]], [uv[0], uv[1], uv[2]], t); drawTri(img, [p[0], p[2], p[3]], [uv[0], uv[2], uv[3]], t);
    rects.set(t, { x: 0, y, w: t.w, h: t.h }); y += t.h;
  }
  return { img, rects };
}

function write(avatar, dir) {
  const rest = avatar.rig.world, frames = avatar.frames || [];
  const byPart = new Map();
  for (const g of avatar.groups) {
    if (!g.part) continue;
    if (!byPart.has(g.part)) byPart.set(g.part, []);
    byPart.get(g.part).push(g);
  }

  const partobjs = {}, textures = {};
  for (const [part, groups] of byPart) {
    const inv = CF.inv(rest[part]);
    const local = groups.map(g => {
      const G = g.geometry, n = G.positions.length / 3;
      const pos = new Float32Array(n * 3), nor = new Float32Array(n * 3);
      for (let i = 0; i < n; i++) {
        pos.set(CF.point(inv, [G.positions[i * 3], G.positions[i * 3 + 1], G.positions[i * 3 + 2]]), i * 3);
        const nn = CF.vector(inv, [G.normals[i * 3], G.normals[i * 3 + 1], G.normals[i * 3 + 2]]);
        const l = Math.hypot(...nn) || 1; nor.set([nn[0] / l, nn[1] / l, nn[2] / l], i * 3);
      }
      return { G, pos, nor };
    });
    
    const mn = [Infinity, Infinity, Infinity], mx = [-Infinity, -Infinity, -Infinity];
    for (const { pos } of local) for (let i = 0; i < pos.length; i += 3) for (let k = 0; k < 3; k++) { mn[k] = Math.min(mn[k], pos[i + k]); mx[k] = Math.max(mx[k], pos[i + k]); }
    const c = mn.map((v, k) => (v + mx[k]) / 2);

    const texs = [...new Set(groups.map(g => g.material.map).filter(Boolean))];
    const packed = texs.length ? pack(texs) : null;
    let texHash = null;
    if (packed) { texHash = store(dir, packed.img.png()); textures[part + '_diff.png'] = { content: texHash, textureAssetID: 0 }; }

    const m = groups[0].material;
    let mtl = `newmtl ${part}Mtl\nMaterial Color\nKa ${m.kd.map(f6).join(' ')} \nKd ${m.kd.map(f6).join(' ')} \nKs ${m.ks.map(f6).join(' ')} \n\nd 1\n\nNs 0\n\n`;
    if (texHash) mtl += `map_Ka ${texHash}\nmap_Kd ${texHash}\nmap_d ${texHash}\n\n`;

    let obj = `g ${part}\nusemtl ${part}Mtl\n\n`; let vbase = 1;
    for (let gi = 0; gi < local.length; gi++) {
      const { G, pos, nor } = local[gi];
      const tex = groups[gi].material.map, rect = packed && tex ? packed.rects.get(tex) : null;
      const n = pos.length / 3;
      for (let i = 0; i < n; i++) obj += `v ${f6(pos[i * 3] - c[0])} ${f6(pos[i * 3 + 1] - c[1])} ${f6(pos[i * 3 + 2] - c[2])} \n`;
      for (let i = 0; i < n; i++) obj += `vn ${f6(nor[i * 3])} ${f6(nor[i * 3 + 1])} ${f6(nor[i * 3 + 2])} \n`;
      for (let i = 0; i < n; i++) {
        const u = G.uvs[i * 2], v = G.uvs[i * 2 + 1];
        obj += rect
          ? `vt ${f6((rect.x + u * rect.w) / packed.img.w)} ${f6(1 - (rect.y + v * rect.h) / packed.img.h)} \n`
          : `vt ${f6(u)} ${f6(1 - v)} \n`;
      }
      for (let i = 0; i < G.indices.length; i += 3) { const a = G.indices[i] + vbase, b = G.indices[i + 1] + vbase, d = G.indices[i + 2] + vbase; obj += `f ${a}/${a}/${a} ${b}/${b}/${b} ${d}/${d}/${d} \n`; }
      obj += '\n'; vbase += n;
    }

    partobjs[part] = { files: { 'scene.obj': { content: store(dir, Buffer.from(obj)), textureAssetID: 0 }, 'scene.mtl': { content: mtl, textureAssetID: 0 } } };
  }

  
  const boxes = (avatar.parts || []).map(b => ({ part: b.part, size: b.size, local: CF.mul(CF.inv(rest[b.part] || CF.I), b.cframe) }));
  const mn = [Infinity, Infinity, Infinity], mx = [-Infinity, -Infinity, -Infinity];
  for (const f of (frames.length ? frames : [null])) for (const b of boxes) {
    const cf = f ? CF.mul(f[b.part] || rest[b.part] || CF.I, b.local) : b.cframe;
    for (const sx of [-1, 1]) for (const sy of [-1, 1]) for (const sz of [-1, 1]) {
      const w = CF.point(cf, [sx * b.size[0] / 2, sy * b.size[1] / 2, sz * b.size[2] / 2]);
      for (let k = 0; k < 3; k++) { mn[k] = Math.min(mn[k], w[k]); mx[k] = Math.max(mx[k], w[k]); }
    }
  }
  const r = v => +v.toPrecision(6);
  const dir_ = [-0.40558, 0.40558, -0.819152], FOV = 70;
  const c = mn.map((v, k) => (v + mx[k]) / 2), dist = Math.hypot(...mx.map((v, k) => v - mn[k])) / 2 / Math.sin(FOV / 2 * Math.PI / 180);

  const manifest = {
    frames: frames.map(f => Object.fromEntries(Object.entries(f).map(([part, cf]) => {
      const q = CF.toQuat(cf.r);
      return [part, { Position: { x: r(cf.p[0]), y: r(cf.p[1]), z: r(cf.p[2]) }, Rotation: { x: r(q[0]), y: r(q[1]), z: r(q[2]), w: r(q[3]) } }];
    }))),
    partobjs, textures,
    camera: { position: { x: r(c[0] + dir_[0] * dist), y: r(c[1] + dir_[1] * dist), z: r(c[2] + dir_[2] * dist) }, direction: { x: dir_[0], y: dir_[1], z: dir_[2] } },
    aabb: { min: { x: r(mn[0]), y: r(mn[1]), z: r(mn[2]) }, max: { x: r(mx[0]), y: r(mx[1]), z: r(mx[2]) } },
  };
  return { manifestHash: store(dir, Buffer.from(JSON.stringify(manifest))), manifest };
}

module.exports = { write };
