// Builds create.css from the Creator Hub stylesheets in styles/ (Foundation tokens and utilities, the hub's own
// module CSS and the runtime emotion rules dumped from the rendered pages). Rules for classes the app never uses are
// dropped, font URLs point at the faces /brand/fonts serves, and index.html gets a cache-busting hash.
import fs from 'node:fs';
import path from 'node:path';
import crypto from 'node:crypto';
import { fileURLToPath } from 'node:url';
import postcss from 'postcss';
import parser from 'postcss-selector-parser';

const root = path.dirname(path.dirname(fileURLToPath(import.meta.url)));
const out = path.resolve(root, '../server/src/Rbx.Api/Site/create-app');

// Every token in the built JS and HTML counts as a possible class name.
const used = new Set();
const walk = dir => { for (const f of fs.readdirSync(dir)) { const p = path.join(dir, f); if (fs.statSync(p).isDirectory()) walk(p); else if (/\.(js|html)$/.test(f)) for (const t of fs.readFileSync(p, 'utf8').split(/[\s"'`<>\\]+/)) used.add(t); } };
walk(out);

const keepSelector = sel => {
  let ok = true;
  parser(s => s.walkClasses(c => { if (!used.has(c.value)) ok = false; })).processSync(sel);
  return ok;
};

let css = '';
for (const file of fs.readdirSync(path.join(root, 'styles')).sort()) {
  const ast = postcss.parse(fs.readFileSync(path.join(root, 'styles', file), 'utf8'));
  ast.walkRules(rule => {
    if (rule.parent?.type === 'atrule' && /keyframes/.test(rule.parent.name)) return;
    const kept = rule.selectors.filter(keepSelector);
    if (kept.length === 0) rule.remove(); else rule.selectors = kept;
  });
  ast.walkAtRules(at => { if (at.name !== 'font-face' && at.nodes && at.nodes.length === 0) at.remove(); });
  ast.walkAtRules('font-face', at => at.walkDecls('src', d => {
    const m = d.value.match(/\/(Builder[A-Za-z]+-[A-Za-z]+)\.woff2/);
    if (m) d.value = `url(/brand/fonts/${m[1]}.woff2) format("woff2")`;
  }));
  css += ast.toResult().css + '\n';
}
// The rendered pages linked these with absolute Roblox URLs; nothing here may reach roblox.com.
css = css.replace(/https:\/\/[a-z.]*roblox\.com[^)"']*/g, '');
fs.writeFileSync(path.join(out, 'create.css'), css);
const hash = crypto.createHash('sha256').update(css).digest('hex').slice(0, 10);
const index = path.join(out, 'index.html');
fs.writeFileSync(index, fs.readFileSync(index, 'utf8').replace('/_h/create-app/create.css', `/_h/create-app/create.css?v=${hash}`));
console.log(`create.css ${(css.length / 1024).toFixed(0)} KB`);
