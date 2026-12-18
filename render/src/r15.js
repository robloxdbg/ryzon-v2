'use strict';












const layered = require('./layered');
const fs = require('fs'); const path = require('path');
const CF = require('./cframe'); const rbxm = require('./rbxm'); const meshLib = require('./mesh');
const content = require('./content'); const { Img, drawTri } = require('./image');
const scaling = require('./scaling');

const W = 916, H = 568;
const DEG = Math.PI / 180;
const CANVAS = {
  torso: { x: 0, y: 0, w: 388, h: 272 }, leftArm: { x: 388, y: 0, w: 264, h: 284 }, rightArm: { x: 652, y: 0, w: 264, h: 284 },
  leftLeg: { x: 388, y: 284, w: 264, h: 284 }, rightLeg: { x: 652, y: 284, w: 264, h: 284 }, head: { x: 132, y: 272, w: 256, h: 296 },
};
const PART_CANVAS = {
  UpperTorso: 'torso', LowerTorso: 'torso', LeftUpperArm: 'leftArm', LeftLowerArm: 'leftArm', LeftHand: 'leftArm',
  RightUpperArm: 'rightArm', RightLowerArm: 'rightArm', RightHand: 'rightArm', LeftUpperLeg: 'leftLeg', LeftLowerLeg: 'leftLeg',
  LeftFoot: 'leftLeg', RightUpperLeg: 'rightLeg', RightLowerLeg: 'rightLeg', RightFoot: 'rightLeg',
};
const COLOR_OF = { torso: 'Torso', leftArm: 'Left Arm', rightArm: 'Right Arm', leftLeg: 'Left Leg', rightLeg: 'Right Leg' };
const PACKAGE_PARTS = {
  27: ['UpperTorso', 'LowerTorso'], 28: ['RightUpperArm', 'RightLowerArm', 'RightHand'], 29: ['LeftUpperArm', 'LeftLowerArm', 'LeftHand'],
  30: ['LeftUpperLeg', 'LeftLowerLeg', 'LeftFoot'], 31: ['RightUpperLeg', 'RightLowerLeg', 'RightFoot'],
};

const JOINTS = [
  ['HumanoidRootPart', 'LowerTorso', 'RootRigAttachment'], ['LowerTorso', 'UpperTorso', 'WaistRigAttachment'], ['UpperTorso', 'Head', 'NeckRigAttachment'],
  ['UpperTorso', 'LeftUpperArm', 'LeftShoulderRigAttachment'], ['LeftUpperArm', 'LeftLowerArm', 'LeftElbowRigAttachment'], ['LeftLowerArm', 'LeftHand', 'LeftWristRigAttachment'],
  ['UpperTorso', 'RightUpperArm', 'RightShoulderRigAttachment'], ['RightUpperArm', 'RightLowerArm', 'RightElbowRigAttachment'], ['RightLowerArm', 'RightHand', 'RightWristRigAttachment'],
  ['LowerTorso', 'LeftUpperLeg', 'LeftHipRigAttachment'], ['LeftUpperLeg', 'LeftLowerLeg', 'LeftKneeRigAttachment'], ['LeftLowerLeg', 'LeftFoot', 'LeftAnkleRigAttachment'],
  ['LowerTorso', 'RightUpperLeg', 'RightHipRigAttachment'], ['RightUpperLeg', 'RightLowerLeg', 'RightKneeRigAttachment'], ['RightLowerLeg', 'RightFoot', 'RightAnkleRigAttachment'],
];


const HIGHLIGHT = { 27: '25251062', 28: '25251071', 29: '25251081', 30: '25251138', 31: '25251144' };
const ORDER = ['RightHand', 'RightLowerArm', 'RightUpperArm', 'LeftHand', 'LeftLowerArm', 'LeftUpperArm', 'LowerTorso', 'UpperTorso',
  'LeftFoot', 'LeftLowerLeg', 'LeftUpperLeg', 'RightFoot', 'RightLowerLeg', 'RightUpperLeg'];

const attachmentsOf = inst => Object.fromEntries(inst.children.filter(c => c.ClassName === 'Attachment').map(c => [c.Name, c.props.CFrame || CF.I]));


const RIG_PARENT = {
  LowerTorso: 'HumanoidRootPart', UpperTorso: 'LowerTorso', Head: 'UpperTorso',
  LeftUpperArm: 'UpperTorso', LeftLowerArm: 'LeftUpperArm', LeftHand: 'LeftLowerArm',
  RightUpperArm: 'UpperTorso', RightLowerArm: 'RightUpperArm', RightHand: 'RightLowerArm',
  LeftUpperLeg: 'LowerTorso', LeftLowerLeg: 'LeftUpperLeg', LeftFoot: 'LeftLowerLeg',
  RightUpperLeg: 'LowerTorso', RightLowerLeg: 'RightUpperLeg', RightFoot: 'RightLowerLeg',
};

                                                                                    

const gearPose = require('./gearPose');
const thumbnailPoses = keyframe => gearPose.poses(keyframe, { ...RIG_PARENT, HumanoidRootPart: null });
let _rig;
function r15Rig() {
  if (_rig) return _rig;
  const m = rbxm.parse(fs.readFileSync(path.join(content.dir(), 'avatar', 'characterR15.rbxm')));
  const parts = {};
  for (const i of m.all) if (i.ClassName === 'MeshPart' || (i.ClassName === 'Part' && ['Head', 'HumanoidRootPart'].includes(i.Name)))
    parts[i.Name] = { inst: i, size: i.props.size || i.props.Size, init: i.props.InitialSize, meshId: i.props.MeshId || i.props.MeshContent, tex: i.props.TextureID || i.props.TextureContent, attach: attachmentsOf(i) };
  const face = m.all.find(i => i.ClassName === 'Decal' && i.parent?.Name === 'Head');
  return (_rig = { parts, defaultFace: face?.props.Texture });
}


function solveWorld(parts, pose) {
  const world = { HumanoidRootPart: pose?.HumanoidRootPart || CF.I };
  for (const [p0, p1, att] of JOINTS) {
    const a0 = parts[p0]?.attach[att], a1 = parts[p1]?.attach[att];
    if (!a0 || !a1 || !world[p0]) continue;
    const t = pose?.[p1];
    world[p1] = CF.mul(t ? CF.mul(CF.mul(world[p0], a0), t) : CF.mul(world[p0], a0), CF.inv(a1));
  }
  return world;
}


const compCache = new Map();
async function compMesh(name) {
  if (!compCache.has(name)) compCache.set(name, await meshLib.parse(fs.readFileSync(path.join(content.dir(), 'avatar', 'compositing', name + '.mesh'))));
  return compCache.get(name);
}
async function drawComp(dst, name, canvas, tex, color) {
  const m = await compMesh(name); const P = m.positions, U = m.uvs, I = m.indices;
  for (let i = 0; i < I.length; i += 3) {
    const p = [], t = [];
    for (let k = 0; k < 3; k++) { const v = I[i + k]; p.push([canvas.x + P[v * 3], canvas.y + canvas.h - P[v * 3 + 1]]); t.push([U[v * 2], U[v * 2 + 1]]); }
    drawTri(dst, p, t, tex, color);
  }
}



function fillCanvas(dst, c, rgba) {
  for (let y = c.y; y < c.y + c.h; y++) for (let x = c.x; x < c.x + c.w; x++) {
    const i = (y * dst.w + x) * 4;
    dst.data[i] = rgba[0]; dst.data[i + 1] = rgba[1]; dst.data[i + 2] = rgba[2]; dst.data[i + 3] = rgba[3];
  }
}



function drawCanvasTex(dst, c, img) {
  const p = [[c.x, c.y], [c.x + c.w, c.y], [c.x + c.w, c.y + c.h], [c.x, c.y + c.h]], t = [[0, 0], [1, 0], [1, 1], [0, 1]];
  drawTri(dst, [p[0], p[1], p[2]], [t[0], t[1], t[2]], img); drawTri(dst, [p[0], p[2], p[3]], [t[0], t[2], t[3]], img);
}

async function r15Atlas(colors, { shirt, pants, tshirt, partTex = {} }) {
  const atlas = new Img(W, H);
  const rgba = c => [c[0] * 255, c[1] * 255, c[2] * 255, 255];
  const layers = [['torso', 'R15CompositTorsoBase'], ['leftArm', 'R15CompositLeftArmBase'], ['rightArm', 'R15CompositRightArmBase'],
    ['leftLeg', 'R15CompositLeftArmBase'], ['rightLeg', 'R15CompositRightArmBase']];
  for (const [k] of layers) {
    fillCanvas(atlas, CANVAS[k], rgba(colors[COLOR_OF[k]]));
    if (partTex[k]) drawCanvasTex(atlas, CANVAS[k], partTex[k]);
  }
  
  let shirtLayer = shirt;
  if (tshirt) {
    shirtLayer = !shirt ? new Img(585, 559) : shirt.w === 585 && shirt.h === 559 ? new Img(585, 559, new Uint8ClampedArray(shirt.data)) : resample(shirt, 585, 559);
    const p = [[231, 74], [359, 74], [359, 202], [231, 202]], t = [[0, 0], [1, 0], [1, 1], [0, 1]];
    drawTri(shirtLayer, [p[0], p[1], p[2]], [t[0], t[1], t[2]], tshirt); drawTri(shirtLayer, [p[0], p[2], p[3]], [t[0], t[2], t[3]], tshirt);
  }
  if (pants) for (const [k, m] of [['torso', 'R15CompositTorsoBase'], ['leftLeg', 'R15CompositLeftArmBase'], ['rightLeg', 'R15CompositRightArmBase']]) await drawComp(atlas, m, CANVAS[k], pants);
  if (shirtLayer) for (const [k, m] of [['torso', 'R15CompositTorsoBase'], ['leftArm', 'R15CompositLeftArmBase'], ['rightArm', 'R15CompositRightArmBase']]) await drawComp(atlas, m, CANVAS[k], shirtLayer);
  return atlas;
}




const HEAD_PAD = 8;
function headTexture(colors, face) {
  const { w, h } = CANVAS.head, p = HEAD_PAD, tw = w + 2 * p, th = h + 2 * p;
  const img = new Img(tw, th);
  const inner = [[p, p], [p + w, p], [p + w, p + h], [p, p + h]], t = [[0, 0], [1, 0], [1, 1], [0, 1]];
  const quad = (src, color) => { drawTri(img, [inner[0], inner[1], inner[2]], [t[0], t[1], t[2]], src, color); drawTri(img, [inner[0], inner[2], inner[3]], [t[0], t[2], t[3]], src, color); };
  quad(null, [colors.Head[0] * 255, colors.Head[1] * 255, colors.Head[2] * 255, 255]);
  if (face) quad(face);
  
  const d = img.data;
  for (let y = 0; y < th; y++) {
    const sy = Math.min(Math.max(y - p, 0), h - 1) + p;
    for (let x = 0; x < tw; x++) {
      if (x >= p && x < p + w && y >= p && y < p + h) continue;
      const si = (sy * tw + Math.min(Math.max(x - p, 0), w - 1) + p) * 4, di = (y * tw + x) * 4;
      d[di] = d[si]; d[di + 1] = d[si + 1]; d[di + 2] = d[si + 2]; d[di + 3] = d[si + 3];
    }
  }
  return img;
}

const headUV = (u, v) => [(HEAD_PAD + u * CANVAS.head.w) / (CANVAS.head.w + 2 * HEAD_PAD), (HEAD_PAD + v * CANVAS.head.h) / (CANVAS.head.h + 2 * HEAD_PAD)];
function resample(img, w, h) { const o = new Img(w, h); const p = [[0, 0], [w, 0], [w, h], [0, h]], t = [[0, 0], [1, 0], [1, 1], [0, 1]]; drawTri(o, [p[0], p[1], p[2]], [t[0], t[1], t[2]], img); drawTri(o, [p[0], p[2], p[3]], [t[0], t[2], t[3]], img); return o; }


const toAtlas = c => (u, v) => [(c.x + u * c.w) / W, (c.y + v * c.h) / H];



async function animationPose(id, h) {
  const samples = await animationSamples(id, h).catch(() => null);
  if (samples?.length) return samples[0];
  const frames = await require('./robloxAnim').frames(id).catch(() => null);
  return frames?.length ? require('./pose').poseFromWorld(frames[0]) : null;
}





async function build(desc, h, pose, { layers = true, scaled = true } = {}) {
  const rig = r15Rig(); const colors = h.bodyColors(desc);
  const byType = {}; for (const a of desc.assets || []) (byType[a.assetType?.id ?? a.assetTypeId] ||= []).push(a.id);
  const first = t => byType[t]?.[0];

  
  const idle = first(51);
  if (idle) {
    const p = await animationPose(idle, h).catch(e => { console.warn('idle', idle, e.message); return null; });
    if (p) pose = { ...p, ...(pose || {}) };
  }

  
  
  
  const gear = first(h.T.Gear);
  let gearTool = null, gearModel = null;
  if (gear) {
    try {
      const m = await h.loadModel(gear); gearModel = m;
      gearTool = m.all.find(i => i.ClassName === 'Tool' || i.ClassName === 'HopperBin') || null;
      const custom = await gearPose.resolve(gearTool, m.all, h.loadModel, { ...RIG_PARENT, HumanoidRootPart: null });
                                                                        
      pose = { ...(pose || {}), RightUpperArm: CF.angles(90 * DEG, 0, 0), ...(custom || {}) };
    } catch (e) { console.warn('gear', gear, e.message); pose = { ...(pose || {}), RightUpperArm: CF.angles(90 * DEG, 0, 0) }; }
  }

  
  const parts = {}; for (const [n, p] of Object.entries(rig.parts)) parts[n] = { ...p };
  for (const [type, names] of Object.entries(PACKAGE_PARTS)) {
    const id = first(+type); if (!id) continue;
    try {
      const m = await h.loadModel(id);
      const folder = m.all.find(i => i.ClassName === 'Folder' && i.Name === 'R15ArtistIntent') || m.all.find(i => i.ClassName === 'Folder' && i.Name === 'R15Fixed') || m.all.find(i => i.ClassName === 'Folder' && i.Name === 'R15');
      for (const mp of (folder?.children || []).filter(c => c.ClassName === 'MeshPart' && names.includes(c.Name)))
        parts[mp.Name] = { inst: mp, transparency: mp.props.Transparency || 0, size: mp.props.size || mp.props.Size, init: mp.props.InitialSize, meshId: mp.props.MeshId || mp.props.MeshContent, tex: mp.props.TextureID || mp.props.TextureContent, attach: attachmentsOf(mp) };
    } catch (e) { console.warn('body part', id, e.message); }
  }

  
  
  
  
  let headMesh, headScale = [1.25, 1.25, 1.25], headOffset = [0, 0, 0], headTex = null;
  const wornHead = first(h.T.DynamicHead) || first(h.T.Head);
  const headAsset = wornHead;
  if (headAsset) try {
    const hm = await h.loadModel(headAsset);
    const sm = hm.all.find(i => i.ClassName === 'SpecialMesh');
    if (sm && sm.props.MeshId) { headMesh = await h.loadMesh(sm.props.MeshId); headScale = sm.props.Scale || [1, 1, 1]; headOffset = sm.props.Offset || headOffset; if (sm.props.TextureId) headTex = await h.loadImage(sm.props.TextureId); }
    const atts = hm.all.filter(i => i.ClassName === 'Vector3Value' && Array.isArray(i.props.Value) && i.props.Value.length === 3);
    
    if (atts.length && parts.Head) {
      const overrides = Object.fromEntries(atts.filter(i => parts.Head.attach[i.Name]).map(i => [i.Name, CF.at(...i.props.Value)]));
      parts.Head = { ...parts.Head, attach: { ...parts.Head.attach, ...overrides }, attachmentOverrides: overrides };
    }
    const headScaleType = sm?.children.find(i => i.ClassName === 'StringValue' && i.Name === 'AvatarPartScaleType');
    if (headScaleType && parts.Head) parts.Head.inst = { ...parts.Head.inst, children: [...parts.Head.inst.children.filter(i => i.Name !== 'AvatarPartScaleType'), headScaleType] };
  } catch (e) { headMesh = undefined; headOffset = [0, 0, 0]; headTex = null; console.warn('head', headAsset, e.message); }
  if (!headMesh) { headMesh = await h.builtin('heads/head.mesh'); headScale = [1, 1, 1]; }

  
  if (scaled) {
    scaling.apply(parts, desc.scales);
    headScale = scaling.multiply(headScale, parts.Head.avatarScale);
    headOffset = scaling.multiply(headOffset, parts.Head.avatarScale);
  }
  const world = solveWorld(parts, pose);
  const isDynamic = !!first(h.T.DynamicHead) && !!headTex;
  let face = headTex;
  if (!isDynamic) {
    let faceUrl = rig.defaultFace; const faceAsset = first(h.T.Face);
    if (faceAsset) { try { const d = (await h.loadModel(faceAsset)).all.find(i => i.ClassName === 'Decal'); if (d) faceUrl = d.props.Texture; } catch (e) { console.warn('face', faceAsset, e.message); } }
    face = faceUrl ? await h.loadImage(faceUrl).catch(e => { console.warn('face image', e.message); return null; }) : null;
  }

  
  const meshes = {};
  for (const n of ORDER) { const p = parts[n]; if (!p?.meshId || !world[n] || p.transparency >= 1) continue; try { meshes[n] = await h.loadMesh(p.meshId); } catch (e) { console.warn('body mesh', n, e.message); } }
  const scaleOf = p => p.init ? [p.size[0] / p.init[0], p.size[1] / p.init[1], p.size[2] / p.init[2]] : p.avatarScale || [1, 1, 1];
  let lowest = Infinity;
  for (const [n, m] of Object.entries(meshes)) { const g = h.place(m, world[n], scaleOf(parts[n])); for (let i = 1; i < g.positions.length; i += 3) lowest = Math.min(lowest, g.positions[i]); }
  const lift = CF.at(0, 100.01 - lowest, 0);
  for (const n of Object.keys(world)) world[n] = CF.mul(lift, world[n]);

  
  const attachWorld = name => { for (const [n, p] of Object.entries(parts)) if (world[n] && p.attach[name]) return { cf: CF.mul(world[n], p.attach[name]), part: n }; return null; };
  const accs = []; const fx = [];
  for (const t of Object.keys(byType).map(Number).filter(t => h.ACCESSORY.has(t))) for (const id of byType[t]) {
    try {
      const m = await h.loadModel(id); const acc = m.all.find(i => i.ClassName === 'Accessory' || i.ClassName === 'Hat');
      const handle = acc && acc.children.find(c => c.Name === 'Handle'); if (!handle) continue;
      const att = handle.children.find(c => c.ClassName === 'Attachment' && attachWorld(c.Name));
      const target = att ? attachWorld(att.Name) : { cf: CF.mul(world.Head, CF.at(0, 0.5, 0)), part: 'Head' };
      const factor = scaling.accessoryScale(target.part, scaling.scaleType(parts[target.part]?.inst), scaling.scaleType(handle), desc.scales);
      const attachment = att ? att.props.CFrame : acc.props.AttachmentPoint || CF.I;
      const scaledAttachment = { p: scaling.multiply(attachment.p, factor), r: attachment.r };
      const cf = CF.mul(target.cf, CF.inv(scaledAttachment));
      const pm = await h.partMesh(handle);
      const size = scaling.multiply(handle.props.size || handle.props.Size || [1,1,1], factor);
      accs.push({ assetId:+id, assetTypeId:t, attachWorld:target.cf, attach:scaledAttachment, handle, size, cframe: cf, onHead: target.part === 'Head', part: target.part, ...pm,
        scale: scaling.multiply(pm.scale, factor), offset: scaling.multiply(pm.offset, factor) });
      const refined=require('./refinement')(accs[accs.length-1], desc);
      fx.push(...h.fxOf(m.all, refined.cframe, handle.props.size || handle.props.Size, factor.map((v,i)=>v*(refined.refinementScale?.[i]??1))).map(e => ({ ...e, assetId: +id })));
    } catch (e) { console.warn('accessory', id, e.message); }
  }
  accs.reverse();

  
  let tool = null;
  if (gearTool) {
    try {
      const t = gearTool;
      const handle = t.children.find(c => c.Name === 'Handle');
      if (handle) {
        const grip = t.props.Grip || CF.I;
        const hand = parts.RightHand?.attach.RightGripAttachment || { p: [0, -0.15, 0], r: [1, 0, 0, 0, 0, 1, 0, -1, 0] };
        tool = { handle, cframe: CF.mul(CF.mul(world.RightHand, hand), CF.inv(grip)), part: 'RightHand', ...(await h.partMesh(handle)) };
        fx.push(...h.fxOf(gearModel.all, tool.cframe, handle.props.size || handle.props.Size).map(e => ({ ...e, tool: true })));
      }
    } catch (e) { console.warn('gear', gear, e.message); }
  }

  
  const garments = [];
  const layerTypes = Object.keys(byType).map(Number).filter(t => t >= 64 && t <= 72);
  if (layers && layerTypes.length) {
    const body = await layered.bodyCage(parts, world, h);
    for (const t of layerTypes) for (const id of byType[t]) {
      try {
        const m = await h.loadModel(id); const handle = m.all.find(i => i.ClassName === 'Accessory')?.children.find(c => c.Name === 'Handle');
        if (!handle) continue;
        const item = await h.partMesh(handle); const geometry = await layered.wrap(handle, item, body, h);
        if (geometry) garments.push({ geometry, item }); else console.warn('layered clothing', id, 'could not be fitted');
      } catch (e) { console.warn('layered clothing', id, e.message); }
    }
  }

  
  const tpl = async (id, cls, prop) => { if (!id) return null; try { const m = await h.loadModel(id); const x = m.all.find(i => i.ClassName === cls); return x ? await h.loadImage(x.props[prop]) : null; } catch (e) { console.warn(cls, id, e.message); return null; } };
  const [shirt, pants, tshirt] = await Promise.all([tpl(first(h.T.Shirt), 'Shirt', 'ShirtTemplate'), tpl(first(h.T.Pants), 'Pants', 'PantsTemplate'), tpl(first(h.T.TShirt), 'ShirtGraphic', 'Graphic')]);
                                                                             
                                                                               
  const partAtlases = {}, atlasCache = new Map();
  const plainAtlas = await r15Atlas(colors, { shirt, pants, tshirt });
  for (const n of ORDER) {
    const p = parts[n], canvas = PART_CANVAS[n];
    if (!p?.tex) { partAtlases[n] = plainAtlas; continue; }
    const key = canvas + ':' + p.tex;
    if (!atlasCache.has(key)) {
      const tex = await h.loadImage(p.tex).catch(e => { console.warn('body texture', n, e.message); return null; });
      atlasCache.set(key, tex ? await r15Atlas(colors, { shirt, pants, tshirt, partTex: { [canvas]: tex } }) : plainAtlas);
    }
    partAtlases[n] = atlasCache.get(key);
  }
  const headMap = headTexture(colors, face);

  
  const groups = []; const count = {}; const boxes = [];
  const add = (name, geometry, material, head = false, part = null) => groups.push({ name: name + (count[name] = (count[name] || 0) + 1), geometry, material, head, part });
  const withUV = (g, f) => { const uv = new Float32Array(g.uvs.length); for (let i = 0; i < uv.length; i += 2) { const r = f(g.uvs[i], g.uvs[i + 1]); uv[i] = r[0]; uv[i + 1] = r[1]; } return { ...g, uvs: uv }; };
  for (const a of [tool, ...accs].filter(Boolean)) {
    add('Handle', h.place(a.mesh, a.cframe, a.scale, a.offset), { kd: a.kd, ks: h.KS(a.kd), map: a.tex }, !!a.onHead, a.part);
    if(a.assetId) groups[groups.length-1].studio={assetId:a.assetId,assetTypeId:a.assetTypeId,attachWorld:a.attachWorld,attach:a.attach,base:a.cframe};
    boxes.push({ cframe: a.cframe, size: a.size || a.handle.props.size || a.handle.props.Size || [1, 1, 1], head: !!a.onHead, part: a.part });
  }
  for (const { geometry, item } of garments) {
    add('Handle', geometry, { kd: item.kd, ks: h.KS(item.kd), map: item.tex });
  }
  const headGeo = h.place(headMesh, world.Head, headScale, headOffset);
  add('Player', withUV(headGeo, headUV), { kd: colors.Head, ks: h.KS(colors.Head), map: headMap }, true, 'Head');
  boxes.push({ cframe: world.Head, faceFront: parts.Head.attach.FaceFrontAttachment && CF.mul(world.Head, parts.Head.attach.FaceFrontAttachment), size: parts.Head.size || [2, 1, 1], body: true, head: true, isHeadPart: true, part: 'Head' });
  for (const n of ORDER) {
    if (!meshes[n]) continue;
    const c = PART_CANVAS[n]; const color = colors[COLOR_OF[c]];
    add('Player', withUV(h.place(meshes[n], world[n], scaleOf(parts[n])), toAtlas(CANVAS[c])), { kd: color, ks: h.KS(color), map: partAtlases[n] }, false, n);
    boxes.push({ cframe: world[n], size: parts[n].size, body: true, part: n });
  }
  return { groups, parts: boxes, fx, rig: { parts, world, lift } };
}





async function animationSamples(id, h, fps = 30) {
  let m = await h.loadModel(id);
  let seq = m.all.find(i => i.ClassName === 'KeyframeSequence');
  if (!seq) {
    const weight = a => (a.children || []).filter(c => c.ClassName === 'NumberValue' && c.Name === 'Weight').reduce((s, c) => s + (c.props.Value || 0), 0);
    const anims = m.all.filter(i => i.ClassName === 'Animation' && (i.props.AnimationId || i.props.AnimationContent)).sort((a, b) => weight(b) - weight(a));
    const ref = anims[0] && String(anims[0].props.AnimationId || anims[0].props.AnimationContent).match(/(\d+)\s*$/);
    if (!ref) return null;
    m = await h.loadModel(ref[1]);
    seq = m.all.find(i => i.ClassName === 'KeyframeSequence');
  }
  
  const raw = (seq?.children || []).filter(c => c.ClassName === 'Keyframe')
    .map((k, i) => ({ i, t: k.props.Time || 0, pose: thumbnailPoses(k) || {} }))
    .filter(k => Object.keys(k.pose).length)
    .sort((a, b) => a.t - b.t || a.i - b.i);
  if (!raw.length) return null;
  const keys = []; for (const k of raw) { const prev = keys[keys.length - 1]; if (prev && Math.abs(prev.t - k.t) < 1e-6) keys[keys.length - 1] = k; else keys.push(k); }
  const dur = Math.max(keys[keys.length - 1].t, 1 / fps);
  const n = Math.max(2, Math.round(dur * fps) + 1);
  const names = new Set(); for (const k of keys) for (const p of Object.keys(k.pose)) names.add(p);
  const out = [];
  for (let i = 0; i < n; i++) {
    const t = (i / (n - 1)) * dur;
    let a = keys[0], b = keys[keys.length - 1];
    for (let k = 0; k < keys.length - 1; k++) if (keys[k].t <= t && keys[k + 1].t >= t) { a = keys[k]; b = keys[k + 1]; break; }
    const f = b.t > a.t ? (t - a.t) / (b.t - a.t) : 0;
    const pose = {};
    for (const p of names) pose[p] = CF.lerp(a.pose[p] || CF.I, b.pose[p] || CF.I, f);
    out.push(pose);
  }
  return out;
}






async function buildAnimated(desc, h, animationId) {
  
  const avatar = await build(desc, h, undefined, { layers: false });
  const { parts, lift } = avatar.rig;
  const samples = animationId
    ? await animationSamples(animationId, h).catch(e => { console.warn('animation', animationId, e.message); return null; })
    : null;
  const names = [...ORDER, 'Head'];
  const frames = (samples || [null]).map(pose => {
    const w = solveWorld(parts, pose); const f = {};
    for (const n of names) if (w[n]) f[n] = CF.mul(lift, w[n]);
    return f;
  });
  return { ...avatar, frames };
}






async function buildBodyPart(assetId, h, assetTypeId) {
  const mq = require('./mannequin');
  const model = await h.loadModel(assetId);
  const found = mq.bodyPartFolder(model);
  if (!found) throw new Error('item has no R15 body parts');
  const man = mq.mannequinParts(found.mannequin);
  const parts = { ...man.parts }; const focus = []; let faceRight = false;
  for (const mp of found.folder.children.filter(c => c.ClassName === 'MeshPart' && man.parts[c.Name])) {
    parts[mp.Name] = { ...mq.partOf(mp), color: man.parts[mp.Name].color };
    focus.push(mp.Name); if (mp.Name.includes('Right')) faceRight = true;
  }
  if (!focus.length) throw new Error('item has no body parts');
  const solved = solveWorld(parts, null);
  const world = Object.fromEntries(Object.entries(solved).map(([n, c]) => [n, CF.mul(mq.ROOT, c)]));
  const groups = []; let count = 0;
  const withUV = (g, f) => { const uv = new Float32Array(g.uvs.length); for (let i = 0; i < uv.length; i += 2) { const r = f(g.uvs[i], g.uvs[i + 1]); uv[i] = r[0]; uv[i + 1] = r[1]; } return { ...g, uvs: uv }; };
  const scaleOf = p => p.init ? [p.size[0] / p.init[0], p.size[1] / p.init[1], p.size[2] / p.init[2]] : [1, 1, 1];
  const add = (geometry, kd, map, head = false) => groups.push({ name: 'Player' + (++count), geometry, material: { kd, ks: h.KS(kd), map }, head });
  
  let highlight = null, highlightClothing = null;
  if (HIGHLIGHT[assetTypeId]) try {
    const item = (await h.loadModel(HIGHLIGHT[assetTypeId])).all.find(i => i.ClassName === 'Shirt' || i.ClassName === 'Pants');
    const template = item && await h.loadImage(item.props.ShirtTemplate || item.props.PantsTemplate);
    if (template) {
      const grey = man.parts.UpperTorso.color;
      const colors = Object.fromEntries(Object.values(COLOR_OF).map(n => [n, grey]));
      highlightClothing = item.ClassName === 'Shirt' ? { shirt: template } : { pants: template };
      highlight = await r15Atlas(colors, highlightClothing);
    }
  } catch (e) { console.warn('highlight', assetTypeId, e.message); }
  const headPart = parts.Head;
  if (headPart && world.Head) {
    const mesh = headPart.meshId ? await h.loadMesh(headPart.meshId) : await h.builtin('heads/head.mesh');
    const face = !headPart.meshId && man.face ? await h.loadImage(man.face) : headPart.tex ? await h.loadImage(headPart.tex) : null;
    const colors = { Head: headPart.color };
    add(withUV(h.place(mesh, world.Head, headPart.meshId ? scaleOf(headPart) : [1, 1, 1]), headUV), headPart.color, headTexture(colors, face), true);
  }
  for (const n of ORDER) {
    const p = parts[n]; if (!p?.meshId || !world[n] || p.transparency >= 1) continue;
    const mesh = await h.loadMesh(p.meshId);
    const map = p.tex ? await h.loadImage(p.tex).catch(e => { console.warn('body texture', n, e.message); return null; }) : null;
    const geometry = h.place(mesh, world[n], scaleOf(p));
    // Roblox draws its checker template only on body parts with no texture of their own; a textured part
    // (Headless Horseman, Korblox, most packages) is shown as it is.
    if (highlight && focus.includes(n) && !map) add(withUV(geometry, toAtlas(CANVAS[PART_CANVAS[n]])), p.color, highlight);
    else add(geometry, p.color, map);
  }
  const rotation = CF.mul(faceRight ? mq.FACE_RIGHT : mq.FACE_LEFT, mq.ROOT);
  const boxes = focus.filter(n => world[n]).map(n => ({ cframe: world[n], size: parts[n].size }));
  return { groups, parts: [], camera: mq.frame(rotation, boxes, mq.BODY_PART_MARGIN) };
}


async function buildHead(assetId, h) {
  const mq = require('./mannequin');
  const model = await h.loadModel(assetId);
  const folder = mq.bodyPartFolder(model)?.folder;
  const mp = folder?.children.find(c => c.ClassName === 'MeshPart' && c.Name === 'Head');
  const sm = model.all.find(i => i.ClassName === 'SpecialMesh' || (i.ClassName === 'MeshPart' && i.Name === 'Head'));
  const man = mq.mannequinParts('R15'); const color = man.parts.Head.color;
  let mesh, scale = [1, 1, 1], offset = [0, 0, 0], texUrl, size = null;
  if (mp) { const p = mq.partOf(mp); mesh = await h.loadMesh(p.meshId); texUrl = p.tex; size = p.size; if (p.init) scale = p.size.map((v, k) => v / p.init[k]); }
  else if (sm && sm.props.MeshId) { mesh = await h.loadMesh(sm.props.MeshId); scale = sm.props.Scale || scale; offset = sm.props.Offset || offset; texUrl = sm.props.TextureId || sm.props.TextureID; }
  else { mesh = await h.builtin('heads/head.mesh'); }
  const face = texUrl ? await h.loadImage(texUrl) : man.face ? await h.loadImage(man.face) : null;
  const geometry = h.place(mesh, CF.I, scale, offset);
  const uv = new Float32Array(geometry.uvs.length); for (let i = 0; i < uv.length; i += 2) { const r = headUV(geometry.uvs[i], geometry.uvs[i + 1]); uv[i] = r[0]; uv[i + 1] = r[1]; }
  
  const min = [Infinity, Infinity, Infinity], max = [-Infinity, -Infinity, -Infinity];
  for (let i = 0; i < geometry.positions.length; i += 3) for (let k = 0; k < 3; k++) { min[k] = Math.min(min[k], geometry.positions[i + k]); max[k] = Math.max(max[k], geometry.positions[i + k]); }
  const box = { cframe: CF.at(...min.map((v, k) => (v + max[k]) / 2)), size: size || max.map((v, k) => v - min[k]) };
  const camera = mq.frame(mq.eulerYXZ(15 * Math.PI / 180, 30 * Math.PI / 180), [box], mq.HEAD_MARGIN);
  return { groups: [{ name: 'Player1', geometry: { ...geometry, uvs: uv }, material: { kd: color, ks: h.KS(color), map: headTexture({ Head: color }, face) }, head: true }], parts: [], camera };
}

module.exports = { buildBodyPart, buildHead, build, buildAnimated, animationSamples, r15Atlas, CANVAS, solveWorld, JOINTS, ORDER };
