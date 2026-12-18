// Profile › Edit Profile: clicking the profile picture opens the donator profile-picture editor (ProfilePicturesController).
// The original file is uploaded with the crop square in source pixels; the server crops, resizes and re-encodes it.
// The image is shown with a CSS transform (so GIFs keep playing); nothing is drawn to a canvas.
(() => {
  const SEL = '#edit-user-profile-web-app .justify-center.padding-bottom-xlarge > .radius-circle';
  const API = '/_h/ryzon/profile-picture';
  const userId = (document.querySelector('meta[name="user-data"]') || {}).dataset?.userid;
  let csrf = (document.querySelector('meta[name="csrf-token"]') || {}).dataset?.token || '';
  const esc = s => String(s).replace(/[&<>"']/g, c => '&#' + c.charCodeAt(0) + ';');
  const mb = n => Math.round(n / 1048576) + ' MB';

  // The picture is React's: only attributes are touched, never its children.
  new MutationObserver(mark).observe(document.documentElement, { childList: true, subtree: true });
  function mark() {
    const el = document.querySelector(SEL);
    if (!el || el.hasAttribute('data-rz-pfp')) return;
    el.setAttribute('data-rz-pfp', ''); el.tabIndex = 0; el.setAttribute('role', 'button'); el.setAttribute('aria-label', 'Change profile picture');
  }
  mark();
  document.addEventListener('click', e => { if (e.target.closest && e.target.closest(SEL)) { e.preventDefault(); open(); } });
  document.addEventListener('keydown', e => { if ((e.key === 'Enter' || e.key === ' ') && e.target.matches && e.target.matches(SEL)) { e.preventDefault(); open(); } });

  function setPagePicture(url) { const img = document.querySelector(SEL + ' img'); if (img && url) img.src = url; }

  async function call(method, body, onProgress) {
    for (let attempt = 0; attempt < 2; attempt++) {
      const r = await new Promise((resolve, reject) => {
        const x = new XMLHttpRequest();
        x.open(method, API); x.withCredentials = true; x.setRequestHeader('x-csrf-token', csrf);
        if (onProgress) x.upload.onprogress = e => e.lengthComputable && onProgress(e.loaded / e.total);
        x.onload = () => resolve(x); x.onerror = () => reject(new Error("Couldn't reach Ryzon. Check your connection and try again."));
        x.send(body || null);
      });
      if (r.status === 403 && r.getResponseHeader('x-csrf-token') && attempt === 0) { csrf = r.getResponseHeader('x-csrf-token'); continue; }
      let json = null; try { json = JSON.parse(r.responseText); } catch { }
      if (r.status >= 200 && r.status < 300) return json;
      throw new Error(json?.errors?.[0]?.message || (r.status === 413 ? 'The file is too large.' : r.status === 429 ? 'Too many requests. Try again in a moment.' : 'Something went wrong (' + r.status + '). Try again.'));
    }
  }

  let modal = null;
  function close() { if (!modal) return; modal.cleanup(); modal.el.remove(); modal.opener?.focus?.(); modal = null; }

  async function open() {
    if (modal) return;
    const el = document.createElement('div');
    el.className = 'rz-pfp-backdrop';
    el.innerHTML = '<div class="rz-pfp" role="dialog" aria-modal="true" aria-labelledby="rz-pfp-title"><div class="rz-pfp-head"><div><h2 id="rz-pfp-title">Profile picture</h2><p class="rz-pfp-sub">Loading…</p></div>' +
      '<button type="button" class="rz-pfp-x" aria-label="Close">×</button></div><div class="rz-pfp-main"></div></div>';
    document.body.appendChild(el);
    const onKey = e => { if (e.key === 'Escape') close(); };
    document.addEventListener('keydown', onKey);
    modal = { el, opener: document.activeElement, cleanup: () => document.removeEventListener('keydown', onKey) };
    el.addEventListener('mousedown', e => { if (e.target === el) close(); });
    el.querySelector('.rz-pfp-x').onclick = close;
    el.querySelector('.rz-pfp-x').focus();
    const main = el.querySelector('.rz-pfp-main'), sub = el.querySelector('.rz-pfp-sub');
    let state;
    try { state = await call('GET'); }
    catch (err) {
      sub.textContent = "Couldn't load your profile picture settings.";
      main.innerHTML = '<div class="rz-pfp-err" role="alert">' + esc(err.message) + '</div><div class="rz-pfp-actions"><button type="button" class="rz-pfp-btn rz-primary">Try again</button></div>';
      main.querySelector('button').onclick = () => { close(); open(); };
      return;
    }
    if (!modal || modal.el !== el) return;
    (state.eligible ? editor : upsell)(main, sub, state);
  }

  function removeButton(state) {
    return state.current ? '<button type="button" class="rz-pfp-btn rz-danger rz-left rz-pfp-remove">Use my avatar instead</button>' : '';
  }

  async function removeCustom(btn, errBox) {
    btn.disabled = true; errBox.hidden = true;
    try {
      await call('DELETE');
      const r = await fetch('/_h/thumbnails/v1/users/avatar-headshot?userIds=' + encodeURIComponent(userId) + '&size=150x150&format=Png', { credentials: 'include' }).then(r => r.json()).catch(() => null);
      setPagePicture(r?.data?.[0]?.imageUrl);
      close();
    } catch (err) { errBox.textContent = err.message; errBox.hidden = false; btn.disabled = false; }
  }

  function upsell(main, sub, state) {
    sub.textContent = 'Custom profile pictures are a donator perk.';
    main.innerHTML = '<p>Donators can replace their avatar headshot with their own picture, everywhere on Ryzon.</p>' +
      '<ul class="rz-pfp-tiers"><li><b>$10 or more</b> · upload a JPG or PNG picture</li><li><b>$20 or more</b> · also animated GIFs (up to 25 MB)</li></ul>' +
      (state.current ? '<p style="margin-top:12px">Your custom picture is hidden because your donations no longer cover this perk. You can remove it to use your avatar.</p>' : '') +
      '<div class="rz-pfp-err" role="alert" hidden></div><div class="rz-pfp-actions">' + removeButton(state) + '<button type="button" class="rz-pfp-btn rz-primary rz-pfp-close">Got it</button></div>';
    main.querySelector('.rz-pfp-close').onclick = close;
    main.querySelector('.rz-pfp-remove')?.addEventListener('click', e => removeCustom(e.currentTarget, main.querySelector('.rz-pfp-err')));
  }

  function editor(main, sub, state) {
    const types = state.gif ? ['image/png', 'image/jpeg', 'image/gif'] : ['image/png', 'image/jpeg'];
    const L = state.limits;
    sub.textContent = 'JPG or PNG up to ' + mb(L.staticBytes) + ' and ' + L.maxSide + '×' + L.maxSide + ' px' + (state.gif
      ? ', or an animated GIF up to ' + mb(L.gifBytes) + ' (at most ' + L.gifMaxSide + '×' + L.gifMaxSide + ' px, fewer than ' + L.gifFrames + ' frames, ' + Math.round(L.gifPixels / 1e6) + ' million pixels across all frames).'
      : '. Animated GIFs unlock at $20 in donations.');
    main.innerHTML =
      '<div class="rz-pfp-body"><div class="rz-pfp-stage" data-mode="empty" tabindex="0" aria-label="Crop area. Drag to move, arrow keys to move, plus and minus to zoom.">' +
      '<div class="rz-pfp-empty"><p>Drop an image here or</p><button type="button" class="rz-pfp-btn rz-primary rz-pfp-pick">Choose image</button></div>' +
      '<img alt="" hidden><div class="rz-pfp-ring" hidden></div><div class="rz-pfp-handle" hidden aria-hidden="true"></div></div>' +
      '<div class="rz-pfp-side"><div class="rz-pfp-label">Preview</div><div class="rz-pfp-preview">' + (state.current ? '<img alt="Current profile picture" src="' + esc(state.current.url) + '" style="width:100%;height:100%">' : '') + '</div>' +
      '<label class="rz-pfp-zoom" title="Zoom"><span aria-hidden="true">−</span><input type="range" min="0" max="1000" value="0" aria-label="Zoom" disabled><span aria-hidden="true">+</span></label>' +
      '<button type="button" class="rz-pfp-btn rz-pfp-pick">Choose another image</button><button type="button" class="rz-pfp-btn rz-pfp-reset" disabled>Reset</button>' +
      '<p class="rz-pfp-hint">Drag to reposition, scroll or pinch to zoom, drag the round handle to resize the crop.</p></div></div>' +
      '<div class="rz-pfp-bar" hidden><div></div></div><div class="rz-pfp-err" role="alert" hidden></div>' +
      '<div class="rz-pfp-actions">' + removeButton(state) + '<button type="button" class="rz-pfp-btn rz-pfp-cancel">Cancel</button><button type="button" class="rz-pfp-btn rz-primary rz-pfp-save" disabled>Save</button></div>' +
      '<input type="file" hidden accept="' + types.join(',') + '">';
    const $ = s => main.querySelector(s);
    const stage = $('.rz-pfp-stage'), img = stage.querySelector('img'), ring = $('.rz-pfp-ring'), handle = $('.rz-pfp-handle');
    const preview = $('.rz-pfp-preview'), zoom = $('.rz-pfp-zoom input'), input = $('input[type=file]'), errBox = $('.rz-pfp-err');
    const save = $('.rz-pfp-save'), reset = $('.rz-pfp-reset'), bar = $('.rz-pfp-bar'), barFill = bar.firstChild;
    let file = null, url = null, W = 0, H = 0, S = 300, d = 0, s = 1, tx = 0, ty = 0, pimg = null, busy = false;
    const pointers = new Map();
    let gesture = null;

    const err = msg => { errBox.textContent = msg; errBox.hidden = !msg; };
    main.querySelectorAll('.rz-pfp-pick').forEach(b => b.onclick = () => !busy && input.click());
    $('.rz-pfp-cancel').onclick = close;
    main.querySelector('.rz-pfp-remove')?.addEventListener('click', e => removeCustom(e.currentTarget, errBox));
    input.onchange = () => input.files[0] && load(input.files[0]);
    stage.addEventListener('dragover', e => { e.preventDefault(); stage.classList.add('rz-drop'); });
    stage.addEventListener('dragleave', () => stage.classList.remove('rz-drop'));
    stage.addEventListener('drop', e => { e.preventDefault(); stage.classList.remove('rz-drop'); if (!busy && e.dataTransfer.files[0]) load(e.dataTransfer.files[0]); });
    modal.cleanup = (prev => () => { prev(); if (url) URL.revokeObjectURL(url); })(modal.cleanup);

    function load(f) {
      err('');
      const gif = f.type === 'image/gif' || /\.gif$/i.test(f.name);
      if (!types.includes(f.type) && !/\.(png|jpe?g|gif)$/i.test(f.name)) return err('Choose a JPG' + (state.gif ? ', PNG or GIF' : ' or PNG') + ' image.');
      if (gif && !state.gif) return err('Animated GIFs are a $20+ donator perk. Choose a JPG or PNG.');
      if (f.size > (gif ? state.limits.gifBytes : state.limits.staticBytes)) return err((gif ? 'GIFs' : 'JPG and PNG images') + ' can be at most ' + mb(gif ? state.limits.gifBytes : state.limits.staticBytes) + '.');
      const next = URL.createObjectURL(f), probe = new Image();
      probe.onload = () => {
        if (url) URL.revokeObjectURL(url);
        file = f; url = next; W = probe.naturalWidth; H = probe.naturalHeight;
        img.src = url; img.style.width = W + 'px'; img.style.height = H + 'px'; img.hidden = ring.hidden = handle.hidden = false;
        stage.querySelector('.rz-pfp-empty').hidden = true; stage.dataset.mode = 'edit';
        preview.innerHTML = ''; pimg = new Image(); pimg.alt = 'Preview'; pimg.src = url; pimg.style.width = W + 'px'; pimg.style.height = H + 'px'; preview.appendChild(pimg);
        zoom.disabled = reset.disabled = save.disabled = false;
        fit();
      };
      probe.onerror = () => { URL.revokeObjectURL(next); err("That file isn't an image this browser can open."); };
      probe.src = next;
    }

    const minS = () => d / Math.min(W, H), maxS = () => Math.max(minS() * 10, minS());
    function fit() { S = stage.clientWidth; d = Math.round(S * 0.8); s = minS(); tx = (S - W * s) / 2; ty = (S - H * s) / 2; draw(); }
    function clamp() {
      d = Math.min(Math.max(d, Math.min(64, S - 16)), S - 16);
      s = Math.min(Math.max(s, minS()), maxS());
      const c = (S - d) / 2;
      tx = Math.min(Math.max(tx, c + d - W * s), c); ty = Math.min(Math.max(ty, c + d - H * s), c);
    }
    function draw() {
      clamp();
      const c = (S - d) / 2, k = 112 / d;
      img.style.transform = 'translate(' + tx + 'px,' + ty + 'px) scale(' + s + ')';
      Object.assign(ring.style, { left: c + 'px', top: c + 'px', width: d + 'px', height: d + 'px' });
      const h = S / 2 + d / 2 * Math.SQRT1_2;
      Object.assign(handle.style, { left: h + 'px', top: h + 'px' });
      if (pimg) pimg.style.transform = 'translate(' + (tx - c) * k + 'px,' + (ty - c) * k + 'px) scale(' + s * k + ')';
      zoom.value = Math.round(1000 * Math.log(s / minS()) / Math.log(maxS() / minS() || 10));
    }
    function zoomAt(next, px, py) {
      const old = s; s = Math.min(Math.max(next, minS()), maxS());
      tx = px - (px - tx) * s / old; ty = py - (py - ty) * s / old; draw();
    }
    const local = e => { const r = stage.getBoundingClientRect(); return [(e.clientX - r.left) * S / r.width, (e.clientY - r.top) * S / r.height]; };

    zoom.oninput = () => zoomAt(minS() * Math.pow(maxS() / minS(), zoom.value / 1000), S / 2, S / 2);
    reset.onclick = () => file && fit();
    stage.addEventListener('wheel', e => { if (!file) return; e.preventDefault(); const [x, y] = local(e); zoomAt(s * Math.exp(-e.deltaY * 0.0015), x, y); }, { passive: false });
    stage.addEventListener('keydown', e => {
      if (!file || busy) return;
      const step = e.shiftKey ? 20 : 4, m = { ArrowLeft: [step, 0], ArrowRight: [-step, 0], ArrowUp: [0, step], ArrowDown: [0, -step] }[e.key];
      if (m) { tx += m[0]; ty += m[1]; draw(); e.preventDefault(); }
      else if (e.key === '+' || e.key === '=') { zoomAt(s * 1.1, S / 2, S / 2); e.preventDefault(); }
      else if (e.key === '-') { zoomAt(s / 1.1, S / 2, S / 2); e.preventDefault(); }
    });
    stage.addEventListener('pointerdown', e => {
      if (!file || busy || (e.target.closest('button'))) return;
      stage.setPointerCapture(e.pointerId);
      pointers.set(e.pointerId, local(e));
      gesture = e.target === handle ? 'resize' : pointers.size === 2 ? 'pinch' : 'drag';
    });
    stage.addEventListener('pointermove', e => {
      if (!pointers.has(e.pointerId)) return;
      const prev = pointers.get(e.pointerId), cur = local(e);
      if (gesture === 'pinch' && pointers.size === 2) {
        const [a, b] = [...pointers.values()], other = a === prev ? b : a;
        const before = Math.hypot(prev[0] - other[0], prev[1] - other[1]), after = Math.hypot(cur[0] - other[0], cur[1] - other[1]);
        if (before > 0) zoomAt(s * after / before, (cur[0] + other[0]) / 2, (cur[1] + other[1]) / 2);
      } else if (gesture === 'resize') {
        d = 2 * Math.hypot(cur[0] - S / 2, cur[1] - S / 2); draw();
      } else if (gesture === 'drag') { tx += cur[0] - prev[0]; ty += cur[1] - prev[1]; draw(); }
      pointers.set(e.pointerId, cur);
    });
    const up = e => { pointers.delete(e.pointerId); gesture = pointers.size ? 'drag' : null; };
    stage.addEventListener('pointerup', up); stage.addEventListener('pointercancel', up);
    new ResizeObserver(() => { if (file && stage.clientWidth && stage.clientWidth !== S) { const r = stage.clientWidth / S; S = stage.clientWidth; d *= r; s *= r; tx *= r; ty *= r; draw(); } }).observe(stage);

    save.onclick = async () => {
      if (!file || busy) return;
      busy = true; err(''); save.disabled = reset.disabled = zoom.disabled = true; save.textContent = 'Uploading…'; bar.hidden = false; barFill.style.width = '0';
      const c = (S - d) / 2, form = new FormData();
      form.append('file', file); form.append('x', ((c - tx) / s).toFixed(2)); form.append('y', ((c - ty) / s).toFixed(2)); form.append('size', (d / s).toFixed(2));
      try {
        const r = await call('POST', form, p => { barFill.style.width = Math.round(p * 100) + '%'; if (p >= 1) save.textContent = 'Processing…'; });
        setPagePicture(r.url);
        close();
      } catch (e) {
        err(e.message); bar.hidden = true;
        busy = false; save.disabled = reset.disabled = zoom.disabled = false; save.textContent = 'Save';
      }
    };
  }
})();
