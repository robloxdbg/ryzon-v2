"use strict";
const CF=require('./cframe');
                                                                     
module.exports=function refine(a,description){
 const meta=(description.assets||[]).find(x=>String(x.id)===String(a.assetId))?.meta;
 if(!meta)return a;
 const read=(o,k,d)=>Number.isFinite(o?.[k])?o[k]:d;
 const s=['X','Y','Z'].map(k=>Math.max(.01,read(meta.scale,k,1)));
 a.refinementScale=s;
 const p=['X','Y','Z'].map(k=>read(meta.position,k,0));
 const r=['X','Y','Z'].map(k=>read(meta.rotation,k,0)*Math.PI/180);
 const adjust=CF.mul(CF.at(...p),CF.angles(...r));
 a.cframe=CF.mul(CF.mul(a.attachWorld,adjust),CF.inv({p:a.attach.p.map((v,i)=>v*s[i]),r:a.attach.r}));
 for(const key of ['scale','offset'])if(a[key])a[key]=a[key].map((v,i)=>v*s[i]);
 a.size=(a.size||a.handle.props.size||a.handle.props.Size||[1,1,1]).map((v,i)=>v*s[i]);
 return a;
};
