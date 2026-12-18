// Profile pictures: moderate donator profile pictures (API: Site/ProfilePictures/ProfilePicturesController.cs).
(() => {
  const STATUSES = [['active', 'Active'], ['', 'All'], ['replaced', 'Replaced'], ['cleared', 'Cleared by user'], ['removed', 'Removed']];
  const KINDS = [['', 'All types'], ['static', 'Static'], ['gif', 'GIF']];
  const size = b => b >= 1048576 ? (b / 1048576).toFixed(1) + ' MB' : Math.max(1, Math.round(b / 1024)) + ' KB';

  RzAdmin.register({
    key: 'pfp', title: 'Profile pictures', section: 'Moderation', icon: 'image', order: 20, roles: ['moderators'],
    mount(el, api) {
      const { h, esc } = api;
      const state = { status: api.query.get('status') ?? 'active', kind: api.query.get('kind') || '', userId: api.query.get('userId') || '', page: 0 };
      api.title('Profile pictures');
      const opts = (list, cur) => list.map(([v, t]) => `<option value="${esc(v)}" ${v === cur ? 'selected' : ''}>${esc(t)}</option>`).join('');
      el.innerHTML = `<div class="rz-page-head"><div><h1>Profile pictures</h1><p>Custom donor profile pictures. Remove one that breaks the rules: the owner gets a message with your reason.</p></div></div><div class="rz-card"><div class="rz-toolbar" style="margin-bottom:12px">
        <select class="rz-input" data-f="status" aria-label="Status" style="width:auto">${opts(STATUSES, state.status)}</select>
        <select class="rz-input" data-f="kind" aria-label="Type" style="width:auto">${opts(KINDS, state.kind)}</select>
        <input class="rz-input" data-f="userId" inputmode="numeric" placeholder="User ID" aria-label="User ID" style="width:140px" value="${esc(state.userId)}">
        <span class="rz-spacer"></span><span class="rz-row"><button class="rz-btn sm" data-prev disabled>Previous</button><button class="rz-btn sm" data-next disabled>Next</button></span></div>
        <div data-list></div></div>`;
      const list = el.querySelector('[data-list]'), prev = el.querySelector('[data-prev]'), next = el.querySelector('[data-next]');
      el.querySelectorAll('[data-f]').forEach(f => f.addEventListener('change', () => {
        state[f.dataset.f] = f.dataset.f === 'userId' ? f.value.replace(/\D/g, '') : f.value; state.page = 0;
        api.setQuery({ status: state.status === 'active' ? null : state.status, kind: state.kind, userId: state.userId }); load();
      }));
      prev.onclick = () => { state.page--; load(); };
      next.onclick = () => { state.page++; load(); };

      async function load() {
        api.loading(list); prev.disabled = next.disabled = true;
        let r;
        try { r = await api.get(`pfp?status=${encodeURIComponent(state.status)}&kind=${state.kind}&userId=${state.userId || ''}&page=${state.page}`); }
        catch (e) { api.fail(list, e); list.append(h('<button class="rz-btn" style="margin-top:8px">Retry</button>')); list.lastChild.onclick = load; return; }
        prev.disabled = state.page === 0; next.disabled = !r.hasMore;
        if (!r.data.length) { list.innerHTML = '<div class="rz-empty">No profile pictures match these filters.</div>'; return; }
        const grid = h('<div class="rz-grid" style="grid-template-columns:repeat(auto-fill,minmax(180px,1fr))"></div>');
        for (const p of r.data) grid.append(card(p));
        list.replaceChildren(grid);
      }

      function card(p) {
        const c = h(`<div class="rz-card" style="padding:12px;display:flex;flex-direction:column;gap:8px">
          <a href="${esc(api.url(`pfp/${p.id}/image`))}" target="_blank" rel="noopener" title="Open picture"><img alt="Profile picture #${p.id}" loading="lazy" src="${esc(api.url(`pfp/${p.id}/image`))}" style="width:100%;aspect-ratio:1;border-radius:50%;object-fit:cover;background:var(--rz-surface-2)"></a>
          <div class="rz-row" style="gap:6px;flex-wrap:wrap"><span class="rz-badge ${p.kind === 'gif' ? 'blue' : ''}">${p.kind === 'gif' ? 'GIF' : 'Static'}</span>
            <span class="rz-badge ${p.status === 'active' ? 'green' : p.status === 'removed' ? 'red' : ''}">${esc(p.status)}</span></div>
          <div data-owner></div>
          <small class="rz-faint">Uploaded ${api.when(p.createdAt)} · ${size(p.bytes)} (original ${size(p.originalBytes)})</small>
          ${p.status === 'removed' ? `<small>Removed${p.removedReason ? ': ' + esc(p.removedReason) : ''}</small><div data-by></div>` : ''}
          <div class="rz-row" style="gap:6px"><a class="rz-btn" href="${esc(api.url(`pfp/${p.id}/original`))}" target="_blank" rel="noopener">Original</a>
            ${p.status === 'removed' ? '' : '<button class="rz-btn rz-btn-danger" data-remove>Remove</button>'}</div></div>`);
        c.querySelector('[data-owner]').append(api.user(p.userId));
        if (p.removedBy) c.querySelector('[data-by]')?.append(api.user(p.removedBy, { sub: 'removed it' }));
        c.querySelector('[data-remove]')?.addEventListener('click', () => remove(p));
        return c;
      }

      function remove(p) {
        const form = h(`<form><p style="margin-top:0">Removes picture #${p.id} from @${esc(p.username)}'s profile (their avatar headshot shows again) and sends them a message with the reason.</p>
          <label class="rz-field"><span>Reason (shown to the user)</span><textarea class="rz-input" name="reason" rows="3" minlength="3" maxlength="500" required></textarea></label>
          <div class="rz-form-actions"><button type="button" class="rz-btn" data-close>Cancel</button><button class="rz-btn rz-btn-danger">Remove picture</button></div></form>`);
        const m = api.modal('Remove profile picture', form);
        form.addEventListener('submit', async e => {
          e.preventDefault();
          const btn = form.querySelector('.rz-btn-danger'); btn.disabled = true;
          try {
            await api.post(`pfp/${p.id}/remove`, { reason: form.reason.value.trim() });
            m.close();
            api.toast('Picture removed and the user was notified.', 'success'); load();
          } catch (err) { api.toast(err.message || 'Could not remove the picture.', 'error'); btn.disabled = false; }
        });
      }

      load();
    },
  });
})();
