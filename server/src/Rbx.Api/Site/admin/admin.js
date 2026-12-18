'use strict';
// Ryzon admin shell (admin.ryzon.wtf). Vanilla JS, no build step. Modules in Site/admin/modules/*.js call
// RzAdmin.register({...}); see docs/expansion/ADMIN-SHELL.md for the contract.
(() => {
  const $app = document.getElementById('app');
  // admin.<domain> serves the panel at its root; /__admin works when Admin:AllowAnyHost is on.
  const BASE = location.pathname.startsWith('/__admin') ? '/__admin' : '';
  const MAIN = location.protocol + '//' + location.host.replace(/^admin\./i, '');
  const pathNow = () => { let p = location.pathname; if (BASE && (p === BASE || p.startsWith(BASE + '/'))) p = p.slice(BASE.length) || '/'; return p.replace(/\/+$/, '') || '/'; };

  // ---------- theme ----------
  const THEME_KEY = 'rz.admin.theme';
  const themePref = () => { try { return localStorage.getItem(THEME_KEY) || 'system'; } catch { return 'system'; } };
  const darkMq = matchMedia('(prefers-color-scheme: dark)');
  const applyTheme = () => { const t = themePref(); document.documentElement.dataset.theme = t === 'dark' || (t === 'system' && darkMq.matches) ? 'dark' : 'light'; };
  applyTheme(); darkMq.addEventListener?.('change', applyTheme);

  // ---------- small helpers ----------
  const esc = s => String(s ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
  const h = html => { const t = document.createElement('template'); t.innerHTML = String(html).trim(); return t.content.firstElementChild; };
  const P = {
    home: 'M3 10.5 12 3l9 7.5V20a1 1 0 0 1-1 1h-5v-6h-6v6H4a1 1 0 0 1-1-1z',
    users: 'M16 21v-2a4 4 0 0 0-4-4H6a4 4 0 0 0-4 4v2M9 11a4 4 0 1 0 0-8 4 4 0 0 0 0 8zM22 21v-2a4 4 0 0 0-3-3.87M16 3.13a4 4 0 0 1 0 7.75',
    user: 'M20 21v-2a4 4 0 0 0-4-4H8a4 4 0 0 0-4 4v2M12 11a4 4 0 1 0 0-8 4 4 0 0 0 0 8z',
    heart: 'M20.8 4.6a5.5 5.5 0 0 0-7.8 0L12 5.7l-1-1.1a5.5 5.5 0 0 0-7.8 7.8l1 1.1L12 21l7.8-7.5 1-1.1a5.5 5.5 0 0 0 0-7.8z',
    coins: 'M12 2a10 10 0 1 0 0 20 10 10 0 0 0 0-20zM9 9.5c0-1.4 1.3-2.5 3-2.5s3 1 3 2.2M15 14.5c0 1.4-1.3 2.5-3 2.5s-3-1-3-2.2M12 5.5v13M9.2 11.2c.8.6 1.8.8 2.8 1 1.5.3 3 .8 3 2.3',
    activity: 'M22 12h-4l-3 9L9 3l-3 9H2',
    shield: 'M12 22s8-4 8-10V5l-8-3-8 3v7c0 6 8 10 8 10z',
    flag: 'M4 15s1-1 4-1 5 2 8 2 4-1 4-1V3s-1 1-4 1-5-2-8-2-4 1-4 1zM4 22v-7',
    mail: 'M4 4h16a2 2 0 0 1 2 2v12a2 2 0 0 1-2 2H4a2 2 0 0 1-2-2V6a2 2 0 0 1 2-2zM22 6l-10 7L2 6',
    box: 'M21 16V8a2 2 0 0 0-1-1.73l-7-4a2 2 0 0 0-2 0l-7 4A2 2 0 0 0 3 8v8a2 2 0 0 0 1 1.73l7 4a2 2 0 0 0 2 0l7-4A2 2 0 0 0 21 16zM3.3 7 12 12l8.7-5M12 22V12',
    tag: 'M20.6 13.4 13.4 20.6a2 2 0 0 1-2.8 0L2 12V2h10l8.6 8.6a2 2 0 0 1 0 2.8zM7 7h.01',
    image: 'M5 3h14a2 2 0 0 1 2 2v14a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2zM8.5 10a1.5 1.5 0 1 0 0-3 1.5 1.5 0 0 0 0 3zM21 15l-5-5L5 21',
    lock: 'M5 11h14a2 2 0 0 1 2 2v7a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-7a2 2 0 0 1 2-2zM7 11V7a5 5 0 0 1 10 0v4',
    settings: 'M12 15a3 3 0 1 0 0-6 3 3 0 0 0 0 6zM19.4 15a1.7 1.7 0 0 0 .3 1.8l.1.1a2 2 0 1 1-2.8 2.8l-.1-.1a1.7 1.7 0 0 0-1.8-.3 1.7 1.7 0 0 0-1 1.5V21a2 2 0 1 1-4 0v-.1a1.7 1.7 0 0 0-1.1-1.5 1.7 1.7 0 0 0-1.8.3l-.1.1a2 2 0 1 1-2.8-2.8l.1-.1a1.7 1.7 0 0 0 .3-1.8 1.7 1.7 0 0 0-1.5-1H3a2 2 0 1 1 0-4h.1a1.7 1.7 0 0 0 1.5-1.1 1.7 1.7 0 0 0-.3-1.8l-.1-.1a2 2 0 1 1 2.8-2.8l.1.1a1.7 1.7 0 0 0 1.8.3H9a1.7 1.7 0 0 0 1-1.5V3a2 2 0 1 1 4 0v.1a1.7 1.7 0 0 0 1 1.5 1.7 1.7 0 0 0 1.8-.3l.1-.1a2 2 0 1 1 2.8 2.8l-.1.1a1.7 1.7 0 0 0-.3 1.8V9a1.7 1.7 0 0 0 1.5 1H21a2 2 0 1 1 0 4h-.1a1.7 1.7 0 0 0-1.5 1z',
    tool: 'M14.7 6.3a1 1 0 0 0 0 1.4l1.6 1.6a1 1 0 0 0 1.4 0l3.8-3.8a6 6 0 0 1-7.9 7.9l-6.9 6.9a2.1 2.1 0 0 1-3-3l6.9-6.9a6 6 0 0 1 7.9-7.9z',
    search: 'M11 19a8 8 0 1 0 0-16 8 8 0 0 0 0 16zM21 21l-4.35-4.35',
    menu: 'M3 6h18M3 12h18M3 18h18',
    sun: 'M12 17a5 5 0 1 0 0-10 5 5 0 0 0 0 10zM12 1v2M12 21v2M4.2 4.2l1.4 1.4M18.4 18.4l1.4 1.4M1 12h2M21 12h2M4.2 19.8l1.4-1.4M18.4 5.6l1.4-1.4',
    logout: 'M9 21H5a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h4M16 17l5-5-5-5M21 12H9',
    external: 'M18 13v6a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V8a2 2 0 0 1 2-2h6M15 3h6v6M10 14 21 3',
    gamepad: 'M6 12h4M8 10v4M15 13h.01M18 11h.01M17.3 5H6.7a4 4 0 0 0-4 3.6L2 15a3 3 0 0 0 5.3 2l1.4-2h6.6l1.4 2A3 3 0 0 0 22 15l-.7-6.4a4 4 0 0 0-4-3.6z',
    upload: 'M21 15v4a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-4M17 8l-5-5-5 5M12 3v12',
    list: 'M8 6h13M8 12h13M8 18h13M3 6h.01M3 12h.01M3 18h.01',
    alert: 'M10.3 3.9 1.8 18a2 2 0 0 0 1.7 3h17a2 2 0 0 0 1.7-3L13.7 3.9a2 2 0 0 0-3.4 0zM12 9v4M12 17h.01',
    check: 'M20 6 9 17l-5-5',
    x: 'M18 6 6 18M6 6l12 12',
    refresh: 'M23 4v6h-6M1 20v-6h6M3.5 9a9 9 0 0 1 14.8-3.4L23 10M1 14l4.7 4.4A9 9 0 0 0 20.5 15',
    book: 'M4 19.5A2.5 2.5 0 0 1 6.5 17H20V2H6.5A2.5 2.5 0 0 0 4 4.5zM4 19.5A2.5 2.5 0 0 0 6.5 22H20v-5',
    chart: 'M3 3v18h18M7 16l4-4 3 3 6-6',
    key: 'M21 2l-2 2m-7.6 7.6a5.5 5.5 0 1 1-7.8 7.8 5.5 5.5 0 0 1 7.8-7.8zm0 0L15.5 7.5m0 0 3 3L22 7l-3-3m-3.5 3.5L19 4',
    eye: 'M1 12s4-8 11-8 11 8 11 8-4 8-11 8S1 12 1 12zM12 15a3 3 0 1 0 0-6 3 3 0 0 0 0 6z',
    undo: 'M3 7v6h6M21 17a9 9 0 0 0-15-6.7L3 13',
    skip: 'M5 4l10 8-10 8zM19 5v14',
    package: 'M21 16V8a2 2 0 0 0-1-1.73l-7-4a2 2 0 0 0-2 0l-7 4A2 2 0 0 0 3 8v8a2 2 0 0 0 1 1.73l7 4a2 2 0 0 0 2 0l7-4A2 2 0 0 0 21 16zM3.3 7 12 12l8.7-5M12 22V12M7.5 4.2l9 5.2',
    'trending-up': 'M23 6l-9.5 9.5-5-5L1 18M17 6h6v6',
  };
  const icon = (name, cls) => `<svg class="rz-ico ${cls || ''}" viewBox="0 0 24 24" aria-hidden="true"><path d="${P[name] || P.list}"/></svg>`;

  const dt = v => v ? new Date(v) : null;
  const fmt = {
    num: n => n == null || n === '' ? '' : Number(n).toLocaleString(),
    robux: n => n == null ? '' : 'R$ ' + Number(n).toLocaleString(),
    usd: c => c == null ? '' : '$' + (Number(c) / 100).toLocaleString(undefined, { minimumFractionDigits: 2, maximumFractionDigits: 2 }),
    date: v => v ? dt(v).toLocaleString(undefined, { year: 'numeric', month: 'short', day: 'numeric', hour: 'numeric', minute: '2-digit' }) : '',
    day: v => v ? dt(v).toLocaleDateString(undefined, { year: 'numeric', month: 'short', day: 'numeric' }) : '',
    ago: v => {
      if (!v) return '';
      const s = (Date.now() - dt(v).getTime()) / 1000;
      if (s < 60) return 'just now';
      const [n, u] = s < 3600 ? [s / 60, 'minute'] : s < 86400 ? [s / 3600, 'hour'] : s < 2592000 ? [s / 86400, 'day'] : s < 31536000 ? [s / 2592000, 'month'] : [s / 31536000, 'year'];
      const k = Math.floor(n); return `${k} ${u}${k === 1 ? '' : 's'} ago`;
    },
  };
  // A timestamp cell: relative text, exact time on hover.
  const when = v => v ? `<time datetime="${esc(v)}" title="${esc(fmt.date(v))}">${esc(fmt.ago(v))}</time>` : '<span class="rz-faint">never</span>';

  // ---------- toast + confirm ----------
  let $toasts = null;
  function toast(msg, kind) {
    $toasts ||= document.body.appendChild(h('<div class="rz-toasts" role="status" aria-live="polite"></div>'));
    const t = h(`<div class="rz-toast ${esc(kind || '')}">${esc(msg)}</div>`); $toasts.append(t);
    setTimeout(() => t.remove(), kind === 'error' ? 6000 : 3200);
  }
  // confirm(text, {title, ok, danger}) -> Promise<bool>. Every write in the panel goes through this.
  function confirm(text, o = {}) {
    return new Promise(res => {
      const prev = document.activeElement;
      const bg = h(`<div class="rz-modal-bg"><div class="rz-modal" role="alertdialog" aria-modal="true" aria-labelledby="rzc-t" aria-describedby="rzc-d">
        <h2 id="rzc-t">${esc(o.title || 'Are you sure?')}</h2><p id="rzc-d">${esc(text)}</p>
        <div class="rz-form-actions"><button class="rz-btn" data-v="0">${esc(o.cancel || 'Cancel')}</button><button class="rz-btn ${o.danger === false ? 'rz-btn-primary' : 'rz-btn-danger'}" data-v="1">${esc(o.ok || 'Confirm')}</button></div></div></div>`);
      const done = v => { bg.remove(); document.removeEventListener('keydown', key, true); prev?.focus?.(); res(v); };
      const key = e => { if (e.key === 'Escape') { e.stopPropagation(); done(false); } else trapTab(e, bg); };
      bg.addEventListener('click', e => { if (e.target === bg) done(false); const b = e.target.closest('[data-v]'); if (b) done(b.dataset.v === '1'); });
      document.addEventListener('keydown', key, true);
      // Destructive confirms start on Cancel so a stray Enter can't run them.
      document.body.append(bg); bg.querySelector(o.danger === false ? '[data-v="1"]' : '[data-v="0"]').focus();
    });
  }
  // Keeps Tab focus inside an open dialog.
  function trapTab(e, bg) {
    if (e.key !== 'Tab') return;
    const f = [...bg.querySelectorAll('a[href], button:not([disabled]), input:not([disabled]):not([type=hidden]), select:not([disabled]), textarea:not([disabled]), [tabindex]:not([tabindex="-1"])')].filter(x => x.offsetParent !== null);
    if (!f.length) return;
    const first = f[0], last = f[f.length - 1];
    if (!bg.contains(document.activeElement)) { e.preventDefault(); first.focus(); }
    else if (e.shiftKey && document.activeElement === first) { e.preventDefault(); last.focus(); }
    else if (!e.shiftKey && document.activeElement === last) { e.preventDefault(); first.focus(); }
  }
  // modal(title, contentEl|html) -> {el, close}. For module dialogs (forms, previews).
  function modal(title, content, o = {}) {
    const bg = h(`<div class="rz-modal-bg"><div class="rz-modal ${o.wide ? 'wide' : ''}" role="dialog" aria-modal="true" aria-label="${esc(title)}"><div class="rz-row" style="margin-bottom:12px"><h2 style="margin:0">${esc(title)}</h2><span class="rz-spacer"></span><button class="rz-btn ghost icon" data-close aria-label="Close">${icon('x')}</button></div><div data-body></div></div></div>`);
    const body = bg.querySelector('[data-body]');
    typeof content === 'string' ? body.innerHTML = content : body.append(content);
    const prev = document.activeElement;
    const close = () => { bg.remove(); document.removeEventListener('keydown', key, true); prev?.focus?.(); o.onClose?.(); };
    const key = e => { if (e.key === 'Escape') { e.stopPropagation(); close(); } else trapTab(e, bg); };
    bg.addEventListener('click', e => { if (e.target === bg || e.target.closest('[data-close]')) close(); });
    document.addEventListener('keydown', key, true);
    document.body.append(bg); bg.querySelector('[data-close]').focus();
    return { el: body, close };
  }

  // ---------- API ----------
  let me = null, csrf = '';
  class ApiError extends Error { constructor(message, status, code, body) { super(message); this.status = status; this.code = code; this.body = body; } }
  // path: relative to /__admin/api/ (e.g. 'panel/users'); a path starting with '/' is relative to the panel root.
  async function request(path, body, method) {
    const url = BASE + (path.startsWith('/') ? path : '/api/' + path);
    const opts = { method: method || (body === undefined ? 'GET' : 'POST'), headers: {}, credentials: 'same-origin' };
    if (body !== undefined) { opts.headers['content-type'] = 'application/json'; opts.body = JSON.stringify(body); }
    if (csrf) opts.headers['x-csrf-token'] = csrf;
    let r = await fetch(url, opts);
    if (r.status === 403 && r.headers.get('x-csrf-token')) { csrf = r.headers.get('x-csrf-token'); opts.headers['x-csrf-token'] = csrf; r = await fetch(url, opts); }
    const t = await r.text(); let j = null; try { j = t ? JSON.parse(t) : {}; } catch { j = { raw: t }; }
    if (r.ok) return j;
    const e0 = j?.errors?.[0];
    const err = new ApiError(e0?.message || j?.title || `Request failed (${r.status}).`, r.status, e0?.code ?? 0, j);
    const isLogin = /\/api\/login$/.test(url);
    if (r.status === 401 && !isLogin) { me = null; renderLogin(); err.message = 'Your session ended. Sign in again.'; }
    // 21: this session (e.g. one carried over from the main site) hasn't passed two-step; sign in here with a code.
    else if (r.status === 403 && err.code === 21 && !isLogin) { me = null; renderLogin(err.message, true); }
    else if (r.status === 403 && err.code === 20 && !isLogin) renderTwoFactorGate(err.message);
    throw err;
  }

  // ---------- user chip: names are fetched in one batch per tick ----------
  const names = new Map(); let pending = new Map(), timer = 0;
  function loadNames() {
    const batch = pending; pending = new Map(); timer = 0;
    const ids = [...batch.keys()];
    for (let i = 0; i < ids.length; i += 100) {
      const part = ids.slice(i, i + 100);
      request('panel/names?ids=' + part.join(',')).then(r => {
        for (const id of part) { const u = r.data?.[id] || null; names.set(id, u); batch.get(id).forEach(f => f(u)); }
      }).catch(() => part.forEach(id => batch.get(id).forEach(f => f(null))));
    }
  }
  function nameOf(id) {
    id = String(id);
    if (names.has(id)) return Promise.resolve(names.get(id));
    return new Promise(res => { if (!pending.has(id)) pending.set(id, []); pending.get(id).push(res); timer ||= setTimeout(loadNames, 0); });
  }
  // user(id, {sub}) -> <a class="rz-user"> linking to the in-panel user page, with headshot, name and @username.
  function user(id, o = {}) {
    const a = h(`<a class="rz-user" href="${BASE}/users/${encodeURIComponent(id)}" data-link><img class="rz-avatar" alt="" loading="lazy" src="${BASE}/api/panel/headshot/${encodeURIComponent(id)}"><span style="min-width:0;display:flex;flex-direction:column;line-height:1.2"><b>#${esc(id)}</b><small>${esc(o.sub || '')}</small></span></a>`);
    a.querySelector('img').addEventListener('error', e => { e.target.style.visibility = 'hidden'; }, { once: true });
    nameOf(id).then(u => {
      if (!u) { a.querySelector('small').textContent = o.sub || 'unknown user'; return; }
      a.querySelector('b').textContent = u.displayName || u.username;
      a.querySelector('small').textContent = '@' + u.username + (o.sub ? ' · ' + o.sub : '');
      a.title = `${u.username} (#${id})`;
    });
    return a;
  }

  // ---------- data table ----------
  // table(columns, rows, {sort:{key,dir}, onSort(key), onRow(row), empty}) -> element.
  // column: {key, label, num, sort (true = server/client sortable), render(row) -> html string | Node, cls}
  function table(columns, rows, o = {}) {
    const wrap = h(`<div class="rz-table-wrap"><table class="rz-table"><thead><tr>${columns.map(c => {
      const s = o.sort && o.sort.key === c.key;
      return `<th class="${c.num ? 'num' : ''} ${s ? 'sorted' : ''}" ${c.sort ? `data-sort="${esc(c.key)}" tabindex="0" aria-sort="${s ? (o.sort.dir === 'asc' ? 'ascending' : 'descending') : 'none'}"` : ''}>${esc(c.label)}${s ? (o.sort.dir === 'asc' ? ' ↑' : ' ↓') : ''}</th>`;
    }).join('')}</tr></thead><tbody></tbody></table></div>`);
    const tb = wrap.querySelector('tbody');
    if (!rows.length) tb.append(h(`<table><tr><td colspan="${columns.length}" class="rz-empty">${esc(o.empty || 'Nothing to show.')}</td></tr></table>`).querySelector('tr'));
    for (const row of rows) {
      const tr = document.createElement('tr'); if (o.onRow) { tr.className = 'click'; tr.tabIndex = 0; tr.addEventListener('click', e => { if (!e.target.closest('a, button')) o.onRow(row); }); tr.addEventListener('keydown', e => { if (e.key === 'Enter' && e.target === tr) o.onRow(row); }); }
      for (const c of columns) {
        const td = document.createElement('td'); if (c.num) td.className = 'num'; if (c.cls) td.className += ' ' + c.cls;
        const v = c.render ? c.render(row) : esc(row[c.key]);
        if (v instanceof Node) td.append(v); else td.innerHTML = v ?? '';
        tr.append(td);
      }
      tb.append(tr);
    }
    wrap.querySelectorAll('th[data-sort]').forEach(th => { const go = () => o.onSort?.(th.dataset.sort); th.addEventListener('click', go); th.addEventListener('keydown', e => { if (e.key === 'Enter') go(); }); });
    return wrap;
  }
  const loading = (el, text) => { el.innerHTML = `<div class="rz-loading"><span class="rz-spin"></span>${esc(text || 'Loading…')}</div>`; };
  const fail = (el, err) => { el.innerHTML = `<div class="rz-error" role="alert">${icon('alert')}<span>${esc(err?.message || err || 'Something went wrong.')}</span></div>`; };
  // thumb(itemId, size = 48) -> <img> of a catalog item's picture (rendered on the main site); dims itself if there is none.
  function thumb(id, size = 48) {
    const px = Math.max(16, Math.min(420, +size || 48));
    const img = h(`<img class="rz-thumb" alt="" loading="lazy" width="${px}" height="${px}" src="${BASE}/api/panel/thumb/${encodeURIComponent(id)}">`);
    img.addEventListener('error', () => { img.removeAttribute('src'); img.classList.add('none'); }, { once: true });
    return img;
  }
  // item(id, name) -> picture + name (or #id) linking to the item on the main site.
  function item(id, name) {
    const s = h(`<a class="rz-item" href="${MAIN}/catalog/${encodeURIComponent(id)}" target="_blank" rel="noopener" title="Open item #${esc(id)} on the site"><span>${name ? esc(name) + ` <span class="rz-faint">#${esc(id)}</span>` : '#' + esc(id)}</span></a>`);
    s.prepend(thumb(id, 32)); return s;
  }
  const LOGO = `<img class="rz-logo" src="${BASE}/static/mark.png" alt="">`;
  // copy(text, label) -> small button that copies text. Any element with data-copy="text" works too (delegated below).
  const copyHtml = (text, label) => `<button type="button" class="rz-copy" data-copy="${esc(text)}" title="Copy ${esc(label || text)}" aria-label="Copy ${esc(label || text)}"><svg class="rz-ico" viewBox="0 0 24 24" aria-hidden="true"><path d="M9 9h11v11H9zM5 15H4V4h11v1"/></svg></button>`;
  const copy = (text, label) => h(copyHtml(text, label));
  document.addEventListener('click', async e => {
    const b = e.target.closest('[data-copy]'); if (!b) return;
    e.preventDefault(); e.stopPropagation();
    try { await navigator.clipboard.writeText(b.dataset.copy); toast('Copied ' + (b.dataset.copy.length > 40 ? b.dataset.copy.slice(0, 40) + '…' : b.dataset.copy), 'success'); }
    catch { toast('Copy failed; select the text and press Ctrl+C.', 'warn'); }
  }, true);

  // ---------- registry ----------
  const SECTIONS = ['Overview', 'People', 'Moderation', 'Economy', 'Catalog', 'Marketplace', 'Community', 'Administration', 'Help'];
  const modules = new Map();
  const myRoles = () => new Set(me?.roles || []);
  // roles: undefined = any staff; [] = admins only; ['comms', ...] = admins or any listed department. The server enforces the same.
  const can = (...roles) => { const r = myRoles(); return r.has('admins') || roles.flat().some(x => r.has(x)); };
  const allowed = m => !m.roles ? true : can(m.roles);
  function register(m) {
    if (!m || !/^[a-z0-9][a-z0-9-]{0,39}$/.test(m.key || '') || typeof m.mount !== 'function') { console.error('RzAdmin.register: needs key (a-z0-9-) and mount()', m); return; }
    if (modules.has(m.key)) console.warn('RzAdmin.register: replacing module', m.key);
    modules.set(m.key, { section: 'Community', icon: 'list', order: 100, ...m, title: m.title || m.key });
    if (ready) { drawNav(); if (pathNow().split('/')[1] === m.key) route(); }
  }
  let ready = false;

  const mountApi = (key, rest) => {
    const query = new URLSearchParams(location.search);
    return Object.assign(Object.create(api), {
      key, params: rest, query,
      // setQuery({k: v}) updates the URL (no navigation) so filtered views can be shared and survive reload.
      setQuery(o) { for (const [k, v] of Object.entries(o)) v === '' || v == null ? query.delete(k) : query.set(k, v); history.replaceState(null, '', location.pathname + (query.size ? '?' + query : '')); },
      title(t) { document.title = (t ? t + ' · ' : '') + 'Ryzon Admin'; },
    });
  };
  const api = {
    get: path => request(path),
    post: (path, body) => request(path, body ?? {}),
    del: path => request(path, undefined, 'DELETE'),
    toast, confirm, modal, user, table, loading, fail, icon, esc, h, fmt, when, can, thumb, item, copy, copyHtml,
    me: () => me,
    main: MAIN, base: BASE,
    url: path => BASE + '/api/' + path,               // for <img src>, downloads
    go: path => go(path),
  };
  window.RzAdmin = { register, api, version: 1 };

  // ---------- item preview for the UGC review queues (Review queue, Asset Mods): 2D picture with a 2D | 3D toggle ----------
  // 2D: the Roblox thumbnail of a link upload, else the held item's render, else the uploaded images. 3D: the renderer's
  // model (api/preview/ugc/{id}/3d, the item page's 3D data) drawn with the avatar studio's three.js; drag orbits, wheel zooms.
  window.RzPreview = (() => {
    let cur = null; // the shown ticket's preview, reused across redraws (label toggles) so an open 3D view survives
    function mount(slot, t, opts = {}) {
      if (cur?.id !== t.id) { cur?.dispose(); cur = build(t); }
      cur.img.classList.toggle('blur', !!opts.blur);
      slot.replaceWith(cur.node);
    }
    function build(t) {
      const node = document.createElement('div');
      node.className = 'rz-preview';
      node.innerHTML = `<div class="rz-tabs" role="group" aria-label="Preview mode"><button type="button" data-m="2d" class="on" aria-pressed="true">2D</button><button type="button" data-m="3d" aria-pressed="false" aria-disabled="true" title="Checking for a 3D model…">3D</button></div>
        <div class="rz-preview-box" data-2d><img alt="Item preview"><span class="rz-faint" hidden></span></div><div class="rz-preview-box" data-3d hidden></div>`;
      const img = node.querySelector('img'), note = node.querySelector('[data-2d] span'), b3 = node.querySelector('[data-m="3d"]');
      const list = [t.method === 'Link' && t.sourceAssetId ? `${BASE}/api/preview/roblox/${t.sourceAssetId}?size=420x420` : null,
        ...(t.template?.assetIds || []).filter(x => x && t.method !== 'Link').map(x => `${BASE}/api/ugc/${t.id}/asset/${x}`)].filter(Boolean);
      const next = () => {
        const u = list.shift();
        if (u) { img.src = u; return; }
        img.hidden = true; note.hidden = false;
        note.textContent = t.method === 'File' ? 'No picture yet: a .rbxm upload is rendered once approved. Download the file to inspect it.' : 'No preview is available for this upload.';
      };
      img.onerror = next;
      (t.method === 'Link' ? Promise.resolve() : request(`asset-mods/${t.id}/render`).then(r => { if (r.url) list.unshift(r.url); }).catch(() => {})).then(next);
      let hash = null, viewer = null;
      request(`preview/ugc/${t.id}/3d`).then(r => { hash = r.hash; }).catch(() => {}).finally(() => {
        b3.setAttribute('aria-disabled', hash ? 'false' : 'true');
        b3.title = hash ? 'Rotate the item in 3D (drag to orbit, scroll to zoom)' : 'No 3D model is available for this upload';
      });
      node.querySelectorAll('[data-m]').forEach(b => b.onclick = () => {
        if (b.getAttribute('aria-disabled') === 'true') return;
        const three = b.dataset.m === '3d';
        node.querySelectorAll('[data-m]').forEach(x => { x.classList.toggle('on', x === b); x.setAttribute('aria-pressed', x === b); });
        node.querySelector('[data-2d]').hidden = three; node.querySelector('[data-3d]').hidden = !three;
        if (three && !viewer) viewer = view3d(node.querySelector('[data-3d]'), hash).catch(e => { node.querySelector('[data-3d]').textContent = 'The 3D model could not be loaded.'; console.warn(e); });
      });
      return { id: t.id, node, img, dispose: () => viewer?.then(v => v?.dispose()) };
    }
    async function view3d(el, hash) {
      el.innerHTML = '<span class="rz-faint">Loading the 3D model…</span>';
      const base = BASE + '/api/preview/3d/';
      // '/__admin/static/three/...' matches the import map in index.html, so the loaders share this copy of three.
      const [THREE, { OBJLoader }, { MTLLoader }] = await Promise.all(['three.module.min.js', 'OBJLoader.js', 'MTLLoader.js'].map(f => import('/__admin/static/three/' + f)));
      const get = async (h, as) => { const r = await fetch(base + h, { credentials: 'same-origin' }); if (!r.ok) throw new Error(`3D file ${h}: ${r.status}`); return r[as](); };
      const man = await get(hash, 'json');
      const [mtlText, objText] = await Promise.all([get(man.mtl, 'text'), get(man.obj, 'text')]);
      let draw = () => {};
      const mtl = new MTLLoader(new THREE.LoadingManager(() => draw())).setResourcePath(base).parse(mtlText, base); mtl.preload();
      // As the avatar studio does: Roblox's map_d would make dark textures see-through (three reads alpha maps from green).
      for (const m of Object.values(mtl.materials)) {
        if (m.map) m.map.colorSpace = THREE.SRGBColorSpace;
        m.side = THREE.FrontSide; m.shininess = 10; m.transparent = false; m.alphaMap = null; m.alphaTest = m.map ? 0.5 : 0;
      }
      const obj = new OBJLoader().setMaterials(mtl).parse(objText);
      const size = 360, renderer = new THREE.WebGLRenderer({ antialias: true, alpha: true });
      renderer.setPixelRatio(Math.min(2, devicePixelRatio)); renderer.setSize(size, size);
      const scene = new THREE.Scene(), cam = new THREE.PerspectiveCamera(40, 1, 0.01, 10000), sun = new THREE.DirectionalLight(0xffffff, 3);
      sun.position.set(1, 2, 2); cam.add(sun); scene.add(obj, cam, new THREE.HemisphereLight(0xffffff, 0x888888, 3.5));
      const box = new THREE.Box3().setFromObject(obj), c = box.getCenter(new THREE.Vector3()), r = Math.max(0.01, box.getSize(new THREE.Vector3()).length() / 2);
      // Start from Roblox's own framing direction when the manifest has one.
      const p = man.camera?.position, off = p ? new THREE.Vector3(p.x, p.y, p.z).sub(c).normalize() : new THREE.Vector3(0.5, 0.3, 1).normalize();
      let yaw = Math.atan2(off.x, off.z), pitch = Math.asin(Math.max(-1, Math.min(1, off.y))), dist = r / Math.sin(20 * Math.PI / 180) * 1.1;
      draw = () => {
        cam.position.set(c.x + dist * Math.cos(pitch) * Math.sin(yaw), c.y + dist * Math.sin(pitch), c.z + dist * Math.cos(pitch) * Math.cos(yaw));
        cam.lookAt(c); renderer.render(scene, cam);
      };
      // The canvas never takes focus, so the queues' keyboard shortcuts keep working; it only handles drag and wheel.
      const cv = renderer.domElement; let drag = null;
      Object.assign(cv.style, { cursor: 'grab', touchAction: 'none' });
      cv.setAttribute('role', 'img'); cv.setAttribute('aria-label', '3D item preview: drag to rotate, scroll to zoom');
      cv.onpointerdown = e => { drag = [e.clientX, e.clientY]; cv.setPointerCapture(e.pointerId); cv.style.cursor = 'grabbing'; };
      cv.onpointermove = e => {
        if (!drag) return;
        yaw -= (e.clientX - drag[0]) * 0.01; pitch = Math.max(-1.5, Math.min(1.5, pitch + (e.clientY - drag[1]) * 0.01));
        drag = [e.clientX, e.clientY]; draw();
      };
      cv.onpointerup = cv.onpointercancel = () => { drag = null; cv.style.cursor = 'grab'; };
      cv.addEventListener('wheel', e => { e.preventDefault(); dist = Math.max(r * 0.3, Math.min(r * 20, dist * Math.exp(e.deltaY * 0.001))); draw(); }, { passive: false });
      el.replaceChildren(cv); draw();
      return { dispose: () => { renderer.dispose(); renderer.forceContextLoss(); } };
    }
    return { mount };
  })();

  // ---------- navigation ----------
  function go(path, replace) { history[replace ? 'replaceState' : 'pushState'](null, '', BASE + path); route(); }
  window.addEventListener('popstate', () => route());
  document.addEventListener('click', e => {
    const a = e.target.closest('a[data-link]');
    if (!a || e.metaKey || e.ctrlKey || e.shiftKey || e.button) return;
    e.preventDefault(); const href = a.getAttribute('href'); go(BASE && href.startsWith(BASE) ? href.slice(BASE.length) : href);
  });

  // Old Toolbox links keep working.
  function legacy(p) {
    let m;
    if (p === '/overview' || p === '/investigation') return '/';
    if ((m = p.match(/^\/investigation\/([a-z-]+)$/))) { const op = OPS[m[1]]; return op ? `/${op.mod}/${op.key}` : '/'; }
    if (p === '/tickets' || p.startsWith('/tickets/')) return '/review';
    if (p === '/administration') return '/admin-tools/audit-log';
    if (p === '/administration/access') return '/admin-tools/toolbox-access';
    if (p === '/administration/queues') return '/review';
    if (p === '/training') return '/guide';
    return null;
  }

  let cleanup = null;
  function route() {
    const p = pathNow();
    if (p === '/login') return me ? go('/', true) : renderLogin();
    if (!me) return boot();
    const l = legacy(p); if (l) return go(l, true);
    const [, key = '', ...rest] = p.split('/');
    let mod = modules.get(key || 'overview');
    if (!key && (!mod || !allowed(mod))) mod = [...modules.values()].find(allowed);
    if (!$app.querySelector('.rz-shell')) drawShell();
    drawNav(mod?.key);
    closeNav();
    if (typeof cleanup === 'function') { try { cleanup(); } catch (e) { console.error(e); } }
    cleanup = null;
    const el = document.createElement('div'); el.className = 'rz-module';
    $app.querySelector('.rz-content').replaceChildren(el);
    window.scrollTo(0, 0);
    if (!mod) { el.innerHTML = `<div class="rz-card rz-empty"><h2 style="color:var(--rz-text);margin-bottom:6px">Page not found</h2><a href="/" data-link>Back to the overview</a></div>`; document.title = 'Not found · Ryzon Admin'; return; }
    if (!allowed(mod)) { el.innerHTML = `<div class="rz-card rz-empty"><h2 style="color:var(--rz-text);margin-bottom:6px">Not available to your department</h2>${esc(mod.title)} needs one of: ${esc((mod.roles.length ? mod.roles : ['admins']).join(', '))}.</div>`; return; }
    document.title = mod.title + ' · Ryzon Admin';
    try {
      const r = mod.mount(el, mountApi(mod.key, rest.map(decodeURIComponent)));
      if (r && typeof r.then === 'function') r.then(c => { if (typeof c === 'function') cleanup = c; }, e => { console.error(e); fail(el, e); });
      else if (typeof r === 'function') cleanup = r;
    } catch (e) { console.error(e); fail(el, e); }
  }

  // ---------- shell ----------
  function drawShell() {
    const roles = [...myRoles()];
    $app.innerHTML = `<div class="rz-shell"><nav class="rz-nav" id="rz-nav" aria-label="Admin sections"></nav><div class="rz-main">
      <header class="rz-top">
        <button class="rz-btn ghost icon rz-menu-btn" id="rz-menu" aria-label="Menu" aria-expanded="false" aria-controls="rz-nav">${icon('menu')}</button>
        <div class="rz-search" role="search">${icon('search')}<label class="rz-sr" for="rz-q">Search users, items and tools</label>
          <input id="rz-q" type="search" placeholder="Search users, items, tools…" autocomplete="off" aria-autocomplete="list" aria-controls="rz-qpop"><kbd>/</kbd>
          <div class="rz-pop" id="rz-qpop" role="listbox" hidden></div></div>
        <div class="rz-top-right"><div class="rz-me">
          <button id="rz-me-btn" aria-haspopup="menu" aria-expanded="false"><img class="rz-avatar" alt="" src="${BASE}/api/headshot"><span><b>${esc(me.displayName || me.name)}</b><span class="r">${esc(roles.join(', '))}</span></span></button>
          <div class="rz-pop" id="rz-me-pop" role="menu" hidden>
            <div style="padding:8px 8px 10px"><b style="font-weight:600">${esc(me.displayName || me.name)}</b><div class="rz-faint rz-small">@${esc(me.name)} · #${me.id}</div>
              <div class="rz-row" style="margin-top:8px">${roles.map(r => `<span class="rz-badge ${r === 'admins' ? 'blue' : ''}">${esc(r)}</span>`).join('')}</div></div>
            <div class="rz-pop-h">Theme</div>
            <div class="rz-row" style="padding:2px 8px 8px">${['system', 'light', 'dark'].map(t => `<button class="rz-btn sm ${themePref() === t ? 'rz-btn-primary' : ''}" data-theme="${t}" role="menuitemradio" aria-checked="${themePref() === t}">${t[0].toUpperCase() + t.slice(1)}</button>`).join('')}</div>
            <a href="${MAIN}/users/${me.id}/profile" target="_blank" rel="noopener" role="menuitem">${icon('external')} View my profile</a>
            <button class="item" id="rz-logout" role="menuitem">${icon('logout')} Sign out</button>
          </div></div></div>
      </header><main class="rz-content" id="main"></main></div></div>`;
    $app.querySelector('.rz-avatar').addEventListener('error', e => { e.target.style.visibility = 'hidden'; }, { once: true });
    const shell = $app.querySelector('.rz-shell');
    $app.querySelector('#rz-menu').addEventListener('click', e => {
      if (shell.classList.contains('nav-open')) return closeNav(true);
      shell.classList.add('nav-open'); e.currentTarget.setAttribute('aria-expanded', 'true');
      shell.append(h('<div class="rz-scrim"></div>')); shell.querySelector('.rz-scrim').addEventListener('click', () => closeNav(true));
      (shell.querySelector('.rz-nav a.sel') || shell.querySelector('.rz-nav a'))?.focus();
    });
    const meBtn = $app.querySelector('#rz-me-btn'), mePop = $app.querySelector('#rz-me-pop');
    meBtn.addEventListener('click', e => { e.stopPropagation(); mePop.hidden = !mePop.hidden; meBtn.setAttribute('aria-expanded', String(!mePop.hidden)); });
    mePop.addEventListener('click', e => e.stopPropagation());
    mePop.querySelectorAll('[data-theme]').forEach(b => b.addEventListener('click', () => {
      try { localStorage.setItem(THEME_KEY, b.dataset.theme); } catch {}
      applyTheme(); mePop.querySelectorAll('[data-theme]').forEach(x => { const on = x === b; x.classList.toggle('rz-btn-primary', on); x.setAttribute('aria-checked', String(on)); });
    }));
    $app.querySelector('#rz-logout').addEventListener('click', async () => { await request('logout', {}).catch(() => {}); me = null; csrf = ''; location.assign(BASE + '/login'); });
    wireSearch();
  }
  function closeNav(refocus) {
    const s = $app.querySelector('.rz-shell'); if (!s?.classList.contains('nav-open')) return;
    s.classList.remove('nav-open'); s.querySelector('.rz-scrim')?.remove();
    const b = document.getElementById('rz-menu'); b?.setAttribute('aria-expanded', 'false'); if (refocus) b?.focus();
  }
  document.addEventListener('keydown', e => { if (e.key === 'Escape' && !document.querySelector('.rz-modal-bg')) closeNav(true); });
  document.addEventListener('click', () => { const p = document.getElementById('rz-me-pop'); if (p && !p.hidden) { p.hidden = true; document.getElementById('rz-me-btn')?.setAttribute('aria-expanded', 'false'); } });

  function drawNav(sel) {
    const nav = $app.querySelector('.rz-nav'); if (!nav) return;
    sel ||= pathNow().split('/')[1] || 'overview';
    const list = [...modules.values()].filter(allowed);
    const secs = [...new Set([...SECTIONS, ...list.map(m => m.section)])];
    nav.innerHTML = `<a class="rz-brand" href="/" data-link>${LOGO}<span>Ryzon<small>Admin</small></span></a>` + secs.map(s => {
      const ms = list.filter(m => m.section === s).sort((a, b) => a.order - b.order || a.title.localeCompare(b.title));
      return ms.length ? `<div class="rz-nav-sec">${s === 'Overview' ? '' : `<div>${esc(s)}</div>`}${ms.map(m => `<a href="/${m.key}" data-link class="${m.key === sel ? 'sel' : ''}" ${m.key === sel ? 'aria-current="page"' : ''}>${icon(m.icon)}<span>${esc(m.title)}</span></a>`).join('')}</div>` : '';
    }).join('');
  }

  // ---------- global search ----------
  function wireSearch() {
    const q = document.getElementById('rz-q'), pop = document.getElementById('rz-qpop');
    let seq = 0, items = [], idx = -1;
    const close = () => { pop.hidden = true; idx = -1; };
    const paint = (groups, busy) => {
      items = [];
      pop.innerHTML = groups.filter(g => g.rows.length).map(g => `<div class="rz-pop-h">${esc(g.name)}</div>` + g.rows.map(r => { items.push(r); return `<a href="${esc(r.href)}" ${r.ext ? 'target="_blank" rel="noopener"' : 'data-link'} role="option" data-i="${items.length - 1}">${r.html}</a>`; }).join('')).join('')
        || `<div class="rz-empty">${busy ? '<span class="rz-spin"></span>' : `No matches for “${esc(q.value.trim())}”.`}</div>`;
      pop.querySelectorAll('img').forEach(i => i.addEventListener('error', () => { i.style.visibility = 'hidden'; }, { once: true }));
      pop.hidden = false; idx = -1;
    };
    const pic = src => `<img class="rz-thumb" width="32" height="32" alt="" loading="lazy" src="${src}">`;
    // Where a result opens: the panel page the caller's department can use, else the main site.
    const userHref = id => modules.has('users') && allowed(modules.get('users')) ? '/users/' + id : opAllowed(OPS['user-lookup']) ? `/account-tools/user-lookup?by=id&query=${id}&run=1` : null;
    const itemHref = id => opAllowed(OPS['item-lookup']) ? `/catalog-tools/item-lookup?query=${id}&run=1` : null;
    const run = async () => {
      const text = q.value.trim(); if (!text) return close();
      const n = ++seq, low = text.toLowerCase();
      const tools = [...modules.values()].filter(m => allowed(m) && (m.title + ' ' + m.key + ' ' + m.section).toLowerCase().includes(low)).slice(0, 6).map(m => ({ href: '/' + m.key, html: `<span class="rz-pop-ico">${icon(m.icon)}</span><span>${esc(m.title)}</span><small>${esc(m.section)}</small>` }))
        .concat(Object.values(OPS).filter(o => opAllowed(o) && (o.title + ' ' + o.sub).toLowerCase().includes(low)).slice(0, 6).map(o => ({ href: `/${o.mod}/${o.key}`, html: `<span class="rz-pop-ico">${icon('tool')}</span><span>${esc(o.title)}</span><small>${esc(o.cat.name)}</small>` })));
      paint([{ name: 'Pages and tools', rows: tools }], true);
      try {
        const r = await request('panel/search?q=' + encodeURIComponent(text));
        if (n !== seq) return;
        const ext = (href, extra) => href ? { href, ...extra } : null;
        paint([
          { name: 'Users', rows: r.users.map(u => ext(userHref(u.id) || `${MAIN}/users/${u.id}/profile`, { ext: !userHref(u.id), html: `${pic(`${BASE}/api/panel/headshot/${u.id}`).replace('rz-thumb', 'rz-thumb round')}<span class="t"><b>${esc(u.displayName)}</b> <span class="rz-faint">@${esc(u.username)}</span>${u.email ? `<em>${esc(u.email)}</em>` : ''}</span><small>${u.discord ? '<span class="rz-badge blue">Discord</span> ' : ''}${u.robux != null ? esc(fmt.robux(u.robux)) + ' · ' : ''}#${u.id}</small>` })) },
          { name: 'Items', rows: r.items.map(i => ext(itemHref(i.id) || `${MAIN}/catalog/${i.id}`, { ext: !itemHref(i.id), html: `${pic(`${BASE}/api/panel/thumb/${i.id}`)}<span class="t">${esc(i.name)}${i.limited ? ' <span class="rz-badge amber">Limited</span>' : ''}</span><small>${i.price != null ? esc(fmt.robux(i.price)) + ' · ' : ''}#${i.id}</small>` })) },
          { name: 'Redeem codes', rows: (r.codes || []).map(c => ({ href: `/economy-tools/redeem-codes?search=${encodeURIComponent(c.code)}&run=1`, html: `<span class="rz-pop-ico">${icon('key')}</span><span class="t rz-mono">${esc(c.code)}</span><small>${c.robux ? esc(fmt.robux(c.robux)) : c.itemId ? 'item #' + c.itemId : ''} · ${c.uses}/${c.maxUses} used</small>` })) },
          { name: 'Drops', rows: (r.drops || []).map(d => ({ href: `/anti-sniping/drop/${d.id}`, html: `${pic(`${BASE}/api/panel/thumb/${d.itemId}`)}<span class="t">Drop #${d.id} · ${esc(d.name)}</span><small>${esc(d.state)}</small>` })) },
          { name: 'Pages and tools', rows: tools },
        ].map(g => ({ ...g, rows: g.rows.filter(Boolean) })));
      } catch (e) { if (n === seq) paint([{ name: 'Pages and tools', rows: tools }]); }
    };
    let t = 0;
    q.addEventListener('input', () => { clearTimeout(t); t = setTimeout(run, 180); });
    q.addEventListener('focus', () => { if (q.value.trim()) run(); });
    q.addEventListener('keydown', e => {
      const links = pop.querySelectorAll('a');
      if (e.key === 'ArrowDown' || e.key === 'ArrowUp') { e.preventDefault(); if (!links.length) return; idx = (idx + (e.key === 'ArrowDown' ? 1 : -1) + links.length) % links.length; links.forEach((a, i) => a.classList.toggle('on', i === idx)); links[idx].scrollIntoView({ block: 'nearest' }); }
      else if (e.key === 'Enter') { e.preventDefault(); const a = links[idx >= 0 ? idx : 0]; if (a) { a.click(); q.blur(); close(); } }
      else if (e.key === 'Escape') { close(); q.blur(); }
    });
    pop.addEventListener('click', e => { if (e.target.closest('a')) { close(); q.value = ''; } });
    document.addEventListener('click', e => { if (!e.target.closest('.rz-search')) close(); });
  }
  document.addEventListener('keydown', e => {
    if (((e.key === '/' && !e.target.closest('input, textarea, select, [contenteditable]')) || (e.key === 'k' && (e.ctrlKey || e.metaKey))) && !document.querySelector('.rz-modal-bg')) { const q = document.getElementById('rz-q'); if (q) { e.preventDefault(); q.focus(); } }
  });

  // ---------- boot, login, 2FA gate ----------
  let booting = null;
  function boot() {
    booting ||= (async () => {
      $app.innerHTML = `<div class="rz-center"><div class="rz-loading"><span class="rz-spin"></span>Loading…</div></div>`;
      try { me = await request('me'); csrf = me.csrf; }
      catch (e) { booting = null; if (e.status === 401 || e.code === 1) return renderLogin(e.code === 1 ? e.message : ''); if (e.code === 20 || e.code === 21) return; return renderFatal(e); } // 20/21 already drew their screen in request()
      try {
        const { data } = await request('modules');
        await Promise.all(data.map(m => new Promise(res => {
          const s = document.createElement('script'); s.src = `${BASE}/static/modules/${encodeURIComponent(m.name)}?v=${encodeURIComponent(m.v)}`;
          s.onload = res; s.onerror = () => { console.error('Admin module failed to load:', m.name); res(); };
          document.head.append(s);
        })));
      } catch (e) { console.error(e); toast('Some panel modules could not be loaded: ' + e.message, 'error'); }
      ready = true; booting = null; route();
    })();
    return booting;
  }
  function renderFatal(e) { $app.innerHTML = `<div class="rz-center"><div class="rz-card"><h1>Can't reach the admin API</h1><p class="rz-muted">${esc(e.message)}</p><button class="rz-btn rz-btn-primary" onclick="location.reload()">Try again</button></div></div>`; }

  function renderLogin(note, needCode) {
    if (cleanup) { try { cleanup(); } catch {} cleanup = null; }
    if (pathNow() !== '/login') history.replaceState(null, '', BASE + '/login');
    document.title = 'Sign in · Ryzon Admin';
    $app.innerHTML = `<div class="rz-center"><form class="rz-card rz-form" id="lf" novalidate>
      <div>${LOGO.replace('rz-logo', 'rz-logo lg')}<h1>Sign in to Ryzon Admin</h1><p class="rz-muted" style="margin:0">Use your Ryzon account. Only staff accounts can sign in.</p></div>
      ${note ? `<div class="rz-alert warn">${esc(note)}</div>` : ''}
      <div class="rz-field"><label for="lu">Username</label><input class="rz-input" id="lu" name="username" autocomplete="username" required></div>
      <div class="rz-field"><label for="lp">Password</label><input class="rz-input" id="lp" name="password" type="password" autocomplete="current-password" required></div>
      <div class="rz-field" id="lcode" ${needCode ? '' : 'hidden'}><label for="lc">Authenticator code</label><input class="rz-input" id="lc" name="code" inputmode="numeric" autocomplete="one-time-code" placeholder="123456 or a recovery code"><div class="help">From your authenticator app, or one of your recovery codes.</div></div>
      <div id="lerr" role="alert"></div>
      <button class="rz-btn rz-btn-primary" type="submit" style="width:100%;height:40px">Sign in</button></form></div>`;
    const form = document.getElementById('lf');
    form.username.focus();
    form.addEventListener('submit', async e => {
      e.preventDefault();
      const btn = form.querySelector('button[type=submit]'), err = document.getElementById('lerr');
      const body = { username: form.username.value.trim(), password: form.password.value };
      if (!body.username || !body.password) { err.innerHTML = `<div class="rz-error">Enter your username and password.</div>`; return; }
      if (!form.querySelector('#lcode').hidden) body.code = form.code.value.trim();
      btn.disabled = true; err.innerHTML = '';
      try { await request('login', body); location.assign(BASE + '/'); } // fresh page: modules and roles depend on who signed in
      catch (x) {
        btn.disabled = false;
        if (x.code === 21) { const c = form.querySelector('#lcode'); const first = c.hidden; c.hidden = false; form.code.focus(); if (first && !body.code) return; }
        if (x.code === 20) return renderTwoFactorGate(x.message);
        err.innerHTML = `<div class="rz-error">${esc(x.message)}</div>`;
      }
    });
  }

  // Security makes StaffGate refuse admins without an authenticator app (403 code 20); explain how to fix it.
  function renderTwoFactorGate(message) {
    if (cleanup) { try { cleanup(); } catch {} cleanup = null; }
    document.title = 'Set up 2-step verification · Ryzon Admin';
    $app.innerHTML = `<div class="rz-center"><div class="rz-card">
      <span class="rz-brand-mark" style="width:40px;height:40px">${icon('shield')}</span>
      <h1>Set up 2-step verification first</h1>
      <p class="rz-muted" style="margin:0">${esc(message || 'Staff accounts must use an authenticator app before they can use the admin panel.')}</p>
      <ol class="rz-steps">
        <li>Open <b>Settings › Security</b> on the main site.</li>
        <li>Turn on <b>Authenticator app</b> and scan the QR code with Google Authenticator or any TOTP app.</li>
        <li>Enter the 6-digit code to finish, and keep your recovery codes somewhere safe.</li>
        <li>Come back here and press <b>I've turned it on</b>.</li>
      </ol>
      <div class="rz-form-actions" style="justify-content:stretch">
        <a class="rz-btn rz-btn-primary" style="flex:1" href="${MAIN}/my/account#!/security" target="_blank" rel="noopener">Open Security settings ${icon('external')}</a>
        <button class="rz-btn" id="tfa-retry">I've turned it on</button></div>
      <div style="margin-top:14px;text-align:center"><button class="rz-btn ghost sm" id="tfa-out">Sign out</button></div></div></div>`;
    document.getElementById('tfa-retry').onclick = () => location.assign(BASE + '/');
    document.getElementById('tfa-out').onclick = async () => { await request('logout', {}).catch(() => {}); location.assign(BASE + '/login'); };
  }

  const ADMIN = 'toolbox.admins';
  const CATS = [
    { key: 'account', name: 'Account Integrity', emo: '🧯', ops: [
      { key: 'user-lookup', title: 'User Lookup', sub: 'Find accounts by user ID, username or display name.', desc: 'Find accounts by user ID, username or display name (prefix match). Shows balance, activity and moderation status.', roles: [ADMIN, 'toolbox.account_integrity'],
        fields: [{ k: 'by', label: 'Search by', type: 'select', options: [['username', 'Username'], ['displayName', 'Display Name'], ['id', 'User ID']] }, { k: 'query', label: 'Search', req: true, help: 'e.g. Builderman' }] },
      { key: 'moderate-user', title: 'Moderate Account', sub: 'Warn, ban or terminate accounts.', desc: 'Warn, ban (for a number of days) or terminate one or more accounts. The account is sent to its moderation notice on the next page navigation.', write: true, roles: [ADMIN, 'toolbox.moderators'],
        fields: [{ k: 'userIds', label: 'User IDs (comma-separated)', type: 'ids', req: true, help: 'e.g. 1,2,3,4,5' }, { k: 'kind', label: 'Action', type: 'select', options: [['Warning', 'Warning'], ['Ban', 'Ban'], ['Terminate', 'Terminate (permanent)']] },
          { k: 'days', label: 'Ban length (days)', type: 'number', help: 'Bans only. Value between 1 - 3650', show: v => v.kind === 'Ban' }, { k: 'reason', label: 'Reason', req: true, help: 'Shown to the user, e.g. "Harassment"' },
          { k: 'offensiveItem', label: 'Offensive item', help: 'Optional: the content that broke the rules (shown to the user)' }, { k: 'note', label: 'Moderator note', type: 'textarea', help: 'Shown to the user' }] },
      { key: 'lift-moderation', title: 'Lift Moderation', sub: 'End active bans and terminations.', desc: 'Ends every active ban or termination of the given accounts so they can sign in again.', write: true, roles: [ADMIN, 'toolbox.moderators'],
        fields: [{ k: 'userIds', label: 'User IDs (comma-separated)', type: 'ids', req: true }, { k: 'reason', label: 'Reason', help: 'Recorded in the audit trail' }] },
      { key: 'moderation-history', title: 'Moderation History', sub: 'Every moderation action on an account.', desc: 'Lists every warning, ban and termination ever applied to an account.', roles: [ADMIN, 'toolbox.moderators', 'toolbox.account_integrity'],
        fields: [{ k: 'userId', label: 'User ID', type: 'number', req: true }] },
      { key: 'rename-user', title: 'Reset Name', sub: 'Change an inappropriate username or display name.', desc: 'Changes the username and/or display name of an account (for names that break the rules). Leave a field empty to keep it.', write: true, roles: [ADMIN, 'toolbox.moderators'],
        fields: [{ k: 'userId', label: 'User ID', type: 'number', req: true }, { k: 'username', label: 'New username', help: '1-20 letters or digits, one underscore at most' }, { k: 'displayName', label: 'New display name', help: '1-20 characters' }] },
      { key: 'reset-password', title: 'Password Reset', sub: 'Reset an account\'s password and sign it out everywhere.', desc: 'Sets a new password, signs the account out of every session and revokes its trusted devices. "Generate" shows a temporary password once: give it to the owner and ask them to change it in Settings. Staff accounts need an administrator; change your own password in Settings.', write: true, roles: [ADMIN, 'toolbox.account_integrity'],
        fields: [{ k: 'userId', label: 'User ID', type: 'number', req: true }, { k: 'mode', label: 'New password', type: 'select', options: [['generate', 'Generate a temporary password'], ['set', 'Type a new password']] },
          { k: 'password', label: 'Password', type: 'password', help: '8-200 characters, not the username', show: v => v.mode === 'set' }] },
      { key: 'ugc-whitelist', title: 'UGC Upload Whitelist', sub: 'Allow or remove users who may submit UGC accessories from the Creator Hub.', desc: 'Whitelisted users can submit avatar accessories (a Roblox item link, or a .rbxm file) from the Creator Hub. Each submission is reviewed under Tickets, Community Assets.', write: true, roles: [ADMIN, 'toolbox.creator_relations'],
        fields: [{ k: 'mode', label: 'Access', type: 'select', options: [['grant', 'Whitelist for UGC uploads'], ['revoke', 'Remove from whitelist']] }, { k: 'userIds', label: 'User Ids', type: 'ids', help: '1, 2, 3, ...' }] },
      { key: 'verified-badge', title: 'Verified Badge Mass Grant or Revoke', sub: 'Grant or revoke verified badges for many users or groups.', desc: 'This operation is for granting or revoking verified badges from multiple users or groups at once.', write: true, roles: [ADMIN, 'toolbox.creator_relations'],
        fields: [{ k: 'mode', label: 'Verified Badge Grant Type', type: 'select', options: [['grant', 'Grant Verified Badges'], ['revoke', 'Revoke Verified Badges']] }, { k: 'reason', label: 'Grant Reason', type: 'select', options: [['Top Developer', 'Top Developer'], ['Influencer', 'Influencer'], ['Brand', 'Brand'], ['Notable Creator', 'Notable Creator'], ['Other', 'Other']] },
          { k: 'userIds', label: 'User Ids', type: 'ids', help: '1, 2, 3, ...' }, { k: 'groupIds', label: 'Group Ids', type: 'ids', help: '1, 2, 3, ...' }] },
      { key: 'verified-badge-color', title: 'Pink Badge', sub: 'Give users the pink badge.', desc: 'Shows a pink badge next to the user\'s name on the site and in games (the player list). It is its own badge: a verified user keeps the blue verified badge too. Remove takes the pink badge away and leaves the verified badge alone.', write: true, roles: [ADMIN, 'toolbox.creator_relations'],
        fields: [{ k: 'color', label: 'Colour', type: 'select', options: [['pink', 'Give the pink badge'], ['default', 'Remove the pink badge']] }, { k: 'userIds', label: 'User Ids', type: 'ids', req: true, help: '1, 2, 3, ...' }] },
    ] },
    { key: 'economy', name: 'Economy', emo: '💰', ops: [
      { key: 'grant-robux', title: 'Robux Grant', sub: 'Add or remove Robux from accounts.', desc: 'Adjusts the Robux balance of one or more accounts. Use a negative amount to remove Robux. Each change is written to the account\'s transaction history as a Roblox admin adjustment.', write: true, roles: [ADMIN, 'toolbox.economy'],
        fields: [{ k: 'userIds', label: 'User IDs (comma-separated)', type: 'ids', req: true }, { k: 'amount', label: 'Amount (R$)', type: 'number', req: true, help: 'Negative to remove' }, { k: 'reason', label: 'Reason', req: true, help: 'Shown in the user\'s transactions' }] },
      { key: 'plus-membership', title: 'Roblox Plus Membership', sub: 'Start or end Roblox Plus for accounts.', desc: 'Starts Roblox Plus for accounts (free, renews monthly with the 450 Robux stipend) or ends it immediately.', write: true, roles: [ADMIN, 'toolbox.economy'],
        fields: [{ k: 'userIds', label: 'User IDs (comma-separated)', type: 'ids', req: true }, { k: 'mode', label: 'Action', type: 'select', options: [['grant', 'Start Roblox Plus'], ['revoke', 'End Roblox Plus']] }] },
      { key: 'create-redeem-codes', title: 'Create Redeem Codes', sub: 'Make codes players can redeem for Robux or an item.', desc: 'Pick what the code gives (Robux or an item), how many players can redeem it, and its name. "One named code" makes a single code with the name you type (for example ryzonrobux) that the chosen number of players can each redeem once. "Several different random codes" makes that many unique random codes, each redeemable by the chosen number of players (usually 1).', write: true, roles: [ADMIN, 'toolbox.economy'],
        fields: [{ k: 'mode', label: 'Code type', type: 'select', options: [['named', 'One named code (you choose the name)'], ['random', 'Several different random codes']] },
          { k: 'name', label: 'Code name (what players type)', req: true, help: '4 to 32 letters or digits, e.g. ryzonrobux', show: v => v.mode !== 'random' },
          { k: 'count', label: 'Number of random codes', type: 'number', help: '1 to 200', show: v => v.mode === 'random' },
          { k: 'type', label: 'Reward', type: 'select', options: [['robux', 'Robux'], ['item', 'Item (asset or bundle)']] },
          { k: 'robux', label: 'Robux amount (R$)', type: 'number', help: 'For a Robux code', show: v => v.type !== 'item' }, { k: 'itemId', label: 'Item ID', type: 'number', help: 'For an item code', show: v => v.type === 'item' },
          { k: 'quantity', label: 'Quantity', type: 'number', help: 'How many players can redeem each code (default 1)' },
          { k: 'requirement', label: 'Who can redeem', type: 'select', options: [['everyone', 'Everyone'], ['verified', 'Verified accounts (verified badge)'], ['staff', 'Staff only']].concat([5, 10, 20, 50, 100, 250, 500, 1000].map(d => ['donor:' + d * 100, `Donators $${d}+`])) },
          { k: 'expiresInDays', label: 'Expires in (days)', type: 'number', help: 'Empty = never' }, { k: 'note', label: 'Note', help: 'Only visible here' }] },
      { key: 'redeem-codes', title: 'Redeem Codes', sub: 'Look up codes and how often they were used.', desc: 'Lists recently created redeem codes with their use counts. Click a code to see who redeemed it.', roles: [ADMIN, 'toolbox.economy'],
        rowHref: row => `/economy-tools/redeem-code-users?code=${encodeURIComponent(row[0])}&run=1`,
        fields: [{ k: 'search', label: 'Code or note contains' }] },
      { key: 'redeem-code-users', title: 'Code Redeemers', sub: 'See who redeemed a code, in order.', desc: 'Lists everyone who redeemed one code, first to last.', roles: [ADMIN, 'toolbox.economy'],
        fields: [{ k: 'code', label: 'Code', req: true }] },
      { key: 'delete-redeem-code', title: 'Delete Redeem Code', sub: 'Remove a code so it can no longer be redeemed.', desc: 'Deletes a redeem code.', write: true, roles: [ADMIN, 'toolbox.economy'],
        fields: [{ k: 'code', label: 'Code', req: true }] },
      { key: 'transactions', title: 'User/Group Transactions', sub: 'Search the Robux ledger of a user or group.', desc: 'Search the Robux transactions of a user or a group, with optional filters.', roles: [ADMIN, 'toolbox.economy', 'toolbox.account_integrity'],
        fields: [{ k: 'userId', label: 'User ID', type: 'number' }, { k: 'groupId', label: 'Group ID', type: 'number' }, { k: 'otherPartyId', label: 'Other Party ID', type: 'number' },
          { k: 'kind', label: 'Transaction', type: 'select', options: [['any', 'Any'], ['Purchase', 'Purchase'], ['Sale', 'Sale'], ['CurrencyPurchase', 'Currency Purchase'], ['PremiumStipend', 'Premium Stipend'], ['GroupPayout', 'Group Payout'], ['Adjustment', 'Roblox admin / Adjustment'], ['Trade', 'Trade'], ['ResalePurchase', 'Resale Purchase'], ['ResaleSale', 'Resale Sale']] },
          { k: 'assetName', label: 'Asset Name' }, { k: 'start', label: 'Start Date', type: 'date' }, { k: 'end', label: 'End Date', type: 'date' }, { k: 'min', label: 'Min Amount', type: 'number' }, { k: 'max', label: 'Max Amount', type: 'number' }] },
    ] },
    { key: 'assets', name: 'Asset Tools', emo: '🎩', ops: [
      { key: 'asset-copy', title: 'Asset Copy', sub: 'Copy Roblox catalog assets into the Marketplace.', desc: 'Copies one or more Roblox assets (hats, clothing, faces, gear, body parts, accessories, emotes, animations...) into this site\'s Marketplace by asset ID. Name, description and type come from Roblox; the 3D content is fetched by the rendering service.', write: true, roles: [ADMIN, 'toolbox.marketplace'],
        alert: 'Assets are read from Roblox when this operation runs. Each Roblox asset is copied once unless duplicates are allowed.',
        fields: [{ k: 'robloxAssetIds', label: 'Roblox Asset IDs (comma-separated)', type: 'ids', req: true, help: 'e.g. 1365767, 1031429' }, { k: 'name', label: 'Name override', help: 'Single asset only; empty uses the Roblox name' }, { k: 'description', label: 'Description override', type: 'textarea', help: 'Single asset only' },
          { k: 'price', label: 'Price (R$)', type: 'number', help: 'Empty = off sale; 0 = free' }, { k: 'limited', label: 'Limited', type: 'select', options: [['none', 'Not limited'], ['limited', 'Limited'], ['limitedu', 'Limited U (serialized)']] },
          { k: 'quantity', label: 'Stock quantity', type: 'number', help: 'Required for Limited U; optional for Limited (empty = no stock limit)', show: v => v.limited === 'limitedu' || v.limited === 'limited' },
          { k: 'offsaleHours', label: 'Sale timer (hours)', type: 'number', help: 'Goes off sale this many hours from now; empty = no timer' }, { k: 'creatorUserId', label: 'Creator user ID', type: 'number', help: 'Defaults to 1' }, { k: 'allowDuplicate', label: 'Allow copying an asset again', type: 'check' }] },
      { key: 'face-upload', title: 'Classic Face Upload', sub: 'Make a classic face from a PNG.', desc: 'Creates a classic face (a Face item, like Roblox\'s own classic faces) from a transparent PNG up to 1024 × 1024. The creator gets a copy; it can be worn on the site and in games.', write: true, roles: [ADMIN, 'toolbox.marketplace'],
        fields: [{ k: 'file', label: 'Face PNG', type: 'file', accept: 'image/png', req: true, help: 'Transparent PNG, up to 1024 × 1024 and 4 MB' }, { k: 'name', label: 'Name', req: true }, { k: 'description', label: 'Description', type: 'textarea' },
          { k: 'price', label: 'Price (R$)', type: 'number', help: 'Empty = off sale; 0 = free' }, { k: 'limited', label: 'Limited', type: 'select', options: [['none', 'Not limited'], ['limited', 'Limited'], ['limitedu', 'Limited U (serialized)']] },
          { k: 'quantity', label: 'Stock quantity', type: 'number', help: 'Required for Limited U; optional for Limited (empty = no stock limit)', show: v => v.limited === 'limitedu' || v.limited === 'limited' },
          { k: 'offsaleHours', label: 'Sale timer (hours)', type: 'number', help: 'Goes off sale this many hours from now; empty = no timer' }, { k: 'creatorUserId', label: 'Creator user ID', type: 'number', help: 'Defaults to 1' }] },
      { key: 'ugc-upload', title: 'Custom UGC Upload', sub: 'Post your own accessory from a .rbxm file.', desc: 'Puts your own accessory model (.rbxm saved from Roblox Studio) in the catalog straight away. To copy something that is already on Roblox, use EZ Imports.', write: true, roles: [ADMIN, 'toolbox.marketplace'],
        fields: [{ k: 'file', label: 'Model (.rbxm or .rbxmx)', type: 'file', accept: '.rbxm,.rbxmx', req: true, help: 'In Studio: right-click the accessory, Save to File. Up to 5 MB' }, { k: 'assetType', label: 'Item type', type: 'select', options: [['Hat','Hat'],['HairAccessory','Hair'],['FaceAccessory','Face accessory'],['NeckAccessory','Neck'],['ShoulderAccessory','Shoulder'],['FrontAccessory','Front'],['BackAccessory','Back'],['WaistAccessory','Waist'],['TShirtAccessory','3D T-shirt'],['ShirtAccessory','3D shirt'],['PantsAccessory','3D pants'],['JacketAccessory','Jacket'],['SweaterAccessory','Sweater'],['ShortsAccessory','Shorts'],['DressSkirtAccessory','Dress or skirt'],['EyebrowAccessory','Eyebrows'],['EyelashAccessory','Eyelashes']] }, { k: 'name', label: 'Name', req: true }, { k: 'description', label: 'Description', type: 'textarea' },
          { k: 'price', label: 'Price (R$)', type: 'number', help: 'Empty = off sale; 0 = free' }, { k: 'limited', label: 'Limited', type: 'select', options: [['none', 'Not limited'], ['limited', 'Limited'], ['limitedu', 'Limited U (serialized)']] },
          { k: 'quantity', label: 'Stock quantity', type: 'number', help: 'Required for Limited U; optional for Limited (empty = no stock limit)', show: v => v.limited === 'limitedu' || v.limited === 'limited' },
          { k: 'offsaleHours', label: 'Sale timer (hours)', type: 'number', help: 'Goes off sale this many hours from now; empty = no timer' }, { k: 'creatorUserId', label: 'Creator user ID', type: 'number', help: 'Defaults to 1' }] },
      { key: 'background-copy', title: 'Profile Background Copy', sub: 'Copy Roblox profile backgrounds, and put one on a profile.', desc: 'Copies profile backgrounds by Roblox asset ID (or those listed on a Roblox user\'s avatar). With a user ID to equip, that user\'s profile shows the first one.', write: true, roles: [ADMIN, 'toolbox.marketplace'],
        fields: [{ k: 'robloxAssetIds', label: 'Background asset IDs (comma-separated)', type: 'ids', help: 'e.g. 121199209890990' }, { k: 'robloxUserId', label: 'Roblox user ID', type: 'number', help: 'Copies the backgrounds Roblox lists for this user' },
          { k: 'equipUserId', label: 'Show on user ID', type: 'number', help: 'A user of this site' }, { k: 'price', label: 'Price (R$)', type: 'number', help: 'Empty = off sale' }, { k: 'offsaleHours', label: 'Sale timer (hours)', type: 'number', help: 'Goes off sale this many hours from now; empty = no timer' }, { k: 'name', label: 'Name override', help: 'Single background only' }, { k: 'description', label: 'Description override', type: 'textarea', help: 'Single background only' }, { k: 'creatorUserId', label: 'Creator user ID', type: 'number', help: 'Defaults to 1' }] },
      { key: 'bundle-copy', title: 'Bundle Copy', sub: 'Copy a Roblox bundle with all of its parts.', desc: 'Copies a Roblox bundle (packages, animation packs, heads) by bundle ID: every part that isn\'t on the site yet is copied, then the bundle is created from them.', write: true, roles: [ADMIN, 'toolbox.marketplace'],
        fields: [{ k: 'robloxBundleId', label: 'Roblox Bundle ID', type: 'number', req: true, help: 'e.g. 192' }, { k: 'name', label: 'Name override' }, { k: 'price', label: 'Price (R$)', type: 'number', help: 'Empty = off sale' }, { k: 'description', label: 'Description override', type: 'textarea' }, { k: 'offsaleHours', label: 'Sale timer (hours)', type: 'number', help: 'Goes off sale this many hours from now; empty = no timer' }, { k: 'creatorUserId', label: 'Creator user ID', type: 'number', help: 'Defaults to you' }, { k: 'allowDuplicate', label: 'Allow copying a bundle again', type: 'check' }] },
      { key: 'item-lookup', title: 'Item Lookup', sub: 'Find Marketplace items by ID, source asset or name.', desc: 'Find Marketplace items and bundles by item ID, the Roblox asset they were copied from, or name.', roles: [ADMIN, 'toolbox.marketplace', 'toolbox.moderators'],
        fields: [{ k: 'query', label: 'Item ID or name', req: true }] },
      { key: 'item-sale', title: 'Item Sale Settings', sub: 'Price, limited status, stock, sale timer, rename or take an item off sale.', desc: 'Sets an item\'s price (empty takes it off sale), whether it is limited, and optionally its name and description. Making an item not limited turns every copy into a normal one: serials and resale listings go away.', write: true, roles: [ADMIN, 'toolbox.marketplace'],
        fields: [{ k: 'itemId', label: 'Item ID', type: 'number', req: true }, { k: 'price', label: 'Price (R$)', type: 'number', help: 'Empty = off sale' },
          { k: 'limited', label: 'Limited', type: 'select', options: [['keep', 'Keep as it is'], ['none', 'Not limited'], ['limited', 'Limited'], ['limitedu', 'Limited U (serialized)']] },
          { k: 'quantity', label: 'Stock quantity', type: 'number', help: 'Total copies, owned ones included. Required for Limited U; for Limited, empty = no stock limit', show: v => v.limited === 'limitedu' || v.limited === 'limited' },
          { k: 'offsaleHours', label: 'Sale timer (hours)', type: 'number', help: 'Goes off sale this many hours from now (decimals ok); 0 removes the timer; empty keeps it' }, { k: 'name', label: 'Name' }, { k: 'description', label: 'Description', type: 'textarea' }] },
      { key: 'asset-takedown', title: 'Asset Takedown', sub: 'Remove items from the Marketplace and avatars.', desc: 'Takes items down: they leave the Marketplace, can no longer be bought and are removed from every avatar wearing them. Owners keep their copies until restored or revoked.', write: true, roles: [ADMIN, 'toolbox.moderators'],
        fields: [{ k: 'itemIds', label: 'Item IDs (comma-separated)', type: 'ids', req: true }, { k: 'reason', label: 'Reason', req: true }] },
      { key: 'asset-restore', title: 'Asset Restore', sub: 'Bring taken-down items back.', desc: 'Restores taken-down items and bundles to the Marketplace.', write: true, roles: [ADMIN, 'toolbox.moderators'],
        fields: [{ k: 'itemIds', label: 'Item IDs (comma-separated)', type: 'ids', req: true }, { k: 'reason', label: 'Reason' }] },
      { key: 'collectible-audit', title: 'Collectible Audit', sub: 'Every copy of a limited item and its owner.', desc: 'Lists every copy of an item with its serial number, owner and resale status, plus RAP and remaining stock.', roles: [ADMIN, 'toolbox.economy', 'toolbox.marketplace'],
        fields: [{ k: 'itemId', label: 'Item ID', type: 'number', req: true }] },
    ] },
    { key: 'inventory', name: 'User Assets', emo: '🎒', ops: [
      { key: 'user-assets', title: 'User Assets', sub: 'Everything an account owns.', desc: 'Lists every item and bundle an account owns, with user asset IDs and serials.', roles: [ADMIN, 'toolbox.account_integrity'],
        fields: [{ k: 'userId', label: 'User ID', type: 'number', req: true }] },
      { key: 'grant-item', title: 'Grant Item', sub: 'Give an item to accounts.', desc: 'Grants an item to one or more accounts. Limited U items get the next serial numbers, up to the item\'s stock.', write: true, roles: [ADMIN, 'toolbox.marketplace'],
        fields: [{ k: 'itemId', label: 'Item ID', type: 'number', req: true }, { k: 'userIds', label: 'User IDs (comma-separated)', type: 'ids', req: true }] },
      { key: 'revoke-item', title: 'Revoke Item', sub: 'Remove copies from inventories.', desc: 'Removes copies by user asset ID (see User Assets). The copies are also taken off avatars and out of open trades.', write: true, roles: [ADMIN, 'toolbox.marketplace'],
        fields: [{ k: 'userAssetIds', label: 'User Asset IDs (comma-separated)', type: 'ids', req: true }] },
      { key: 'asset-transfer', title: 'Asset Transfer', sub: 'Move a copy to another account.', desc: 'Moves one copy (by user asset ID) to another account, e.g. to return a stolen limited.', write: true, roles: [ADMIN, 'toolbox.economy'],
        fields: [{ k: 'userAssetId', label: 'User Asset ID', type: 'number', req: true }, { k: 'toUserId', label: 'Recipient user ID', type: 'number', req: true }] },
    ] },
    { key: 'experiences', name: 'Experiences & Badges', emo: '🎮', ops: [
      { key: 'universe-status', title: 'Universe Status', sub: 'Look up experiences and set them public or private.', desc: 'Look up experiences by universe ID or name, and make one public or private.', write: true, roles: [ADMIN, 'toolbox.moderators'],
        fields: [{ k: 'universeId', label: 'Universe ID', type: 'number' }, { k: 'query', label: 'Name', help: 'Used when no universe ID is given' }, { k: 'set', label: 'Change status', type: 'select', options: [['none', 'Don\'t change'], ['public', 'Public'], ['private', 'Private']] }] },
      { key: 'create-badge', title: 'Create Badge', sub: 'Add a badge to an experience.', desc: 'Creates a badge for an experience. The icon is a Roblox image asset ID.', write: true, roles: [ADMIN],
        fields: [{ k: 'universeId', label: 'Universe ID', type: 'number', req: true }, { k: 'name', label: 'Name', req: true }, { k: 'description', label: 'Description', type: 'textarea' }, { k: 'iconImageAssetId', label: 'Icon image asset ID', type: 'number', help: 'A Roblox image (Image asset type)' }] },
      { key: 'award-badge', title: 'Award Badge', sub: 'Award a badge to accounts.', desc: 'Awards a badge to one or more accounts (accounts that already have it are skipped).', write: true, roles: [ADMIN],
        fields: [{ k: 'badgeId', label: 'Badge ID', type: 'number', req: true }, { k: 'userIds', label: 'User IDs (comma-separated)', type: 'ids', req: true }] },
      { key: 'badge-scrub', title: 'Badge and Game Pass Scrub', sub: 'Edit, scrub or disable a badge.', desc: 'Edits a badge\'s name and description, scrubs it (replaces its text with "[ Content Deleted ]" and removes its icon), or enables/disables it.', write: true, roles: [ADMIN, 'toolbox.moderators'],
        fields: [{ k: 'badgeId', label: 'Badge ID', type: 'number', req: true }, { k: 'scrub', label: 'Scrub content', type: 'check' }, { k: 'name', label: 'Name' }, { k: 'description', label: 'Description', type: 'textarea' }, { k: 'enabled', label: 'Enabled', type: 'select', options: [['keep', 'Don\'t change'], ['enable', 'Enable'], ['disable', 'Disable']] }] },
    ] },
    { key: 'messages', name: 'Messages', emo: '✉️', ops: [
      { key: 'send-message', title: 'Send System Message', sub: 'Send an inbox message from Roblox.', desc: 'Sends a message from "Roblox" to the inbox of the given accounts, or of every account.', write: true, roles: [ADMIN, 'toolbox.comms'],
        fields: [{ k: 'audience', label: 'Recipients', type: 'select', options: [['users', 'Specific users'], ['all', 'Every account']] }, { k: 'userIds', label: 'User IDs (comma-separated)', type: 'ids', show: v => v.audience !== 'all' },
          { k: 'subject', label: 'Subject', req: true }, { k: 'body', label: 'Message', type: 'textarea', req: true }] },
      { key: 'user-messages', title: 'User Messages', sub: 'An account\'s inbox.', desc: 'Lists the system messages in an account\'s inbox, with read and archive state.', roles: [ADMIN, 'toolbox.account_integrity'],
        fields: [{ k: 'userId', label: 'User ID', type: 'number', req: true }] },
    ] },
    { key: 'general', name: 'General Tools', emo: '🔧', ops: [
      { key: 'group-lookup', title: 'Group Search', sub: 'Find communities by ID or name.', desc: 'Find communities by group ID or name: owner, members, funds and verification.', roles: [ADMIN, 'toolbox.account_integrity'],
        fields: [{ k: 'query', label: 'Group ID or name', req: true }] },
    ] },
    { key: 'administration', name: 'Administration', emo: '⚙️', last: true, ops: [
      { key: 'maintenance-mode', title: 'Maintenance Mode', sub: 'Take the site offline for maintenance.', desc: 'While maintenance mode is on, every page shows the "We\'ll Be Back Soon" offline page and the API refuses requests, so nobody can browse, trade or join games. Toolbox staff are not affected: sign in on the main site\'s login page to keep using it. Running game servers keep working. Choose "Show status" to check without changing anything.', write: true, roles: [ADMIN],
        fields: [{ k: 'mode', label: 'Action', type: 'select', options: [['status', 'Show status'], ['on', 'Enable maintenance mode'], ['off', 'Disable maintenance mode']] }] },
      { key: 'toolbox-access', title: 'Toolbox Access', sub: 'Grant or remove Safety Toolbox access.', desc: 'Grants or removes an account\'s access to the Safety Toolbox. Removing access signs the account out.', write: true, roles: [ADMIN],
        fields: [{ k: 'userId', label: 'User ID', type: 'number', req: true }, { k: 'mode', label: 'Access', type: 'select', options: [['grant', 'Grant access'], ['revoke', 'Remove access']] },
          { k: 'department', label: 'Department', type: 'select', show: v => v.mode !== 'revoke', options: [['', 'Choose a department'], ['admins','Administrators (everything)'],['moderators','Moderators'],['account_integrity','Account Integrity'],['creator_relations','Creator Relations'],['economy','Economy'],['marketplace','Marketplace'],['comms','Communications'],['assetmods','Asset Mods']] },
          { k: 'department2', label: 'Second department (optional)', type: 'select', options: [['', 'None'], ...[['admins','Administrators (everything)'],['moderators','Moderators'],['account_integrity','Account Integrity'],['creator_relations','Creator Relations'],['economy','Economy'],['marketplace','Marketplace'],['comms','Communications'],['assetmods','Asset Mods']].slice(1)], show: v => v.mode !== 'revoke' }] },
      { key: 'audit-log', title: 'Audit Trail Viewer', sub: 'Every action taken in the Toolbox.', desc: 'Every operation that changed something, who ran it and on what. If it\'s not in the audit, it didn\'t happen.', roles: [ADMIN],
        fields: [{ k: 'adminUserId', label: 'Agent user ID', type: 'number' }, { k: 'action', label: 'Operation key', help: 'e.g. grant-robux' }, { k: 'targetType', label: 'Target type', type: 'select', options: [['any', 'Any'], ['User', 'User'], ['Group', 'Group'], ['CatalogItem', 'Item'], ['UserAsset', 'User asset'], ['Badge', 'Badge'], ['Universe', 'Universe'], ['GroupImage', 'Group image'], ['System', 'System']] }, { k: 'targetId', label: 'Target ID', type: 'number' }] },
    ] },
  ];

  // ---------- ported Toolbox operations (POST /__admin/api/ops/{op}; same server handlers as before) ----------
  // Each Toolbox category is one panel module; its ops open at /<module>/<op>.
  const CAT_MODS = {
    account: { key: 'account-tools', title: 'Account tools', section: 'People', icon: 'tool', order: 50 },
    economy: { key: 'economy-tools', title: 'Economy tools', section: 'Economy', icon: 'tool', order: 50 },
    assets: { key: 'catalog-tools', title: 'Catalog tools', section: 'Catalog', icon: 'tag', order: 10 },
    inventory: { key: 'inventory-tools', title: 'Inventory tools', section: 'Catalog', icon: 'box', order: 20 },
    experiences: { key: 'experience-tools', title: 'Experiences & badges', section: 'Community', icon: 'gamepad', order: 40 },
    messages: { key: 'message-tools', title: 'System messages', section: 'Community', icon: 'mail', order: 30 },
    general: { key: 'group-tools', title: 'Groups', section: 'Community', icon: 'users', order: 50 },
    administration: { key: 'admin-tools', title: 'Administration', section: 'Administration', icon: 'settings', order: 10 },
  };
  const opRoles = o => o.roles.map(r => r.replace('toolbox.', '')).filter(r => r !== 'admins');
  const opAllowed = o => can(opRoles(o)); // [] = admins only, like the server's OpRoles
  const OPS = {};
  for (const c of CATS) for (const o of c.ops) OPS[o.key] = { ...o, cat: c, mod: CAT_MODS[c.key].key };
  // Writes that remove, punish or move value get the red confirm button.
  const DANGER = /moderate-user|asset-takedown|revoke-item|toolbox-access|grant-robux|asset-transfer|delete-redeem-code|maintenance-mode|send-message|rename-user|plus-membership|item-sale|lift-moderation|badge-scrub|verified-badge|ugc-whitelist|reset-password/;

  const lastResult = {}, lastValues = {};
  function opField(f, v) {
    const id = 'op-' + f.k, val = v ?? '';
    const help = f.help ? `<div class="help" id="${id}-h">${esc(f.help)}</div>` : '';
    const desc = f.help ? `aria-describedby="${id}-h"` : '';
    if (f.type === 'check') return `<div class="rz-field" data-k="${f.k}"><label class="rz-check"><input type="checkbox" name="${f.k}" ${val === 'true' ? 'checked' : ''}> ${esc(f.label)}</label>${help}</div>`;
    let input;
    if (f.type === 'file') input = `<input class="rz-input" id="${id}" type="file" accept="${esc(f.accept || '')}" data-file="${f.k}" ${desc}><input type="hidden" name="${f.k}" value="">`;
    else if (f.type === 'select') input = `<select class="rz-input" id="${id}" name="${f.k}" ${desc}>${f.options.map(([o, t]) => `<option value="${esc(o)}" ${String(val) === o ? 'selected' : ''}>${esc(t)}</option>`).join('')}</select>`;
    else if (f.type === 'textarea' || f.type === 'ids') input = `<textarea class="rz-input" id="${id}" name="${f.k}" rows="${f.type === 'ids' ? 2 : 4}" ${desc}>${esc(val)}</textarea>`;
    else input = `<input class="rz-input" id="${id}" name="${f.k}" type="${f.type === 'date' ? 'date' : f.type === 'password' ? 'password' : 'text'}" ${f.type === 'number' ? 'inputmode="numeric"' : ''} value="${f.type === 'password' ? '' : esc(val)}" autocomplete="${f.type === 'password' ? 'new-password' : 'off'}" ${desc}>`;
    return `<div class="rz-field" data-k="${f.k}"><label for="${id}">${esc(f.label)}${f.req ? ' <span aria-hidden="true" style="color:var(--rz-danger)">*</span>' : ''}</label>${input}${help}</div>`;
  }
  const formValues = form => { const v = {}; form.querySelectorAll('[name]').forEach(i => { v[i.name] = i.type === 'checkbox' ? String(i.checked) : i.value; }); return v; };

  // Result cells: ids link to the panel's own pages where one exists, otherwise to the main site.
  function opCell(col, val) {
    if (val === null || val === undefined || val === '') return '';
    if (typeof val === 'boolean') return val ? '<span class="rz-badge green">yes</span>' : '<span class="rz-badge">no</span>';
    const ext = (href, text) => `<a href="${esc(href)}" target="_blank" rel="noopener">${esc(text)} ${icon('external', '').replace('rz-ico', 'rz-ico" style="width:13px;height:13px')}</a>`;
    if (/^(userid|user_id|owner_id|owner|member|from|to|agent_id|admin_id|creator_id|uploader_id)$/.test(col) && /^\d+$/.test(val)) return user(val);
    if (/^(item_id|catalog_item_id)$/.test(col) && /^\d+$/.test(val)) return item(val);
    if (/^(code|key|user_asset_id|userassetid|serial_id)$/.test(col)) return `<span class="rz-mono">${esc(val)}</span>${copyHtml(String(val), col.replace(/_/g, ' '))}`;
    if (col === 'bundle_id') return ext(`${MAIN}/bundles/${val}`, val);
    if (col === 'badge_id') return ext(`${MAIN}/badges/${val}`, val);
    if (col === 'group_id') return ext(`${MAIN}/communities/${val}/group`, val);
    if (col === 'root_place') return ext(`${MAIN}/games/${val}`, val);
    if (col === 'link') return ext(MAIN + val, val);
    if (col === 'source_asset' && /^\d+$/.test(val)) return ext(`https://www.roblox.com/catalog/${val}`, val);
    return esc(val);
  }

  function mountTools(catKey, el, a) {
    const cat = CATS.find(c => c.key === catKey), meta = CAT_MODS[catKey];
    const ops = cat.ops.filter(opAllowed);
    const key = a.params[0];
    const op = key ? OPS[key] : null;
    if (key && (!op || op.cat !== cat)) return a.go('/' + meta.key);
    el.innerHTML = `<div class="rz-page-head"><div><h1>${esc(meta.title)}</h1><p>${esc(cat.name)} · ${ops.length} tool${ops.length === 1 ? '' : 's'}. Changes are recorded in the audit log.</p></div></div>
      ${op ? `<a class="rz-btn sm ghost rz-op-back" href="/${meta.key}" data-link style="margin:-8px 0 10px">← All ${esc(meta.title.toLowerCase())}</a>` : ''}
      <div class="rz-split ${op ? 'has-op' : ''}"><div class="rz-card rz-oplist" style="padding:8px" role="navigation" aria-label="${esc(meta.title)}">${ops.map(o => `<a href="/${meta.key}/${o.key}" data-link class="${o === op ? 'sel' : ''}" ${o === op ? 'aria-current="page"' : ''}><b>${esc(o.title)} ${o.write ? '' : '<span class="rz-badge" style="height:18px;font-size:11px">read</span>'}</b><span>${esc(o.sub)}</span></a>`).join('')}</div><div id="op-main"></div></div>`;
    const main = el.querySelector('#op-main');
    if (!op) { main.innerHTML = `<div class="rz-card rz-empty">${icon('tool')}<div style="margin-top:8px">Pick a tool on the left.</div></div>`; return; }
    if (!opAllowed(op)) { main.innerHTML = `<div class="rz-card rz-empty">Your department can't use ${esc(op.title)}.</div>`; return; }
    a.title(op.title);
    const roles = op.roles.map(r => r.replace('toolbox.', ''));
    main.innerHTML = `<div class="rz-stack"><div class="rz-card"><div class="rz-row" style="justify-content:space-between"><h2 style="font-size:18px">${esc(op.title)}</h2>${op.write ? '<span class="rz-badge amber">Changes live data</span>' : '<span class="rz-badge">Read only</span>'}</div>
        <p class="rz-muted" style="margin:8px 0 12px">${esc(op.desc)}</p>${op.alert ? `<div class="rz-alert warn" style="margin-bottom:12px">${esc(op.alert)}</div>` : ''}
        <div class="rz-row rz-small"><span class="rz-faint">Allowed:</span>${roles.map(r => `<span class="rz-badge ${r === 'admins' ? 'blue' : ''}">${esc(r)}</span>`).join('')}</div></div>
      <div class="rz-card"><div class="rz-tabs" role="tablist"><button role="tab" data-tab="run">${op.write ? 'Run' : 'Search'}</button><button role="tab" data-tab="results">Results</button><button role="tab" data-tab="history">My history</button></div><div id="tab"></div></div></div>`;
    const tab = main.querySelector('#tab');
    const show = t => { main.querySelectorAll('[data-tab]').forEach(b => { b.classList.toggle('on', b.dataset.tab === t); b.setAttribute('aria-selected', String(b.dataset.tab === t)); }); ({ run: showRun, results: showResults, history: showHistory })[t](); };
    main.querySelectorAll('[data-tab]').forEach(b => b.addEventListener('click', () => show(b.dataset.tab)));

    // Prefill from the URL (?query=123&run=1), so other pages and search can deep-link into a tool.
    const pre = {}; let autorun = a.query.get('run') === '1';
    for (const f of op.fields) if (a.query.has(f.k)) pre[f.k] = a.query.get(f.k);
    if (Object.keys(pre).length) lastValues[op.key] = { ...(lastValues[op.key] || {}), ...pre };
    if (op.write) autorun = false; // never run a write from a link
    if (!op.write && !op.fields.some(f => f.req) && !lastResult[op.key]) autorun = true; // e.g. audit log, redeem codes

    async function execute(v) {
      const payload = {}; op.fields.forEach(f => { if (!f.show || f.show(v)) payload[f.k] = v[f.k]; });
      if (op.write) {
        const lines = op.fields.filter(f => (!f.show || f.show(v)) && f.type !== 'file' && String(v[f.k] ?? '').trim() !== '' && v[f.k] !== 'false')
          .map(f => `${f.label}: ${f.type === 'select' ? (f.options.find(o => o[0] === v[f.k])?.[1] ?? v[f.k]) : String(v[f.k]).slice(0, 300)}`);
        if (!await confirm(`${op.title} will change live data:\n\n${lines.join('\n')}\n\nThis is recorded in the audit log.`, { title: `Run ${op.title}?`, ok: 'Run', danger: DANGER.test(op.key) })) return false;
      }
      try { lastResult[op.key] = await request('ops/' + op.key, payload); }
      catch (err) { lastResult[op.key] = { status: 'error', message: err.message, columns: [], rows: [] }; }
      if (lastResult[op.key].status === 'success' && op.write) toast(lastResult[op.key].message || 'Done.', 'success');
      show('results'); return true;
    }

    function showRun() {
      const saved = lastValues[op.key] || {};
      tab.innerHTML = `<form class="rz-form" id="opform" novalidate>${op.fields.map(f => opField(f, saved[f.k])).join('')}
        <div class="rz-form-actions"><button type="button" class="rz-btn ghost" id="op-reset">Reset</button><button type="submit" class="rz-btn rz-btn-primary" id="op-exec">${op.write ? 'Run' : 'Search'}</button></div></form>`;
      const form = tab.querySelector('#opform');
      const vis = () => { const v = formValues(form); op.fields.forEach(f => { if (f.show) { const x = form.querySelector(`[data-k="${f.k}"]`); if (x) x.hidden = !f.show(v); } }); };
      form.addEventListener('change', vis); vis();
      form.querySelectorAll('input[data-file]').forEach(i => i.addEventListener('change', () => {
        const hidden = form.querySelector(`input[type=hidden][name="${i.dataset.file}"]`), file = i.files?.[0];
        if (!file) { hidden.value = ''; return; }
        const r = new FileReader(); r.onload = () => { hidden.value = String(r.result).replace(/^data:[^,]*,/, ''); }; r.readAsDataURL(file); // the panel posts JSON: files go as base64
      }));
      tab.querySelector('#op-reset').onclick = () => { lastValues[op.key] = {}; showRun(); };
      form.addEventListener('submit', async e => {
        e.preventDefault(); const v = formValues(form); lastValues[op.key] = v;
        let bad = null;
        op.fields.forEach(f => { const x = form.querySelector(`[data-k="${f.k}"]`); const miss = f.req && !(v[f.k] || '').trim() && (!f.show || f.show(v)); x?.classList.toggle('err', miss); if (miss && !bad) bad = x; });
        if (bad) { bad.querySelector('input, textarea, select')?.focus(); return; }
        const btn = tab.querySelector('#op-exec'); btn.disabled = true; btn.innerHTML = '<span class="rz-spin" style="width:14px;height:14px"></span> Working…';
        if (!await execute(v)) { btn.disabled = false; btn.textContent = op.write ? 'Run' : 'Search'; }
      });
    }

    function showResults() {
      const r = lastResult[op.key];
      if (!r) { tab.innerHTML = `<div class="rz-empty">Run the tool to see results here.</div>`; return; }
      const sort = { key: null, dir: 'asc' };
      const draw = () => {
        const ok = r.status === 'success';
        let rows = r.rows.map(x => Object.fromEntries(r.columns.map((c, i) => [i, x[i]])));
        if (sort.key !== null) { const i = +sort.key, d = sort.dir === 'asc' ? 1 : -1; rows.sort((p, q) => (typeof p[i] === 'number' && typeof q[i] === 'number' ? p[i] - q[i] : String(p[i] ?? '').localeCompare(String(q[i] ?? ''), undefined, { numeric: true })) * d); }
        tab.innerHTML = `<div class="rz-alert ${ok ? 'success' : 'error'}" role="status" style="margin-bottom:12px"><div><b>${ok ? 'Success' : 'Error'}</b> · ${esc(r.message)}</div></div>`;
        if (r.columns.length) {
          const t = table(r.columns.map((c, i) => ({ key: String(i), label: c.replace(/_/g, ' '), sort: true, num: rows.some(x => typeof x[i] === 'number') && !/id|serial|root_place|link/.test(c), cls: rows.some(x => typeof x[i] === 'string' && x[i].length > 48) ? 'long' : '', render: x => op.rowHref && i === 0 ? `<a href="${esc(op.rowHref(x))}" data-link>${opCell(c, x[i]).replace(/<button.*/s, '')}</a>${copyHtml(String(x[i]), c)}` : opCell(c, x[i]) })),
            rows, { onRow: op.rowHref && (x => go(op.rowHref(x))), sort: sort.key === null ? null : sort, empty: 'No rows.', onSort: k => { sort.dir = sort.key === k && sort.dir === 'asc' ? 'desc' : 'asc'; sort.key = k; draw(); } });
          const card = h('<div style="border:1px solid var(--rz-line);border-radius:var(--rz-radius-sm);overflow:hidden"></div>'); card.append(t, h(`<div class="rz-pager"><span>${rows.length.toLocaleString()} row${rows.length === 1 ? '' : 's'}</span></div>`));
          tab.append(card);
        }
      };
      draw();
    }

    async function showHistory() {
      loading(tab);
      try {
        const { data } = await request('history?op=' + encodeURIComponent(op.key));
        tab.replaceChildren(data.length ? table([{ key: 'createdAt', label: 'When', render: d => when(d.createdAt) }, { key: 'target', label: 'Target', render: d => d.targetType === 'User' && d.targetId ? user(d.targetId) : d.targetType === 'CatalogItem' && d.targetId ? item(d.targetId) : esc(d.targetType + ' ' + d.targetId) }, { key: 'details', label: 'Details', cls: 'long' }], data)
          : h(`<div class="rz-empty">${op.write ? 'You haven\'t run this tool yet.' : 'Read-only tools aren\'t recorded in your history.'}</div>`));
      } catch (e) { fail(tab, e); }
    }

    if (autorun) { const v = { ...(lastValues[op.key] || {}) }; op.fields.forEach(f => { if (v[f.k] === undefined) v[f.k] = f.type === 'select' ? f.options[0][0] : ''; }); show('run'); execute(v); }
    else show(lastResult[op.key] && !Object.keys(pre).length ? 'results' : 'run');
  }

  for (const c of CATS) {
    const m = CAT_MODS[c.key], roles = [...new Set(c.ops.flatMap(opRoles))];
    // A category where every op is admins-only stays admins-only ([]); otherwise anyone with one of its departments.
    register({ ...m, roles, mount: (el, a) => mountTools(c.key, el, a) });
  }

  // ---------- review queue (community images + UGC submissions; was Tickets › Community Assets) ----------
  const LABELS = ['Profanity', 'Harassment', 'Spam', 'Scamming', 'Dating/Romantic', 'Sexual Content', 'Directing Off Platform', 'Discriminatory', 'Asking For PII', 'Giving PII', 'Impersonation', 'Encouraging Dangerous Behavior',
    'Extortion/Blackmail', 'Illegal/Regulated Content', 'Misusing Roblox Systems', 'Political Content', 'Real Life Tragedy', 'Terrorism/Extremism', 'Suicide/Self Harm', 'Child Endangerment', 'Real Life Threats', 'Cheat and Exploits',
    'IRL Dangerous Activities', 'Violent Content and Gore', 'Roblox Economy', 'IP Violation', 'Contests and Sweepstakes', 'Advertising', 'Off Platform Speech and Behavior', 'Threats or Abuse of Roblox Employees or Affiliates'];
  const KEYS = '1234567890qwertyuiopasdfghjklzxcvbnm';
  async function loadQueue() {
    const parts = await Promise.allSettled([
      can('moderators') ? request('tickets').then(r => r.data.map(t => ({ ...t, src: 'image' }))) : Promise.resolve([]),
      can('creator_relations') ? request('ugc').then(r => r.data.map(t => ({ ...t, src: 'ugc' }))) : Promise.resolve([]),
    ]);
    if (parts.every(x => x.status === 'rejected')) throw parts[0].reason;
    return parts.flatMap(x => x.status === 'fulfilled' ? x.value : []).sort((a, b) => new Date(a.createdAt) - new Date(b.createdAt));
  }
  const blurPref = () => { try { return localStorage.getItem('rz.admin.blur') !== '0'; } catch { return true; } };
  register({ key: 'review', title: 'Review queue', section: 'Moderation', icon: 'flag', order: 10, roles: ['moderators', 'creator_relations'], mount(el, a) {
    const tk = { list: [], i: 0, labels: new Set(), history: [], blur: blurPref(), noMore: false, busy: false };
    el.innerHTML = `<div class="rz-page-head"><div><h1>Review queue</h1><p>Community emblems and covers (moderators) and UGC submissions (creator relations), oldest first. No labels approves; any label rejects. For UGC, the labels are sent to the creator as the reason.</p></div>
      <div class="rz-row"><label class="rz-check"><input type="checkbox" id="rq-nomore"> Stop after this one</label><label class="rz-check"><input type="checkbox" id="rq-blur" ${tk.blur ? 'checked' : ''}> Blur images</label><button class="rz-btn sm" id="rq-refresh">${icon('refresh')} Refresh</button></div></div><div id="rq"></div>`;
    const body = el.querySelector('#rq');
    el.querySelector('#rq-blur').onchange = e => { tk.blur = e.target.checked; try { localStorage.setItem('rz.admin.blur', tk.blur ? '1' : '0'); } catch {} el.querySelectorAll('.rz-media img').forEach(i => i.classList.toggle('blur', tk.blur)); };
    el.querySelector('#rq-nomore').onchange = e => { tk.noMore = e.target.checked; };
    const load = async () => { loading(body, 'Loading the queue…'); try { tk.list = await loadQueue(); tk.i = 0; tk.labels = new Set(); tk.history = []; draw(); } catch (e) { fail(body, e); } };
    el.querySelector('#rq-refresh').onclick = load;
    const content = t => {
      if (t.src === 'image') return `<div class="rz-media"><img src="${BASE}/api/tickets/${t.id}/image" class="${tk.blur ? 'blur' : ''}" alt="Uploaded community ${esc(t.kind)}"></div>`;
      // A link upload's only id is the Roblox item itself, which RzPreview already pictures.
      const ids = t.method === 'Link' ? [] : t.template?.assetIds || [];
      const tiles = ids.map(x => `<a href="${BASE}/api/ugc/${t.id}/asset/${x}" target="_blank" rel="noopener"><img src="${BASE}/api/ugc/${t.id}/asset/${x}" class="${tk.blur ? 'blur' : ''}" alt="Asset ${x}" style="width:200px;height:200px" onerror="this.replaceWith(Object.assign(document.createElement('span'),{textContent:'Asset ${x}',className:'rz-faint'}))"></a>`).join('');
      const src = t.method === 'File' ? `<a class="rz-btn sm" href="${BASE}/api/ugc/${t.id}/file">Download .rbxm</a>` : t.method === 'Link' ? `<a class="rz-btn sm" href="https://www.roblox.com/catalog/${t.sourceAssetId}" target="_blank" rel="noopener">View source on Roblox ${icon('external')}</a>` : '';
      return `<div style="margin-bottom:10px"><b>${esc(t.name)}</b>${t.description ? ` <span class="rz-muted">– ${esc(t.description)}</span>` : ''}</div><div class="rz-media"><div data-preview></div>${tiles}</div>${src ? `<div style="margin-top:10px">${src}</div>` : ''}`;
    };
    const info = t => {
      const rows = [['Ticket', '#' + t.id], ['Created', fmt.date(t.createdAt)], ['Type', t.src === 'image' ? 'image/community-' + String(t.kind).toLowerCase() : 'ugc/' + String(t.assetType || 'asset').toLowerCase()]];
      if (t.src === 'image') rows.push(['Community', `<a href="${MAIN}/communities/${t.groupId}/group" target="_blank" rel="noopener">${esc(t.group)}</a>`, true], ['Image', `${esc(t.kind)}, ${t.width}×${t.height}`, true]);
      else rows.push(['Source', t.method === 'Link' ? 'Roblox item ' + t.sourceAssetId : t.method === 'File' ? '.rbxm file' : 'Uploaded template']);
      return `<dl class="rz-kv">${rows.map(([k, v, raw]) => `<dt>${k}</dt><dd>${raw ? v : esc(v)}</dd>`).join('')}<dt>Uploader</dt><dd data-up></dd><dt>In queue</dt><dd>${tk.list.length}</dd></dl>`;
    };
    function draw() {
      const t = tk.list[tk.i];
      if (!t) { body.innerHTML = `<div class="rz-card rz-empty"><h2 style="color:var(--rz-text);margin-bottom:6px">Nothing to review</h2>Every upload has been reviewed. New ones appear here automatically when you refresh.</div>`; return; }
      body.innerHTML = `<div class="rz-review"><div class="rz-card"><div class="rz-row" style="margin-bottom:12px"><b>Task ${tk.i + 1} of ${tk.list.length}</b><span class="rz-spacer"></span>
          <button class="rz-btn sm ghost" id="t-undo" title="Undo label change">${icon('undo')} Undo</button><button class="rz-btn sm ghost" id="t-clear">${icon('x')} Clear labels</button><button class="rz-btn sm ghost" id="t-skip">${icon('skip')} Skip</button></div>
          ${content(t)}
          <div class="rz-labels" role="group" aria-label="Abuse labels">${LABELS.map((l, i) => `<button type="button" class="rz-label ${tk.labels.has(l) ? 'on' : ''}" data-l="${esc(l)}" aria-pressed="${tk.labels.has(l)}">${esc(l)}<kbd>${KEYS[i] || ''}</kbd></button>`).join('')}</div>
          <p class="rz-faint rz-small" style="margin:12px 0 0">Keys: press a label's key to toggle it, Enter submits.</p></div>
        <div class="rz-stack"><div class="rz-card"><div style="margin-bottom:12px">${tk.labels.size ? `${tk.labels.size} label${tk.labels.size === 1 ? '' : 's'}: will be <b style="color:var(--rz-danger)">rejected</b>` : 'No labels: will be <b style="color:var(--rz-success)">approved</b>'}</div>
          <button class="rz-btn ${tk.labels.size ? 'rz-btn-danger' : 'rz-btn-primary'}" id="t-submit" style="width:100%;height:42px">${tk.labels.size ? 'Reject' : 'Approve'} (Enter)</button></div>
          <div class="rz-card"><h2>Ticket</h2>${info(t)}</div></div></div>`;
      body.querySelector('[data-up]').append(user(t.uploaderId));
      if (t.src === 'ugc') RzPreview.mount(body.querySelector('[data-preview]'), t, { blur: tk.blur });
      body.querySelectorAll('.rz-label').forEach(b => b.onclick = () => toggle(b.dataset.l));
      body.querySelector('#t-clear').onclick = () => { tk.history.push(new Set(tk.labels)); tk.labels.clear(); draw(); };
      body.querySelector('#t-undo').onclick = () => { if (tk.history.length) { tk.labels = tk.history.pop(); draw(); } };
      body.querySelector('#t-skip').onclick = () => { tk.i = (tk.i + 1) % tk.list.length; tk.labels = new Set(); tk.history = []; draw(); };
      body.querySelector('#t-submit').onclick = submit;
    }
    function toggle(l) { tk.history.push(new Set(tk.labels)); tk.labels.has(l) ? tk.labels.delete(l) : tk.labels.add(l); draw(); }
    async function submit() {
      const t = tk.list[tk.i]; if (!t || tk.busy) return;
      const decision = tk.labels.size ? 'reject' : 'approve';
      // Approve confirms on Enter (blue); reject starts on Cancel (red) since it removes the upload.
      if (!await confirm(decision === 'approve' ? `Approve ticket #${t.id}? It goes live.` : `Reject ticket #${t.id} for: ${[...tk.labels].join(', ')}?${t.src === 'ugc' ? ' The upload fee is refunded.' : ''}`,
        { title: decision === 'approve' ? 'Approve' : 'Reject', ok: decision === 'approve' ? 'Approve' : 'Reject', danger: decision === 'reject' })) return;
      tk.busy = true;
      try {
        if (t.src === 'ugc') await request('ugc/' + t.id, { decision, reason: [...tk.labels].join(', ') });
        else await request('tickets/' + t.id, { decision, labels: [...tk.labels] });
        toast(`Task #${t.id} ${decision === 'reject' ? 'rejected' : 'approved'}.`, 'success');
        tk.list.splice(tk.i, 1); if (tk.i >= tk.list.length) tk.i = 0; tk.labels = new Set(); tk.history = [];
        if (tk.noMore) return a.go('/');
        draw();
      } catch (e) { toast(e.message, 'error'); } finally { tk.busy = false; }
    }
    const key = e => {
      if (e.target.closest('input, textarea, select, [contenteditable]') || e.metaKey || e.ctrlKey || e.altKey || document.querySelector('.rz-modal-bg') || !tk.list[tk.i]) return;
      if (e.key === 'Enter') { if (e.target.closest('button, a')) return; e.preventDefault(); submit(); return; }
      const i = KEYS.indexOf(e.key.toLowerCase()); if (i >= 0 && i < LABELS.length) { e.preventDefault(); toggle(LABELS[i]); }
    };
    document.addEventListener('keydown', key);
    load();
    return () => document.removeEventListener('keydown', key);
  } });

  // ---------- operations guide (was Training) ----------
  register({ key: 'guide', title: 'Operations guide', section: 'Help', icon: 'book', mount(el) {
    const cats = CATS.map(c => ({ c, ops: c.ops.filter(opAllowed) })).filter(x => x.ops.length);
    const mods = [...modules.values()].filter(m => allowed(m) && m.description);
    el.innerHTML = `<div class="rz-page-head"><div><h1>Operations guide</h1><p>What every tool you can use does. Tools marked <span class="rz-badge amber">writes</span> change live data and are audited.</p></div></div><div class="rz-stack">
      ${mods.length ? `<div class="rz-card"><h2>Panels</h2>${mods.map(m => `<div style="padding:8px 0;border-top:1px solid var(--rz-line)"><a href="/${m.key}" data-link><b>${esc(m.title)}</b></a><div class="rz-muted">${esc(m.description)}</div></div>`).join('')}</div>` : ''}
      ${cats.map(({ c, ops }) => `<div class="rz-card"><h2>${esc(CAT_MODS[c.key].title)}</h2>${ops.map(o => `<div style="padding:8px 0;border-top:1px solid var(--rz-line)"><div class="rz-row"><a href="/${CAT_MODS[c.key].key}/${o.key}" data-link><b>${esc(o.title)}</b></a>${o.write ? '<span class="rz-badge amber">writes</span>' : '<span class="rz-badge">read only</span>'}</div><div class="rz-muted">${esc(o.desc)}</div></div>`).join('')}</div>`).join('')}
      ${can('moderators', 'creator_relations') ? `<div class="rz-card"><h2>Review queue</h2><div class="rz-muted">Review uploaded community emblems and cover photos, and UGC accessory and clothing submissions, in one queue. Pick every abuse label that applies (each label shows its key) and submit: no labels approves, any label rejects. Enter submits; Skip moves to the next task.</div></div>` : ''}</div>`;
  } });

  route();
})();
