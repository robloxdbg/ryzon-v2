'use strict';
// Binary .rbxm writer: the inverse of rbxm.js. write(roots, types) serializes instances as rbxm.parse returns them
// ({ ClassName, props, raw, children }) with the property types parse recorded (model.types[class][prop]), so a
// subtree cut out of a place is saved as a model Studio and the client open. Chunks are written uncompressed.

const MAGIC = Buffer.from('<roblox!\x89\xff\r\n\x1a\n', 'latin1');

class W {
  constructor() { this.parts = []; }
  buf(b) { this.parts.push(Buffer.from(b)); }
  u8(v) { this.parts.push(Buffer.from([v & 255])); }
  u32(v) { const b = Buffer.alloc(4); b.writeUInt32LE(v >>> 0); this.parts.push(b); }
  i32(v) { const b = Buffer.alloc(4); b.writeInt32LE(v | 0); this.parts.push(b); }
  f32(v) { const b = Buffer.alloc(4); b.writeFloatLE(v); this.parts.push(b); }
  f64(v) { const b = Buffer.alloc(8); b.writeDoubleLE(v); this.parts.push(b); }
  str(s) { const b = Buffer.isBuffer(s) ? s : Buffer.from(String(s ?? ''), 'utf8'); this.u32(b.length); this.parts.push(b); }
  // count values of width w bytes each, stored big-endian and byte-interleaved (all first bytes, then all second bytes...)
  inter(rows, w) {
    const n = rows.length, out = Buffer.alloc(n * w);
    for (let i = 0; i < n; i++) for (let k = 0; k < w; k++) out[k * n + i] = rows[i][k];
    this.parts.push(out);
  }
  interU32(vals) { this.inter(vals.map(v => { const b = Buffer.alloc(4); b.writeUInt32BE(v >>> 0); return b; }), 4); }
  interI32(vals) { this.interU32(vals.map(v => ((v << 1) ^ (v >> 31)) >>> 0)); }
  interF32(vals) {
    this.interU32(vals.map(f => { const b = Buffer.alloc(4); b.writeFloatBE(f); const x = b.readUInt32BE(0); return ((x << 1) | (x >>> 31)) >>> 0; }));
  }
  interI64(vals) {
    this.inter(vals.map(v => { const n = BigInt(Math.trunc(v)); const z = BigInt.asUintN(64, (n << 1n) ^ (n >> 63n)); const b = Buffer.alloc(8); b.writeBigUInt64BE(z); return b; }), 8);
  }
  refs(vals) { const d = vals.map((v, i) => i === 0 ? v : v - vals[i - 1]); this.interI32(d); }
  done() { return Buffer.concat(this.parts); }
}

// The 24 axis-aligned rotations the format stores as one byte (same table as rbxm.js).
const ROT_ID = new Map();
(() => {
  const axes = [[1, 0, 0], [0, 1, 0], [0, 0, 1], [-1, 0, 0], [0, -1, 0], [0, 0, -1]];
  const cross = (a, b) => [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]];
  for (let x = 0; x < 6; x++) for (let y = 0; y < 6; y++) {
    if (x % 3 === y % 3) continue;
    const z = cross(axes[x], axes[y]);
    ROT_ID.set([axes[x][0], axes[y][0], z[0], axes[x][1], axes[y][1], z[1], axes[x][2], axes[y][2], z[2]].join(','), 6 * x + y + 1);
  }
})();

const to8 = c => Math.round(Math.min(Math.max(c, 0), 1) * 255);

function writeValues(w, type, vals, sstrIndex) {
  const n = vals.length;
  switch (type) {
    case 0x01: case 0x1d: for (const v of vals) w.str(v); return;
    case 0x02: for (const v of vals) w.u8(v ? 1 : 0); return;
    case 0x03: return w.interI32(vals.map(v => v | 0));
    case 0x04: return w.interF32(vals);
    case 0x05: for (const v of vals) w.f64(v); return;
    case 0x06: w.interF32(vals.map(v => v.scale)); return w.interI32(vals.map(v => v.offset));
    case 0x07: w.interF32(vals.map(v => v.xs)); w.interF32(vals.map(v => v.ys)); w.interI32(vals.map(v => v.xo)); return w.interI32(vals.map(v => v.yo));
    case 0x08: for (const v of vals) for (const f of v) w.f32(f); return;
    case 0x09: case 0x0a: for (const v of vals) w.u8(v); return;
    case 0x0b: case 0x12: return w.interU32(vals);
    case 0x0c: for (let k = 0; k < 3; k++) w.interF32(vals.map(v => v[k])); return;
    case 0x0d: for (let k = 0; k < 2; k++) w.interF32(vals.map(v => v[k])); return;
    case 0x0e: for (let k = 0; k < 3; k++) w.interF32(vals.map(v => v[k])); return;
    case 0x10: case 0x1e: {
      if (type === 0x1e) w.u8(0x10);
      const cfs = vals.map(v => v || { p: [0, 0, 0], r: [1, 0, 0, 0, 1, 0, 0, 0, 1] });
      for (const c of cfs) {
        const id = ROT_ID.get(c.r.map(x => Math.round(x)).join(','));
        if (id && c.r.every(x => x === Math.round(x))) w.u8(id); else { w.u8(0); for (const f of c.r) w.f32(f); }
      }
      for (let k = 0; k < 3; k++) w.interF32(cfs.map(c => c.p[k]));
      if (type === 0x1e) { w.u8(0x02); for (const v of vals) w.u8(v ? 1 : 0); }
      return;
    }
    case 0x13: return w.refs(vals);
    case 0x14: for (const v of vals) { const b = Buffer.alloc(6); b.writeInt16LE(v[0]); b.writeInt16LE(v[1], 2); b.writeInt16LE(v[2], 4); w.buf(b); } return;
    case 0x15: for (const v of vals) { w.u32(v.length); for (const k of v) for (const f of k) w.f32(f); } return;
    case 0x16: for (const v of vals) { w.u32(v.length); for (const k of v) for (const f of k) w.f32(f); } return;
    case 0x17: for (const v of vals) { w.f32(v[0]); w.f32(v[1]); } return;
    case 0x18: for (let k = 0; k < 4; k++) w.interF32(vals.map(v => v[k])); return;
    case 0x19: for (const v of vals) { if (!v) w.u8(0); else { w.u8(1); for (const f of v) w.f32(f); } } return;
    case 0x1a: for (let k = 0; k < 3; k++) w.buf(Buffer.from(vals.map(v => to8(v[k])))); return;
    case 0x1b: case 0x21: return w.interI64(vals);
    case 0x1c: return w.interU32(vals.map(v => sstrIndex(v)));
    case 0x1f: return w.inter(vals.map(h => Buffer.from(h, 'hex')), 16);
    case 0x20: for (const v of vals) { w.str(v.family); const b = Buffer.alloc(2); b.writeUInt16LE(v.weight); w.buf(b); w.u8(v.style); w.str(v.cached || ''); } return;
    case 0x22: {
      // Content: 1 = uri, 0 = none (object refs are not carried by the reader, so they are written as none)
      w.interI32(vals.map(v => (v ? 1 : 0))); const uris = vals.filter(Boolean); w.u32(uris.length); for (const u of uris) w.str(u);
      w.u32(0); w.u32(0); return;
    }
    default: throw new Error('rbxmWrite: unsupported property type 0x' + type.toString(16));
  }
}

// roots: instances (with descendants) to save; types: parse()'s model.types; meta: optional META entries.
// byRef: the source model's referent -> instance map (Ref properties hold source referents; refs leaving the saved tree become nil).
function write(roots, types, byRef = new Map(), meta = {}) {
  const all = []; const walk = x => { all.push(x); for (const c of x.children) walk(c); };
  for (const r of roots) walk(r);
  const ref = new Map(all.map((x, i) => [x, i]));
  const byClass = new Map();
  for (const x of all) { if (!byClass.has(x.ClassName)) byClass.set(x.ClassName, []); byClass.get(x.ClassName).push(x); }
  const classes = [...byClass.keys()].sort();
  const chunks = [];
  const chunk = (name, body) => { const h = Buffer.alloc(16); h.write(name, 0, 'latin1'); h.writeUInt32LE(0, 4); h.writeUInt32LE(body.length, 8); chunks.push(h, body); };

  if (Object.keys(meta).length) { const w = new W(); w.u32(Object.keys(meta).length); for (const [k, v] of Object.entries(meta)) { w.str(k); w.str(v); } chunk('META', w.done()); }

  const shared = []; const sharedIndex = new Map();
  const sstrIndex = b => { const key = Buffer.isBuffer(b) ? b.toString('base64') : String(b); if (!sharedIndex.has(key)) { sharedIndex.set(key, shared.length); shared.push(Buffer.isBuffer(b) ? b : Buffer.from(String(b))); } return sharedIndex.get(key); };
  const props = [];
  classes.forEach((cls, id) => {
    const list = byClass.get(cls);
    const w = new W(); w.i32(id); w.str(cls); w.u8(0); w.u32(list.length); w.refs(list.map(x => ref.get(x))); chunk('INST', w.done());
    const t = types[cls] || {};
    for (const [prop, type] of Object.entries(t)) {
      if (!list.every(x => prop in x.props)) continue;
      const vals = list.map(x => {
        const v = x.props[prop];
        if (type === 0x01 || type === 0x1d) return x.raw?.[prop] ?? (v?.__buf ?? v);
        if (type === 0x13) { const target = v == null || v < 0 ? null : byRef.get(v); return target && ref.has(target) ? ref.get(target) : -1; }
        return v;
      });
      const pw = new W(); pw.i32(id); pw.str(prop); pw.u8(type);
      try { writeValues(pw, type, vals, sstrIndex); } catch (e) { if (/unsupported/.test(e.message)) continue; throw e; }
      props.push(pw.done());
    }
  });
  if (shared.length) {
    const w = new W(); w.u32(0); w.u32(shared.length);
    for (const b of shared) { w.buf(require('crypto').createHash('md5').update(b).digest()); w.str(b); }
    chunk('SSTR', w.done());
  }
  for (const p of props) chunk('PROP', p);
  { const w = new W(); w.u8(0); w.u32(all.length); w.refs(all.map(x => ref.get(x))); w.refs(all.map(x => (x.parent && ref.has(x.parent) ? ref.get(x.parent) : -1))); chunk('PRNT', w.done()); }
  { const h = Buffer.alloc(16); h.write('END\0', 0, 'latin1'); h.writeUInt32LE(0, 4); h.writeUInt32LE(9, 8); chunks.push(h, Buffer.from('</roblox>')); }
  const head = Buffer.alloc(32); MAGIC.copy(head); head.writeUInt16LE(0, 14); head.writeInt32LE(classes.length, 16); head.writeInt32LE(all.length, 20);
  return Buffer.concat([head, ...chunks]);
}

module.exports = { write };
