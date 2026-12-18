// Overview dashboard: site counts, review queues, today's activity, sign-ups, Robux flow and recent staff actions.
// API: GET /__admin/api/overview (AdminController) + GET /__admin/api/panel/overview (AdminPanel), both any staff.
(() => {
  RzAdmin.register({
    key: 'overview', title: 'Overview', section: 'Overview', icon: 'home', order: 0,
    async mount(el, api) {
      const me = api.me();
      el.innerHTML = `<div class="rz-page-head"><div><h1>Good ${new Date().getHours() < 12 ? 'morning' : new Date().getHours() < 18 ? 'afternoon' : 'evening'}, ${api.esc(me.displayName || me.name)}</h1><p>What's happening on Ryzon right now.</p></div><button class="rz-btn" id="ov-r">${api.icon('refresh')} Refresh</button></div><div id="ov"></div>`;
      const box = el.querySelector('#ov');
      el.querySelector('#ov-r').onclick = () => load();
      async function load() {
        api.loading(box);
        const [o, p] = await Promise.allSettled([api.get('overview'), api.get('panel/overview')]);
        if (o.status === 'rejected') return api.fail(box, o.reason);
        const a = o.value, b = p.status === 'fulfilled' ? p.value : null, F = api.fmt;
        const stat = (n, l, href, tone) => `<a class="rz-card rz-stat" href="${href}" data-link><span class="n" ${tone ? `style="color:var(--rz-${tone})"` : ''}>${n}</span><span class="l">${l}</span></a>`;
        const tool = (mod, op) => `/${mod}/${op}`;
        box.innerHTML = `${a.maintenance ? `<div class="rz-alert error" style="margin-bottom:16px">${api.icon('alert')}<div><b>Maintenance mode is on.</b> Visitors see the offline page. ${api.can([]) ? '<a href="/admin-tools/maintenance-mode" data-link>Turn it off</a>' : ''}</div></div>` : ''}
          <div class="rz-grid cols-4">
            ${stat(F.num(a.pendingReviews), 'Uploads waiting for review', '/review', a.pendingReviews ? 'warning' : '')}
            ${stat(F.num(a.activeModerations), 'Active bans & terminations', '/users?status=active')}
            ${stat(F.num(a.users), `Accounts · ${F.num(a.newUsers)} new today`, '/users?sort=created')}
            ${stat(b ? F.num(b.activeToday) : '–', `Active in 24 h${b ? ` · ${F.num(b.playersToday)} played` : ''}`, '/users?sort=lastActive')}
            ${stat(F.num(a.items), 'Marketplace items', tool('catalog-tools', 'item-lookup'))}
            ${stat(F.num(a.bundles), 'Bundles', tool('catalog-tools', 'bundle-copy'))}
            ${stat(F.num(a.experiences), 'Experiences', tool('experience-tools', 'universe-status'))}
            ${stat(F.num(a.groups), 'Communities', tool('group-tools', 'group-lookup'))}
          </div>
          <div class="rz-grid cols-2" style="margin-top:16px" id="ov-2"></div>`;
        const g = box.querySelector('#ov-2');
        if (b) {
          const max = Math.max(1, ...b.signups.map(s => s.n));
          g.insertAdjacentHTML('beforeend', `<section class="rz-card"><h2>Sign-ups, last 14 days</h2>
            <div role="img" aria-label="Sign-ups per day: ${b.signups.map(s => `${F.day(s.day)} ${s.n}`).join(', ')}" style="display:flex;align-items:flex-end;gap:4px;height:120px;margin-top:8px">
            ${b.signups.map(s => `<div title="${api.esc(F.day(s.day))}: ${s.n}" style="flex:1;background:var(--rz-accent);opacity:${s.n ? 1 : .25};border-radius:4px 4px 0 0;height:${Math.max(3, Math.round(s.n / max * 100))}%"></div>`).join('')}</div>
            <div class="rz-row rz-faint rz-small" style="justify-content:space-between;margin-top:6px"><span>${api.esc(F.day(b.signups[0].day))}</span><span>${b.signups.reduce((x, s) => x + s.n, 0)} total</span><span>today</span></div></section>`);
          if (b.robux24h) g.insertAdjacentHTML('beforeend', `<section class="rz-card"><div class="rz-row" style="justify-content:space-between;margin-bottom:12px"><h2>Robux moved, last 24 h</h2><a class="rz-small" href="/robux?tab=patterns&days=1" data-link>Patterns →</a></div>
            ${b.robux24h.length ? `<dl class="rz-kv">${b.robux24h.map(k => `<dt>${api.esc(k.kind)}</dt><dd>R$ ${F.num(k.volume)} <span class="rz-faint">· ${F.num(k.count)}×</span></dd>`).join('')}</dl>` : '<div class="rz-empty">No Robux moved.</div>'}
            ${b.donations30d != null && !b.donations30d.unavailable ? `<div style="margin-top:14px;padding-top:12px;border-top:1px solid var(--rz-line)"><a href="/donors" data-link><b>${F.usd(b.donations30d)}</b></a> <span class="rz-muted">verified donations in 30 days</span></div>` : ''}</section>`);
          else g.insertAdjacentHTML('beforeend', `<section class="rz-card"><h2>Today</h2><dl class="rz-kv"><dt>Moderation actions</dt><dd>${F.num(b.moderations24h)}</dd><dt>Staff actions</dt><dd>${F.num(b.staffActions24h)}</dd></dl></section>`);
        }
        const recent = api.h(`<section class="rz-card flush" style="grid-column:1/-1"><div class="rz-card-h"><h2>Recent staff actions</h2>${api.can([]) ? '<a class="rz-small" href="/admin-tools/audit-log" data-link>Full audit log →</a>' : ''}</div></section>`);
        recent.append(api.table([
          { key: 'createdAt', label: 'When', render: x => api.when(x.createdAt) }, { key: 'admin', label: 'Staff', render: x => x.adminUserId ? api.user(x.adminUserId) : api.esc(x.admin) },
          { key: 'action', label: 'Action', render: x => `<span class="rz-mono">${api.esc(x.action)}</span>` },
          { key: 'target', label: 'Target', render: x => x.targetType === 'User' && x.targetId ? api.user(x.targetId) : x.targetType === 'CatalogItem' && x.targetId ? api.item(x.targetId) : api.esc(`${x.targetType} ${x.targetId || ''}`) },
          { key: 'details', label: 'Details', cls: 'long' },
        ], a.recent, { empty: 'No staff activity yet.' }));
        g.append(recent);
      }
      load();
    },
  });
})();
