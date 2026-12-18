// Messages: send messages from the official Ryzon account to picked users or everyone (API: Site/AdminMessaging/AdminMessaging.cs).
(() => {
  const MAX_SUBJECT = 256, MAX_BODY = 10000, MAX_USERS = 200;
  const errText = e => (e && (e.message || e.errors?.[0]?.message)) || 'Something went wrong.';
  const STATUS = { queued: ['Queued', ''], running: ['Sending', 'amber'], done: ['Delivered', 'green'], failed: ['Failed', 'red'] };

  RzAdmin.register({
    key: 'messages', title: 'Messages', section: 'Community', icon: 'mail', roles: ['comms'],
    mount(el, api) {
      const { esc, h } = api;
      const picked = new Map(); // id -> {id, name, displayName}
      let everyone = false, everyoneCount = null, sending = false, pollTimer = null;

      el.innerHTML = `<div class="rz-page-head"><div><h1>Messages</h1><p>Send an inbox message from the official Ryzon account to picked users or to everyone. Preview first; sending asks to confirm.</p></div></div>
        <div class="rz-grid cols-2" style="align-items:start">
          <div class="rz-card">
            <h2 style="margin-top:0">New message from Ryzon</h2>
            <div class="rz-field"><label>Recipients</label>
              <div class="rz-row" role="radiogroup" aria-label="Recipients" style="gap:16px;margin-bottom:8px">
                <label><input type="radio" name="rzm-aud" value="users" checked> Picked users</label>
                <label><input type="radio" name="rzm-aud" value="all"> Everyone</label>
              </div>
              <div data-users>
                <div style="position:relative">
                  <input class="rz-input" type="search" data-q placeholder="Search by username or user ID" aria-label="Search users" autocomplete="off">
                  <div data-results class="rz-card" role="listbox" style="display:none;position:absolute;left:0;right:0;top:100%;z-index:5;max-height:260px;overflow:auto;padding:4px;margin-top:4px"></div>
                </div>
                <div data-chips class="rz-row" style="flex-wrap:wrap;gap:6px;margin-top:8px"></div>
              </div>
              <div data-all style="display:none"><p data-count style="margin:0">Counting users…</p></div>
            </div>
            <div class="rz-field"><label for="rzm-s">Subject <small data-sc></small></label><input id="rzm-s" class="rz-input" data-subject maxlength="${MAX_SUBJECT}"></div>
            <div class="rz-field"><label for="rzm-b">Message <small data-bc></small></label><textarea id="rzm-b" class="rz-input" data-body rows="9" maxlength="${MAX_BODY}"></textarea></div>
            <div class="rz-form-actions"><button class="rz-btn" data-preview>Preview</button><button class="rz-btn rz-btn-primary" data-send>Send</button></div>
          </div>
          <div class="rz-card"><h2 style="margin-top:0">Preview</h2><div data-pv><p class="rz-empty">Write a message and press Preview to see it as it will appear in the inbox.</p></div></div>
        </div>
        <div class="rz-card" style="margin-top:16px"><div class="rz-row"><h2 style="margin:0">History</h2><span class="rz-spacer"></span><button class="rz-btn" data-reload>Refresh</button></div><div data-hist style="margin-top:12px"></div><div data-more></div></div>`;
      const $ = s => el.querySelector(s);
      const q = $('[data-q]'), results = $('[data-results]'), chips = $('[data-chips]'), subject = $('[data-subject]'), body = $('[data-body]');
      const pv = $('[data-pv]'), hist = $('[data-hist]'), more = $('[data-more]');

      const counters = () => { $('[data-sc]').textContent = `${subject.value.length}/${MAX_SUBJECT}`; $('[data-bc]').textContent = `${body.value.length}/${MAX_BODY}`; };
      subject.addEventListener('input', counters); body.addEventListener('input', counters); counters();

      // ---- recipients ----
      function drawChips() {
        chips.replaceChildren(...[...picked.values()].map(u => {
          const c = h(`<span class="rz-badge" style="display:inline-flex;align-items:center;gap:4px">${esc(u.displayName)} <small>@${esc(u.name)}</small><button class="rz-btn ghost icon" aria-label="Remove ${esc(u.name)}" style="padding:0 4px;min-height:0">×</button></span>`);
          c.querySelector('button').addEventListener('click', () => { picked.delete(u.id); drawChips(); });
          return c;
        }));
        if (!picked.size) chips.innerHTML = '<small class="rz-empty">No recipients picked yet.</small>';
      }
      drawChips();
      let searchTimer, searchSeq = 0;
      q.addEventListener('input', () => { clearTimeout(searchTimer); searchTimer = setTimeout(search, 250); });
      q.addEventListener('keydown', e => { if (e.key === 'Escape') results.style.display = 'none'; });
      document.addEventListener('click', e => { if (!e.target.closest('[data-results],[data-q]')) results.style.display = 'none'; });
      async function search() {
        const term = q.value.trim(), seq = ++searchSeq;
        if (!term) { results.style.display = 'none'; return; }
        results.style.display = ''; results.innerHTML = '<div class="rz-loading"><span class="rz-spin"></span>Searching…</div>';
        try {
          const r = await api.get('messages/user-search?q=' + encodeURIComponent(term));
          if (seq !== searchSeq) return;
          if (!r.data.length) { results.innerHTML = '<p class="rz-empty">No users found.</p>'; return; }
          results.replaceChildren(...r.data.map(u => {
            const b = h(`<button class="rz-btn ghost" role="option" style="display:flex;width:100%;justify-content:flex-start;gap:6px">${picked.has(u.id) ? '✓ ' : ''}<b>${esc(u.displayName)}</b> <small>@${esc(u.name)} · #${esc(u.id)}</small></button>`);
            b.addEventListener('click', () => {
              if (picked.has(u.id)) picked.delete(u.id);
              else if (picked.size >= MAX_USERS) { api.toast(`At most ${MAX_USERS} users; use Everyone for more.`, 'error'); return; }
              else picked.set(u.id, u);
              drawChips(); search();
            });
            return b;
          }));
        } catch (e) { if (seq === searchSeq) results.innerHTML = `<div class="rz-error">${esc(errText(e))}</div>`; }
      }
      el.querySelectorAll('input[name="rzm-aud"]').forEach(r => r.addEventListener('change', () => {
        everyone = r.value === 'all' && r.checked;
        $('[data-users]').style.display = everyone ? 'none' : ''; $('[data-all]').style.display = everyone ? '' : 'none';
        if (everyone) countEveryone();
      }));
      async function countEveryone() {
        $('[data-count]').textContent = 'Counting users…';
        try { const r = await api.post('messages/preview', { audience: 'all' }); everyoneCount = r.recipients; $('[data-count]').innerHTML = `Every account: <b>${esc(api.fmt.num(r.recipients))}</b> users right now.`; }
        catch (e) { $('[data-count]').textContent = errText(e); }
      }

      const compose = () => ({ audience: everyone ? 'all' : 'users', userIds: everyone ? [] : [...picked.keys()], subject: subject.value, body: body.value });

      // ---- preview (rendered like the inbox: Ryzon sender, verified, server-escaped body) ----
      async function preview() {
        pv.innerHTML = '<div class="rz-loading"><span class="rz-spin"></span>Rendering…</div>';
        try {
          const r = await api.post('messages/preview', compose());
          if (everyone) everyoneCount = r.recipients;
          pv.innerHTML = `
            <div style="border:1px solid var(--color-stroke-default, #ccc);border-radius:8px;padding:12px">
              <div class="rz-row" style="gap:8px"><b>${esc(r.sender.displayName)}</b>
                <span title="Verified" aria-label="Verified" style="color:var(--color-system-emphasis, #335fff)">✔</span><small>@${esc(r.sender.name)} · Official message</small></div>
              <h3 style="margin:10px 0 6px">${esc(r.subject || '(no subject)')}</h3>
              <div data-pbody style="overflow-wrap:anywhere"></div>
            </div>
            <p><small>To ${everyone ? 'everyone' : ''} <b>${esc(r.recipients)}</b> user(s)${!everyone && r.users.length ? ': ' + r.users.map(u => '@' + esc(u.name)).join(', ') : ''}.</small></p>`;
          pv.querySelector('[data-pbody]').innerHTML = r.body || '<i>(empty message)</i>'; // already HTML-encoded by the server, exactly as the inbox gets it
        } catch (e) { pv.innerHTML = `<div class="rz-error" role="alert">${esc(errText(e))}</div>`; }
      }
      $('[data-preview]').addEventListener('click', preview);

      // ---- send ----
      function typeToConfirm(count) {
        return new Promise(res => {
          const box = h(`<div><p>This sends <b>${esc(subject.value.trim())}</b> to <b>every account (${esc(count ?? '?')} users)</b> from Ryzon. It cannot be undone.</p>
            <div class="rz-field"><label for="rzm-c">Type SEND to confirm</label><input id="rzm-c" class="rz-input" autocomplete="off"></div>
            <div class="rz-form-actions"><button class="rz-btn" data-close>Cancel</button><button class="rz-btn rz-btn-danger" data-go disabled>Send to everyone</button></div></div>`);
          const inp = box.querySelector('input'), go = box.querySelector('[data-go]');
          let done = false;
          const m = api.modal('Message everyone', box, { onClose: () => { if (!done) res(null); } });
          inp.addEventListener('input', () => { go.disabled = inp.value.trim() !== 'SEND'; });
          go.addEventListener('click', () => { done = true; res(inp.value.trim()); m.close(); });
          setTimeout(() => inp.focus(), 0);
        });
      }
      $('[data-send]').addEventListener('click', async () => {
        if (sending) return;
        const c = compose();
        if (!c.subject.trim() || !c.body.trim()) { api.toast('Write a subject and a message.', 'error'); return; }
        if (!everyone && !picked.size) { api.toast('Pick at least one recipient.', 'error'); return; }
        if (everyone) {
          await countEveryone();
          const t = await typeToConfirm(everyoneCount); if (t !== 'SEND') return;
          c.confirmText = t;
        } else if (!await api.confirm(`Send "${c.subject.trim()}" from Ryzon to ${picked.size} user(s)?`, { title: 'Send message', ok: 'Send', danger: false })) return;
        sending = true; const btn = $('[data-send]'); btn.disabled = true; btn.textContent = 'Sending…';
        try {
          const r = await api.post('messages/send', c);
          api.toast(r.duplicate ? `Already sent a moment ago (#${r.id}); not sent twice.` : `Queued for ${r.total} user(s).`, r.duplicate ? '' : 'success');
          if (!r.duplicate) { subject.value = ''; body.value = ''; picked.clear(); drawChips(); counters(); pv.innerHTML = '<p class="rz-empty">Sent. Write another message to preview it.</p>'; }
          loadHistory();
        } catch (e) { api.toast(errText(e), 'error'); }
        finally { sending = false; btn.disabled = false; btn.textContent = 'Send'; }
      });

      // ---- history (polls while something is sending) ----
      let rows = [], nextBefore = null;
      function drawHistory() {
        hist.replaceChildren(api.table([
          { key: 'id', label: '#', num: true },
          { key: 'subject', label: 'Subject', render: r => `<b>${esc(r.subject)}</b><br><small>${esc(r.body.length > 90 ? r.body.slice(0, 90) + '…' : r.body)}</small>` },
          { key: 'audience', label: 'To', render: r => r.audience === 'all' ? 'Everyone' : `${esc(r.total)} picked` },
          { key: 'adminName', label: 'By', render: r => r.adminName ? '@' + esc(r.adminName) : '—' },
          { key: 'delivered', label: 'Delivered', num: true, render: r => {
            const pct = r.total ? Math.round(100 * r.delivered / r.total) : 100;
            return `${esc(r.delivered)} / ${esc(r.total)}${r.status === 'running' || r.status === 'queued' ? `<div style="height:4px;background:var(--color-stroke-default,#ddd);border-radius:2px;margin-top:4px"><div style="height:100%;width:${pct}%;background:var(--color-system-emphasis,#335fff);border-radius:2px"></div></div>` : ''}`;
          } },
          { key: 'status', label: 'Status', render: r => { const [t, k] = STATUS[r.status] || [r.status, '']; return `<span class="rz-badge ${k}" ${r.error ? `title="${esc(r.error)}"` : ''}>${esc(t)}</span>`; } },
          { key: 'createdAt', label: 'Sent', render: r => api.when(r.createdAt) },
        ], rows, { empty: 'No messages sent yet.' }));
        more.replaceChildren();
        if (nextBefore) { const b = h('<button class="rz-btn" style="margin-top:8px">Load older</button>'); b.addEventListener('click', () => loadHistory(true)); more.append(b); }
      }
      async function loadHistory(older) {
        clearTimeout(pollTimer);
        if (!el.isConnected) return;
        if (!older && !rows.length) hist.innerHTML = '<div class="rz-loading"><span class="rz-spin"></span>Loading…</div>';
        try {
          const r = await api.get('messages/broadcasts' + (older && nextBefore ? '?before=' + nextBefore : ''));
          rows = older ? rows.concat(r.data) : r.data; if (older || !rows.length || r.nextBefore === null || !nextBefore) nextBefore = r.nextBefore;
          drawHistory();
        } catch (e) { hist.innerHTML = `<div class="rz-error" role="alert">${esc(errText(e))}</div>`; }
        if (rows.some(r => r.status === 'queued' || r.status === 'running')) pollTimer = setTimeout(() => el.isConnected && loadHistory(), 3000);
      }
      $('[data-reload]').addEventListener('click', () => loadHistory());
      loadHistory();
    },
  });
})();
