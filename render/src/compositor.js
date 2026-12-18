'use strict';









const fs = require('fs'); const path = require('path');
const mesh = require('./mesh'); const { Img, drawTri } = require('./image'); const content = require('./content');

const W = 1024, H = 512, SX = 1024 / 1364;
const cache = new Map();
function compMesh(name) {
  if (!cache.has(name)) cache.set(name, mesh.parse(fs.readFileSync(path.join(content.dir(), 'avatar', 'compositing', name + '.mesh'))));
  return cache.get(name);
}

async function drawMesh(dst, name, tex, color) {
  const m = await compMesh(name); const P = m.positions, T = m.uvs, I = m.indices;
  for (let i = 0; i < I.length; i += 3) {
    const p = [], t = [];
    for (let k = 0; k < 3; k++) { const v = I[i + k]; p.push([P[v * 3] * SX, H - P[v * 3 + 1]]); t.push([T[v * 2], T[v * 2 + 1]]); }
    drawTri(dst, p, t, tex, color);
  }
}


async function slotRect(slot) {
  const m = await compMesh('CompositExtraSlot' + slot); const P = m.positions;
  let x0 = Infinity, x1 = -Infinity, y0 = Infinity, y1 = -Infinity;
  for (let i = 0; i < P.length; i += 3) { x0 = Math.min(x0, P[i]); x1 = Math.max(x1, P[i]); y0 = Math.min(y0, P[i + 1]); y1 = Math.max(y1, P[i + 1]); }
  const ix0 = x0 + 8, ix1 = x1 - 8, iy0 = y0 + 8, iy1 = y1 - 8; 
  return { x: Math.ceil(ix0 * SX), w: Math.ceil((ix1 - ix0) * SX), yTop: iy1, h: iy1 - iy0 };
}


function slotUV(r, u, v) { return [(r.x + r.w * u) / W, (r.yTop - r.h * v) / H]; }

const c255 = c => c.map(x => Math.round(x * 255)).concat(255);






async function r6Atlas(colors, { pants, shirt, tshirt, face, accessories = [], packageTextures = {} }) {
  const atlas = new Img(W, H);
  const base = [['CompositTorsoBase', 'Torso'], ['CompositLeftArmBase', 'Left Arm'], ['CompositRightArmBase', 'Right Arm'], ['CompositLeftLegBase', 'Left Leg'], ['CompositRightLegBase', 'Right Leg']];
  for (const [name, part] of base) await drawMesh(atlas, name, null, c255(colors[part]));
  for (const [name, part] of base) if (packageTextures[part]?.base) await drawMesh(atlas, name, packageTextures[part].base);
  for (const [name, tex] of [['CompositPantsTemplate', pants], ['CompositShirtTemplate', shirt], ['CompositTShirt', tshirt]]) if (tex) await drawMesh(atlas, name, tex);
  for (const [name, part] of base) if (packageTextures[part]?.overlay) await drawMesh(atlas, name, packageTextures[part].overlay);
  const slots = { acc: [] };
  for (let i = 0; i < Math.min(accessories.length, 4); i++) { await drawMesh(atlas, 'CompositExtraSlot' + i, accessories[i]); slots.acc.push(await slotRect(i)); }
  if (face) {
    await drawMesh(atlas, 'CompositExtraSlot4', null, c255(colors.Head));
    await drawMesh(atlas, 'CompositExtraSlot4', face);
    slots.face = await slotRect(4);
  }
  return { atlas, slots };
}

module.exports = { r6Atlas, slotUV, slotRect, drawMesh, W, H, SX };
