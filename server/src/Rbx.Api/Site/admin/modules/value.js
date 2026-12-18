// Ryzon Value: staff value overrides (API: Site/Value/ValueAdminController.cs). Overrides replace the computed value,
// demand or trend of a limited on value.<domain>; every save and removal is audited.
(() => {
  const h = (tag, attrs = {}, ...kids) => {
    const el = document.createElement(tag);
    for (const [k, v] of Object.entries(attrs)) {
      if (v == null || v === false) continue;
      if (k.startsWith('on')) el.addEventListener(k.slice(2), v); else if (k === 'text') el.textContent = v; else el.setAttribute(k, v === true ? '' : v);
    }
    for (const c of kids.flat()) if (c != null) el.append(c instanceof Node ? c : String(c));
    return el;
  };
  const DEMAND = ['Terrible', 'Low', 'Normal', 'High', 'Amazing'], TREND = ['Lowering', 'Unstable', 'Stable', 'Raising'];
  const num = n => n == null ? '—' : Number(n).toLocaleString();
  const errText = e => (e && (e.message || e.errors?.[0]?.message)) || 'Something went wrong.';
  const pick = (names, v) => v == null ? '—' : names[v];

  RzAdmin.register({
    key: 'value', title: 'Value overrides', section: 'Marketplace', icon: 'trending-up', roles: ['economy', 'marketplace'],
    mount(el, api) {
      const list = h('div'), form = h('div', { class: 'rz-card', style: 'margin-bottom:16px' });
      el.replaceChildren(api.h(`<div class="rz-page-head"><div><h1>Value overrides</h1><p>Replace the computed value, demand or trend of a limited on Ryzon Value. Every save and removal is audited.</p></div><a class="rz-btn" href="${api.main.replace("://", "://value.")}" target="_blank" rel="noopener">Open Ryzon Value ${api.icon("external")}</a></div>`), form, h('div', { class: 'rz-card flush' }, h('div', { class: 'rz-card-h' }, h('h2', { text: 'Current overrides' })), list));

      const idIn = h('input', { class: 'rz-input', type: 'number', min: '1', placeholder: 'Limited item ID', 'aria-label': 'Item ID' });
      const info = h('p', { class: 'rz-muted', text: 'Enter a limited\'s item ID to load what Ryzon Value shows now.' });
      const valueIn = h('input', { class: 'rz-input', type: 'number', min: '0', placeholder: 'Computed', 'aria-label': 'Value' });
      const sel = (names, label) => h('select', { class: 'rz-input', 'aria-label': label }, h('option', { value: '', text: 'Computed' }), names.map((n, i) => h('option', { value: i, text: n })));
      const demandIn = sel(DEMAND, 'Demand'), trendIn = sel(TREND, 'Trend');
      const projIn = h('input', { type: 'checkbox', 'aria-label': 'Projected' });
      const noteIn = h('textarea', { class: 'rz-input', maxlength: '500', rows: '2', placeholder: 'Public note shown on the item page (optional)', 'aria-label': 'Note' });
      const save = h('button', { class: 'rz-btn rz-btn-primary', text: 'Save override', onclick: submit });
      const field = (label, input) => h('label', { class: 'rz-field' }, h('span', { text: label }), input);
      const pic = h('span');
      form.replaceChildren(h('h2', { text: 'Set an override' }),
        h('div', { class: 'rz-grid', style: 'grid-template-columns:minmax(0,200px) max-content;gap:8px;align-items:end' }, field('Item ID', idIn), h('button', { class: 'rz-btn', text: 'Load', onclick: () => load(idIn.value) })),
        h('div', { class: 'rz-row', style: 'margin:10px 0;flex-wrap:nowrap;align-items:flex-start' }, pic, info),
        h('div', { class: 'rz-grid', style: 'grid-template-columns:repeat(auto-fit,minmax(160px,1fr));gap:8px' }, field('Value (R$)', valueIn), field('Demand', demandIn), field('Trend', trendIn), field('Projected', projIn)),
        field('Note', noteIn), h('div', { style: 'margin-top:8px' }, save));

      async function load(id) {
        id = String(id).trim();
        if (!/^\d+$/.test(id)) { info.textContent = 'Enter a numeric item ID.'; return; }
        info.textContent = 'Loading…';
        let d;
        try { d = await api.get(`value/items/${id}`); } catch (e) { info.textContent = errText(e); return; }
        idIn.value = d.itemId; pic.replaceChildren(api.thumb(d.itemId, 56));
        info.textContent = `${d.name}: value ${num(d.value)}, RAP ${num(d.rap)}, demand ${pick(DEMAND, d.demand)}, trend ${pick(TREND, d.trend)}, best price ${num(d.bestPrice)}, ${num(d.sales30d)} sales in 30 days, ${num(d.copies)} copies.`;
        const o = d.overridden;
        valueIn.value = o?.value ?? ''; demandIn.value = o?.demand ?? ''; trendIn.value = o?.trend ?? ''; projIn.checked = !!o?.projected; noteIn.value = o?.note ?? '';
      }

      async function submit() {
        const body = {
          itemId: Number(idIn.value), value: valueIn.value === '' ? null : Number(valueIn.value),
          demand: demandIn.value === '' ? null : Number(demandIn.value), trend: trendIn.value === '' ? null : Number(trendIn.value),
          projected: projIn.checked, note: noteIn.value,
        };
        if (!body.itemId) { api.toast('Enter an item ID first.', 'error'); return; }
        if (!await api.confirm(`Save the value override on item #${body.itemId}? It is shown on Ryzon Value right away.`, { title: 'Save override', ok: 'Save', danger: false })) return;
        save.disabled = true;
        try { await api.post('value/overrides', body); api.toast('Override saved. Ryzon Value updates within a few seconds.', 'success'); refresh(); }
        catch (e) { api.toast(errText(e), 'error'); }
        finally { save.disabled = false; }
      }

      async function remove(o) {
        if (!await api.confirm(`Remove the override on ${o.name}? Its computed value, demand and trend come back.`)) return;
        try { await api.post(`value/overrides/${o.itemId}/delete`, {}); api.toast('Override removed.', 'success'); refresh(); }
        catch (e) { api.toast(errText(e), 'error'); }
      }

      async function refresh() {
        api.loading(list);
        let r;
        try { r = await api.get('value/overrides'); }
        catch (e) { api.fail(list, errText(e)); list.append(h('div', { style: 'padding:0 14px 14px' }, h('button', { class: 'rz-btn', onclick: refresh, text: 'Retry' }))); return; }
        if (!r.data.length) { list.replaceChildren(h('div', { class: 'rz-empty', text: 'No overrides. Every value on Ryzon Value is computed.' })); return; }
        list.replaceChildren(api.table([
          { key: 'item', label: 'Item', render: o => { const x = api.item(o.itemId, o.name); x.addEventListener('click', e => { e.preventDefault(); load(o.itemId); form.scrollIntoView({ behavior: 'smooth' }); }); x.title = 'Load into the form'; return x; } },
          { key: 'value', label: 'Value', num: true, render: o => num(o.value) }, { key: 'demand', label: 'Demand', render: o => pick(DEMAND, o.demand) }, { key: 'trend', label: 'Trend', render: o => pick(TREND, o.trend) },
          { key: 'projected', label: 'Projected', render: o => o.projected ? '<span class="rz-badge amber">Projected</span>' : '' }, { key: 'note', label: 'Note', cls: 'long' },
          { key: 'by', label: 'Last change', render: o => { const w = api.h('<span class="rz-row" style="flex-wrap:nowrap"></span>'); if (o.updatedBy) w.append(api.user(o.updatedBy)); else w.append(o.updatedByName || ''); w.insertAdjacentHTML('beforeend', api.when(o.updatedAt)); return w; } },
          { key: 'x', label: '', render: o => h('button', { class: 'rz-btn sm rz-btn-danger', text: 'Remove', onclick: () => remove(o) }) },
        ], r.data));
      }
      refresh();
    },
  });
})();
