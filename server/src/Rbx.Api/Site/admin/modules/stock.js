// Stock: find sold-out / off-sale / limited items, restock, reprice and change sale status (API: Site/Stock/StockController.cs).
// Also defines window.RzDrop (item pictures + the protected-drop release controls), used by drop-picker.js too.
(() => {
  const h = (tag, attrs = {}, ...kids) => {
    const el = document.createElement(tag);
    for (const [k, v] of Object.entries(attrs)) {
      if (v == null || v === false) continue;
      if (k.startsWith('on')) el.addEventListener(k.slice(2), v); else if (k === 'text') el.textContent = v; else el.setAttribute(k, v === true ? '' : v);
    }
    for (const c of kids.flat()) if (c != null && c !== false) el.append(c instanceof Node ? c : String(c));
    return el;
  };
  const num = n => n == null ? '' : Number(n).toLocaleString();
  const when = d => d ? new Date(d).toLocaleString() : '';
  const errText = e => (e && (e.message || e.errors?.[0]?.message)) || 'Something went wrong.';

  // Item picture in a fixed square; "No picture" when the site has none.
  const pic = (url, alt, size) => h('div', { style: `width:${size}px;height:${size}px;flex:none;border-radius:var(--rz-radius-sm,6px);background:var(--rz-surface-2,#eee);display:flex;align-items:center;justify-content:center;overflow:hidden` },
    url ? h('img', { src: url, alt: alt || '', width: size, height: size, style: 'object-fit:contain;width:100%;height:100%' })
      : h('span', { class: 'rz-faint rz-small', text: size >= 80 ? 'No picture' : '' }));

  // Release an off-sale limited as a protected drop (Anti-Sniping): keyed link, locked until announced, hidden 60 s after.
  // Returns an element with price + quantity inputs, "Release as drop" / "Release as donator drop", and the drop panel.
  function dropControls(api, item, onChange = () => {}) {
    const price = h('input', { class: 'rz-input', type: 'number', min: '0', max: '1000000000', value: item.price ?? '', placeholder: 'Price R$', 'aria-label': 'Drop price (R$)', style: 'width:110px' });
    const qty = h('input', { class: 'rz-input', type: 'number', min: '1', max: '1000000', placeholder: 'Quantity', 'aria-label': 'Drop quantity', style: 'width:100px' });
    const msg = h('p', { role: 'status', class: 'rz-small', style: 'margin:6px 0 0' });
    const out = h('div');
    const btns = [h('button', { class: 'rz-btn rz-btn-primary', text: 'Release as drop', onclick: () => release('normal') }),
      h('button', { class: 'rz-btn', text: 'Release as donator drop', onclick: () => release('donator') })];
    const busy = on => [price, qty, ...btns].forEach(b => { b.disabled = on; });

    async function release(type) {
      const p = price.value === '' ? null : Number(price.value), a = Number(qty.value);
      if (p == null || !(a >= 1)) { msg.textContent = 'Enter a price and a quantity first.'; return; }
      if (!await api.confirm(`Create a ${type === 'donator' ? 'donator ' : ''}drop of ${num(a)} "${item.name}" at R$ ${num(p)}? It stays locked (not buyable, not visible) until it is announced, then hidden from the catalog for 60 seconds so only the link works.`, { title: 'Release as protected drop', ok: 'Create drop', danger: false })) return;
      busy(true); msg.textContent = 'Creating drop…';
      let drop, k;
      try {
        drop = await api.post('drops', { catalogItemId: item.id, price: p, quantity: a, type, visibilityDelaySeconds: 60 });
        k = await api.post(`drops/${drop.id}/key`, {});
        await api.post(`drops/${drop.id}/lock`, {});
        await api.post(`drops/${drop.id}/await`, {});
      } catch (e) { msg.textContent = errText(e); busy(false); if (drop) onChange(); return; }
      msg.textContent = ''; onChange();
      const urlIn = h('input', { class: 'rz-input rz-mono', readonly: true, value: k.url, style: 'flex:1;min-width:200px' });
      const status = h('p', { role: 'status', class: 'rz-muted rz-small', text: 'Locked: nobody can buy or see it until it is announced. This link is shown once; copy it now.' });
      const step = async (path, body, done) => {
        try { const r = await api.post(path, body); status.textContent = done(r); api.toast('Done.', 'success'); onChange(); } catch (e) { status.textContent = errText(e); }
      };
      out.replaceChildren(h('div', { style: 'margin-top:10px;padding:10px;border:1px solid var(--rz-line-strong,#888);border-radius:var(--rz-radius-sm,6px)' },
        h('strong', { text: `Drop #${drop.id} (${type}) — private link` }),
        h('div', { style: 'display:flex;gap:8px;flex-wrap:wrap;align-items:center;margin-top:6px' }, urlIn,
          h('button', { class: 'rz-btn', text: 'Copy link', onclick: async () => {
            try { await navigator.clipboard.writeText(k.url); api.toast('Link copied.', 'success'); } catch { urlIn.select(); api.toast('Press Ctrl+C to copy.', 'warn'); }
          } })),
        h('div', { style: 'display:flex;gap:8px;flex-wrap:wrap;margin-top:8px' },
          h('button', { class: 'rz-btn rz-btn-primary', text: 'Send announcement', onclick: async () => {
            if (!await api.confirm(`Have the bot post the link in the ${type} drop channel? Purchasing opens when Discord confirms the post.`, { title: 'Send announcement', ok: 'Send', danger: false })) return;
            step(`drops/${drop.id}/announce`, { key: k.key }, r => `Announcement ${r.status || 'queued'}. Purchasing opens when the bot confirms the post (needs the bot to see the drop channel).`);
          } }),
          h('button', { class: 'rz-btn', text: 'I posted it myself — open purchasing', onclick: async () => {
            if (!await api.confirm('Open purchasing now? The link starts working immediately and the item stays hidden from the catalog for 60 seconds.', { title: 'Open purchasing', ok: 'Open', danger: false })) return;
            step(`drops/${drop.id}/authorize-manual`, {}, () => 'Purchasing is open. The item appears in the catalog in 60 seconds.');
          } }),
          h('button', { class: 'rz-btn rz-btn-danger', text: 'Cancel drop', onclick: async () => {
            if (!await api.confirm('Cancel this drop? The item goes off sale and the link stops working.', { title: 'Cancel drop', ok: 'Cancel drop' })) return;
            step(`drops/${drop.id}/cancel`, {}, () => 'Drop cancelled.');
          } })),
        status));
    }
    return h('div', {}, h('div', { style: 'display:flex;gap:8px;flex-wrap:wrap;align-items:center' }, price, qty, btns), msg, out);
  }
  window.RzDrop = { pic, dropControls };

  const stockText = i => i.totalQuantity == null ? 'Unlimited' : `${num(i.remainingQuantity)} left of ${num(i.totalQuantity)} (${num(i.sold)} sold)`;
  const status = i => i.takenDown ? ['Taken down', 'red'] : i.totalQuantity != null && i.remainingQuantity === 0 ? ['Sold out', 'red']
    : i.onSaleNow ? ['On sale', 'green'] : ['Off sale', 'amber'];
  const badge = i => { const [t, k] = status(i); return h('span', { class: `rz-badge ${k}`, text: t }); };
  const FILTERS = [['limited', 'Limited only'], ['onsale', 'On sale'], ['offsale', 'Off sale'], ['soldout', 'Sold out'], ['hasstock', 'Has stock']];

  RzAdmin.register({
    key: 'stock', title: 'Stock', section: 'Marketplace', icon: 'box', roles: ['marketplace'],
    mount(el, api) {
      const state = { q: api.query.get('q') || '', filters: new Set((api.query.get('f') || '').split(',').filter(Boolean)), page: 1 };
      const q = h('input', { class: 'rz-input', type: 'search', value: state.q, placeholder: 'Search by name, item ID or Roblox asset ID', 'aria-label': 'Search items', style: 'flex:1;min-width:220px' });
      const checks = FILTERS.map(([v, t]) => h('label', { class: 'rz-check', style: 'display:flex;gap:6px;align-items:center' },
        h('input', { type: 'checkbox', value: v, checked: state.filters.has(v), onchange: e => { e.target.checked ? state.filters.add(v) : state.filters.delete(v); reload(); } }), h('span', { text: t })));
      const list = h('div'), pager = h('div', { style: 'display:flex;gap:8px;justify-content:flex-end;align-items:center;margin-top:12px' });
      const drawer = h('div', { class: 'rz-card', style: 'display:none;margin-bottom:16px' });
      let timer;
      const reload = () => { state.page = 1; api.setQuery({ q: state.q, f: [...state.filters].join(',') }); load(); };
      q.addEventListener('input', () => { clearTimeout(timer); timer = setTimeout(() => { state.q = q.value.trim(); reload(); }, 300); });
      el.replaceChildren(drawer, h('div', { class: 'rz-card' },
        h('div', { style: 'display:flex;gap:12px 16px;flex-wrap:wrap;align-items:center;margin-bottom:12px' }, q, checks), list, pager));

      async function load() {
        list.replaceChildren(h('p', { class: 'rz-muted', text: 'Loading…' })); pager.replaceChildren();
        let r;
        try { r = await api.get(`stock/items?q=${encodeURIComponent(state.q)}&filter=${[...state.filters].join(',')}&page=${state.page}`); }
        catch (e) { list.replaceChildren(h('p', { text: errText(e) }), h('button', { class: 'rz-btn', onclick: load, text: 'Retry' })); return; }
        if (!r.data.length) { list.replaceChildren(h('div', { class: 'rz-empty', text: state.q || state.filters.size ? 'No items match.' : 'No items.' })); return; }
        list.replaceChildren(h('div', { class: 'rz-table-wrap' }, h('table', { class: 'rz-table' },
          h('thead', {}, h('tr', {}, ['', 'Name', 'ID', 'Type', 'Price', 'Stock', 'Status'].map(t => h('th', { text: t })))),
          h('tbody', {}, r.data.map(i => h('tr', { class: 'click', tabindex: '0', onclick: () => open(i.id), onkeydown: e => e.key === 'Enter' && open(i.id) },
            h('td', { style: 'width:52px' }, pic(i.thumbnail, i.name, 44)), h('td', { text: i.name }), h('td', { class: 'rz-mono', text: i.id }), h('td', { text: i.type }),
            h('td', { text: i.price == null ? '—' : `R$ ${num(i.price)}` }), h('td', { text: stockText(i) }), h('td', {}, badge(i))))))));
        const pages = Math.max(1, Math.ceil(r.total / r.pageSize));
        pager.replaceChildren(h('span', { class: 'rz-muted', text: `${num(r.total)} item(s) · page ${r.page} of ${pages}` }),
          h('button', { class: 'rz-btn', disabled: r.page <= 1, onclick: () => { state.page--; load(); }, text: 'Previous' }),
          h('button', { class: 'rz-btn', disabled: r.page >= pages, onclick: () => { state.page++; load(); }, text: 'Next' }));
      }

      async function open(id) {
        drawer.style.display = ''; drawer.replaceChildren(h('p', { class: 'rz-muted', text: 'Loading item…' }));
        drawer.scrollIntoView({ behavior: 'smooth', block: 'start' });
        let d;
        try { d = await api.get(`stock/items/${id}`); } catch (e) { drawer.replaceChildren(h('p', { text: errText(e) })); return; }
        render(d);
      }
      // After a drop step: refresh the list and the facts, but keep the drop panel (it holds the one-time link).
      const refreshList = () => load();

      function render(d) {
        const i = d.item, stocked = i.totalQuantity != null || i.limited !== 'None';
        const field = (label, input, help) => h('label', { class: 'rz-field' }, h('span', { class: 'lbl', text: label }), input, help && h('span', { class: 'help', text: help }));
        const section = (title, ...kids) => h('div', { style: 'margin-top:20px;padding-top:16px;border-top:1px solid var(--rz-line,#ddd)' }, h('h4', { text: title, style: 'margin:0 0 10px' }), kids);
        const price = h('input', { class: 'rz-input', type: 'number', min: '0', max: '1000000000', value: i.price ?? '' });
        const add = h('input', { class: 'rz-input', type: 'number', min: '1', placeholder: '0', disabled: !stocked });
        const timer = h('input', { class: 'rz-input', type: 'datetime-local' });
        const msg = h('p', { role: 'status', class: 'rz-small' });

        async function save(body, confirmText) {
          if (!await api.confirm(confirmText, { title: 'Confirm stock change', danger: body.forSale === false })) return;
          msg.textContent = 'Saving…';
          try { const r = await api.post(`stock/items/${i.id}`, body); api.toast('Saved.', 'success'); render(r); load(); }
          catch (e) { msg.textContent = errText(e); }
        }
        const priceVal = () => price.value === '' ? null : Number(price.value);

        // Sale actions: one obvious primary per state.
        const saleBtns = [];
        if (i.isForSale) saleBtns.push(h('button', { class: 'rz-btn rz-btn-danger', text: 'Take off sale', onclick: () => save({ forSale: false }, `Take "${i.name}" off sale now?`) }));
        else if (!stocked) saleBtns.push(h('button', { class: 'rz-btn rz-btn-primary', text: 'Put on sale', onclick: () => save({ forSale: true, ...(priceVal() != null && priceVal() !== i.price ? { price: priceVal() } : {}) }, `Put "${i.name}" on sale at R$ ${num(priceVal() ?? i.price)}?`) }));
        if (i.offSaleAt) saleBtns.push(h('button', { class: 'rz-btn', text: 'Remove sale timer', onclick: () => save({ clearOffsale: true }, `Remove the sale timer of "${i.name}"?`) }));

        const saveBtn = h('button', { class: 'rz-btn', text: 'Save price and stock', onclick: () => {
          const body = {}; const p = priceVal(), a = add.value === '' ? null : Number(add.value);
          if (p != null && p !== i.price) body.price = p;
          if (a != null) body.addQuantity = a;
          if (timer.value) body.offsaleAt = new Date(timer.value).toISOString();
          if (!Object.keys(body).length) { msg.textContent = 'Change the price, add quantity or set a sale timer first.'; return; }
          save(body, [body.price != null && `Set the price of "${i.name}" to R$ ${num(body.price)}`, body.addQuantity && `add ${num(body.addQuantity)} to its stock`,
            body.offsaleAt && `go off sale ${when(body.offsaleAt)}`].filter(Boolean).join(', ') + '. Its sale status stays as it is.');
        } });

        // Per-item options (Site/Stock/ItemFlags.cs): serials on/off, one per person on/off.
        const serialsBox = h('input', { type: 'checkbox', disabled: true }), multiBox = h('input', { type: 'checkbox', disabled: true });
        const optSave = h('button', { class: 'rz-btn', text: 'Save options', disabled: true, onclick: async () => {
          const body = { noSerials: !serialsBox.checked, multiBuy: multiBox.checked };
          if (!await api.confirm(`"${i.name}": serials ${serialsBox.checked ? 'on' : 'off'}, ${multiBox.checked ? 'unlimited copies per person' : 'one per person'}.`, { title: 'Save item options?', ok: 'Save', danger: false })) return;
          try { await api.post(`item-flags/${i.id}`, body); api.toast('Options saved.', 'success'); } catch (e) { api.toast(errText(e), 'error'); }
        } });
        api.get(`item-flags/${i.id}`).then(f => { serialsBox.checked = !f.noSerials; multiBox.checked = f.multiBuy; serialsBox.disabled = multiBox.disabled = optSave.disabled = false; }).catch(() => {});

        const kv = [['Item ID', `#${i.id}`], ['Type', `${i.type} · ${i.limited === 'None' ? 'not limited' : i.limited === 'LimitedUnique' ? 'Limited U' : 'Limited'}`],
          ['Price', i.price == null ? 'none' : `R$ ${num(i.price)}`], ['Stock', stockText(i)], ['Owned copies', `${num(d.copies)}${d.maxSerial ? ` · highest serial #${d.maxSerial}` : ''}`],
          ['RAP', `R$ ${num(i.rap)}`], i.offSaleAt && ['Goes off sale', when(i.offSaleAt)], i.isForSale && !i.onSaleNow && ['Note', 'Marked for sale but not buyable now']].filter(Boolean);

        drawer.replaceChildren(
          h('div', { style: 'display:flex;gap:20px;align-items:flex-start;flex-wrap:wrap' },
            pic(d.thumbnail, i.name, 150),
            h('div', { style: 'flex:1;min-width:240px' },
              h('div', { style: 'display:flex;gap:8px;align-items:center;flex-wrap:wrap' }, h('h3', { text: i.name, style: 'margin:0' }), badge(i)),
              h('dl', { class: 'rz-kv', style: 'margin-top:10px' }, kv.flatMap(([k, v]) => [h('dt', { text: k }), h('dd', { text: v })])),
              h('div', { style: 'display:flex;gap:8px;flex-wrap:wrap;margin-top:10px' },
                h('a', { class: 'rz-btn sm ghost', href: `${api.main}/catalog/${i.id}`, target: '_blank', rel: 'noopener', text: 'View on site' }),
                h('a', { class: 'rz-btn sm', href: `/lookups/item?q=${i.id}`, 'data-link': true, text: 'Owners & serials' }),
                h('button', { class: 'rz-btn sm ghost', text: 'Close', onclick: () => { drawer.style.display = 'none'; } })))),
          stocked && !i.isForSale ? section('Release', h('p', { class: 'rz-muted rz-small', style: 'margin:0 0 8px', text: 'Limiteds go on sale only as protected drops: a private link, locked until announced.' }),
            RzDrop.dropControls(api, i, refreshList)) : null,
          section('Price and stock',
            h('div', { class: 'rz-grid', style: 'grid-template-columns:repeat(auto-fit,minmax(180px,1fr));gap:12px' },
              field('Price (R$)', price, 'Admins may reprice limiteds.'),
              field('Add quantity', add, stocked ? 'Raises total and remaining together; serials continue.' : 'Not limited: make it Limited in Item Sale Settings first.'),
              field('Sale timer (optional)', timer, 'Goes off sale at this local time.')),
            h('div', { style: 'display:flex;gap:8px;flex-wrap:wrap;margin-top:12px' }, saveBtn, saleBtns), msg),
          section('Options', h('div', { style: 'display:flex;gap:16px;flex-wrap:wrap;align-items:center' },
            h('label', { class: 'rz-check', style: 'display:flex;gap:6px;align-items:center' }, serialsBox, h('span', { text: 'Serial numbers' })),
            h('label', { class: 'rz-check', style: 'display:flex;gap:6px;align-items:center' }, multiBox, h('span', { text: 'Let one person buy multiple copies' })),
            optSave)),
          section('History', d.audit.length ? h('div', { class: 'rz-table-wrap' }, h('table', { class: 'rz-table' }, h('tbody', {}, d.audit.map(a => h('tr', {},
            h('td', { class: 'rz-nowrap', text: when(a.createdAt) }), h('td', { text: a.admin ?? `#${a.adminId}` }), h('td', { text: a.action }), h('td', { text: a.details }))))))
            : h('p', { class: 'rz-muted', text: 'No admin changes recorded for this item yet.' })));
      }

      load();
      if (/^\d+$/.test(api.params[0] || '')) open(api.params[0]);
    },
  });
})();
