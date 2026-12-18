// Ryzon Value: theme switch, auto-applying filters, the item picker (trade calculator and compare) and the calculator.
(() => {
  const $ = (s, el = document) => el.querySelector(s), $$ = (s, el = document) => [...el.querySelectorAll(s)];
  const fmt = n => Math.round(n).toLocaleString('en-US');
  const esc = s => String(s).replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[c]);

  // Light / dark: follows the system until picked, then remembered on this device.
  const root = document.documentElement;
  $('[data-theme-toggle]')?.addEventListener('click', () => {
    const dark = root.dataset.theme ? root.dataset.theme === 'dark' : matchMedia('(prefers-color-scheme: dark)').matches;
    root.dataset.theme = dark ? 'light' : 'dark';
    try { localStorage.setItem('rzv-theme', root.dataset.theme); } catch { }
  });

  // Filter forms apply as soon as a select changes (number/text fields on Enter).
  $$('form[data-auto]').forEach(f => f.addEventListener('change', e => { if (e.target.tagName === 'SELECT') { const p = f.querySelector('[name=page]'); if (p) p.remove(); f.submit(); } }));

  // All items, loaded once per page from the cached JSON API: id -> {id, name, value, rap, worth}.
  let itemsP;
  const items = api => itemsP ??= fetch(api).then(r => { if (!r.ok) throw new Error(r.status === 503 ? 'Ryzon Value is still starting; try again in a minute.' : 'Could not load items.'); return r.json(); })
    .then(j => Object.entries(j.items).map(([id, a]) => ({ id: +id, name: a[0], rap: a[3], value: a[4], worth: a[4] ?? a[3], hasData: a[4] != null || a[3] > 0 })));

  // A search box with keyboard-navigable suggestions; onPick(item) when one is chosen.
  function picker(box, api, base, onPick) {
    const input = $('input', box), list = $('.suggest', box);
    let shown = [], active = -1;
    const close = () => { list.hidden = true; active = -1; input.removeAttribute('aria-activedescendant'); };
    const mark = () => $$('li', list).forEach((li, k) => li.setAttribute('aria-selected', k === active));
    const choose = k => { if (shown[k]) { onPick(shown[k]); input.value = ''; close(); input.focus(); } };
    input.setAttribute('role', 'combobox'); input.setAttribute('aria-expanded', 'false');
    input.addEventListener('input', async () => {
      const q = input.value.trim().toLowerCase();
      if (!q) { close(); return; }
      let all;
      try { all = await items(api); } catch (e) { list.innerHTML = `<li>${esc(e.message)}</li>`; list.hidden = false; return; }
      shown = all.filter(i => i.name.toLowerCase().includes(q) || String(i.id) === q).sort((a, b) => b.worth - a.worth).slice(0, 12);
      list.innerHTML = shown.length ? shown.map((i, k) => `<li role="option" id="sg${k}" data-k="${k}"><img class="thumb" src="${base}/img/item/${i.id}" alt="" width="32" height="32" loading="lazy"><span>${esc(i.name)}</span><span class="muted">${i.hasData ? 'R$ ' + fmt(i.worth) : '—'}</span></li>`).join('') : '<li class="muted">No limited matches.</li>';
      list.hidden = false; active = -1; input.setAttribute('aria-expanded', 'true');
    });
    input.addEventListener('keydown', e => {
      if (list.hidden || !shown.length) return;
      if (e.key === 'ArrowDown' || e.key === 'ArrowUp') { e.preventDefault(); active = (active + (e.key === 'ArrowDown' ? 1 : -1) + shown.length) % shown.length; mark(); input.setAttribute('aria-activedescendant', 'sg' + active); }
      else if (e.key === 'Enter') { e.preventDefault(); choose(active < 0 ? 0 : active); }
      else if (e.key === 'Escape') close();
    });
    list.addEventListener('mousedown', e => { const li = e.target.closest('li[data-k]'); if (li) { e.preventDefault(); choose(+li.dataset.k); } });
    input.addEventListener('blur', () => setTimeout(close, 100));
  }

  // Compare: picking an item adds it to ?ids=.
  const cmp = $('[data-compare]');
  if (cmp) picker(cmp, cmp.dataset.api, document.body.dataset.base, i => {
    const ids = cmp.dataset.ids ? cmp.dataset.ids.split(',') : [];
    if (!ids.includes(String(i.id))) ids.push(i.id);
    location.search = '?ids=' + ids.join(',');
  });

  // Trade calculator. State lives in the URL hash (#give=1,2&get=3&gr=100&tr=0) so a trade can be shared.
  const calc = $('[data-calc]');
  if (!calc) return;
  const base = calc.dataset.base, keep = 1 - parseFloat(calc.dataset.fee), maxItems = +calc.dataset.max || 4, robuxPct = parseFloat(calc.dataset.robuxPct) || 0.5;
  const sides = { give: { ids: [], robux: 0 }, get: { ids: [], robux: 0 } };
  let byId = new Map();

  function save() {
    const p = new URLSearchParams();
    for (const [k, s] of Object.entries(sides)) { if (s.ids.length) p.set(k, s.ids.join(',')); if (s.robux) p.set(k + 'R', s.robux); }
    history.replaceState(null, '', p.toString() ? '#' + p : location.pathname + location.search);
  }

  function totals(s) {
    const its = s.ids.map(id => byId.get(id)).filter(Boolean);
    const rbx = Math.floor(s.robux * keep);
    return { value: its.reduce((a, i) => a + i.worth, 0) + rbx, rap: its.reduce((a, i) => a + i.rap, 0) + rbx, unknown: its.filter(i => !i.hasData).length, count: its.length + (s.robux > 0 ? 1 : 0) };
  }

  function render() {
    for (const [k, s] of Object.entries(sides)) {
      const box = $(`[data-side=${k}]`, calc);
      $('.chosen', box).innerHTML = s.ids.map((id, n) => { const i = byId.get(id); return i ? `<li><img class="thumb" src="${base}/img/item/${i.id}" alt="" width="32" height="32"><a href="${base}/item/${i.id}">${esc(i.name)}</a><span class="n">${i.hasData ? 'R$ ' + fmt(i.worth) : '—'}</span><button type="button" data-n="${n}" aria-label="Remove ${esc(i.name)}">✕</button></li>` : ''; }).join('');
      const t = totals(s);
      $('[data-v]', box).textContent = 'R$ ' + fmt(t.value);
      $('[data-r]', box).textContent = 'R$ ' + fmt(t.rap);
      const rin = $('.robux input', box); if (document.activeElement !== rin) rin.value = s.robux;
    }
    const give = totals(sides.give), get = totals(sides.get), out = $('[data-verdict]', calc);
    if (!give.count && !get.count) { out.className = 'muted'; out.textContent = 'Add items to compare.'; return; }
    const diff = get.value - give.value, pct = give.value > 0 ? diff * 100 / give.value : null, rapDiff = get.rap - give.rap;
    const verdict = give.value === 0 && get.value === 0 ? 'Not enough data to judge this trade.'
      : Math.abs(diff) <= Math.max(give.value, get.value) * 0.02 ? 'About even by value.' : diff > 0 ? 'Win by value.' : 'Loss by value.';
    out.className = diff > 0 ? 'good' : diff < 0 ? 'bad' : '';
    out.innerHTML = `<strong>${esc(verdict)}</strong> Value ${diff >= 0 ? '+' : '−'}R$ ${fmt(Math.abs(diff))}${pct == null ? '' : ` (${pct >= 0 ? '+' : '−'}${Math.abs(pct).toFixed(1)}%)`} · RAP ${rapDiff >= 0 ? '+' : '−'}R$ ${fmt(Math.abs(rapDiff))}`
      + [['give', give, 'your'], ['get', get, 'their']].filter(([k, t]) => sides[k].robux > (t.rap - Math.floor(sides[k].robux * keep)) * robuxPct).map(([, , who]) => `<br><small>Ryzon only allows Robux up to ${Math.round(robuxPct * 100)}% of the RAP of ${who} items.</small>`).join('')
      + (give.unknown + get.unknown ? `<br><small>${give.unknown + get.unknown} item(s) have no value or RAP yet and count as 0.</small>` : '');
  }

  items(calc.dataset.api).then(all => {
    byId = new Map(all.map(i => [i.id, i]));
    const p = new URLSearchParams(location.hash.slice(1));
    for (const k of Object.keys(sides)) {
      sides[k].ids = (p.get(k) || '').split(',').map(Number).filter(id => byId.has(id)).slice(0, maxItems);
      sides[k].robux = Math.max(0, parseInt(p.get(k + 'R'), 10) || 0);
    }
    render();
  }, e => { $('[data-verdict]', calc).textContent = e.message; });

  for (const k of Object.keys(sides)) {
    const box = $(`[data-side=${k}]`, calc);
    picker($('.pick', box), calc.dataset.api, base, i => { if (sides[k].ids.length < maxItems) { sides[k].ids.push(i.id); save(); render(); } else alert('Ryzon trades allow ' + maxItems + ' items per side.'); });
    $('.chosen', box).addEventListener('click', e => { const b = e.target.closest('button[data-n]'); if (b) { sides[k].ids.splice(+b.dataset.n, 1); save(); render(); } });
    $('.robux input', box).addEventListener('input', e => { sides[k].robux = Math.max(0, Math.min(1e12, parseInt(e.target.value, 10) || 0)); save(); render(); });
  }
})();
