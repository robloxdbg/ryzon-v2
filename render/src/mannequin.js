'use strict';



const fs = require('fs'); const path = require('path');
const CF = require('./cframe'); const rbxm = require('./rbxm'); const content = require('./content');

const DEG = Math.PI / 180;
const clientDir = () => process.env.RBX_CLIENT_DIR || path.join(__dirname, '..', 'content', 'native-0712');
const cache = new Map();
function loadMannequin(name) {
  const candidates = [path.join(clientDir(), 'content', 'models', 'Thumbnails', 'Mannequins', name + '.rbxm'),
    path.join(clientDir(), 'models', 'Thumbnails', 'Mannequins', name + '.rbxm'),
    path.join(content.dir(), 'models', 'Thumbnails', 'Mannequins', name + '.rbxm')];
  const file = candidates.find(p => fs.existsSync(p));
  if (!file) throw new Error('Missing mannequin ' + name);
  if (!cache.has(name)) cache.set(name, rbxm.parse(fs.readFileSync(file)));
  return cache.get(name);
}



const eulerYXZ = (x, y) => CF.mul(CF.angles(0, y, 0), CF.angles(x, 0, 0));
const FACE_LEFT = eulerYXZ(-20 * DEG, 20 * DEG), FACE_RIGHT = eulerYXZ(-20 * DEG, -20 * DEG);
const FOV = 30, BODY_PART_MARGIN = 1.2, HEAD_MARGIN = 1.1;



function frame(rotation, boxes, margin) {
  const target = CF.rotOnly(rotation), into = CF.inv(target);
  const min = [Infinity, Infinity, Infinity], max = [-Infinity, -Infinity, -Infinity];
  for (const b of boxes) for (const x of [-1, 1]) for (const y of [-1, 1]) for (const z of [-1, 1]) {
    const corner = CF.point(into, CF.point(b.cframe, [x * b.size[0] / 2, y * b.size[1] / 2, z * b.size[2] / 2]));
    for (let k = 0; k < 3; k++) { min[k] = Math.min(min[k], corner[k]); max[k] = Math.max(max[k], corner[k]); }
  }
  const distance = Math.max((max[0] - min[0]) / 2, (max[1] - min[1]) / 2) * margin / Math.tan(FOV * DEG / 2);
  const centre = CF.point(target, min.map((v, k) => (v + max[k]) / 2));
  const back = CF.vector(target, [0, 0, -1]); 
  return { position: centre.map((v, k) => v + back[k] * distance), direction: back, fov: FOV };
}

const attachmentsOf = inst => Object.fromEntries(inst.children.filter(c => c.ClassName === 'Attachment').map(c => [c.Name, c.props.CFrame || CF.I]));
const partOf = i => ({
  inst: i, size: i.props.size || i.props.Size, init: i.props.InitialSize, meshId: i.props.MeshId || i.props.MeshID || i.props.MeshContent,
  tex: i.props.TextureID || i.props.TextureContent, color: i.props.Color3uint8 || i.props.Color, transparency: i.props.Transparency || 0, attach: attachmentsOf(i),
});


function bodyPartFolder(model) {
  const folders = model.all.filter(i => i.ClassName === 'Folder' && (i.Name === 'R15ArtistIntent' || i.Name === 'R15Fixed' || i.Name === 'R15'));
  if (!folders.length) return null;
  const folder = folders.find(f => f.Name === 'R15ArtistIntent') || folders[0];
  const find = n => n.Name === 'AvatarPartScaleType' ? n : n.children.map(find).find(Boolean);
  const scaleType = find(folders[0])?.props.Value || 'Classic';
  return { folder, mannequin: scaleType === 'Classic' ? 'R15' : 'Rthro' };
}


function mannequinParts(name) {
  const m = loadMannequin(name); const parts = {};
  for (const i of m.all) if (i.ClassName === 'MeshPart' || (i.ClassName === 'Part' && ['Head', 'HumanoidRootPart'].includes(i.Name))) parts[i.Name] = partOf(i);
  const face = m.all.find(i => i.ClassName === 'Decal' && i.parent?.Name === 'Head');
  return { parts, face: face?.props.Texture };
}


const ROOT = CF.mul(CF.at(0, 5, 0), CF.angles(0, Math.PI, 0));

module.exports = { loadMannequin, mannequinParts, bodyPartFolder, partOf, frame, eulerYXZ, FACE_LEFT, FACE_RIGHT, ROOT, BODY_PART_MARGIN, HEAD_MARGIN };
