'use strict';


const assets = require('./assets'); const { parse } = require('./rbxm'); const CF = require('./cframe');
const cache = new Map();
async function keyframes(id) {
  if (!cache.has(id)) cache.set(id, (async () => {
    const m = parse(await assets.get(String(id)));
    const out = [];
    for (const k of m.all.filter(i => i.ClassName === 'Keyframe')) {
      const pose = {}; const walk = n => { for (const c of n.children || []) if (c.ClassName === 'Pose') { if (c.props.CFrame && (c.props.Weight ?? 1) > 0) pose[c.Name] = c.props.CFrame; walk(c); } };
      walk(k); out.push({ time: +k.props.Time || 0, name: k.Name, pose });
    }
    // A CurveAnimation (most newer packs) has no keyframes: its pose at time 0 is each curve's first key.
    if (!out.length) { const c = m.all.find(i => i.ClassName === 'CurveAnimation'); if (c) out.push({ time: 0, name: 'Curve', pose: curvePose(c) }); }
    return out.sort((a, b) => a.time - b.time);
  })());
  return cache.get(id);
}

// FloatCurve.ValuesAndTimes: [u32 version][u32 count], then count keys of 14 bytes ([u8 interpolation][u8 tangent flags]
// [f32 value][f32 left tangent][f32 right tangent]), then the key times. The first key is the value at the start.
function firstValue(curve) {
  const b = curve?.raw?.ValuesAndTimes;
  if (!b || b.length < 22 || b.readUInt32LE(4) < 1) return 0;
  return b.readFloatLE(10);
}
const ORDERS = ['XYZ', 'XZY', 'YZX', 'YXZ', 'ZXY', 'ZYX'];
function eulerCFrame(x, y, z, order) {
  const R = { X: CF.angles(x, 0, 0), Y: CF.angles(0, y, 0), Z: CF.angles(0, 0, z) };
  const o = ORDERS[order] || 'XYZ';
  return CF.mul(CF.mul(R[o[0]], R[o[1]]), R[o[2]]);
}
// Each bone is a Folder named after the part (nested like the rig) holding a Position Vector3Curve and a Rotation
// EulerRotationCurve, each with X, Y and Z FloatCurves; together they are the joint's Transform, like a Pose's CFrame.
function curvePose(anim) {
  const pose = {};
  const axes = n => ['X', 'Y', 'Z'].map(a => firstValue((n?.children || []).find(c => c.ClassName === 'FloatCurve' && c.Name === a)));
  const walk = folder => {
    for (const c of folder.children || []) {
      if (c.ClassName !== 'Folder') continue;
      const position = (c.children || []).find(k => k.ClassName === 'Vector3Curve' && k.Name === 'Position');
      const rotation = (c.children || []).find(k => k.ClassName === 'EulerRotationCurve' && k.Name === 'Rotation');
      if (position || rotation) {
        const [px, py, pz] = position ? axes(position) : [0, 0, 0];
        const [rx, ry, rz] = rotation ? axes(rotation) : [0, 0, 0];
        pose[c.Name] = CF.mul(CF.at(px, py, pz), eulerCFrame(rx, ry, rz, +rotation?.props.RotationOrder || 0));
      }
      walk(c);
    }
  };
  walk(anim);
  return pose;
}

async function poseAt(id, time = 0) {
  const pose = {};
  for (const k of await keyframes(id)) { if (k.time > time + 1e-6) break; Object.assign(pose, k.pose); }
  return pose;
}




const FALLBACK_POSE = '10921261056';

const JOINTS = [
  ['HumanoidRootPart', 'LowerTorso'], ['LowerTorso', 'UpperTorso'], ['UpperTorso', 'Head'],
  ['UpperTorso', 'LeftUpperArm'], ['LeftUpperArm', 'LeftLowerArm'], ['LeftLowerArm', 'LeftHand'],
  ['UpperTorso', 'RightUpperArm'], ['RightUpperArm', 'RightLowerArm'], ['RightLowerArm', 'RightHand'],
  ['LowerTorso', 'LeftUpperLeg'], ['LeftUpperLeg', 'LeftLowerLeg'], ['LeftLowerLeg', 'LeftFoot'],
  ['LowerTorso', 'RightUpperLeg'], ['RightUpperLeg', 'RightLowerLeg'], ['RightLowerLeg', 'RightFoot'],
];



function poseFromWorld(frame) {
  const world = {};
  for (const [n, f] of Object.entries(frame || {})) if (f?.Rotation) world[n] = { p: [0, 0, 0], r: CF.fromQuat([f.Rotation.x, f.Rotation.y, f.Rotation.z, f.Rotation.w]) };
  const pose = {};
  for (const [p0, p1] of JOINTS) {
    const a = world[p0] || (p0 === 'HumanoidRootPart' ? CF.I : null), b = world[p1];
    if (!a || !b) continue;
    pose[p1] = CF.mul(CF.inv(a), b);
  }
  return Object.keys(pose).length ? pose : null;
}

                                                                                                                
                                                                                                                     
async function emotePose(emoteAssetId) {
  try {
    const m = parse(await assets.get(String(emoteAssetId)));
    const anim = m.all.find(i => i.ClassName === 'Animation');
    const id = anim && String(anim.props.AnimationId || anim.props.AnimationContent || '').match(/(\d+)\s*$/)?.[1];
    const animationId=id||String(emoteAssetId);
    const kfNum=(anim?.children||[]).find(c=>c.Name==='ThumbnailKeyframe')?.props.Value;
    const kfs=await keyframes(animationId);
    const k=kfs[Math.max(0,Math.min(kfs.length-1,(kfNum||1)-1))];
    if(k)return poseAt(animationId,k.time);
  } catch (e) { console.warn('emote pose', emoteAssetId, e.message); }
  try {
    const frames = await require('./robloxAnim').frames(String(emoteAssetId));
    return frames?.length ? poseFromWorld(frames[0]) : null;
  } catch (e) { console.warn('emote frames', emoteAssetId, e.message); return null; }
}

async function thumbnailPoseInfo(desc) {
  // an animation bundle's thumbnail uses its PoseAnimation (56), else its idle (51)
  const type = a => a.assetType?.id ?? a.assetTypeId;
  const idle = (desc.assets || []).find(a => type(a) === 56) || (desc.assets || []).find(a => type(a) === 51);
  if (idle) {
    try {
      const m = parse(await assets.get(String(idle.id)));
      const folder = m.all.find(i => /^pose$/i.test(i.Name) && i.ClassName !== 'Animation') || m.all.find(i => /^idle$/i.test(i.Name) && i.ClassName !== 'Animation');
      const anim = (folder ? [folder, ...(folder.children || [])] : m.all).find(i => i.ClassName === 'Animation');
      const id = anim && String(anim.props.AnimationId || anim.props.AnimationContent || '').match(/(\d+)\s*$/)?.[1];
      if (id) {
        const kfNum = (anim.children || []).find(c => c.Name === 'ThumbnailKeyframe')?.props.Value;
        const kfs = await keyframes(id); const k = kfs[Math.max(0, Math.min(kfs.length - 1, (kfNum || 1) - 1))];
        if (k) return { pose: await poseAt(id, k.time), fallback: false };
      }
    } catch (e) { console.warn('idle pose', idle.id, e.message); }
    
    
    try {
      const frames = await require('./robloxAnim').frames(String(idle.id));
      const p = frames?.length ? poseFromWorld(frames[0]) : null;
      if (p) return { pose: p, fallback: false };
    } catch (e) { console.warn('idle frames', idle.id, e.message); }
  }
  return { pose: await poseAt(FALLBACK_POSE, 0), fallback: true };
}
async function thumbnailPose(desc) { return (await thumbnailPoseInfo(desc)).pose; }

                                                                                                            
                                                                                    
const DEFAULT_IDLE = { R15: '507766388', R6: '180435571' };

const animIdOf = anim => anim && String(anim.props.AnimationId || anim.props.AnimationContent || '').match(/(\d+)\s*$/)?.[1] || null;

                                                                                              
async function emoteAnimationId(emoteAssetId) {
  try {
    const m = parse(await assets.get(String(emoteAssetId)));
    return animIdOf(m.all.find(i => i.ClassName === 'Animation'));
  } catch (e) { return null; }
}

                                                                                                                         
async function idleAnimationId(desc, r15) {
  const idle = r15 ? (desc.assets || []).find(a => (a.assetType?.id ?? a.assetTypeId) === 51) : null;
  if (idle) {
    try {
      const m = parse(await assets.get(String(idle.id)));
      const folder = m.all.find(i => /^idle$/i.test(i.Name) && i.ClassName !== 'Animation');
      const weight = a => (a.children || []).filter(c => c.Name === 'Weight').reduce((t, c) => t + (+c.props.Value || 0), 0);
      const anims = (folder ? (folder.children || []) : m.all).filter(i => i.ClassName === 'Animation').sort((a, b) => weight(b) - weight(a));
      const id = animIdOf(anims[0]);
      if (id) return id;
    } catch (e) { console.warn('idle animation', idle.id, e.message); }
  }
  return DEFAULT_IDLE[r15 ? 'R15' : 'R6'];
}

                                                                                                                            
async function sampleAnimation(id, fps = 30) {
  const kfs = await keyframes(id);
  if (!kfs.length) return null;
  const dur = kfs[kfs.length - 1].time;
  const names = new Set(); for (const k of kfs) for (const n of Object.keys(k.pose)) names.add(n);
  const tracks = {}; for (const n of names) tracks[n] = kfs.filter(k => k.pose[n]).map(k => ({ t: k.time, cf: k.pose[n] }));
  const n = dur > 0 ? Math.max(2, Math.round(dur * fps) + 1) : 1;
  const frames = [];
  for (let i = 0; i < n; i++) {
    const t = n > 1 ? (i / (n - 1)) * dur : 0, f = {};
    for (const [name, tr] of Object.entries(tracks)) {
      let a = tr[0], b = tr[tr.length - 1];
      if (t <= a.t) b = a; else if (t >= b.t) a = b; else for (let k = 0; k < tr.length - 1; k++) if (tr[k].t <= t && tr[k + 1].t >= t) { a = tr[k]; b = tr[k + 1]; break; }
      f[name] = b.t > a.t ? CF.lerp(a.cf, b.cf, (t - a.t) / (b.t - a.t)) : a.cf;
    }
    frames.push(f);
  }
  return { frames, duration: dur, fps };
}

                                                                     
const cf12 = (x, y, z, ...r) => ({ p: [x, y, z], r });
const R6_ROOT = [-1, 0, 0, 0, 0, 1, 0, 1, 0], R6_RIGHT = [0, 0, 1, 0, 1, 0, -1, 0, 0], R6_LEFT = [0, 0, -1, 0, 1, 0, 1, 0, 0];
const R6_JOINTS = [
  ['HumanoidRootPart', 'Torso', cf12(0, 0, 0, ...R6_ROOT), cf12(0, 0, 0, ...R6_ROOT)],
  ['Torso', 'Head', cf12(0, 1, 0, ...R6_ROOT), cf12(0, -0.5, 0, ...R6_ROOT)],
  ['Torso', 'Right Arm', cf12(1, 0.5, 0, ...R6_RIGHT), cf12(-0.5, 0.5, 0, ...R6_RIGHT)],
  ['Torso', 'Left Arm', cf12(-1, 0.5, 0, ...R6_LEFT), cf12(0.5, 0.5, 0, ...R6_LEFT)],
  ['Torso', 'Right Leg', cf12(1, -1, 0, ...R6_RIGHT), cf12(0.5, 1, 0, ...R6_RIGHT)],
  ['Torso', 'Left Leg', cf12(-1, -1, 0, ...R6_LEFT), cf12(-0.5, 1, 0, ...R6_LEFT)],
];
function solveR6(pose, root) {
  const w = { HumanoidRootPart: CF.mul(root, pose?.HumanoidRootPart || CF.I) };
  for (const [p0, p1, c0, c1] of R6_JOINTS) w[p1] = CF.mul(CF.mul(CF.mul(w[p0], c0), pose?.[p1] || CF.I), CF.inv(c1));
  return w;
}

// An emote as R15 joint poses over time: its keyframes, or (curve animations have none) Roblox's own sampling of it
// (the animated thumbnail, 60 fps part rotations) at 30 fps.
async function emoteFrames(emoteAssetId) {
  const id = await emoteAnimationId(emoteAssetId);
  let sampled = id ? await sampleAnimation(id).catch(() => null) : null;
  if (!sampled) {
    const world = await require('./robloxAnim').frames(String(emoteAssetId)).catch(() => null);
    const frames = (world || []).filter((_, i) => i % 2 === 0).map(poseFromWorld).filter(Boolean);
    if (frames.length) sampled = { frames, fps: 30, duration: frames.length / 30 };
  }
  return sampled;
}

// R15 joint poses on an R6 body: a port of revvy02/retarget-r15-to-r6 (MIT, github.com/revvy02/retarget-r15-to-r6,
// package/src/init.luau), applied to one sampled frame. Everything is evaluated through the full R15 chains from the root:
//  - Torso: the two R15 torso joints (LowerTorso * UpperTorso) composed and corrected into R6 joint space, placed where
//    the R15 chest centre moved to (R15 bends at two joints, so the chest leads; a rotating R6 torso alone sits back).
//  - Head: the R15 head rotation, corrected into the R6 neck's space.
//  - Arms and legs: each rigid R6 limb takes the world rotation change of the R15 lower segment (forearm / shin, where
//    the limb visibly points) and its tip is planted where the R15 hand or foot tip moved (the joint stretches to reach).
const R15_JOINT = { // calibrated R15 Motor6D C0/C1 (pure translations)
  LowerTorso: [[0, -1, 0], [0, -0.2, 0]], UpperTorso: [[0, 0.2, 0], [0, -0.8, 0]], Head: [[0, 0.8, 0], [0, -0.586, 0]],
  LeftUpperArm: [[-1, 0.563, 0], [0.5, 0.3943, 0]], LeftLowerArm: [[0, -0.3341, 0], [0, 0.2587, 0]], LeftHand: [[0, -0.5009, 0], [0, 0.125, 0]],
  RightUpperArm: [[1, 0.563, 0], [-0.5, 0.3943, 0]], RightLowerArm: [[0, -0.3342, 0], [0, 0.2586, 0]], RightHand: [[0, -0.5009, 0], [0, 0.125, 0]],
  LeftUpperLeg: [[-0.5, -0.2, 0], [0, 0.4208, 0]], LeftLowerLeg: [[0, -0.4011, 0], [0, 0.379, 0]], LeftFoot: [[0, -0.5472, 0], [0, 0.1019, 0]],
  RightUpperLeg: [[0.5, -0.2, 0], [0, 0.4208, 0]], RightLowerLeg: [[0, -0.4009, 0], [0, 0.3792, 0]], RightFoot: [[0, -0.5472, 0], [0, 0.1019, 0]],
};
const R6_LIMBS = { 'Left Arm': ['LeftUpperArm', 'LeftLowerArm', 'LeftHand'], 'Right Arm': ['RightUpperArm', 'RightLowerArm', 'RightHand'],
  'Left Leg': ['LeftUpperLeg', 'LeftLowerLeg', 'LeftFoot'], 'Right Leg': ['RightUpperLeg', 'RightLowerLeg', 'RightFoot'] };
const LEGS = new Set(['Left Leg', 'Right Leg']);
function toR6(pose) {
  if (!pose) return null;
  const J = Object.fromEntries(R6_JOINTS.map(([, p1, c0, c1]) => [p1, { c0, c1 }]));
  const rot = c => ({ p: [0, 0, 0], r: c.r }), at = (c, p) => ({ p, r: c.r });
  const posed = n => pose[n] || CF.I;
  // part frame at the end of an R15 chain from the root: product of C0 * Transform * C1^-1
  const chain = (names, get) => names.reduce((m, n) => CF.mul(CF.mul(CF.mul(m, CF.at(...R15_JOINT[n][0])), get(n)), CF.inv(CF.at(...R15_JOINT[n][1]))), CF.I);
  const rest = () => CF.I;
  const out = {};

  // Torso
  const torso = J.Torso, combined = CF.mul(posed('LowerTorso'), posed('UpperTorso'));
  const corrected = CF.mul(CF.mul(CF.inv(rot(torso.c0)), combined), rot(torso.c1)); // R15 torso C0/C1 have no rotation
  const rotated = CF.mul(CF.mul(torso.c0, corrected), CF.inv(torso.c1)), restTorso = CF.mul(torso.c0, CF.inv(torso.c1));
  const chestMove = chain(['LowerTorso', 'UpperTorso'], posed).p.map((v, i) => v - chain(['LowerTorso', 'UpperTorso'], rest).p[i]);
  const torsoPart = at(rotated, restTorso.p.map((v, i) => v + chestMove[i]));
  out.Torso = CF.mul(CF.mul(CF.inv(torso.c0), torsoPart), torso.c1);

  // Head
  if (pose.Head) out.Head = CF.mul(CF.mul(CF.inv(rot(J.Head.c0)), rot(pose.Head)), rot(J.Head.c1));

  // Limbs
  const TIP = [0, -1, 0], TERMINAL_TIP = CF.at(0, -0.15, 0);
  for (const [r6, [upper, lower, end]] of Object.entries(R6_LIMBS)) {
    const prefix = LEGS.has(r6) ? ['LowerTorso'] : ['LowerTorso', 'UpperTorso'];
    const { c0, c1 } = J[r6], restPart = CF.mul(c0, CF.inv(c1));
    const orient = [...prefix, upper, lower], terminal = [...prefix, upper, lower, end];
    const delta = CF.mul(rot(chain(orient, posed)), CF.inv(rot(chain(orient, rest))));
    const desiredRotation = CF.mul(CF.inv(rot(torsoPart)), CF.mul(delta, rot(restPart)));
    const tipNow = CF.mul(chain(terminal, posed), TERMINAL_TIP).p, tipRest = CF.mul(chain(terminal, rest), TERMINAL_TIP).p;
    const tipWorld = CF.point(restPart, TIP).map((v, i) => v + tipNow[i] - tipRest[i]);
    const tip = CF.point(CF.inv(torsoPart), tipWorld);
    const offset = CF.vector(desiredRotation, TIP);
    const part = at(desiredRotation, tip.map((v, i) => v - offset[i]));
    out[r6] = CF.mul(CF.mul(CF.inv(c0), part), c1);
  }
  if (pose.HumanoidRootPart) out.HumanoidRootPart = pose.HumanoidRootPart;
  return out;
}

// The pose a profile picture uses: the emote at `time` seconds (the frame the user picked), or its thumbnail keyframe
async function emotePoseAt(emoteAssetId, time, r6 = false) {
  let pose = null;
  if (Number.isFinite(time)) {
    const s = await emoteFrames(emoteAssetId);
    if (s?.frames.length) pose = s.frames[Math.max(0, Math.min(s.frames.length - 1, Math.round(time * s.fps)))];
  }
  if (!pose) pose = await emotePose(emoteAssetId);
  return r6 ? toR6(pose) : pose;
}

module.exports = { emoteFrames, emotePoseAt, toR6, emoteAnimationId, idleAnimationId, sampleAnimation, solveR6, keyframes, poseAt, thumbnailPose, thumbnailPoseInfo, emotePose, poseFromWorld };
