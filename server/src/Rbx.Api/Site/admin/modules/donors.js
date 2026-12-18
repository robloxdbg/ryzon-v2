// Donors: leaderboard by verified total with tier and perks, every donation, recording a donation and marking one refunded/disputed.
// API: Foundation's Site/DonationsAdminController.cs (/__admin/api/donations, role economy). Every write is confirmed here and audited there.
(() => {
  // Thresholds match DonorPerks.For (Infrastructure/Donors.cs).
  const TIERS = [[20000, '$200+', '4 usernames'], [10000, '$100+', '3 usernames'], [5000, '$50+', '2 usernames'], [2000, '$20+', 'GIF PFP, fonts, auto-approve'], [1000, '$10+', 'Custom PFP, colors']];
  const tierOf = c => TIERS.find(([min]) => c >= min);
  const perks = c => [c >= 1000 && 'Custom PFP', c >= 1000 && 'Colors', c >= 2000 && 'GIF PFP', c >= 2000 && 'Fonts', c >= 2000 && 'Auto-approve', c >= 5000 && `${c >= 20000 ? 4 : c >= 10000 ? 3 : 2} usernames`].filter(Boolean);
  const STATUS = ['verified', 'refunded', 'disputed'], TONE = ['green', 'red', 'amber'];

  RzAdmin.register({
    key: 'donors', title: 'Donors', section: 'People', icon: 'heart', order: 30, roles: ['economy'],
    description: 'Donors sorted by verified total, their tier and perks, every donation with its status, and tools to record a donation or mark one refunded or disputed (perks follow immediately).',
    mount(el, api) {
      const view = api.query.get('view') === 'recent' || api.query.get('userId') ? 'recent' : 'total';
      el.innerHTML = `<div class="rz-page-head"><div><h1>Donors</h1><p>Only verified USD donations count toward perks. Refunded and disputed ones are kept for the record.</p></div>
        <div class="rz-row">${api.can('moderators') ? '<a class="rz-btn" href="/pfp" data-link>Review profile pictures</a>' : ''}<button class="rz-btn rz-btn-primary" id="d-add">${api.icon('heart')} Record donation</button></div></div>
        <div class="rz-tabs" role="tablist"><button data-v="total" role="tab">By total</button><button data-v="recent" role="tab">All donations</button></div><div id="d-body"></div>`;
      const body = el.querySelector('#d-body');
      const show = v => { el.querySelectorAll('[data-v]').forEach(b => { b.classList.toggle('on', b.dataset.v === v); b.setAttribute('aria-selected', String(b.dataset.v === v)); }); api.setQuery({ view: v === 'recent' ? 'recent' : '' }); (v === 'recent' ? recent : totals)(body, api); };
      el.querySelectorAll('[data-v]').forEach(b => b.onclick = () => { api.setQuery({ userId: '' }); show(b.dataset.v); });
      el.querySelector('#d-add').onclick = () => record(api, () => show(api.query.get('view') === 'recent' ? 'recent' : 'total'));
      show(view);
    },
  });

  async function totals(body, api) {
    const tf = api.query.get('tier') || '';
    body.innerHTML = `<div class="rz-toolbar"><div class="rz-field"><label for="d-tier">Tier</label><select class="rz-input" id="d-tier"><option value="">All donors</option>${TIERS.map(([m, n]) => `<option value="${m}" ${String(m) === tf ? 'selected' : ''}>${n} and up</option>`).join('')}<option value="lt1000" ${tf === 'lt1000' ? 'selected' : ''}>Under $10 (no perks)</option></select></div></div>
      <div class="rz-grid cols-4" id="d-stats" style="margin-bottom:16px"></div><div class="rz-card flush" id="d-res"></div>`;
    const res = body.querySelector('#d-res');
    body.querySelector('#d-tier').onchange = e => { api.setQuery({ tier: e.target.value }); totals(body, api); };
    api.loading(res);
    try {
      // shortcut: the leaderboard loads the top 500 donors and filters tiers in the browser; page on the server if donors ever pass 500.
      const { data } = await api.get('donations?sort=total&limit=500');
      const s = (n, l) => `<div class="rz-card rz-stat"><span class="n">${n}</span><span class="l">${l}</span></div>`;
      body.querySelector('#d-stats').innerHTML = s(api.fmt.num(data.length), 'Donors') + s(api.fmt.usd(data.reduce((a, x) => a + x.totalCents, 0)), 'Verified total')
        + s(api.fmt.num(data.filter(x => x.totalCents >= 2000).length), '$20+ donors') + s(api.fmt.num(data.filter(x => x.totalCents >= 5000).length), '$50+ donors');
      const rows = data.filter(x => !tf ? true : tf === 'lt1000' ? x.totalCents < 1000 : x.totalCents >= +tf);
      res.replaceChildren(api.table([
        { key: 'rank', label: '#', num: true, render: x => String(data.indexOf(x) + 1) },
        { key: 'u', label: 'Donor', render: x => api.user(x.userId) },
        { key: 'totalCents', label: 'Verified total', num: true, render: x => `<b style="font-weight:600">${api.fmt.usd(x.totalCents)}</b>` },
        { key: 'tier', label: 'Tier', render: x => { const t = tierOf(x.totalCents); return t ? `<span class="rz-badge green">${t[1]}</span>` : '<span class="rz-faint">–</span>'; } },
        { key: 'perks', label: 'Perks', render: x => perks(x.totalCents).map(p => `<span class="rz-badge">${p}</span>`).join(' ') || '<span class="rz-faint">none yet</span>' },
        { key: 'count', label: 'Donations', num: true },
        { key: 'lastAt', label: 'Last', render: x => api.when(x.lastAt) },
        { key: 'h', label: '', render: x => `<a class="rz-small" href="/donors?view=recent&userId=${x.userId}" data-link>history →</a>` },
      ], rows, { empty: 'No donors in this tier.' }));
    } catch (e) { api.fail(res, e); }
  }

  async function recent(body, api) {
    const uid = api.query.get('userId') || '';
    body.innerHTML = `<form class="rz-toolbar" id="d-f"><div class="rz-field"><label for="d-u">User ID or username</label><input class="rz-input" id="d-u" value="${api.esc(uid)}"></div><button class="rz-btn rz-btn-primary">Filter</button>${uid ? '<button type="button" class="rz-btn ghost" id="d-clear">Clear</button>' : ''}</form><div class="rz-card flush" id="d-res"></div>`;
    const res = body.querySelector('#d-res');
    body.querySelector('#d-f').addEventListener('submit', e => { e.preventDefault(); api.setQuery({ userId: body.querySelector('#d-u').value.trim() }); recent(body, api); });
    body.querySelector('#d-clear')?.addEventListener('click', () => { api.setQuery({ userId: '' }); recent(body, api); });
    let offset = 0, rows = [];
    const who = /^\d+$/.test(uid) ? `&userId=${uid}` : uid ? `&username=${encodeURIComponent(uid)}` : '';
    async function more() {
      try {
        const { data } = await api.get(`donations?sort=recent&limit=100&offset=${offset}${who}`);
        rows = rows.concat(data); offset += data.length;
        const t = api.table([
          { key: 'createdAt', label: 'Date', render: x => api.esc(api.fmt.date(x.createdAt)) },
          { key: 'u', label: 'Donor', render: x => api.user(x.userId) },
          { key: 'amountCents', label: 'Amount', num: true, render: x => `${api.fmt.usd(x.amountCents)}${x.currency !== 'USD' ? ' ' + api.esc(x.currency) + ' <span class="rz-faint">(not counted)</span>' : ''}` },
          { key: 'provider', label: 'Source', render: x => api.esc(x.provider) + (x.externalId ? `<div class="rz-faint rz-small rz-mono">${api.esc(x.externalId)}</div>` : '') },
          { key: 'status', label: 'Status', render: x => `<span class="rz-badge ${TONE[x.status]}">${STATUS[x.status] || x.status}</span>` },
          { key: 'by', label: 'Recorded by', render: x => x.recordedBy ? api.user(x.recordedBy) : '<span class="rz-faint">webhook</span>' },
          { key: 'note', label: 'Note', cls: 'long' },
          { key: 'a', label: '', render: x => { const s = api.h(`<select class="rz-input" style="height:30px;width:auto" aria-label="Change status of donation ${x.id}">${STATUS.map((n, i) => `<option value="${i}" ${i === x.status ? 'selected' : ''}>${i === x.status ? n : 'Mark ' + n}</option>`).join('')}</select>`); s.onchange = () => setStatus(api, x, +s.value, () => { s.value = x.status; }, () => recent(body, api)); return s; } },
        ], rows, { empty: uid ? 'No donations for this account.' : 'No donations recorded yet.' });
        const pager = api.h(`<div class="rz-pager"><span>${rows.length} shown</span>${data.length === 100 ? '<button class="rz-btn sm">Load more</button>' : '<span class="rz-faint">End</span>'}</div>`);
        pager.querySelector('button')?.addEventListener('click', e => { e.target.disabled = true; more(); });
        res.replaceChildren(t, pager);
      } catch (e) { api.fail(res, e); }
    }
    api.loading(res); more();
  }

  // One dialog is the confirmation: it states the effect and takes the reason that goes to the audit log.
  function setStatus(api, x, status, revert, done) {
    let saved = false;
    const f = api.h(`<form class="rz-form" novalidate><p class="rz-muted" style="margin:0">Mark the ${api.fmt.usd(x.amountCents)} donation #${x.id} as <b>${STATUS[status]}</b>? ${status === 0 ? 'It will count toward the donor\'s perks again.' : 'It stops counting toward the donor\'s perks right away; features above their new total stop working for new use.'}</p>
      <div class="rz-field"><label for="s-note">Reason (recorded in the audit log)</label><input class="rz-input" id="s-note" autocomplete="off" ${status === 0 ? '' : 'required'}></div>
      <div id="s-err" role="alert"></div><div class="rz-form-actions"><button type="button" class="rz-btn" data-close>Cancel</button><button class="rz-btn ${status === 0 ? 'rz-btn-primary' : 'rz-btn-danger'}">Mark ${STATUS[status]}</button></div></form>`);
    const m = api.modal('Change donation status', f, { onClose: () => { if (!saved) revert(); } });
    f.querySelector('#s-note').focus();
    f.addEventListener('submit', async e => {
      e.preventDefault();
      const note = f.querySelector('#s-note').value.trim(), err = f.querySelector('#s-err'), btn = f.querySelector('button:not([data-close])');
      if (status !== 0 && !note) { err.innerHTML = '<div class="rz-error">Give a reason.</div>'; return; }
      btn.disabled = true;
      try { await api.post(`donations/${x.id}/status`, { status, note }); saved = true; m.close(); api.toast(`Donation #${x.id} marked ${STATUS[status]}.`, 'success'); done(); }
      catch (x2) { err.innerHTML = `<div class="rz-error">${api.esc(x2.message)}</div>`; btn.disabled = false; }
    });
  }

  function record(api, done) {
    const f = api.h(`<form class="rz-form" novalidate>
      <div class="rz-field"><label for="r-user">Donor (user ID or username)</label><input class="rz-input" id="r-user" required autocomplete="off"></div>
      <div class="rz-field"><label for="r-amt">Amount (USD)</label><input class="rz-input" id="r-amt" inputmode="decimal" placeholder="10.00" required><div class="help">Perks: $10 custom PFP and colors, $20 GIF PFP, fonts and auto-approve, $50/$100/$200 extra usernames.</div></div>
      <div class="rz-field"><label for="r-prov">Source</label><select class="rz-input" id="r-prov"><option value="manual">Manual (recorded by staff)</option><option value="kofi">Ko-fi</option><option value="stripe">Stripe</option><option value="paypal">PayPal</option></select></div>
      <div class="rz-field"><label for="r-ext">Payment reference</label><input class="rz-input" id="r-ext" autocomplete="off"><div class="help">The provider's transaction id. Prevents recording the same payment twice.</div></div>
      <div class="rz-field"><label for="r-note">Note</label><input class="rz-input" id="r-note" autocomplete="off"></div>
      <div id="r-err" role="alert"></div><div class="rz-form-actions"><button type="button" class="rz-btn" data-close>Cancel</button><button class="rz-btn rz-btn-primary">Record donation</button></div></form>`);
    const m = api.modal('Record a donation', f);
    f.querySelector('#r-user').focus();
    f.addEventListener('submit', async e => {
      e.preventDefault();
      const err = f.querySelector('#r-err'), who = f.querySelector('#r-user').value.trim(), amt = f.querySelector('#r-amt').value.trim().replace(/^\$/, '');
      err.innerHTML = '';
      if (!who) { err.innerHTML = '<div class="rz-error">Enter the donor\'s user ID or username.</div>'; return; }
      if (!/^\d+(\.\d{1,2})?$/.test(amt) || +amt <= 0) { err.innerHTML = '<div class="rz-error">Enter an amount like 10 or 12.50.</div>'; return; }
      const cents = Math.round(+amt * 100);
      const body = { ...(/^\d+$/.test(who) ? { userId: +who } : { username: who }), amountCents: cents, currency: 'USD', provider: f.querySelector('#r-prov').value, externalId: f.querySelector('#r-ext').value.trim() || null, note: f.querySelector('#r-note').value.trim() };
      if (!await api.confirm(`Record a ${api.fmt.usd(cents)} verified donation from ${who} (${body.provider})? Their perks update immediately.`, { title: 'Record donation', ok: 'Record', danger: false })) return;
      const btn = f.querySelector('.rz-btn-primary'); btn.disabled = true;
      try { const r = await api.post('donations', body); api.toast(`Donation recorded for #${r.userId}.`, 'success'); m.close(); done(); }
      catch (x) { err.innerHTML = `<div class="rz-error">${api.esc(x.message)}</div>`; btn.disabled = false; }
    });
  }
})();
