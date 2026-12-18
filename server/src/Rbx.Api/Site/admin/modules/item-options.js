// Per-item purchase options for limiteds (API: Site/Stock/ItemFlags.cs): serial numbers on/off, one-per-person on/off.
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
  const err = e => (e && e.message) || 'Something went wrong.';

  RzAdmin.register({
    key: 'item-options', title: 'Limited options', section: 'Marketplace', icon: 'settings', roles: ['marketplace'],
    mount(el, api) {
      const idIn = h('input', { class: 'rz-input', type: 'number', min: '1', placeholder: 'Item ID', 'aria-label': 'Item ID' });
      const info = h('p', { class: 'rz-muted', text: 'Enter a limited\'s item ID.' });
      const picBox = h('div', { style: 'margin:8px 0' });
      const serials = h('input', { type: 'checkbox', id: 'io-serials' });
      const multi = h('input', { type: 'checkbox', id: 'io-multi' });
      const save = h('button', { class: 'rz-btn rz-btn-primary', text: 'Save', disabled: true, onclick: submit });
      let current = null;
      el.replaceChildren(h('div', { class: 'rz-card' },
        h('h3', { text: 'Limited options' }),
        h('div', { style: 'display:flex;gap:8px;align-items:center;margin-bottom:8px' }, idIn, h('button', { class: 'rz-btn', text: 'Load', onclick: load })),
        picBox, info,
        h('label', { style: 'display:flex;gap:8px;align-items:center;margin:8px 0' }, serials, h('span', { text: 'Serial numbers (each copy gets #1, #2, …)' })),
        h('label', { style: 'display:flex;gap:8px;align-items:center;margin:8px 0' }, multi, h('span', { text: 'Let one person buy as many copies as they want' })),
        save));
      idIn.addEventListener('keydown', e => { if (e.key === 'Enter') load(); });

      async function load() {
        const id = Number(idIn.value); if (!id) return;
        save.disabled = true;
        try { current = await api.get(`item-flags/${id}`); }
        catch (e) { current = null; picBox.replaceChildren(); info.textContent = err(e); return; }
        picBox.replaceChildren(window.RzDrop ? RzDrop.pic(current.thumbnail, current.name, 120) : '');
        info.textContent = `${current.name} (#${current.id})` + (current.limited ? ` · stock ${current.remainingQuantity ?? '—'}/${current.totalQuantity ?? '—'}` : ' · not a limited, so multi-buy has no effect');
        serials.checked = !current.noSerials; multi.checked = current.multiBuy; save.disabled = false;
      }
      async function submit() {
        if (!current) return;
        const body = { noSerials: !serials.checked, multiBuy: multi.checked };
        if (!await api.confirm(`${current.name}: serials ${serials.checked ? 'on' : 'off'}, ${multi.checked ? 'unlimited per person' : 'one per person'}.`, { title: 'Save limited options?', ok: 'Save', danger: false })) return;
        try { await api.post(`item-flags/${current.id}`, body); api.toast('Saved.', 'success'); }
        catch (e) { api.toast(err(e), 'error'); }
      }
    },
  });
})();
