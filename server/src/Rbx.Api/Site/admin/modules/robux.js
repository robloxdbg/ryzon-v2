// Robux monitor: ledger search with filters, totals for the same filters, and suspicious-pattern views.
// API: Site/AdminPanel/AdminPanelRobux.cs (economy, account_integrity). Read only; changes go through Economy tools (audited).
(() => {
  const KINDS = ['any', 'transfers', 'Purchase', 'Sale', 'CurrencyPurchase', 'PremiumStipend', 'GroupPayout', 'Adjustment', 'Trade', 'ResalePurchase', 'ResaleSale', 'GiftSent', 'GiftReceived'];
  const LABEL = { any: 'Any type', transfers: 'User-to-user only', CurrencyPurchase: 'Currency purchase', PremiumStipend: 'Premium stipend', GroupPayout: 'Group payout', Adjustment: 'Admin adjustment', ResalePurchase: 'Resale purchase', ResaleSale: 'Resale sale', GiftSent: 'Gift sent', GiftReceived: 'Gift received' };

  RzAdmin.register({
    key: 'robux', title: 'Robux monitor', section: 'Economy', icon: 'coins', order: 10, roles: ['economy', 'account_integrity'],
    description: 'Search every Robux movement (sender, recipient, amount, type, status, date), total what a filter matches, and review patterns such as many gifts into one account or unusually large transfers.',
    mount(el, api) {
      el.innerHTML = `<div class="rz-page-head"><div><h1>Robux monitor</h1><p>The Robux ledger. Each transfer has a row on both accounts; amounts below zero left that account.</p></div></div>
        <div class="rz-tabs" role="tablist"><button data-t="ledger" class="on" role="tab">Transactions</button><button data-t="patterns" role="tab">Patterns</button></div><div id="rb"></div>`;
      const body = el.querySelector('#rb');
      const tabs = el.querySelectorAll('[data-t]');
      const show = t => { tabs.forEach(b => { b.classList.toggle('on', b.dataset.t === t); b.setAttribute('aria-selected', String(b.dataset.t === t)); }); (t === 'patterns' ? patterns : ledger)(body, api); api.setQuery({ tab: t === 'patterns' ? 'patterns' : '' }); };
      tabs.forEach(b => b.onclick = () => show(b.dataset.t));
      show(api.query.get('tab') === 'patterns' ? 'patterns' : 'ledger');
    },
  });

  const amount = (api, n) => `<span style="color:${n < 0 ? 'var(--rz-danger)' : 'var(--rz-success)'};font-variant-numeric:tabular-nums">${n > 0 ? '+' : ''}${api.fmt.num(n)}</span>`;
  const party = (api, id, group) => id ? api.user(id) : group ? `<a href="${api.main}/communities/${group}/group" target="_blank" rel="noopener">Group ${group}</a>` : '<span class="rz-faint">System</span>';

  function ledger(body, api) {
    const q = api.query, F = ['userId', 'otherId', 'kind', 'dir', 'min', 'max', 'from', 'to'];
    const v = Object.fromEntries(F.map(k => [k, q.get(k) || '']));
    const inp = (k, label, extra = '') => `<div class="rz-field"><label for="r-${k}">${label}</label><input class="rz-input" id="r-${k}" value="${api.esc(v[k])}" ${extra}></div>`;
    body.innerHTML = `<form class="rz-toolbar" id="rf">${inp('userId', 'Account (user ID)', 'inputmode="numeric" style="width:130px"')}${inp('otherId', 'Other party (user ID)', 'inputmode="numeric" style="width:150px"')}
      <div class="rz-field"><label for="r-kind">Type</label><select class="rz-input" id="r-kind">${KINDS.map(k => `<option value="${k}" ${v.kind === k ? 'selected' : ''}>${LABEL[k] || k}</option>`).join('')}</select></div>
      <div class="rz-field"><label for="r-dir">Direction</label><select class="rz-input" id="r-dir">${[['', 'In and out'], ['in', 'Received'], ['out', 'Sent']].map(([k, t]) => `<option value="${k}" ${v.dir === k ? 'selected' : ''}>${t}</option>`).join('')}</select></div>
      ${inp('min', 'Min R$', 'inputmode="numeric" style="width:100px"')}${inp('max', 'Max R$', 'inputmode="numeric" style="width:100px"')}${inp('from', 'From', 'type="date"')}${inp('to', 'To', 'type="date"')}
      <button class="rz-btn rz-btn-primary" type="submit">Search</button><button class="rz-btn ghost" type="button" id="r-clear">Clear</button></form>
      <div class="rz-grid cols-4" id="r-tot" style="margin-bottom:16px"></div><div class="rz-card flush" id="r-res"></div>`;
    const res = body.querySelector('#r-res'), tot = body.querySelector('#r-tot');
    const read = () => { for (const k of F) v[k] = body.querySelector('#r-' + k).value.trim(); if (v.kind === 'any') v.kind = ''; };
    const qs = () => F.filter(k => v[k]).map(k => `${k}=${encodeURIComponent(v[k])}`).join('&');
    body.querySelector('#rf').addEventListener('submit', e => { e.preventDefault(); read(); run(); });
    body.querySelector('#r-clear').onclick = () => { for (const k of F) v[k] = ''; api.setQuery(Object.fromEntries(F.map(k => [k, '']))); ledger(body, api); };
    let rows = [], next = null, seq = 0;
    async function run() {
      for (const k of ['userId', 'otherId', 'min', 'max']) if (v[k] && !/^\d+$/.test(v[k])) { api.toast(`${k} must be a whole number.`, 'warn'); return; }
      api.setQuery(Object.fromEntries(F.map(k => [k, v[k]])));
      const n = ++seq; rows = []; next = null; api.loading(res);
      tot.innerHTML = '';
      if (v.userId || v.otherId || v.from) {
        api.get('panel/robux/totals?' + qs()).then(t => {
          if (n !== seq) return;
          const s = (num, l) => `<div class="rz-card rz-stat"><span class="n">${num}</span><span class="l">${l}</span></div>`;
          tot.innerHTML = s(api.fmt.num(t.count), 'Matching rows') + s(api.fmt.num(t.received), 'R$ received') + s(api.fmt.num(t.sent), 'R$ sent') + s(amount(api, t.net), 'Net');
        }).catch(e => { if (n === seq) tot.innerHTML = `<div class="rz-error" style="grid-column:1/-1">${api.esc(e.message)}</div>`; });
      } else tot.innerHTML = '<div class="rz-faint rz-small" style="grid-column:1/-1">Totals appear when you filter by an account, other party or start date.</div>';
      await more(n);
    }
    async function more(n) {
      try {
        const r = await api.get('panel/robux/transactions?limit=50&' + qs() + (next ? '&before=' + next : ''));
        if (n !== seq) return;
        rows = rows.concat(r.data); next = r.next;
        const t = api.table([
          { key: 'createdAt', label: 'Date', render: x => `<span title="${api.esc(api.fmt.date(x.createdAt))}">${api.esc(api.fmt.date(x.createdAt))}</span>` },
          { key: 'kind', label: 'Type', render: x => api.esc(LABEL[x.kind] || x.kind) },
          { key: 'sender', label: 'Sender', render: x => party(api, x.senderUserId, x.amount > 0 ? x.groupId : null) },
          { key: 'recipient', label: 'Recipient', render: x => party(api, x.recipientUserId, x.amount < 0 ? x.groupId : null) },
          { key: 'amount', label: 'Amount (on this account)', num: true, render: x => amount(api, x.amount) },
          { key: 'status', label: 'Status', render: x => x.status === 'pending' ? '<span class="rz-badge amber">pending</span>' : '<span class="rz-badge green">completed</span>' },
          { key: 'description', label: 'Description', cls: 'long' },
        ], rows, { empty: 'No transactions match.' });
        const pager = api.h(`<div class="rz-pager"><span>${rows.length.toLocaleString()} shown</span>${next ? '<button class="rz-btn sm">Load more</button>' : '<span class="rz-faint">End</span>'}</div>`);
        pager.querySelector('button')?.addEventListener('click', e => { e.target.disabled = true; more(n); });
        res.replaceChildren(t, pager);
      } catch (e) { if (n === seq) api.fail(res, e); }
    }
    run();
  }

  async function patterns(body, api) {
    const days = +api.query.get('days') || 7, large = +api.query.get('large') || 1000;
    body.innerHTML = `<form class="rz-toolbar" id="pf"><div class="rz-field"><label for="p-days">Window</label><select class="rz-input" id="p-days">${[1, 7, 30, 90].map(d => `<option value="${d}" ${d === days ? 'selected' : ''}>Last ${d} day${d === 1 ? '' : 's'}</option>`).join('')}</select></div>
      <div class="rz-field"><label for="p-large">Large transfer (R$ ≥)</label><input class="rz-input" id="p-large" inputmode="numeric" value="${large}" style="width:140px"></div><button class="rz-btn rz-btn-primary">Update</button></form><div id="p-res"></div>`;
    const res = body.querySelector('#p-res');
    body.querySelector('#pf').addEventListener('submit', e => { e.preventDefault(); const l = body.querySelector('#p-large').value.trim(); if (!/^\d+$/.test(l)) return api.toast('Enter a whole number.', 'warn'); api.setQuery({ days: body.querySelector('#p-days').value, large: l }); patterns(body, api); });
    api.loading(res);
    try {
      const r = await api.get(`panel/robux/patterns?days=${days}&large=${large}`);
      const card = (title, help, el) => { const c = api.h(`<section class="rz-card flush"><div class="rz-card-h"><div><h2>${title}</h2><div class="rz-faint rz-small">${help}</div></div></div></section>`); c.append(el); return c; };
      const link = (uid, extra) => `<a class="rz-small" href="/robux?userId=${uid}${extra || ''}" data-link>ledger →</a>`;
      const grid = api.h('<div class="rz-grid cols-2"></div>');
      grid.append(
        card('Many senders into one account', 'Gifts and trades received from 3+ different accounts.', api.table([
          { key: 'u', label: 'Recipient', render: x => api.user(x.userId) }, { key: 'senders', label: 'Senders', num: true }, { key: 'count', label: 'Transfers', num: true },
          { key: 'total', label: 'R$ in', num: true, render: x => api.fmt.num(x.total) }, { key: 'l', label: '', render: x => link(x.userId, '&dir=in&kind=transfers') }], r.funnels, { empty: 'Nothing suspicious in this window.' })),
        card('One account paying many', 'Gifts and trades sent to 3+ different accounts.', api.table([
          { key: 'u', label: 'Sender', render: x => api.user(x.userId) }, { key: 'recipients', label: 'Recipients', num: true }, { key: 'count', label: 'Transfers', num: true },
          { key: 'total', label: 'R$ out', num: true, render: x => api.fmt.num(x.total) }, { key: 'l', label: '', render: x => link(x.userId, '&dir=out&kind=transfers') }], r.spreaders, { empty: 'Nothing suspicious in this window.' })),
        card('Large transfers', `User-to-user moves of R$ ${api.fmt.num(large)} or more.`, api.table([
          { key: 'createdAt', label: 'When', render: x => api.when(x.createdAt) }, { key: 'kind', label: 'Type', render: x => api.esc(LABEL[x.kind] || x.kind) },
          { key: 's', label: 'Sender', render: x => api.user(x.senderUserId) }, { key: 'r', label: 'Recipient', render: x => x.recipientUserId ? api.user(x.recipientUserId) : '' },
          { key: 'amount', label: 'R$', num: true, render: x => api.fmt.num(x.amount) }], r.large, { empty: 'No large transfers in this window.' })),
        card('Admin adjustments', 'Robux granted or removed by staff (Economy tools › Robux Grant).', api.table([
          { key: 'u', label: 'Account', render: x => api.user(x.userId) }, { key: 'count', label: 'Adjustments', num: true },
          { key: 'total', label: 'Net R$', num: true, render: x => amount(api, x.total) }, { key: 'l', label: '', render: x => link(x.userId, '&kind=Adjustment') }], r.adjustments, { empty: 'No adjustments in this window.' })),
      );
      res.replaceChildren(grid);
    } catch (e) { api.fail(res, e); }
  }
})();
