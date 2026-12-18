'use strict';
const CF = require('./cframe');
const identity = cf => cf.p.every(v => Math.abs(v) < 1e-6) && cf.r.every((v,i) => Math.abs(v-(i%4===0?1:0))<1e-6);
function findKeyframe(tool, nodes) {
  return nodes.find(n => n.ClassName === 'Keyframe' && /thumbnail/i.test(n.Name))
    || tool?.children.find(n => n.ClassName === 'Keyframe');
}
function poses(keyframe, parents) {
  if (!keyframe) return null;
  const candidates = {};
  const walk = (node, parent) => { for (const child of node.children || []) if (child.ClassName === 'Pose') {
    if ((child.props.Weight ?? 1) > 0 && child.props.CFrame && Object.hasOwn(parents, child.Name))
      (candidates[child.Name] ||= []).push({ cf: child.props.CFrame, parent });
    walk(child, child.Name);
  }};
  walk(keyframe, null);
  const result = {};
  for (const [name,list] of Object.entries(candidates)) {
    const own = list.filter(v => v.parent === parents[name]);
    const direct = list.filter(v => v.parent === null);
    const pick = own.find(v => !identity(v.cf)) || own[0] || direct.find(v => !identity(v.cf)) || direct[0];
    if (pick) result[name] = pick.cf;
  }
  return Object.keys(result).length ? result : null;
}
async function resolve(tool, nodes, loadModel, parents) {
  const embedded = findKeyframe(tool, nodes);
  if (embedded) return poses(embedded, parents);
  const animations = nodes.filter(n => n.ClassName === 'Animation' && n.props.AnimationId);
  const animation = animations.find(n => /thumbnail/i.test(n.Name))
    || animations.find(n => /hold|idle|pose|equip/i.test(n.Name))
    || (animations.length === 1 && !/slash|attack|fire|swing|hit|reload/i.test(animations[0].Name) ? animations[0] : null);
  if (!animation) return null;
  const model = await loadModel(animation.props.AnimationId);
  const keyframes = model.all.filter(n => n.ClassName === 'Keyframe').sort((a,b)=>(a.props.Time||0)-(b.props.Time||0));
  const preferred = animation.children.find(n => n.Name === 'ThumbnailKeyframe')?.props.Value;
  const index = Math.max(0,Math.min(keyframes.length-1,Math.floor(preferred || 1)-1));
  return poses(keyframes[index],parents);
}
const R6_PARENTS = { Torso:'HumanoidRootPart', Head:'Torso', 'Right Arm':'Torso', 'Left Arm':'Torso', 'Right Leg':'Torso', 'Left Leg':'Torso' };
function applyR6(world, rest, pose) {
  const shoulderBasis = CF.angles(0,Math.PI/2,0);
  const gripPose = CF.mul(CF.mul(CF.inv(shoulderBasis), CF.angles(Math.PI/2,0,0)), shoulderBasis);
  pose = { 'Right Arm':gripPose, ...pose };
  const rootBasis = CF.angles(-Math.PI/2,0,Math.PI);
  if (pose.Torso) world.Torso = CF.mul(CF.mul(CF.mul(world.Torso,rootBasis),pose.Torso),CF.inv(rootBasis));
  const joints = {
    Head:CF.mul(CF.at(0,1,0),rootBasis),
    'Right Arm':CF.mul(CF.at(1,.5,0),CF.angles(0,Math.PI/2,0)),
    'Left Arm':CF.mul(CF.at(-1,.5,0),CF.angles(0,-Math.PI/2,0)),
    'Right Leg':CF.mul(CF.at(1,-1,0),CF.angles(0,Math.PI/2,0)),
    'Left Leg':CF.mul(CF.at(-1,-1,0),CF.angles(0,-Math.PI/2,0))
  };
  for (const [name,c0] of Object.entries(joints)) {
    const c1=CF.mul(CF.mul(CF.inv(rest[name]),rest.Torso),c0);
    world[name]=CF.mul(CF.mul(CF.mul(world.Torso,c0),pose[name]||CF.I),CF.inv(c1));
  }
}
module.exports={findKeyframe,poses,resolve,applyR6,R6_PARENTS};
