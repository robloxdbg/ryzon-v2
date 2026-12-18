"use strict";
                                                                                  
                                                                                
module.exports = async function legacyHead(mesh, {loadMesh, builtin, loadImage, tintMesh, size = [2, 1, 1]}) {
  const p = mesh.props;
  let geometry;
  if (p.MeshId && String(p.MeshId) !== "0") geometry = await loadMesh(p.MeshId);
  else if (p.MeshType === 0) geometry = await builtin("heads/head.mesh");
  else return null;
  let scale = p.Scale || [1, 1, 1];
  if (!(p.MeshId && String(p.MeshId) !== "0") && p.MeshType === 0) {
                                                              
                                                                           
                                                                       
                                                                           
    const f = Math.fround, radial = Math.min(f(f(size[0]) * f(scale[0])), f(f(size[2]) * f(scale[2])));
    const r = f(radial * f(.8)), y = f(f(f(size[1]) * f(scale[1])) * f(.8));
                                                                            
                                                               
    const positions = new Float32Array(geometry.positions.length), stretch = f(f(y - r) * .625);
    for (let i = 0; i < positions.length; i += 3) {
      positions[i] = geometry.positions[i] * r;
      positions[i + 1] = f(geometry.positions[i + 1] * r) + (geometry.positions[i + 1] > 0 ? stretch : -stretch);
      positions[i + 2] = geometry.positions[i + 2] * r;
    }
    geometry = { ...geometry, positions };
    scale = [1, 1, 1];
  }
  return {
    mesh: tintMesh(geometry, p.VertexColor),
    scale,
    offset: p.Offset || [0, 0, 0],
    texture: p.TextureId ? await loadImage(p.TextureId) : null,
  };
};
