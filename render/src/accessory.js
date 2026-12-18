'use strict';


const rbxm = require('./rbxm'); const assets = require('./assets');


const KINDS = { 8: 1, 41: 2, 42: 3, 43: 4, 44: 5, 45: 6, 46: 7, 47: 8 };
const IDENTITY = { p: [0, 0, 0], r: [1, 0, 0, 0, 1, 0, 0, 0, 1] };

const esc = s => String(s).replace(/[&<>"]/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' })[c]);
const num = v => (Number.isFinite(+v) ? +v : 0);
const string = (n, v) => `<string name="${n}">${esc(v)}</string>`;
const vector = (n, v) => `<Vector3 name="${n}"><X>${num(v[0])}</X><Y>${num(v[1])}</Y><Z>${num(v[2])}</Z></Vector3>`;
const cframe = (n, c) => `<CoordinateFrame name="${n}"><X>${num(c.p[0])}</X><Y>${num(c.p[1])}</Y><Z>${num(c.p[2])}</Z>` +
  c.r.map((v, i) => `<R${Math.floor(i / 3)}${i % 3}>${num(v)}</R${Math.floor(i / 3)}${i % 3}>`).join('') + '</CoordinateFrame>';
const content = (n, v) => `<Content name="${n}"><url>${esc(v)}</url></Content>`;
const item = (cls, props, children = '') => `<Item class="${cls}" referent="RBX${cls}"><Properties>${props}</Properties>${children}</Item>`;

const link = v => { const id = v ? assets.idOf(v) : null; return id ? 'rbxassetid://' + id : ''; };

function convert(model, assetTypeId) {
  const acc = model.all.find(i => i.ClassName === 'Accessory' || i.ClassName === 'Hat');
  const handle = acc && acc.children.find(c => c.Name === 'Handle');
  if (!handle) throw new Error('not an accessory with a Handle');
  const P = handle.props; const size = P.size || P.Size || [1, 1, 1];
  let mesh;
  if (handle.ClassName === 'MeshPart') {
    const init = P.InitialSize || size;
    mesh = { id: P.MeshId || P.MeshID || P.MeshContent, texture: P.TextureID || P.TextureContent,
      scale: size.map((v, i) => (init[i] ? v / init[i] : 1)), offset: [0, 0, 0], tint: [1, 1, 1] };
  } else {
    const sm = handle.children.find(c => c.ClassName === 'SpecialMesh' || c.ClassName === 'FileMesh');
    if (sm) mesh = { id: sm.props.MeshId, texture: sm.props.TextureId, scale: sm.props.Scale || [1, 1, 1],
      offset: sm.props.Offset || [0, 0, 0], tint: sm.props.VertexColor || [1, 1, 1] };
  }
  if (!mesh || !link(mesh.id)) throw new Error('handle has no mesh');
  const rgb = P.Color3uint8 || P.Color || [163 / 255, 162 / 255, 165 / 255];
  const packed = rgb.reduce((a, v) => a * 256 + Math.round(Math.min(Math.max(v, 0), 1) * 255), 255);
  const children = item('SpecialMesh', string('Name', 'Mesh') + '<token name="MeshType">5</token>' + vector('Scale', mesh.scale) +
    vector('Offset', mesh.offset) + vector('VertexColor', mesh.tint) + content('MeshId', link(mesh.id)) + content('TextureId', link(mesh.texture))) +
    handle.children.filter(c => c.ClassName === 'Attachment' && c.props.CFrame)
      .map(a => item('Attachment', string('Name', a.Name) + cframe('CFrame', a.props.CFrame))).join('');
  const part = item('Part', string('Name', 'Handle') + vector('size', size) + cframe('CFrame', IDENTITY) +
    `<Color3uint8 name="Color3uint8">${packed}</Color3uint8><float name="Transparency">${num(P.Transparency)}</float>`, children);
  return '<roblox version="4">' + item('Accessory', string('Name', acc.Name) + `<token name="AccessoryType">${KINDS[assetTypeId] || KINDS[8]}</token>` +
    cframe('AttachmentPoint', acc.props.AttachmentPoint || IDENTITY), part) + '</roblox>';
}


function convertHead(sm) {
  const P = sm.props;
  if (!link(P.MeshId)) throw new Error('head has no mesh');
  return '<roblox version="4">' + item('SpecialMesh', string('Name', 'Mesh') + '<token name="MeshType">5</token>' + vector('Scale', P.Scale || [1, 1, 1]) +
    vector('Offset', P.Offset || [0, 0, 0]) + vector('VertexColor', P.VertexColor || [1, 1, 1]) + content('MeshId', link(P.MeshId)) + content('TextureId', link(P.TextureId))) + '</roblox>';
}


function convertBody(meshes) {
  const int = (n, v) => `<int64 name="${n}">${Math.max(0, Math.trunc(num(v)))}</int64>`;
  return '<roblox version="4">' + meshes.map(m => item('CharacterMesh', string('Name', m.Name || 'CharacterMesh') + int('BaseTextureId', m.props.BaseTextureId) +
    `<token name="BodyPart">${num(m.props.BodyPart)}</token>` + int('MeshId', m.props.MeshId) + int('OverlayTextureId', m.props.OverlayTextureId))).join('') + '</roblox>';
}

async function build(id) {
  const model = rbxm.parse(await assets.get(id));
  if (!model.all.some(i => i.ClassName === 'Accessory' || i.ClassName === 'Hat')) {
    const meshes = model.all.filter(i => i.ClassName === 'CharacterMesh');
    if (meshes.length) return convertBody(meshes);
    const head = model.all.find(i => i.ClassName === 'SpecialMesh' && i.props.MeshId);
    if (head) return convertHead(head);
  }
  return convert(model, assets.typeOf(id));
}

module.exports = { build, convert };
