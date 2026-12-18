'use strict';



const zlib = require('zlib');

const MAGIC = Buffer.from('<roblox!\x89\xff\r\n\x1a\n', 'latin1');

function lz4Block(src, outLen) {
  const out = Buffer.alloc(outLen); let i = 0, o = 0;
  while (i < src.length) {
    const tok = src[i++]; let lit = tok >> 4;
    if (lit === 15) { let b; do { b = src[i++]; lit += b; } while (b === 255); }
    src.copy(out, o, i, i + lit); i += lit; o += lit;
    if (i >= src.length) break;
    const off = src[i] | (src[i + 1] << 8); i += 2;
    let ml = tok & 15;
    if (ml === 15) { let b; do { b = src[i++]; ml += b; } while (b === 255); }
    ml += 4;
    for (let k = 0; k < ml; k++) { out[o] = out[o - off]; o++; }
  }
  return out;
}

function decompress(buf, compLen, rawLen) {
  if (compLen === 0) return buf.subarray(0, rawLen);
  const data = buf.subarray(0, compLen);
  if (data[0] === 0x28 && data[1] === 0xb5 && data[2] === 0x2f && data[3] === 0xfd) return zlib.zstdDecompressSync ? zlib.zstdDecompressSync(data) 
    : Buffer.from(require('fzstd').decompress(data, Buffer.alloc(rawLen)));
  return lz4Block(data, rawLen);
}

class R {
  constructor(b) { this.b = b; this.p = 0; }
  u8() { return this.b[this.p++]; }
  u32() { const v = this.b.readUInt32LE(this.p); this.p += 4; return v; }
  i32() { const v = this.b.readInt32LE(this.p); this.p += 4; return v; }
  f32() { const v = this.b.readFloatLE(this.p); this.p += 4; return v; }
  f64() { const v = this.b.readDoubleLE(this.p); this.p += 8; return v; }
  str() { const n = this.u32(); const s = this.b.subarray(this.p, this.p + n); this.p += n; return s; }
  bytes(n) { const s = this.b.subarray(this.p, this.p + n); this.p += n; return s; }
  
  inter(count, w) {
    const raw = this.bytes(count * w); const out = Buffer.alloc(count * w);
    for (let i = 0; i < count; i++) for (let k = 0; k < w; k++) out[i * w + k] = raw[k * count + i];
    return out;
  }
  interU32(n) { const b = this.inter(n, 4); const a = new Array(n); for (let i = 0; i < n; i++) a[i] = b.readUInt32BE(i * 4); return a; }
  interI32(n) { return this.interU32(n).map(v => (v >>> 1) ^ -(v & 1)); }
  interF32(n) { 
    return this.interU32(n).map(v => { const x = ((v >>> 1) | ((v & 1) << 31)) >>> 0; const t = Buffer.alloc(4); t.writeUInt32BE(x); return t.readFloatBE(0); });
  }
  interI64(n) {
    const b = this.inter(n, 8); const a = new Array(n);
    for (let i = 0; i < n; i++) { const v = b.readBigUInt64BE(i * 8); a[i] = Number((v >> 1n) ^ -(v & 1n)); }
    return a;
  }
  refs(n) { const d = this.interI32(n); for (let i = 1; i < n; i++) d[i] += d[i - 1]; return d; }
}


const ROT = {};
(() => {
  const axes = [[1, 0, 0], [0, 1, 0], [0, 0, 1], [-1, 0, 0], [0, -1, 0], [0, 0, -1]];
  const cross = (a, b) => [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]];
  for (let x = 0; x < 6; x++) for (let y = 0; y < 6; y++) {
    if (x % 3 === y % 3) continue;
    const z = cross(axes[x], axes[y]);
    
    ROT[6 * x + y + 1] = [axes[x][0], axes[y][0], z[0], axes[x][1], axes[y][1], z[1], axes[x][2], axes[y][2], z[2]];
  }
})();

function readProp(r, type, n, sstr) {
  switch (type) {
    case 0x01: { const a = []; for (let i = 0; i < n; i++) a.push(r.str()); return a.map(b => ({ __buf: b, toString() { return b.toString('utf8'); } })); }
    case 0x02: { const a = []; for (let i = 0; i < n; i++) a.push(r.u8() !== 0); return a; }
    case 0x03: return r.interI32(n);
    case 0x04: return r.interF32(n);
    case 0x05: { const a = []; for (let i = 0; i < n; i++) a.push(r.f64()); return a; }
    case 0x06: { const s = r.interF32(n), o = r.interI32(n); return s.map((v, i) => ({ scale: v, offset: o[i] })); }
    case 0x07: { const xs = r.interF32(n), ys = r.interF32(n), xo = r.interI32(n), yo = r.interI32(n); return xs.map((_, i) => ({ xs: xs[i], xo: xo[i], ys: ys[i], yo: yo[i] })); }
    case 0x08: { const a = []; for (let i = 0; i < n; i++) a.push([r.f32(), r.f32(), r.f32(), r.f32(), r.f32(), r.f32()]); return a; }
    case 0x09: case 0x0a: { const a = []; for (let i = 0; i < n; i++) a.push(r.u8()); return a; }
    case 0x0b: return r.interU32(n);
    case 0x0c: { const R_ = r.interF32(n), G = r.interF32(n), B = r.interF32(n); return R_.map((_, i) => [R_[i], G[i], B[i]]); }
    case 0x0d: { const X = r.interF32(n), Y = r.interF32(n); return X.map((_, i) => [X[i], Y[i]]); }
    case 0x0e: { const X = r.interF32(n), Y = r.interF32(n), Z = r.interF32(n); return X.map((_, i) => [X[i], Y[i], Z[i]]); }
    case 0x10: case 0x1e: { 
      if (type === 0x1e) r.u8(); 
      const rots = [];
      for (let i = 0; i < n; i++) {
        const id = r.u8();
        if (id === 0) { const m = []; for (let k = 0; k < 9; k++) m.push(r.f32()); rots.push(m); } else rots.push(ROT[id] || [1, 0, 0, 0, 1, 0, 0, 0, 1]);
      }
      const X = r.interF32(n), Y = r.interF32(n), Z = r.interF32(n);
      let present = null;
      if (type === 0x1e) { r.u8(); present = []; for (let i = 0; i < n; i++) present.push(r.u8() !== 0); }
      return rots.map((m, i) => (present && !present[i]) ? null : { p: [X[i], Y[i], Z[i]], r: m });
    }
    case 0x12: return r.interU32(n);
    case 0x13: return r.refs(n);
    case 0x14: { const a = []; for (let i = 0; i < n; i++) a.push([r.b.readInt16LE(r.p), r.b.readInt16LE(r.p + 2), r.b.readInt16LE(r.p + 4)]), r.p += 6; return a; }
    case 0x15: { const a = []; for (let i = 0; i < n; i++) { const c = r.u32(); const k = []; for (let j = 0; j < c; j++) k.push([r.f32(), r.f32(), r.f32()]); a.push(k); } return a; }
    case 0x16: { const a = []; for (let i = 0; i < n; i++) { const c = r.u32(); const k = []; for (let j = 0; j < c; j++) k.push([r.f32(), r.f32(), r.f32(), r.f32(), r.f32()]); a.push(k); } return a; }
    case 0x17: { const a = []; for (let i = 0; i < n; i++) a.push([r.f32(), r.f32()]); return a; }
    case 0x18: { const a = r.interF32(n), b = r.interF32(n), c = r.interF32(n), d = r.interF32(n); return a.map((_, i) => [a[i], b[i], c[i], d[i]]); }
    case 0x19: { const a = []; for (let i = 0; i < n; i++) { const f = r.u8(); a.push(f ? [r.f32(), r.f32(), r.f32(), r.f32(), r.f32()] : null); } return a; }
    case 0x1a: { const R_ = r.bytes(n), G = r.bytes(n), B = r.bytes(n); const a = []; for (let i = 0; i < n; i++) a.push([R_[i] / 255, G[i] / 255, B[i] / 255]); return a; }
    case 0x1b: return r.interI64(n);
    case 0x1c: return r.interU32(n).map(i => sstr[i]);
    case 0x1d: { const a = []; for (let i = 0; i < n; i++) a.push(r.str()); return a; }
    case 0x1f: { const b = r.inter(n, 16); const a = []; for (let i = 0; i < n; i++) a.push(b.subarray(i * 16, i * 16 + 16).toString('hex')); return a; }
    case 0x20: { const a = []; for (let i = 0; i < n; i++) { const fam = r.str().toString(), w = r.b.readUInt16LE(r.p); r.p += 2; const st = r.u8(); const cached = r.str().toString(); a.push({ family: fam, weight: w, style: st, cached }); } return a; }
    case 0x21: return r.interI64(n);
    case 0x22: { 
      const types = r.interI32(n); const nu = r.u32(); const uris = []; for (let i = 0; i < nu; i++) uris.push(r.str().toString());
      const no = r.u32(); if (no) r.refs(no); const ne = r.u32(); if (ne) r.refs(ne);
      let ui = 0; return types.map(t => t === 1 ? uris[ui++] : '');
    }
    default: return null; 
  }
}

function parseBinary(buf) {
  if (!buf.subarray(0, 14).equals(MAGIC)) throw new Error('not a binary Roblox model');
  const r = new R(buf); r.p = 14;
  r.b.readUInt16LE(r.p); r.p += 2; const classCount = r.i32(); r.i32(); r.p += 8;
  const classes = new Array(classCount); const byRef = new Map(); const meta = {}; let sstr = []; const types = {};
  while (r.p < buf.length) {
    const name = buf.toString('latin1', r.p, r.p + 4); r.p += 4;
    const comp = r.u32(), raw = r.u32(); r.u32();
    const data = decompress(buf.subarray(r.p), comp, raw); r.p += comp || raw;
    const c = new R(data);
    if (name === 'END\0') break;
    if (name === 'META') { const n = c.u32(); for (let i = 0; i < n; i++) meta[c.str().toString()] = c.str().toString(); }
    else if (name === 'SSTR') { c.u32(); const n = c.u32(); sstr = []; for (let i = 0; i < n; i++) { c.bytes(16); sstr.push(c.str()); } }
    else if (name === 'INST') {
      const id = c.i32(), cls = c.str().toString(), service = c.u8(), n = c.u32(); const refs = c.refs(n);
      classes[id] = { cls, refs };
      for (const ref of refs) byRef.set(ref, { ClassName: cls, ref, props: {}, children: [], parent: null });
    } else if (name === 'PROP') {
      const id = c.i32(), prop = c.str().toString(), type = c.u8(); const k = classes[id]; if (!k) continue;
      let vals; try { vals = readProp(c, type, k.refs.length, sstr); } catch { vals = null; }
      if (!vals) continue;
      (types[k.cls] ??= {})[prop] = type; 
      k.refs.forEach((ref, i) => { byRef.get(ref).props[prop] = type === 0x01 ? vals[i].toString() : vals[i]; if (type === 0x01) byRef.get(ref).raw = Object.assign(byRef.get(ref).raw || {}, { [prop]: vals[i].__buf }); });
    } else if (name === 'PRNT') {
      c.u8(); const n = c.u32(); const kids = c.refs(n), parents = c.refs(n);
      for (let i = 0; i < n; i++) { const ch = byRef.get(kids[i]); const pa = byRef.get(parents[i]); if (!ch) continue; ch.parent = pa || null; if (pa) pa.children.push(ch); }
    }
  }
  const all = [...byRef.values()];
  for (const x of all) {
    x.Name = x.props.Name ?? x.ClassName;
    
    const P = x.props;
    if (P.MeshContent && !P.MeshId) P.MeshId = P.MeshContent;
    if (P.TextureContent) { if (x.ClassName === 'MeshPart') { if (!P.TextureID) P.TextureID = P.TextureContent; } else if (!P.TextureId) P.TextureId = P.TextureContent; }
  }
  return { meta, roots: all.filter(x => !x.parent), all, types };
}

function parse(buf) {
  if (buf.subarray(0, 8).toString('latin1') === '<roblox!') return parseBinary(buf);
  if (/^\s*<roblox/i.test(buf.subarray(0, 64).toString('utf8'))) return require('./rbxmx').parseXml(buf.toString('utf8'));
  throw new Error('unknown model format');
}

function descendants(inst) { const out = []; const walk = x => { for (const c of x.children) { out.push(c); walk(c); } }; walk(inst); return out; }

module.exports = { parse, descendants };
