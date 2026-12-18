'use strict';


const I = { p: [0, 0, 0], r: [1, 0, 0, 0, 1, 0, 0, 0, 1] };

function mul(a, b) {
  const A = a.r, B = b.r, r = new Array(9);
  for (let i = 0; i < 3; i++) for (let j = 0; j < 3; j++) r[i * 3 + j] = A[i * 3] * B[j] + A[i * 3 + 1] * B[3 + j] + A[i * 3 + 2] * B[6 + j];
  return { p: point(a, b.p), r };
}
function point(c, v) { const R = c.r; return [R[0] * v[0] + R[1] * v[1] + R[2] * v[2] + c.p[0], R[3] * v[0] + R[4] * v[1] + R[5] * v[2] + c.p[1], R[6] * v[0] + R[7] * v[1] + R[8] * v[2] + c.p[2]]; }
function vector(c, v) { const R = c.r; return [R[0] * v[0] + R[1] * v[1] + R[2] * v[2], R[3] * v[0] + R[4] * v[1] + R[5] * v[2], R[6] * v[0] + R[7] * v[1] + R[8] * v[2]]; }
function inv(c) {
  const R = c.r; const t = [R[0], R[3], R[6], R[1], R[4], R[7], R[2], R[5], R[8]];
  const p = c.p; return { p: [-(t[0] * p[0] + t[1] * p[1] + t[2] * p[2]), -(t[3] * p[0] + t[4] * p[1] + t[5] * p[2]), -(t[6] * p[0] + t[7] * p[1] + t[8] * p[2])], r: t };
}
const at = (x, y, z) => ({ p: [x, y, z], r: [1, 0, 0, 0, 1, 0, 0, 0, 1] });

function angles(x, y, z) {
  const cx = Math.cos(x), sx = Math.sin(x), cy = Math.cos(y), sy = Math.sin(y), cz = Math.cos(z), sz = Math.sin(z);
  const Rx = { p: [0, 0, 0], r: [1, 0, 0, 0, cx, -sx, 0, sx, cx] }, Ry = { p: [0, 0, 0], r: [cy, 0, sy, 0, 1, 0, -sy, 0, cy] }, Rz = { p: [0, 0, 0], r: [cz, -sz, 0, sz, cz, 0, 0, 0, 1] };
  return mul(mul(Rx, Ry), Rz);
}
const rotOnly = c => ({ p: [0, 0, 0], r: c.r.slice() });


function toQuat(R) {
  const m00 = R[0], m01 = R[1], m02 = R[2], m10 = R[3], m11 = R[4], m12 = R[5], m20 = R[6], m21 = R[7], m22 = R[8];
  const tr = m00 + m11 + m22; let x, y, z, w;
  if (tr > 0) { const s = Math.sqrt(tr + 1) * 2; w = s / 4; x = (m21 - m12) / s; y = (m02 - m20) / s; z = (m10 - m01) / s; }
  else if (m00 > m11 && m00 > m22) { const s = Math.sqrt(1 + m00 - m11 - m22) * 2; w = (m21 - m12) / s; x = s / 4; y = (m01 + m10) / s; z = (m02 + m20) / s; }
  else if (m11 > m22) { const s = Math.sqrt(1 + m11 - m00 - m22) * 2; w = (m02 - m20) / s; x = (m01 + m10) / s; y = s / 4; z = (m12 + m21) / s; }
  else { const s = Math.sqrt(1 + m22 - m00 - m11) * 2; w = (m10 - m01) / s; x = (m02 + m20) / s; y = (m12 + m21) / s; z = s / 4; }
  return [x, y, z, w];
}
function fromQuat(q) {
  const [x, y, z, w] = q;
  return [1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w),
    2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w),
    2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)];
}

function lerp(a, b, t) {
  if (t <= 0) return a; if (t >= 1) return b;
  const p = [a.p[0] + (b.p[0] - a.p[0]) * t, a.p[1] + (b.p[1] - a.p[1]) * t, a.p[2] + (b.p[2] - a.p[2]) * t];
  let qa = toQuat(a.r), qb = toQuat(b.r);
  let d = qa[0] * qb[0] + qa[1] * qb[1] + qa[2] * qb[2] + qa[3] * qb[3];
  if (d < 0) { qb = qb.map(v => -v); d = -d; }
  let q;
  if (d > 0.9995) q = qa.map((v, i) => v + (qb[i] - v) * t);
  else {
    const th = Math.acos(d), s = Math.sin(th), s0 = Math.sin((1 - t) * th) / s, s1 = Math.sin(t * th) / s;
    q = qa.map((v, i) => v * s0 + qb[i] * s1);
  }
  const l = Math.hypot(...q) || 1;
  return { p, r: fromQuat(q.map(v => v / l)) };
}

module.exports = { I, mul, point, vector, inv, at, angles, rotOnly, lerp, toQuat, fromQuat };
