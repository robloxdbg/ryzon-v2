// Anti-Sniping: protected limited drops — dashboard, release controls, per-drop evidence, suspicious users.
// Reads: Site/Drops/DropsAdminRead.cs (/__admin/api/drops-admin/*). Writes: Site/Drops/DropsController.cs (/__admin/api/drops/*).
// Every figure comes from drops / drop_announcements / drop_* event tables; a missing value shows "—", never a made-up number.
(() => {
  const DASH = '—';
  const ms = v => v == null ? DASH : Math.abs(v) < 1000 ? `${Math.round(v)} ms` : `${(v / 1000).toFixed(3)} s`;
  // Exact UTC with milliseconds (the server keeps µs; the browser's Date keeps ms).
  const ts = v => v ? new Date(v).toISOString().replace('T', ' ').replace('Z', ' UTC') : DASH;
  const LEVEL = { normal: 'green', suspicious: 'amber', 'highly suspicious': 'red', highly_suspicious: 'red', critical: 'red' };
  const STATE = { Draft: '', Prepared: 'blue', Locked: 'amber', AwaitingAnnouncement: 'amber', Announced: 'blue', PurchasingAuthorized: 'green', SoldOut: '', Cancelled: 'red' };
  const DECISIONS = [['confirmed_automation', 'Confirmed automation'], ['suspicious_unconfirmed', 'Suspicious, unconfirmed'], ['legitimate', 'Legitimate'], ['false_positive', 'False positive'], ['under_investigation', 'Under investigation']];
  const DECISION_TEXT = Object.fromEntries(DECISIONS);
  const urls = new Map(); // drop id -> official URL from POST drops/{id}/key (never re-fetchable)

  RzAdmin.register({
    key: 'anti-sniping', title: 'Anti-Sniping', section: 'Marketplace', icon: 'shield', order: 30, roles: ['marketplace', 'account_integrity'],
    description: 'Protected limited drops: keyed links, Discord announcements, purchase evidence and suspicious buyers.',
    mount(el, api) {
      const { esc, h, fmt } = api;
      const badge = (text, kind) => `<span class="rz-badge ${kind || ''}">${esc(text)}</span>`;
      const lvl = l => l ? badge(l.replace(/_/g, ' '), LEVEL[l] || '') : DASH;
      const stateBadge = s => s ? badge(s, STATE[s] ?? '') : DASH;
      const n = v => v == null ? DASH : fmt.num(v);
      const userCell = id => id ? api.user(id) : DASH; // the chip already shows the current @username
      const discordUrl = a => a && a.guildId && a.channelId && a.messageId ? `https://discord.com/channels/${a.guildId}/${a.channelId}/${a.messageId}` : null;
      const [view, arg] = api.params;
      const tabs = h(`<nav class="rz-tabs" style="overflow-y:hidden">${[['', 'Dashboard'], ['drops', 'Drops'], ['new', 'New drop'], ['users', 'Suspicious users']]
        .map(([k, t]) => `<a href="/anti-sniping${k ? '/' + k : ''}" data-link class="${(view || '') === k || (k === 'drops' && view === 'drop') || (k === 'users' && view === 'user') ? 'on' : ''}">${t}</a>`).join('')}</nav>`);
      el.replaceChildren(h(`<div class="rz-page-head"><div><h1>Anti-Sniping</h1><p class="rz-muted">Protected drops stay unbuyable until the official Discord announcement. Times are server UTC with milliseconds.</p></div></div>`), tabs);
      const body = h('<div class="rz-stack"></div>'); el.append(body);
      api.title('Anti-Sniping');
      const pages = { '': dashboard, drops: dropList, drop: dropPage, new: newDrop, users: userList, user: userPage };
      (pages[view || ''] || dashboard)(body, arg);

      // ---------- dashboard ----------
      async function dashboard(box) {
        const q = api.query;
        const fields = [['from', 'From', 'datetime-local'], ['to', 'To', 'datetime-local'], ['item', 'Item name'], ['itemId', 'Item ID'], ['username', 'Username'], ['userId', 'User ID']];
        const sel = (k, label, opts) => `<label class="rz-field"><span>${label}</span><select class="rz-input" name="${k}">${opts.map(([v, t]) => `<option value="${v}" ${q.get(k) === v ? 'selected' : ''}>${t}</option>`).join('')}</select></label>`;
        const form = h(`<form class="rz-toolbar rz-row">${fields.map(([k, l, t]) => `<label class="rz-field"><span>${l}</span><input class="rz-input" name="${k}" type="${t || 'text'}" value="${esc(q.get(k) || '')}"></label>`).join('')}
          ${sel('type', 'Drop type', [['', 'All'], ['normal', 'Normal'], ['donator', 'Donator']])}
          ${sel('level', 'Suspicion', [['', 'All'], ['normal', 'Normal'], ['suspicious', 'Suspicious'], ['highly_suspicious', 'Highly suspicious']])}
          ${sel('status', 'Purchase status', [['', 'All'], ['committed', 'Committed'], ['blocked', 'Blocked']])}
          <div class="rz-form-actions"><button class="rz-btn rz-btn-primary">Apply</button></div></form>`);
        const out = h('<div class="rz-stack"></div>');
        box.append(form, out);
        form.addEventListener('submit', e => { e.preventDefault(); const o = {}; for (const [k, v] of new FormData(form)) o[k] = v || null; api.setQuery(o); load(o); });
        const load = async o => {
          api.loading(out);
          try {
            const p = new URLSearchParams(Object.entries(o).filter(([, v]) => v).map(([k, v]) => [k, (k === 'from' || k === 'to') ? new Date(v).toISOString() : v]));
            const r = await api.get('drops-admin/dashboard?' + p);
            const t = r.totals || {};
            const stat = (v, l, cls) => `<div class="rz-card rz-stat"><div class="n"${cls ? ' style="color:var(--rz-danger)"' : ''}>${v}</div><div class="l">${esc(l)}</div></div>`;
            out.replaceChildren(h(`<div class="rz-grid cols-4">
              ${stat(n(t.drops), 'Total drops')}${stat(n(t.activeDrops), 'Active drops')}${stat(n(t.purchases), 'Purchases')}${stat(n(t.suspiciousPurchases), 'Suspicious purchases')}
              ${stat(n(t.blockedAttempts), 'Blocked attempts')}${stat(n(t.flaggedUsers), 'Flagged users')}${stat(n(t.preAnnouncementPurchases), 'Pre-announcement purchases (critical)', t.preAnnouncementPurchases ? 'crit' : '')}${stat(n(t.unauthorizedRouteAccesses), 'Unauthorized-route accesses')}
              ${stat(ms(t.avgAnnounceToAccessMs), 'Avg announcement → link open')}${stat(ms(t.avgAccessToPurchaseMs), 'Avg link open → purchase')}</div>`));
            if (r.unavailable?.length) out.append(h(`<div class="rz-alert warn">Not recorded yet (table missing): ${esc(r.unavailable.join(', '))}</div>`));
            const card = h('<div class="rz-card flush"><div class="rz-card-h"><h2>Recent suspicious activity</h2></div></div>');
            card.append(api.table([
              { key: 'at', label: 'When (UTC)', render: x => `<span class="rz-mono">${esc(ts(x.at))}</span>` },
              { key: 'level', label: 'Level', render: x => lvl(x.level) },
              { key: 'score', label: 'Risk', num: true, render: x => n(x.score) },
              { key: 'user', label: 'User', render: x => userCell(x.userId, x.username) },
              { key: 'drop', label: 'Drop', render: x => x.dropId ? `<a href="/anti-sniping/drop/${x.dropId}" data-link>#${x.dropId} ${esc(x.itemName || '')}</a>` : DASH },
              { key: 'summary', label: 'Evidence', cls: 'long', render: x => esc(x.summary || DASH) },
            ], r.recent || [], { empty: 'No suspicious activity recorded.', onRow: x => x.userId && api.go(`/anti-sniping/user/${x.userId}`) }));
            out.append(card);
          } catch (e) { api.fail(out, e); }
        };
        load(Object.fromEntries(fields.map(f => f[0]).concat(['type', 'level', 'status']).map(k => [k, q.get(k)])));
      }

      // ---------- drop list ----------
      async function dropList(box) {
        api.loading(box);
        try {
          const r = await api.get('drops-admin/drops?limit=100');
          box.replaceChildren(api.table([
            { key: 'id', label: 'Drop', num: true, render: x => `#${x.id}` },
            { key: 'item', label: 'Item', render: x => api.item(x.catalogItemId, x.itemName) },
            { key: 'type', label: 'Type', render: x => badge(x.type, x.type === 'donator' ? 'amber' : '') },
            { key: 'state', label: 'State', render: x => stateBadge(x.state) },
            { key: 'sold', label: 'Sold / left', num: true, cls: 'rz-nowrap', render: x => `${n(x.sold)} / ${n(x.remaining)}` },
            { key: 'announced', label: 'Announced (UTC)', render: x => `<span class="rz-mono">${esc(ts(x.announcedAt))}</span>` },
            { key: 'flags', label: 'Suspicious', num: true, render: x => n(x.suspicious) },
          ], r.data || [], { empty: 'No drops yet. Create one under "New drop".', onRow: x => api.go(`/anti-sniping/drop/${x.id}`) }));
        } catch (e) { api.fail(box, e); }
      }

      // ---------- release controls: new drop ----------
      function newDrop(box) {
        const form = h(`<form class="rz-card rz-form">
          <h2>Prepare a protected drop</h2>
          <label class="rz-field"><span>Catalog item ID</span><input class="rz-input" name="catalogItemId" type="number" min="1" required></label>
          <div class="rz-grid cols-3">
            <label class="rz-field"><span>Price (R$)</span><input class="rz-input" name="price" type="number" min="0" required></label>
            <label class="rz-field"><span>Quantity</span><input class="rz-input" name="quantity" type="number" min="1" required></label>
            <label class="rz-field"><span>Discovery delay (seconds)</span><input class="rz-input" name="visibilityDelaySeconds" type="number" min="0" value="60"></label>
          </div>
          <label class="rz-field"><span>Drop type</span><select class="rz-input" name="type"><option value="normal">Normal (normal drops channel)</option><option value="donator">Donator (donator drops channel, donors only)</option></select></label>
          <div class="rz-form-actions"><button class="rz-btn rz-btn-primary">Create drop</button></div></form>`);
        box.replaceChildren(form);
        form.addEventListener('submit', async e => {
          e.preventDefault();
          const f = new FormData(form);
          const body = { catalogItemId: +f.get('catalogItemId'), price: +f.get('price'), quantity: +f.get('quantity'), visibilityDelaySeconds: +f.get('visibilityDelaySeconds'), type: f.get('type') };
          if (!await api.confirm(`Create a ${body.type} drop for item #${body.catalogItemId}: ${body.quantity} at R$ ${body.price}? The item is locked from sale and discovery until announced.`, { danger: false, ok: 'Create' })) return;
          try { const r = await api.post('drops', body); api.toast('Drop created.', 'success'); api.go(`/anti-sniping/drop/${r.id ?? r.drop?.id}`); }
          catch (err) { api.toast(err.message, 'error'); }
        });
      }

      // ---------- per-drop page ----------
      async function dropPage(box, id) {
        if (!/^\d+$/.test(id || '')) { box.replaceChildren(h('<div class="rz-empty">No such drop.</div>')); return; }
        api.loading(box);
        let r;
        try { r = await api.get(`drops-admin/drops/${id}`); } catch (e) { api.fail(box, e); return; }
        const d = r.drop, it = r.item || {};
        api.title(`Drop #${d.id} · Anti-Sniping`);
        const ann = r.announcements || [];
        const kv = (k, v) => `<dt>${esc(k)}</dt><dd>${v}</dd>`;
        const t = x => `<span class="rz-mono">${esc(ts(x))}</span>`;
        const head = h(`<div class="rz-grid cols-2">
          <div class="rz-card"><div class="rz-card-h"><h2 class="rz-row" style="flex-wrap:nowrap"><img class="rz-thumb" width="40" height="40" alt="" src="${esc(api.url('panel/thumb/' + d.catalogItemId))}" onerror="this.classList.add('none');this.removeAttribute('src')">${esc(it.name || 'Item #' + d.catalogItemId)}</h2>${stateBadge(d.state)}</div><dl class="rz-kv">
            ${kv('Drop', '#' + d.id)}${kv('Item ID', `<a href="${esc(api.main)}/catalog/${d.catalogItemId}" target="_blank" rel="noopener">${d.catalogItemId}</a>`)}
            ${kv('Type', esc(d.type))}${kv('Price', it.price == null ? DASH : fmt.robux(it.price))}${kv('Total copies', n(it.quantity))}${kv('Left', n(it.remaining))}${kv('Sold', n(r.sold))}
            ${kv('Discovery delay', d.visibilityDelaySeconds == null ? DASH : d.visibilityDelaySeconds + ' s')}${kv('Key', d.hasKey ? (d.keyRevokedAt ? 'revoked' : 'active (stored hashed, never shown again)') : 'none')}
            ${kv('Created by', d.createdBy ? '' : DASH)}</dl></div>
          <div class="rz-card"><div class="rz-card-h"><h2>Timestamps</h2></div><dl class="rz-kv">
            ${kv('Created', t(d.createdAt))}${kv('Key generated', t(d.keyCreatedAt))}${kv('Key revoked', t(d.keyRevokedAt))}${kv('Became limited', t(d.limitedAt))}
            ${kv('Discord message created', t(ann[0]?.messageCreatedAt))}${kv('Bot received', t(ann[0]?.botReceivedAt))}${kv('Server received', t(ann[0]?.serverReceivedAt))}
            ${kv('Server ack', t(ann[0]?.ackAt))}${kv('Bot↔server clock offset', ms(ann[0]?.clockOffsetMs))}${kv('Purchasing authorized', t(d.authorizedAt))}
            ${kv('Discord message', discordUrl(ann[0]) ? `<a href="${esc(discordUrl(ann[0]))}" target="_blank" rel="noopener">${esc(ann[0].messageId)}</a>` : DASH)}</dl></div></div>`);
        if (d.createdBy) head.querySelector('.rz-kv dd:last-child').append(api.user(d.createdBy));
        box.replaceChildren(head, controls(d), timeline(r.events || []), purchases(r.purchases || []));
        if (r.unavailable?.length) box.append(h(`<div class="rz-alert warn">Not recorded yet (table missing): ${esc(r.unavailable.join(', '))}</div>`));
      }

      // Release controls for one drop. State machine (enforced by Site/Drops/DropsController.cs): Prepared -> key -> Locked ->
      // AwaitingAnnouncement -> announce (bot posts, reports back) -> PurchasingAuthorized. The URL exists only in this tab's memory.
      function controls(d) {
        const card = h(`<div class="rz-card"><div class="rz-card-h"><h2>Release controls</h2>${stateBadge(d.state)}</div><div class="rz-row"></div><div class="url" style="margin-top:12px"></div><div class="bot rz-small rz-muted" style="margin-top:8px"></div></div>`);
        const row = card.querySelector('.rz-row'), urlBox = card.querySelector('.url');
        const reload = () => dropPage(el.querySelector('.rz-stack'), String(d.id));
        const S = d.state, live = !['SoldOut', 'Cancelled'].includes(S), keyLive = d.hasKey && !d.keyRevokedAt, url = urls.get(d.id);
        const btn = (label, cls, fn, show) => { if (!show) return; const b = h(`<button class="rz-btn ${cls}" type="button">${esc(label)}</button>`); b.onclick = async () => { b.disabled = true; try { await fn(); } finally { b.disabled = false; } }; row.append(b); };
        const act = async (path, text, opts, body) => {
          if (!await api.confirm(text, opts)) return null;
          try { const res = await api.post(`drops/${d.id}/${path}`, body || {}); api.toast('Done.', 'success'); return res; }
          catch (e) { api.toast(e.message, 'error'); return null; }
        };
        btn(keyLive ? 'Regenerate key' : 'Generate key', keyLive ? '' : 'rz-btn-primary', async () => {
          const res = await act('key', keyLive ? 'Regenerate the key? The old link stops working immediately.' : 'Generate the private key and official URL?', { danger: keyLive, ok: 'Generate' });
          if (res?.url) { urls.set(d.id, res.url); reload(); }
        }, live && ['Draft', 'Prepared', 'Locked', 'AwaitingAnnouncement'].includes(S));
        btn('Lock', 'rz-btn-primary', async () => { if (await act('lock', 'Lock this drop for release?', { danger: false, ok: 'Lock' })) reload(); }, S === 'Prepared' && keyLive);
        btn('Unlock', '', async () => { if (await act('unlock', 'Move back to Prepared?', { danger: false, ok: 'Unlock' })) reload(); }, S === 'Locked');
        btn('Ready for announcement', 'rz-btn-primary', async () => { if (await act('await', 'Mark ready for announcement?', { danger: false, ok: 'Continue' })) reload(); }, S === 'Locked');
        btn('Send announcement', 'rz-btn-primary', async () => {
          const res = await act('announce', `Post the official link in the ${d.type} drops Discord channel via the bot? Purchases unlock only after the bot reports the message.`, { danger: false, ok: 'Send' }, { url });
          if (res) { api.toast(`Announcement ${res.status}${res.botOnline === false ? ' (bot is OFFLINE, item stays locked)' : ''}.`, res.botOnline === false ? 'warn' : 'success'); reload(); }
        }, S === 'AwaitingAnnouncement' && keyLive && !!url);
        if (S === 'AwaitingAnnouncement' && keyLive && !url) row.append(h('<span class="rz-small rz-muted">The URL is only shown once. Regenerate the key to announce from this tab.</span>'));
        btn('Revoke key', 'rz-btn-danger', async () => { if (await act('revoke', 'Revoke the key? Every purchase through the link stops immediately.', { ok: 'Revoke' })) { urls.delete(d.id); reload(); } }, live && keyLive);
        btn('Cancel drop', 'rz-btn-danger', async () => { if (await act('cancel', 'Cancel this drop? The item is taken off sale.', { ok: 'Cancel drop' })) reload(); }, live);
        btn('Refresh', 'ghost', reload, true);
        if (url) {
          urlBox.replaceChildren(h(`<div class="rz-alert success"><strong>Official URL</strong>: shown only in this tab; only its hash is stored. Copy it now.<div class="rz-row"><input class="rz-input rz-mono" readonly value="${esc(url)}" style="flex:1;min-width:0"><button class="rz-btn sm" type="button">Copy</button></div></div>`));
          const inp = urlBox.querySelector('input'); urlBox.querySelector('button').onclick = () => { inp.select(); navigator.clipboard?.writeText(inp.value); api.toast('Copied.'); };
        }
        api.get('drops/bot-health').then(b => { card.querySelector('.bot').innerHTML = `${b.botOnline ? badge('Bot online', 'green') : badge('Bot offline', 'red')} last poll ${b.lastPollAt ? esc(ts(b.lastPollAt)) : DASH} · clock offset ${ms(b.lastPollOffsetMs)}${(b.queued || []).includes(d.id) ? ' · announcement queued' : ''}`; }).catch(() => {});
        return card;
      }

      function timeline(events) {
        const card = h('<div class="rz-card"><div class="rz-card-h"><h2>Timeline (ms)</h2></div></div>');
        if (!events.length) { card.append(h('<div class="rz-empty">No events recorded for this drop yet.</div>')); return card; }
        const t0 = new Date(events.find(e => e.kind === 'announced')?.at || events[0].at).getTime();
        const ol = h('<ol class="rz-timeline"></ol>');
        for (const e of events) {
          const li = h(`<li><time datetime="${esc(e.at)}" class="rz-mono">${esc(ts(e.at))} <span class="rz-faint">(${(new Date(e.at).getTime() - t0 >= 0 ? '+' : '')}${new Date(e.at).getTime() - t0} ms)</span></time><span>${badge(e.kind, e.bad ? 'red' : '')}</span><div>${esc((e.userId ? (e.detail || '').replace(/^@\S+ · /, '') : e.detail) || '')}</div></li>`);
          if (e.userId) li.querySelector('div').prepend(api.user(e.userId), ' ');
          ol.append(li);
        }
        card.append(ol);
        return card;
      }

      function purchases(rows) {
        const card = h('<div class="rz-card flush"><div class="rz-card-h"><h2>Purchases by serial</h2></div><div class="tbl"></div></div>');
        const sort = { key: 'serial', dir: 'asc' };
        const val = (x, k) => x[k] == null ? null : /At$/.test(k) ? new Date(x[k]).getTime() : x[k];
        const tm = k => x => `<span class="rz-mono">${esc(x[k] ? ts(x[k]).slice(11, 23) : DASH)}</span>`;
        const cols = [
          { key: 'serial', label: 'Serial', num: true, sort: true, render: x => x.serial == null ? DASH : '#' + x.serial },
          { key: 'userId', label: 'User', sort: true, render: x => userCell(x.userId, x.usernameAtTime) },
          { key: 'status', label: 'Status', sort: true, render: x => x.status === 'committed' ? badge('committed', 'green') : badge(x.status || 'blocked', 'red') + (x.reason ? ` <span class="rz-small rz-muted">${esc(x.reason)}</span>` : '') },
          { key: 'announcedAt', label: 'Announced', sort: true, render: tm('announcedAt') },
          { key: 'linkOpenedAt', label: 'Link opened', sort: true, render: tm('linkOpenedAt') },
          { key: 'pageLoadedAt', label: 'Page loaded', sort: true, render: tm('pageLoadedAt') },
          { key: 'clickAt', label: 'Click (client)', sort: true, render: tm('clickAt') },
          { key: 'requestAt', label: 'Request', sort: true, render: tm('requestAt') },
          { key: 'committedAt', label: 'Committed', sort: true, render: tm('committedAt') },
          { key: 'msFromAnnouncement', label: 'Δ announce', num: true, sort: true, render: x => x.msFromAnnouncement != null && x.msFromAnnouncement < 0 ? `<span class="rz-badge red">${ms(x.msFromAnnouncement)} BEFORE</span>` : ms(x.msFromAnnouncement) },
          { key: 'msFromOpen', label: 'Δ open', num: true, sort: true, render: x => ms(x.msFromOpen) },
          { key: 'interaction', label: 'Input', render: x => esc(x.interaction || DASH) },
          { key: 'risk', label: 'Risk', num: true, sort: true, render: x => x.risk == null ? DASH : `${x.risk} ${lvl(x.level)}` },
        ];
        const draw = () => {
          const s = [...rows].sort((a, b) => { const A = val(a, sort.key), B = val(b, sort.key); return (A == null) - (B == null) || (A < B ? -1 : A > B ? 1 : 0) * (sort.dir === 'asc' ? 1 : -1); });
          card.querySelector('.tbl').replaceChildren(api.table(cols, s, { sort, empty: 'No purchase attempts yet.', onSort: k => { sort.dir = sort.key === k && sort.dir === 'asc' ? 'desc' : 'asc'; sort.key = k; draw(); }, onRow: x => x.userId && api.go(`/anti-sniping/user/${x.userId}`) }));
        };
        draw();
        return card;
      }

      // ---------- suspicious users ----------
      async function userList(box) {
        api.loading(box);
        try {
          const r = await api.get('drops-admin/users?limit=100');
          box.replaceChildren(api.table([
            { key: 'user', label: 'User', render: x => userCell(x.userId, x.username) },
            { key: 'maxScore', label: 'Highest risk', num: true, render: x => n(x.maxScore) },
            { key: 'level', label: 'Level', render: x => lvl(x.level) + (x.critical ? ' ' + badge('critical', 'red') : '') },
            { key: 'drops', label: 'Drops', num: true, render: x => n(x.drops) },
            { key: 'findings', label: 'Findings', num: true, render: x => n(x.findings) },
            { key: 'lastAt', label: 'Last finding', render: x => api.when(x.lastAt) },
            { key: 'decision', label: 'Staff decision', render: x => x.decision ? badge(DECISION_TEXT[x.decision] || x.decision, x.decision === 'confirmed_automation' ? 'red' : x.decision === 'legitimate' || x.decision === 'false_positive' ? 'green' : 'amber') : '<span class="rz-faint">none</span>' },
          ], r.data || [], { empty: 'No flagged users.', onRow: x => api.go(`/anti-sniping/user/${x.userId}`) }));
        } catch (e) { api.fail(box, e); }
      }

      async function userPage(box, id) {
        if (!/^\d+$/.test(id || '')) { box.replaceChildren(h('<div class="rz-empty">No such user.</div>')); return; }
        api.loading(box);
        let r;
        try { r = await api.get(`drops-admin/users/${id}`); } catch (e) { api.fail(box, e); return; }
        const head = h('<div class="rz-card"><div class="rz-card-h"><h2>Suspect</h2></div><div class="who"></div><div class="rz-row dec" style="margin-top:12px"></div></div>');
        head.querySelector('.who').append(api.user(+id));
        const dec = head.querySelector('.dec');
        for (const [k, t] of DECISIONS) {
          const b = h(`<button class="rz-btn sm ${k === 'confirmed_automation' ? 'rz-btn-danger' : ''}">${esc(t)}</button>`);
          b.onclick = () => {
            const form = h(`<form class="rz-form"><p>Record <strong>${esc(t)}</strong> for this user. This is a note for staff only; it does not ban or change the account.</p>
              <label class="rz-field"><span>Note (optional)</span><textarea class="rz-input" name="note" maxlength="1000" rows="3"></textarea></label>
              <div class="rz-form-actions"><button class="rz-btn rz-btn-primary">Record decision</button></div></form>`);
            const m = api.modal('Staff decision', form);
            form.addEventListener('submit', async e => {
              e.preventDefault();
              const btn = form.querySelector('button'); btn.disabled = true;
              try { await api.post(`drops-admin/users/${id}/review`, { decision: k, note: form.note.value, dropId: r.findings?.[0]?.dropId ?? null }); m.close(); api.toast('Decision recorded.', 'success'); userPage(box, id); }
              catch (err) { btn.disabled = false; api.toast(err.message, 'error'); }
            });
          };
          dec.append(b);
        }
        const fCard = h('<div class="rz-card flush"><div class="rz-card-h"><h2>Evidence</h2></div></div>');
        fCard.append(api.table([
          { key: 'at', label: 'When (UTC)', render: x => `<span class="rz-mono">${esc(ts(x.at))}</span>` },
          { key: 'drop', label: 'Drop', render: x => x.dropId ? `<a href="/anti-sniping/drop/${x.dropId}" data-link>#${x.dropId}</a>` : DASH },
          { key: 'score', label: 'Risk', num: true, render: x => n(x.score) },
          { key: 'level', label: 'Level', render: x => lvl(x.level) },
          { key: 'evidence', label: 'Why', cls: 'long', render: x => `<ul>${(x.evidence || []).map(s => `<li>${esc(typeof s === 'string' ? s : s && typeof s === 'object' ? Object.entries(s).map(([k, v]) => `${k.replace(/([A-Z])/g, ' $1').toLowerCase()}: ${typeof v === 'object' ? JSON.stringify(v) : v}`).join(' · ') : String(s))}</li>`).join('') || `<li>${esc(x.summary || DASH)}</li>`}</ul>` },
        ], r.findings || [], { empty: 'No findings for this user.' }));
        const xCard = h('<div class="rz-card flush"><div class="rz-card-h"><h2>Across drops</h2></div></div>');
        xCard.append(api.table([
          { key: 'drop', label: 'Drop', render: x => `<a href="/anti-sniping/drop/${x.dropId}" data-link>#${x.dropId} ${esc(x.itemName || '')}</a>` },
          { key: 'attempts', label: 'Attempts', num: true, render: x => n(x.attempts) },
          { key: 'blocked', label: 'Blocked', num: true, render: x => n(x.blocked) },
          { key: 'bought', label: 'Bought', num: true, render: x => n(x.bought) },
          { key: 'msFromAnnouncement', label: 'Fastest Δ announce', num: true, render: x => ms(x.msFromAnnouncement) },
          { key: 'msFromOpen', label: 'Fastest Δ open', num: true, render: x => ms(x.msFromOpen) },
        ], r.drops || [], { empty: 'No drop activity.' }));
        const rCard = h('<div class="rz-card flush"><div class="rz-card-h"><h2>Staff decisions</h2></div></div>');
        rCard.append(api.table([
          { key: 'at', label: 'When', render: x => api.when(x.at) },
          { key: 'by', label: 'By', render: x => userCell(x.reviewerId) },
          { key: 'decision', label: 'Decision', render: x => esc(DECISION_TEXT[x.decision] || x.decision) },
          { key: 'note', label: 'Note', cls: 'long', render: x => esc(x.note || '') },
        ], r.reviews || [], { empty: 'No decisions yet.' }));
        box.replaceChildren(head, fCard, xCard, rCard);
      }
    },
  });
})();
