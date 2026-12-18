'use strict';




const fs = require('fs');

function read(file) {
  const d = fs.readFileSync(file);
  if (d.toString('latin1', 0, 4) !== 'RBXS') throw new Error('not a shader pack: ' + file);
  const version = d.readUInt16LE(4), groupCount = d.readUInt16LE(6), flagCount = d.readUInt16LE(8), featureCount = d.readUInt16LE(10);
  const nameCount = d.readUInt16LE(12), recordCount = d.readUInt16LE(14);
  const str = (o, n) => d.toString('latin1', o, o + n).replace(/\0.*$/s, '');
  let o = 0x14 + groupCount * 64;
  const names = []; for (let i = 0; i < nameCount; i++, o += 68) names.push(str(o, 64));
  const flags = []; for (let i = 0; i < flagCount; i++, o += 64) flags.push(str(o, 64));
  const features = []; for (let i = 0; i < featureCount; i++, o += 65) features.push(str(o, 64));
  const records = [];
  for (let i = 0; i < recordCount; i++, o += 64) {
    const offset = d.readUInt32LE(o + 16), size = d.readUInt32LE(o + 20);
    records.push({ md5: d.toString('hex', o, o + 16), offset, size, mask: d.readUInt32LE(o + 24), stage: String.fromCharCode(d[o + 28]),
      name: names[d.readUInt16LE(o + 30)], extra: d.toString('hex', o + 32, o + 64), source: () => d.toString('utf8', offset, offset + size) });
  }
  return { version, names, flags, features, records };
}


const variants = (pack, name) => pack.records.filter(r => r.name === name);

module.exports = { read, variants };

if (require.main === module) { 
  const [file, name] = process.argv.slice(2), pack = read(file);
  if (!name) {
    console.log('version', pack.version, 'programs', pack.names.length, 'records', pack.records.length);
    let bad = 0;
    for (const r of pack.records) if ((r.stage === 'v') !== r.source().includes('gl_Position') && r.stage !== 'c') bad++;
    console.log('stage/source mismatches', bad); 
    if (bad) process.exit(1);
  } else for (const r of variants(pack, name)) console.log(r.stage, r.mask.toString(16).padStart(8, '0'), r.size, r.md5, r.extra.slice(0, 16));
}
