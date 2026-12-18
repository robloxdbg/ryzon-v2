'use strict';
// A Roblox scene model (scenes/<name>.rbxm, cut from the app's Mobile.rbxl by tools/extract-scenes.js) turned
// into what a browser draws: every visible part's geometry in world space (Parts by shape, BlockMesh/CylinderMesh/
// SpecialMesh, MeshParts, unions rebuilt from their ChildData with CSG), its colour, transparency, reflectance,
// material and texture, the Decals and Textures on its faces, the lights, the Lighting values, the Sky and the post
// effects. Written to the files store as <hash> (JSON) + <bin hash> (geometry) + PNGs; the browser loads it like a
// 3D thumbnail manifest.
const fs = require('fs'), path = require('path');
const R = require('./rbxm'), CF = require('./cframe'), assets = require('./assets'), ex = require('./export3d');
const { loadImage, loadMesh, tintMesh } = require('./avatar');
const { Solid } = require('./csg');

const SCENES = path.join(__dirname, '..', 'scenes');
const BASEPARTS = new Set(['Part', 'WedgePart', 'CornerWedgePart', 'TrussPart', 'SpawnLocation', 'Seat', 'MeshPart', 'UnionOperation', 'NegateOperation']);

// ---------- primitive geometry, unit-free: positions in studs, centred on the part ----------
function geo() { return { positions: [], normals: [], uvs: [], indices: [] }; }
function quad(g, a, b, c, d, n) { // a b c d counter-clockwise seen from outside
  const i = g.positions.length / 3; g.positions.push(...a, ...b, ...c, ...d);
  for (let k = 0; k < 4; k++) g.normals.push(...n);
  g.uvs.push(0, 1, 1, 1, 1, 0, 0, 0); g.indices.push(i, i + 1, i + 2, i, i + 2, i + 3);
}
function tri(g, a, b, c) {
  const i = g.positions.length / 3; const n = norm(cross(sub(b, a), sub(c, a)));
  g.positions.push(...a, ...b, ...c); for (let k = 0; k < 3; k++) g.normals.push(...n); g.uvs.push(0, 1, 1, 1, 0.5, 0); g.indices.push(i, i + 1, i + 2);
}
const sub = (a, b) => [a[0] - b[0], a[1] - b[1], a[2] - b[2]];
const cross = (a, b) => [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]];
const norm = a => { const l = Math.hypot(...a) || 1; return a.map(x => x / l); };
function box([x, y, z]) {
  const g = geo(), X = x / 2, Y = y / 2, Z = z / 2;
  quad(g, [X, -Y, Z], [X, -Y, -Z], [X, Y, -Z], [X, Y, Z], [1, 0, 0]);
  quad(g, [-X, -Y, -Z], [-X, -Y, Z], [-X, Y, Z], [-X, Y, -Z], [-1, 0, 0]);
  quad(g, [-X, Y, Z], [X, Y, Z], [X, Y, -Z], [-X, Y, -Z], [0, 1, 0]);
  quad(g, [-X, -Y, -Z], [X, -Y, -Z], [X, -Y, Z], [-X, -Y, Z], [0, -1, 0]);
  quad(g, [-X, -Y, Z], [X, -Y, Z], [X, Y, Z], [-X, Y, Z], [0, 0, 1]);
  quad(g, [X, -Y, -Z], [-X, -Y, -Z], [-X, Y, -Z], [X, Y, -Z], [0, 0, -1]);
  return g;
}
// Roblox wedge: full height at the back (+Z), slope down to the front bottom edge (-Z)
function wedge([x, y, z]) {
  const g = geo(), X = x / 2, Y = y / 2, Z = z / 2;
  quad(g, [-X, -Y, -Z], [X, -Y, -Z], [X, -Y, Z], [-X, -Y, Z], [0, -1, 0]);
  quad(g, [-X, -Y, Z], [X, -Y, Z], [X, Y, Z], [-X, Y, Z], [0, 0, 1]);
  quad(g, [X, -Y, -Z], [-X, -Y, -Z], [-X, Y, Z], [X, Y, Z], norm([0, z, -y]));
  tri(g, [X, -Y, -Z], [X, -Y, Z], [X, Y, Z]); tri(g, [-X, -Y, Z], [-X, -Y, -Z], [-X, Y, Z]);
  return g;
}
function cornerWedge([x, y, z]) {
  const g = geo(), X = x / 2, Y = y / 2, Z = z / 2, top = [X, Y, Z];
  quad(g, [-X, -Y, -Z], [X, -Y, -Z], [X, -Y, Z], [-X, -Y, Z], [0, -1, 0]);
  tri(g, [X, -Y, -Z], [X, -Y, Z], top); tri(g, [-X, -Y, Z], [X, -Y, Z], top);
  tri(g, [-X, -Y, -Z], [X, -Y, -Z], top); tri(g, [-X, -Y, Z], [-X, -Y, -Z], top);
  return g;
}
// cylinder along an axis (0 = X like Part Cylinder, 1 = Y like CylinderMesh); radius per the two other sizes (elliptic)
function cylinder(size, axis, seg = 32) {
  const g = geo(), [a, b, c] = axis === 0 ? [0, 1, 2] : [1, 2, 0];
  const h = size[a] / 2, ra = size[b] / 2, rb = size[c] / 2;
  const P = (t, s) => { const p = [0, 0, 0]; p[a] = s; p[b] = Math.cos(t) * ra; p[c] = Math.sin(t) * rb; return p; };
  const N = t => { const n = [0, 0, 0]; n[b] = Math.cos(t) / ra; n[c] = Math.sin(t) / rb; return norm(n); };
  for (let i = 0; i < seg; i++) {
    const t0 = i / seg * Math.PI * 2, t1 = (i + 1) / seg * Math.PI * 2, base = g.positions.length / 3;
    g.positions.push(...P(t0, -h), ...P(t1, -h), ...P(t1, h), ...P(t0, h)); g.normals.push(...N(t0), ...N(t1), ...N(t1), ...N(t0));
    g.uvs.push(i / seg, 1, (i + 1) / seg, 1, (i + 1) / seg, 0, i / seg, 0);
    g.indices.push(base, base + 3, base + 2, base, base + 2, base + 1);
    for (const s of [-1, 1]) {
      const n = [0, 0, 0]; n[a] = s; const k = g.positions.length / 3;
      g.positions.push(...P(0, s * h).map((v, j) => j === a ? s * h : 0), ...P(t0, s * h), ...P(t1, s * h)); for (let q = 0; q < 3; q++) g.normals.push(...n);
      g.uvs.push(0.5, 0.5, 0.5 + Math.cos(t0) / 2, 0.5 + Math.sin(t0) / 2, 0.5 + Math.cos(t1) / 2, 0.5 + Math.sin(t1) / 2);
      if (s > 0) g.indices.push(k, k + 1, k + 2); else g.indices.push(k, k + 2, k + 1);
    }
  }
  // make every triangle face outward whatever axis order was used
  orient(g); return g;
}
function sphere(size, seg = 24) {
  const g = geo(), r = size.map(v => v / 2);
  for (let i = 0; i <= seg; i++) for (let j = 0; j <= seg * 2; j++) {
    const th = i / seg * Math.PI, ph = j / (seg * 2) * Math.PI * 2, u = [Math.sin(th) * Math.cos(ph), Math.cos(th), Math.sin(th) * Math.sin(ph)];
    g.positions.push(u[0] * r[0], u[1] * r[1], u[2] * r[2]); g.normals.push(...norm([u[0] / r[0], u[1] / r[1], u[2] / r[2]])); g.uvs.push(j / (seg * 2), i / seg);
  }
  const W = seg * 2 + 1;
  for (let i = 0; i < seg; i++) for (let j = 0; j < seg * 2; j++) { const a = i * W + j, b = a + W; g.indices.push(a, a + 1, b, a + 1, b + 1, b); }
  orient(g); return g;
}
function orient(g) { // flip triangles whose winding disagrees with their vertex normals
  for (let i = 0; i < g.indices.length; i += 3) {
    const [a, b, c] = [g.indices[i], g.indices[i + 1], g.indices[i + 2]].map(k => g.positions.slice(k * 3, k * 3 + 3));
    const n = cross(sub(b, a), sub(c, a)), vn = g.normals.slice(g.indices[i] * 3, g.indices[i] * 3 + 3);
    if (n[0] * vn[0] + n[1] * vn[1] + n[2] * vn[2] < 0) [g.indices[i + 1], g.indices[i + 2]] = [g.indices[i + 2], g.indices[i + 1]];
  }
}
function moved(g, cframe, scale = [1, 1, 1], offset = [0, 0, 0]) { // positions scaled, offset, then by cframe
  const out = { positions: new Float32Array(g.positions.length), normals: new Float32Array(g.normals.length), uvs: Float32Array.from(g.uvs || []), indices: Uint32Array.from(g.indices), colors: g.colors || null };
  for (let i = 0; i < g.positions.length; i += 3) {
    out.positions.set(CF.point(cframe, [g.positions[i] * scale[0] + offset[0], g.positions[i + 1] * scale[1] + offset[1], g.positions[i + 2] * scale[2] + offset[2]]), i);
    out.normals.set(norm(CF.vector(cframe, [g.normals[i] / (scale[0] || 1), g.normals[i + 1] / (scale[1] || 1), g.normals[i + 2] / (scale[2] || 1)])), i);
  }
  return out;
}
const P = x => x.props;
const sizeOf = x => P(x).size || P(x).Size || [4, 1, 2];
const colorOf = x => P(x).Color3uint8 || P(x).Color || (P(x).BrickColor !== undefined ? require('./avatar').brick(P(x).BrickColor) : [0.64, 0.64, 0.65]);

// The part's own shape in its local space (studs), plus the texture its mesh carries.
async function shapeOf(x) {
  const size = sizeOf(x), kids = x.children;
  if (x.ClassName === 'MeshPart') {
    const mesh = await loadMesh(P(x).MeshId || P(x).MeshID || P(x).MeshContent);
    const init = P(x).InitialSize || size;
    const tex = P(x).TextureID || P(x).TextureContent || kids.find(c => c.ClassName === 'SurfaceAppearance')?.props.ColorMap;
    return { g: moved(mesh, CF.I, size.map((v, i) => v / (init[i] || 1))), map: tex || null };
  }
  if (x.ClassName === 'UnionOperation' || x.ClassName === 'NegateOperation') return { meshes: await unionMeshes(x) };
  const sm = kids.find(c => c.ClassName === 'SpecialMesh' || c.ClassName === 'FileMesh');
  const bm = kids.find(c => c.ClassName === 'BlockMesh'), cm = kids.find(c => c.ClassName === 'CylinderMesh');
  if (sm) {
    const s = sm.props.Scale || [1, 1, 1], off = sm.props.Offset || [0, 0, 0], t = sm.props.MeshType ?? 5;
    const scaled = size.map((v, i) => v * s[i]);
    if (t === 5 && (sm.props.MeshId || sm.props.MeshContent)) {
      const mesh = tintMesh(await loadMesh(sm.props.MeshId || sm.props.MeshContent), sm.props.VertexColor);
      return { g: moved(mesh, CF.I, s, off), map: sm.props.TextureId || null };
    }
    const shape = t === 3 ? sphere(scaled) : t === 4 ? cylinder(scaled, 0) : t === 0 ? cylinder(scaled, 1) : t === 2 ? wedge(scaled) : t === 11 ? cornerWedge(scaled) : box(scaled);
    return { g: moved(shape, CF.I, [1, 1, 1], off), map: sm.props.TextureId || null };
  }
  if (bm) { const s = bm.props.Scale || [1, 1, 1]; return { g: moved(box(size.map((v, i) => v * s[i])), CF.I, [1, 1, 1], bm.props.Offset || [0, 0, 0]) }; }
  if (cm) { const s = cm.props.Scale || [1, 1, 1]; return { g: moved(cylinder(size.map((v, i) => v * s[i]), 1), CF.I, [1, 1, 1], cm.props.Offset || [0, 0, 0]) }; }
  if (x.ClassName === 'WedgePart') return { g: moved(wedge(size), CF.I) };
  if (x.ClassName === 'CornerWedgePart') return { g: moved(cornerWedge(size), CF.I) };
  const shape = P(x).shape ?? P(x).Shape ?? 1;
  if (shape === 0) { const d = Math.min(...size); return { g: moved(sphere([d, d, d]), CF.I) }; }
  if (shape === 2) { const d = Math.min(size[1], size[2]); return { g: moved(cylinder([size[0], d, d], 0), CF.I) }; }
  if (shape === 3) return { g: moved(wedge(size), CF.I) };
  if (shape === 4) return { g: moved(cornerWedge(size), CF.I) };
  return { g: moved(box(size), CF.I) };
}

// ---------- unions: the solid Studio built from the parts in ChildData, in the union's own space ----------
const unionCache = new Map();
async function childDataOf(x) {
  if (x.raw?.ChildData?.length) return x.raw.ChildData;
  const id = assets.idOf(P(x).AssetId);
  if (!id) return null;
  const asset = R.parse(await assets.get(id));
  const op = asset.all.find(i => i.ClassName === 'PartOperationAsset');
  return op?.raw?.ChildData?.length ? op.raw.ChildData : null;
}
async function solidOf(x, materials) {
  const key = materials.length; materials.push({ color: colorOf(x), material: P(x).Material ?? 256, transparency: P(x).Transparency || 0, reflectance: P(x).Reflectance || 0 });
  const shape = await shapeOf(x);
  const cf = P(x).CFrame || CF.I;
  if (shape.meshes) { // nested union: its meshes are already in its own space
    let s = new Solid([]);
    for (const m of shape.meshes) s = new Solid(s.polygons.concat(Solid.fromMesh(moved(m.geometry, cf), key).polygons));
    return s;
  }
  return Solid.fromMesh(moved(shape.g, cf), key);
}
async function unionMeshes(x) {
  const id = assets.idOf(P(x).AssetId) || ('inline' + x.ref);
  let cached = unionCache.get(id);
  if (!cached) {
    const data = await childDataOf(x);
    if (!data) return [];
    const model = R.parse(data), materials = [];
    let plus = null, minus = null;
    for (const c of model.roots) {
      if (!BASEPARTS.has(c.ClassName)) continue;
      const s = await solidOf(c, materials);
      if (c.ClassName === 'NegateOperation') minus = minus ? minus.union(s) : s; else plus = plus ? plus.union(s) : s;
    }
    const result = plus ? (minus ? plus.subtract(minus) : plus) : new Solid([]);
    // the result is centred on the union's own origin; meshes keyed by the child part they came from
    cached = { meshes: result.toMeshes(), materials, initial: P(x).InitialSize };
    unionCache.set(id, cached);
  }
  const size = sizeOf(x), init = cached.initial || P(x).InitialSize || size, scale = size.map((v, i) => v / (init[i] || 1));
  return cached.meshes.map(m => ({
    geometry: moved({ positions: Array.from(m.geometry.positions), normals: Array.from(m.geometry.normals), uvs: Array.from(m.geometry.uvs), indices: Array.from(m.geometry.indices) }, CF.I, scale),
    shared: m.shared, material: P(x).UsePartColor ? null : cached.materials[m.shared],
  }));
}

// ---------- faces: Decals and Textures project onto the triangles facing that way ----------
// NormalId: Right 0, Top 1, Back 2, Left 3, Bottom 4, Front 5. [normal, image right, image up] in part space.
const FACES = [
  [[1, 0, 0], [0, 0, -1], [0, 1, 0]], [[0, 1, 0], [1, 0, 0], [0, 0, -1]], [[0, 0, 1], [1, 0, 0], [0, 1, 0]],
  [[-1, 0, 0], [0, 0, 1], [0, 1, 0]], [[0, -1, 0], [1, 0, 0], [0, 0, 1]], [[0, 0, -1], [-1, 0, 0], [0, 1, 0]],
];
const dot = (a, b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];

// ---------- the scene ----------
// the top-level model or part a part belongs to (BackPanel, Baseplate, …), which the page tints per theme
function groupOf(x) { let g = x; while (g.parent && g.parent.parent) g = g.parent; return g.Name; }

async function build(name, files) {
  const file = path.join(SCENES, name + '.rbxm');
  if (!/^[a-z0-9-]+$/.test(name) || !fs.existsSync(file)) throw new Error('unknown scene ' + name);
  const model = R.parse(fs.readFileSync(file));
  const draws = new Map(); // material key -> merged geometry
  const textures = new Map();
  const texHash = async url => {
    if (!url) return null;
    if (!textures.has(url)) textures.set(url, loadImage(url).then(img => img ? ex.store(files, img.png()) : null).catch(e => { console.warn('scene texture', url, e.message); return null; }));
    return textures.get(url);
  };
  const add = (mat, g) => {
    const key = JSON.stringify(mat);
    if (!draws.has(key)) draws.set(key, { material: mat, positions: [], normals: [], uvs: [], indices: [] });
    const d = draws.get(key), base = d.positions.length / 3;
    for (const v of g.positions) d.positions.push(v); for (const v of g.normals) d.normals.push(v);
    const n = g.positions.length / 3; for (let i = 0; i < n; i++) d.uvs.push(g.uvs?.[i * 2] ?? 0, g.uvs?.[i * 2 + 1] ?? 0);
    for (const i of g.indices) d.indices.push(base + i);
  };
  const lights = [], effects = {}, lighting = {}; let sky = null;

  for (const x of model.all) {
    if (x.ClassName === 'Configuration' && x.Name === 'Lighting') {
      for (const v of x.children) if (/Value$/.test(v.ClassName)) lighting[v.Name] = v.props.Value;
      continue;
    }
    if (x.ClassName === 'Sky') {
      sky = {};
      for (const k of ['SkyboxBk', 'SkyboxDn', 'SkyboxFt', 'SkyboxLf', 'SkyboxRt', 'SkyboxUp']) sky[k] = await texHash(P(x)[k]);
      continue;
    }
    if (x.ClassName === 'BloomEffect') { effects.bloom = { enabled: P(x).Enabled !== false, intensity: P(x).Intensity, size: P(x).Size, threshold: P(x).Threshold }; continue; }
    if (x.ClassName === 'ColorCorrectionEffect') { effects.colorCorrection = { enabled: P(x).Enabled !== false, brightness: P(x).Brightness || 0, contrast: P(x).Contrast || 0, saturation: P(x).Saturation || 0, tint: P(x).TintColor || [1, 1, 1] }; continue; }
    if (/^(SpotLight|PointLight|SurfaceLight)$/.test(x.ClassName) && x.parent && P(x.parent).CFrame) {
      const cf = P(x.parent).CFrame, face = P(x).Face ?? 5;
      lights.push({ type: x.ClassName, name: x.parent.Name, enabled: P(x).Enabled !== false, color: P(x).Color || [1, 1, 1], brightness: P(x).Brightness ?? 1, range: P(x).Range ?? 8,
        angle: P(x).Angle ?? 90, shadows: !!P(x).Shadows, position: cf.p, direction: CF.vector(cf, FACES[face][0]), size: sizeOf(x.parent) });
      continue;
    }
    if (!BASEPARTS.has(x.ClassName) || x.ClassName === 'NegateOperation') continue;
    if (x.parent && (x.parent.ClassName === 'UnionOperation')) continue;
    const cf = P(x).CFrame || CF.I, transparency = P(x).Transparency || 0, size = sizeOf(x);
    const base = { group: groupOf(x), color: colorOf(x), opacity: 1 - transparency, material: P(x).Material ?? 256, reflectance: P(x).Reflectance || 0, shadow: P(x).CastShadow !== false };
    let local = null;
    try {
      const shape = await shapeOf(x);
      if (shape.meshes) {
        for (const m of shape.meshes) {
          const mm = m.material; const mat = mm ? { ...base, color: mm.color, material: mm.material, opacity: 1 - Math.max(transparency, mm.transparency) } : base;
          if (mat.opacity > 0.001) add(mat, moved(m.geometry, cf));
          local = local || m.geometry;
        }
      } else {
        local = shape.g;
        if (transparency < 0.999) add({ ...base, map: await texHash(shape.map) }, moved(shape.g, cf));
      }
    } catch (e) { console.warn('scene part', x.Name, x.ClassName, e.message); continue; }
    // Decals and Textures on the part's faces
    for (const c of x.children) {
      if (c.ClassName !== 'Decal' && c.ClassName !== 'Texture') continue;
      const url = P(c).Texture || P(c).TextureContent; const map = await texHash(url); if (!map || !local) continue;
      const decal = c.ClassName === 'Decal';
      const fg = { positions: [], normals: [], uvs: [], indices: [] };
      const [n, U, V] = FACES[P(c).Face ?? 5] ?? FACES[5];
      const eu = Math.abs(dot(size, U)), ev = Math.abs(dot(size, V));
      const su = P(c).StudsPerTileU || 2, sv = P(c).StudsPerTileV || 2, ou = P(c).OffsetStudsU || 0, ov = P(c).OffsetStudsV || 0;
      for (let i = 0; i < local.indices.length; i += 3) {
        const ps = [0, 1, 2].map(q => { const j = local.indices[i + q]; return [local.positions[j * 3], local.positions[j * 3 + 1], local.positions[j * 3 + 2]]; });
        const fn = norm(cross(sub(ps[1], ps[0]), sub(ps[2], ps[0]))); if (dot(fn, n) < 0.7) continue;
        const b = fg.positions.length / 3;
        for (const p of ps) {
          fg.positions.push(...p); fg.normals.push(...fn);
          const u = dot(p, U), v = dot(p, V);
          if (decal) fg.uvs.push(u / eu + 0.5, 0.5 - v / ev); else fg.uvs.push((u + eu / 2 + ou) / su, (ev / 2 - v + ov) / sv);
        }
        fg.indices.push(b, b + 1, b + 2);
      }
      if (!fg.indices.length) continue;
      add({ group: groupOf(x), color: P(c).Color3 || [1, 1, 1], opacity: 1 - (P(c).Transparency || 0), map, overlay: true, tile: !decal, material: 0, reflectance: 0, shadow: false, z: P(c).ZIndex || 1 }, moved(fg, cf));
    }
  }

  // one binary buffer: per draw positions, normals, uvs (float32) and indices (uint32)
  const chunks = []; let offset = 0; const meshes = [];
  for (const d of draws.values()) {
    const parts = [Float32Array.from(d.positions), Float32Array.from(d.normals), Float32Array.from(d.uvs), Uint32Array.from(d.indices)];
    const at = parts.map(a => { const o = offset; offset += a.byteLength; chunks.push(Buffer.from(a.buffer)); return o; });
    meshes.push({ material: d.material, vertices: d.positions.length / 3, triangles: d.indices.length / 3, position: at[0], normal: at[1], uv: at[2], index: at[3] });
  }
  const bin = ex.store(files, Buffer.concat(chunks));
  const manifest = { version: 1, scene: name, bin, meshes, lights, lighting, sky, effects };
  return { hash: ex.store(files, Buffer.from(JSON.stringify(manifest))), manifest };
}

const built = new Map();
// Scenes never change while the process runs: build each once.
function scene(name, files) {
  if (!built.has(name)) built.set(name, build(name, files).catch(e => { built.delete(name); throw e; }));
  return built.get(name);
}

module.exports = { scene, build };
