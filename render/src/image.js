'use strict';


const { PNG } = require('pngjs'); const jpeg = require('jpeg-js');

class Img {
  constructor(w, h, data) { this.w = w; this.h = h; this.data = data || new Uint8ClampedArray(w * h * 4); }
  static decode(buf) {
    if (buf[0] === 0x89 && buf[1] === 0x50) { const p = PNG.sync.read(buf); return new Img(p.width, p.height, new Uint8ClampedArray(p.data.buffer, p.data.byteOffset, p.data.length)); }
    if (buf[0] === 0xff && buf[1] === 0xd8) { const j = jpeg.decode(buf, { useTArray: true, formatAsRGBA: true }); return new Img(j.width, j.height, new Uint8ClampedArray(j.data.buffer)); }
    throw new Error('unsupported image format');
  }
  png() { const p = new PNG({ width: this.w, height: this.h }); p.data = Buffer.from(this.data.buffer, this.data.byteOffset, this.data.length); return PNG.sync.write(p, { filterType: 4, deflateLevel: 3 }); } 
  fill(r, g, b, a) { for (let i = 0; i < this.data.length; i += 4) { this.data[i] = r; this.data[i + 1] = g; this.data[i + 2] = b; this.data[i + 3] = a; } return this; }
  
  crop(x0, y0, x1, y1) {
    const out = new Img(x1 - x0, y1 - y0);
    for (let y = 0; y < out.h; y++) for (let x = 0; x < out.w; x++) {
      const s = ((y0 + y) * this.w + x0 + x) * 4, d = (y * out.w + x) * 4;
      out.data[d] = this.data[s]; out.data[d + 1] = this.data[s + 1];
      out.data[d + 2] = this.data[s + 2]; out.data[d + 3] = this.data[s + 3];
    }
    return out;
  }

  alphaBounds(threshold = 8) {
    let x0 = this.w, y0 = this.h, x1 = -1, y1 = -1;
    for (let y = 0; y < this.h; y++) for (let x = 0; x < this.w; x++) {
      if (this.data[(y * this.w + x) * 4 + 3] > threshold) {
        if (x < x0) x0 = x; if (x > x1) x1 = x;
        if (y < y0) y0 = y; if (y > y1) y1 = y;
      }
    }
    return x1 < 0 ? null : { x0, y0, x1: x1 + 1, y1: y1 + 1 };
  }

  blit(src, dx, dy, dw, dh) {
    const c = [0, 0, 0, 0];
    for (let y = 0; y < dh; y++) {
      const py = dy + y; if (py < 0 || py >= this.h) continue;
      for (let x = 0; x < dw; x++) {
        const px = dx + x; if (px < 0 || px >= this.w) continue;
        src.sample((x + 0.5) / dw, (y + 0.5) / dh, c);
        const a = c[3] / 255; if (a <= 0) continue;
        const i = (py * this.w + px) * 4, da = this.data[i + 3] / 255, ia = 1 - a, oa = a + da * ia;
        this.data[i] = (c[0] * a + this.data[i] * da * ia) / oa;
        this.data[i + 1] = (c[1] * a + this.data[i + 1] * da * ia) / oa;
        this.data[i + 2] = (c[2] * a + this.data[i + 2] * da * ia) / oa;
        this.data[i + 3] = oa * 255;
      }
    }
    return this;
  }

  sample(u, v, out) {
    const x = Math.min(Math.max(u * this.w - 0.5, 0), this.w - 1), y = Math.min(Math.max(v * this.h - 0.5, 0), this.h - 1);
    const x0 = Math.floor(x), y0 = Math.floor(y), x1 = Math.min(x0 + 1, this.w - 1), y1 = Math.min(y0 + 1, this.h - 1);
    const fx = x - x0, fy = y - y0; const d = this.data;
    for (let k = 0; k < 4; k++) {
      const a = d[(y0 * this.w + x0) * 4 + k], b = d[(y0 * this.w + x1) * 4 + k], c = d[(y1 * this.w + x0) * 4 + k], e = d[(y1 * this.w + x1) * 4 + k];
      out[k] = (a * (1 - fx) + b * fx) * (1 - fy) + (c * (1 - fx) + e * fx) * fy;
    }
    return out;
  }
}



function drawTri(dst, p, t, src, color) {
  const p0x = p[0][0], p0y = p[0][1], p1x = p[1][0], p1y = p[1][1], p2x = p[2][0], p2y = p[2][1];
  const minX = Math.max(0, Math.floor(Math.min(p0x, p1x, p2x))), maxX = Math.min(dst.w - 1, Math.ceil(Math.max(p0x, p1x, p2x)));
  const minY = Math.max(0, Math.floor(Math.min(p0y, p1y, p2y))), maxY = Math.min(dst.h - 1, Math.ceil(Math.max(p0y, p1y, p2y)));
  const area = (p1x - p0x) * (p2y - p0y) - (p2x - p0x) * (p1y - p0y);
  if (Math.abs(area) < 1e-9) return;
  const d = dst.data, dw = dst.w;
  const t0u = src ? t[0][0] : 0, t0v = src ? t[0][1] : 0, t1u = src ? t[1][0] : 0, t1v = src ? t[1][1] : 0, t2u = src ? t[2][0] : 0, t2v = src ? t[2][1] : 0;
  const sw = src ? src.w : 0, sh = src ? src.h : 0, sd = src ? src.data : null;
  let c0 = 0, c1 = 0, c2 = 0, c3 = 0;
  if (!src) { c0 = color[0]; c1 = color[1]; c2 = color[2]; c3 = color[3]; }
  for (let y = minY; y <= maxY; y++) {
    const py = y + 0.5;
    for (let x = minX; x <= maxX; x++) {
      const px = x + 0.5;
      const w0 = ((p1x - px) * (p2y - py) - (p2x - px) * (p1y - py)) / area;
      const w1 = ((p2x - px) * (p0y - py) - (p0x - px) * (p2y - py)) / area;
      const w2 = 1 - w0 - w1;
      if (w0 < -1e-6 || w1 < -1e-6 || w2 < -1e-6) continue;
      if (src) { 
        const u = w0 * t0u + w1 * t1u + w2 * t2u, v = w0 * t0v + w1 * t1v + w2 * t2v;
        const sx = Math.min(Math.max(u * sw - 0.5, 0), sw - 1), sy = Math.min(Math.max(v * sh - 0.5, 0), sh - 1);
        const x0 = Math.floor(sx), y0 = Math.floor(sy), x1 = Math.min(x0 + 1, sw - 1), y1 = Math.min(y0 + 1, sh - 1);
        const fx = sx - x0, fy = sy - y0;
        const ia = (y0 * sw + x0) * 4, ib = (y0 * sw + x1) * 4, ic = (y1 * sw + x0) * 4, ie = (y1 * sw + x1) * 4;
        c0 = (sd[ia] * (1 - fx) + sd[ib] * fx) * (1 - fy) + (sd[ic] * (1 - fx) + sd[ie] * fx) * fy;
        c1 = (sd[ia + 1] * (1 - fx) + sd[ib + 1] * fx) * (1 - fy) + (sd[ic + 1] * (1 - fx) + sd[ie + 1] * fx) * fy;
        c2 = (sd[ia + 2] * (1 - fx) + sd[ib + 2] * fx) * (1 - fy) + (sd[ic + 2] * (1 - fx) + sd[ie + 2] * fx) * fy;
        c3 = (sd[ia + 3] * (1 - fx) + sd[ib + 3] * fx) * (1 - fy) + (sd[ic + 3] * (1 - fx) + sd[ie + 3] * fx) * fy;
      }
      const i = (y * dw + x) * 4; const a = c3 / 255, ia_ = 1 - a; const da = d[i + 3] / 255; const oa = a + da * ia_;
      if (oa <= 0) continue;
      d[i] = (c0 * a + d[i] * da * ia_) / oa;
      d[i + 1] = (c1 * a + d[i + 1] * da * ia_) / oa;
      d[i + 2] = (c2 * a + d[i + 2] * da * ia_) / oa;
      d[i + 3] = oa * 255;
    }
  }
}

module.exports = { Img, drawTri };
