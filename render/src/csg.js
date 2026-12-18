'use strict';
// Constructive solid geometry on polygon soups with BSP trees (the classic csg.js algorithm by Evan Wallace, MIT).
// A union's ChildData keeps the parts it was made from; union() of the positive parts minus the NegateOperations gives
// the same solid Studio built. Each polygon carries `shared` (its source part's material) through every split.

const EPS = 1e-5;
const sub = (a, b) => [a[0] - b[0], a[1] - b[1], a[2] - b[2]];
const dot = (a, b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
const cross = (a, b) => [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]];
const lerp = (a, b, t) => [a[0] + (b[0] - a[0]) * t, a[1] + (b[1] - a[1]) * t, a[2] + (b[2] - a[2]) * t];
const unit = a => { const l = Math.hypot(a[0], a[1], a[2]) || 1; return [a[0] / l, a[1] / l, a[2] / l]; };

class Vertex {
  constructor(pos, normal, uv) { this.pos = pos; this.normal = normal; this.uv = uv || [0, 0]; }
  clone() { return new Vertex(this.pos.slice(), this.normal.slice(), this.uv.slice()); }
  flip() { this.normal = this.normal.map(x => -x); }
  interpolate(o, t) { return new Vertex(lerp(this.pos, o.pos, t), lerp(this.normal, o.normal, t), [this.uv[0] + (o.uv[0] - this.uv[0]) * t, this.uv[1] + (o.uv[1] - this.uv[1]) * t]); }
}

class Plane {
  constructor(normal, w) { this.normal = normal; this.w = w; }
  static fromPoints(a, b, c) { const n = unit(cross(sub(b, a), sub(c, a))); return new Plane(n, dot(n, a)); }
  clone() { return new Plane(this.normal.slice(), this.w); }
  flip() { this.normal = this.normal.map(x => -x); this.w = -this.w; }
  splitPolygon(poly, coFront, coBack, front, back) {
    const COPLANAR = 0, FRONT = 1, BACK = 2, SPANNING = 3; let type = 0; const types = [];
    for (const v of poly.vertices) { const t = dot(this.normal, v.pos) - this.w; const k = t < -EPS ? BACK : t > EPS ? FRONT : COPLANAR; type |= k; types.push(k); }
    if (type === COPLANAR) (dot(this.normal, poly.plane.normal) > 0 ? coFront : coBack).push(poly);
    else if (type === FRONT) front.push(poly);
    else if (type === BACK) back.push(poly);
    else {
      const f = [], b = [];
      for (let i = 0; i < poly.vertices.length; i++) {
        const j = (i + 1) % poly.vertices.length, ti = types[i], tj = types[j], vi = poly.vertices[i], vj = poly.vertices[j];
        if (ti !== BACK) f.push(vi); if (ti !== FRONT) b.push(ti !== BACK ? vi.clone() : vi);
        if ((ti | tj) === SPANNING) { const t = (this.w - dot(this.normal, vi.pos)) / dot(this.normal, sub(vj.pos, vi.pos)); const v = vi.interpolate(vj, t); f.push(v); b.push(v.clone()); }
      }
      if (f.length >= 3) front.push(new Polygon(f, poly.shared));
      if (b.length >= 3) back.push(new Polygon(b, poly.shared));
    }
  }
}

class Polygon {
  constructor(vertices, shared) { this.vertices = vertices; this.shared = shared; this.plane = Plane.fromPoints(vertices[0].pos, vertices[1].pos, vertices[2].pos); }
  clone() { return new Polygon(this.vertices.map(v => v.clone()), this.shared); }
  flip() { this.vertices.reverse().forEach(v => v.flip()); this.plane.flip(); }
}

class Node {
  constructor(polys) { this.plane = null; this.front = null; this.back = null; this.polygons = []; if (polys) this.build(polys); }
  invert() {
    for (const p of this.polygons) p.flip(); if (this.plane) this.plane.flip();
    if (this.front) this.front.invert(); if (this.back) this.back.invert();
    [this.front, this.back] = [this.back, this.front];
  }
  clipPolygons(polys) {
    if (!this.plane) return polys.slice();
    let f = [], b = [];
    for (const p of polys) this.plane.splitPolygon(p, f, b, f, b);
    if (this.front) f = this.front.clipPolygons(f);
    b = this.back ? this.back.clipPolygons(b) : [];
    return f.concat(b);
  }
  clipTo(bsp) { this.polygons = bsp.clipPolygons(this.polygons); if (this.front) this.front.clipTo(bsp); if (this.back) this.back.clipTo(bsp); }
  allPolygons() { let p = this.polygons.slice(); if (this.front) p = p.concat(this.front.allPolygons()); if (this.back) p = p.concat(this.back.allPolygons()); return p; }
  build(polys) {
    // iterative over a work list: deep unions would overflow the stack with recursion
    const work = [[this, polys]];
    while (work.length) {
      const [node, list] = work.pop(); if (!list.length) continue;
      if (!node.plane) node.plane = list[0].plane.clone();
      const f = [], b = [];
      for (const p of list) node.plane.splitPolygon(p, node.polygons, node.polygons, f, b);
      if (f.length) { if (!node.front) node.front = new Node(); work.push([node.front, f]); }
      if (b.length) { if (!node.back) node.back = new Node(); work.push([node.back, b]); }
    }
  }
}

class Solid {
  constructor(polygons = []) { this.polygons = polygons; }
  clone() { return new Solid(this.polygons.map(p => p.clone())); }
  union(o) { const a = new Node(this.clone().polygons), b = new Node(o.clone().polygons); a.clipTo(b); b.clipTo(a); b.invert(); b.clipTo(a); b.invert(); a.build(b.allPolygons()); return new Solid(a.allPolygons()); }
  subtract(o) { const a = new Node(this.clone().polygons), b = new Node(o.clone().polygons); a.invert(); a.clipTo(b); b.clipTo(a); b.invert(); b.clipTo(a); b.invert(); a.build(b.allPolygons()); a.invert(); return new Solid(a.allPolygons()); }
  // Indexed triangle geometry (shared ⇒ group) for the exporter.
  static fromMesh(g, shared) {
    const polys = [];
    for (let i = 0; i < g.indices.length; i += 3) {
      const vs = [g.indices[i], g.indices[i + 1], g.indices[i + 2]].map(k => new Vertex([g.positions[k * 3], g.positions[k * 3 + 1], g.positions[k * 3 + 2]], [g.normals[k * 3], g.normals[k * 3 + 1], g.normals[k * 3 + 2]], g.uvs ? [g.uvs[k * 2], g.uvs[k * 2 + 1]] : [0, 0]));
      const n = cross(sub(vs[1].pos, vs[0].pos), sub(vs[2].pos, vs[0].pos)); if (Math.hypot(...n) < 1e-10) continue;
      polys.push(new Polygon(vs, shared));
    }
    return new Solid(polys);
  }
  toMeshes() {
    const by = new Map();
    for (const p of this.polygons) {
      if (!by.has(p.shared)) by.set(p.shared, { positions: [], normals: [], uvs: [], indices: [] });
      const m = by.get(p.shared), base = m.positions.length / 3;
      for (const v of p.vertices) { m.positions.push(...v.pos); m.normals.push(...p.plane.normal); m.uvs.push(...v.uv); }
      for (let k = 2; k < p.vertices.length; k++) m.indices.push(base, base + k - 1, base + k);
    }
    return [...by].map(([shared, m]) => ({ shared, geometry: { positions: new Float32Array(m.positions), normals: new Float32Array(m.normals), uvs: new Float32Array(m.uvs), indices: m.indices.length > 65535 ? new Uint32Array(m.indices) : new Uint32Array(m.indices), colors: null } }));
  }
}

module.exports = { Solid };
