/* Daily Reward block for the Robux page. Plain DOM built from the page's own utility classes, fonts and icons, so it
   follows the light/dark theme; the React tree is not touched, and the block is put back if a re-render drops it. */
(function () {
  var D = document, status = null, tick = null;
  var fmt = function (n) { return Number(n).toLocaleString(); };
  var el = function (tag, cls, text) { var e = D.createElement(tag); if (cls) e.className = cls; if (text != null) e.textContent = text; return e; };

  function css() {
    if (D.getElementById('ryzon-daily-css')) return;
    var s = el('style'); s.id = 'ryzon-daily-css';
    s.textContent = [
      '.ryzon-daily-list{width:100%;display:flex;flex-direction:column}',
      '.ryzon-daily-row{display:flex;align-items:center;gap:12px;padding:10px 12px;border-radius:8px;min-height:56px}',
      '.ryzon-daily-row+.ryzon-daily-row{margin-top:2px}',
      '.ryzon-daily-row.today{box-shadow:inset 0 0 0 1px var(--color-extended-blue-700,#335fff)}',
      '.ryzon-daily-amt{display:flex;align-items:center;gap:6px;min-width:120px;flex:1}',
      '.ryzon-daily-chip{font-size:12px;font-weight:600;line-height:18px;padding:1px 8px;border-radius:6px;background:var(--color-extended-black-05,rgba(0,0,0,.05))}',
      '.dark-theme .ryzon-daily-chip,.ryzon-daily.dark .ryzon-daily-chip{background:rgba(255,255,255,.1)}',
      '.ryzon-daily-state{min-width:124px;height:40px;padding:0 16px;border:0;border-radius:8px;font:inherit;font-size:14px;font-weight:600;text-align:center;cursor:default;',
      'background:var(--color-extended-black-05,rgba(0,0,0,.05));color:inherit;opacity:.7}',
      '.dark-theme .ryzon-daily-state{background:rgba(255,255,255,.1)}',
      '.ryzon-daily-state.go{background:var(--color-extended-blue-700,#335fff);color:#fff;opacity:1;cursor:pointer}',
      '.ryzon-daily-state.go:hover{filter:brightness(1.08)}.ryzon-daily-state.done{opacity:.55}',
      '.ryzon-daily-note{font-size:12px;opacity:.7;margin-top:4px}',
      '@media (max-width:520px){.ryzon-daily-amt{min-width:0}.ryzon-daily-state{min-width:96px}}'
    ].join('');
    D.head.appendChild(s);
  }

  function rel(i) {
    var off = i - (status.day - 1);
    if (off < 0 || (off === 0 && status.claimed)) return { t: 'Claimed', c: 'done' };
    if (off === 0) return { t: 'Claim', c: 'go', today: true };
    return { t: off === 1 ? 'Tomorrow' : 'In ' + off + ' days', c: '' };
  }

  function build() {
    var root = el('div', 'ryzon-daily self-stretch flex flex-col items-start gap-medium');
    root.id = 'ryzon-daily';
    var head = el('div', 'buy-robux-section-header self-stretch flex flex-row items-start text-heading-small medium:text-heading-large');
    var hrow = el('div', 'flex flex-row width-full justify-between items-center');
    hrow.appendChild(el('span', '', 'Daily Reward'));
    hrow.appendChild(el('span', 'text-label-medium', 'Day ' + status.day + ' of ' + status.rewards.length));
    head.appendChild(hrow); root.appendChild(head);
    var card = el('div', 'radius-large padding-small bg-surface-100 width-full');
    var list = el('div', 'ryzon-daily-list');
    status.rewards.forEach(function (amount, i) {
      var r = rel(i), row = el('div', 'ryzon-daily-row' + (i === status.day - 1 ? ' today' : ''));
      var amt = el('div', 'ryzon-daily-amt');
      amt.appendChild(el('span', 'grow-0 shrink-0 basis-auto icon icon-filled-robux size-[var(--icon-size-large)]'));
      amt.appendChild(el('span', 'font-builder-extended text-title-large', fmt(amount)));
      row.appendChild(amt);
      row.appendChild(el('span', 'ryzon-daily-chip', i === status.day - 1 ? 'Today' : 'Day ' + (i + 1)));
      var b = el('button', 'ryzon-daily-state ' + r.c, r.t); b.type = 'button';
      if (r.today) b.addEventListener('click', function () { claim(b); });
      else b.disabled = true;
      row.appendChild(b); list.appendChild(row);
    });
    card.appendChild(list); root.appendChild(card);
    root.appendChild(el('div', 'ryzon-daily-note text-label-small',
      'Each day in a row pays more, up to ' + fmt(status.rewards[status.rewards.length - 1]) + ' on Day ' + status.rewards.length +
      ', then it goes back to Day 1. Missing a day starts it over. Days start at midnight UTC.'));
    return root;
  }

  function mount() {
    if (!status) return;
    var host = D.querySelector('.buy-robux-content');
    if (!host) return;
    var old = D.getElementById('ryzon-daily');
    if (old && old.parentElement === host) return;
    css(); if (old) old.remove();
    host.insertBefore(build(), host.firstElementChild);
  }
  function rebuild() { var old = D.getElementById('ryzon-daily'); if (old) old.remove(); mount(); }

  function post(url) {
    return fetch(url, { method: 'POST', credentials: 'same-origin', headers: { 'content-type': 'application/json' }, body: '{}' }).then(function (r) {
      var t = r.headers.get('x-csrf-token');
      if (r.status !== 403 || !t) return r;
      return fetch(url, { method: 'POST', credentials: 'same-origin', headers: { 'content-type': 'application/json', 'x-csrf-token': t }, body: '{}' });
    });
  }
  function claim(b) {
    b.disabled = true; b.textContent = 'Claiming…';
    post('/v1/economy/daily/claim').then(function (r) { return r.json().then(function (j) { return { ok: r.ok, j: j }; }); })
      .then(function () { return load(); }).then(rebuild)
      .then(function () { try { window.dispatchEvent(new Event('focus')); } catch (e) {} })
      .catch(function () { rebuild(); });
  }
  function load() {
    return fetch('/v1/economy/status', { credentials: 'same-origin' }).then(function (r) { return r.ok ? r.json() : null; })
      .then(function (s) { if (s) status = s; });
  }
  function boot() {
    load().then(function () {
      mount();
      new MutationObserver(function () { if (!D.getElementById('ryzon-daily')) mount(); }).observe(D.body, { childList: true, subtree: true });
    });
  }
  if (D.readyState === 'loading') D.addEventListener('DOMContentLoaded', boot); else boot();
})();
