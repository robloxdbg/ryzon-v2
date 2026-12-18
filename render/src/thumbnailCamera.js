'use strict';
const CF=require('./cframe');
                                                                          
                                                                                                  
                                                                    
function flattened(cf) {
  let look=CF.vector(cf,[0,0,-1]);
  if(Math.abs(look[1])>.9) look=CF.vector(cf,[0,1,0]);
  const len=Math.hypot(look[0],look[2])||1, x=look[0]/len,z=look[2]/len;
  return {p:cf.p.slice(),r:[-z,0,-x,0,1,0,x,0,-z]};
}
function extents(parts,target,headPart) {
  const min=[Infinity,Infinity,Infinity],max=[-Infinity,-Infinity,-Infinity];
  const inv=CF.inv(target),headInv=headPart&&CF.inv(headPart.cframe);
  for(const part of parts) for(const x of [-1,1]) for(const y of [-1,1]) for(const z of [-1,1]) {
    let p=CF.point(part.cframe,[x*part.size[0]/2,y*part.size[1]/2,z*part.size[2]/2]);
    if(headPart&&part!==headPart) {
      const local=CF.point(headInv,p); local[1]=Math.max(-headPart.size[1]/2,local[1]);
      p=CF.point(headPart.cframe,local);
    }
    p=CF.point(inv,p);
    for(let k=0;k<3;k++){min[k]=Math.min(min[k],p[k]);max[k]=Math.max(max[k],p[k]);}
  }
  return {min,max};
}
function headshot(avatar) {
  const head=avatar.parts.find(p=>p.isHeadPart);
  if(!head) throw new Error('Character is missing a Head');
  const frame=flattened(head.faceFront || head.cframe);
  const {min,max}=extents(avatar.parts.filter(p=>p.head),frame,head);
  const target=CF.point(frame,min.map((v,k)=>(v+max[k])/2));
  const distance=Math.max(max[0]-min[0],max[1]-min[1])/2*1.3/Math.tan(30*Math.PI/360);
  const delta=CF.vector(frame,[0,0,-distance]);
  return {position:target.map((v,k)=>v+delta[k]),target,fov:30};
}
                                                                                  
                                                                              
                                                                          
function siteHeadshot(meshBounds, headPosition, rig) {
  if (meshBounds.length !== 6 || headPosition.length !== 3 ||
      ![...meshBounds,...headPosition].every(Number.isFinite)) throw new Error('Invalid head bounds');
  const min=meshBounds.slice(0,3),max=meshBounds.slice(3,6);
  const extent=Math.max(max[0]-min[0],max[1]-min[1]);
  if (!(extent>0)) throw new Error('Empty head bounds');
  const target=[(min[0]+max[0])/2,headPosition[1]+.2969*((min[1]+max[1])/2-headPosition[1]),headPosition[2]];
                                                                          
                                                                                
                                                                           
  const distance=String(rig).toUpperCase()==='R6'
    ? Math.hypot(...max.map((v,k)=>v-min[k]))/2*.8/Math.sin(Math.PI/12)
    : extent/2*1.3638/Math.tan(Math.PI/12);
  return {position:[target[0],target[1],target[2]-distance],target,fov:30};
}
function fullBody(avatar) {
                                                                              
                                                                   
  const body=avatar.parts.filter(p=>p.body),head=body.find(p=>p.isHeadPart);
  const torso=body.find(p=>p.part==='Torso'||p.part==='UpperTorso');
  if(!head||!torso) throw new Error('Character is missing body camera parts');
                                                                              
                                                                               
                                                                             
  const turn=avatar.thumbnailFallback ? CF.mul(CF.mul(torso.cframe,CF.angles(0,-23*Math.PI/180,0)),CF.inv(torso.cframe)) : CF.I;
  const framed=avatar.thumbnailFallback?body.map(p=>({...p,cframe:CF.mul(turn,p.cframe)})):body;
  const {min,max}=extents(framed,torso.cframe);
  const gold=[(min[0]+max[0])/2,min[1]+(max[1]-min[1])*.618,(min[2]+max[2])/2];
  const target=CF.point(torso.cframe,gold);
  const lower=Math.max(gold[0]-min[0],gold[1]-min[1]);
  const upper=Math.max(max[0]-gold[0],max[1]-gold[1]);
  const up=CF.vector(torso.cframe,[0,1,0]);
  const extent=up[1]<-.6||up[0]<-.6?Math.max(lower,upper):lower;
  let distance=extent*1.1/Math.tan(56*Math.PI/360);
  const direction=avatar.thumbnailFallback?torso.cframe:head.cframe;
  const back=CF.vector(CF.rotOnly(direction),[0,0,-1]);
  const length=Math.hypot(...back);for(let k=0;k<3;k++)back[k]/=length;
  const flat=Math.hypot(back[0],back[2])||1;
  const right=[back[2]/flat,0,-back[0]/flat];
  const upCamera=[back[1]*right[2],back[2]*right[0]-back[0]*right[2],-back[1]*right[0]];
                                                                              
                                                                              
                                                                                
  const dot=(a,b)=>a.reduce((sum,v,k)=>sum+v*b[k],0),tan=Math.tan(56*Math.PI/360);
  for(const part of framed)for(const x of [-1,1])for(const y of [-1,1])for(const z of [-1,1]){
    const corner=CF.point(part.cframe,[x*part.size[0]/2,y*part.size[1]/2,z*part.size[2]/2]).map((v,k)=>v-target[k]);
    distance=Math.max(distance,dot(corner,back)+Math.max(Math.abs(dot(corner,right)),Math.abs(dot(corner,upCamera)))*1.1/tan);
  }
  const delta=back.map(v=>v*distance);
  const undo=CF.inv(turn);
  return {position:CF.point(undo,target.map((v,k)=>v+delta[k])),target:CF.point(undo,target),fov:56};
}
function fromManifest(man) {
 const p=['x','y','z'].map(k=>man.camera.position[k]),direction=['x','y','z'].map(k=>man.camera.direction[k]);
 const centre=['x','y','z'].map(k=>(man.aabb.min[k]+man.aabb.max[k])/2);
 const distance=Math.hypot(...p.map((v,k)=>v-centre[k]));
 return {position:p,target:p.map((v,k)=>v-direction[k]*distance),fov:man.camera.fov};
}
function normalize(settings={}) {
  const ranges={distanceScale:[.5,2,1],xRotDeg:[-45,45,0],yRotDeg:[-180,180,0],positionX:[-1,1,0],positionY:[-1,1,0]};
  const result=Object.fromEntries(Object.entries(ranges).map(([k,[min,max,def]])=>{
    const v=settings[k]===undefined?def:settings[k];
    if(typeof v!=='number'||!Number.isFinite(v)||v<min||v>max) throw new Error('Invalid camera '+k);
    return [k,v];
  }));
  if(settings.fieldOfViewDeg!==undefined){const f=settings.fieldOfViewDeg;if(typeof f!=='number'||!Number.isFinite(f)||f<15||f>90)throw new Error('Invalid camera fieldOfViewDeg');result.fieldOfViewDeg=f;}
  return result;
}
function customize(camera,settings) {
  const s=normalize(settings),target=camera.target.slice(),delta=camera.position.map((v,k)=>v-target[k]);
                                                                    
                                                                          
  const fov=s.fieldOfViewDeg??camera.fov;
  const radius=Math.hypot(...delta)*Math.tan(camera.fov*Math.PI/360)/Math.tan(fov*Math.PI/360),yaw=Math.atan2(-delta[0],-delta[2])+s.yRotDeg*Math.PI/180;
  const pitch=Math.asin(delta[1]/Math.hypot(...delta))+s.xRotDeg*Math.PI/180;
  const dir=[-Math.sin(yaw)*Math.cos(pitch),Math.sin(pitch),-Math.cos(yaw)*Math.cos(pitch)];
  const right=[-dir[2],0,dir[0]],verticalSpan=radius*Math.tan(camera.fov*Math.PI/360);
  for(let k=0;k<3;k++) target[k]+=right[k]*s.positionX*verticalSpan;
  target[1]+=s.positionY*verticalSpan;
  return {position:target.map((v,k)=>v+dir[k]*radius*s.distanceScale),target,fov};
}
const serialize=c=>[...c.position,...c.target,c.fov].join(',');
module.exports={siteHeadshot,headshot,fullBody,extents,flattened,fromManifest,normalize,customize,serialize};
