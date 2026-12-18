// Asset Mods: review queue for UGC uploads that need approval (API: Site/AdminPanel/AssetMods.cs; decisions go through the
// Toolbox's POST ugc/{id}, which refunds the fee on reject and sends the uploader a bell notification).
(() => {
  const REASONS = ['Inappropriate', 'Copyrighted', 'Low quality', 'Wrong type', 'Spam', 'Other'];

  RzAdmin.register({
    key: 'asset-mods', title: 'Asset Mods', section: 'Moderation', icon: 'check', order: 5, roles: ['assetmods', 'creator_relations'],
    description: 'Approve or reject UGC uploads waiting for review. The uploader gets a notification either way, with the reason on rejection.',
    mount(el, api) {
      const { esc, h } = api;
      const st = { tab: api.params[0] === 'history' ? 'history' : 'queue', list: [], total: 0, i: 0, busy: false };
      el.innerHTML = `<div class="rz-page-head"><div><h1>Asset Mods</h1><p>UGC uploads from creators who don't qualify for auto-approval. Keys: <kbd>A</kbd> approve, <kbd>R</kbd> reject, <kbd>J</kbd>/<kbd>K</kbd> next/previous.</p></div>
        <div class="rz-row"><button class="rz-btn sm" data-refresh>${api.icon('refresh')} Refresh</button></div></div>
        <div class="rz-tabs" style="margin-bottom:12px"><button data-tab="queue">Queue</button><button data-tab="history">History</button></div><div data-body></div>`;
      const body = el.querySelector('[data-body]');
      const tabs = () => el.querySelectorAll('[data-tab]').forEach(b => b.classList.toggle('on', b.dataset.tab === st.tab));
      el.querySelectorAll('[data-tab]').forEach(b => b.onclick = () => { st.tab = b.dataset.tab; show(); });
      el.querySelector('[data-refresh]').onclick = () => show();

      async function show() {
        tabs();
        api.loading(body, st.tab === 'queue' ? 'Loading the queue…' : 'Loading history…');
        try {
          if (st.tab === 'queue') { const r = await api.get('asset-mods/queue'); st.list = r.data; st.total = r.total; st.i = 0; draw(); }
          else history((await api.get('asset-mods/history')).data);
        } catch (e) { api.fail(body, e); }
      }

      function draw() {
        const t = st.list[st.i];
        if (!t) { body.innerHTML = '<div class="rz-card rz-empty"><h2>Nothing to review</h2>Every upload has been reviewed. Refresh to check for new ones.</div>'; return; }
        const pics = (t.method === 'Link' ? [] : t.template?.assetIds || []).filter(Boolean).map(x => `<a href="${api.url(`ugc/${t.id}/asset/${x}`)}" target="_blank" rel="noopener"><img src="${api.url(`ugc/${t.id}/asset/${x}`)}" alt="Uploaded asset ${x}" onerror="this.replaceWith(Object.assign(document.createElement('span'),{textContent:'Preview unavailable (asset ${x})',className:'rz-faint'}))" style="max-width:100%;width:360px;height:360px;object-fit:contain;background:var(--rz-bg-2, #0001);border-radius:8px"></a>`).join('');
        const src = t.method === 'File' ? `<a class="rz-btn sm" href="${api.url(`ugc/${t.id}/file`)}">Download .rbxm</a>`
          : t.method === 'Link' && t.sourceAssetId ? `<a class="rz-btn sm" href="https://www.roblox.com/catalog/${t.sourceAssetId}" target="_blank" rel="noopener">View source on Roblox ${api.icon('external')}</a>` : '';
        body.innerHTML = `<div class="rz-split" style="grid-template-columns:minmax(0,1fr) 320px">
          <div class="rz-card"><div class="rz-row" style="margin-bottom:12px"><b>${st.i + 1} of ${st.list.length}${st.total > st.list.length ? ` (${st.total} pending)` : ''}</b></div>
            <div class="rz-row" style="gap:12px;align-items:flex-start"><div data-preview></div>${pics}</div>
            ${src ? `<div style="margin-top:12px">${src}</div>` : ''}</div>
          <div class="rz-stack"><div class="rz-card">
              <button class="rz-btn rz-btn-primary" data-approve style="width:100%;height:42px;margin-bottom:8px">Approve (A)</button>
              <button class="rz-btn rz-btn-danger" data-reject style="width:100%;height:42px">Reject (R)</button>
              <div class="rz-row" style="margin-top:8px"><button class="rz-btn sm ghost" data-prev>Previous (K)</button><span style="flex:1"></span><button class="rz-btn sm ghost" data-next>Next (J)</button></div></div>
            <div class="rz-card"><dl class="rz-kv">
              <dt>Name</dt><dd><b>${esc(t.name)}</b></dd><dt>Type</dt><dd>${esc(t.type)}</dd>
              <dt>Description</dt><dd>${t.description ? esc(t.description) : '<span class="rz-faint">None</span>'}</dd>
              <dt>Uploader</dt><dd><a href="${api.main}/users/${t.uploaderId}/profile" target="_blank" rel="noopener">${esc(t.uploader)}</a> <span class="rz-faint">#${t.uploaderId}</span></dd>
              <dt>Uploaded</dt><dd data-when></dd><dt>Fee</dt><dd>${t.fee ? api.fmt.robux(t.fee) + ' (refunded on reject)' : 'Free'}</dd>
              <dt>Submission</dt><dd>#${t.id}</dd></dl></div></div></div>`;
        body.querySelector('[data-when]').innerHTML = api.when(t.createdAt);
        body.querySelector('[data-approve]').onclick = approve;
        body.querySelector('[data-reject]').onclick = reject;
        body.querySelector('[data-prev]').onclick = () => move(-1);
        body.querySelector('[data-next]').onclick = () => move(1);
        RzPreview.mount(body.querySelector('[data-preview]'), t);
      }

      const move = d => { if (st.list.length) { st.i = (st.i + d + st.list.length) % st.list.length; draw(); } };

      async function decide(t, payload) {
        st.busy = true;
        try {
          await api.post('ugc/' + t.id, payload);
          api.toast(`"${t.name}" ${payload.decision === 'approve' ? 'approved' : 'rejected'}.`, 'success');
          st.list.splice(st.list.indexOf(t), 1); st.total--;
          if (st.i >= st.list.length) st.i = 0;
          draw();
        } catch (e) { api.toast(e.message, 'error'); } finally { st.busy = false; }
      }

      async function approve() {
        const t = st.list[st.i]; if (!t || st.busy) return;
        if (await api.confirm(`Approve "${t.name}"? It goes live and the creator gets their copy.`, { title: 'Approve upload', ok: 'Approve', danger: false })) await decide(t, { decision: 'approve' });
      }

      function reject() {
        const t = st.list[st.i]; if (!t || st.busy) return;
        let chip = '';
        const form = h(`<form class="rz-form"><div class="rz-row" role="group" aria-label="Reason" style="flex-wrap:wrap;gap:6px">${REASONS.map(r => `<button type="button" class="rz-btn sm" data-r="${esc(r)}" aria-pressed="false">${esc(r)}</button>`).join('')}</div>
          <div class="rz-field"><label for="am-why">Details for the creator</label><textarea id="am-why" class="rz-input" rows="3" maxlength="300" placeholder="Optional unless you pick Other"></textarea></div>
          <div class="rz-field err" data-err style="display:none"></div>
          <div class="rz-form-actions"><button type="button" class="rz-btn" data-cancel>Cancel</button><button class="rz-btn rz-btn-danger">Reject${t.fee ? ' and refund ' + api.fmt.robux(t.fee) : ''}</button></div></form>`);
        const m = api.modal(`Reject "${t.name}"`, form);
        const text = form.querySelector('textarea'), err = form.querySelector('[data-err]');
        form.querySelectorAll('[data-r]').forEach(b => b.onclick = () => {
          chip = chip === b.dataset.r ? '' : b.dataset.r;
          form.querySelectorAll('[data-r]').forEach(x => { const on = x.dataset.r === chip; x.classList.toggle('rz-btn-primary', on); x.setAttribute('aria-pressed', on); });
        });
        form.querySelector('[data-cancel]').onclick = () => m.close();
        form.onsubmit = async e => {
          e.preventDefault();
          const extra = text.value.trim();
          const reason = chip && chip !== 'Other' ? chip + (extra ? ': ' + extra : '') : extra;
          if (!reason) { err.textContent = chip === 'Other' ? 'Describe the reason.' : 'Pick a reason or describe it.'; err.style.display = ''; return; }
          m.close();
          await decide(t, { decision: 'reject', reason });
        };
        text.focus();
      }

      function history(rows) {
        body.replaceChildren(h('<div class="rz-card flush rz-table-wrap"></div>'));
        body.firstChild.append(api.table([
          { key: 'reviewedAt', label: 'When', render: r => api.when(r.reviewedAt) },
          { key: 'name', label: 'Upload', render: r => r.catalogItemId && r.approved ? `<a href="${api.main}/catalog/${r.catalogItemId}" target="_blank" rel="noopener">${esc(r.name)}</a>` : esc(r.name) },
          { key: 'type', label: 'Type', render: r => esc(r.type) },
          { key: 'uploader', label: 'Uploader', render: r => `<a href="${api.main}/users/${r.uploaderId}/profile" target="_blank" rel="noopener">${esc(r.uploader)}</a>` },
          { key: 'approved', label: 'Decision', render: r => `<span class="rz-badge ${r.approved ? 'green' : 'red'}">${r.approved ? 'Approved' : 'Rejected'}</span>` },
          { key: 'reason', label: 'Reason', render: r => esc(r.approved ? '' : r.reason) },
          { key: 'reviewer', label: 'By', render: r => esc(r.reviewer) },
        ], rows, { empty: 'No decisions yet.' }));
      }

      const key = e => {
        if (st.tab !== 'queue' || e.target.closest('input, textarea, select, [contenteditable]') || e.metaKey || e.ctrlKey || e.altKey || document.querySelector('.rz-modal-bg')) return;
        const k = e.key.toLowerCase();
        if (k === 'a') approve(); else if (k === 'r') reject(); else if (k === 'j') move(1); else if (k === 'k') move(-1); else return;
        e.preventDefault();
      };
      document.addEventListener('keydown', key);
      show();
      return () => document.removeEventListener('keydown', key);
    },
  });
})();
