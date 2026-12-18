'use strict';
// node tools/extract-scenes.js <Mobile.rbxl> : saves the Roblox app's avatar scenes as standalone models in scenes/.
//   avatar.rbxm  - ReplicatedStorage.AvatarSceneNew (the app's avatar editor stage) and the place's Lighting effects
//   classic.rbxm - ReplicatedStorage.AvatarEditorScene (the app's classic avatar editor room)
// Mobile.rbxl ships in the player's extracontent-places package.
const fs = require('fs'), path = require('path'), R = require('../src/rbxm'), W = require('../src/rbxmWrite');
const place = R.parse(fs.readFileSync(process.argv[2]));
const byRef = new Map(place.all.map(x => [x.ref, x]));
const service = name => place.roots.find(x => x.ClassName === name);
const child = (x, name) => x.children.find(c => c.Name === name) || (() => { throw new Error('missing ' + name); })();
const rs = service('ReplicatedStorage'), lighting = service('Lighting');
// The place's Lighting service carries the effects (Sky, Bloom, ColorCorrection); its own properties are kept on a
// Configuration named Lighting as plain values the renderer reads (a Lighting service can't live inside a model).
const types = JSON.parse(JSON.stringify(place.types));
const value = (cls, name, type, v) => { (types[cls] ??= {}).Name = 0x01; types[cls].Value = type; return { ClassName: cls, props: { Name: name, Value: v }, children: [], parent: null }; };
const cfg = { ClassName: 'Configuration', props: { Name: 'Lighting' }, children: [], parent: null }; (types.Configuration ??= {}).Name = 0x01;
for (const [k, t] of Object.entries(place.types.Lighting || {})) {
  const v = lighting.props[k]; if (v == null) continue;
  const cls = t === 0x0c || t === 0x1a ? 'Color3Value' : t === 0x0e ? 'Vector3Value' : t === 0x02 ? 'BoolValue' : (t === 0x04 || t === 0x05 || t === 0x03 || t === 0x12) ? 'NumberValue' : null;
  if (!cls) continue;
  const node = value(cls, k, cls === 'Color3Value' ? 0x0c : cls === 'Vector3Value' ? 0x0e : cls === 'BoolValue' ? 0x02 : 0x05, cls === 'NumberValue' ? Number(v) : v);
  node.parent = cfg; cfg.children.push(node);
}
for (const fx of lighting.children) { const copy = fx; cfg.children.push(copy); }
const save = (file, roots) => {
  const saved = roots.map(r => ({ ...r }));
  const out = W.write(roots, types, byRef);
  fs.writeFileSync(path.join(__dirname, '..', 'scenes', file), out);
  const back = R.parse(out); console.log(file, out.length, 'bytes,', back.all.length, 'instances');
};
const lightingRoots = cfg.children.filter(x => x.ClassName !== 'Configuration');
for (const fx of lighting.children) fx.parent = cfg;
const avatar = child(rs, 'AvatarSceneNew'), classic = child(rs, 'AvatarEditorScene');
avatar.parent = null; classic.parent = null; cfg.parent = null;
save('avatar.rbxm', [avatar, cfg]);
save('classic.rbxm', [classic, cfg]);
