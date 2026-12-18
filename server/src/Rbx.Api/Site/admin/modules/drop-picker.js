// Limited drop picker (API: Site/Drops/DropPicker.cs). Picks 1-10 random off-sale limiteds by Roblox-RAP tier, with a
// small chance of a better tier, and releases any of them as a protected drop (window.RzDrop, defined in stock.js).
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
  const TIERS = [['small', 'Small (under 1K RAP)'], ['avg', 'Average (1K–10K)'], ['large', 'Large (10K–50K)'], ['big', 'Big (50K–250K)'], ['godly', 'Godly (250K+)']];
  const num = n => Number(n).toLocaleString();
  const errText = e => (e && e.message) || 'Something went wrong.';

  RzAdmin.register({
    key: 'drop-picker', title: 'Limited drop', section: 'Marketplace', icon: 'package', roles: ['marketplace'],
    mount(el, api) {
      const countIn = h('select', { class: 'rz-input', 'aria-label': 'How many items', style: 'width:auto' }, Array.from({ length: 10 }, (_, i) => h('option', { value: i + 1, text: `${i + 1} item${i ? 's' : ''}` })));
      const tierIn = h('select', { class: 'rz-input', 'aria-label': 'Tier', style: 'width:auto' }, TIERS.map(([v, t]) => h('option', { value: v, text: t })));
      tierIn.value = 'avg';
      const out = h('div');
      const go = h('button', { class: 'rz-btn rz-btn-primary', text: 'Pick items', onclick: roll });
      el.replaceChildren(h('div', { class: 'rz-card', style: 'margin-bottom:16px' },
        h('h3', { text: 'Limited drop', style: 'margin-top:0' }),
        h('p', { class: 'rz-muted', text: 'Picks random off-sale limiteds with no copies, by their Roblox RAP. Each pick has a 15% chance to come from one tier higher and 5% from two higher. Nothing goes on sale until you release it as a drop.' }),
        h('div', { style: 'display:flex;gap:8px;flex-wrap:wrap;align-items:center' }, countIn, tierIn, go)), out);

      let tier = 'avg', items = [];
      const head = h('h3', { style: 'margin:0' }), idsEl = h('span', { class: 'rz-mono' });
      const sync = () => { head.textContent = `Picked ${items.length}`; idsEl.textContent = items.map(i => i.id).join(', '); };
      const pick = (count, exclude) => api.get(`drop-picker?count=${count}&tier=${tier}&exclude=${exclude.join(',')}`);

      async function roll() {
        go.disabled = true; out.replaceChildren(h('p', { class: 'rz-muted', text: 'Picking…' }));
        tier = tierIn.value;
        let r;
        try { r = await pick(countIn.value, []); } catch (e) { out.replaceChildren(h('div', { class: 'rz-error', text: errText(e) })); return; } finally { go.disabled = false; }
        const pools = h('p', { class: 'rz-muted rz-small', text: 'Available: ' + r.poolSizes.map(p => `${p.tier} ${num(p.count)}`).join(' · ') });
        if (!r.items.length) { out.replaceChildren(h('div', { class: 'rz-card' }, h('p', { text: 'No items available in that range.' }), pools)); return; }
        items = r.items;
        out.replaceChildren(h('div', { class: 'rz-card' },
          h('div', { style: 'display:flex;justify-content:space-between;align-items:center;gap:8px;margin-bottom:12px' }, head, h('button', { class: 'rz-btn', text: 'Re-roll all', onclick: roll })),
          h('div', { style: 'display:grid;gap:12px;grid-template-columns:repeat(auto-fill,minmax(min(100%,320px),1fr))' }, items.map(card)),
          h('p', { class: 'rz-muted rz-small', style: 'margin-top:12px' }, 'IDs: ', idsEl), pools));
        sync();
      }

      function card(i) {
        const c = h('div', { style: 'border:1px solid var(--rz-line,#ddd);border-radius:var(--rz-radius,8px);padding:12px;display:flex;flex-direction:column;gap:10px;min-width:0' },
          h('div', { style: 'display:flex;gap:12px;align-items:flex-start' },
            RzDrop.pic(i.thumbnail, i.name, 120),
            h('div', { style: 'min-width:0;flex:1' },
              h('strong', { text: i.name, style: 'display:block;overflow-wrap:anywhere' }),
              h('div', { class: 'rz-muted rz-small rz-mono', text: `#${i.id}` }),
              h('div', { style: 'margin-top:4px', text: `Roblox RAP ${num(i.robloxRap)}` }),
              h('span', { class: 'rz-badge' + (i.lucky ? ' green' : ''), style: 'margin-top:4px;display:inline-block', text: i.lucky ? `${i.tier} (lucky)` : i.tier }),
              h('div', { style: 'display:flex;gap:6px;flex-wrap:wrap;margin-top:8px' },
                h('a', { class: 'rz-btn sm ghost', href: `/stock/${i.id}`, 'data-link': true, text: 'Open in Stock' }),
                h('a', { class: 'rz-btn sm ghost', href: `${api.main}/catalog/${i.id}`, target: '_blank', rel: 'noopener', text: 'View on site' }),
                h('button', { class: 'rz-btn sm ghost', text: 'Re-roll this one', onclick: () => reroll(i, c) })))),
          RzDrop.dropControls(api, { id: i.id, name: i.name }));
        return c;
      }

      async function reroll(i, c) {
        let r;
        try { r = await pick(1, items.map(x => x.id)); } catch (e) { api.toast(errText(e), 'error'); return; }
        if (!r.items.length) { api.toast('No other items left in that range.', 'warn'); return; }
        items[items.indexOf(i)] = r.items[0];
        c.replaceWith(card(r.items[0]));
        sync();
      }
    },
  });
})();
