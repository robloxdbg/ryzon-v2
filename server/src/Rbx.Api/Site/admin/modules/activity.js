// Activity: one user's timeline merged from logins, sessions, game joins, messages, username and PFP changes, security events,
// transactions, moderation, staff actions and donations. API: Site/AdminPanel/AdminPanelActivity.cs (account_integrity).
(() => {
  const SOURCES = [['security', 'Security'], ['session', 'Sessions'], ['join', 'Game joins'], ['message', 'Messages'], ['chat', 'Chat'], ['username', 'Usernames'],
    ['pfp', 'Profile pictures'], ['transaction', 'Transactions'], ['moderation', 'Moderation'], ['staff', 'Staff actions'], ['donation', 'Donations'], ['account', 'Account']];
  const TONE = { security: 'blue', moderation: 'red', staff: 'amber', donation: 'green', transaction: '', join: 'green' };

  RzAdmin.register({
    key: 'activity', title: 'Activity', section: 'People', icon: 'activity', order: 20, roles: ['account_integrity'],
    description: 'A per-user timeline of everything the account did or had done to it, newest first, with the source table and exact time of each entry.',
    mount(el, api) {
      const id = api.params[0] || api.query.get('userId') || '';
      el.innerHTML = `<div class="rz-page-head"><div><h1>Activity</h1><p>Every recorded event for one account, newest first. Hover a time for the exact timestamp.</p></div></div>
        <form class="rz-toolbar" id="af"><div class="rz-field"><label for="a-id">User ID</label><input class="rz-input" id="a-id" inputmode="numeric" value="${api.esc(id)}" placeholder="e.g. 42"></div>
          <div class="rz-field" style="flex:1 1 300px"><span class="lbl">Sources</span><div class="rz-row" id="a-src">${SOURCES.map(([k, t]) => `<label class="rz-check rz-small"><input type="checkbox" value="${k}" checked> ${t}</label>`).join('')}</div></div>
          <button class="rz-btn rz-btn-primary" type="submit">Show</button></form><div id="a-head"></div><div class="rz-card flush" id="a-res"></div>`;
      const res = el.querySelector('#a-res'), head = el.querySelector('#a-head');
      el.querySelector('#af').addEventListener('submit', e => { e.preventDefault(); const v = el.querySelector('#a-id').value.trim().replace(/^#/, ''); if (/^\d+$/.test(v)) api.go('/activity/' + v); else api.toast('Enter a numeric user ID.', 'warn'); });
      el.querySelectorAll('#a-src input').forEach(c => c.addEventListener('change', () => id && load(true)));
      if (!id) { res.innerHTML = '<div class="rz-empty">Enter a user ID, or open Activity from a user\'s page.</div>'; return; }
      if (!/^\d+$/.test(id)) { api.fail(res, 'Not a user ID.'); return; }
      head.innerHTML = ''; const chip = api.user(id); head.append(chip); head.style.margin = '0 0 12px';
      let next = null, nextSkip = 0, list = null;
      async function load(reset) {
        const src = [...el.querySelectorAll('#a-src input:checked')].map(c => c.value);
        if (!src.length) { res.innerHTML = '<div class="rz-empty">Pick at least one source.</div>'; return; }
        if (reset) { next = null; api.loading(res); list = null; }
        try {
          const r = await api.get(`panel/activity/${id}?limit=50&sources=${src.join(',')}${next ? '&before=' + encodeURIComponent(next) + '&skip=' + nextSkip : ''}`);
          if (!list) { res.innerHTML = ''; list = api.h('<ol class="rz-timeline"></ol>'); res.append(list); }
          res.querySelector('.rz-pager')?.remove();
          for (const x of r.data) {
            const li = api.h(`<li>${api.when(x.at)}<span><span class="rz-badge ${TONE[x.source] || ''}">${api.esc(x.source)}</span></span><div><b style="font-weight:500">${api.esc(x.kind)}</b> <span class="rz-muted">${api.esc(x.summary)}</span> </div></li>`);
            const t = li.querySelector('time'); if (t) t.textContent = api.fmt.date(x.at), t.title = api.fmt.ago(x.at);
            if (x.ref && (x.source === 'staff' || x.source === 'transaction' || x.source === 'message')) li.lastElementChild.append(api.user(x.ref, { sub: x.source === 'staff' ? 'staff' : 'other party' }));
            if (x.ref && x.source === 'join') li.lastElementChild.insertAdjacentHTML('beforeend', `<a class="rz-small" href="${api.main}/games/${x.ref}" target="_blank" rel="noopener">open game</a>`);
            list.append(li);
          }
          if (!list.children.length) res.innerHTML = '<div class="rz-empty">Nothing recorded for this account in the chosen sources.</div>';
          next = r.next; nextSkip = r.nextSkip || 0;
          const notes = r.unavailable.length ? `<span class="rz-faint">Not installed here: ${api.esc(r.unavailable.join(', '))}</span>` : '<span></span>';
          const pager = api.h(`<div class="rz-pager">${notes}${next ? '<button class="rz-btn sm">Load older</button>' : '<span class="rz-faint">End of timeline</span>'}</div>`);
          pager.querySelector('button')?.addEventListener('click', e => { e.target.disabled = true; load(false); });
          if (list.children.length) res.append(pager);
        } catch (e) { api.fail(res, e); }
      }
      load(true);
    },
  });
})();
