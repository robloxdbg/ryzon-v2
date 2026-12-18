'use strict';



function tokenize(s) {
  
  const root = { tag: '#root', attrs: {}, children: [] }; const stack = [root];
  const re = /<!\[CDATA\[([\s\S]*?)\]\]>|<!--[\s\S]*?-->|<\?[\s\S]*?\?>|<(\/?)([A-Za-z0-9_:.-]+)((?:\s+[^\s=>\/]+\s*=\s*(?:"[^"]*"|'[^']*'))*)\s*(\/?)>|([^<]+)/g;
  let m;
  while ((m = re.exec(s))) {
    const top = stack[stack.length - 1];
    if (m[1] !== undefined) top.children.push(m[1]);
    else if (m[3]) {
      if (m[2] === '/') { stack.pop(); continue; }
      const attrs = {}; (m[4] || '').replace(/([^\s=]+)\s*=\s*("([^"]*)"|'([^']*)')/g, (_, k, __, a, b) => { attrs[k] = decode(a ?? b); });
      const node = { tag: m[3], attrs, children: [] }; top.children.push(node);
      if (!m[5]) stack.push(node);
    } else if (m[6] !== undefined) { if (m[6].trim()) top.children.push(decode(m[6])); }
  }
  return root;
}

function decode(s) { return s.replace(/&(lt|gt|amp|quot|apos|#\d+|#x[0-9a-f]+);/gi, (_, e) => ({ lt: '<', gt: '>', amp: '&', quot: '"', apos: "'" })[e] ?? (e[1] === 'x' ? String.fromCodePoint(parseInt(e.slice(2), 16)) : String.fromCodePoint(+e.slice(1)))); }
const text = n => n.children.filter(c => typeof c === 'string').join('');
const kid = (n, t) => n.children.find(c => c.tag === t);
const num = (n, t) => { const k = kid(n, t); return k ? parseFloat(text(k)) : 0; };

function value(n) {
  switch (n.tag) {
    case 'string': case 'ProtectedString': case 'BinaryString': return text(n);
    case 'bool': return text(n).trim() === 'true';
    case 'int': case 'int64': case 'token': case 'float': case 'double': case 'BrickColor': return parseFloat(text(n));
    case 'NumberRange': {
      if (kid(n, 'Min')) return [num(n, 'Min'), num(n, 'Max')];
      const values = text(n).trim().split(/\s+/).map(Number);
      return values.length === 2 && values.every(Number.isFinite) ? values : undefined;
    }
    case 'NumberSequence': case 'ColorSequence': {
      const values = text(n).trim().split(/\s+/).map(Number), stride = n.tag === 'NumberSequence' ? 3 : 5;
      if (!values.length || values.length % stride || !values.every(Number.isFinite)) return undefined;
      const points = []; for (let i = 0; i < values.length; i += stride) points.push(values.slice(i, i + stride));
      return points;
    }
    case 'Content': { const u = kid(n, 'url'); return u ? text(u) : ''; }
    case 'Vector3': return [num(n, 'X'), num(n, 'Y'), num(n, 'Z')];
    case 'Vector2': return [num(n, 'X'), num(n, 'Y')];
    case 'Color3': return kid(n, 'R') ? [num(n, 'R'), num(n, 'G'), num(n, 'B')] : (v => [((v >> 16) & 255) / 255, ((v >> 8) & 255) / 255, (v & 255) / 255])(parseInt(text(n)));
    case 'Color3uint8': { const v = parseInt(text(n)); return [((v >> 16) & 255) / 255, ((v >> 8) & 255) / 255, (v & 255) / 255]; }
    case 'CoordinateFrame': case 'OptionalCoordinateFrame': {
      const c = n.tag === 'OptionalCoordinateFrame' ? kid(n, 'CFrame') : n; if (!c) return null;
      return { p: [num(c, 'X'), num(c, 'Y'), num(c, 'Z')], r: ['R00', 'R01', 'R02', 'R10', 'R11', 'R12', 'R20', 'R21', 'R22'].map(k => num(c, k)) };
    }
    case 'Ref': return text(n).trim();
    default: return undefined;
  }
}

function parseXml(s) {
  const doc = tokenize(s); const all = []; const byRef = new Map();
  const roblox = doc.children.find(c => c.tag === 'roblox'); if (!roblox) throw new Error('no <roblox> element');
  const visit = (node, parent) => {
    const inst = { ClassName: node.attrs.class, ref: node.attrs.referent, props: {}, children: [], parent };
    const props = kid(node, 'Properties');
    if (props) for (const p of props.children) if (p.tag) { const v = value(p); if (v !== undefined) inst.props[p.attrs.name] = v; }
    inst.Name = inst.props.Name ?? inst.ClassName; all.push(inst); if (inst.ref) byRef.set(inst.ref, inst);
    for (const c of node.children) if (c.tag === 'Item') inst.children.push(visit(c, inst));
    return inst;
  };
  const roots = roblox.children.filter(c => c.tag === 'Item').map(c => visit(c, null));
  
  for (const x of all) for (const [k, v] of Object.entries(x.props)) if (typeof v === 'string' && /^RBX[0-9A-F]+$/i.test(v) && byRef.has(v)) x.props[k] = byRef.get(v);
  return { meta: {}, roots, all };
}

module.exports = { parseXml };
