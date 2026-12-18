'use strict';


const draco3d = require('draco3d');
let modP;
const mod = () => (modP ||= draco3d.createDecoderModule({}));

async function decode(chunk) {
  const len = chunk.readUInt32LE(0); const data = chunk.subarray(4, 4 + len);
  const M = await mod(); const dec = new M.Decoder(); const buf = new M.DecoderBuffer();
  buf.Init(new Int8Array(data.buffer, data.byteOffset, data.length), data.length);
  const mesh = new M.Mesh(); const st = dec.DecodeBufferToMesh(buf, mesh);
  try {
    if (!st.ok() || mesh.ptr === 0) throw new Error('draco: ' + st.error_msg());
    const n = mesh.num_points(), nf = mesh.num_faces();
    const attr = (type, comps) => {
      const id = dec.GetAttributeId(mesh, M[type]); if (id < 0) return null;
      const a = dec.GetAttribute(mesh, id); const arr = new M.DracoFloat32Array();
      dec.GetAttributeFloatForAllPoints(mesh, a, arr); const out = new Float32Array(n * comps);
      for (let i = 0; i < n * comps; i++) out[i] = arr.GetValue(i); M.destroy(arr); return out;
    };
    
    const genericFloat3 = () => {
      for (let i = 0; i < mesh.num_attributes(); i++) {
        const a = dec.GetAttribute(mesh, i);
        if (a.attribute_type() === M.GENERIC && a.num_components() === 3 && a.data_type() === M.DT_FLOAT32) {
          const arr = new M.DracoFloat32Array(); dec.GetAttributeFloatForAllPoints(mesh, a, arr); const out = new Float32Array(n * 3);
          for (let k = 0; k < n * 3; k++) out[k] = arr.GetValue(k); M.destroy(arr); return out;
        }
      }
      return null;
    };
    const positions = attr('POSITION', 3), normals = attr('NORMAL', 3) || genericFloat3() || new Float32Array(n * 3), uvs = attr('TEX_COORD', 2) || new Float32Array(n * 2);
    let colors = null; const cid = dec.GetAttributeId(mesh, M.COLOR);
    if (cid >= 0) { const a = dec.GetAttribute(mesh, cid); const arr = new M.DracoUInt8Array(); dec.GetAttributeUInt8ForAllPoints(mesh, a, arr); colors = new Uint8Array(n * 4); for (let i = 0; i < n * 4; i++) colors[i] = arr.GetValue(i); M.destroy(arr); }
    const indices = new Uint32Array(nf * 3); const fa = new M.DracoInt32Array();
    for (let f = 0; f < nf; f++) { dec.GetFaceFromMesh(mesh, f, fa); for (let k = 0; k < 3; k++) indices[f * 3 + k] = fa.GetValue(k); }
    M.destroy(fa);
    return { positions, normals, uvs, colors, indices };
  } finally { M.destroy(mesh); M.destroy(buf); M.destroy(dec); }
}
module.exports = { decode };
