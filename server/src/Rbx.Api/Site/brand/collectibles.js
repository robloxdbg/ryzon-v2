// Profile decorations: avatar frames (avatar decorations), nameplates and profile effects, all Discord's, served by
// CollectiblesController. They are picked in Roblox's own Profile frame dialog on Edit Profile (/users/profile/edit), which
// holds all three (collectibles.css). Profiles draw the owner's frame round their headshot, their nameplate behind their name and their
// effect over the top of the page. The left rail's account row shows your own frame and nameplate. Decorations are a
// Boost Plus perk: only members can save them, and the server lists only members' decorations.
(function () {
  'use strict';
  const API = '/_h/ryzon/collectibles';
  const profileId = (location.pathname.match(/^\/users\/(\d+)\/profile\/?$/i) || [])[1];
  const meta = document.querySelector('meta[name="user-data"]');
  const me = meta && meta.dataset.userid ? {
    id: meta.dataset.userid,
    name: meta.dataset.displayname || meta.dataset.name || '',
    handle: meta.dataset.name || '',
  } : null;
  const reducedMotion = matchMedia('(prefers-reduced-motion: reduce)');

  // ---------- small helpers ----------
  function h(tag, props, ...kids) {
    const e = document.createElement(tag);
    for (const [k, v] of Object.entries(props || {})) {
      if (v == null || v === false) continue;
      if (k === 'class') e.className = v;
      else if (k === 'text') e.textContent = v;
      else if (k === 'style') e.style.cssText = v;
      else if (k.startsWith('on')) e.addEventListener(k.slice(2), v);
      else e.setAttribute(k, v === true ? '' : v);
    }
    for (const k of kids.flat(Infinity)) if (k != null && k !== false) e.append(k);
    return e;
  }
  const icon = (name, cls) => h('i', { class: 'rz-dc-ic' + (cls ? ' ' + cls : ''), 'aria-hidden': 'true', text: name });
  const fmt = n => Number(n).toLocaleString();
  const same = (a, b) => (a && a.id) === (b && b.id);

  async function getJSON(url) {
    const r = await fetch(url, { credentials: 'include' });
    if (!r.ok) throw new Error('HTTP ' + r.status);
    return r.json();
  }
  let csrf = '';
  async function postJSON(url, body) {
    csrf = csrf || (document.querySelector('meta[name="csrf-token"]') || {}).dataset?.token || '';
    for (let attempt = 0; attempt < 2; attempt++) {
      const r = await fetch(url, { method: 'POST', credentials: 'include', headers: { 'content-type': 'application/json', 'x-csrf-token': csrf }, body: JSON.stringify(body) });
      if (r.status === 403 && r.headers.get('x-csrf-token') && attempt === 0) { csrf = r.headers.get('x-csrf-token'); continue; }
      const o = await r.json().catch(() => ({}));
      if (!r.ok) throw new Error((o.errors && o.errors[0] && o.errors[0].message) || o.title || 'Something went wrong. Try again.');
      return o;
    }
  }

  const wornCache = new Map();
  function wornBy(userId) {
    if (!wornCache.has(userId)) {
      wornCache.set(userId, getJSON(API + '/users?userIds=' + userId)
        .then(o => { const row = (o.data || []).find(x => String(x.userId) === String(userId)); return row ? row.collectibles : { frame: null, nameplate: null, effect: null }; })
        .catch(() => ({ frame: null, nameplate: null, effect: null })));
    }
    return wornCache.get(userId);
  }

  // ---------- frames ----------
  // Draws (or takes off) a frame over an element that holds an avatar. `still` keeps it on its first frame.
  function wearFrame(box, frame, still) {
    if (!box) return;
    let art = box.querySelector(':scope > .rz-frame-art');
    if (!frame) { if (art) art.remove(); box.classList.remove('rz-framed'); return; }
    box.classList.add('rz-framed');
    if (!art) { art = h('img', { class: 'rz-frame-art', alt: '', draggable: 'false', decoding: 'async' }); box.append(art); }
    const src = still || reducedMotion.matches ? frame.stillUrl : frame.imageUrl;
    if (art.getAttribute('src') !== src) art.src = src;
  }

  // ---------- nameplates ----------
  // Light palettes keep dark text on them; the rest take white text, like Discord's member list.
  const LIGHT_PALETTES = new Set(['white', 'lemon']);
  const PALETTES = [
    ['crimson', 'Crimson', '#e7040f'], ['berry', 'Berry', '#b11fcf'], ['bubble_gum', 'Bubble Gum', '#f957b3'], ['violet', 'Violet', '#972fed'],
    ['cobalt', 'Cobalt', '#4278ff'], ['sky', 'Sky', '#56ccff'], ['teal', 'Teal', '#2ec4b6'], ['forest', 'Forest', '#3e7c17'],
    ['clover', 'Clover', '#63cd5a'], ['lemon', 'Lemon', '#fed400'], ['white', 'White', '#ffffff'], ['black', 'Black', '#1b1c20'],
  ];
  const paletteName = p => (PALETTES.find(x => x[0] === p) || [])[1] || '';
  const textOn = np => np && !LIGHT_PALETTES.has(np.palette) ? 'light' : 'dark';

  // A nameplate element. mode: 'hover' plays while `hoverHost` is pointed at, 'once' also plays once when shown,
  // 'loop' plays all the time. The video is only loaded when it first plays.
  function makeNameplate(np, mode, hoverHost) {
    const still = h('img', { src: np.imageUrl, alt: '', decoding: 'async', loading: 'lazy', draggable: 'false' });
    const video = h('video', { muted: true, playsinline: true, preload: 'none', 'aria-hidden': 'true', disablepictureinpicture: true });
    video.muted = true;
    const el = h('div', { class: 'rz-np', 'data-palette': np.palette || '' }, still, video);
    const play = () => {
      if (reducedMotion.matches) return;
      if (!video.getAttribute('src')) video.src = np.videoUrl;
      video.loop = mode === 'loop';
      video.currentTime = 0;
      const p = video.play();
      if (p && p.then) p.then(() => el.classList.add('rz-np-playing')).catch(() => { });
    };
    const stop = () => { if (mode === 'loop') return; video.pause(); el.classList.remove('rz-np-playing'); };
    video.addEventListener('ended', () => el.classList.remove('rz-np-playing'));
    if (hoverHost) {
      hoverHost.addEventListener('mouseenter', play);
      hoverHost.addEventListener('mouseleave', stop);
    }
    if (mode === 'once' || mode === 'loop') requestAnimationFrame(play);
    return el;
  }

  // ---------- profile effects ----------
  // Each effect is a stack of 450x880 APNG layers. A layer with loop:false is the intro: it plays once, from `start` for
  // `duration` ms. A looping layer starts at `start` and repeats forever, or, with a loopDelay, plays for `duration`, rests
  // for `loopDelay` and plays again. The art loops by itself, so a layer that has to stop after one play gets a copy whose
  // acTL num_plays is 1, and every play gets a fresh blob URL so it starts from its first frame.
  const CRC_TABLE = (() => {
    const t = new Uint32Array(256);
    for (let n = 0; n < 256; n++) { let c = n; for (let k = 0; k < 8; k++) c = c & 1 ? 0xedb88320 ^ (c >>> 1) : c >>> 1; t[n] = c >>> 0; }
    return t;
  })();
  function crc32(bytes, start, end) {
    let c = 0xffffffff;
    for (let i = start; i < end; i++) c = CRC_TABLE[(c ^ bytes[i]) & 0xff] ^ (c >>> 8);
    return (c ^ 0xffffffff) >>> 0;
  }
  function playOnceCopy(buffer) {
    const bytes = new Uint8Array(buffer.slice(0));
    const view = new DataView(bytes.buffer);
    for (let p = 8; p + 12 <= bytes.length;) {
      const length = view.getUint32(p);
      const type = String.fromCharCode(bytes[p + 4], bytes[p + 5], bytes[p + 6], bytes[p + 7]);
      if (type === 'acTL') {
        view.setUint32(p + 12, 1);
        view.setUint32(p + 8 + length, crc32(bytes, p + 4, p + 8 + length));
        break;
      }
      if (type === 'IDAT' || type === 'IEND') break;
      p += 12 + length;
    }
    return new Blob([bytes], { type: 'image/png' });
  }
  const layerCache = new Map();
  function loadLayer(src) {
    if (!layerCache.has(src)) {
      layerCache.set(src, fetch(src).then(r => r.ok ? r.arrayBuffer() : Promise.reject(new Error('HTTP ' + r.status)))
        .then(buf => ({ loop: new Blob([buf], { type: 'image/png' }), once: playOnceCopy(buf) }))
        .catch(e => { layerCache.delete(src); throw e; }));
    }
    return layerCache.get(src);
  }

  // The art is only 450px wide, so on a profile it is drawn about twice its size. A browser stretches an <img> with a soft
  // bilinear filter; where it can (ImageDecoder and WebGL2), the profile draws the layers on a canvas instead: each frame is
  // upscaled with Catmull-Rom, then sharpened against the blur of its four nearest texels and clamped to their range, which
  // keeps edges crisp without halos. Textures stay premultiplied so the sharpening never brightens transparent fringes.
  const SHARP_VS = `#version 300 es
in vec2 p; out vec2 uv; uniform vec4 r;
void main(){ uv = p; gl_Position = vec4(r.xy + p * r.zw, 0.0, 1.0); }`;
  const SHARP_FS = `#version 300 es
precision highp float;
uniform sampler2D t; uniform vec2 ts; uniform float k; in vec2 uv; out vec4 o;
void main(){
  vec2 p = uv * ts, c = floor(p - 0.5) + 0.5, f = p - c;
  vec2 w0 = f * (-0.5 + f * (1.0 - 0.5 * f)), w1 = 1.0 + f * f * (-2.5 + 1.5 * f), w2 = f * (0.5 + f * (2.0 - 1.5 * f)), w3 = f * f * (-0.5 + 0.5 * f);
  vec2 w12 = w1 + w2, a = (c - 1.0) / ts, m = (c + w2 / w12) / ts, z = (c + 2.0) / ts;
  vec4 s = (texture(t, vec2(a.x, a.y)) * w0.x + texture(t, vec2(m.x, a.y)) * w12.x + texture(t, vec2(z.x, a.y)) * w3.x) * w0.y
         + (texture(t, vec2(a.x, m.y)) * w0.x + texture(t, m) * w12.x + texture(t, vec2(z.x, m.y)) * w3.x) * w12.y
         + (texture(t, vec2(a.x, z.y)) * w0.x + texture(t, vec2(m.x, z.y)) * w12.x + texture(t, vec2(z.x, z.y)) * w3.x) * w3.y;
  vec2 b = c / ts, d = 1.0 / ts;
  vec4 t00 = texture(t, b), t10 = texture(t, b + vec2(d.x, 0.0)), t01 = texture(t, b + vec2(0.0, d.y)), t11 = texture(t, b + d);
  vec4 lo = min(min(t00, t10), min(t01, t11)), hi = max(max(t00, t10), max(t01, t11));
  s = clamp(s + k * (s - (t00 + t10 + t01 + t11) * 0.25), lo, hi);
  o = vec4(min(s.rgb, vec3(s.a)), s.a);
}`;
  const sharpSupported = (() => {
    let ok;
    return () => ok ??= (() => {
      try { return 'ImageDecoder' in window && 'VideoFrame' in window && !!document.createElement('canvas').getContext('webgl2'); }
      catch { return false; }
    })();
  })();

  class SharpLayers {
    constructor(box, count) {
      this.canvas = h('canvas', { class: 'rz-fx-canvas' });
      box.append(this.canvas);
      const gl = this.gl = this.canvas.getContext('webgl2', { premultipliedAlpha: true, alpha: true, antialias: false });
      if (!gl) throw new Error('no webgl2');
      const shader = (type, src) => {
        const s = gl.createShader(type); gl.shaderSource(s, src); gl.compileShader(s);
        if (!gl.getShaderParameter(s, gl.COMPILE_STATUS)) throw new Error(gl.getShaderInfoLog(s));
        return s;
      };
      const prog = this.prog = gl.createProgram();
      gl.attachShader(prog, shader(gl.VERTEX_SHADER, SHARP_VS));
      gl.attachShader(prog, shader(gl.FRAGMENT_SHADER, SHARP_FS));
      gl.linkProgram(prog);
      if (!gl.getProgramParameter(prog, gl.LINK_STATUS)) throw new Error(gl.getProgramInfoLog(prog));
      gl.useProgram(prog);
      gl.bindBuffer(gl.ARRAY_BUFFER, gl.createBuffer());
      gl.bufferData(gl.ARRAY_BUFFER, new Float32Array([0, 0, 1, 0, 0, 1, 1, 1]), gl.STATIC_DRAW);
      const at = gl.getAttribLocation(prog, 'p');
      gl.enableVertexAttribArray(at);
      gl.vertexAttribPointer(at, 2, gl.FLOAT, false, 0, 0);
      this.u = { r: gl.getUniformLocation(prog, 'r'), ts: gl.getUniformLocation(prog, 'ts'), k: gl.getUniformLocation(prog, 'k') };
      gl.uniform1f(this.u.k, 0.6);
      gl.enable(gl.BLEND);
      gl.blendFunc(gl.ONE, gl.ONE_MINUS_SRC_ALPHA);
      gl.pixelStorei(gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL, true);
      this.layers = Array.from({ length: count }, () => ({ tex: null, w: 0, h: 0, on: false, token: 0, z: 100 }));
      this.ro = new ResizeObserver(() => this.draw());
      this.ro.observe(box);
      this.box = box;
    }
    async show(i, blob, z) {
      const L = this.layers[i], token = ++L.token;
      L.z = z;
      L.dec?.close?.();
      let dec;
      try {
        dec = L.dec = new ImageDecoder({ data: await blob.arrayBuffer(), type: 'image/png' });
        await dec.tracks.ready;
      } catch { return; }
      if (token !== L.token) return dec.close();
      const track = dec.tracks.selectedTrack, count = Math.max(1, track.frameCount), repeat = track.repetitionCount;
      let index = 0, plays = 0, due = performance.now();
      while (token === L.token) {
        let frame;
        try { frame = (await dec.decode({ frameIndex: index })).image; } catch { break; }
        if (token !== L.token) { frame.close(); break; }
        this.upload(L, frame);
        L.on = true;
        this.draw();
        due += (frame.duration || 100000) / 1000;
        frame.close();
        if (++index >= count) {
          if (repeat !== Infinity && ++plays > repeat) break;
          index = 0;
        }
        const wait = due - performance.now();
        if (wait < -250) due = performance.now();
        await new Promise(r => setTimeout(r, Math.max(0, wait)));
      }
    }
    upload(L, frame) {
      const gl = this.gl;
      if (!L.tex) {
        L.tex = gl.createTexture();
        gl.bindTexture(gl.TEXTURE_2D, L.tex);
        gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR);
        gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.LINEAR);
        gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE);
        gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);
      } else gl.bindTexture(gl.TEXTURE_2D, L.tex);
      gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, gl.RGBA, gl.UNSIGNED_BYTE, frame);
      L.w = frame.displayWidth; L.h = frame.displayHeight;
    }
    hide(i) {
      const L = this.layers[i];
      L.token++; L.on = false;
      L.dec?.close?.(); L.dec = null;
      this.draw();
    }
    draw() {
      if (this.queued) return;
      this.queued = requestAnimationFrame(() => {
        this.queued = 0;
        const gl = this.gl, dpr = Math.min(devicePixelRatio || 1, 2);
        const cw = this.box.clientWidth, ch = this.box.clientHeight;
        const w = Math.max(1, Math.round(cw * dpr)), hgt = Math.max(1, Math.round(ch * dpr));
        if (this.canvas.width !== w || this.canvas.height !== hgt) { this.canvas.width = w; this.canvas.height = hgt; }
        gl.viewport(0, 0, w, hgt);
        gl.clearColor(0, 0, 0, 0);
        gl.clear(gl.COLOR_BUFFER_BIT);
        for (const L of [...this.layers].filter(l => l.on && l.tex).sort((a, b) => a.z - b.z)) {
          // the art at the box's width, from the top (like the <img>s), in clip space with y pointing up
          const artH = cw * L.h / L.w;
          const sy = -2 * artH / Math.max(1, ch);
          gl.bindTexture(gl.TEXTURE_2D, L.tex);
          gl.uniform4f(this.u.r, -1, 1, 2, sy);
          gl.uniform2f(this.u.ts, L.w, L.h);
          gl.drawArrays(gl.TRIANGLE_STRIP, 0, 4);
        }
      });
    }
    destroy() {
      this.layers.forEach((_, i) => this.hide(i));
      cancelAnimationFrame(this.queued);
      this.ro.disconnect();
      this.gl.getExtension('WEBGL_lose_context')?.loseContext();
      this.canvas.remove();
    }
  }

  class EffectPlayer {
    constructor(host, effect, sharp = false) {
      this.effect = effect;
      this.box = h('div', { class: 'rz-fx', 'aria-hidden': 'true' });
      this.imgs = effect.layers.map(l => h('img', { alt: '', draggable: 'false', style: 'z-index:' + (l.zIndex || 100) }));
      if (sharp && sharpSupported()) {
        try { this.gpu = new SharpLayers(this.box, effect.layers.length); } catch { this.gpu?.destroy?.(); this.gpu = null; this.box.replaceChildren(); }
      }
      if (!this.gpu) this.box.append(...this.imgs);
      host.append(this.box);
      this.urls = new Map();
      this.timers = [];
      this.run = 0;
      this.introDone = false;
      this.visible = true;
      this.onVisibility = () => this.sync();
      document.addEventListener('visibilitychange', this.onVisibility);
      reducedMotion.addEventListener?.('change', this.onVisibility);
      this.io = new IntersectionObserver(es => { this.visible = es.some(e => e.isIntersecting); this.sync(); }, { threshold: 0 });
      this.io.observe(this.box);
      this.sync();
    }
    get wanted() { return this.visible && !document.hidden && !reducedMotion.matches && this.box.isConnected; }
    sync() { if (this.wanted && !this.playing) this.start(); else if (!this.wanted && this.playing) this.pause(); }
    // onShowing(bool) hears when the effect starts and stops showing (between plays some effects show nothing)
    showing(i, on) {
      (this.on ??= new Set())[on ? 'add' : 'delete'](i);
      const now = this.on.size > 0;
      if (now !== this.wasOn) { this.wasOn = now; this.onShowing?.(now); }
    }
    show(i, blob) {
      this.showing(i, true);
      if (this.gpu) return void this.gpu.show(i, blob, this.effect.layers[i].zIndex || 100);
      const img = this.imgs[i], old = this.urls.get(i);
      const url = URL.createObjectURL(blob);
      this.urls.set(i, url);
      img.src = url;
      img.style.visibility = 'visible';
      if (old) setTimeout(() => URL.revokeObjectURL(old), 1000);
    }
    hide(i) { this.showing(i, false); if (this.gpu) this.gpu.hide(i); else this.imgs[i].style.visibility = 'hidden'; }
    later(ms, fn, run) { this.timers.push(setTimeout(() => { if (run === this.run && this.playing) fn(); }, Math.max(0, ms))); }
    async start() {
      this.playing = true;
      const run = ++this.run;
      const resume = this.introDone;
      let bundles;
      try { bundles = await Promise.all(this.effect.layers.map(l => resume && !l.loop ? null : loadLayer(l.src))); }
      catch (e) { if (run === this.run) this.playing = false; return; }
      if (run !== this.run || !this.playing) return;
      this.introDone = true;
      this.effect.layers.forEach((l, i) => {
        const b = bundles[i];
        if (!b) return this.hide(i);
        if (!l.loop) {
          this.later(l.start, () => this.show(i, b.once), run);
          this.later(l.start + (l.duration || 4000) + 16, () => this.hide(i), run);
          return;
        }
        const first = resume ? 0 : l.start;
        if (l.loopDelay > 0 && l.duration > 0) {
          const cycle = () => {
            this.show(i, b.once);
            this.later(l.duration + 16, () => { this.hide(i); this.later(l.loopDelay, cycle, run); }, run);
          };
          this.later(first, cycle, run);
        } else this.later(first, () => this.show(i, b.loop), run);
      });
    }
    pause() {
      this.playing = false;
      this.run++;
      this.timers.forEach(clearTimeout);
      this.timers = [];
      this.imgs.forEach((_, i) => this.hide(i));
    }
    destroy() {
      this.pause();
      this.io.disconnect();
      document.removeEventListener('visibilitychange', this.onVisibility);
      reducedMotion.removeEventListener?.('change', this.onVisibility);
      this.gpu?.destroy();
      this.box.remove();
      this.urls.forEach(u => URL.revokeObjectURL(u));
    }
  }

  // ---------- on the site ----------
  // Placers run on every DOM change (the pages are React and redraw), so each one is idempotent.
  function watch(fn) {
    let queued = false;
    const run = () => { queued = false; fn(); };
    new MutationObserver(() => { if (!queued) { queued = true; requestAnimationFrame(run); } }).observe(document.documentElement, { childList: true, subtree: true });
    run();
  }

  // A nameplate behind `host`; the host's text turns white on dark art.
  function plateOn(host, np, cls, mode) {
    const current = host.querySelector(':scope > .rz-np, :scope > .rz-np-profile');
    if (!np) {
      if (current) current.remove();
      host.classList.remove('rz-np-host', 'rz-np-text-light', 'rz-np-text-dark', cls || '_');
      return;
    }
    host.classList.add('rz-np-host', 'rz-np-text-' + textOn(np));
    host.classList.remove('rz-np-text-' + (textOn(np) === 'light' ? 'dark' : 'light'));
    if (cls) host.classList.add(cls);
    if (current && current.dataset.id === np.id) return;
    if (current) current.remove();
    let el = makeNameplate(np, mode, host);
    if (cls === 'rz-np-profile-host') el = h('div', { class: 'rz-np-profile' }, el);
    el.dataset.id = np.id;
    host.prepend(el);
  }

  // The profile's RAP, as one more pill after "Following"; it opens the inventory.
  if (profileId) {
    fetch('/_h/ryzon/users/' + profileId + '/rap', { credentials: 'same-origin' }).then(r => r.ok ? r.json() : null).then(data => {
      if (!data) return;
      const label = data.rap.toLocaleString('en-US') + ' RAP';
      watch(() => {
        const header = document.getElementById('user-profile-header-bg');
        if (!header) return;
        const following = [...header.querySelectorAll('a, button')].find(e => /Following$/.test(e.textContent.trim()));
        if (!following || !following.parentElement || following.parentElement.querySelector('.rz-rap')) return;
        const pill = following.cloneNode(true);
        pill.classList.add('rz-rap');
        pill.classList.remove('opacity-[0.5]');
        pill.removeAttribute('aria-disabled');
        pill.setAttribute('href', '/users/' + profileId + '/inventory');
        const texts = document.createTreeWalker(pill, NodeFilter.SHOW_TEXT);
        const nodes = [];
        while (texts.nextNode()) if (texts.currentNode.nodeValue.trim()) nodes.push(texts.currentNode);
        nodes.forEach((node, i) => { node.nodeValue = i === 0 ? label : ''; });
        following.after(pill);
      });
    }).catch(() => {});
  }

  // The profile: frame on the header headshot, nameplate behind the name, effect over the top of the page.
  if (profileId) {
    wornBy(profileId).then(w => {
      if (!w.frame && !w.nameplate && !w.effect) return;
      let player = null;
      watch(() => {
        if (w.frame) wearFrame(document.querySelector('.user-profile-header-details-avatar-container'), w.frame);
        if (w.nameplate) {
          const name = document.getElementById('profile-header-title-container-name');
          const block = name && name.closest('.flex-col');
          if (block) plateOn(block, w.nameplate, 'rz-np-profile-host', 'once');
        }
        if (w.effect) {
          const host = document.querySelector('.profile-platform-container');
          const banner = document.querySelector('.profile-avatar-left') || document.getElementById('user-profile-header-bg');
          if (host && banner && (!player || !player.box.isConnected || player.box.parentElement !== host)) {
            if (player) player.destroy();
            if (getComputedStyle(host).position === 'static') host.style.position = 'relative';
            player = new EffectPlayer(host, w.effect, true);
          }
          // Over the whole profile, from the top of the banner down, like the card it covers on Discord: the art is drawn
          // at the profile's width and is about twice as tall as wide, so a box only as tall as the header would cut most
          // of it off. It ends where the art does (or at the end of the profile), fading out.
          if (player && banner) {
            const hostRect = host.getBoundingClientRect(), top = Math.max(0, banner.getBoundingClientRect().top - hostRect.top);
            const art = hostRect.width * 880 / 450;
            player.box.classList.add('rz-fx-profile');
            player.box.style.top = top + 'px';
            player.box.style.height = Math.max(0, Math.min(art, host.scrollHeight - top)) + 'px';
          }
        }
      });
    });
  }

  // The left rail's account row: your own frame and nameplate.
  if (me) {
    wornBy(me.id).then(w => {
      if (!w.frame && !w.nameplate) return;
      watch(() => placeRail(w));
    });
  }
  function placeRail(w) {
    const row = document.querySelector('li > a[href$="/users/profile"]:has(> .radius-circle)');
    if (!row) return;
    const avatar = row.querySelector(':scope > .radius-circle');
    // the avatar clips what is in it, so the frame sits beside it, over it
    let art = row.querySelector(':scope > .rz-frame-art');
    if (!w.frame) { if (art) art.remove(); }
    else {
      if (getComputedStyle(row).position === 'static') row.style.position = 'relative';
      if (!art) { art = h('img', { class: 'rz-frame-art rz-frame-rail', alt: '', draggable: 'false' }); row.append(art); }
      const src = reducedMotion.matches ? w.frame.stillUrl : w.frame.imageUrl;
      if (art.getAttribute('src') !== src) art.src = src;
      const size = avatar.offsetWidth;
      Object.assign(art.style, { left: avatar.offsetLeft + size / 2 + 'px', top: avatar.offsetTop + size / 2 + 'px', width: size * 1.2 + 'px', height: size * 1.2 + 'px' });
    }
    plateOn(row, w.nameplate, 'rz-np-rail', 'hover');
  }

  // ---------- Edit Profile: Roblox's "Profile frame" dialog holds all three ----------
  // The page is Roblox's own (EditUserProfile). Its frame row opens Roblox's frame dialog: header, headshot preview, a grid of
  // frames and Save / Cancel. The dialog keeps that shell; Roblox's empty grid is swapped for tabs (avatar frames, nameplates,
  // profile effects), a search box and a scrolling grid of Roblox's frame tiles, and the preview wears what you pick: the frame
  // round the headshot, the nameplate behind your name and the effect over the top. Save equips all three. The wording
  // (Profile decorations) comes from ChromeTrim.LangOverrides. Decorations are a Boost Plus perk: anyone can browse, members save.
  if (!/^\/users\/profile\/edit\/?$/i.test(location.pathname) || !me) return;

  const KINDS = {
    frames: { key: 'frame', label: 'Avatar Frames', none: 'No frame', search: 'Search avatar frames', noun: 'frames' },
    nameplates: { key: 'nameplate', label: 'Nameplates', none: 'No nameplate', search: 'Search nameplates', noun: 'nameplates' },
    effects: { key: 'effect', label: 'Profile Effects', none: 'No effect', search: 'Search profile effects', noun: 'profile effects' },
  };
  let counts = null, headshot, mine = null;
  const headshotReady = () => headshot || (headshot = getJSON('/_h/thumbnails/v1/users/avatar-headshot?userIds=' + me.id + '&size=150x150&format=Png&isCircular=false')
    .then(o => { const d = o.data && o.data[0]; return d && d.state === 'Completed' && d.imageUrl || null; }).catch(() => null));
  const mineReady = getJSON(API + '/me').then(o => (mine = o)).catch(() => ({ eligible: false, collectibles: { frame: null, nameplate: null, effect: null } }));

  // Your headshot in a circle (or a person glyph until it loads, or if it can't).
  function face(cls) {
    const img = h('img', { class: 'rz-dc-head-img', alt: '', draggable: 'false' });
    const el = h('div', { class: 'rz-dc-face' + (cls ? ' ' + cls : '') }, img);
    headshotReady().then(url => { if (url) img.src = url; });
    return el;
  }

  watch(() => {
    markRow();
    const body = document.querySelector('.profile-frame-dialog-body');
    if (body && !body.dataset.rzMounted) mineReady.then(() => { if (body.isConnected && !body.dataset.rzMounted) mount(body); });
  });

  // The page's frame row shows the frame you have on (Roblox shows its own frame there, or a "none" glyph).
  function markRow() {
    if (!mine) return;
    const row = [...document.querySelectorAll('button, [role=button]')].find(b => /Profile decorations|Profile frame/.test(b.textContent) && !b.closest('[role=dialog]'));
    if (!row) return;
    const glyph = row.querySelector('.icon-regular-circle-slash, [class*="circle-slash"]');
    let thumb = row.querySelector('.rz-pd-row-thumb');
    const frame = mine.collectibles.frame;
    if (!frame) { if (thumb) thumb.remove(); if (glyph) glyph.style.display = ''; return; }
    if (!thumb) {
      thumb = h('span', { class: 'rz-pd-row-thumb' }, h('img', { alt: '', draggable: 'false' }));
      if (glyph) glyph.after(thumb); else (row.querySelector('.icon-regular-chevron-large-right, [class*="chevron"]') || row).before(thumb);
    }
    if (glyph) glyph.style.display = 'none';
    const img = thumb.firstChild;
    if (img.getAttribute('src') !== frame.stillUrl) img.src = frame.stillUrl;
  }

  function mount(body) {
    body.dataset.rzMounted = '1';
    const dialog = body.closest('[role=dialog]');
    const top = body.firstElementChild;
    const preview = top && top.querySelector(':scope > .flex.justify-center');
    const circle = preview && preview.firstElementChild;
    const robloxGrid = body.querySelector('.profile-frame-grid');
    const buttons = dialog && dialog.querySelectorAll(':scope > div:last-child > button');
    if (!dialog || !circle || !robloxGrid || !buttons || buttons.length < 2) return;
    const saveBtn = buttons[0], cancelBtn = buttons[buttons.length - 1];
    const eligible = !!mine.eligible;
    const worn = mine.collectibles;
    const draft = { ...worn };
    let tab = 'frames', saving = false, player = null;

    // React owns these elements and rewrites their class names when it redraws, so they are marked with attributes instead
    dialog.setAttribute('data-rz-pd', '');
    robloxGrid.setAttribute('data-rz-hidden', '');

    // the preview: Roblox's framed headshot, your name (on your nameplate) under it, the effect over the top of the dialog
    circle.style.overflow = 'visible';
    preview.setAttribute('data-rz-pd-preview', '');
    const nameRow = h('div', { class: 'rz-pd-name text-label-large content-emphasis' }, h('span', { text: me.name }));
    preview.after(nameRow);
    // the effect plays behind the top of the dialog, like the card it covers on Discord, fading out above the tabs; while one
    // plays, the heading and your name turn white so they read on its art
    const fxHost = h('div', { class: 'rz-pd-fx-host', 'aria-hidden': 'true' });
    dialog.prepend(fxHost);
    // The round button under your name hides the bottom half (tabs and grid fade away and the effect grows to fill the
    // dialog) so the whole effect shows, and brings it back.
    let peeking = false;
    const peek = h('button', { type: 'button', class: 'rz-pd-peek flex stroke-none cursor-pointer relative clip group/interactable focus-visible:outline-focus bg-surface-100 content-emphasis padding-xsmall radius-circle',
      'aria-label': 'Show the whole effect', 'aria-pressed': 'false', title: 'Show the whole effect', onclick: () => setPeek(!peeking) },
      h('div', { 'aria-hidden': 'true', class: 'absolute inset-[0] transition-colors group-hover/interactable:bg-[var(--color-state-hover)] group-active/interactable:bg-[var(--color-state-press)]' }),
      icon('chevron-large-down'));
    saveBtn.parentElement.before(peek);
    const fit = () => {
      const d = dialog.getBoundingClientRect(), under = nameRow.getBoundingClientRect().bottom - d.top;
      fxHost.style.height = (peeking ? saveBtn.parentElement.getBoundingClientRect().top - d.top + 8 : Math.max(0, under + 28)) + 'px';
      peek.style.top = (under + 2) + 'px';
    };
    function setPeek(on) {
      peeking = on && !!player;
      dialog.toggleAttribute('data-rz-peek', peeking);
      peek.setAttribute('aria-pressed', String(peeking));
      peek.setAttribute('aria-label', peeking ? 'Show decorations' : 'Show the whole effect');
      peek.title = peek.getAttribute('aria-label');
      section.inert = peeking;
      fit();
      // play it from the start, intro included
      if (peeking && player) { player.pause(); player.introDone = false; player.sync(); }
    }
    const fitter = new ResizeObserver(fit);
    fitter.observe(dialog);

    // Boost Plus: Roblox's unlock banner when you don't have Plus at all, ours when you have Plus but not Boost Plus
    const robloxPlus = (document.querySelector('[data-membership]') || {}).dataset?.membership === 'blackbird';
    if (!eligible && robloxPlus) {
      top.append(h('a', { class: 'rz-pd-upsell radius-medium bg-shift-100 content-emphasis', href: '/plus' },
        h('img', { src: '/brand/boost-plus.png', alt: '' }), h('span', { class: 'text-label-medium', text: 'Profile decorations are a Boost Plus perk' }),
        h('span', { class: 'rz-pd-upsell-cta text-label-medium', text: 'Get Boost Plus' })));
    }

    // tabs: Roblox's Foundation Tabs (Large, Contained, Fill): triggers with a muted underline, the picked one marked by a
    // contrast bar that slides under it
    const tabButtons = {};
    const indicator = h('div', { class: 'absolute bottom-[0px] bg-system-contrast transition-all duration-200 ease-standard-out rz-pd-tab-bar', style: 'height:var(--stroke-thick);z-index:1;opacity:0' });
    const tabList = h('div', { role: 'tablist', 'aria-label': 'Decoration type', 'aria-orientation': 'horizontal', class: 'flex items-stretch bg-none border-0 stroke-none' },
      Object.entries(KINDS).map(([id, k]) => (tabButtons[id] = h('button', {
        type: 'button', role: 'tab', id: 'rz-pd-tab-' + id, 'aria-controls': 'rz-pd-panel-' + id, 'aria-selected': String(id === tab), tabindex: id === tab ? '0' : '-1',
        'data-state': id === tab ? 'active' : 'inactive', onclick: () => selectTab(id),
        style: 'border-bottom:var(--stroke-thick) solid var(--color-stroke-muted);border-top:none;border-left:none;border-right:none',
        class: 'rz-pd-tab relative flex items-center justify-center cursor-pointer bg-none shrink-0 relative clip group/interactable focus-visible:outline-focus disabled:outline-none text-label-medium height-1200 grow-1 padding-x-large padding-top-xlarge padding-bottom-xlarge',
      }, h('div', { 'aria-hidden': 'true', 'data-testid': 'foundation-web-state-layer', class: 'absolute inset-[0] transition-colors group-hover/interactable:bg-[var(--color-state-hover)] group-active/interactable:bg-[var(--color-state-press)] group-disabled/interactable:bg-none' }),
        h('div', { class: 'flex items-center justify-center height-600 relative gap-xsmall' }, h('span', { text: k.label }), h('span', { class: 'rz-pd-count content-muted' }))))));
    const tabs = h('div', { class: 'foundation-web-tabs flex flex-col rz-pd-tabs' },
      h('div', { class: 'relative scroll-x', style: 'scrollbar-width:none;-ms-overflow-style:none' }, tabList, indicator));
    const moveBar = () => {
      const b = tabButtons[tab];
      if (!b || !b.offsetWidth) return;
      indicator.style.cssText += ';width:' + b.offsetWidth + 'px;left:' + b.offsetLeft + 'px;opacity:1';
    };
    new ResizeObserver(moveBar).observe(tabList);
    tabList.addEventListener('keydown', e => {
      const ids = Object.keys(KINDS), i = ids.indexOf(tab);
      const next = e.key === 'ArrowRight' ? ids[(i + 1) % ids.length] : e.key === 'ArrowLeft' ? ids[(i + ids.length - 1) % ids.length] : null;
      if (next) { e.preventDefault(); selectTab(next); tabButtons[next].focus(); }
    });
    const panels = {};
    const section = h('div', { class: 'rz-pd-picker gap-medium flex flex-col' }, tabs);
    for (const id of Object.keys(KINDS)) { panels[id] = makePanel(id); section.append(panels[id].el); }
    const status = h('div', { class: 'rz-pd-status text-body-medium content-default', role: 'status', 'aria-live': 'polite' });
    robloxGrid.after(section);
    saveBtn.parentElement.append(status);

    (counts ? Promise.resolve(counts) : getJSON(API).then(c => (counts = c))).then(c => {
      for (const id of Object.keys(KINDS)) tabButtons[id].querySelector('.rz-pd-count').textContent = fmt(c[id]);
    }).catch(() => { });

    // Save is ours (capture, before React's handler, which would save a Roblox frame); Cancel and the close button stay Roblox's
    // Without Plus, Roblox's dialog shows Subscribe there instead, and it stays Roblox's (it leads to the Plus page)
    const ours = eligible || robloxPlus;
    if (ours) saveBtn.addEventListener('click', e => { e.preventDefault(); e.stopImmediatePropagation(); save(); }, true);
    const cleanup = new MutationObserver(() => { if (!dialog.isConnected) { cleanup.disconnect(); teardown(); } });
    cleanup.observe(document.body, { childList: true, subtree: true });

    selectTab(tab);
    refresh();

    function teardown() {
      fitter.disconnect();
      if (player) player.destroy();
      Object.values(panels).forEach(p => p.destroy());
    }

    function selectTab(id) {
      tab = id;
      for (const [k, b] of Object.entries(tabButtons)) {
        const on = k === id;
        b.setAttribute('aria-selected', String(on)); b.tabIndex = on ? 0 : -1;
        b.dataset.state = on ? 'active' : 'inactive';
      }
      moveBar();
      for (const [k, p] of Object.entries(panels)) p.show(k === id);
      panels[id].activate();
    }

    function changes() { return Object.values(KINDS).filter(k => !same(draft[k.key], worn[k.key])).length; }

    function refresh() {
      wearFrame(circle, draft.frame);
      const np = draft.nameplate, plate = nameRow.querySelector(':scope > .rz-np');
      if (!np) { if (plate) plate.remove(); nameRow.classList.remove('rz-pd-has-np'); }
      else if (!plate || plate.dataset.id !== np.id) {
        if (plate) plate.remove();
        const el = makeNameplate(np, 'loop');
        el.dataset.id = np.id;
        nameRow.prepend(el);
      }
      if (np) { nameRow.classList.add('rz-pd-has-np'); }
      if (!same(player && player.effect, draft.effect)) {
        if (player) player.destroy();
        player = draft.effect ? new EffectPlayer(fxHost, draft.effect, true) : null;
        dialog.removeAttribute('data-rz-fx-on');
        if (player) {
          player.box.classList.add('rz-pd-fx');
          player.onShowing = on => dialog.toggleAttribute('data-rz-fx-on', on);
        }
        dialog.toggleAttribute('data-rz-fx', !!player);
        if (!player && peeking) setPeek(false);
        fit();
      }
      const n = changes();
      if (!status.classList.contains('rz-pd-error')) status.textContent = !eligible && n ? 'Boost Plus members can save decorations' : '';
      if (ours) {
        saveBtn.toggleAttribute('data-rz-off', saving || n === 0);
        saveBtn.setAttribute('aria-disabled', String(saving || n === 0));
      }
      for (const p of Object.values(panels)) p.mark();
    }

    async function save() {
      if (saving || changes() === 0) return;
      if (!eligible) { location.assign('/plus'); return; }
      const body = {};
      for (const k of Object.values(KINDS)) if (!same(draft[k.key], worn[k.key])) body[k.key] = draft[k.key] ? draft[k.key].id : null;
      saving = true;
      status.classList.remove('rz-pd-error');
      status.textContent = 'Saving…';
      refresh();
      try {
        const now = await postJSON(API + '/equip', body);
        mine = { ...mine, collectibles: now };
        wornCache.set(me.id, Promise.resolve(now));
        saving = false;
        cancelBtn.click();
        markRow();
        document.querySelectorAll('li > a[href$="/users/profile"]').forEach(() => placeRail(now));
        toast('Profile decorations saved');
      } catch (e) {
        saving = false;
        status.classList.add('rz-pd-error');
        status.textContent = e.message || 'Couldn’t save. Try again.';
        refresh();
      }
    }

    // One tab: its search and its grid of Roblox frame tiles, loaded a page at a time as you scroll.
    function makePanel(kind) {
      const k = KINDS[kind];
      const q = { keyword: '', animated: false, palette: '' };
      let items = [], cursor = '0', done = false, loading = false, seq = 0, started = false, failed = false, total = null;
      const search = h('input', { type: 'search', class: 'text-body-medium content-emphasis', placeholder: k.search, 'aria-label': k.search, maxlength: '60', autocomplete: 'off', spellcheck: 'false' });
      const filters = h('div', { class: 'rz-pd-filters gap-small flex items-center' },
        h('label', { class: 'rz-pd-search radius-medium bg-shift-100 flex items-center gap-small' }, h('span', { 'aria-hidden': 'true', class: 'icon icon-regular-magnifying-glass size-[var(--icon-size-small)]' }), search));
      let timer;
      const onSearch = now => {
        clearTimeout(timer);
        timer = setTimeout(() => { const v = search.value.trim(); if (v !== q.keyword) { q.keyword = v; reload(); } }, now === true ? 0 : 250);
      };
      search.addEventListener('input', onSearch);
      search.addEventListener('keydown', e => { if (e.key === 'Escape' && search.value) { e.stopPropagation(); e.preventDefault(); search.value = ''; onSearch(true); } });
      const chip = (label, pressed, onclick) => {
        const b = h('button', { type: 'button', class: 'rz-pd-chip radius-circle text-label-small', 'aria-pressed': String(pressed), text: label });
        b.addEventListener('click', () => onclick(b));
        return b;
      };
      if (kind === 'frames') filters.append(chip('Animated', false, b => { q.animated = !q.animated; b.setAttribute('aria-pressed', String(q.animated)); reload(); }));
      if (kind === 'nameplates') {
        const sw = (value, label, color) => h('button', {
          type: 'button', class: 'rz-dc-swatch' + (value ? '' : ' rz-dc-swatch-all'), style: color ? '--sw:' + color : null,
          'aria-pressed': String(value === q.palette), 'aria-label': label, title: label, 'data-value': value,
          onclick: () => { q.palette = value; swatches.querySelectorAll('.rz-dc-swatch').forEach(b => b.setAttribute('aria-pressed', String(b.dataset.value === value))); reload(); },
        });
        const swatches = h('div', { class: 'rz-dc-swatches', role: 'group', 'aria-label': 'Color' }, sw('', 'All colors'), PALETTES.map(([v, l, c]) => sw(v, l, c)));
        filters.append(swatches);
      }

      const results = h('p', { class: 'rz-pd-results text-body-small content-default', 'aria-live': 'polite' });
      const grid = h('div', { class: 'rz-pd-grid', 'data-kind': kind, role: 'radiogroup', 'aria-label': k.label });
      const state = h('div', { class: 'rz-pd-state text-body-medium content-default', hidden: true });
      const sentinel = h('div', { class: 'rz-pd-sentinel' });
      const scroll = h('div', { class: 'rz-pd-scroll' }, grid, state, sentinel);
      const el = h('section', { class: 'rz-pd-panel gap-small flex flex-col', id: 'rz-pd-panel-' + kind, role: 'tabpanel', 'aria-labelledby': 'rz-pd-tab-' + kind }, filters, results, scroll);
      const io = new IntersectionObserver(es => { if (es.some(e => e.isIntersecting)) load(); }, { root: scroll, rootMargin: '400px 0px' });
      io.observe(sentinel);

      // Roblox's frame tile: a square on the surface colour (ringed and raised when picked) over the item's name in bold
      function robloxTile(id, name, art, wearing) {
        const box = h('div', { class: 'rz-pd-tile-art radius-medium flex items-center justify-center bg-surface-200' }, art,
          wearing ? h('span', { class: 'rz-pd-wearing text-label-small', text: 'Wearing' }) : null);
        return h('button', { type: 'button', role: 'radio', class: 'rz-pd-tile gap-small flex flex-col', 'data-id': id, 'aria-checked': 'false', 'aria-label': name, title: name,
          onclick: () => pick(id ? items.find(i => String(i.id) === id) : null) },
          box, h('span', { class: 'rz-pd-tile-name text-body-large content-emphasis', text: name }));
      }

      function noneTile() {
        return robloxTile('', 'None', h('span', { 'aria-hidden': 'true', class: 'icon icon-regular-circle-slash size-[var(--icon-size-xlarge)] content-default' }), !worn[k.key]);
      }

      function tile(item) {
        let art;
        if (kind === 'frames') {
          art = face('rz-framed');
          const still = h('img', { class: 'rz-frame-art', alt: '', loading: 'lazy', decoding: 'async', draggable: 'false', src: item.stillUrl });
          art.append(still);
          if (item.animated) {
            const t = () => art.closest('.rz-pd-tile');
            queueMicrotask(() => {
              const el = t(); if (!el) return;
              el.addEventListener('mouseenter', () => { if (!reducedMotion.matches) still.src = item.imageUrl; });
              el.addEventListener('mouseleave', () => { still.src = item.stillUrl; });
            });
          }
        } else if (kind === 'nameplates') {
          art = h('div', { class: 'rz-pd-np-art' });
          art.append(makeNameplate(item, 'hover', art), h('span', { class: 'rz-pd-np-name', text: me.name }));
        } else {
          art = h('img', { class: 'rz-pd-fx-thumb', alt: '', loading: 'lazy', decoding: 'async', draggable: 'false', src: item.thumbUrl });
        }
        return robloxTile(String(item.id), item.name, art, same(item, worn[k.key]));
      }

      function pick(item) { draft[k.key] = item; status.classList.remove('rz-pd-error'); refresh(); }

      function mark() {
        const id = draft[k.key] ? String(draft[k.key].id) : '';
        grid.querySelectorAll(':scope > .rz-pd-tile').forEach(t => {
          const on = t.dataset.id === id;
          t.setAttribute('aria-checked', String(on));
          const art = t.firstElementChild;
          art.classList.toggle('bg-surface-300', on); art.classList.toggle('content-emphasis', on); art.classList.toggle('bg-surface-200', !on);
        });
      }

      function skeletons(n) {
        return Array.from({ length: n }, () => h('div', { class: 'rz-pd-tile rz-pd-skel gap-small flex flex-col', 'aria-hidden': 'true' },
          h('div', { class: 'rz-pd-tile-art radius-medium bg-shift-100' }), h('span', { class: 'rz-pd-skel-line radius-small bg-shift-100' })));
      }

      function showState(title, text, retry) {
        state.hidden = false;
        state.replaceChildren(h('b', { class: 'content-emphasis', text: title }), h('span', { text }),
          retry ? h('button', { type: 'button', class: 'rz-pd-chip radius-circle text-label-small', text: 'Try again', onclick: retry }) : null);
      }

      function reload() {
        seq++; items = []; cursor = '0'; done = false; loading = false; failed = false; total = null;
        grid.replaceChildren(); state.hidden = true; results.textContent = '';
        scroll.scrollTop = 0;
        load();
      }

      async function load() {
        if (loading || done || failed || !started) return;
        loading = true;
        const mineSeq = seq;
        const params = new URLSearchParams({ cursor, limit: '48' });
        if (q.keyword) params.set('keyword', q.keyword);
        if (kind === 'frames' && q.animated) params.set('animated', 'true');
        if (kind === 'nameplates' && q.palette) params.set('palette', q.palette);
        const filtered = !!(q.keyword || q.animated || q.palette);
        const skel = skeletons(items.length ? 4 : 8);
        grid.append(...skel);
        try {
          const o = await getJSON(API + '/' + kind + '?' + params);
          if (mineSeq !== seq) return;
          skel.forEach(s => s.remove());
          if (!items.length && !filtered) grid.append(noneTile());
          items.push(...o.data);
          grid.append(...o.data.map(tile));
          total = o.total;
          cursor = o.nextCursor; done = !o.nextCursor;
          results.textContent = filtered ? (total ? fmt(total) + (total === 1 ? ' result' : ' results') : '') : fmt(total) + ' ' + k.noun;
          if (!items.length) showState('No ' + k.noun + ' found', filtered ? 'Try another search.' : 'Check back soon.');
          mark();
        } catch (e) {
          if (mineSeq !== seq) return;
          skel.forEach(s => s.remove());
          failed = true;
          showState('Couldn’t load ' + k.noun, 'Check your connection and try again.', () => { failed = false; state.hidden = true; load(); });
        } finally {
          if (mineSeq === seq) {
            loading = false;
            if (!done && !failed && !el.hidden && sentinel.getBoundingClientRect().top < scroll.getBoundingClientRect().bottom + 400) load();
          }
        }
      }

      return {
        el, mark,
        show(on) { el.hidden = !on; },
        activate() { if (!started) { started = true; load(); } else mark(); },
        destroy() { io.disconnect(); clearTimeout(timer); },
      };
    }
  }

  function toast(text) {
    document.querySelectorAll('.rz-dc-toast').forEach(t => t.remove());
    const t = h('div', { class: 'rz-dc-toast', role: 'status' }, icon('circle-check'), text);
    document.body.append(t);
    setTimeout(() => t.remove(), 2600);
  }
})();
