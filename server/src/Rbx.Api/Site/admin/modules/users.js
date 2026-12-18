// Users: search / filter / sort every account, and a detail page per user. API: Site/AdminPanel/AdminPanelUsers.cs.
(() => {
  const TIERS = [[20000, '$200+'], [10000, '$100+'], [5000, '$50+'], [2000, '$20+'], [1000, '$10+'], [1, 'Supporter']];
  const tier = c => (TIERS.find(([min]) => c >= min) || [0, ''])[1];
  const statusBadge = s => s === 'terminated' ? '<span class="rz-badge red">Terminated</span>' : s === 'banned' ? '<span class="rz-badge amber">Banned</span>' : '<span class="rz-badge green">Good standing</span>';

  RzAdmin.register({
    key: 'users', title: 'Users', section: 'People', icon: 'users', order: 10, roles: ['account_integrity', 'moderators', 'economy'],
    description: 'Find any account by id, username or display name; filter by status, staff and donors; sort by last login, join, activity, message, Robux, donations or creation date. Open a user for their full profile, moderation, money, usernames and security.',
    mount(el, api) { return api.params[0] ? detail(el, api, api.params[0]) : list(el, api); },
  });

  function list(el, api) {
    const q = api.query;
    const st = { q: q.get('q') || '', status: q.get('status') || 'any', staff: q.get('staff') || 'any', donor: q.get('donor') || 'any', sort: q.get('sort') || 'id', dir: q.get('dir') || 'desc', offset: +q.get('offset') || 0 };
    const money = api.can('economy', 'account_integrity');
    const sel = (id, label, opts, v) => `<div class="rz-field"><label for="${id}">${label}</label><select class="rz-input" id="${id}">${opts.map(([k, t]) => `<option value="${k}" ${k === v ? 'selected' : ''}>${t}</option>`).join('')}</select></div>`;
    el.innerHTML = `<div class="rz-page-head"><div><h1>Users</h1><p>Every account. Click a row for details.</p></div></div>
      <form class="rz-toolbar" id="uf" role="search">
        <div class="rz-field" style="flex:1 1 220px"><label for="u-q">Search</label><input class="rz-input" id="u-q" placeholder="ID, username or display name" value="${api.esc(st.q)}"></div>
        ${sel('u-status', 'Status', [['any', 'Any'], ['active', 'Banned or terminated'], ['clean', 'Never moderated'], ['warned', 'Warned'], ['banned', 'Banned'], ['terminated', 'Terminated']], st.status)}
        ${sel('u-staff', 'Staff', [['any', 'Anyone'], ['staff', 'Staff only'], ['nonstaff', 'Non-staff']], st.staff)}
        ${money ? sel('u-donor', 'Donors', [['any', 'Anyone'], ['donor', 'Donors only']], st.donor) : ''}
        ${sel('u-sort', 'Sort by', [['id', 'User ID'], ['created', 'Created'], ['lastLogin', 'Last login'], ['lastJoin', 'Last game join'], ['lastActive', 'Last active'], ['lastMessage', 'Last message'], ...(money ? [['robux', 'Robux'], ['donations', 'Donations']] : []), ['username', 'Username']], st.sort)}
        ${sel('u-dir', 'Order', [['desc', 'Descending'], ['asc', 'Ascending']], st.dir)}
        <button class="rz-btn rz-btn-primary" type="submit">Apply</button></form>
      <div class="rz-card flush" id="u-res"></div>`;
    const res = el.querySelector('#u-res');
    const read = () => { st.q = el.querySelector('#u-q').value.trim(); for (const k of ['status', 'staff', 'donor', 'sort', 'dir']) { const x = el.querySelector('#u-' + k); if (x) st[k] = x.value; } };
    el.querySelector('#uf').addEventListener('submit', e => { e.preventDefault(); read(); st.offset = 0; load(); });
    el.querySelectorAll('select').forEach(s => s.addEventListener('change', () => { read(); st.offset = 0; load(); }));
    let seq = 0;
    async function load() {
      api.setQuery({ q: st.q, status: st.status === 'any' ? '' : st.status, staff: st.staff === 'any' ? '' : st.staff, donor: st.donor === 'any' ? '' : st.donor, sort: st.sort === 'id' ? '' : st.sort, dir: st.dir === 'desc' ? '' : st.dir, offset: st.offset || '' });
      const n = ++seq; api.loading(res);
      try {
        const r = await api.get(`panel/users?q=${encodeURIComponent(st.q)}&status=${st.status}&staff=${st.staff}&donor=${st.donor}&sort=${st.sort}&dir=${st.dir}&offset=${st.offset}&limit=50`);
        if (n !== seq) return;
        const cols = [
          { key: 'user', label: 'User', render: u => api.user(u.id) },
          { key: 'status', label: 'Status', render: u => statusBadge(u.status) + (u.staff ? ' <span class="rz-badge blue">Staff</span>' : '') },
          ...(r.money ? [{ key: 'robux', label: 'Robux', num: true, sort: true, render: u => api.fmt.num(u.robux) }, { key: 'donations', label: 'Donated', num: true, sort: true, render: u => u.donatedCents ? `${api.fmt.usd(u.donatedCents)} <span class="rz-faint rz-small">${tier(u.donatedCents)}</span>` : '<span class="rz-faint">–</span>' }] : []),
          { key: 'created', label: 'Created', sort: true, render: u => api.esc(api.fmt.day(u.created)) },
          { key: 'lastLogin', label: 'Last login', sort: true, render: u => api.when(u.lastLogin) },
          { key: 'lastJoin', label: 'Last join', sort: true, render: u => api.when(u.lastJoin) },
          { key: 'lastActive', label: 'Last active', sort: true, render: u => api.when(u.lastActive) },
          { key: 'lastMessage', label: 'Last message', sort: true, render: u => api.when(u.lastMessage) },
        ];
        const t = api.table(cols, r.data, { sort: { key: st.sort, dir: st.dir }, empty: 'No users match these filters.', onRow: u => api.go('/users/' + u.id),
          onSort: k => { st.dir = st.sort === k && st.dir === 'desc' ? 'asc' : 'desc'; st.sort = k; st.offset = 0; el.querySelector('#u-sort').value = k; el.querySelector('#u-dir').value = st.dir; load(); } });
        const pager = api.h(`<div class="rz-pager"><span>${r.data.length ? `${st.offset + 1}–${st.offset + r.data.length}` : '0'}${r.hasMore ? '' : ' (end)'}</span><span class="rz-row"><button class="rz-btn sm" data-p="-1" ${st.offset ? '' : 'disabled'}>Previous</button><button class="rz-btn sm" data-p="1" ${r.hasMore ? '' : 'disabled'}>Next</button></span></div>`);
        pager.querySelectorAll('[data-p]').forEach(b => b.onclick = () => { st.offset = Math.max(0, st.offset + 50 * +b.dataset.p); load(); });
        res.replaceChildren(t, pager);
      } catch (e) { if (n === seq) api.fail(res, e); }
    }
    load();
  }

  async function detail(el, api, id) {
    if (!/^\d+$/.test(id)) return api.go('/users');
    api.loading(el);
    let d;
    try { d = await api.get('panel/users/' + id); } catch (e) { el.innerHTML = `<a href="/users" data-link class="rz-small">← Users</a>`; el.append(api.h('<div style="margin-top:12px"></div>')); api.fail(el.lastChild, e); return; }
    const p = d.profile, f = d.facts, E = api.esc, F = api.fmt;
    api.title(p.username);
    const tool = (mod, op, qs, label) => `<a class="rz-btn sm" href="/${mod}/${op}?${qs}" data-link>${label}</a>`;
    const card = (title, body, extra = '') => `<section class="rz-card"><div class="rz-row" style="justify-content:space-between;margin-bottom:12px"><h2 style="font-size:15px">${title}</h2>${extra}</div>${body}</section>`;
    const kv = rows => `<dl class="rz-kv">${rows.filter(Boolean).map(([k, v]) => `<dt>${k}</dt><dd>${v === '' || v == null ? '<span class="rz-faint">–</span>' : v}</dd>`).join('')}</dl>`;
    const unavailable = x => x && x.unavailable ? '<div class="rz-empty">Not available yet (that feature isn\'t installed on this server).</div>' : null;
    const tableHtml = (cols, rows, empty) => { const w = api.h('<div></div>'); w.append(api.table(cols, rows, { empty })); return w; };

    el.innerHTML = `<a href="/users" data-link class="rz-small">← Users</a>
      <div class="rz-card" style="margin:12px 0 16px;display:flex;gap:18px;align-items:center;flex-wrap:wrap">
        <img class="rz-avatar lg" alt="" src="${api.url('panel/headshot/' + p.id)}" onerror="this.style.visibility='hidden'">
        <div style="flex:1;min-width:220px"><h1 style="font-size:22px">${E(p.displayName)}</h1><div class="rz-muted">@${E(p.username)}${api.copyHtml(p.username, 'username')} · #${p.id}${api.copyHtml(String(p.id), 'user id')}</div>
          <div class="rz-row" style="margin-top:8px">${statusBadge(f.status)}${p.staff ? `<span class="rz-badge blue">Staff: ${E(p.roles.join(', '))}</span>` : ''}${p.verified ? '<span class="rz-badge blue">Verified</span>' : ''}${p.premium && new Date(p.premium.expiresAt) > new Date() ? '<span class="rz-badge">Roblox Plus</span>' : ''}${d.money && d.money.donatedCents ? `<span class="rz-badge green">Donor ${tier(d.money.donatedCents)}</span>` : ''}${p.under13 ? '<span class="rz-badge">Under 13</span>' : ''}</div></div>
        <div class="rz-row">
          ${api.can('account_integrity') ? `<a class="rz-btn sm" href="/activity/${p.id}" data-link>${api.icon('activity')} Activity</a>` : ''}${api.can('account_integrity', 'moderators') ? `<a class="rz-btn sm" href="/security/${p.id}" data-link>${api.icon('shield')} Security</a>` : ''}
          ${api.can('moderators') ? tool('account-tools', 'moderate-user', 'userIds=' + p.id, 'Moderate') + tool('account-tools', 'rename-user', 'userId=' + p.id, 'Reset name') : ''}
          ${api.can('account_integrity') ? tool('account-tools', 'reset-password', 'userId=' + p.id, 'Reset password') : ''}
          ${api.can('economy') ? tool('economy-tools', 'grant-robux', 'userIds=' + p.id, 'Adjust Robux') : ''}
          ${api.can('account_integrity') ? tool('inventory-tools', 'user-assets', 'userId=' + p.id + '&run=1', 'Inventory') + tool('message-tools', 'user-messages', 'userId=' + p.id + '&run=1', 'Inbox') : ''}
          <a class="rz-btn sm" href="${api.main}/users/${p.id}/profile" target="_blank" rel="noopener">Profile ${api.icon('external')}</a></div></div>
      <div class="rz-grid cols-2" id="ud"></div>`;
    const grid = el.querySelector('#ud');
    const add = html => { const x = api.h(html); grid.append(x); return x; };

    add(card('Profile', kv([
      ['Created', `${E(F.date(p.created))} <span class="rz-faint">(${E(F.ago(p.created))})</span>`],
      ['Display name', E(p.displayName)], ['Status text', E(p.statusText)], ['About', E(p.about).slice(0, 600)],
      p.email !== null && p.email !== undefined || d.access.personal ? ['Email', p.email ? `${E(p.email)} ${p.emailVerified && !p.emailVerified.unavailable ? '<span class="rz-badge green">verified</span>' : '<span class="rz-badge">unverified</span>'}` : ''] : null,
      d.access.personal ? ['Birthdate', E(p.birthdate)] : null,
      ['Inventory', p.inventoryPublic ? 'Public' : 'Private'],
      p.premium ? ['Roblox Plus', `${E(F.day(p.premium.startedAt))} → ${E(F.day(p.premium.expiresAt))}${p.premium.renewalEnabled ? '' : ' (not renewing)'}`] : null,
    ])));
    add(card('Activity', kv([
      ['Last login', api.when(f.lastLogin)], ['Last game join', api.when(f.lastJoin)], ['Last active', api.when(p.lastActive)], ['Last message', api.when(f.lastMessage)],
      ['Friends', F.num(d.stats.friends)], ['Followers', F.num(d.stats.followers)], ['Groups', F.num(d.stats.groups)], ['Items owned', F.num(d.stats.items)],
      ['Experiences made', F.num(d.stats.experiences)], ['Games played', `${F.num(d.stats.gamesPlayed)} <span class="rz-faint">(${F.num(Math.round(d.stats.secondsPlayed / 3600))} h)</span>`],
    ]), api.can('account_integrity') ? `<a class="rz-small" href="/activity/${p.id}" data-link>Full timeline →</a>` : ''));

    if (d.money) {
      const pk = d.money.perks;
      const perks = [pk.customPfp && 'Custom PFP', pk.gifPfp && 'GIF PFP', pk.colors && 'Profile colors', pk.fonts && 'Profile fonts', pk.autoApprove && 'UGC auto-approve', pk.maxUsernames > 1 && `${pk.maxUsernames} usernames`].filter(Boolean);
      const c = add(card('Robux & donations', kv([['Robux', F.robux(d.money.robux)], ['Donated (verified)', `${F.usd(d.money.donatedCents)} ${d.money.donatedCents ? `<span class="rz-badge green">${tier(d.money.donatedCents)}</span>` : ''}`],
        ['Donor perks', perks.length ? perks.map(x => `<span class="rz-badge">${x}</span>`).join(' ') : '<span class="rz-faint">none</span>']]), `<a class="rz-small" href="/donors?userId=${p.id}" data-link>Donations →</a>`));
      const dn = unavailable(d.donations);
      if (dn) c.insertAdjacentHTML('beforeend', dn);
      else if (d.donations.length) c.append(api.h('<h3 style="font-size:13px;margin:16px 0 8px">Donation history</h3>'), tableHtml([
        { key: 'createdAt', label: 'Date', render: x => E(F.day(x.createdAt)) }, { key: 'amountCents', label: 'Amount', num: true, render: x => `${F.usd(x.amountCents)} ${x.currency !== 'USD' ? E(x.currency) : ''}` },
        { key: 'provider', label: 'Source' }, { key: 'status', label: 'Status', render: x => ['<span class="rz-badge green">verified</span>', '<span class="rz-badge red">refunded</span>', '<span class="rz-badge amber">disputed</span>'][x.status] || x.status },
      ], d.donations));
      const tx = add(card('Recent transactions', '', `<a class="rz-small" href="/robux?userId=${p.id}" data-link>All →</a>`));
      tx.append(tableHtml([
        { key: 'createdAt', label: 'When', render: x => api.when(x.createdAt) }, { key: 'kind', label: 'Type' }, { key: 'description', label: 'Description', cls: 'long' },
        { key: 'cp', label: 'Other party', render: x => x.counterpartyUserId ? api.user(x.counterpartyUserId) : x.counterpartyGroupId ? 'Group ' + x.counterpartyGroupId : '' },
        { key: 'amount', label: 'Amount', num: true, render: x => `<span style="color:${x.amount < 0 ? 'var(--rz-danger)' : 'var(--rz-success)'}">${x.amount > 0 ? '+' : ''}${F.num(x.amount)}</span>` },
      ], d.transactions, 'No transactions.'));
    }

    const un = add(card('Usernames', ''));
    const owned = d.usernames.owned;
    un.insertAdjacentHTML('beforeend', kv([
      ['Active', `<b>${E(p.username)}</b>`],
      ['Owned', owned.unavailable ? '<span class="rz-faint">not available on this server</span>' : owned.length ? owned.map(o => `<span class="rz-badge ${o.username.toLowerCase() === p.username.toLowerCase() ? 'blue' : ''}" title="Claimed ${E(F.date(o.createdAt))}">${E(o.username)}</span>`).join(' ') : '<span class="rz-faint">only the active one</span>'],
      ['Previous', d.usernames.history.length ? d.usernames.history.map(x => `<span title="${E(F.date(x.changedAt))}">${E(x.username)}</span>`).join(', ') : ''],
    ]));

    const pf = add(card('Profile pictures', ''));
    if (unavailable(d.pfp)) pf.insertAdjacentHTML('beforeend', unavailable(d.pfp));
    else if (!d.pfp.length) pf.insertAdjacentHTML('beforeend', '<div class="rz-faint">Uses the avatar headshot (no custom picture uploaded).</div>');
    else pf.insertAdjacentHTML('beforeend', `<div class="rz-row" style="align-items:flex-start">${d.pfp.map(x => `<div style="text-align:center;width:92px">${api.can('moderators') ? `<a href="/pfp?userId=${p.id}" data-link><img src="${api.url('pfp/' + x.id + '/image')}" alt="Picture ${x.id}" loading="lazy" style="width:76px;height:76px;border-radius:50%;object-fit:cover;background:var(--rz-surface-2)"></a>` : ''}<div class="rz-small"><span class="rz-badge ${x.status === 'active' ? 'green' : x.status === 'removed' ? 'red' : ''}">${E(x.status)}</span></div><div class="rz-faint rz-small">${E(x.kind)} · ${E(F.day(x.createdAt))}</div></div>`).join('')}</div>`);

    if (d.moderation) {
      const m = add(card('Moderation history', '', api.can('moderators') ? `<a class="rz-small" href="/account-tools/lift-moderation?userIds=${p.id}" data-link>Lift…</a>` : ''));
      m.append(tableHtml([
        { key: 'createdAt', label: 'Date', render: x => E(F.date(x.createdAt)) },
        { key: 'kind', label: 'Action', render: x => `${E(x.kind)} ${x.active ? '<span class="rz-badge red">active</span>' : ''}` },
        { key: 'reason', label: 'Reason', cls: 'long', render: x => E(x.reason) + (x.note ? `<div class="rz-faint rz-small">${E(x.note)}</div>` : '') },
        { key: 'endsAt', label: 'Ends', render: x => x.kind === 'Warning' ? '' : x.endsAt ? E(F.date(x.endsAt)) : 'never' },
      ], d.moderation, 'Never moderated.'));
    }
    if (d.security) {
      const s = add(card('Security', '', `<span class="rz-badge ${d.security.totp ? 'green' : ''}">${d.security.totp ? 'Authenticator on' : 'No authenticator'}</span>`));
      if (unavailable(d.security)) s.insertAdjacentHTML('beforeend', unavailable(d.security));
      else {
        s.append(api.h('<h3 style="font-size:13px;margin:0 0 8px">Signed-in sessions</h3>'), tableHtml([
          { key: 'createdAt', label: 'Signed in', render: x => api.when(x.createdAt) }, { key: 'lastSeenAt', label: 'Last seen', render: x => api.when(x.lastSeenAt) },
          { key: 'ip', label: 'IP', render: x => `<span class="rz-mono">${E(x.ip || '')}</span>` }, { key: 'ua', label: 'Device', cls: 'long', render: x => E((x.userAgent || '').slice(0, 90)) },
          { key: 'two', label: '2-step', render: x => x.twoStepAt ? 'yes' : '' },
        ], d.security.sessions, 'No active sessions.'));
        if (d.security.devices.length) s.append(api.h('<h3 style="font-size:13px;margin:16px 0 8px">Trusted devices</h3>'), tableHtml([
          { key: 'label', label: 'Device' }, { key: 'createdAt', label: 'Trusted', render: x => E(F.day(x.createdAt)) }, { key: 'expiresAt', label: 'Expires', render: x => x.revokedAt ? '<span class="rz-badge">revoked</span>' : E(F.day(x.expiresAt)) },
        ], d.security.devices));
        s.append(api.h('<h3 style="font-size:13px;margin:16px 0 8px">Security events</h3>'), tableHtml([
          { key: 'createdAt', label: 'When', render: x => api.when(x.createdAt) }, { key: 'kind', label: 'Event' }, { key: 'device', label: 'Device' },
          { key: 'ip', label: 'IP', render: x => `<span class="rz-mono">${E(x.ip || '')}</span>` }, { key: 'details', label: 'Details', cls: 'long' },
        ], d.security.events, 'No security events recorded.'));
      }
    }
    if (d.staffActions) {
      const a = add(card('Staff actions on this account', ''));
      a.append(tableHtml([
        { key: 'createdAt', label: 'When', render: x => api.when(x.createdAt) }, { key: 'adminUserId', label: 'Staff', render: x => api.user(x.adminUserId) },
        { key: 'action', label: 'Action', render: x => `<span class="rz-mono">${E(x.action)}</span>` }, { key: 'details', label: 'Details', cls: 'long' },
      ], d.staffActions, 'No staff actions.'));
    }
  }
})();
