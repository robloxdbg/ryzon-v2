// Lookups: Discord id <-> user, redeem codes and who redeemed them, every copy of an item, a user's Robux ledger, inventory,
// trades and shared (masked) IPs. Read only, except terming a copy (Site/Stock/TermedCopies.cs). API: Site/AdminPanel/AdminLookups.cs. URL: /lookups/<tab>?q=..(&other=..)
(() => {
  const TABS = [
    { k: 'discord', t: 'Discord', roles: ['account_integrity', 'moderators', 'economy', 'marketplace'], ph: 'Discord id, Discord username, user id or username' },
    { k: 'codes', t: 'Redeem codes', roles: ['economy'], ph: 'Code or note (empty = all codes)', user: true },
    { k: 'item', t: 'Item owners', roles: ['economy', 'marketplace', 'account_integrity', 'moderators'], ph: 'Catalog item id' },
    { k: 'transactions', t: 'Transactions', roles: ['economy', 'account_integrity'], ph: 'User id or username' },
    { k: 'inventory', t: 'Inventory', roles: ['economy', 'marketplace', 'account_integrity', 'moderators'], ph: 'User id or username' },
    { k: 'trades', t: 'Trades', roles: ['economy', 'marketplace', 'account_integrity', 'moderators'], ph: 'User id or username', other: true },
    { k: 'ips', t: 'Shared IPs', roles: ['account_integrity'], ph: 'User id or username' },
  ];

  RzAdmin.register({
    key: 'lookups', title: 'Lookups', section: 'People', icon: 'search', order: 15, roles: ['account_integrity', 'moderators', 'economy', 'marketplace'],
    description: 'Look anything up: a Discord id to its Ryzon account (and back), every redeem code and who redeemed it when, every copy of an item and its owner, a user\'s Robux ledger, inventory, trades, and accounts sharing an IP (masked).',
    mount(el, api) {
      const tabs = TABS.filter(t => api.can(...t.roles));
      const tab = tabs.find(t => t.k === api.params[0]) || tabs[0];
      if (!tab) { el.innerHTML = '<div class="rz-empty">Not available to your department.</div>'; return; }
      const q = api.query.get('q') || '', other = api.query.get('other') || '', user = api.query.get('user') || '';
      el.innerHTML = `<div class="rz-page-head"><div><h1>Lookups</h1><p>Cross-references. Every name and item links onward.</p></div></div>
        <div class="rz-tabs" role="tablist">${tabs.map(t => `<a href="/lookups/${t.k}" data-link role="tab" class="${t === tab ? 'on' : ''}" aria-selected="${t === tab}">${t.t}</a>`).join('')}</div>
        <form class="rz-toolbar" id="lk-f" role="search">
          <div class="rz-field" style="flex:1 1 260px"><label for="lk-q">${tab.user ? 'Code' : 'Look up'}</label><input class="rz-input" id="lk-q" placeholder="${api.esc(tab.ph)}" value="${api.esc(q)}"></div>
          ${tab.user ? `<div class="rz-field"><label for="lk-user">Redeemed by (user)</label><input class="rz-input" id="lk-user" placeholder="User id or username" value="${api.esc(user)}"></div>` : ''}
          ${tab.other ? `<div class="rz-field"><label for="lk-other">With (optional)</label><input class="rz-input" id="lk-other" placeholder="Other user" value="${api.esc(other)}"></div>` : ''}
          <button class="rz-btn rz-btn-primary" type="submit">Look up</button></form><div id="lk-res" class="rz-stack"></div>`;
      const res = el.querySelector('#lk-res');
      el.querySelector('#lk-f').addEventListener('submit', e => {
        e.preventDefault();
        const v = id => el.querySelector(id)?.value.trim() || '';
        const p = new URLSearchParams(Object.entries({ q: v('#lk-q'), user: v('#lk-user'), other: v('#lk-other') }).filter(([, x]) => x));
        api.go(`/lookups/${tab.k}${p.size ? '?' + p : ''}`);
      });
      // User chips inside html strings are placeholders (chip(id)); swap in live api.user() nodes so their names load.
      const mo = new MutationObserver(() => res.querySelectorAll('span[data-u]').forEach(s => s.replaceWith(api.user(s.dataset.u))));
      mo.observe(res, { childList: true, subtree: true });
      if (tab.k === 'codes' && /^\d+$/.test(api.params[1] || '')) code(res, api, api.params[1]);
      else if (!q && tab.k !== 'codes') res.innerHTML = '<div class="rz-empty">Enter something to look up.</div>';
      else VIEWS[tab.k](res, api, q, tab.k === 'codes' ? user : other);
      return () => mo.disconnect();
    },
  });

  // ---- helpers ----
  const chip = id => `<span data-u="${+id}"></span>`;
  const look = (tab, q, label) => `<a href="/lookups/${tab}?q=${encodeURIComponent(q)}" data-link>${label}</a>`;
  const itemCell = (api, id, name, thumb) => `<span class="rz-row" style="gap:8px;flex-wrap:nowrap">${thumb ? `<img src="${api.esc(thumb)}" alt="" width="40" height="40" loading="lazy" style="object-fit:contain;border-radius:6px;background:var(--rz-bg-2, transparent)">` : ''}<span>${look('item', id, api.esc(name || '#' + id))}<br><span class="rz-faint rz-small">#${id}</span></span></span>`;
  const amount = (api, n) => `<span style="color:${n < 0 ? 'var(--rz-danger)' : 'var(--rz-success)'};font-variant-numeric:tabular-nums">${n > 0 ? '+' : ''}${api.fmt.num(n)}</span>`;
  const stat = (n, l) => `<div class="rz-card rz-stat"><span class="n">${n}</span><span class="l">${l}</span></div>`;
  const yes = (b, t = 'Yes') => b ? `<span class="rz-badge green">${t}</span>` : '<span class="rz-faint">No</span>';
  const userLinks = (id, api) => `<span class="rz-small">${[api.can('economy', 'account_integrity') && look('transactions', id, 'ledger'), look('inventory', id, 'inventory'), look('trades', id, 'trades'), api.can('economy') && `<a href="/lookups/codes?user=${id}" data-link>codes</a>`, api.can('account_integrity') && look('ips', id, 'IPs')].filter(Boolean).join(' · ')}</span>`;
  // Paged table: fetch(offset) -> {data, hasMore}; draw(rows) -> element.
  async function paged(box, api, fetch, draw, size) {
    let off = 0;
    const load = async () => {
      api.loading(box);
      try {
        const r = await fetch(off);
        const pager = api.h(`<div class="rz-pager"><span>${r.data.length ? `${off + 1}–${off + r.data.length}` : '0'}${r.hasMore ? '' : ' (end)'}</span><span class="rz-row"><button class="rz-btn sm" data-p="-1" ${off ? '' : 'disabled'}>Previous</button><button class="rz-btn sm" data-p="1" ${r.hasMore ? '' : 'disabled'}>Next</button></span></div>`);
        pager.querySelectorAll('[data-p]').forEach(b => b.onclick = () => { off = Math.max(0, off + size * +b.dataset.p); load(); });
        box.replaceChildren(draw(r), pager);
      } catch (e) { api.fail(box, e); }
    };
    await load();
    return load;
  }
  const card = (api, title, sub) => { const c = api.h(`<section class="rz-card flush"><div class="rz-card-h"><div><h2>${title}</h2>${sub ? `<div class="rz-faint rz-small">${sub}</div>` : ''}</div></div><div></div></section>`); return [c, c.lastChild]; };

  const VIEWS = {
    async discord(res, api, q) {
      api.loading(res);
      try {
        const r = await api.get('panel/lookups/discord?q=' + encodeURIComponent(q));
        if (!r.data.length) { res.innerHTML = '<div class="rz-empty">No Ryzon account is linked to that Discord id or name.</div>'; return; }
        res.replaceChildren(...r.data.map(d => {
          const kv = [
            ['Ryzon account', chip(d.userId) + ' ' + userLinks(d.userId, api)],
            ['Matched by', api.esc(d.matchedBy)],
            ['Discord id', d.discordId ? `<span class="rz-mono">${api.esc(d.discordId)}</span>` : '<span class="rz-faint">Not linked</span>'],
            ['Discord name', d.discordUsername ? `${api.esc(d.discordDisplayName || d.discordUsername)} <span class="rz-muted">@${api.esc(d.discordUsername)}</span> <span class="rz-faint rz-small">(saved ${api.when(d.profileUpdatedAt)})</span>` : '<span class="rz-faint">Not stored</span>'],
            ['Server member', yes(d.member) + (d.verifiedAt ? ` <span class="rz-faint rz-small">verified ${api.when(d.verifiedAt)}</span>` : '')],
            ['Booster', yes(d.booster, 'Boosting')],
            ['Boost rewards', d.boost ? `${d.boost.count} boost(s) since ${api.esc(api.fmt.day(d.boost.since))} · paid through ${api.esc(api.fmt.day(d.boost.paidThrough))}` : '<span class="rz-faint">None</span>'],
            ['Donor role', d.donorTier ? api.esc(d.donorTier) + (d.donorCents != null ? ` <span class="rz-faint rz-small">${api.fmt.usd(d.donorCents)} floor</span>` : '') : '<span class="rz-faint">None</span>'],
            ['Staff', d.staff ? `<span class="rz-badge blue">${api.esc(d.roles.join(', '))}</span>${d.adminViaDiscord ? ' <span class="rz-badge amber">via Discord role</span>' : ''}` : '<span class="rz-faint">No</span>'],
          ];
          return api.h(`<section class="rz-card"><dl class="rz-kv">${kv.map(([k, v]) => `<dt>${k}</dt><dd>${v}</dd>`).join('')}</dl></section>`);
        }));
      } catch (e) { api.fail(res, e); }
    },

    async codes(res, api, q, user) {
      const [c, box] = card(api, user ? `Codes redeemed by ${api.esc(user)}` : 'Redeem codes', 'Click a code for every redemption.');
      res.replaceChildren(c);
      await paged(box, api, off => api.get(`panel/lookups/codes?q=${encodeURIComponent(q)}&user=${encodeURIComponent(user || '')}&offset=${off}&limit=50`), r => api.table([
        { key: 'code', label: 'Code', render: x => `<a href="/lookups/codes/${x.id}" data-link class="rz-mono">${api.esc(x.code)}</a>${x.note ? `<br><span class="rz-faint rz-small">${api.esc(x.note)}</span>` : ''}` },
        { key: 'reward', label: 'Reward', render: x => [x.robux ? `R$ ${api.fmt.num(x.robux)}` : '', x.itemId ? itemCell(api, x.itemId, x.itemName, x.thumbnail) : ''].filter(Boolean).join('<br>') },
        { key: 'req', label: 'Who can redeem', render: x => api.esc(x.requirement) },
        { key: 'uses', label: 'Uses', num: true, render: x => `${api.fmt.num(x.uses)} / ${api.fmt.num(x.maxUses)}` },
        { key: 'exp', label: 'Expires', render: x => x.expiresAt ? (x.expired ? '<span class="rz-badge red">expired</span> ' : '') + api.esc(api.fmt.day(x.expiresAt)) : '<span class="rz-faint">never</span>' },
        { key: 'by', label: 'Created', render: x => api.user(x.createdBy, { sub: api.fmt.day(x.createdAt) }) },
        ...(r.userId ? [{ key: 'at', label: 'Redeemed', render: x => api.when(x.redeemedAt) }] : []),
      ], r.data, { empty: 'No codes match.' }), 50);
    },

    async item(res, api, q) {
      if (!/^\d+$/.test(q)) { res.innerHTML = '<div class="rz-empty">Enter a numeric catalog item id.</div>'; return; }
      const head = api.h('<div></div>'), [c, box] = card(api, 'Copies', 'Serial order. Term takes a copy off its owner for good: the serial still exists, but nobody has it and it never goes back on sale.');
      res.replaceChildren(head, c);
      const term = async (x, btn) => {
        const what = x.serial != null ? `serial #${x.serial}` : 'this copy';
        const who = btn.closest('tr').querySelector('[data-owner]')?.innerText.trim().split('\n')[0] || `user ${x.userId}`;
        if (!await api.confirm(`Take ${what} of "${name}" from ${who}? It leaves their inventory and avatar with no refund. The serial still exists, but nobody has it and it won't go back on sale.`, { title: `Term ${what}?`, ok: 'Term it' })) return;
        btn.disabled = true;
        try { await api.post(`stock/copies/${x.id}/term`, { ownerId: x.userId }); api.toast(`Termed ${what}.`, 'success'); } catch (e) { api.toast(e.message || 'Something went wrong.', 'error'); }
        reload();
      };
      let name = '';
      const reload = await paged(box, api, async off => {
        const r = await api.get(`panel/lookups/item/${q}?offset=${off}&limit=100`);
        name = r.item.name;
        head.innerHTML = `<div class="rz-card" style="display:flex;gap:16px;align-items:center;flex-wrap:wrap">${r.item.thumbnail ? `<img src="${api.esc(r.item.thumbnail)}" alt="" width="110" height="110" style="object-fit:contain">` : ''}
          <div style="flex:1;min-width:200px"><h2>${api.esc(r.item.name)}</h2><div class="rz-muted">#${r.item.id} · ${api.esc(r.item.limited)}${r.item.totalQuantity != null ? ` · stock ${api.fmt.num(r.item.remaining ?? 0)} / ${api.fmt.num(r.item.totalQuantity)}` : ''}</div>
          <a class="rz-small" href="${api.main}/catalog/${r.item.id}/item" target="_blank" rel="noopener">Open on site ${api.icon('external')}</a></div>
          <div class="rz-grid cols-3" style="flex:1;min-width:260px">${stat(api.fmt.num(r.totals.copies), r.totals.termed ? `Copies (${api.fmt.num(r.totals.termed)} termed)` : 'Copies')}${stat(api.fmt.num(r.totals.owners), 'Owners')}${stat(api.fmt.num(r.totals.onSale), 'On resale')}</div></div>`;
        return r;
      }, r => api.table([
        { key: 'serial', label: 'Serial', num: true, render: x => x.serial != null ? '#' + x.serial : '<span class="rz-faint">–</span>' },
        { key: 'owner', label: 'Owner', render: x => x.termed ? `<span class="rz-badge red">Termed</span>${x.formerUserId ? ` <span class="rz-faint rz-small">was</span> ${chip(x.formerUserId)}<br><span class="rz-faint rz-small">by</span> ${chip(x.termedBy)} ${api.when(x.termedAt)}` : ''}` : `<span data-owner>${chip(x.userId)}</span>` },
        { key: 'acq', label: 'How acquired', render: x => api.esc(x.acquisition) + (x.pricePaid ? ` <span class="rz-faint rz-small">R$ ${api.fmt.num(x.pricePaid)}</span>` : '') + (x.lastTradeId ? `<br><span class="rz-small">traded (#${x.lastTradeId})</span>` : '') },
        { key: 'at', label: 'Acquired', render: x => api.when(x.acquiredAt) },
        { key: 'resale', label: 'Resale', render: x => x.resalePrice != null ? `<span class="rz-badge amber">On sale R$ ${api.fmt.num(x.resalePrice)}</span>` : '<span class="rz-faint">No</span>' },
        ...(api.can('marketplace') ? [{ key: 'term', label: '', render: x => {
          if (x.termed || !x.collectible) return '';
          const b = api.h('<button class="rz-btn sm rz-btn-danger" type="button">Term</button>'); b.onclick = () => term(x, b); return b;
        } }] : []),
      ], r.data, { empty: 'Nobody owns this item.' }), 100);
    },

    async transactions(res, api, q) {
      const head = api.h('<div class="rz-grid cols-4"></div>'), [c, box] = card(api, 'Robux transactions', 'Newest first. Amounts below zero left this account.');
      res.replaceChildren(head, c);
      await paged(box, api, async off => {
        const r = await api.get(`panel/lookups/transactions?user=${encodeURIComponent(q)}&offset=${off}&limit=50`);
        head.innerHTML = stat(chip(r.userId), 'Account') + stat('R$ ' + api.fmt.num(r.robux), `Balance · ${api.fmt.num(r.totals.count)} rows`) + stat('R$ ' + api.fmt.num(r.totals.received), 'Received') + stat('R$ ' + api.fmt.num(r.totals.sent), 'Sent');
        return r;
      }, r => api.table([
        { key: 'at', label: 'When', render: x => api.when(x.createdAt) },
        { key: 'kind', label: 'Type', render: x => api.esc(x.kind) },
        { key: 'amount', label: 'R$', num: true, render: x => amount(api, x.amount) },
        { key: 'cp', label: 'Counterparty', render: x => x.counterpartyUserId ? api.user(x.counterpartyUserId) : x.counterpartyGroupId ? `<a href="${api.main}/communities/${x.counterpartyGroupId}/group" target="_blank" rel="noopener">Group ${x.counterpartyGroupId}</a>` : '<span class="rz-faint">System</span>' },
        { key: 'description', label: 'Description', cls: 'long' },
      ], r.data, { empty: 'No transactions.' }), 50);
    },

    async inventory(res, api, q) {
      const head = api.h('<div></div>'), [c, box] = card(api, 'Inventory', 'Newest first.');
      res.replaceChildren(head, c);
      await paged(box, api, async off => {
        const r = await api.get(`panel/lookups/inventory?user=${encodeURIComponent(q)}&offset=${off}&limit=60`);
        head.innerHTML = `<div class="rz-row">${chip(r.userId)} <span class="rz-muted">${api.fmt.num(r.total)} items</span> ${userLinks(r.userId, api)}</div>`;
        return r;
      }, r => api.table([
        { key: 'item', label: 'Item', render: x => itemCell(api, x.itemId, x.name, x.thumbnail) },
        { key: 'serial', label: 'Serial', num: true, render: x => x.serial != null ? '#' + x.serial : '' },
        { key: 'acq', label: 'How acquired', render: x => api.esc(x.acquisition) + (x.pricePaid ? ` <span class="rz-faint rz-small">R$ ${api.fmt.num(x.pricePaid)}</span>` : '') },
        { key: 'at', label: 'Acquired', render: x => api.when(x.acquiredAt) },
        { key: 'resale', label: 'Resale', render: x => x.resalePrice != null ? `<span class="rz-badge amber">R$ ${api.fmt.num(x.resalePrice)}</span>` : '' },
      ], r.data, { empty: 'No items.' }), 60);
    },

    async trades(res, api, q, other) {
      const [c, box] = card(api, other ? 'Trades between two users' : 'Trades', 'Newest first.');
      res.replaceChildren(c);
      const side = (items, robux) => [...items.map(i => `${look('item', i.itemId, api.esc(i.name))}${i.serial != null ? ` <span class="rz-faint">#${i.serial}</span>` : ''}`), robux ? `R$ ${api.fmt.num(robux)}` : ''].filter(Boolean).join('<br>') || '<span class="rz-faint">nothing</span>';
      const badge = s => `<span class="rz-badge ${s === 'Completed' ? 'green' : s === 'Open' ? 'blue' : ''}">${api.esc(s)}</span>`;
      await paged(box, api, off => api.get(`panel/lookups/trades?user=${encodeURIComponent(q)}&other=${encodeURIComponent(other || '')}&offset=${off}&limit=50`), r => api.table([
        { key: 'id', label: 'Trade', render: x => `#${x.id}<br>${badge(x.status)}` },
        { key: 'sender', label: 'Sender', render: x => api.user(x.senderId) },
        { key: 'gives', label: 'Sender gives', render: x => side(x.senderItems, x.senderRobux) },
        { key: 'recipient', label: 'Recipient', render: x => api.user(x.recipientId) },
        { key: 'gets', label: 'Recipient gives', render: x => side(x.recipientItems, x.recipientRobux) },
        { key: 'at', label: 'Sent / updated', render: x => api.when(x.createdAt) + '<br>' + api.when(x.updatedAt) },
      ], r.data, { empty: 'No trades.' }), 50);
    },

    async ips(res, api, q) {
      api.loading(res);
      try {
        const r = await api.get('panel/lookups/ips?user=' + encodeURIComponent(q));
        const [c1, b1] = card(api, 'IPs this account signed in from', 'Masked: the same tag means the same address. Raw IPs are never shown.');
        const [c2, b2] = card(api, 'Other accounts seen on the same IPs', 'Possible alts. Shared networks (schools, mobile carriers) also match; check before acting.');
        b1.append(api.table([{ key: 'ip', label: 'IP', render: x => `<span class="rz-mono">${api.esc(x.ip)}</span>` }, { key: 'uses', label: 'Sign-ins', num: true }, { key: 'first', label: 'First', render: x => api.when(x.first) }, { key: 'last', label: 'Last', render: x => api.when(x.last) }], r.ips, { empty: 'No IPs recorded.' }));
        b2.append(api.table([{ key: 'u', label: 'Account', render: x => api.user(x.userId) }, { key: 'ips', label: 'Shared IPs', render: x => x.ips.map(i => `<span class="rz-mono rz-small">${api.esc(i)}</span>`).join('<br>') }, { key: 'last', label: 'Last seen there', render: x => api.when(x.last) }, { key: 'l', label: '', render: x => look('ips', x.userId, 'their IPs') }], r.shared, { empty: 'No other account shares these IPs.' }));
        res.replaceChildren(api.h(`<div class="rz-row">${chip(r.userId)} ${userLinks(r.userId, api)}</div>`), c1, c2);
      } catch (e) { api.fail(res, e); }
    },
  };

  async function code(res, api, id) {
    api.loading(res);
    try {
      const first = await api.get(`panel/lookups/codes/${id}?limit=1`), x = first.code;
      const kv = [['Code', `<span class="rz-mono">${api.esc(x.code)}</span>`], ['Reward', [x.robux ? `R$ ${api.fmt.num(x.robux)}` : '', x.itemId ? itemCell(api, x.itemId, x.itemName, x.thumbnail) : ''].filter(Boolean).join('<br>')],
        ['Who can redeem', api.esc(x.requirement)], ['Uses', `${api.fmt.num(x.uses)} / ${api.fmt.num(x.maxUses)}`], ['Expires', x.expiresAt ? api.esc(api.fmt.date(x.expiresAt)) + (x.expired ? ' <span class="rz-badge red">expired</span>' : '') : 'never'],
        ['Created', chip(x.createdBy) + ' ' + api.when(x.createdAt)], ['Note', api.esc(x.note) || '<span class="rz-faint">–</span>']];
      const [c, box] = card(api, 'Redemptions', 'Newest first.');
      res.replaceChildren(api.h(`<div><a href="/lookups/codes" data-link class="rz-small">← All codes</a><section class="rz-card" style="margin-top:8px"><dl class="rz-kv">${kv.map(([k, v]) => `<dt>${k}</dt><dd>${v}</dd>`).join('')}</dl></section></div>`), c);
      await paged(box, api, off => api.get(`panel/lookups/codes/${id}?offset=${off}&limit=100`), r => api.table([
        { key: 'u', label: 'User', render: u => api.user(u.userId) },
        { key: 'at', label: 'Redeemed', render: u => api.when(u.at) },
        { key: 'g', label: 'Granted', render: u => [u.robux ? `R$ ${api.fmt.num(u.robux)}` : '', u.itemId ? look('item', u.itemId, api.esc(u.itemName)) + (u.serial != null ? ` #${u.serial}` : '') : ''].filter(Boolean).join(' + ') },
      ], r.data, { empty: 'Nobody has redeemed this code yet.' }), 100);
    } catch (e) { api.fail(res, e); }
  }
})();
