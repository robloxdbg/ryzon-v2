"use strict";
                                                                           
                                                                                  
const f=Math.fround;
const clamp=(v,a,b)=>Math.min(b,Math.max(a,v));
function pointAttenuation(distanceStuds,rangeStuds,brightness=1){
 if(!(rangeStuds>0))return 0;
 const range=f(rangeStuds*.25),inner=f(range*f(.71)),d=Math.max(0,f(f(distanceStuds*.25)-inner));
 const t=Math.min(1,f(d/f(range-inner)));
 const smooth=f(1-f(f(3-f(t+t))*f(t*t)));
 return f(f(f(smooth*f(f(1.35)/f(f(d*d)+f(1.35))))*f(brightness)));
}
const roundEven=x=>{const n=Math.floor(x),d=x-n;return d<.5?n:d>.5?n+1:n+(n%2);};
function encode(rgb){
 const c=rgb.map(v=>clamp(v,0,120)),m=Math.ceil(Math.max(12.75,Math.max(...c)*2.125));
 const scale=f(541.875/m);
 return [...c.map(v=>clamp(roundEven(f(v*scale)),0,255)),m];
}
function decode(bytes){return bytes.slice(0,3).map(v=>v/255*(bytes[3]/255)*120);}
function build(lights,{center=[0,0,0],size=32,clampBrightness=false}={}){
 if(!Number.isInteger(size)||size<8||size>64)throw Error('Light grid size must be 8..64');
 if(!Array.isArray(lights)||lights.length>32)throw Error('Light grid supports up to 32 lights');
 if(!Array.isArray(center)||center.length!==3||!center.every(Number.isFinite))throw Error('Invalid grid center');
 const span=size*4,origin=center.map(v=>Math.floor(v/4)*4-span/2),n=size**3;
                                                                    
 const index=(x,z,y)=>((y*size+z)*size+x)*3;
 const scratch=new Float32Array(n*3),blurXZ=new Float32Array(n*3),blurY=new Float32Array(n*3);
 const normalized=lights.map(l=>{
  if(!l.position||l.position.length!==3||!l.position.every(Number.isFinite)||!Number.isFinite(l.range)||!Number.isFinite(l.brightness))throw Error('Invalid point light');
  if(l.color&&(!Array.isArray(l.color)||l.color.length!==3||!l.color.every(Number.isFinite)))throw Error('Invalid light color');
  const color=(l.color||[1,1,1]).map(v=>{const b=Math.min(255,Math.max(0,Math.floor(v*256)));return f(f(b/255)**2);});
  return {...l,color,brightness:clampBrightness?clamp(l.brightness,0,1):Math.max(0,l.brightness)};
 });
 for(let y=0;y<size;y++)for(let z=0;z<size;z++)for(let x=0;x<size;x++){
  const p=[origin[0]+(x+.5)*4,origin[1]+(y+.5)*4,origin[2]+(z+.5)*4],i=index(x,z,y);
  for(const l of normalized){const a=pointAttenuation(Math.hypot(...p.map((v,k)=>v-l.position[k])),l.range,l.brightness);for(let k=0;k<3;k++)scratch[i+k]=f(scratch[i+k]+f(l.color[k]*a));}
 }
 for(let y=0;y<size;y++)for(let z=1;z<size-1;z++)for(let x=1;x<size-1;x++)for(let k=0;k<3;k++){
  let sum=0;for(let dz=-1;dz<=1;dz++)for(let dx=-1;dx<=1;dx++)sum=f(sum+scratch[index(x+dx,z+dz,y)+k]);
  blurXZ[index(x,z,y)+k]=f(sum*f(1/9));
 }
 for(let y=1;y<size-1;y++)for(let z=0;z<size;z++)for(let x=0;x<size;x++)for(let k=0;k<3;k++){
  const i=index(x,z,y)+k;blurY[i]=f(f(f(blurXZ[i-size*size*3]+blurXZ[i])+blurXZ[i+size*size*3])*f(1/3));
 }
 const data=new Uint8Array(n*4);for(let i=0;i<n;i++)data.set(encode(Array.from(blurY.subarray(i*3,i*3+3))),i*4);
 return {size,origin,span,data};
}
module.exports={pointAttenuation,encode,decode,build};
