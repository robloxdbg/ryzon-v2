'use strict';

const crypto = require('crypto'); const rbxm = require('./rbxm');


const CONTENT = new Set(('Texture LinkedSource SoundId Image ColorMap EmissiveMaskContent MetalnessMap NormalMap RoughnessMap TexturePack AnimationId MeshId ' +
  'TextureId BottomImage MidImage TopImage HoverImage PressedImage Asset PackageIdSerialize ShirtTemplate PantsTemplate TextureID CageMeshId HSRAssetId ' +
  'TemporaryCageMeshId MoonTextureId SkyboxBk SkyboxDn SkyboxFt SkyboxLf SkyboxRt SkyboxUp SunTextureId Graphic MeshID Video CursorIcon Icon ' +
  'ReferenceMeshId OverlayTextureId BaseTextureId Face6 SelectionImageObject').split(' '));
const BINARY = new Set(('CollisionGroupData AttributesSerialize Tags AngleAttenuation DistanceAttenuation MaterialColors PhysicsGrid SmoothGrid ' +
  'SerializedEmulatedPolicyInfo SerializedDefaultAttributes PhysicsData GuidBinaryString HiddenServices VisibleServices MeshData ChildData ' +
  'MeshData2 ModelMeshData SmoothGridData AeroMeshData SlimHash InitialSize2').split(' '));


const SKIP = new Set(['UniqueId', 'HistoryId', 'SourceAssetId', 'Capabilities', 'DefinesCapabilities']);


const clean = s => String(s).replace(/[^\t\n\r\x20-퟿-�\u{10000}-\u{10ffff}]/gu, '');
const esc = s => clean(s).replace(/[&<>"]/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' })[c]);
const num = v => (Number.isNaN(+v) ? 'NAN' : v === Infinity ? 'INF' : v === -Infinity ? '-INF' : String(+v));
const xyz = (v, names = ['X', 'Y', 'Z']) => names.map((n, i) => `<${n}>${num(v[i])}</${n}>`).join('');
const frame = c => xyz(c.p) + c.r.map((v, i) => `<R${Math.floor(i / 3)}${i % 3}>${num(v)}</R${Math.floor(i / 3)}${i % 3}>`).join('');
const rgb = c => c.reduce((a, v) => a * 256 + Math.round(Math.min(Math.max(v, 0), 1) * 255), 255);


function convert(buf) { const parts = []; convertTo(buf, b => parts.push(b)); return Buffer.concat(parts).toString('utf8'); }


function convertTo(buf, sink) {
  const model = rbxm.parse(buf);
  if (!model.types) return sink(buf); 
  const referent = new Map(model.all.map((x, i) => [x.ref, 'RBX' + i]));
  const shared = new Map();
  let pending = [], size = 0;
  const flush = () => { if (pending.length) sink(Buffer.from(pending.join(''))); pending = []; size = 0; };
  const out = { push: text => { pending.push(text); if ((size += text.length) > 1 << 20) flush(); } };
  out.push('<roblox xmlns:xmime="http://www.w3.org/2005/05/xmlmime" version="4">\n');

  const property = (inst, name, type, value) => {
    const n = esc(name); const tag = (t, body) => `<${t} name="${n}">${body}</${t}>`;
    switch (type) {
      case 0x01: case 0x1d: {
        const raw = inst.raw?.[name];
        if (BINARY.has(name)) return tag('BinaryString', raw ? raw.toString('base64') : '');
        const text = raw ? raw.toString('utf8') : String(value);
        if (name === 'Source') return tag('ProtectedString', '<![CDATA[' + clean(text).replaceAll(']]>', ']]]]><![CDATA[>') + ']]>');
        if (CONTENT.has(name)) return tag('Content', text ? `<url>${esc(text)}</url>` : '<null></null>');
        return tag('string', esc(text));
      }
      case 0x02: return tag('bool', value ? 'true' : 'false');
      case 0x03: return tag('int', num(value));
      case 0x04: return tag('float', num(value));
      case 0x05: return tag('double', num(value));
      case 0x06: return tag('UDim', `<S>${num(value.scale)}</S><O>${value.offset}</O>`);
      case 0x07: return tag('UDim2', `<XS>${num(value.xs)}</XS><XO>${value.xo}</XO><YS>${num(value.ys)}</YS><YO>${value.yo}</YO>`);
      case 0x08: return tag('Ray', `<origin>${xyz(value.slice(0, 3))}</origin><direction>${xyz(value.slice(3))}</direction>`);
      case 0x09: return tag('Faces', `<faces>${value}</faces>`);
      case 0x0a: return tag('Axes', `<axes>${value}</axes>`);
      case 0x0b: return tag('int', num(value));
      case 0x0c: return tag('Color3', xyz(value, ['R', 'G', 'B']));
      case 0x0d: return tag('Vector2', xyz(value, ['X', 'Y']));
      case 0x0e: return tag('Vector3', xyz(value));
      case 0x10: return tag('CoordinateFrame', frame(value));
      case 0x1e: return tag('OptionalCoordinateFrame', value ? `<CFrame>${frame(value)}</CFrame>` : '');
      case 0x12: return tag('token', num(value));
      case 0x13: return tag('Ref', referent.get(value) || 'null');
      case 0x15: return tag('NumberSequence', value.map(k => k.map(num).join(' ') + ' ').join(''));
      case 0x16: return tag('ColorSequence', value.map(k => k.map(num).join(' ') + ' ').join(''));
      case 0x17: return tag('NumberRange', value.map(num).join(' ') + ' ');
      case 0x18: return tag('Rect2D', `<min>${xyz(value.slice(0, 2), ['X', 'Y'])}</min><max>${xyz(value.slice(2), ['X', 'Y'])}</max>`);
      case 0x19: return tag('PhysicalProperties', value ? '<CustomPhysics>true</CustomPhysics>' +
        ['Density', 'Friction', 'Elasticity', 'FrictionWeight', 'ElasticityWeight'].map((k, i) => `<${k}>${num(value[i])}</${k}>`).join('') : '<CustomPhysics>false</CustomPhysics>');
      case 0x1a: return tag('Color3uint8', rgb(value));
      case 0x1b: return tag('int64', num(value));
      case 0x1c: {
        const bytes = Buffer.from(value || []); const key = crypto.createHash('md5').update(bytes).digest('base64');
        shared.set(key, bytes); return tag('SharedString', key);
      }
      case 0x1f: return tag('UniqueId', value);
      case 0x20: return tag('Font', `<Family><url>${esc(value.family)}</url></Family><Weight>${value.weight}</Weight><Style>${value.style ? 'Italic' : 'Normal'}</Style>`);
      case 0x21: return tag('SecurityCapabilities', num(value));
      case 0x22: return tag('Content', value ? `<url>${esc(value)}</url>` : '<null></null>');
      default: return '';
    }
  };

  
  const stack = model.roots.slice().reverse();
  while (stack.length) {
    const inst = stack.pop();
    if (inst === null) { out.push('</Item>\n'); continue; }
    const types = model.types[inst.ClassName] || {};
    out.push(`<Item class="${esc(inst.ClassName)}" referent="${referent.get(inst.ref)}"><Properties>`);
    for (const [name, value] of Object.entries(inst.props)) {
      
      if (SKIP.has(name) || types[name] === undefined || value === null && types[name] !== 0x19 && types[name] !== 0x1e) continue;
      out.push(property(inst, name, types[name], value));
    }
    out.push('</Properties>\n');
    stack.push(null);
    for (let i = inst.children.length - 1; i >= 0; i--) stack.push(inst.children[i]);
  }
  if (shared.size) {
    out.push('<SharedStrings>\n');
    for (const [key, bytes] of shared) out.push(`<SharedString md5="${key}">${bytes.toString('base64')}</SharedString>\n`);
    out.push('</SharedStrings>\n');
  }
  out.push('</roblox>\n');
  flush();
}

module.exports = { convert, convertTo };

if (require.main === module) {
  const fs = require('fs'); const [from, to] = process.argv.slice(2);
  const file = fs.openSync(to, 'w'); convertTo(fs.readFileSync(from), b => fs.writeSync(file, b)); fs.closeSync(file);
}
