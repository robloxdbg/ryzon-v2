'use strict';





const fs = require('fs'); const path = require('path'); const crypto = require('crypto');
const CF = require('./cframe'); const rbxm = require('./rbxm'); const meshLib = require('./mesh');
const assets = require('./assets'); const content = require('./content'); const { Img } = require('./image');
const compositor = require('./compositor'); const BRICK = require('./brickcolors.json');

const DEG = Math.PI / 180;
const T = {
  TShirt: 2, Hat: 8, Shirt: 11, Pants: 12, Head: 17, Face: 18, Gear: 19, Torso: 27, RightArm: 28, LeftArm: 29, LeftLeg: 30, RightLeg: 31,
  HairAccessory: 41, FaceAccessory: 42, NeckAccessory: 43, ShoulderAccessory: 44, FrontAccessory: 45, BackAccessory: 46, WaistAccessory: 47,
  TShirtAccessory: 64, ShirtAccessory: 65, PantsAccessory: 66, JacketAccessory: 67, SweaterAccessory: 68, ShortsAccessory: 69,
  LeftShoeAccessory: 70, RightShoeAccessory: 71, DressSkirtAccessory: 72, EyebrowAccessory: 76, EyelashAccessory: 77, Mood: 78, DynamicHead: 79,
};
const ACCESSORY = new Set([T.Hat, T.HairAccessory, T.FaceAccessory, T.NeckAccessory, T.ShoulderAccessory, T.FrontAccessory, T.BackAccessory, T.WaistAccessory, T.EyebrowAccessory, T.EyelashAccessory]);

function brick(id) { const b = BRICK[String(id)] || BRICK['194']; const h = b.hex; return [parseInt(h.slice(0, 2), 16) / 255, parseInt(h.slice(2, 4), 16) / 255, parseInt(h.slice(4, 6), 16) / 255]; }
function hexColor(h) { h = String(h).replace('#', ''); return [parseInt(h.slice(0, 2), 16) / 255, parseInt(h.slice(2, 4), 16) / 255, parseInt(h.slice(4, 6), 16) / 255]; }


function bodyColors(d) {
  const c = d.bodyColor3s || d.bodyColors || {};
  const get = (k) => c[k + 'Color3'] ? hexColor(c[k + 'Color3']) : c[k + 'ColorId'] !== undefined ? brick(c[k + 'ColorId']) : brick(194);
  return { Head: get('head'), Torso: get('torso'), 'Left Arm': get('leftArm'), 'Right Arm': get('rightArm'), 'Left Leg': get('leftLeg'), 'Right Leg': get('rightLeg') };
}







const legacyProp = (p, ...names) => { for (const n of names) if (p[n] !== undefined && p[n] !== null) return p[n]; return undefined; };
const numRange = (v, dflt) => Array.isArray(v) ? [v[0] ?? dflt[0], v[1] ?? dflt[1]] : (v && typeof v === 'object' ? [v.min ?? dflt[0], v.max ?? dflt[1]] : dflt);
const numSeq = (v, dflt) => {
  if (!Array.isArray(v) || !v.length) return dflt;
  const k = v.map(x => Array.isArray(x) ? [x[0], x[1] ?? 1, x[2] ?? 0] : [x.time ?? x.t, x.value ?? x.v, x.envelope ?? 0]);
  return k.every(x => x.every(Number.isFinite)) ? k : dflt;
};
const colorSeq = (v, dflt) => {
  if (!Array.isArray(v) || !v.length) return dflt;
  const k = v.map(x => Array.isArray(x) ? [x[0], Array.isArray(x[1]) ? x[1].slice(0,3) : x.slice(1,4)] : [x.time ?? x.t, x.color || x.value]);
  return k.every(x => Number.isFinite(x[0]) && Array.isArray(x[1]) && x[1].length === 3 && x[1].every(Number.isFinite)) ? k : dflt;
};
                                                                             
const NORMAL_DIR = [[1, 0, 0], [0, 1, 0], [0, 0, 1], [-1, 0, 0], [0, -1, 0], [0, 0, -1]]; 
function fxOf(nodes, cframe, size, scale = [1,1,1]) {
  const out = [], s = (size || [1, 1, 1]).slice(0, 3).map((v,i) => v * scale[i]);
  const handle = nodes.find(n => n.Name === 'Handle' && ['Part','MeshPart'].includes(n.ClassName));
  for (const n of nodes) {
    let parent = n.parent, local = CF.I;
    while (parent?.ClassName === 'Attachment' || parent?.ClassName === 'Bone') { local = CF.mul(parent.props.CFrame || CF.I, local); parent = parent.parent; }
    let frame = cframe;
    if (parent && handle && parent !== handle && parent.props.CFrame && handle.props.CFrame)
      frame = CF.mul(frame, CF.mul(CF.inv(handle.props.CFrame), parent.props.CFrame));
    local = { ...local, p: local.p.map((v,i) => v * scale[i]) };
    frame = CF.mul(frame, local);
    const base = { p: frame.p.slice(), r: frame.r.slice(), s: ['Attachment','Bone'].includes(n.parent?.ClassName) ? [0,0,0] : s, timeScale: n.props?.TimeScale ?? 1 };
    const p = n.props || {};
    if (p.Enabled === false) continue;
    if (n.ClassName === 'Sparkles') out.push({ ...base, kind: 'sparkles', color: (p.SparkleColor || [1, 1, 0.8]).slice(0, 3) });
    else if (n.ClassName === 'Smoke') out.push({ ...base, kind: 'smoke', color: (p.Color || [0.35, 0.35, 0.35]).slice(0, 3),
      opacity: legacyProp(p, 'Opacity', 'opacity_xml') ?? 0.5, rise: legacyProp(p, 'RiseVelocity', 'riseVelocity_xml') ?? 0.5,
      size: legacyProp(p, 'Size', 'size_xml') ?? 5 });
    else if (n.ClassName === 'Fire') out.push({ ...base, kind: 'fire', color: (p.Color || [1, 0.36, 0]).slice(0, 3),
      secondary: (p.SecondaryColor || [1, 0.75, 0]).slice(0, 3), heat: legacyProp(p, 'Heat', 'heat_xml') ?? 1,
      size: legacyProp(p, 'Size', 'size_xml') ?? 5 });
    else if (n.ClassName === 'ParticleEmitter') out.push({ ...base, kind: 'particle',
      rate: p.Rate ?? 20, life: numRange(p.Lifetime, [1, 2]), speed: numRange(p.Speed, [5, 5]),
      sizeSeq: numSeq(p.Size, [[0, 1], [1, 1]]), transSeq: numSeq(p.Transparency, [[0, 0], [1, 0]]),
      colorSeq: colorSeq(p.Color, [[0, [1, 1, 1]], [1, [1, 1, 1]]]),
      accel: p.Acceleration || [0, 0, 0], drag: p.Drag ?? 0,
      spread: numRange(p.SpreadAngle, [0, 0]), dir: CF.vector(frame, NORMAL_DIR[p.EmissionDirection ?? 1] || NORMAL_DIR[1]),
      // ShapeInOut: Outward (0) emits along EmissionDirection, Inward (1) against it, InAndOut (2) either way at random.
      inOut: p.ShapeInOut ?? 0,
      rot: numRange(p.Rotation, [0, 0]), rotSpeed: numRange(p.RotSpeed, [0, 0]),
      light: p.LightEmission ?? 0, zOffset: p.ZOffset ?? 0, tex: p.Texture || p.TextureId || null });
  }
  return out;
}

let _rig;
function r6Rig() {
  if (_rig) return _rig;
  const m = rbxm.parse(fs.readFileSync(path.join(content.dir(), 'avatar', 'character.rbxm')));
  const model = m.roots[0]; const parts = {};
  for (const p of model.children) if (p.ClassName === 'Part') parts[p.Name] = p;
  const torso = parts.Torso.props.CFrame; const inv = CF.inv(torso);
  
  const rel = {}; const attach = {};
  for (const [n, p] of Object.entries(parts)) {
    rel[n] = CF.mul(inv, p.props.CFrame);
    for (const a of p.children) if (a.ClassName === 'Attachment') attach[a.Name] = { part: n, cframe: a.props.CFrame };
  }
  const face = parts.Head.children.find(c => c.ClassName === 'Decal' && c.Name === 'face');
  return (_rig = { rel, attach, sizes: Object.fromEntries(Object.entries(parts).map(([n, p]) => [n, p.props.size || p.props.Size])), defaultFace: face?.props.Texture });
}

async function loadModel(id) { return rbxm.parse(await assets.get(id)); }


const optional = (label, work) => work.catch(e => { console.warn(label, e.message); return null; });


const memo = (max) => { const m = new Map(); return { get: k => { const v = m.get(k); if (v !== undefined) { m.delete(k); m.set(k, v); } return v; }, set: (k, v) => { m.set(k, v); if (m.size > max) m.delete(m.keys().next().value); } }; };
const imgCache = memo(256), meshCache = memo(256);
async function loadImageUncached(url) {
  if (/^rbxasset:\/\//i.test(url)) { const f = content.rbxasset(url); return f ? Img.decode(fs.readFileSync(f)) : null; }
  return Img.decode(await assets.get(url));
}
async function loadImage(url) {
  if (!url) return null;
  let img = imgCache.get(url);
  if (img === undefined) { img = await loadImageUncached(url); imgCache.set(url, img); }
  return img && new Img(img.w, img.h, new Uint8ClampedArray(img.data));
}

async function loadImageFromBase64(b64) {
  const k = 'b64:' + crypto.createHash('md5').update(b64).digest('hex');
  let img = imgCache.get(k);
  if (img === undefined) { img = Img.decode(Buffer.from(b64, 'base64')); imgCache.set(k, img); }
  return img && new Img(img.w, img.h, new Uint8ClampedArray(img.data));
}
async function loadMesh(url) {
  
  const hit = meshCache.get(url); if (hit) return hit;
  const m = await loadMeshUncached(url); meshCache.set(url, m); return m;
}
async function loadMeshUncached(url) {
  if (/^rbxasset:\/\//i.test(url)) { const f = content.rbxasset(url); if (!f) throw new Error('missing content ' + url); return meshLib.parse(fs.readFileSync(f)); }
  return meshLib.parse(await assets.get(url));
}
const builtin = (rel) => meshLib.parse(fs.readFileSync(path.join(content.dir(), 'avatar', rel)));


function place(m, cframe, scale = [1, 1, 1], offset = [0, 0, 0]) {
  const n = m.positions.length / 3; const pos = new Float32Array(n * 3), nor = new Float32Array(n * 3);
  for (let i = 0; i < n; i++) {
    const v = [m.positions[i * 3] * scale[0] + offset[0], m.positions[i * 3 + 1] * scale[1] + offset[1], m.positions[i * 3 + 2] * scale[2] + offset[2]];
    pos.set(CF.point(cframe, v), i * 3);
    let nn = [m.normals[i * 3] / (scale[0] || 1), m.normals[i * 3 + 1] / (scale[1] || 1), m.normals[i * 3 + 2] / (scale[2] || 1)];
    nn = CF.vector(cframe, nn); const l = Math.hypot(...nn) || 1; nor.set([nn[0] / l, nn[1] / l, nn[2] / l], i * 3);
  }
  return { positions: pos, normals: nor, uvs: m.uvs, indices: m.indices, colors: m.colors || null };
}





// pose: R6 joint transforms (pose.js solveR6), e.g. an emote retargeted with pose.toR6; none = standing
async function buildR6(desc, pose = null) {
  const rig = r6Rig(); const colors = bodyColors(desc);
  const byType = {}; for (const a of desc.assets || []) (byType[a.assetType?.id ?? a.assetTypeId] ||= []).push(a.id);
  const first = t => byType[t]?.[0];

  const KS = c => c.map(x => x * 16 / 255); 

  
  const root = CF.at(0, 103.01, 0);
  const world = {}; for (const n of Object.keys(rig.rel)) world[n] = CF.mul(root, rig.rel[n]);
  if (pose) { const posed = require('./pose').solveR6(pose, root); for (const n of Object.keys(world)) if (posed[n]) world[n] = posed[n]; }
  const gear = first(T.Gear);
  if (gear) {
    let custom = null;
    try {
      const model = await loadModel(gear), tool = model.all.find(n => n.ClassName === 'Tool' || n.ClassName === 'HopperBin');
      const gearPose = require('./gearPose');
      custom = await gearPose.resolve(tool, model.all, loadModel, gearPose.R6_PARENTS);
      if (custom) gearPose.applyR6(world, rig.rel, custom);
    } catch (e) { console.warn('gear pose', gear, e.message); }
    if (!custom) {
      const shoulder = CF.mul(world['Right Arm'], CF.at(0, 0.5, 0));
      world['Right Arm'] = CF.mul(CF.mul(shoulder, CF.angles(90 * DEG, 0, 0)), CF.at(0, -0.5, 0));
    }
  }
  const fx = [];
  
  const parts = [];
  for (const n of ['Head', 'Torso', 'Left Arm', 'Right Arm', 'Left Leg', 'Right Leg']) parts.push({ cframe: world[n], faceFront: n === 'Head' && rig.attach.FaceFrontAttachment ? CF.mul(world[n], rig.attach.FaceFrontAttachment.cframe) : null, size: rig.sizes[n], body: true, part: n, head: n === 'Head', isHeadPart: n === 'Head' });

  
  let headMesh, headScale = [1, 1, 1], headOffset = [0, 0, 0], headTex = null; const attachOverride = {};
  const headAsset = first(T.DynamicHead) || first(T.Head);
  if (headAsset) try {
    const sm = (await loadModel(headAsset)).all.find(i => i.ClassName === 'SpecialMesh');
    if (sm) {
      const resolved = await require('./legacyHead')(sm, {loadMesh, builtin, loadImage, tintMesh, size: rig.sizes.Head});
      if (resolved) {
        headMesh = resolved.mesh; headScale = resolved.scale; headOffset = resolved.offset; headTex = resolved.texture;
        for (const v of sm.children) if (v.ClassName === 'Vector3Value' && rig.attach[v.Name]?.part === 'Head') attachOverride[v.Name] = { p: v.props.Value, r: CF.I.r };
      }
    }
  } catch (e) { headMesh = undefined; headScale = [1, 1, 1]; headOffset = [0, 0, 0]; headTex = null; console.warn('head', headAsset, e.message); }
  if (!headMesh) headMesh = await builtin('heads/head.mesh'); 
  const isDynamic = !!first(T.DynamicHead);
  const headPartBox = parts.find(p => p.isHeadPart);
  if (attachOverride.FaceFrontAttachment) headPartBox.faceFront = CF.mul(world.Head, attachOverride.FaceFrontAttachment);
  let face = headTex; 
  if (!isDynamic) {
    let faceUrl = rig.defaultFace; const faceAsset = first(T.Face);
    if (faceAsset) { const d = (await optional('face', loadModel(faceAsset)))?.all.find(i => i.ClassName === 'Decal'); if (d) faceUrl = d.props.Texture; }
    face = faceUrl ? await optional('face image', loadImage(faceUrl)) : null;
  }

  
  const attachWorld = name => { const a = rig.attach[name]; return a ? CF.mul(world[a.part], attachOverride[name] || a.cframe) : null; };
  const accs = [];
  for (const t of Object.keys(byType).map(Number).filter(t => ACCESSORY.has(t))) for (const id of byType[t]) {
    try {
      const m = await loadModel(id); const acc = m.all.find(i => i.ClassName === 'Accessory' || i.ClassName === 'Hat');
      const handle = acc && acc.children.find(c => c.Name === 'Handle'); if (!handle) continue;
      const att = handle.children.find(c => c.ClassName === 'Attachment' && rig.attach[c.Name]);
      const cf = att ? CF.mul(attachWorld(att.Name), CF.inv(att.props.CFrame))
        : CF.mul(CF.mul(world.Head, CF.at(0, 0.5, 0)), CF.inv(acc.props.AttachmentPoint || CF.I));

      accs.push({ assetId:+id, assetTypeId:t, attachWorld:att?attachWorld(att.Name):CF.mul(world.Head,CF.at(0,.5,0)), attach:att?att.props.CFrame:acc.props.AttachmentPoint||CF.I, handle, cframe: cf, onHead: !att || rig.attach[att.Name].part === 'Head', part: att ? rig.attach[att.Name].part : 'Head', ...(await partMesh(handle)) });
      const refined=require('./refinement')(accs[accs.length-1],desc);
      fx.push(...fxOf(m.all, refined.cframe, handle.props.size || handle.props.Size, refined.refinementScale).map(e => ({ ...e, assetId: +id })));
    } catch (e) { console.warn('accessory', id, e.message); }
  }
  accs.reverse(); 
  let tool = null;
  if (gear) {
    try {
      const m = await loadModel(gear); const t = m.all.find(i => i.ClassName === 'Tool' || i.ClassName === 'HopperBin');
      const handle = t && t.children.find(c => c.Name === 'Handle');
      if (handle) {
        const grip = t.props.Grip || CF.I;
        const rightGrip = CF.mul(world['Right Arm'], { p: [0, -1, 0], r: [1, 0, 0, 0, 0, 1, 0, -1, 0] }); 
        tool = { handle, cframe: CF.mul(rightGrip, CF.inv(grip)), part: 'Right Arm', ...(await partMesh(handle)) };
        fx.push(...fxOf(m.all, tool.cframe, handle.props.size || handle.props.Size).map(e => ({ ...e, tool: true })));
      }
    } catch (e) { console.warn('gear', gear, e.message); }
  }

  
  const tpl = (id, cls, prop) => !id ? null : optional(cls + ' ' + id, (async () => { const m = await loadModel(id); const x = m.all.find(i => i.ClassName === cls); return x ? loadImage(x.props[prop]) : null; })());
  const localTex = {}; for (const a of desc.assets || []) if (a.localTexture) localTex[a.assetType?.id ?? a.assetTypeId] = a.localTexture;
  const local = (type, cls) => localTex[type] ? optional(cls + ' upload', loadImageFromBase64(localTex[type])) : null;
  const [shirt, pants, tshirt] = [
    (await local(T.Shirt, 'Shirt')) ?? await tpl(first(T.Shirt), 'Shirt', 'ShirtTemplate'),
    (await local(T.Pants, 'Pants')) ?? await tpl(first(T.Pants), 'Pants', 'PantsTemplate'),
    (await local(T.TShirt, 'TShirt')) ?? await tpl(first(T.TShirt), 'ShirtGraphic', 'Graphic'),
  ];
  const slotted = accs.filter(a => a.tex).slice(0, 4);
  const bodyMeshes = {}, packageTextures = {};
  const bodyPartNames = { 0: 'Head', 1: 'Torso', 2: 'Left Arm', 3: 'Right Arm', 4: 'Left Leg', 5: 'Right Leg' };
  for (const type of [T.Torso, T.RightArm, T.LeftArm, T.LeftLeg, T.RightLeg]) {
    const id = first(type); if (!id) continue;
    const model = await optional('R6 package ' + id, loadModel(id));
    for (const cm of model?.all.filter(n => n.ClassName === 'CharacterMesh') || []) {
      const name = bodyPartNames[cm.props.BodyPart]; if (!name || name === 'Head') continue;
      const p = cm.props;
      if (p.MeshId && String(p.MeshId) !== '0') bodyMeshes[name] = await optional('R6 mesh ' + id, loadMesh(p.MeshId));
      const image = key => p[key] && String(p[key]) !== '0' ? optional('R6 texture ' + id, loadImage(p[key])) : null;
      const [base, overlay] = await Promise.all([image('BaseTextureId'), image('OverlayTextureId')]);
      packageTextures[name] = { base, overlay };
    }
  }
  const { atlas, slots } = await compositor.r6Atlas(colors, { shirt, pants, tshirt, face, accessories: slotted.map(a => a.tex) });

  
  const groups = []; const count = {};
  const add = (name, geometry, material, head = false, part = null) => groups.push({ name: name + (count[name] = (count[name] || 0) + 1), geometry, material, head, part });
  const withUV = (g, f) => { const uv = new Float32Array(g.uvs.length); for (let i = 0; i < uv.length; i += 2) { const r = f(g.uvs[i], g.uvs[i + 1]); uv[i] = r[0]; uv[i + 1] = r[1]; } return { ...g, uvs: uv }; };
  
  const inSlot = r => (u, v) => { const [x, y] = compositor.slotUV(r, u, v); return [x, 1 - y]; };
  for (const a of [tool, ...accs].filter(Boolean)) {
    const si = slotted.indexOf(a);
    const geo = place(a.mesh, a.cframe, a.scale, a.offset);
    add('Handle', si >= 0 ? withUV(geo, inSlot(slots.acc[si])) : geo, { kd: a.kd, ks: KS(a.kd), map: si >= 0 ? atlas : a.tex }, !!a.onHead, a.part || (a.onHead ? 'Head' : null));
    if(a.assetId) groups[groups.length-1].studio={assetId:a.assetId,assetTypeId:a.assetTypeId,attachWorld:a.attachWorld,attach:a.attach,base:a.cframe};
    parts.push({ cframe: a.cframe, size: a.size || a.handle.props.size || a.handle.props.Size || [1, 1, 1], head: !!a.onHead });
  }
  for (const [part, file] of [['Right Leg', 'rightleg'], ['Left Leg', 'leftleg'], ['Right Arm', 'rightarm'], ['Left Arm', 'leftarm'], ['Torso', 'torso']]) {
    const geo = place(bodyMeshes[part] || await builtin('meshes/' + file + '.mesh'), world[part]);
    const textures = packageTextures[part];
    add('Player', textures?.base ? geo : withUV(geo, (u, v) => [u * compositor.SX, v]), { kd: colors[part], ks: KS(colors[part]), map: textures?.base || atlas }, false, part);
                                                                              
                                                                                
    if (textures?.overlay) add('PackageOverlay', geo, { kd: colors[part], ks: KS(colors[part]), map: textures.overlay, alpha: true }, false, part);
  }
  const headGeo = place(headMesh, world.Head, headScale, headOffset);
  add('Player', slots.face ? withUV(headGeo, inSlot(slots.face)) : headGeo, { kd: colors.Head, ks: KS(colors.Head), map: slots.face ? atlas : null }, true, 'Head');
  return { groups, parts, fx };
}


function tintMesh(mesh, tint) {
  if (!tint || tint.every(v => v === 1)) return mesh;
  const colors = new Uint8Array(mesh.positions.length / 3 * 4);
  for (let i = 0; i < colors.length; i += 4) {
    for (let k = 0; k < 3; k++) colors[i + k] = Math.round((mesh.colors?.[i + k] ?? 255) * Math.min(1, Math.max(0, tint[k])));
    colors[i + 3] = mesh.colors?.[i + 3] ?? 255;
  }
  return { ...mesh, colors };
}

async function partMesh(part) {
  const color = part.props.Color3uint8 || part.props.Color || (part.props.BrickColor !== undefined ? brick(part.props.BrickColor) : [0.64, 0.64, 0.65]);
  const sm = part.children.find(c => c.ClassName === 'SpecialMesh' || c.ClassName === 'FileMesh');
  if (part.ClassName === 'MeshPart') {
    const init = part.props.InitialSize || part.props.size; const size = part.props.size || part.props.Size;
    
    const tex = part.props.TextureID || part.props.TextureContent || part.children.find(c => c.ClassName === 'SurfaceAppearance')?.props.ColorMap;
    return { mesh: await loadMesh(part.props.MeshId || part.props.MeshID || part.props.MeshContent), scale: init ? [size[0] / init[0], size[1] / init[1], size[2] / init[2]] : [1, 1, 1], offset: [0, 0, 0], tex: tex ? await loadImage(tex) : null, kd: color };
  }
  if (sm && sm.props.MeshId) {
    const tex = sm.props.TextureId ? await loadImage(sm.props.TextureId) : null;
    return { mesh: tintMesh(await loadMesh(sm.props.MeshId), sm.props.VertexColor), scale: sm.props.Scale || [1, 1, 1], offset: sm.props.Offset || [0, 0, 0], tex, kd: color };
  }
  throw new Error('handle has no mesh');
}








const ITEM_DIR = [-0.40558, 0.40558, -0.819152];
const ITEM_LOOK = (a => [-Math.sin(a) * Math.cos(a), Math.sin(a), -Math.cos(a) * Math.cos(a)])(32 * Math.PI / 180);
// Unused vertices of some exported meshes are NaN; Roblox ignores them, and one would make the whole camera NaN.
function boundsOf(groups) { const mn = [Infinity, Infinity, Infinity], mx = [-Infinity, -Infinity, -Infinity]; for (const g of groups) { const P = g.geometry.positions; for (let i = 0; i < P.length; i += 3) { if (!(Number.isFinite(P[i]) && Number.isFinite(P[i + 1]) && Number.isFinite(P[i + 2]))) continue; for (let k = 0; k < 3; k++) { mn[k] = Math.min(mn[k], P[i + k]); mx[k] = Math.max(mx[k], P[i + k]); } } } return { mn, mx, c: mn.map((v, k) => (v + mx[k]) / 2), r: Math.hypot(...mx.map((v, k) => v - mn[k])) / 2 }; }
const backOf = cf => [cf.r[2], cf.r[5], cf.r[8]]; 
// Camera position looking along cf's orientation at the bounds' centre, as close as it can be while every vertex of the
// item stays inside `fill` of the (square) view.
const ACCESSORY_FILL = 0.8;
function fitAlong(cf, b, groups, fov, fill) {
  const R = cf.r, right = [R[0], R[3], R[6]], up = [R[1], R[4], R[7]], back = [R[2], R[5], R[8]];
  const t = Math.tan(fov * Math.PI / 360) * fill; let d = 0;
  const local = [];
  for (const g of groups) {
    const P = g.geometry.positions;
    for (let i = 0; i < P.length; i += 3) {
      const o = [P[i] - b.c[0], P[i + 1] - b.c[1], P[i + 2] - b.c[2]];
      if (!o.every(Number.isFinite)) continue;
      const dot = v => v[0] * o[0] + v[1] * o[1] + v[2] * o[2];
      const ox = dot(right), oy = dot(up), oz = dot(back);
      local.push([ox, oy, oz]);
      d = Math.max(d, Math.abs(ox) / t + oz, Math.abs(oy) / t + oz);
    }
  }
  // centre the item's picture, not its box: shift sideways by the middle of its projected extents
  let x0 = Infinity, x1 = -Infinity, y0 = Infinity, y1 = -Infinity;
  for (const [ox, oy, oz] of local) { const depth = d - oz; if (depth <= 0) continue; const x = ox / depth, y = oy / depth; x0 = Math.min(x0, x); x1 = Math.max(x1, x); y0 = Math.min(y0, y); y1 = Math.max(y1, y); }
  const sx = Number.isFinite(x0) ? (x0 + x1) / 2 * d : 0, sy = Number.isFinite(y0) ? (y0 + y1) / 2 * d : 0;
  return b.c.map((v, k) => v + back[k] * d + right[k] * sx + up[k] * sy);
}

const ANIMATION_TYPES = new Set([48, 49, 50, 51, 52, 53, 54, 55]);
async function buildAsset(assetId, assetTypeId, opts) {
  const t = Number(assetTypeId);
  if ([T.Shirt, T.Pants].includes(t)) { 
    return buildR6({ playerAvatarType: 'R6', bodyColors: {}, assets: [{ id: assetId, assetType: { id: t }, ...(opts?.localTexture ? { localTexture: opts.localTexture } : {}) }] });
  }
  if (t === T.Mood) { 
    const r15 = require('./r15'), h = r15Helpers();
    const desc = { playerAvatarType: 'R15', bodyColors: {}, assets: [] };
    const a = await r15.build(desc, h, await require('./pose').thumbnailPose(desc));
    const head = (a.parts || []).find(p => p.isHeadPart) || (a.parts || []).find(p => p.part === 'Head');
    if (!head) throw new Error('item has no mesh');
    const c = head.cframe.p, rad = Math.hypot(...head.size) / 2, dist = rad / Math.sin(35 * Math.PI / 180);
    return { groups: a.groups, parts: a.parts, camera: { position: [c[0] + ITEM_DIR[0] * dist, c[1] + ITEM_DIR[1] * dist, c[2] + ITEM_DIR[2] * dist], direction: ITEM_DIR, fov: 70 } };
  }
  if (ANIMATION_TYPES.has(t)) { 
    const r15 = require('./r15'), h = r15Helpers();
    const desc = { playerAvatarType: 'R15', bodyColors: {}, assets: [] };
    const samples = await r15.animationSamples(assetId, h).catch(() => null);
    
    const frames = samples ? null : await require('./robloxAnim').frames(String(assetId)).catch(() => null);
    const mid = frames ? require('./pose').poseFromWorld(frames[Math.floor(frames.length * 0.4)]) : null;
    const pose = { ...(await require('./pose').thumbnailPose(desc)), ...(samples ? samples[Math.floor(samples.length * 0.4)] : mid) };
    const a = await r15.build(desc, h, pose);
    return { groups: a.groups, parts: a.parts };
  }
  
  if (t >= 27 && t <= 31) return require('./r15').buildBodyPart(assetId, r15Helpers(), t);
  if (t === T.Head || t === T.DynamicHead) return require('./r15').buildHead(assetId, r15Helpers());
  const m = await loadModel(assetId);
  const thumbCam = m.all.find(i => i.ClassName === 'Camera' && i.Name === 'ThumbnailCamera');
  const root = m.all.find(i => ['Accessory', 'Hat', 'Tool', 'HopperBin'].includes(i.ClassName)) || m.roots[0];
  const handle = root && (root.children.find(c => c.Name === 'Handle') || m.all.find(i => i.Name === 'Handle'));
  const groups = []; let n = 0; const add = g => groups.push({ ...g, name: 'Handle' + (++n) });
  let cameraFor = null, fx = [], fxCf = CF.I, fxSize = [1, 1, 1];
  if (t === T.Head || t === T.DynamicHead || !handle) { 
    const sm = m.all.find(i => i.ClassName === 'SpecialMesh' || i.ClassName === 'MeshPart'); if (!sm) throw new Error('item has no mesh');
    const msh = await loadMesh(sm.props.MeshId); const tex = sm.props.TextureId || sm.props.TextureID ? await loadImage(sm.props.TextureId || sm.props.TextureID) : null;
    add({ geometry: place(msh, CF.I, sm.props.Scale || [1, 1, 1], sm.props.Offset || [0, 0, 0]), material: { kd: brick(194), ks: KSi(brick(194)), map: tex } });
  } else {
    const pm = await partMesh(handle);
    let cf;
    if (thumbCam) cf = handle.props.CFrame;                             
    else if (root.children.find(c => c.Name === 'ThumbnailConfiguration')) cf = handle.props.CFrame;
    else { const att = handle.children.find(c => c.ClassName === 'Attachment'); cf = { p: [0, 0, 0], r: att ? CF.inv(CF.rotOnly(att.props.CFrame)).r : CF.I.r }; } 
    add({ geometry: place(pm.mesh, cf, pm.scale, pm.offset), material: { kd: pm.kd, ks: KSi(pm.kd), map: pm.tex } });
                                                                                                                 
                                                    
    if (handle.props.CFrame) {
      const toHandle = CF.inv(handle.props.CFrame), others = [];
      (function walk(x) { for (const c of x.children) { if (c !== handle && ['Part', 'MeshPart', 'WedgePart'].includes(c.ClassName) && c.props.CFrame && !(c.props.Transparency >= 1)) others.push(c); walk(c); } })(root);
      for (const p of others.slice(0, 64)) {
        try {
          const q = await partMesh(p);
          add({ geometry: place(q.mesh, CF.mul(cf, CF.mul(toHandle, p.props.CFrame)), q.scale, q.offset), material: { kd: q.kd, ks: KSi(q.kd), map: q.tex } });
        } catch {                                         }
      }
    }
    fxCf = cf; fxSize = handle.props.size || handle.props.Size || [1, 1, 1];
    const conf = root.children.find(c => c.Name === 'ThumbnailConfiguration');
    
    const camCf = thumbCam && (thumbCam.props.CFrame || thumbCam.props.CoordinateFrame);
    // Gear keeps its ThumbnailCamera as saved. Accessories take only its direction: Roblox's accessory thumbnails zoom along
    // it until the item's bounding box fills the shot (fitted against 8-Bit Royal Crown, 8-Bit Back Rocker Guitar and coin
    // accessory 10159622004, whose cameras sit two or three times further out than their pictures show).
    const accessory = ['Accessory', 'Hat'].includes(root.ClassName);
    if (camCf && accessory) cameraFor = b => { const fov = thumbCam.props.FieldOfView || 70; return { position: fitAlong(camCf, b, groups, fov, ACCESSORY_FILL), direction: backOf(camCf), fov }; };
    else if (camCf) { cameraFor = b => { const fov=thumbCam.props.FieldOfView || 70, resolved=require('./catalogCamera').resolve(camCf,b,fov); return { position:resolved.p,direction:backOf(resolved),fov }; }; }
    else if (conf) {
      const v = conf.children.find(c => c.Name === 'ThumbnailCameraValue');
      const val = v && (v.props.Value || v.props.CFrame || v.props.CoordinateFrame);
      const c = val && CF.mul(cf, val);
      if (c) cameraFor = b => { const dist = Math.hypot(...c.p.map((x, k) => x - b.c[k])); return { position: c.p, direction: backOf(c), fov: 2 * Math.atan(0.71 * b.r / dist) * 180 / Math.PI }; };
    }
  }
  // Items without a camera of their own: placed along ITEM_DIR, but Roblox's shot looks slightly past the bounds' centre
  // (yaw/pitch 32 degrees instead of 26.4/24), which puts the item up and to the right of the frame centre (fitted against
  // Roblox's thumbnails of hats 1285307, 13121630, 25215816, 17109993)
  if (!cameraFor) cameraFor = b => { const d = b.r / Math.sin(35 * Math.PI / 180); return { position: b.c.map((x, k) => x + ITEM_DIR[k] * d), direction: ITEM_LOOK, fov: 2 * Math.atan(0.969 * Math.sin(35 * Math.PI / 180)) * 180 / Math.PI }; };
  fx = fxOf(m.all, fxCf, fxSize);
  const b = boundsOf(groups);
  return { groups, parts: [], camera: cameraFor(b), fx };
}
const KSi = c => c.map(x => x * 16 / 255);


function r15Helpers() {
  return { loadModel, loadImage, loadMesh, partMesh, place, bodyColors, T, ACCESSORY, KS: c => c.map(x => x * 16 / 255), builtin, fxOf };
}
async function buildR15(desc, pose) { return require('./r15').build(desc, r15Helpers(), pose); }

async function buildAnimatedR15(desc, animation) { return require('./r15').buildAnimated(desc, r15Helpers(), animation); }
async function buildAvatar(desc) { return String(desc.playerAvatarType || 'R6').toUpperCase() === 'R15' ? buildR15(desc) : buildR6(desc); }

module.exports = { r15Helpers, buildR6, buildR15, buildAnimatedR15, buildAvatar, buildAsset, bodyColors, brick, T, fxOf, loadImage, loadMesh, tintMesh };
