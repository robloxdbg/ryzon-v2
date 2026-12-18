// The avatar's particle effects (Fire, Sparkles, Smoke, ParticleEmitter), simulated live. The simulation is the renderer's
// port of the client's (render/src/render2d.html, which runs it to a steady state for thumbnails): the same emission
// rates, lifetimes, curves (particleCurves.js, the client's 32-sample tables) and integration, and the client's own sprites.
// Each emitter rides on the mesh group it came from, so it follows the animation and the accessory's adjustment.
import * as THREE from 'three';

const PC = globalThis.ParticleCurves;
const SPK = { v: 1.5, s: 2.5, g: 1, up: 3, rate: 18, rate2: 5 };
const FIRE = { rate: 90, core: 0.3, cs: 0.6, v0: 1, vh: 0.35, spread: 6, l0: 0.7, l1: 1.0, s0: 0.55, s1: 0.08, k: 1, pow: 1.5, box: 0.5, dy: -0.1 };
const MAX = 600; // particles drawn per emitter
const DEG = Math.PI / 180;

const VS = `attribute vec4 inst; attribute vec4 tint; attribute float spin;
varying vec2 vUv; varying vec4 vTint;
void main() {
  vec4 mv = modelViewMatrix * vec4(inst.xyz, 1.0);
  float c = cos(spin), s = sin(spin);
  mv.xy += mat2(c, s, -s, c) * position.xy * inst.w;
  gl_Position = projectionMatrix * mv; vUv = uv; vTint = tint;
}`;
const FS = `uniform sampler2D map; varying vec2 vUv; varying vec4 vTint;
void main() {
  vec4 t = texture2D(map, vUv);
  gl_FragColor = vec4(t.rgb * vTint.rgb, t.a * vTint.a);
  if (gl_FragColor.a < 0.003) discard;
}`;

const rnd = Math.random, rv = (a, b) => a + (b - a) * rnd();
const lerp = (a, b, u) => a.map((x, i) => x + (b[i] - x) * u);
const sphere = () => { const th = rnd() * Math.PI * 2, ph = Math.acos(rnd() * 2 - 1); return [Math.sin(ph) * Math.cos(th), Math.cos(ph), Math.sin(ph) * Math.sin(th)]; };
const cone = (dir, spread) => PC.direction(dir, (rnd() * 2 - 1) * (spread[0] || 0) * DEG, (rnd() * 2 - 1) * (spread[1] || 0) * DEG);

const loader = new THREE.TextureLoader();
const sprites = new Map();
function sprite(hash) {
  if (!sprites.has(hash)) { const t = loader.load('/thumbs/3d/' + hash); t.colorSpace = THREE.SRGBColorSpace; sprites.set(hash, t); }
  return sprites.get(hash);
}

class Emitter {
  constructor(e, frameOf) {
    this.e = e; this.frameOf = frameOf; this.alive = []; this.acc = 0; this.acc2 = 0;
    this.R = e.r || [1, 0, 0, 0, 1, 0, 0, 0, 1];
    this.box = e.kind === 'sparkles' ? [0.4, 0.4, 0.4] : e.kind === 'fire' ? e.s.map(v => v * FIRE.box) : e.s;
    this.rate = e.kind === 'sparkles' ? SPK.rate : e.kind === 'fire' ? FIRE.rate : e.kind === 'smoke' ? 8 : e.rate;
    this.curves = e.kind === 'particle' ? { size: PC.number(e.sizeSeq), alpha: PC.number(e.transSeq, 0, 1, true), color: PC.color(e.colorSeq) } : null;
    this.additive = e.kind === 'sparkles' || e.kind === 'fire' || (e.kind === 'particle' && e.light > 0.5);

    const g = new THREE.InstancedBufferGeometry();
    g.setAttribute('position', new THREE.Float32BufferAttribute([-0.5, -0.5, 0, 0.5, -0.5, 0, 0.5, 0.5, 0, -0.5, 0.5, 0], 3));
    g.setAttribute('uv', new THREE.Float32BufferAttribute([0, 0, 1, 0, 1, 1, 0, 1], 2));
    g.setIndex([0, 1, 2, 0, 2, 3]);
    this.inst = new THREE.InstancedBufferAttribute(new Float32Array(MAX * 4), 4).setUsage(THREE.DynamicDrawUsage);
    this.tint = new THREE.InstancedBufferAttribute(new Float32Array(MAX * 4), 4).setUsage(THREE.DynamicDrawUsage);
    this.spin = new THREE.InstancedBufferAttribute(new Float32Array(MAX), 1).setUsage(THREE.DynamicDrawUsage);
    g.setAttribute('inst', this.inst); g.setAttribute('tint', this.tint); g.setAttribute('spin', this.spin);
    g.instanceCount = 0;
    const material = new THREE.ShaderMaterial({
      uniforms: { map: { value: e.tex ? sprite(e.tex) : null } }, vertexShader: VS, fragmentShader: FS,
      transparent: true, depthWrite: false, blending: this.additive ? THREE.AdditiveBlending : THREE.NormalBlending,
    });
    this.mesh = new THREE.Mesh(g, material); this.mesh.frustumCulled = false; this.mesh.renderOrder = 5;
    this.mesh.visible = !!e.tex;
  }

  // the emitter's frame now: its export-space place, moved by its group's current matrix
  place() {
    const m = this.frameOf(this.e.group), el = m ? m.elements : null;
    const T = v => el ? [el[0] * v[0] + el[4] * v[1] + el[8] * v[2] + el[12], el[1] * v[0] + el[5] * v[1] + el[9] * v[2] + el[13], el[2] * v[0] + el[6] * v[1] + el[10] * v[2] + el[14]] : v;
    const D = v => el ? [el[0] * v[0] + el[4] * v[1] + el[8] * v[2], el[1] * v[0] + el[5] * v[1] + el[9] * v[2], el[2] * v[0] + el[6] * v[1] + el[10] * v[2]] : v;
    return { T, D };
  }

  emit(at, secondary = false) {
    const e = this.e, R = this.R, [sx, sy, sz] = this.box;
    const o = [(rnd() - 0.5) * sx, (rnd() - 0.5) * sy, (rnd() - 0.5) * sz];
    const local = [e.p[0] + R[0] * o[0] + R[1] * o[1] + R[2] * o[2], e.p[1] + R[3] * o[0] + R[4] * o[1] + R[5] * o[2], e.p[2] + R[6] * o[0] + R[7] * o[1] + R[8] * o[2]];
    const p = at.T(local);
    if (e.kind === 'sparkles') {
      const sp = rv(0.3, 0.9) * SPK.v, d = sphere();
      this.alive.push({ p, v: d.map(x => x * sp), life: secondary ? 1.7 : 1.3, size: (secondary ? rv(0.5, 0.8) : rv(0.15, 0.35)) * SPK.s, rot: rnd() * Math.PI, rotSpeed: rv(-0.3, 0.3),
        drag: secondary ? 2 : 0.2, accel: secondary ? [0, 0, 0] : at.D([R[1], R[4], R[7]]).map(x => x * SPK.up), growth: (secondary ? 0.4 : 1) * SPK.g, c: e.color });
    } else if (e.kind === 'fire') {
      const core = rnd() < FIRE.core, sp = (FIRE.v0 + e.heat * FIRE.vh) * rv(0.8, 1.2), c = cone([0, 1, 0], [FIRE.spread, FIRE.spread]), k = core ? FIRE.cs : 1;
      const d = at.D([R[0] * c[0] + R[1] * c[1] + R[2] * c[2], R[3] * c[0] + R[4] * c[1] + R[5] * c[2], R[6] * c[0] + R[7] * c[1] + R[8] * c[2]]); // along the part's own up, as Roblox does
      p[1] += FIRE.dy * e.size;
      this.alive.push({ p, v: d.map(x => x * sp), life: rv(FIRE.l0, FIRE.l1), fire: true, size0: e.size * FIRE.s0 * k, size1: e.size * FIRE.s1 * k,
        rot: rnd() * Math.PI * 2, rotSpeed: rv(-1, 1), c: core ? e.secondary : e.color });
    } else if (e.kind === 'smoke') {
      const sp = (e.rise || 0.5) * rv(0.6, 1.4), d = cone([0, 1, 0], [30, 30]);
      this.alive.push({ p, v: d.map(x => x * sp), life: rv(2, 3.2), size0: e.size * 0.25, size1: e.size * 0.6, rot: rnd() * Math.PI, rotSpeed: rv(-0.4, 0.4), c: e.color, peak: e.opacity ?? 0.5 });
    } else {
      const sp = rv(e.speed[0], e.speed[1]), d = at.D(cone(e.dir, e.spread)), l = Math.hypot(...d) || 1;
      this.alive.push({ p, v: d.map(x => x / l * sp), life: rv(e.life[0], e.life[1]), rot: rv(e.rot[0], e.rot[1]) * DEG, rotSpeed: rv(e.rotSpeed[0], e.rotSpeed[1]) * DEG,
        pe: true, curveRandom: Math.floor(rnd() * 32768) / 32767 });
    }
    const a = this.alive[this.alive.length - 1]; a.remaining = Math.fround(a.life); a.initialRot = a.rot;
  }

  step(dt) {
    const e = this.e, at = this.place(), step = dt * Math.max(0, Math.min(100, e.timeScale ?? 1));
    if (e.kind === 'sparkles') { this.acc2 = Math.fround(this.acc2 + Math.fround(SPK.rate2 * step)); while (this.acc2 >= 1) { this.emit(at, true); this.acc2--; } }
    this.acc = Math.fround(this.acc + Math.fround(Math.min(400, Math.max(0, this.rate)) * step));
    while (this.acc >= 1) { this.acc -= 1; this.emit(at); }
    for (const a of this.alive) {
      a.remaining = Math.max(0, Math.fround(a.remaining - Math.fround(step)));
      PC.integrate(a.p, a.v, a.pe ? e.accel : a.accel || [0, 0, 0], a.pe ? e.drag || 0 : a.drag || 0, step);
      if (a.growth) a.size += a.growth * step;
      if (a.pe) a.rot = PC.rotation(a.initialRot, a.rotSpeed, a.remaining); else a.rot += a.rotSpeed * step;
    }
    this.alive = this.alive.filter(a => a.remaining > 0);
    if (this.alive.length > MAX * 2) this.alive.splice(0, this.alive.length - MAX * 2);
  }

  draw() {
    const e = this.e, n = Math.min(MAX, this.alive.length), I = this.inst.array, C = this.tint.array, S = this.spin.array;
    for (let i = 0; i < n; i++) {
      const a = this.alive[this.alive.length - n + i], t = Math.min(1, 1 - a.remaining / a.life);
      let size, alpha, c;
      if (a.pe) {
        size = PC.value(this.curves.size, t, a.curveRandom); alpha = PC.value(this.curves.alpha, t, a.curveRandom); c = PC.lookup(this.curves.color, t);
      } else if (a.size0 !== undefined) {
        size = a.size0 + (a.size1 - a.size0) * t;
        alpha = a.fire ? Math.min(1, t * 10) * (t < 0.75 ? 1 : Math.max(0, (1 - t) / 0.25)) : a.peak * Math.min(1, t * 6) * (1 - t);
        c = a.fire ? a.c.map(v => Math.pow(v, FIRE.pow) * FIRE.k) : a.c;
      } else { size = a.size; alpha = Math.min(1, t * 5) * (1 - t * 0.5); c = a.c; }
      I.set([a.p[0], a.p[1], a.p[2], size], i * 4); C.set([c[0], c[1], c[2], alpha], i * 4); S[i] = a.rot;
    }
    this.mesh.geometry.instanceCount = n;
    this.inst.needsUpdate = this.tint.needsUpdate = this.spin.needsUpdate = true;
  }
}

// One avatar's effects. `frameOf(group)` returns the group's current matrix (export space), or null for none.
export class Effects {
  constructor(parent) { this.root = new THREE.Group(); parent.add(this.root); this.list = []; }
  set(list, frameOf) {
    for (const em of this.list) { em.mesh.geometry.dispose(); em.mesh.material.dispose(); }
    this.root.clear(); this.list = [];
    for (const e of list || []) { const em = new Emitter(e, frameOf); this.list.push(em); this.root.add(em.mesh); }
    // as the client's thumbnailer does, start from a running system rather than an empty one
    for (let i = 0; i < 120; i++) for (const em of this.list) em.step(1 / 30);
  }
  update(dt) {
    dt = Math.min(0.1, Math.max(0, dt));
    for (const em of this.list) { em.step(dt); em.draw(); }
  }
}
