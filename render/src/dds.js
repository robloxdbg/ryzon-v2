'use strict';


const { Img } = require('./image');

const FOURCC = b => String.fromCharCode(b[84], b[85], b[86], b[87]);

function rgb565(c) {
  const r = (c >> 11) & 31, g = (c >> 5) & 63, b = c & 31;
  return [(r << 3) | (r >> 2), (g << 2) | (g >> 4), (b << 3) | (b >> 2)];
}


function colorBlock(buf, off, out, stride, x0, y0, w, h, hasAlpha) {
  const c0 = buf.readUInt16LE(off), c1 = buf.readUInt16LE(off + 2);
  const idx = buf.readUInt32LE(off + 4);
  const a = rgb565(c0), b = rgb565(c1);
  const pal = [a, b];
  if (c0 > c1 || hasAlpha) {
    pal.push([(2 * a[0] + b[0]) / 3, (2 * a[1] + b[1]) / 3, (2 * a[2] + b[2]) / 3]);
    pal.push([(a[0] + 2 * b[0]) / 3, (a[1] + 2 * b[1]) / 3, (a[2] + 2 * b[2]) / 3]);
  } else {
    pal.push([(a[0] + b[0]) / 2, (a[1] + b[1]) / 2, (a[2] + b[2]) / 2]);
    pal.push([0, 0, 0]);
  }
  for (let i = 0; i < 16; i++) {
    const x = x0 + (i & 3), y = y0 + (i >> 2);
    if (x >= w || y >= h) continue;
    const k = (idx >> (2 * i)) & 3, c = pal[k], p = y * stride + x * 4;
    out[p] = c[0]; out[p + 1] = c[1]; out[p + 2] = c[2];
    if (!hasAlpha) out[p + 3] = k === 3 && c0 <= c1 ? 0 : 255; 
  }
}

function alphaBlock(buf, off, out, stride, x0, y0, w, h) {
  const a0 = buf[off], a1 = buf[off + 1];
  const pal = [a0, a1];
  if (a0 > a1) for (let i = 1; i < 7; i++) pal.push(((7 - i) * a0 + i * a1) / 7);
  else { for (let i = 1; i < 5; i++) pal.push(((5 - i) * a0 + i * a1) / 5); pal.push(0, 255); }
  let bits = 0n;
  for (let i = 0; i < 6; i++) bits |= BigInt(buf[off + 2 + i]) << BigInt(8 * i);
  for (let i = 0; i < 16; i++) {
    const x = x0 + (i & 3), y = y0 + (i >> 2);
    if (x >= w || y >= h) continue;
    out[y * stride + x * 4 + 3] = Math.round(pal[Number((bits >> BigInt(3 * i)) & 7n)]);
  }
}

function decode(buf) {
  if (buf.readUInt32LE(0) !== 0x20534444) throw new Error('not a DDS file');
  const h = buf.readUInt32LE(12), w = buf.readUInt32LE(16);
  const fourcc = FOURCC(buf), blockBytes = buf.readUInt32LE(20), bits = buf.readUInt32LE(88);
  const out = new Uint8ClampedArray(w * h * 4);
  const data = 128;
  if (fourcc === 'DXT1' || fourcc === 'DXT5') {
    const bw = Math.ceil(w / 4), bh = Math.ceil(h / 4), step = fourcc === 'DXT5' ? 16 : 8;
    for (let by = 0; by < bh; by++) for (let bx = 0; bx < bw; bx++) {
      const off = data + (by * bw + bx) * step;
      if (fourcc === 'DXT5') alphaBlock(buf, off, out, w * 4, bx * 4, by * 4, w, h);
      colorBlock(buf, off + step - 8, out, w * 4, bx * 4, by * 4, w, h, fourcc === 'DXT5');
    }
  } else if (bits === 32) {
    for (let i = 0; i < w * h; i++) {
      out[i * 4] = buf[data + i * 4 + 2]; out[i * 4 + 1] = buf[data + i * 4 + 1];
      out[i * 4 + 2] = buf[data + i * 4]; out[i * 4 + 3] = buf[data + i * 4 + 3];
    }
  } else throw new Error('unsupported DDS format ' + fourcc + '/' + bits + '/' + blockBytes);
  return new Img(w, h, out);
}

module.exports = { decode };
