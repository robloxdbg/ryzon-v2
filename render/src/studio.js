"use strict";
const avatar=require('./avatar'),ex=require('./export3d'),camera=require('./thumbnailCamera');
const isR15=d=>String(d?.playerAvatarType||'').toUpperCase()==='R15';
                                                                                                                                    
                                                                                                                                        
async function studioAnim(a, plain, emote, r15) {
  // Holding gear, the idle still plays; the right arm keeps the tool up by moving with the torso (as the client's toolnone hold)
  const gear = !emote && (plain.assets || []).some(x => (x.assetType?.id ?? x.assetTypeId) === 19);                             
  const P = require('./pose'), CF = require('./cframe');
  let sampled = null;
  // an emote (R15 motion; on an R6 body, retargeted to its six joints), else the idle
  if (emote) { sampled = await P.emoteFrames(emote); if (sampled && !r15) sampled = { ...sampled, frames: sampled.frames.map(P.toR6) }; }
  if (!sampled) sampled = await P.sampleAnimation(await P.idleAnimationId(plain, r15));
  if (!sampled) return null;
  let rest, solve, names;
  if (r15) {
    const R = require('./r15'); rest = a.rig.world; names = [...R.ORDER, 'Head'];
    solve = pose => { const w = R.solveWorld(a.rig.parts, pose), o = {}; for (const k of Object.keys(w)) o[k] = CF.mul(a.rig.lift, w[k]); return o; };
  } else {
    const root = CF.at(0, 103.01, 0); names = ['Head', 'Torso', 'Left Arm', 'Right Arm', 'Left Leg', 'Right Leg'];
    rest = P.solveR6({}, root); solve = pose => P.solveR6(pose, root);
  }
  const parts = Object.fromEntries(names.filter(n => rest[n]).map(n => [n, []]));
  for (const f of sampled.frames) {
    const world = solve(f);
    for (const n of Object.keys(parts)) {
      const m = world[n] ? CF.mul(world[n], CF.inv(rest[n])) : CF.I;
      parts[n].push(...m.p, ...m.r);
    }
  }
  const round = v => Math.round(v * 1e5) / 1e5;
  if (gear) {
    const torso = r15 ? 'UpperTorso' : 'Torso';
    for (const n of r15 ? ['RightUpperArm', 'RightLowerArm', 'RightHand'] : ['Right Arm']) if (parts[n] && parts[torso]) parts[n] = parts[torso].slice();
  }
  for (const n of Object.keys(parts)) parts[n] = parts[n].map(round);
  return { fps: sampled.fps, frames: sampled.frames.length, duration: sampled.duration, parts, groupPart: Object.fromEntries(a.groups.filter(g => g.part).map(g => [g.name, g.part])) };
}

// The effects the avatar wears (Fire, Sparkles, Smoke, ParticleEmitter), in export space, each tagged with the mesh group it
// rides on so the page moves it with the animation and the accessory's adjustment. Sprites are stored by `sprite`.
async function effects(built, sprite) {
  if (!sprite || !built.fx?.length) return [];
  const byAsset = new Map(built.groups.filter(g => g.studio).map(g => [g.studio.assetId, g.name]));
  const tool = built.groups.find(g => !g.studio && /^Handle/.test(g.name) && /^(RightHand|Right Arm)$/.test(g.part || ''));
  const out = [];
  for (const e of built.fx) {
    const group = e.tool ? tool?.name : byAsset.get(e.assetId);
    out.push({ ...e, group: group || null, tex: await sprite(e).catch(() => null) });
  }
  return out;
}

module.exports=async function studio(description,emote,files,preview=false,sprite=null){
 const plain={...description,assets:(description.assets||[]).map(a=>({...a,meta:null}))};
 const r15=String(description.playerAvatarType||'R6').toUpperCase()==='R15';
 let pose=null;
 if(emote&&r15){pose=await require('./pose').emotePose(String(emote));if(!pose)throw new Error('Emote animation could not be loaded');}
 const build=async(desc,p)=>r15?avatar.buildR15(desc,p):avatar.buildR6(desc);
 const built=await build(plain,pose),w=ex.write(built,files);
 const cameras=x=>({headshot:camera.siteHeadshot(x.headExtents,x.headBox.slice(0,3)),fullbody:camera.fromManifest(x.manifest)});
 let previews=null;
 if(preview){
   const headDescription={...description,assets:(description.assets||[]).filter(a=>![19,51].includes(a.assetType?.id??a.assetTypeId))};
   const head=ex.write(await build(headDescription,pose),files);
   let body=head;
   if(r15&&!emote){const info=await require('./pose').thumbnailPoseInfo(description);const a=await build(description,info.pose);a.thumbnailFallback=info.fallback;body=ex.write(a,files);}
   previews={headshot:{hash:head.manifestHash,camera:cameras(head).headshot},fullbody:{hash:body.manifestHash,camera:cameras(body).fullbody}};
 }
 const anim=await studioAnim(built,plain,emote?String(emote):null,r15).catch(e=>{console.warn('studio animation',e.message);return null;});
 const fx=await effects(built,sprite).catch(e=>{console.warn('studio effects',e.message);return [];});
 return {hash:w.manifestHash,cameras:cameras(w),previews,anim,fx,accessories:built.groups.filter(g=>g.studio).map(g=>({...g.studio,group:g.name}))};
};
