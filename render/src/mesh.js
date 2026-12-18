'use strict';





function textMesh(s, version) {
  const lines = s.split(/\r?\n/);
  const nums = (lines[2] || '').match(/\[[^\]]*\]/g) || [];
  const v = nums.map(t => t.slice(1, -1).split(',').map(Number));
  const n = Math.floor(v.length / 3); const scale = version === '1.00' ? 0.5 : 1;
  const positions = new Float32Array(n * 3), normals = new Float32Array(n * 3), uvs = new Float32Array(n * 2);
  for (let i = 0; i < n; i++) {
    const [p, nn, t] = [v[i * 3], v[i * 3 + 1], v[i * 3 + 2]];
    positions.set(p.map(x => x * scale), i * 3); normals.set(nn, i * 3);
    uvs[i * 2] = t[0]; uvs[i * 2 + 1] = 1 - t[1]; 
  }
  const indices = new Uint32Array(n); for (let i = 0; i < n; i++) indices[i] = i;
  return { version, positions, normals, uvs, colors: null, indices, bones: [], skin: null };
}

function readVerts(b, p, n, size, v4) {
  const positions = new Float32Array(n * 3), normals = new Float32Array(n * 3), uvs = new Float32Array(n * 2);
  const hasColor = size >= 40; const colors = hasColor ? new Uint8Array(n * 4) : null;
  for (let i = 0; i < n; i++) {
    const o = p + i * size;
    for (let k = 0; k < 3; k++) { positions[i * 3 + k] = b.readFloatLE(o + k * 4); normals[i * 3 + k] = b.readFloatLE(o + 12 + k * 4); }
    uvs[i * 2] = b.readFloatLE(o + 24); uvs[i * 2 + 1] = b.readFloatLE(o + 28);
    if (hasColor) { const co = v4 ? o + 36 : o + 36; for (let k = 0; k < 4; k++) colors[i * 4 + k] = b[co + k]; }
  }
  return { positions, normals, uvs, colors };
}

function readFaces(b, p, n) { const f = new Uint32Array(n * 3); for (let i = 0; i < n * 3; i++) f[i] = b.readUInt32LE(p + i * 4); return f; }

function readBones(b, p, n, names) {
  const bones = [];
  for (let i = 0; i < n; i++) {
    const o = p + i * 60; const ni = b.readUInt32LE(o);
    const end = names.indexOf(0, ni); const name = names.toString('utf8', ni, end < 0 ? names.length : end);
    const r = []; for (let k = 0; k < 9; k++) r.push(b.readFloatLE(o + 12 + k * 4));
    const pos = [b.readFloatLE(o + 48), b.readFloatLE(o + 52), b.readFloatLE(o + 56)];
    bones.push({ name, parent: b.readUInt16LE(o + 4), cframe: { p: pos, r } });
  }
  return bones;
}

function lod0(indices, lods) {
  if (!lods || lods.length < 2 || lods[1] <= lods[0]) return indices; 
  return indices.subarray(lods[0] * 3, lods[1] * 3);
}

function binaryV2toV5(b, version) {
  let p = b.indexOf(0x0a) + 1; 
  const hsize = b.readUInt16LE(p);
  if (version.startsWith('2.')) {
    const vs = b[p + 2], nv = b.readUInt32LE(p + 4), nf = b.readUInt32LE(p + 8); p += hsize;
    const v = readVerts(b, p, nv, vs); p += nv * vs;
    return { version, ...v, indices: readFaces(b, p, nf), bones: [], skin: null };
  }
  if (version.startsWith('3.')) {
    const vs = b[p + 2], lodSize = b.readUInt16LE(p + 4), nl = b.readUInt16LE(p + 6), nv = b.readUInt32LE(p + 8), nf = b.readUInt32LE(p + 12); p += hsize;
    const v = readVerts(b, p, nv, vs); p += nv * vs;
    const faces = readFaces(b, p, nf); p += nf * 12;
    const lods = []; for (let i = 0; i < nl; i++) lods.push(b.readUInt32LE(p + i * lodSize));
    return { version, ...v, indices: lod0(faces, lods), bones: [], skin: null };
  }
  
  const nv = b.readUInt32LE(p + 4), nf = b.readUInt32LE(p + 8), nl = b.readUInt16LE(p + 12), nb = b.readUInt16LE(p + 14);
  const namesSize = b.readUInt32LE(p + 16), ns = b.readUInt16LE(p + 20);
  const facsSize = version.startsWith('5.') ? b.readUInt32LE(p + 28) : 0;
  p += hsize;
  const v = readVerts(b, p, nv, 40, true); p += nv * 40;
  let skin = null;
  if (nb > 0) { skin = { bones: new Uint8Array(nv * 4), weights: new Uint8Array(nv * 4) }; for (let i = 0; i < nv; i++) for (let k = 0; k < 4; k++) { skin.bones[i * 4 + k] = b[p + i * 8 + k]; skin.weights[i * 4 + k] = b[p + i * 8 + 4 + k]; } p += nv * 8; }
  const faces = readFaces(b, p, nf); p += nf * 12;
  const lods = []; for (let i = 0; i < nl; i++) lods.push(b.readUInt32LE(p + i * 4)); p += nl * 4;
  const bonesAt = p; p += nb * 60; const names = b.subarray(p, p + namesSize); p += namesSize;
  const subsets = [];
  for (let i = 0; i < ns; i++) { const o = p + i * 72; const idx = []; const cnt = b.readUInt32LE(o + 16); for (let k = 0; k < Math.min(cnt, 26); k++) idx.push(b.readUInt16LE(o + 20 + k * 2)); subsets.push({ vertsBegin: b.readUInt32LE(o + 8), vertsLength: b.readUInt32LE(o + 12), boneIndices: idx }); }
  p += ns * 72; void facsSize;
  const bones = readBones(b, bonesAt, nb, names);
  if (skin) remapSkin(skin, subsets);
  return { version, ...v, indices: lod0(faces, lods), bones, skin };
}


function remapSkin(skin, subsets) {
  for (const s of subsets) for (let v = s.vertsBegin; v < s.vertsBegin + s.vertsLength; v++) for (let k = 0; k < 4; k++) {
    const li = skin.bones[v * 4 + k]; skin.bones[v * 4 + k] = s.boneIndices[li] ?? 0;
  }
}

function chunked(b, version) {
  let p = b.indexOf(0x0a) + 1; const out = { version, bones: [], skin: null, colors: null };
  let lods = null, subsets = [], skinRaw = null;
  while (p + 16 <= b.length) {
    const type = b.toString('latin1', p, p + 8).replace(/\0+$/, ''); const cver = b.readUInt32LE(p + 8), size = b.readUInt32LE(p + 12); p += 16;
    const c = b.subarray(p, p + size); p += size;
    if (type === 'COREMESH') {
      if (cver === 1) {
        const nv = c.readUInt32LE(0); const v = readVerts(c, 4, nv, 40, true); const q = 4 + nv * 40; const nf = c.readUInt32LE(q);
        Object.assign(out, v, { indices: readFaces(c, q + 4, nf) });
      } else if (cver === 2) {
        out.draco = c; 
      } else throw new Error('COREMESH version ' + cver);
    } else if (type === 'LODS') {
      const n = c.readUInt32LE(3); lods = []; for (let i = 0; i < n; i++) lods.push(c.readUInt32LE(7 + i * 4));
    } else if (type === 'SKINNING') {
      let q = 0; const nv = c.readUInt32LE(q); q += 4; skinRaw = c.subarray(q, q + nv * 8); q += nv * 8;
      const nb = c.readUInt32LE(q); q += 4; const bonesAt = q; q += nb * 60;
      const nsz = c.readUInt32LE(q); q += 4; const names = c.subarray(q, q + nsz); q += nsz;
      const ns = c.readUInt32LE(q); q += 4;
      for (let i = 0; i < ns; i++) { const o = q + i * 72; const idx = []; const cnt = c.readUInt32LE(o + 16); for (let k = 0; k < Math.min(cnt, 26); k++) idx.push(c.readUInt16LE(o + 20 + k * 2)); subsets.push({ vertsBegin: c.readUInt32LE(o + 8), vertsLength: c.readUInt32LE(o + 12), boneIndices: idx }); }
      out.bones = readBones(c, bonesAt, nb, names);
    }
  }
  if (skinRaw) { const nv = skinRaw.length / 8; out.skin = { bones: new Uint8Array(nv * 4), weights: new Uint8Array(nv * 4) }; for (let i = 0; i < nv; i++) for (let k = 0; k < 4; k++) { out.skin.bones[i * 4 + k] = skinRaw[i * 8 + k]; out.skin.weights[i * 4 + k] = skinRaw[i * 8 + 4 + k]; } remapSkin(out.skin, subsets); }
  out.lods = lods;
  if (out.indices) out.indices = lod0(out.indices, lods);
  return out;
}

async function parse(buf) {
  const head = buf.toString('latin1', 0, 13);
  const m = head.match(/^version (\d\.\d\d)/); if (!m) throw new Error('not a Roblox mesh: ' + JSON.stringify(head));
  const version = m[1];
  if (version.startsWith('1.')) return textMesh(buf.toString('latin1'), version);
  if (/^[2-5]\./.test(version)) return binaryV2toV5(buf, version);
  const out = chunked(buf, version);
  if (out.draco) { Object.assign(out, await require('./draco').decode(out.draco)); delete out.draco; if (out.lods) out.indices = lod0(out.indices, out.lods); }
  return withNormals(out);
}


function withNormals(m) {
  if (!m.normals || !m.indices || m.normals.some(x => x !== 0)) return m;
  const P = m.positions, N = m.normals, I = m.indices;
  for (let t = 0; t < I.length; t += 3) {
    const a = I[t] * 3, b = I[t + 1] * 3, c = I[t + 2] * 3;
    const u = [P[b] - P[a], P[b + 1] - P[a + 1], P[b + 2] - P[a + 2]], v = [P[c] - P[a], P[c + 1] - P[a + 1], P[c + 2] - P[a + 2]];
    const n = [u[1] * v[2] - u[2] * v[1], u[2] * v[0] - u[0] * v[2], u[0] * v[1] - u[1] * v[0]];
    for (const o of [a, b, c]) for (let k = 0; k < 3; k++) N[o + k] += n[k];
  }
  for (let i = 0; i < N.length; i += 3) { const l = Math.hypot(N[i], N[i + 1], N[i + 2]) || 1; N[i] /= l; N[i + 1] /= l; N[i + 2] /= l; }
  return m;
}

module.exports = { parse };
