'use strict';







const CF = require('./cframe');

const NEAREST = 8;
const key = (u, v, digits) => u.toFixed(digits) + ',' + v.toFixed(digits);
const vertex = (m, i) => [m.positions[i * 3], m.positions[i * 3 + 1], m.positions[i * 3 + 2]];


async function bodyCage(parts, world, h) {
  const byUv = new Map();
  for (const [name, part] of Object.entries(parts)) {
    const target = part.inst?.children?.find(c => c.ClassName === 'WrapTarget');
    if (!target?.props.CageMeshId || !world[name]) continue;
    let cage; try { cage = await h.loadMesh(target.props.CageMeshId); } catch (e) { console.warn('body cage', name, e.message); continue; }
    const origin = target.props.CageOrigin || CF.I;
    const scale = part.init ? part.size.map((v, i) => v / part.init[i]) : part.avatarScale || [1, 1, 1];
    for (let i = 0; i < cage.positions.length / 3; i++) {
      const local = CF.point(origin, vertex(cage, i)).map((v, k) => v * scale[k]);
      const entry = { at: CF.point(world[name], local), rotation: world[name] };
      for (const digits of [4, 3]) {
        const k = key(cage.uvs[i * 2], cage.uvs[i * 2 + 1], digits);
        if (!byUv.has(k)) byUv.set(k, entry);
      }
    }
  }
  return byUv;
}





async function wrap(handle, item, body, h) {
  const layer = handle.children.find(c => c.ClassName === 'WrapLayer');
  if (!layer?.props.ReferenceMeshId || !body.size) return null;
  const reference = await h.loadMesh(layer.props.ReferenceMeshId);
  const origin = layer.props.ReferenceOrigin || CF.I;
  const pairs = [];
  for (let i = 0; i < reference.positions.length / 3; i++) {
    const u = reference.uvs[i * 2], v = reference.uvs[i * 2 + 1];
    const target = body.get(key(u, v, 4)) || body.get(key(u, v, 3));
    if (target) pairs.push({ from: CF.point(origin, vertex(reference, i)), ...target });
  }
  if (pairs.length < NEAREST) return null;

  const m = item.mesh, n = m.positions.length / 3;
  const positions = new Float32Array(n * 3), normals = new Float32Array(n * 3);
  const near = new Array(NEAREST), dist = new Float64Array(NEAREST);
  for (let i = 0; i < n; i++) {
    const p = [0, 1, 2].map(k => m.positions[i * 3 + k] * item.scale[k]);
    dist.fill(Infinity); near.fill(null);
    for (const pair of pairs) {
      const dx = p[0] - pair.from[0], dy = p[1] - pair.from[1], dz = p[2] - pair.from[2], d = dx * dx + dy * dy + dz * dz;
      if (d >= dist[NEAREST - 1]) continue;
      let k = NEAREST - 1;
      for (; k > 0 && dist[k - 1] > d; k--) { dist[k] = dist[k - 1]; near[k] = near[k - 1]; }
      dist[k] = d; near[k] = pair;
    }
    const sum = [0, 0, 0]; let total = 0;
    for (let k = 0; k < NEAREST; k++) {
      const pair = near[k], w = 1 / (dist[k] * dist[k] + 1e-8);
      const offset = CF.vector(pair.rotation, [p[0] - pair.from[0], p[1] - pair.from[1], p[2] - pair.from[2]]);
      for (let a = 0; a < 3; a++) sum[a] += w * (pair.at[a] + offset[a]);
      total += w;
    }
    positions.set(sum.map(v => v / total), i * 3);
    const normal = CF.vector(near[0].rotation, [m.normals[i * 3], m.normals[i * 3 + 1], m.normals[i * 3 + 2]]);
    const length = Math.hypot(...normal) || 1;
    normals.set(normal.map(v => v / length), i * 3);
  }
  return { positions, normals, uvs: m.uvs, indices: m.indices };
}

module.exports = { bodyCage, wrap };
