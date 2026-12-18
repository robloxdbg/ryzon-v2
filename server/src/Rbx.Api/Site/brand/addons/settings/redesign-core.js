// Settings redesign (docs/expansion/SETTINGS-LAYOUT.md): the add-on section registry and mount points, the Discord
// display toggle, the "Who can message me" setting, and hiding settings Ryzon can't honour (phone, age group, social
// networks, ads, screen time, content maturity, chat/party/voice, online status, private servers, auto-translation).
// React owns the page and re-renders tabs at will: every frame here is built once and re-attached when it goes missing.
(() => {
  if (window.RzSettingsKit) return;
  const app = () => document.getElementById('settings-container');
  const is2021 = !!document.getElementById('rz-settings');
  let csrf = (document.querySelector('meta[name="csrf-token"]') || {}).dataset?.token || '';

  async function api(path, { method = 'GET', body } = {}) {
    for (let attempt = 0; ; attempt++) {
      const r = await fetch(path, { method, credentials: 'include', headers: { 'content-type': 'application/json', 'x-csrf-token': csrf }, body: body === undefined ? undefined : JSON.stringify(body) });
      if (r.status === 403 && r.headers.get('x-csrf-token') && attempt === 0) { csrf = r.headers.get('x-csrf-token'); continue; }
      const data = await r.json().catch(() => ({}));
      if (!r.ok) throw new Error(data.errors?.[0]?.message || "Something went wrong. Try again.");
      return data;
    }
  }

  const h = (tag, cls, text) => { const e = document.createElement(tag); if (cls) e.className = cls; if (text != null) e.textContent = text; return e; };

  // Roblox's own switch (the Notifications tab's markup), so every Website year styles it like its native toggles.
  function toggle({ label, description, checked, onChange }) {
    const row = h('div', 'rz-set-toggle');
    const text = h('div', 'rz-set-toggle-text');
    text.append(h('span', 'text-title-large account-info-inline-label', label));
    if (description) text.append(h('p', 'rz-set-desc text-body-small content-muted', description));
    const err = h('p', 'rz-set-error text-body-small'); err.setAttribute('role', 'alert'); err.hidden = true;
    text.append(err);
    const sw = h('button', 'btn-toggle receiver-destination-type-toggle');
    sw.type = 'button'; sw.setAttribute('role', 'switch'); sw.setAttribute('aria-label', label);
    sw.innerHTML = '<span class="toggle-flip"></span><span class="toggle-on"></span><span class="toggle-off"></span>';
    let on = !!checked;
    const show = () => { sw.classList.toggle('on', on); sw.classList.toggle('off', !on); sw.setAttribute('aria-checked', on); };
    sw.addEventListener('click', async () => {
      if (sw.disabled) return;
      const next = !on; on = next; show(); sw.disabled = true; err.hidden = true;
      try { await onChange(next); }
      catch (e) { on = !next; show(); err.textContent = e.message || "Couldn't save. Try again."; err.hidden = false; }
      finally { sw.disabled = false; }
    });
    show();
    row.append(text, sw);
    row.set = v => { on = !!v; show(); };
    return row;
  }

  function row({ label, value, action }) {
    const g = h('div', 'form-group settings-text-field-container');
    const f = h('div', 'account-settings-text-field');
    const lines = h('div', 'settings-text-lines-container');
    lines.append(h('span', 'settings-text-span-visible text-body-medium', value));
    f.append(h('span', 'text-title-large account-info-inline-label', label), lines);
    g.append(f);
    if (action) g.append(action);
    return g;
  }

  window.RzSettingsKit = { api, toggle, row };

  // ---- registry -------------------------------------------------------------------------------------------------
  const TABS = ['info', 'security', 'privacy', 'notifications', 'billing', 'robux', 'browser-preferences'];
  // Where each slot goes: [container selector, "after" anchor (a selector inside it, or a slot key) or null = append,
  // optional "before" finder that wins when it finds a node].
  const loginMethods = parent => { const t = [...parent.querySelectorAll('h3')].find(e => e.textContent.trim() === 'Login Methods'); return t && [...parent.children].find(c => c.contains(t)); };   // the whole Login Methods section, never inside it
  const SLOTS = {
    'info:after-account': ['.tab-pane.active .settings-container-v2', '#rbx-account-info-header'],
    'info:discord': ['.tab-pane.active .settings-container-v2', 'slot:info:after-account'],
    'info:after-discord': ['.tab-pane.active .settings-container-v2', 'slot:info:discord', loginMethods],   // owner: directly above Login Methods
    'info:end': ['.tab-pane.active .settings-container-v2', null],
    'security:top': ['[data-testid="security-tab-content"]', '.settings-v2-header'],
    'security:end': ['[data-testid="security-tab-content"]', null],
    'privacy:end': ['.tab-pane.active .settings-container-v2', null],
    'notifications:end': ['#notifications-settings-tab > div', null],
    'billing:end': ['#billing-react-app-container', null],
    'robux:end': ['.tab-pane.active', null],
    'browser-preferences:after-year': ['.tab-pane.active section.settings-container-v2', '.rz-era-picker'],
    'browser-preferences:end': ['.tab-pane.active section.settings-container-v2', null],
  };
  const slots = new Map();   // slot key -> wrapper element (persistent)

  function wrapper(key) {
    if (!slots.has(key)) { const w = h('div', 'rz-set-slot'); w.dataset.slot = key; slots.set(key, w); }
    return slots.get(key);
  }

  function add(def) {
    if (!def || !/^[a-z0-9-]+$/.test(def.key || '') || typeof def.mount !== 'function') { console.warn('rzSettings: bad section', def); return; }
    let key = def.tab + ':' + def.slot;
    if (!TABS.includes(def.tab)) { console.warn('rzSettings: unknown tab', def.tab); return; }
    if (!SLOTS[key] || (def.slot === 'discord' && def.key !== 'discord-display')) { console.warn('rzSettings: unknown slot', key, '- using end'); key = def.tab + ':end'; }
    const card = h('div', 'setting-section rz-set-card');
    card.dataset.rzSection = def.key; card.dataset.order = def.order ?? 100;
    if (def.title) { const head = h('div', 'container-header'); head.append(h('h3', 'setting-section-header font-header-2 rz-set-card-title', def.title)); card.append(head); }
    if (def.description) card.append(h('p', 'rz-set-card-desc text-body-small content-muted', def.description));
    const body = h('div', 'rz-set-card-body');
    card.append(body);
    const w = wrapper(key);
    const after = [...w.children].find(c => +c.dataset.order > +card.dataset.order);
    w.insertBefore(card, after || null);
    try { def.mount(body); } catch (e) { console.error('rzSettings: mount failed for', def.key, e); body.textContent = "This section couldn't load."; }
    place();
  }

  function tabNow() {
    const m = /^#!\/([a-z-]+)(\/[^?]*)?/.exec(location.hash);
    return { tab: m && TABS.includes(m[1]) ? m[1] : 'info', sub: m && m[2] ? m[2].slice(1) : '' };
  }

  // The node a slot goes right after (a slot whose own anchor is empty falls back to that slot's anchor);
  // undefined = append at the end; null = the anchor isn't rendered yet.
  function anchorOf(key, parent) {
    const a = SLOTS[key][1];
    if (!a) return undefined;
    if (!a.startsWith('slot:')) return parent.querySelector(':scope > ' + a);
    const w = slots.get(a.slice(5));
    return w && w.parentNode === parent ? w : anchorOf(a.slice(5), parent);
  }

  // Website year 2021 serves Roblox's archived settings page (Theme2021 + settings2021.js), not the React app: there a
  // tab's sections go, in slot order, into one host under the visible tab (archived tab, or settings2021's own tab body).
  const host2021 = h('div', 'rz-set-2021');
  const ARCHIVED = [[/account info/i, 'info'], [/security/i, 'security'], [/privacy/i, 'privacy'], [/billing|payment/i, 'billing'], [/notification/i, 'notifications']];
  const EXTRA = { content: 'privacy', robux: 'robux', preferences: 'browser-preferences' };
  function place2021() {
    const menu = document.getElementById('vertical-menu'), content = document.querySelector('#settings-container .tab-content');
    if (!menu || !content) return;
    const ext = document.getElementById('rz-ext'), extOpen = ext && ext.style.display !== 'none';
    const active = menu.querySelector('li.menu-option.active');
    const tab = extOpen ? EXTRA[active?.dataset.rz] : (ARCHIVED.find(([re]) => re.test(active?.textContent || '')) || [])[1];
    const parent = extOpen ? document.getElementById('rz-body') : content;
    const mine = tab ? Object.keys(SLOTS).filter(k => k.startsWith(tab + ':') && slots.get(k)?.children.length) : [];
    if (!parent || !mine.length) { host2021.remove(); return; }
    mine.forEach((k, i) => { if (host2021.children[i] !== slots.get(k)) host2021.insertBefore(slots.get(k), host2021.children[i] || null); });
    [...host2021.children].forEach(c => { if (!mine.includes(c.dataset.slot)) c.remove(); });
    if (host2021.parentNode !== parent || host2021.nextSibling) parent.append(host2021);
  }

  function place() {
    if (is2021) return place2021();
    const root = app();
    if (!root) return;
    const { tab, sub } = tabNow();
    for (const [key, [box]] of Object.entries(SLOTS)) {
      if (!key.startsWith(tab + ':') || !slots.has(key)) continue;
      const w = slots.get(key), parent = root.querySelector(box);
      if (tab === 'privacy' && sub) { w.remove(); continue; }   // only on the Privacy list itself, not its sub-pages
      if (!parent || !w.children.length) continue;
      const before = SLOTS[key][2]?.(parent);
      if (before) { if (w.nextSibling !== before) before.before(w); continue; }
      const ref = anchorOf(key, parent);
      if (ref === null) continue;
      if (ref ? w.previousSibling !== ref || w.parentNode !== parent : w.parentNode !== parent || w.nextSibling) parent.insertBefore(w, ref ? ref.nextSibling : null);
    }
    hide(root, tab, sub);
  }

  // ---- settings Ryzon can't honour ------------------------------------------------------------------------------
  const HIDDEN_PRIVACY = ['AdPreferences', 'Screentime', 'ContentMaturity', 'Communication', 'VisibilityAndPrivateServers/PrivateServerPrivacy'];
  const HIDDEN_LABEL = /^(phone( number)?|age group|automatic translations|social networks?)\b/i;   // a Social Networks header hides its whole section
  function hide(root, tab, sub) {
    if (tab === 'privacy' && HIDDEN_PRIVACY.some(p => sub === p || sub.startsWith(p + '/'))) { location.replace('#!/privacy'); return; }
    if (tab !== 'info') return;
    root.querySelectorAll('.account-info-inline-label, .setting-section-header').forEach(l => {
      if (!HIDDEN_LABEL.test(l.textContent.trim())) return;
      const box = l.closest('.settings-text-field-container, .collapsible-user-input, #experience-translations') || (l.classList.contains('setting-section-header') && l.closest('.setting-section'));
      if (box && !box.closest('.rz-set-card')) box.hidden = true;
    });
  }

  let queued = false;
  const schedule = () => { if (!queued) { queued = true; requestAnimationFrame(() => { queued = false; place(); }); } };
  new MutationObserver(schedule).observe(document.body, { childList: true, subtree: true });
  addEventListener('hashchange', schedule);
  if (is2021) document.addEventListener('click', () => setTimeout(schedule, 0), true);   // 2021 tabs switch by style, not DOM

  // Drain what other add-ons registered before this script ran, then take over push.
  const queue = Array.isArray(window.rzSettings) ? window.rzSettings : [];
  window.rzSettings = { push: (...defs) => { defs.forEach(add); return 0; } };
  queue.forEach(add);

  // ---- built-in sections ----------------------------------------------------------------------------------------
  add({
    key: 'discord-display', tab: 'info', slot: 'discord', order: 0, title: 'Discord',
    description: 'Show the Discord account linked to Ryzon in the About section of your profile.',
    mount(el) {
      el.textContent = 'Loading…';
      const load = () => api('/_h/ryzon/settings/discord').then(render, e => {
        el.textContent = '';
        const retry = h('button', 'btn-secondary-md btn-control-sm', 'Try again');
        retry.type = 'button'; retry.onclick = () => { el.textContent = 'Loading…'; load(); };
        el.append(h('p', 'rz-set-error text-body-small', e.message), retry);
      });
      function render(s) {
        el.textContent = '';
        if (!s.linked) {
          el.append(h('p', 'text-body-medium', 'No Discord account is linked to your Ryzon account.'));
          const link = h('a', 'btn-secondary-md btn-control-sm', 'Link Discord'); link.href = '/auth/discord?return=%2Fmy%2Faccount%23!%2Finfo';
          el.append(link);
          return;
        }
        const who = h('div', 'rz-set-discord');
        const img = h('img', 'rz-set-discord-avatar'); img.alt = ''; img.src = s.discord.avatarUrl; img.referrerPolicy = 'no-referrer';
        const names = h('div', 'rz-set-discord-names');
        names.append(h('span', 'text-title-medium content-emphasis', s.discord.displayName || s.discord.username), h('span', 'text-body-small content-muted', '@' + s.discord.username));
        who.append(img, names);
        el.append(who, toggle({
          label: 'Show my Discord username on my profile', checked: s.show,
          description: 'Off by default. Anyone who can see your profile will see your Discord picture, username and ID.',
          onChange: next => api('/_h/ryzon/settings/discord', { method: 'POST', body: { show: next } }),
        }));
      }
      load();
    },
  });

  // privateMessagePrivacy is enforced by the message API but the Roblox page never shows it (settings2021.js has it).
  if (!is2021)
  add({
    key: 'message-privacy', tab: 'privacy', slot: 'end', order: 0, title: 'Messages',
    description: 'Who can send you private messages. Friends can always message you unless you choose No one.',
    mount(el) {
      const OPTIONS = [['AllUsers', 'Everyone'], ['FriendsFollowingAndFollowers', 'Friends, followers & people I follow'], ['FriendsAndFollowing', 'Friends & people I follow'], ['Friends', 'Friends'], ['NoOne', 'No one']];
      const sel = h('select', 'form-control input-field rz-set-select'); sel.setAttribute('aria-label', 'Who can message me');
      OPTIONS.forEach(([v, t]) => { const o = h('option', null, t); o.value = v; sel.append(o); });
      const err = h('p', 'rz-set-error text-body-small'); err.setAttribute('role', 'alert'); err.hidden = true;
      const ok = h('p', 'rz-set-ok text-body-small content-muted'); ok.setAttribute('role', 'status');
      sel.disabled = true;
      el.append(sel, err, ok);
      let saved = 'AllUsers';
      api('/_h/apis/user-settings-api/v1/user-settings').then(s => { saved = OPTIONS.some(o => o[0] === s.privateMessagePrivacy) ? s.privateMessagePrivacy : 'AllUsers'; sel.value = saved; sel.disabled = false; },
        e => { err.textContent = e.message; err.hidden = false; });
      sel.addEventListener('change', async () => {
        const v = sel.value; sel.disabled = true; err.hidden = true; ok.textContent = '';
        try { await api('/_h/apis/user-settings-api/v1/user-settings', { method: 'POST', body: { privateMessagePrivacy: v } }); saved = v; ok.textContent = 'Saved.'; }
        catch (e) { sel.value = saved; err.textContent = e.message; err.hidden = false; }
        finally { sel.disabled = false; }
      });
    },
  });
  place();
})();
