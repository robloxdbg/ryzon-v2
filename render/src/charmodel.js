'use strict';




const CF = require('./cframe'); const assets = require('./assets');
const r15 = require('./r15');

const BODY = new Set([17, 27, 28, 29, 30, 31, 79]);
const COLOR_OF = n => n === 'Head' ? 'Head' : /Torso/.test(n) ? 'Torso' : /^Left.*(Arm|Hand)$/.test(n) ? 'Left Arm' : /^Right.*(Arm|Hand)$/.test(n) ? 'Right Arm' : /^Left/.test(n) ? 'Left Leg' : 'Right Leg';

const esc = s => String(s).replace(/[&<>"]/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' })[c]);
const num = v => (Number.isFinite(+v) ? +v : 0);
const string = (n, v) => `<string name="${n}">${esc(v)}</string>`;
const float = (n, v) => `<float name="${n}">${num(v)}</float>`;
const bool = (n, v) => `<bool name="${n}">${v ? 'true' : 'false'}</bool>`;
const token = (n, v) => `<token name="${n}">${num(v)}</token>`;
const vector = (n, v) => `<Vector3 name="${n}"><X>${num(v[0])}</X><Y>${num(v[1])}</Y><Z>${num(v[2])}</Z></Vector3>`;
const color = (n, v) => `<Color3 name="${n}"><R>${num(v[0])}</R><G>${num(v[1])}</G><B>${num(v[2])}</B></Color3>`;
const cframe = (n, c) => `<CoordinateFrame name="${n}"><X>${num(c.p[0])}</X><Y>${num(c.p[1])}</Y><Z>${num(c.p[2])}</Z>` +
  c.r.map((v, i) => `<R${Math.floor(i / 3)}${i % 3}>${num(v)}</R${Math.floor(i / 3)}${i % 3}>`).join('') + '</CoordinateFrame>';
const content = (n, v) => `<Content name="${n}"><url>${esc(v)}</url></Content>`;
const link = v => { const id = v ? assets.idOf(v) : null; return id ? 'rbxassetid://' + id : ''; };
const item = (cls, referent, props, children = '') => `<Item class="${cls}" referent="${referent}"><Properties>${props}</Properties>${children}</Item>`;


async function build(desc, h) {
  const body = { ...desc, assets: (desc.assets || []).filter(a => BODY.has(a.assetType?.id ?? a.assetTypeId)) };
                                                             
  const avatar = await r15.build(body, h, undefined, { layers: false, scaled: false });
  const source = avatar.rig.parts;
  const scales = desc.scales || {};
  const scale = name => name === 'Head' ? Array(3).fill(scales.head || 1)
    : name === 'HumanoidRootPart' ? [1, 1, 1] : [scales.width || 1, scales.height || 1, scales.depth || 1];

  const parts = {};
  for (const [name, part] of Object.entries(source)) {
    const s = scale(name);
    const attach = Object.fromEntries(Object.entries(part.attach).map(([n, c]) => [n, { p: c.p.map((v, i) => v * s[i]), r: c.r }]));
    parts[name] = { ...part, attach, size: (part.size || [2, 2, 1]).map((v, i) => v * s[i]) };
  }
  const world = r15.solveWorld(parts);

  
  let lowest = 0;
  for (const side of ['Left', 'Right']) { const foot = side + 'Foot'; if (world[foot]) lowest = Math.min(lowest, world[foot].p[1] - parts[foot].size[1] / 2); }
  const rootSize = parts.HumanoidRootPart.size;
  const hipHeight = -lowest - rootSize[1] / 2;

  
  let headMesh = parts.Head.inst?.children.find(c => c.ClassName === 'SpecialMesh');
  let face = parts.Head.inst?.children.find(c => c.ClassName === 'Decal')?.props.Texture;
  const worn = [79, 17].map(t => body.assets.find(a => (a.assetType?.id ?? a.assetTypeId) === t)).find(Boolean);
  if (worn) {
    try {
      const sm = (await h.loadModel(worn.id)).all.find(i => i.ClassName === 'SpecialMesh' && i.props.MeshId);
      if (sm) { headMesh = sm; if (sm.props.TextureId && link(sm.props.TextureId)) face = null; }
    } catch (e) { console.warn('head', worn.id, e.message); }
  }
  const faceWorn = (desc.assets || []).find(a => (a.assetType?.id ?? a.assetTypeId) === 18);
  if (faceWorn && face !== null) { try { face = (await h.loadModel(faceWorn.id)).all.find(i => i.ClassName === 'Decal')?.props.Texture || face; } catch (e) { console.warn('face', faceWorn.id, e.message); } }

  const colors = h.bodyColors(desc);
  const packed = c => c.reduce((a, v) => a * 256 + Math.round(Math.min(Math.max(v, 0), 1) * 255), 255);
  const joints = Object.fromEntries(r15.JOINTS.map(([p0, p1, att]) => [p1, { p0, att }]));
  let xml = item('Humanoid', 'RBXHumanoid', string('Name', 'Humanoid') + float('Health_XML', 100) + float('Health', 100) + float('HipHeight', hipHeight) +
    float('MaxHealth', 100) + token('RigType', 1));
  for (const name of ['HumanoidRootPart', ...r15.ORDER, 'Head']) {
    const part = parts[name]; if (!part || !world[name]) continue;
    let children = Object.entries(part.attach).map(([n, c], i) => item('Attachment', `A${name}${i}`, string('Name', n) + cframe('CFrame', c))).join('');
    const joint = joints[name];
    if (joint && parts[joint.p0]?.attach[joint.att] && part.attach[joint.att]) {
      children += item('Motor6D', `M${name}`, string('Name', joint.att.replace('RigAttachment', '')) + `<Ref name="Part0">P${joint.p0}</Ref><Ref name="Part1">P${name}</Ref>` +
        cframe('C0', parts[joint.p0].attach[joint.att]) + cframe('C1', part.attach[joint.att]));
    }
    const rgb = colors[COLOR_OF(name)] || [0.64, 0.64, 0.65];
    const common = string('Name', name) + cframe('CFrame', world[name]) + vector('size', part.size) + bool('Anchored', false);
    if (name === 'HumanoidRootPart') xml += item('Part', 'P' + name, common + float('Transparency', 1), children);
    else if (name === 'Head') {
      if (headMesh) children += item('SpecialMesh', 'SMHead', string('Name', 'Mesh') + token('MeshType', headMesh.props.MeshType ?? 5) +
        vector('Scale', (headMesh.props.Scale || [1, 1, 1]).map(v => v * (scales.head || 1))) + vector('Offset', headMesh.props.Offset || [0, 0, 0]) + vector('VertexColor', headMesh.props.VertexColor || [1, 1, 1]) +
        (link(headMesh.props.MeshId) ? content('MeshId', link(headMesh.props.MeshId)) : '') + (link(headMesh.props.TextureId) ? content('TextureId', link(headMesh.props.TextureId)) : ''));
      if (face) children += item('Decal', 'DFace', string('Name', 'face') + content('Texture', link(face) || face) + token('Face', 5));
      xml += item('Part', 'P' + name, common + float('Transparency', part.transparency || 0) + `<Color3uint8 name="Color3uint8">${packed(rgb)}</Color3uint8>`, children);
    } else {
      xml += item('AvatarMeshPart', 'P' + name, common + vector('InitialSize', part.init || part.size) + content('MeshId', link(part.meshId)) +
        (link(part.tex) ? content('TextureID', link(part.tex)) : '') + bool('CanCollide', false) + color('Color', rgb) + float('Transparency', part.transparency || 0), children);
    }
  }
  return '<roblox version="4">' + item('Model', 'RBXRig', string('Name', 'Rig'), xml) + '</roblox>';
}


function describe(query) {
  const list = (query.get('assets') || '').split(',').filter(Boolean).slice(0, 60).map(x => x.split(':').map(Number)).filter(x => x.length === 2 && x.every(Number.isSafeInteger));
  const hex = (query.get('colors') || '').split(',').filter(c => /^[0-9a-fA-F]{6}$/.test(c));
  const names = ['head', 'torso', 'rightArm', 'leftArm', 'rightLeg', 'leftLeg'];
  const [height, width, head, depth] = (query.get('scales') || '').split(',').map(v => { const n = Number(v); return n >= 0.5 && n <= 1.5 ? n : 1; });
  return { playerAvatarType: 'R15', assets: list.map(([id, type]) => ({ id, assetType: { id: type } })),
    bodyColor3s: hex.length === 6 ? Object.fromEntries(names.map((n, i) => [n + 'Color3', hex[i]])) : undefined,
    scales: { height: height || 1, width: width || 1, head: head || 1, depth: depth || 1 } };
}

module.exports = { build, describe };
