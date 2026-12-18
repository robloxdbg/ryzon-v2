
'use strict';
                                                                                
                                                                                  
function facesBounds(camera,bounds) {
 const delta=bounds.c.map((v,i)=>v-camera.p[i]);
 const back=[camera.r[2],camera.r[5],camera.r[8]],length=Math.hypot(...back)||1;
 const depth=-delta.reduce((s,v,i)=>s+v*back[i]/length,0);
 if(depth<=0)return false;
 return Math.max(0,delta.reduce((s,v)=>s+v*v,0)-depth*depth)<=bounds.r*bounds.r;
}
function resolve(camera,bounds,fov) {
 if(facesBounds(camera,bounds))return camera;
 const back=[camera.r[2],camera.r[5],camera.r[8]],length=Math.hypot(...back)||1;
 const distance=bounds.r/Math.sin(fov*Math.PI/360)*1.05;
 return {p:bounds.c.map((v,i)=>v+back[i]/length*distance),r:camera.r.slice()};
}
module.exports={resolve,facesBounds};
