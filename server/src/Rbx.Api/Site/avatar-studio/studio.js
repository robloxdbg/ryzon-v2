// Avatar studio: the desktop app's Accessory Adjustment (/my/avatar/adjust) and Edit Profile Picture
// (/my/avatar/profile-picture) screens.
//
// The stage is the app's own scene model, rendered as stored: render/scenes/<scene>.rbxm (ReplicatedStorage.
// AvatarSceneNew, or AvatarEditorScene in classic mode, both from the app's Mobile.rbxl), built by the renderer into a
// manifest of geometry, materials, textures, Decals/Textures, lights, Lighting, Sky and effects (render/src/scene.js,
// /avatar-studio/api/scene). The avatar is the renderer's export of the signed-in user (/avatar-studio/api/state).
import * as THREE from 'three';
import { OBJLoader } from '/avatar-studio/OBJLoader.js';
import { MTLLoader } from '/avatar-studio/MTLLoader.js';
import { Effects } from '/avatar-studio/effects.js';

const DEG = Math.PI / 180;
const html = document.documentElement;
const MODE = html.dataset.mode, THEME = html.dataset.theme === 'light' ? 'light' : 'dark', SCENE = html.dataset.scene === 'classic' ? 'classic' : 'avatar';
const $ = id => document.getElementById(id);

// Per scene: where the character stands, which way it faces, and the editor camera looking at it. The avatar stage
// uses the app's AvatarSceneNew framing; the classic room the 2016-era editor's camera (CameraController) and its
// rug. Lighting per theme is the app's BackgroundSceneManager preset for AvatarSceneNew; the classic room keeps the
// lighting of its own place.
const STAGES = {
  avatar: {
    stand: [-2.5, 0, 0], facing: [1, 0, 0], camera: { eye: [14, 4.8, -1], target: [-2.5, 3.6, -1], fov: 32 },
    lighting: {
      dark: { ambient: [180, 180, 180], outdoorAmbient: [0, 0, 0], brightness: 2, clockTime: 11, latitude: 24, shiftTop: [94, 100, 172], shiftBottom: [108, 94, 66], background: [24, 26, 29], fog: [55, 56, 59, 20, 92], spot: 12, tint: { BackPanel: [83, 80, 82], LargerShapes: [100, 101, 108], Clouds: [100, 101, 108], Baseplate: [83, 80, 82] }, hide: ['BackPanel'] },
      light: { ambient: [130, 130, 130], outdoorAmbient: [0, 0, 0], brightness: 2, clockTime: 11, latitude: 24, shiftTop: [94, 100, 172], shiftBottom: [108, 94, 66], background: [202, 202, 202], fog: [213, 213, 213, 30, 92], spot: 6, tint: { BackPanel: [213, 213, 213], LargerShapes: [222, 222, 222], Clouds: [222, 222, 222], Baseplate: [213, 213, 213] }, hide: ['BackPanel'] },
    },
  },
  classic: {
    stand: [15.16, 0.8, -16.946], facing: null, camera: { eye: [7.2618, 4.7416, -22.7011], target: [15.2762, 3.285, -16.8212], fov: 50 },
    lighting: { both: { ambient: [0, 0, 0], outdoorAmbient: [128, 128, 128], brightness: 1, clockTime: 14, latitude: 41.7333, shiftTop: [0, 0, 0], shiftBottom: [0, 0, 0], background: [217, 185, 142], fog: null, spot: null, tint: {}, hide: [] } },
  },
};
const stage = STAGES[SCENE];
const look = stage.lighting[THEME] || stage.lighting.both;
const rgb = a => new THREE.Color().setRGB(a[0] / 255, a[1] / 255, a[2] / 255, THREE.SRGBColorSpace);
const lin = a => new THREE.Color().setRGB(a[0], a[1], a[2], THREE.SRGBColorSpace);

// ---------------------------------------------------------------------------------------------------------------
// network
let csrf = window.__studio?.csrf || '';
async function api(url, options = {}) {
  const send = () => fetch(url, { credentials: 'include', ...options, headers: { 'content-type': 'application/json', 'x-csrf-token': csrf, ...(options.headers || {}) } });
  let res = await send();
  if (res.status === 403 && res.headers.get('x-csrf-token')) { csrf = res.headers.get('x-csrf-token'); res = await send(); }
  if (!res.ok) throw new Error((await res.json().catch(() => null))?.errors?.[0]?.message || `Request failed (${res.status})`);
  return res.status === 204 ? null : res.json().catch(() => null);
}
async function thumbnails(ids) {
  if (!ids.length) return {};
  const r = await api(`/_h/thumbnails/v1/assets?assetIds=${ids.join(',')}&returnPolicy=PlaceHolder&size=150x150&format=Png&isCircular=false`).catch(() => null);
  return Object.fromEntries((r?.data || []).map(d => [d.targetId, d.imageUrl]));
}

// ---------------------------------------------------------------------------------------------------------------
// renderer and the scene
const canvas = $('view');
const renderer = new THREE.WebGLRenderer({ canvas, antialias: true, preserveDrawingBuffer: true });
renderer.setPixelRatio(Math.min(devicePixelRatio, 1.5));
renderer.outputColorSpace = THREE.SRGBColorSpace;
renderer.shadowMap.enabled = true;
renderer.shadowMap.type = THREE.PCFSoftShadowMap;
const scene = new THREE.Scene();
const camera = new THREE.PerspectiveCamera(50, 1, 0.1, 3000);

// ColorCorrectionEffect from the scene, applied to the finished frame
const target = new THREE.WebGLRenderTarget(1, 1, { type: THREE.HalfFloatType, samples: 4 });
const grade = { brightness: { value: 0 }, contrast: { value: 0 }, saturation: { value: 0 }, tint: { value: new THREE.Color(1, 1, 1) }, image: { value: target.texture } };
const post = new THREE.Scene(), postCamera = new THREE.OrthographicCamera(-1, 1, 1, -1, 0, 1);
post.add(new THREE.Mesh(new THREE.PlaneGeometry(2, 2), new THREE.ShaderMaterial({
  uniforms: grade, depthTest: false, depthWrite: false,
  vertexShader: 'varying vec2 vUv; void main() { vUv = uv; gl_Position = vec4(position.xy, 0., 1.); }',
  fragmentShader: `uniform sampler2D image; uniform float brightness, contrast, saturation; uniform vec3 tint; varying vec2 vUv;
    void main() {
      vec4 c = texture2D(image, vUv);
      gl_FragColor = c;
      #include <colorspace_fragment>
      vec3 v = gl_FragColor.rgb * tint + brightness;
      v = (v - .5) * (1. + contrast) + .5;
      float grey = dot(v, vec3(.2126, .7152, .0722));
      gl_FragColor = vec4(clamp(mix(vec3(grey), v, 1. + saturation), 0., 1.), 1.);
    }`,
})));
function draw() {
  const size = renderer.getDrawingBufferSize(new THREE.Vector2());
  if (target.width !== size.x || target.height !== size.y) target.setSize(size.x, size.y);
  renderer.setRenderTarget(target); renderer.render(scene, camera);
  renderer.setRenderTarget(null); renderer.render(post, postCamera);
}

// Roblox's sun: hour angle from ClockTime, tilted by GeographicLatitude
function sunDirection(clock, latitude) {
  const h = (clock - 12) / 24 * Math.PI * 2, l = latitude * DEG;
  return new THREE.Vector3(-Math.sin(h), Math.cos(h) * Math.cos(l), Math.cos(h) * Math.sin(l)).normalize();
}
// Roblox light units to three.js physically based intensities (candela-ish, lights decay with distance)
const LIGHT = { spot: 6, point: 8, surface: 6, sun: 2.2, ambient: 2.4 };
const MATERIALS = { 288: 'neon', 1568: 'glass', 1088: 'metal', 272: 'smooth', 1584: 'forcefield', 256: 'plastic' };
const textures = new THREE.TextureLoader();
const textureCache = new Map();
function texture(hash, repeat) {
  const key = hash + (repeat ? ':r' : '');
  if (!textureCache.has(key)) {
    const t = textures.load('/thumbs/3d/' + hash); t.colorSpace = THREE.SRGBColorSpace; t.anisotropy = 8;
    if (repeat) t.wrapS = t.wrapT = THREE.RepeatWrapping; else t.wrapS = t.wrapT = THREE.ClampToEdgeWrapping;
    t.flipY = false; textureCache.set(key, t);
  }
  return textureCache.get(key);
}
function materialFor(m) {
  const color = lin(m.color);
  const kind = MATERIALS[m.material] || 'plastic';
  const common = { color, transparent: m.opacity < 1 || !!m.overlay, opacity: m.opacity, side: THREE.FrontSide };
  if (m.overlay) {
    return new THREE.MeshStandardMaterial({ ...common, map: texture(m.map, m.tile), roughness: 0.8, depthWrite: false, polygonOffset: true, polygonOffsetFactor: -1 - (m.z || 1), polygonOffsetUnits: -4, alphaTest: 0.01 });
  }
  // neon glows; nearly clear neon (the room's light shafts) only adds a faint haze, so it blends additively and never hides what is behind it
  if (kind === 'neon') return m.opacity < 1
    ? new THREE.MeshBasicMaterial({ ...common, opacity: m.opacity * 0.5, blending: THREE.AdditiveBlending, depthWrite: false, toneMapped: false })
    : new THREE.MeshBasicMaterial({ ...common, color: color.clone().multiplyScalar(1.6) });
  if (kind === 'forcefield') return new THREE.MeshBasicMaterial({ ...common, transparent: true, opacity: 0.35, blending: THREE.AdditiveBlending, depthWrite: false });
  const map = m.map ? texture(m.map, false) : null;
  return new THREE.MeshStandardMaterial({
    ...common, map, color: map ? new THREE.Color(1, 1, 1) : color,
    roughness: kind === 'smooth' ? 0.45 : kind === 'metal' ? 0.35 : kind === 'glass' ? 0.1 : 0.7,
    metalness: kind === 'metal' ? 0.6 : Math.min(0.5, m.reflectance || 0),
    opacity: kind === 'glass' ? Math.min(m.opacity, 0.6) : m.opacity, transparent: kind === 'glass' || m.opacity < 1, depthWrite: m.opacity >= 1,
  });
}
let sceneReady = false;
// Where the stage's roof is above the avatar (Infinity in the open): the editor camera must not rise above it
let roofY = Infinity;
async function loadScene() {
  const { manifest } = await api('/avatar-studio/api/scene?name=' + SCENE);
  const meta = await fetch(manifest).then(r => { if (!r.ok) throw new Error('The scene could not be loaded.'); return r.json(); });
  const bin = await fetch('/thumbs/3d/' + meta.bin).then(r => r.arrayBuffer());
  const solids = [];
  for (const m of meta.meshes) {
    // the app's per-theme preset recolours the stage's backdrop models and hides the ones it does not use
    const group = m.material.group;
    if (look.hide.includes(group)) continue;
    if (look.tint[group]) m.material.color = look.tint[group].map(v => v / 255);
    const g = new THREE.BufferGeometry();
    g.setAttribute('position', new THREE.BufferAttribute(new Float32Array(bin, m.position, m.vertices * 3), 3));
    g.setAttribute('normal', new THREE.BufferAttribute(new Float32Array(bin, m.normal, m.vertices * 3), 3));
    g.setAttribute('uv', new THREE.BufferAttribute(new Float32Array(bin, m.uv, m.vertices * 2), 2));
    g.setIndex(new THREE.BufferAttribute(new Uint32Array(bin, m.index, m.triangles * 3), 1));
    const mesh = new THREE.Mesh(g, materialFor(m.material));
    // the stage receives shadows but casts none: only the avatar casts, so the shadow map holds a few thousand triangles
    // instead of the whole room (the classic room is ~400k) every frame
    mesh.castShadow = false; mesh.receiveShadow = !m.material.overlay;
    mesh.renderOrder = m.material.overlay ? 2 : m.material.opacity < 1 ? 1 : 0;
    scene.add(mesh);
    if (!m.material.overlay && m.material.opacity >= 1) solids.push(mesh);
  }
  {
    // one ray straight up from where the avatar stands: the first solid it meets is the roof
    scene.updateMatrixWorld(true);
    const up = new THREE.Raycaster(new THREE.Vector3(stage.stand[0], stage.stand[1] + 1, stage.stand[2]), new THREE.Vector3(0, 1, 0), 0, 200);
    const hit = up.intersectObjects(solids, false)[0];
    if (hit) roofY = hit.point.y;
  }

  // Lighting: the scene's own values, with the app's per-theme preset over them on the avatar stage
  const L = meta.lighting || {};
  scene.background = rgb(look.background);
  if (meta.sky && SCENE === 'classic') {
    const faces = ['SkyboxRt', 'SkyboxLf', 'SkyboxUp', 'SkyboxDn', 'SkyboxBk', 'SkyboxFt'].map(k => meta.sky[k]);
    if (faces.every(Boolean)) { const cube = new THREE.CubeTextureLoader().load(faces.map(h => '/thumbs/3d/' + h)); cube.colorSpace = THREE.SRGBColorSpace; scene.background = cube; }
  }
  if (look.fog) scene.fog = new THREE.Fog(rgb(look.fog.slice(0, 3)), look.fog[3], look.fog[4]);
  else if (L.FogEnd && L.FogEnd < 10000) scene.fog = new THREE.Fog(lin(L.FogColor || [0.75, 0.75, 0.75]), L.FogStart || 0, L.FogEnd);
  scene.add(new THREE.AmbientLight(rgb(look.ambient).add(rgb(look.outdoorAmbient)), LIGHT.ambient));
  const dir = sunDirection(look.clockTime, look.latitude);
  const sun = new THREE.DirectionalLight(new THREE.Color(1, 1, 1).lerp(rgb(look.shiftTop), 0.5), look.brightness * LIGHT.sun);
  sun.position.copy(dir).multiplyScalar(120); sun.castShadow = L.GlobalShadows !== false;
  sun.shadow.mapSize.set(1024, 1024); Object.assign(sun.shadow.camera, { left: -6, right: 6, top: 6, bottom: -6, near: 1, far: 300 }); // around the avatar
  sun.shadow.bias = -0.0003; sun.shadow.normalBias = 0.03;
  sun.target.position.fromArray(stage.stand); scene.add(sun, sun.target);
  if (look.shiftBottom.some(Boolean)) { const under = new THREE.DirectionalLight(rgb(look.shiftBottom), look.brightness * LIGHT.sun * 0.4); under.position.copy(dir).multiplyScalar(-120); scene.add(under); }

  for (const l of meta.lights || []) {
    const enabled = l.enabled && !(SCENE === 'avatar' && l.name !== 'CharacterSpotLight'); // the side lights are off until the app turns them on
    if (!enabled) continue;
    const color = lin(l.color), at = new THREE.Vector3().fromArray(l.position);
    const brightness = SCENE === 'avatar' && l.name === 'CharacterSpotLight' && look.spot != null ? look.spot : l.brightness;
    let light;
    if (l.type === 'PointLight') light = new THREE.PointLight(color, brightness * LIGHT.point, l.range, 1);
    else {
      light = new THREE.SpotLight(color, brightness * (l.type === 'SpotLight' ? LIGHT.spot : LIGHT.surface), l.range, Math.min(89, l.angle / 2) * DEG, 0.75, 1);
      light.target.position.copy(at).add(new THREE.Vector3().fromArray(l.direction)); scene.add(light.target);
    }
    // point-light shadows cost six passes and a cube lookup in every pixel of the room; spot and surface lights cast
    light.position.copy(at); light.castShadow = !!l.shadows && l.type !== 'PointLight';
    if (light.castShadow) light.shadow.mapSize.set(1024, 1024);
    scene.add(light);
  }
  const cc = meta.effects?.colorCorrection;
  if (cc?.enabled) { grade.brightness.value = cc.brightness; grade.contrast.value = cc.contrast; grade.saturation.value = cc.saturation; grade.tint.value = lin(cc.tint); }
  sceneReady = true;
}

// ---------------------------------------------------------------------------------------------------------------
// the avatar
const stand = new THREE.Vector3().fromArray(stage.stand);
const avatarRoot = new THREE.Group(); scene.add(avatarRoot);   // at the stand, facing the camera
const avatarSpin = new THREE.Group(); avatarRoot.add(avatarSpin); // turned by dragging
const avatarModel = new THREE.Group(); avatarSpin.add(avatarModel); // export space, feet on the floor
const effects = new Effects(avatarModel);
let state = null, parts = {}, bounds = null, animation = null, avatarRequest = 0, spin = 0;
// Which way the avatar faces on the stage: toward `facing`, or toward the editor camera. The export's own front is where
// its full-body thumbnail camera stands, so the turn is the angle between the two.
function faceYaw() {
  const f = stage.facing || [stage.camera.eye[0] - stage.stand[0], 0, stage.camera.eye[2] - stage.stand[2]];
  const cam = state?.cameras?.headshot, front = cam ? [cam.position[0] - cam.target[0], cam.position[2] - cam.target[2]] : [0, -1];
  return Math.atan2(f[0], f[2]) - Math.atan2(front[0], front[1]);
}

const cfMatrix = c => new THREE.Matrix4().set(c.r[0], c.r[1], c.r[2], c.p[0], c.r[3], c.r[4], c.r[5], c.p[1], c.r[6], c.r[7], c.r[8], c.p[2], 0, 0, 0, 1);
// The renderer's refinement (render/src/avatar.js): world' = attachWorld * adjust * (attach * S)^-1 * S * base^-1 * world
function refinement(acc, meta) {
  const P = meta?.position || {}, R = meta?.rotation || {}, S = meta?.scale || {};
  const s = [S.X ?? 1, S.Y ?? 1, S.Z ?? 1];
  const attach = cfMatrix({ p: acc.attach.p.map((v, i) => v * s[i]), r: acc.attach.r });
  const adjust = new THREE.Matrix4().makeTranslation(P.X || 0, P.Y || 0, P.Z || 0)
    .multiply(new THREE.Matrix4().makeRotationX((R.X || 0) * DEG))
    .multiply(new THREE.Matrix4().makeRotationY((R.Y || 0) * DEG))
    .multiply(new THREE.Matrix4().makeRotationZ((R.Z || 0) * DEG));
  return cfMatrix(acc.attachWorld).multiply(adjust).multiply(attach.invert()).multiply(new THREE.Matrix4().makeScale(...s)).multiply(cfMatrix(acc.base).invert());
}

async function loadAvatar(emote) {
  const request = ++avatarRequest;
  busy(true);
  try {
    const query = new URLSearchParams({ ...(emote ? { emote } : {}), ...(MODE === 'profile-picture' ? { preview: 'true' } : {}) });
    const next = await api('/avatar-studio/api/state?' + query);
    const manifest = await fetch(next.manifest).then(r => r.json());
    const base = '/thumbs/3d/';
    const [mtlText, objText] = await Promise.all([fetch(base + manifest.mtl).then(r => r.text()), fetch(base + manifest.obj).then(r => r.text())]);
    if (request !== avatarRequest) return false;
    const mtl = new MTLLoader().setResourcePath(base).parse(mtlText, base); mtl.preload();
    for (const m of Object.values(mtl.materials)) {
      if (m.map) m.map.colorSpace = THREE.SRGBColorSpace;
      m.side = THREE.FrontSide; m.shininess = 10; m.transparent = false; m.alphaMap = null; m.alphaTest = m.map ? 0.5 : 0;
    }
    const obj = new OBJLoader().setMaterials(mtl).parse(objText);
    state = next; parts = {}; bounds = manifest.aabb;
    animation = state.anim?.frames > 0 ? state.anim : null;
    avatarModel.clear();
    obj.traverse(o => { if (o.isMesh) { o.castShadow = o.receiveShadow = true; o.matrixAutoUpdate = false; o.userData.base = new THREE.Matrix4(); parts[o.name] = o; } });
    avatarModel.add(obj, gizmo, effects.root);
    avatarModel.position.set(-(bounds.min.x + bounds.max.x) / 2, -bounds.min.y, -(bounds.min.z + bounds.max.z) / 2);
    avatarRoot.position.copy(stand); avatarRoot.rotation.y = faceYaw();
    refine();
    pose(performance.now()); effects.set(state.fx, group => parts[group]?.matrix || null); // fire, sparkles and emitters on what is worn
    return true;
  } finally { if (request === avatarRequest) busy(false); }
}
function refine() {
  for (const acc of state?.accessories || []) { const mesh = parts[acc.group]; if (mesh) mesh.userData.base.copy(refinement(acc, metaOf(acc))); }
}
// the idle (or chosen emote) as rigid part motion: M(t) = world(t) * world(rest)^-1, sampled by the renderer
const frameMatrix = new THREE.Matrix4();
// The animation's clock: it runs, or is held at a moment (the emote frame picked for the picture)
const clock = { paused: false, t: 0, start: performance.now() };
function animTime(now) {
  if (!animation) return 0;
  const length = animation.frames / animation.fps;
  if (!clock.paused) clock.t = ((now - clock.start) / 1000) % length;
  return clock.t;
}
function seek(t, paused = clock.paused) {
  clock.t = Math.max(0, t); clock.paused = paused; clock.start = performance.now() - clock.t * 1000; playback();
}
function motion(part, now) {
  const a = animation?.parts[part]; if (!a) return null;
  const i = Math.min(animation.frames - 1, Math.floor(animTime(now) * animation.fps)) * 12;
  return frameMatrix.set(a[i + 3], a[i + 4], a[i + 5], a[i], a[i + 6], a[i + 7], a[i + 8], a[i + 1], a[i + 9], a[i + 10], a[i + 11], a[i + 2], 0, 0, 0, 1);
}
function pose(now) {
  if (MODE === 'profile-picture' && emote && animation && step === 'frame' && !clock.paused) playback();
  for (const [name, mesh] of Object.entries(parts)) {
    const m = motion(animation?.groupPart[name], now);
    mesh.matrix.copy(m ? m.clone().multiply(mesh.userData.base) : mesh.userData.base);
  }
  placeGizmo(now);
}

// ---------------------------------------------------------------------------------------------------------------
// camera: the editor's stage camera, or (profile picture) the thumbnail camera as saved
let framing = 'stage'; // stage | closeup | fullbody
// each picture type keeps its own camera (1 closeup, 2 full body); the one being framed is thumbCamera
const DEFAULT_CAMERA = { distanceScale: 1, yRotDeg: 0, fieldOfViewDeg: 30 };
const cameras = { 1: { ...DEFAULT_CAMERA }, 2: { ...DEFAULT_CAMERA } };
let thumbCamera = cameras[1];
// The thumbnail renderer's customization (render/src/thumbnailCamera.js customize): orbit the default camera about its
// target by yRotDeg, scale its distance, keep the framing when the field of view changes.
function customized(base) {
  const t = base.target, d = base.position.map((v, i) => v - t[i]);
  const fov = thumbCamera.fieldOfViewDeg ?? base.fov;
  const radius = Math.hypot(...d) * Math.tan(base.fov * DEG / 2) / Math.tan(fov * DEG / 2) * thumbCamera.distanceScale;
  const a = Math.atan2(-d[0], -d[2]) + thumbCamera.yRotDeg * DEG, pitch = Math.asin(d[1] / Math.hypot(...d));
  return { target: t.slice(), position: [t[0] - Math.sin(a) * Math.cos(pitch) * radius, t[1] + Math.sin(pitch) * radius, t[2] - Math.cos(a) * Math.cos(pitch) * radius], fov };
}
function aim(width = canvas.clientWidth, height = canvas.clientHeight) {
  // resizing reallocates the canvas and its buffers: only when the size changes
  const px = renderer.getSize(new THREE.Vector2());
  if (px.x !== width || px.y !== height) renderer.setSize(width, height, false);
  camera.aspect = width / Math.max(1, height);
  // The free part of the stage: right of the editor panel, or above it on narrow screens. The picture is framed there:
  // its square (the thumbnail camera's view) fills the crop outline, or the whole free area when no outline is shown.
  const panel = $('ppe').hidden ? null : $('ppe').getBoundingClientRect(), wide = width > 720;
  const free = !panel ? { x0: 0, y0: 0, x1: width, y1: height } : wide ? { x0: panel.right, y0: 64, x1: width, y1: height } : { x0: 0, y0: 64, x1: width, y1: panel.top };
  const cx = (free.x0 + free.x1) / 2, cy = (free.y0 + free.y1) / 2, room = Math.max(1, Math.min(free.x1 - free.x0, free.y1 - free.y0));
  if (panel) camera.setViewOffset(width, height, width / 2 - cx, height / 2 - cy, width, height); else camera.clearViewOffset();
  const crop = $('crop'), side = crop.hidden ? room : Math.max(1, room - 56);
  if (!crop.hidden) Object.assign(crop.style, { left: cx - side / 2 + 'px', top: cy - side / 2 + 'px', width: side + 'px', height: side + 'px' });
  const base = state?.cameras?.[framing === 'closeup' ? 'headshot' : 'fullbody'];
  if (framing !== 'stage' && base && bounds) {
    const view = customized(base);
    // the renderer frames the closeup on the posed head: follow the head as the emote moves it (translation only)
    const head = framing === 'closeup' ? motion('Head', performance.now()) : null;
    if (head) {
      const t0 = new THREE.Vector3().fromArray(view.target), d = t0.clone().applyMatrix4(head).sub(t0);
      view.target = view.target.map((v, i) => v + d.getComponent(i)); view.position = view.position.map((v, i) => v + d.getComponent(i));
    }
    avatarRoot.updateMatrixWorld(true);
    const toWorld = v => new THREE.Vector3().fromArray(v).add(avatarModel.position).applyMatrix4(avatarRoot.matrixWorld);
    const eye = toWorld(view.position), aimAt = toWorld(view.target);
    // The thumbnail camera stands far back for a big avatar (a 30 degree lens keeps the framing of the 70 degree one by
    // standing 2.6 times as far; an avatar with wings is 10 studs wide), and there it can rise above the room's roof and
    // see only the roof. Only then (an avatar that fits keeps exactly its view) the eye comes down along the same line to
    // just under the roof and the lens widens by the same ratio, so the picture frames exactly the same.
    const rise = eye.y - aimAt.y, room = roofY - 0.4 - aimAt.y;
    const pull = rise > room && room > 1 ? room / rise : 1;
    if (pull < 1) eye.lerpVectors(aimAt, eye, pull);
    camera.fov = Math.min(120, 2 * Math.atan(Math.tan(view.fov * DEG / 2) * height / side / pull) / DEG);
    camera.position.copy(eye); camera.lookAt(aimAt);
  } else {
    camera.fov = stage.camera.fov; camera.position.fromArray(stage.camera.eye); camera.lookAt(new THREE.Vector3().fromArray(stage.camera.target));
  }
  camera.updateProjectionMatrix();
}
let lastFrame = performance.now();
function frame(now) {
  pose(now);
  effects.update((now - lastFrame) / 1000); lastFrame = now;
  avatarSpin.rotation.y = framing === 'stage' ? spin : 0;
  aim(); if (sceneReady) draw();
  requestAnimationFrame(frame);
}

// drag: spins the avatar on the stage, or orbits the thumbnail camera on the Camera step
let drag = null;
canvas.addEventListener('pointerdown', e => { drag = { x: e.clientX, spin, rotate: thumbCamera.yRotDeg }; canvas.setPointerCapture(e.pointerId); canvas.classList.add('dragging'); });
canvas.addEventListener('pointermove', e => {
  if (!drag) return;
  const dx = e.clientX - drag.x;
  if (MODE === 'profile-picture' && step === 'frame') setRotate(drag.rotate - dx * 0.3);
  else spin = drag.spin + dx * 0.01;
});
const endDrag = () => { drag = null; canvas.classList.remove('dragging'); };
canvas.addEventListener('pointerup', endDrag); canvas.addEventListener('pointercancel', endDrag);

// ---------------------------------------------------------------------------------------------------------------
// shared UI
function busy(on) { $('busy').hidden = !on; }
function ask({ title, body, yes, no }) {
  $('dialog-title').textContent = title; $('dialog-body').textContent = body; $('dialog-yes').textContent = yes; $('dialog-no').textContent = no;
  $('dialog').hidden = false; $('dialog-yes').focus();
  return new Promise(resolve => {
    const done = v => { $('dialog').hidden = true; $('dialog-yes').onclick = $('dialog-no').onclick = null; resolve(v); };
    $('dialog-yes').onclick = () => done(true); $('dialog-no').onclick = () => done(false);
  });
}
let toastTimer;
function toast(text) { const t = $('toast'); t.textContent = text; t.hidden = false; clearTimeout(toastTimer); toastTimer = setTimeout(() => { t.hidden = true; }, 2800); }
// an item's thumbnail, or its kind's icon when there is none or it fails to load
function picture(into, url, icon) {
  const fallback = () => { const i = document.createElement('i'); i.className = 'icon'; i.textContent = icon; into.replaceChildren(i); };
  if (!url) return fallback();
  const img = document.createElement('img'); img.alt = ''; img.onerror = fallback; img.src = url; into.append(img);
}
function notice(icon, text, action, href) {
  $('notice-icon').textContent = icon; $('notice-text').textContent = text;
  const a = $('notice-action'); a.textContent = action; if (href) { a.href = href; a.onclick = null; } else { a.removeAttribute('href'); a.onclick = () => location.reload(); }
  $('notice').hidden = false;
}
function leave() {
  try { if (document.referrer && new URL(document.referrer).origin === location.origin && history.length > 1) return history.back(); } catch { }
  location.href = '/my/avatar';
}
function fill(input) { input.style.setProperty('--fill', ((input.value - input.min) / (input.max - input.min) * 100) + '%'); }

// ---------------------------------------------------------------------------------------------------------------
// Accessory Adjustment
const edits = new Map(); // catalog id -> meta being edited
let selected = null, tool = 'position';
const AXES = [['X', 'var(--axis-x)'], ['Y', 'var(--axis-y)'], ['Z', 'var(--axis-z)']];
const KEY = { position: 'Position', rotation: 'Rotation', scale: 'Scale' };
const neutral = t => t === 'scale' ? 1 : 0;
const blank = () => ({ position: { X: 0, Y: 0, Z: 0 }, rotation: { X: 0, Y: 0, Z: 0 }, scale: { X: 1, Y: 1, Z: 1 } });
const metaOf = acc => edits.get(acc.id) ?? acc.meta ?? blank();
const same = (a, b) => ['position', 'rotation', 'scale'].every(g => ['X', 'Y', 'Z'].every(k => Math.abs((a?.[g]?.[k] ?? neutral(g)) - (b?.[g]?.[k] ?? neutral(g))) < 1e-6));
const changed = () => (state?.accessories || []).some(a => edits.has(a.id) && !same(edits.get(a.id), a.meta));
let saveButton;

async function startAdjust() {
  $('title').textContent = 'Accessory Adjustment';
  saveButton = document.createElement('button'); saveButton.className = 'button primary'; saveButton.textContent = 'Save'; saveButton.disabled = true;
  saveButton.onclick = saveAdjust; $('bar-end').append(saveButton);
  const list = state.accessories;
  if (!list.length) return notice('hat-fedora', 'No accessories equipped', 'Go to Avatar Editor', '/my/avatar');
  const urls = await thumbnails(list.map(a => a.id));
  const rail = $('aa-rail'); rail.hidden = false; rail.replaceChildren();
  for (const a of list) {
    const b = document.createElement('button'); b.className = 'tile'; b.type = 'button'; b.title = a.name; b.setAttribute('aria-label', a.name); b.setAttribute('aria-pressed', 'false'); b.dataset.id = a.id;
    picture(b, urls[a.id], 'hat-fedora');
    b.onclick = () => choose(selected?.id === a.id ? null : a.id);
    rail.append(b);
  }
}
function choose(id) {
  selected = id == null ? null : state.accessories.find(a => a.id === id) || null;
  for (const b of $('aa-rail').children) b.setAttribute('aria-pressed', String(+b.dataset.id === id));
  $('aa-sheet').hidden = !selected; sliders(); placeGizmo();
}
function sliders() {
  const box = $('aa-sliders'); box.replaceChildren(); if (!selected) return;
  const lower = selected.lower?.[tool] || {}, upper = selected.upper?.[tool] || {};
  for (const [axis, color] of AXES) {
    const key = axis.toLowerCase() + KEY[tool];
    const row = document.createElement('label'); row.className = 'slider';
    const tag = document.createElement('span'); const chip = document.createElement('span'); chip.className = 'axis'; chip.style.setProperty('--axis', color); chip.textContent = axis; tag.append(chip);
    const input = document.createElement('input'); input.type = 'range'; input.style.setProperty('--track', color);
    input.min = lower[key] ?? (tool === 'scale' ? 0.5 : tool === 'rotation' ? -180 : -1); input.max = upper[key] ?? (tool === 'scale' ? 2 : tool === 'rotation' ? 180 : 1);
    input.step = tool === 'rotation' ? 1 : 0.01; input.value = metaOf(selected)[tool]?.[axis] ?? neutral(tool);
    const out = document.createElement('output');
    const show = () => { const v = +input.value; out.textContent = tool === 'rotation' ? Math.round(v) + '°' : tool === 'scale' ? v.toFixed(2) + 'x' : v.toFixed(2); fill(input); };
    input.oninput = () => {
      const next = structuredClone(metaOf(selected)); (next[tool] ||= { X: neutral(tool), Y: neutral(tool), Z: neutral(tool) })[axis] = +input.value;
      edits.set(selected.id, next); show(); refine(); saveButton.disabled = !changed();
    };
    show(); row.append(tag, input, out); box.append(row);
  }
}
for (const b of $('aa-tabs').querySelectorAll('button')) b.onclick = () => {
  tool = b.dataset.tool;
  for (const x of $('aa-tabs').querySelectorAll('button')) x.setAttribute('aria-selected', String(x === b));
  sliders(); placeGizmo();
};
$('aa-reset').onclick = async () => {
  if (!selected || !await ask({ title: 'Reset Accessory', body: 'Reset this accessory to its original position, rotation and size?', yes: 'Reset', no: 'Cancel' })) return;
  edits.set(selected.id, blank()); sliders(); refine(); saveButton.disabled = !changed();
};
async function saveAdjust() {
  saveButton.disabled = true;
  try {
    await api('/_h/avatar/v2/avatar/set-wearing-assets', { method: 'POST', body: JSON.stringify({ assets: state.worn.map(w => ({ id: w.id, meta: edits.get(w.id) ?? w.meta ?? undefined })) }) });
    for (const a of state.accessories) if (edits.has(a.id)) a.meta = edits.get(a.id);
    for (const w of state.worn) if (edits.has(w.id)) w.meta = edits.get(w.id);
    edits.clear(); toast('Changes saved');
  } catch (e) { toast(e.message); saveButton.disabled = !changed(); }
}

// the gizmo at the selected accessory's attachment: arrows (Move), rings (Rotate) or cubes (Scale), drawn over everything
const gizmo = new THREE.Group(); gizmo.matrixAutoUpdate = false;
const AXIS_COLORS = [0xff5b5b, 0x4fd46b, 0x3d8bff];
let gizmoTool = null;
function buildGizmo() {
  gizmo.clear();
  const mat = c => new THREE.MeshBasicMaterial({ color: c, depthTest: false, depthWrite: false, transparent: true });
  const axes = [new THREE.Vector3(1, 0, 0), new THREE.Vector3(0, 1, 0), new THREE.Vector3(0, 0, 1)];
  axes.forEach((v, i) => {
    if (tool === 'rotation') {
      const ring = new THREE.Mesh(new THREE.TorusGeometry(0.8, 0.022, 8, 72), mat(AXIS_COLORS[i]));
      ring.quaternion.setFromUnitVectors(new THREE.Vector3(0, 0, 1), v); gizmo.add(ring);
      return;
    }
    const shaft = new THREE.Mesh(new THREE.CylinderGeometry(0.018, 0.018, 2, 8), mat(AXIS_COLORS[i]));
    shaft.quaternion.setFromUnitVectors(new THREE.Vector3(0, 1, 0), v); gizmo.add(shaft);
    for (const s of [1, -1]) {
      const tip = tool === 'scale' ? new THREE.Mesh(new THREE.BoxGeometry(0.11, 0.11, 0.11), mat(AXIS_COLORS[i])) : new THREE.Mesh(new THREE.ConeGeometry(0.06, 0.18, 14), mat(AXIS_COLORS[i]));
      tip.position.copy(v).multiplyScalar(s); tip.quaternion.setFromUnitVectors(new THREE.Vector3(0, 1, 0), v.clone().multiplyScalar(s)); gizmo.add(tip);
    }
  });
  gizmo.add(new THREE.Mesh(new THREE.SphereGeometry(0.05, 16, 12), mat(0xffffff)));
  gizmo.traverse(o => { o.renderOrder = 10; });
}
function placeGizmo(now = performance.now()) {
  if (MODE !== 'adjust' || !selected) { gizmo.visible = false; return; }
  if (gizmoTool !== tool) { buildGizmo(); gizmoTool = tool; }
  const P = metaOf(selected).position || {};
  gizmo.matrix.copy(cfMatrix(selected.attachWorld)).multiply(new THREE.Matrix4().makeTranslation(P.X || 0, P.Y || 0, P.Z || 0));
  const m = motion(animation?.groupPart[selected.group], now); if (m) gizmo.matrix.premultiply(m);
  gizmo.visible = true;
}

// ---------------------------------------------------------------------------------------------------------------
// Edit Profile Picture: Pose (emote) -> Frame (closeup or full body, zoom, rotate; the outline is the picture) -> Save
const STEPS = ['pose', 'frame'];
let step = 'pose', emote = null, thumbType = 1;
const zoomToScale = v => Math.pow(2, (50 - v) / 50), scaleToZoom = s => Math.round(50 - Math.log2(s) * 50);
let applyTo = 'both';
function setApply(v) { applyTo = v; for (const b of document.querySelectorAll('.apply-to')) b.setAttribute('aria-checked', String(b.dataset.apply === v)); }
for (const b of document.querySelectorAll('.apply-to')) b.onclick = () => setApply(b.dataset.apply);
function setRotate(v) { thumbCamera.yRotDeg = Math.max(-60, Math.min(60, Math.round(v))); $('rotate').value = thumbCamera.yRotDeg; fill($('rotate')); }
function setZoom(v) { $('zoom').value = v; thumbCamera.distanceScale = +zoomToScale(v).toFixed(3); fill($('zoom')); }
function setType(t) {
  thumbType = t; thumbCamera = cameras[t];
  setZoom(scaleToZoom(thumbCamera.distanceScale)); setRotate(thumbCamera.yRotDeg);
  for (const b of document.querySelectorAll('.framing')) b.setAttribute('aria-checked', String(+b.dataset.type === t));
  $('frame-hint').textContent = t === 1 ? 'Your profile picture: your head and shoulders, in a circle.' : 'Your full avatar, as shown on your profile.';
  if (step === 'frame') { framing = t === 1 ? 'closeup' : 'fullbody'; $('crop').className = 'crop ' + framing; }
}

async function startProfilePicture() {
  $('title').textContent = 'Edit Profile Picture';
  $('ppe').hidden = false;
  const saved = state.thumbnailCustomizations?.find(c => c.thumbnailType === 1) || state.thumbnailCustomizations?.find(c => c.thumbnailType === 2);
  for (const c of state.thumbnailCustomizations || []) if (cameras[c.thumbnailType]) Object.assign(cameras[c.thumbnailType], c.camera || {});
  if (saved) { thumbType = saved.thumbnailType; emote = saved.emoteAssetId || null; }
  // which pictures the pose goes on: both when both have this emote (or neither is saved), else the one that has it
  // both, unless the two pictures were saved with different poses (then the one being edited)
  const of = t => (state.thumbnailCustomizations || []).find(c => c.thumbnailType === t);
  const differ = of(1) && of(2) && ((of(1).emoteAssetId || null) !== (of(2).emoteAssetId || null) || of(1).emoteTime !== of(2).emoteTime);
  setApply(differ ? String(thumbType) : 'both');
  setType(thumbType);
  await emoteGrid();
  if (emote) await loadAvatar(emote).catch(e => { emote = null; toast(e.message); });
  if (emote && Number.isFinite(saved?.emoteTime)) seek(saved.emoteTime, true); else seek(0, false);
  show('pose');
}
// the Frame step's player: play/pause and the scrubber over the selected emote, to pick the moment the picture shows
function playback() {
  const on = MODE === 'profile-picture' && step === 'frame' && !!emote && !!animation;
  $('playback').hidden = !on;
  if (!on) return;
  const length = animation.frames / animation.fps;
  $('scrub').value = Math.round(clock.t / length * 1000); fill($('scrub'));
  $('scrub-time').textContent = clock.t.toFixed(1) + 's';
  $('play-glyph').setAttribute('d', clock.paused ? 'M8 5v14l11-7z' : 'M7 5h3.5v14H7zM13.5 5H17v14h-3.5z');
  $('play').setAttribute('aria-label', clock.paused ? 'Play' : 'Pause');
}
$('play').onclick = () => seek(clock.t, !clock.paused);
$('scrub').oninput = e => { if (animation) seek(+e.target.value / 1000 * (animation.frames / animation.fps), true); };

async function emoteGrid() {
  const grid = $('emotes'); grid.replaceChildren();
  if (!state.emotes?.length) { const p = document.createElement('p'); p.className = 'empty'; p.textContent = "You don't own any emotes yet."; grid.append(p); return; }
  const urls = await thumbnails(state.emotes.map(e => e.id));
  for (const e of state.emotes) {
    const cell = document.createElement('div'); cell.className = 'emote';
    const b = document.createElement('button'); b.type = 'button'; b.setAttribute('aria-pressed', String(e.id === emote)); b.title = e.name;
    picture(b, urls[e.id], 'person');
    const name = document.createElement('span'); name.className = 'name'; name.textContent = e.name;
    b.onclick = async () => {
      const next = emote === e.id ? null : e.id;
      for (const x of grid.querySelectorAll('button')) x.disabled = true;
      try {
        if (await loadAvatar(next)) { emote = next; seek(0, false); for (const x of grid.querySelectorAll('button')) x.setAttribute('aria-pressed', 'false'); if (emote) b.setAttribute('aria-pressed', 'true'); }
      } catch (err) { toast(err.message); }
      finally { for (const x of grid.querySelectorAll('button')) x.disabled = false; }
    };
    cell.append(b, name); grid.append(cell);
  }
}
function show(next) {
  step = next;
  for (const el of document.querySelectorAll('.step')) el.hidden = el.dataset.step !== next;
  STEPS.forEach((k, i) => { const li = $('ppe-steps').children[i]; li.classList.toggle('current', k === next); li.classList.toggle('done', i < STEPS.indexOf(next)); });
  framing = next === 'pose' ? 'fullbody' : thumbType === 1 ? 'closeup' : 'fullbody';
  // the picture is one moment: framing it holds the emote where it is; back on Pose it plays on if it was playing
  if (next === 'frame') { clock.held = !clock.paused; if (emote) seek(clock.t, true); }
  else if (clock.held) { clock.held = false; seek(clock.t, false); }
  playback();
  $('crop').hidden = next !== 'frame'; $('crop').className = 'crop ' + framing;
  $('ppe-secondary').textContent = next === 'pose' ? 'Revert' : 'Back';
  $('ppe-primary').textContent = next === 'frame' ? 'Save' : 'Next';
}
$('ppe-primary').onclick = async () => {
  if (step !== 'frame') return show(STEPS[STEPS.indexOf(step) + 1]);
  $('ppe-primary').disabled = true;
  try {
    // the pose (emote and its moment) goes on the chosen pictures, each with its own camera
    const types = applyTo === 'both' ? [1, 2] : [+applyTo];
    for (const t of types) await api('/_h/avatar/v1/avatar/thumbnail-customization', { method: 'POST', body: JSON.stringify({ thumbnailType: t, emoteAssetId: emote, emoteTime: emote ? +clock.t.toFixed(3) : null, camera: { ...cameras[t] } }) });
    await api('/_h/avatar/v1/avatar/redraw-thumbnail', { method: 'POST', body: '{}' }).catch(() => { });
    toast('Profile picture saved');
  } catch (e) { toast(e.message || 'Your profile picture could not be saved.'); }
  finally { $('ppe-primary').disabled = false; }
};
$('ppe-secondary').onclick = async () => {
  if (step !== 'pose') return show(STEPS[STEPS.indexOf(step) - 1]);
  if (!await ask({ title: 'Revert to Default', body: 'Change your profile picture back to the default look?', yes: 'Revert', no: 'Cancel' })) return;
  try {
    await Promise.all([1, 2].map(t => api('/_h/avatar/v1/avatar/thumbnail-customization/' + t, { method: 'DELETE' })));
    emote = null; Object.assign(cameras[1], DEFAULT_CAMERA); Object.assign(cameras[2], DEFAULT_CAMERA); setApply('both'); setType(1);
    await emoteGrid(); await loadAvatar(null);
    toast('Profile picture reverted');
  } catch (e) { toast(e.message); }
};
$('zoom').oninput = e => setZoom(+e.target.value);
$('rotate').oninput = e => setRotate(+e.target.value);
$('camera-default').onclick = () => { setZoom(50); setRotate(0); };
for (const b of document.querySelectorAll('.framing')) b.onclick = () => setType(+b.dataset.type);

// ---------------------------------------------------------------------------------------------------------------
$('back').onclick = async () => {
  if (MODE === 'adjust' && changed() && !await ask({ title: 'Unsaved Changes', body: 'The changes you made will not be saved if you leave.', yes: 'Leave', no: 'Stay' })) return;
  leave();
};
addEventListener('beforeunload', e => { if (MODE === 'adjust' && changed()) e.preventDefault(); });

(async () => {
  requestAnimationFrame(frame);
  try {
    await Promise.all([loadScene(), loadAvatar(null)]);
    if (MODE === 'adjust') await startAdjust(); else await startProfilePicture();
  } catch (e) {
    busy(false); notice('triangle-exclamation', e.message || 'Something went wrong.', 'Try Again');
  }
  window.__ready = true;
})();
