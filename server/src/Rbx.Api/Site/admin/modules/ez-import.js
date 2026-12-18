// EZ Imports: paste Roblox links -> previews with editable overrides -> defaults -> queue -> live job progress (API: Site/EzImport/EzImportController.cs).
(() => {
  RzAdmin.register({
    key: 'ez-import', title: 'EZ Imports', section: 'Catalog', icon: 'upload', roles: ['marketplace'],
    description: 'Import Roblox catalog items and bundles as @ryzon items. Set a price, make them limited, or release them right away.',
    mount(el, api) {
      const { esc, h, fmt } = api;
      const unknown = v => v == null || v === '' ? '<span class="rz-faint">unknown</span>' : esc(v);
      let rows = [], timer = null, alive = true;

      el.replaceChildren(h(`<div class="rz-stack">
        <div class="rz-page-head" style="margin:0"><div><h1>EZ Imports</h1><p>Paste Roblox links (one per line): emotes, faces, UGC, hats, hair, clothing, gear, animations and bundles. They are posted under the official @ryzon account. For each item you can set a price, make it limited and choose the quantity. A limited without a quantity waits at stock 0 until you release it in <a href="/stock" data-link>Stock</a>. Items off sale on Roblox stay off sale unless you give them a price or put everything on sale. Not on Roblox? Upload <a href="/investigation/ugc-upload" data-link>your own UGC model</a> or <a href="/investigation/face-upload" data-link>a face picture</a>.</p></div></div>
        <div class="rz-card rz-stack">
          <label class="rz-field"><span>Roblox links or asset IDs</span><textarea class="rz-input" rows="5" data-urls placeholder="https://www.roblox.com/catalog/1028606/Red-Baseball-Cap&#10;https://www.roblox.com/bundles/192"></textarea></label>
          <div class="rz-row"><button class="rz-btn rz-btn-primary" data-resolve>Preview</button><span class="rz-muted rz-small" data-status role="status"></span></div>
        </div>
        <div class="rz-card flush" data-preview hidden></div>
        <div class="rz-card rz-stack" data-confirm hidden>
          <div class="rz-grid cols-3">
            <label class="rz-field"><span>Items on sale on Roblox (not limited)</span><select class="rz-input" data-mode>
              <option value="offsale">Import off sale</option><option value="original">On sale at Roblox's price</option><option value="price">On sale at a set price</option><option value="all">Put everything on sale at a set price (off-sale items too)</option></select></label>
            <label class="rz-field" data-price-field hidden><span>Default price (R$)</span><input class="rz-input" type="number" min="0" max="1000000000" data-price></label>
          </div>
          <div class="rz-form-actions"><button class="rz-btn rz-btn-primary" data-queue>Import selected</button></div>
        </div>
        <div class="rz-card flush"><div class="rz-card-h"><h2>Import jobs</h2><span class="rz-muted rz-small" data-counts></span><button class="rz-btn sm ghost" data-reload>Refresh</button></div><div data-jobs></div></div>
      </div>`));
      const $ = s => el.querySelector(s);
      $('[data-mode]').onchange = () => { $('[data-price-field]').hidden = !['price', 'all'].includes($('[data-mode]').value); };

      $('[data-resolve]').onclick = async () => {
        const lines = [...new Set($('[data-urls]').value.split('\n').map(s => s.trim()).filter(Boolean))];
        if (!lines.length) return api.toast('Paste at least one link.', 'warn');
        if (lines.length > 500) return api.toast('Up to 500 links at a time.', 'warn');
        $('[data-resolve]').disabled = true; rows = [];
        for (const [i, url] of lines.entries()) {
          $('[data-status]').textContent = `Looking up ${i + 1} of ${lines.length}…`;
          try { const p = await api.post('ez-import/resolve', { url }); rows.push({ url, p, pick: p.supported && !p.imported && !p.job }); }
          catch (e) { rows.push({ url, error: e.message }); }
          if (!alive) return;
          renderPreview();
        }
        $('[data-status]').textContent = `${rows.filter(r => r.p).length} found, ${rows.filter(r => r.error).length} with errors.`;
        $('[data-resolve]').disabled = false;
      };

      function renderPreview() {
        const box = $('[data-preview]'); box.hidden = false; $('[data-confirm]').hidden = !rows.some(r => r.p);
        box.replaceChildren(api.table([
          { key: 'pick', label: '', render: r => r.p ? h(`<input type="checkbox" class="rz-check" aria-label="Import" ${r.pick ? 'checked' : ''} ${r.p.supported ? '' : 'disabled'}>`) : '' },
          { key: 'thumb', label: '', render: r => r.p?.thumbnail ? h(`<img src="${esc(r.p.thumbnail)}" alt="" width="56" height="56" loading="lazy">`) : '' },
          { key: 'item', label: 'Roblox item', render: r => r.error ? `<div class="rz-mono rz-small">${esc(r.url)}</div><div class="rz-error">${esc(r.error)}</div>` : `
              <div><b>${unknown(r.p.name)}</b> <span class="rz-badge">${unknown(r.p.typeName)}</span>
              ${r.p.limited !== 'none' ? `<span class="rz-badge amber">${r.p.limited === 'limitedu' ? 'Limited U' : 'Limited'}</span>` : ''}
              ${r.p.onSale == null ? '<span class="rz-badge">sale status unknown</span>' : r.p.onSale ? '<span class="rz-badge green">on sale</span>' : '<span class="rz-badge red">off sale</span>'}</div>
              <div class="rz-small rz-muted">${r.p.kind} ${r.p.id} · by ${unknown(r.p.creator?.name)} · price ${r.p.originalPrice == null ? 'unknown' : fmt.robux(r.p.originalPrice)}
              ${r.p.limited !== 'none' ? ` · quantity ${unknown(r.p.totalQuantity)} · remaining ${unknown(r.p.remaining)}` : ''}</div>
              ${r.p.unsupported ? `<div class="rz-error">${esc(r.p.unsupported)}</div>` : ''}
              ${r.p.imported ? `<div class="rz-alert warn">Already imported: <a href="${api.main}/catalog/${r.p.imported.itemId}" target="_blank" rel="noopener">item ${r.p.imported.itemId}</a></div>` : r.p.job ? `<div class="rz-alert warn">Already queued (job ${r.p.job.id}, ${esc(r.p.job.status)})</div>` : ''}` },
          { key: 'ov', label: 'Overrides (blank = Roblox value / defaults)', render: r => r.p?.supported ? overrides(r) : '' },
        ], rows, { empty: 'Nothing to preview.' }));
        box.querySelectorAll('tbody tr').forEach((tr, i) => { const c = tr.querySelector('input[type=checkbox]'); if (c) c.onchange = () => { rows[i].pick = c.checked; }; });
      }

      function overrides(r) {
        const o = r.o ??= { name: '', description: '', price: '', sale: '', limited: '', quantity: '' };
        const asset = r.p.kind === 'asset', onRoblox = { none: 'not limited', limited: 'Limited', limitedu: 'Limited U' }[r.p.limited];
        const isLimited = () => asset && (o.limited || r.p.limited) !== 'none';
        const box = h(`<div class="rz-stack" style="min-width:240px">
          <input class="rz-input" maxlength="50" placeholder="${esc(r.p.name ?? 'Name')}" aria-label="Name" data-k="name">
          <textarea class="rz-input" rows="2" maxlength="1000" placeholder="Description (Roblox's if blank)" aria-label="Description" data-k="description"></textarea>
          <div class="rz-row"><input class="rz-input" type="number" min="0" max="1000000000" placeholder="Price R$" aria-label="Price" data-k="price" style="width:110px">
          <select class="rz-input" aria-label="Sale status" data-k="sale"><option value="">Sale: automatic</option><option value="on">On sale</option><option value="off">Off sale</option></select></div>
          ${asset ? `<div class="rz-row"><select class="rz-input" aria-label="Limited" data-k="limited"><option value="">As on Roblox (${onRoblox})</option><option value="none">Not limited</option><option value="limited">Limited</option><option value="limitedu">Limited U</option></select>
          <input class="rz-input" type="number" min="1" max="1000000" placeholder="Quantity" aria-label="Quantity" data-k="quantity" style="width:110px"></div>` : ''}
          <span class="rz-small rz-muted" data-hint></span>
        </div>`);
        function sync() {
          const lim = isLimited(), q = box.querySelector('[data-k=quantity]');
          if (q) q.hidden = !lim;
          box.querySelector('[data-hint]').textContent = lim
            ? (o.quantity === '' ? 'No quantity: arrives with stock 0, off sale. Release it later in Stock.' : o.sale === 'off' ? `Arrives with stock ${o.quantity}, off sale.` : o.price === '' ? 'Set a price to release it.' : `Released right away: ${o.quantity} at ${fmt.robux(Number(o.price))}.`)
            : o.sale !== 'off' && o.price !== '' ? `Goes on sale at ${fmt.robux(Number(o.price))}.` : '';
        }
        box.querySelectorAll('[data-k]').forEach(f => { f.value = o[f.dataset.k]; f.oninput = f.onchange = () => { o[f.dataset.k] = f.value; sync(); }; });
        sync();
        return box;
      }

      $('[data-queue]').onclick = async () => {
        const picked = rows.filter(r => r.p && r.pick);
        if (!picked.length) return api.toast('Select at least one item.', 'warn');
        const mode = $('[data-mode]').value, price = $('[data-price]').value;
        const priced = mode === 'price' || mode === 'all';
        if (priced && price === '') return api.toast('Choose a default price.', 'warn');
        const items = picked.map(r => {
          const o = r.o ?? {}, ov = {};
          if (o.name?.trim()) ov.name = o.name.trim();
          if (o.description?.trim()) ov.description = o.description.trim();
          if (o.price !== '' && o.price != null) ov.price = Number(o.price);
          if (o.sale) ov.forSale = o.sale === 'on';
          if (o.limited) ov.limited = o.limited;
          if (o.quantity !== '' && o.quantity != null && r.p.kind === 'asset' && (o.limited || r.p.limited) !== 'none') ov.quantity = Number(o.quantity);
          return { id: r.p.id, kind: r.p.kind, overrides: Object.keys(ov).length ? ov : null };
        });
        if (!await api.confirm(`Import ${items.length} item(s) under @ryzon?\n\n${mode === 'all' ? 'Everything' : 'Items on sale on Roblox'}: ${mode === 'offsale' ? 'off sale' : mode === 'original' ? "Roblox's price" : fmt.robux(Number(price))}, unless you set a price on the item. Limiteds without a quantity arrive with stock 0, off sale.`, { title: 'Start import?', ok: 'Import', danger: false })) return;
        $('[data-queue]').disabled = true;
        try {
          const r = await api.post('ez-import/jobs', { items, defaults: { saleMode: mode, price: priced ? Number(price) : null } });
          const skipped = r.results.filter(x => x.status !== 'queued');
          api.toast(`Queued ${r.queued} item(s).${skipped.length ? ` Skipped ${skipped.length}: ${skipped.map(x => x.error).join('; ')}` : ''}`, skipped.length ? 'warn' : 'success');
          rows = []; $('[data-preview]').hidden = $('[data-confirm]').hidden = true; $('[data-urls]').value = ''; $('[data-status]').textContent = '';
          loadJobs();
        } catch (e) { api.toast(e.message, 'error'); }
        $('[data-queue]').disabled = false;
      };

      const badge = s => `<span class="rz-badge ${{ done: 'green', failed: 'red', running: 'blue', queued: 'amber' }[s] ?? ''}">${esc(s)}</span>`;
      async function loadJobs() {
        clearTimeout(timer);
        const box = $('[data-jobs]');
        if (!box.childElementCount) api.loading(box, 'Loading jobs…');
        try {
          const r = await api.get('ez-import/jobs?limit=200');
          if (!alive) return;
          $('[data-counts]').textContent = Object.entries(r.counts).map(([k, v]) => `${v} ${k}`).join(' · ');
          box.replaceChildren(api.table([
            { key: 'id', label: 'Job', num: true },
            { key: 'source', label: 'Roblox', render: j => `${esc(j.kind)} <span class="rz-mono">${esc(j.sourceId)}</span>${api.copyHtml(String(j.sourceId), 'Roblox id')}` },
            { key: 'name', label: 'Name', render: j => esc(j.name || '') },
            { key: 'status', label: 'Status', render: j => badge(j.status) + (j.status === 'queued' && j.attempts ? ` <span class="rz-small rz-muted">retry ${j.attempts}/5 ${esc(api.fmt.ago(j.nextAttemptAt))}</span>` : '') },
            { key: 'result', label: 'Result', render: j => j.error ? `<span class="rz-error">${esc(j.error)}</span>` : esc(j.note || '') },
            { key: 'item', label: 'Item', render: j => j.catalogItemId ? api.item(j.catalogItemId) : '' },
            { key: 'by', label: 'By', render: j => api.user(j.createdBy) },
            { key: 'at', label: 'Updated', render: j => api.when(j.updatedAt) },
            { key: 'act', label: '', render: j => j.status === 'failed' ? h(`<button class="rz-btn sm">Retry</button>`) : '' },
          ], r.data, { empty: 'No imports yet.' }));
          box.querySelectorAll('tbody tr').forEach((tr, i) => {
            const b = tr.querySelector('button'); const j = r.data[i];
            if (b) b.onclick = async () => {
              if (!await api.confirm(`Retry importing Roblox ${j.kind} ${j.sourceId}?`, { title: 'Retry import?', ok: 'Retry', danger: false })) return;
              try { await api.post(`ez-import/jobs/${j.id}/retry`, {}); api.toast('Queued again.', 'success'); loadJobs(); } catch (e) { api.toast(e.message, 'error'); }
            };
          });
          // Poll while work is outstanding.
          if (r.counts.queued || r.counts.running) timer = setTimeout(loadJobs, 3000);
        } catch (e) { api.fail(box, e); }
      }
      $('[data-reload]').onclick = loadJobs;
      loadJobs();
      return () => { alive = false; clearTimeout(timer); };
    },
  });
})();
