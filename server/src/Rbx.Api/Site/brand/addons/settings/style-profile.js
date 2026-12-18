// Settings › Browser preferences › Profile style (Site/ProfileStyle/ProfileStyle.cs): display-name and profile-text colour
// ($10+ donors) and font ($20+), with a live preview. The font pickers copy the Website year dropdown (brand/era.js) and
// load each font only when its option scrolls into view. The server validates everything again and enforces the tiers.
(() => {
  const V = (document.currentScript && new URL(document.currentScript.src).searchParams.get('v')) || '';
  let csrf = (document.querySelector('meta[name="csrf-token"]') || {}).dataset?.token || '';
  const user = (document.querySelector('meta[name="user-data"]') || {}).dataset || {};

  async function api(path, body) {
    for (let attempt = 0; attempt < 2; attempt++) {
      const r = await fetch(path, body === undefined ? { credentials: 'include' }
        : { method: 'POST', credentials: 'include', headers: { 'content-type': 'application/json', 'x-csrf-token': csrf }, body: JSON.stringify(body) });
      if (r.status === 403 && r.headers.get('x-csrf-token') && attempt === 0) { csrf = r.headers.get('x-csrf-token'); continue; }
      const data = await r.json().catch(() => null);
      if (!r.ok) throw new Error((data && data.errors && data.errors[0] && data.errors[0].message) || 'Something went wrong (HTTP ' + r.status + ').');
      return data;
    }
  }

  // Same rules as ProfileStyle.Color on the server: #RGB, #RRGGBB or rgb(r, g, b) → #RRGGBB, else null.
  function color(s) {
    s = (s || '').trim();
    let m = /^#([0-9a-f]{3}|[0-9a-f]{6})$/i.exec(s);
    if (m) { const v = m[1].toUpperCase(); return '#' + (v.length === 3 ? v.replace(/./g, c => c + c) : v); }
    m = /^rgb\(\s*(\d{1,3})\s*,\s*(\d{1,3})\s*,\s*(\d{1,3})\s*\)$/i.exec(s);
    if (!m || m.slice(1).some(n => +n > 255)) return null;
    return '#' + m.slice(1).map(n => (+n).toString(16).padStart(2, '0')).join('').toUpperCase();
  }

  // WCAG contrast of #RRGGBB against the light and dark page surfaces; names the themes where it is below 3:1.
  function lum(hex) { return [1, 3, 5].map(i => parseInt(hex.substr(i, 2), 16) / 255).map(c => (c <= 0.03928 ? c / 12.92 : Math.pow((c + 0.055) / 1.055, 2.4))).reduce((a, c, i) => a + c * [0.2126, 0.7152, 0.0722][i], 0); }
  function ratio(a, b) { const x = lum(a), y = lum(b); return (Math.max(x, y) + 0.05) / (Math.min(x, y) + 0.05); }
  function lowContrast(hex) {
    if (!hex) return '';
    const bad = [['light', '#FFFFFF'], ['dark', '#191A1F']].filter(([, bg]) => ratio(hex, bg) < 3).map(([n]) => n);
    return bad.join(' and ');
  }

  let FONTS = [];
  const loaded = {};
  function family(id) { const f = FONTS.find(x => x.id === id); return f ? '"rzpf-' + f.id + '", ' + f.generic : ''; }
  function loadFont(id) {
    if (!/^[a-z0-9-]+$/.test(id) || !FONTS.some(f => f.id === id) || !window.FontFace) return Promise.resolve();
    return loaded[id] || (loaded[id] = new FontFace('rzpf-' + id, 'url(/brand/fonts/profile/' + id + '.woff2?v=' + encodeURIComponent(V) + ')', { weight: '1 1000', display: 'swap' })
      .load().then(f => { document.fonts.add(f); }).catch(() => { delete loaded[id]; }));
  }

  const h = (tag, cls, text) => { const e = document.createElement(tag); if (cls) e.className = cls; if (text != null) e.textContent = text; return e; };
  const STATE = '<div aria-hidden="true" data-testid="foundation-web-state-layer" class="absolute inset-[0] transition-colors group-hover/interactable:bg-[var(--color-state-hover)] group-active/interactable:bg-[var(--color-state-press)] group-disabled/interactable:bg-none"></div>';
  let uid = 0;

  // A color row: native picker + HEX/rgb text field (inline error) + Reset.
  function colorRow(label, onChange) {
    const id = 'rz-ps-c' + (++uid);
    const row = h('div', 'rz-ps-row flex flex-col gap-xsmall');
    row.innerHTML = '<label class="text-label-medium content-emphasis" for="' + id + '"></label>' +
      '<div class="rz-ps-color flex items-center gap-small"><input type="color" class="rz-ps-swatch" aria-label="">' +
      '<input id="' + id + '" type="text" spellcheck="false" autocomplete="off" maxlength="32" placeholder="Default" class="foundation-web-input rz-ps-text bg-none stroke-standard stroke-contrast-alpha radius-medium height-1000 padding-x-medium text-body-medium content-default">' +
      '<button type="button" class="rz-ps-reset foundation-web-button relative clip group/interactable flex items-center justify-center bg-none stroke-standard stroke-contrast-alpha radius-medium height-1000 padding-x-medium text-label-medium content-default cursor-pointer">' + STATE + '<span>Reset</span></button></div>' +
      '<p class="rz-ps-error text-body-small margin-none" role="alert" hidden></p><p class="rz-ps-warn text-body-small content-muted margin-none" hidden></p>';
    row.querySelector('label').textContent = label;
    const swatch = row.querySelector('[type=color]'), text = row.querySelector('[type=text]'), reset = row.querySelector('.rz-ps-reset'), err = row.querySelector('.rz-ps-error');
    swatch.setAttribute('aria-label', label + ' picker');
    let value = null;
    const warn = row.querySelector('.rz-ps-warn');
    const set = (v, fromText) => { value = v; const low = lowContrast(v); warn.hidden = !low; warn.textContent = low ? 'Hard to read on ' + low + ' theme (contrast below 3:1).' : ''; swatch.value = (v || '#888888').toLowerCase(); if (!fromText) text.value = v || ''; err.hidden = true; text.removeAttribute('aria-invalid'); onChange(v); };
    swatch.addEventListener('input', () => set(swatch.value.toUpperCase()));
    text.addEventListener('input', () => {
      if (!text.value.trim()) return set(null, true);
      const v = color(text.value);
      if (v) set(v, true);
      else { err.textContent = 'Enter a color as #RRGGBB, #RGB or rgb(r, g, b) with values 0–255.'; err.hidden = false; text.setAttribute('aria-invalid', 'true'); onChange(undefined); }
    });
    text.addEventListener('blur', () => { if (err.hidden) text.value = value || ''; });
    reset.addEventListener('click', () => set(null));
    return { el: row, get: () => (err.hidden ? value : undefined), set, disable: d => [swatch, text, reset].forEach(x => { x.disabled = d; }) };
  }

  // A font dropdown like Website year's, with a search box; options draw in their own font once scrolled into view.
  function fontRow(label, onChange) {
    const n = ++uid, list = 'rz-ps-list' + n, head = 'rz-ps-h' + n;
    const row = h('div', 'rz-ps-row rz-ps-font flex flex-col gap-xsmall');
    row.innerHTML = '<span id="' + head + '" class="text-label-medium content-emphasis"></span>' +
      '<div class="rz-ps-field relative">' +
      '<button type="button" role="combobox" aria-haspopup="listbox" aria-expanded="false" aria-controls="' + list + '" aria-labelledby="' + head + '" class="relative clip group/interactable outline-none foundation-web-input flex items-center justify-between width-full cursor-pointer bg-none stroke-standard radius-medium height-1200 padding-x-large text-body-large stroke-contrast-alpha focus-within:stroke-system-emphasis content-default">' +
      STATE + '<div class="grow-1 text-truncate-split text-align-x-left"><span class="foundation-web-menu-item-title text-no-wrap text-truncate-split content-emphasis rz-ps-value"></span></div>' +
      '<span aria-hidden="true" class="size-600 icon icon-regular-chevron-large-down content-default">▼</span></button>' +
      '<div class="rz-ps-menu foundation-web-portal-zindex" hidden><div class="foundation-web-menu bg-surface-100 stroke-standard stroke-default shadow-transient-high radius-large">' +
      '<div class="padding-small"><input type="search" class="rz-ps-search foundation-web-input width-full bg-none stroke-standard stroke-contrast-alpha radius-medium height-1000 padding-x-medium text-body-medium content-default" placeholder="Search fonts" aria-label="Search fonts" aria-controls="' + list + '" autocomplete="off"></div>' +
      '<div id="' + list + '" role="listbox" aria-labelledby="' + head + '" tabindex="-1" class="rz-ps-options padding-small"></div>' +
      '<p class="rz-ps-none text-body-small content-muted padding-medium margin-none" hidden>No fonts match.</p></div></div></div>';
    row.querySelector('#' + head).textContent = label;
    const btn = row.querySelector('[role=combobox]'), menu = row.querySelector('.rz-ps-menu'), valueEl = row.querySelector('.rz-ps-value');
    const search = row.querySelector('.rz-ps-search'), box = row.querySelector('[role=listbox]'), none = row.querySelector('.rz-ps-none');
    const opt = (id, name, style) => {
      const o = h('button', 'relative clip group/interactable focus-visible:outline-focus foundation-web-menu-item flex items-center content-default cursor-pointer stroke-none bg-none text-align-x-left width-full text-body-large padding-x-large padding-y-medium gap-x-large radius-medium');
      o.type = 'button'; o.setAttribute('role', 'option'); o.tabIndex = -1; o.dataset.font = id;
      o.innerHTML = STATE + '<div class="grow-1 flex flex-col gap-y-xsmall"><span class="foundation-web-menu-item-title text-no-wrap content-emphasis"></span><span class="text-body-small content-muted"></span></div>';
      const t = o.querySelector('.foundation-web-menu-item-title');
      t.textContent = name; o.querySelector('.content-muted').textContent = style;
      if (id) t.style.setProperty('font-family', family(id));
      return o;
    };
    const options = [opt('', 'Default', 'The site font'), ...FONTS.map(f => opt(f.id, f.name, f.style))];
    box.append(...options);
    // Each font file loads only when its option comes into view in the open menu.
    const io = window.IntersectionObserver && new IntersectionObserver(es => es.forEach(e => {
      if (e.isIntersecting && e.target.dataset.font) { loadFont(e.target.dataset.font); io.unobserve(e.target); }
    }), { root: box, rootMargin: '64px' });
    let current = '';
    const shown = () => options.filter(o => !o.hidden);
    const show = () => {
      const f = FONTS.find(x => x.id === current);
      valueEl.textContent = f ? f.name : 'Default';
      valueEl.style.setProperty('font-family', f ? family(f.id) : '');
      if (f) loadFont(f.id);
      options.forEach(o => { const on = o.dataset.font === current; o.setAttribute('aria-selected', on); o.dataset.state = on ? 'checked' : 'unchecked'; });
    };
    const filter = () => {
      const q = search.value.trim().toLowerCase();
      options.forEach(o => { o.hidden = !!q && !o.textContent.toLowerCase().includes(q); });
      none.hidden = shown().length > 0;
    };
    const open = () => {
      menu.hidden = false; btn.setAttribute('aria-expanded', 'true'); search.value = ''; filter();
      if (io) options.forEach(o => { if (o.dataset.font && !loaded[o.dataset.font]) io.observe(o); });
      else options.forEach(o => o.dataset.font && loadFont(o.dataset.font));
      const sel = options.find(o => o.dataset.font === current);
      if (sel) sel.scrollIntoView({ block: 'nearest' });
      search.focus();
    };
    const close = refocus => { menu.hidden = true; btn.setAttribute('aria-expanded', 'false'); if (io) io.disconnect(); if (refocus) btn.focus(); };
    const choose = id => { close(true); if (id !== current) { current = id; show(); onChange(id || null); } };

    btn.addEventListener('click', () => (menu.hidden ? open() : close(true)));
    btn.addEventListener('keydown', e => { if (['ArrowDown', 'ArrowUp', 'Enter', ' '].includes(e.key)) { e.preventDefault(); open(); } });
    search.addEventListener('input', filter);
    menu.addEventListener('click', e => { const o = e.target.closest('[role=option]'); if (o) choose(o.dataset.font); });
    menu.addEventListener('keydown', e => {
      const list = shown(), i = list.indexOf(document.activeElement);
      if (e.key === 'ArrowDown') { e.preventDefault(); if (list.length) list[Math.min(i + 1, list.length - 1)].focus(); }
      else if (e.key === 'ArrowUp') { e.preventDefault(); if (i <= 0) search.focus(); else list[i - 1].focus(); }
      else if (e.key === 'Home' && i >= 0) { e.preventDefault(); list[0].focus(); }
      else if (e.key === 'End' && i >= 0) { e.preventDefault(); list[list.length - 1].focus(); }
      else if (e.key === 'Escape') { e.preventDefault(); close(true); }
      else if (e.key === 'Tab') close(false);
      else if (e.key === 'Enter') { e.preventDefault(); const o = i >= 0 ? list[i] : list[0]; if (o) choose(o.dataset.font); }
      else if (e.key === ' ' && i >= 0) { e.preventDefault(); choose(list[i].dataset.font); }
    });
    document.addEventListener('pointerdown', e => { if (!menu.hidden && !row.querySelector('.rz-ps-field').contains(e.target)) close(false); });
    show();
    return { el: row, get: () => current || null, set: id => { current = id || ''; show(); onChange(id || null); }, disable: d => { btn.disabled = d; if (d) close(false); } };
  }

  async function mount(el) {
    el.classList.add('rz-ps');
    el.innerHTML = '<p class="text-body-medium content-muted margin-none">Loading…</p>';
    let data, bio = '';
    try {
      [data, bio] = await Promise.all([api('/_h/ryzon/profile-style'), api('/_h/users/v1/description').then(d => (d && d.description) || '').catch(() => '')]);
    } catch (e) {
      el.innerHTML = '<p class="rz-ps-error text-body-medium margin-none" role="alert"></p><button type="button" class="rz-ps-retry foundation-web-button bg-none stroke-standard stroke-contrast-alpha radius-medium height-1000 padding-x-medium text-label-medium content-default cursor-pointer">Try again</button>';
      el.querySelector('.rz-ps-error').textContent = "Couldn't load your profile style. " + e.message;
      el.querySelector('.rz-ps-retry').addEventListener('click', () => mount(el));
      return;
    }
    FONTS = data.fonts || [];
    let saved = data.style, perks = data.perks;
    el.innerHTML = '';

    // Live preview: your name and bio as others will see them on your profile.
    // Shown on a light and a dark surface, since visitors see your profile in either theme.
    const preview = h('div', 'rz-ps-previews'), pNames = [], pBios = [];
    for (const theme of ['light', 'dark']) {
      const card = h('div', 'rz-ps-preview rz-ps-' + theme + ' radius-large padding-large flex flex-col gap-xsmall');
      const pName = h('div', 'rz-ps-pname', user.displayname || user.name || 'Your name');
      const pBio = h('p', 'rz-ps-pbio margin-none', bio || 'Your profile description shows here.');
      card.append(h('div', 'rz-ps-plabel', 'Preview · ' + theme + ' theme'), pName, h('div', 'rz-ps-puser', '@' + (user.name || '')), pBio);
      preview.append(card); pNames.push(pName); pBios.push(pBio);
    }

    const paint = () => {
      const s = { nameColor: nameColor.get(), textColor: textColor.get(), nameFont: nameFont.get(), textFont: textFont.get() };
      pNames.forEach(p => { p.style.setProperty('color', s.nameColor || ''); p.style.setProperty('font-family', s.nameFont ? family(s.nameFont) : ''); });
      pBios.forEach(p => { p.style.setProperty('color', s.textColor || ''); p.style.setProperty('font-family', s.textFont ? family(s.textFont) : ''); });
      if (s.nameFont) loadFont(s.nameFont);
      if (s.textFont) loadFont(s.textFont);
      dirty();
    };
    const nameColor = colorRow('Display name color', () => paint());
    const textColor = colorRow('Profile text color', () => paint());
    const nameFont = fontRow('Display name font', () => paint());
    const textFont = fontRow('Profile text font', () => paint());

    const lock = (cents, what) => h('p', 'rz-ps-lock text-body-small content-muted margin-none', 'Donate $' + cents / 100 + ' to unlock ' + what + '.');
    const colors = h('div', 'rz-ps-group flex flex-col gap-medium'), fonts = h('div', 'rz-ps-group flex flex-col gap-medium');
    colors.append(nameColor.el, textColor.el);
    fonts.append(nameFont.el, textFont.el);

    const status = h('p', 'rz-ps-status text-body-small margin-none', '');
    status.setAttribute('role', 'status');
    const save = h('button', 'rz-ps-save foundation-web-button relative clip group/interactable flex items-center justify-center radius-medium height-1000 padding-x-large text-label-medium cursor-pointer bg-action-emphasis content-action-emphasis stroke-none');
    save.type = 'button';
    save.innerHTML = STATE + '<span>Save</span>';
    const actions = h('div', 'rz-ps-actions flex items-center gap-medium');
    actions.append(save, status);

    function current() { return { nameColor: nameColor.get(), textColor: textColor.get(), nameFont: nameFont.get(), textFont: textFont.get() }; }
    function dirty() {
      const c = current(), bad = Object.values(c).some(v => v === undefined);
      const changed = ['nameColor', 'textColor', 'nameFont', 'textFont'].some(k => (c[k] || null) !== (saved[k] || null));
      save.disabled = bad || !changed || !(perks.colors || perks.fonts);
      if (changed && !bad) { status.textContent = 'Unsaved changes'; status.className = 'rz-ps-status text-body-small content-muted margin-none'; }
      else if (!changed && status.dataset.kind !== 'ok') status.textContent = '';
    }
    function load(style) {
      nameColor.set(style.nameColor); textColor.set(style.textColor); nameFont.set(style.nameFont); textFont.set(style.textFont);
    }
    function gate() {
      [colors, fonts].forEach(g => g.querySelectorAll('.rz-ps-lock').forEach(x => x.remove()));
      nameColor.disable(!perks.colors); textColor.disable(!perks.colors); nameFont.disable(!perks.fonts); textFont.disable(!perks.fonts);
      colors.classList.toggle('rz-ps-locked', !perks.colors); fonts.classList.toggle('rz-ps-locked', !perks.fonts);
      if (!perks.colors) colors.append(lock(1000, 'profile colors'));
      if (!perks.fonts) fonts.append(lock(2000, 'profile fonts'));
    }

    save.addEventListener('click', async () => {
      const body = current();
      if (Object.values(body).some(v => v === undefined)) return;
      save.disabled = true; status.dataset.kind = ''; status.className = 'rz-ps-status text-body-small content-muted margin-none'; status.textContent = 'Saving…';
      try {
        const r = await api('/_h/ryzon/profile-style', body);
        saved = r.style; perks = r.perks;
        gate(); load(saved);
        status.dataset.kind = 'ok'; status.className = 'rz-ps-status rz-ps-ok text-body-small margin-none'; status.textContent = 'Saved. Your profile shows the new style.';
      } catch (e) {
        status.dataset.kind = 'error'; status.className = 'rz-ps-status rz-ps-error text-body-small margin-none'; status.textContent = e.message;
        save.disabled = false;
      }
    });

    el.append(preview, colors, fonts, actions);
    gate();
    load(saved);
    status.textContent = '';
    if ((!perks.colors && (saved.nameColor || saved.textColor)) || (!perks.fonts && (saved.nameFont || saved.textFont)))
      actions.before(h('p', 'text-body-small content-muted margin-none', 'Your saved style is kept but hidden on your profile until your donations reach that tier again.'));
  }

  (window.rzSettings = window.rzSettings || []).push({
    key: 'profile-style',
    tab: 'browser-preferences',
    slot: 'after-year',
    order: 10,
    title: 'Profile style',
    description: 'Color and font for your display name and profile text, shown on your profile. Colors unlock at $10 in donations, fonts at $20.',
    mount,
  });
})();
