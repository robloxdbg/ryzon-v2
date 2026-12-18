'use strict';

const fs = require('fs'); const path = require('path');
const ROOT = process.env.RENDER_CONTENT || path.join(__dirname, '..', 'content');
let _dir;
function dir() {
  if (_dir) return _dir;
  const cur = path.join(ROOT, 'CURRENT');
  if (!fs.existsSync(cur)) throw new Error('client content missing: run render/tools/fetch-client-content.sh');
  return (_dir = path.join(ROOT, fs.readFileSync(cur, 'utf8').trim()));
}

function rbxasset(url) {
  const rel = String(url).replace(/^rbxasset:\/\//i, '').replace(/\\/g, '/');
  const d = dir();
  for (const root of ['', 'textures2', 'textures3', 'avatar', 'models', 'extra-models']) {
    const top = rel.split('/')[0];
    const candidates = root ? [path.join(d, root, rel.replace(/^textures\//, '')), path.join(d, root, rel)] : [path.join(d, rel)];
    if (top === 'avatar') candidates.push(path.join(d, 'avatar', rel.replace(/^avatar\//, '')));
    for (const c of candidates) if (fs.existsSync(c) && fs.statSync(c).isFile()) return c;
  }
  return null;
}
module.exports = { dir, rbxasset };
