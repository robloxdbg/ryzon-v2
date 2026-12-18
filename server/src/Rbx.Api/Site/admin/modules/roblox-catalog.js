// Catalog: browse Roblox's Marketplace and copy items into Ryzon (API: Site/AdminPanel/RobloxCatalog.cs; copies run the Toolbox ops).
(() => {
  const SORTS = [['0', 'Relevance'], ['1', 'Most Favorited'], ['2', 'Bestselling'], ['3', 'Recently Updated'], ['5', 'Price (High to Low)'], ['4', 'Price (Low to High)']];
  const SALES = [['', 'All items'], ['limiteds', 'All limiteds'], ['limited', 'Limited'], ['limitedu', 'Limited U'], ['collectible', 'Collectible']];
  const MADE_BY = [['', 'Made by everyone'], ['community', 'Made by the community'], ['roblox', 'Made by Roblox']];
  const LIMITED = { limited: 'Limited', limitedu: 'Limited U', collectible: 'Collectible' };
  const EMPTY_PAGES = 4; // in a row before scrolling stops loading by itself

  RzAdmin.register({
    key: 'roblox-catalog', title: 'Catalog', section: 'Catalog', icon: 'tag', order: 5, roles: ['marketplace'],
    description: 'Browse Roblox\'s catalog and copy items into Ryzon.',
    mount(el, api) {
      const { esc, h, fmt } = api;
      const options = (list, value) => list.map(([v, t]) => `<option value="${v}" ${v === (value ?? '') ? 'selected' : ''}>${t}</option>`).join('');
      const q = k => api.query.get(k) ?? '';
      const link = c => `${api.main}/${c.kind === 'bundle' ? 'bundles' : 'catalog'}/${c.itemId}`;
      const picture = c => api.url(`roblox-catalog/picture/${c.kind}/${c.id}`);
      const price = c => c.price == null ? 'Off Sale' : c.price === 0 ? 'Free' : fmt.robux(c.price) + (c.resale ? ' resale' : '');
      const shown = new Set();    // pages can repeat an item
      const picked = new Map();   // "kind/id" -> card
      let alive = true, run = 0, next = null, busy = false, empties = 0;

      el.replaceChildren(h(`<div class="rz-stack">
        <div class="rz-page-head" style="margin:0"><div><h1>Catalog</h1><p>Roblox's catalog. Copy an item to add it to Ryzon.</p></div></div>
        <div class="rz-rc">
          <details class="rz-card rz-rc-cats" ${matchMedia('(max-width: 900px)').matches ? '' : 'open'}><summary>Categories</summary><nav aria-label="Categories" data-cats></nav></details>
          <div class="rz-stack">
            <form class="rz-card rz-rc-filters">
              <input class="rz-input" type="search" maxlength="100" placeholder="Search Roblox's catalog" aria-label="Search" name="keyword" value="${esc(q('keyword'))}">
              <select class="rz-input" name="sort" aria-label="Sort">${options(SORTS, q('sort') || '0')}</select>
              <select class="rz-input" name="sales" aria-label="Sales type">${options(SALES, q('sales'))}</select>
              <select class="rz-input" name="madeBy" aria-label="Made by">${options(MADE_BY, q('madeBy'))}</select>
              <input class="rz-input" type="number" min="0" placeholder="Min R$" aria-label="Lowest price" name="minPrice" value="${esc(q('minPrice'))}">
              <input class="rz-input" type="number" min="0" placeholder="Max R$" aria-label="Highest price" name="maxPrice" value="${esc(q('maxPrice'))}">
              <input class="rz-input" maxlength="50" placeholder="Creator name" aria-label="Creator name" name="creatorName" value="${esc(q('creatorName'))}">
              <select class="rz-input" name="creatorType" aria-label="Creator type">${options([['User', 'User'], ['Group', 'Group']], q('creatorType') || 'User')}</select>
              <label class="rz-check"><input type="checkbox" name="offSale" ${q('offSale') ? 'checked' : ''}>Show off-sale items</label>
              <button class="rz-btn rz-btn-primary">Search</button>
            </form>
            <div class="rz-rc-grid" data-grid></div>
            <div class="rz-center" data-status role="status" style="min-height:40px"></div>
            <div class="rz-row" style="justify-content:center"><button class="rz-btn" data-more hidden>Load more</button></div>
            <div class="rz-card rz-rc-bulk" data-bulk hidden><b data-count></b><span class="rz-spacer"></span><button class="rz-btn" data-clear>Clear</button><button class="rz-btn rz-btn-primary" data-copy-all>Copy selected</button></div>
          </div>
        </div></div>`));
      const $ = s => el.querySelector(s), form = $('form'), grid = $('[data-grid]'), status = $('[data-status]'), more = $('[data-more]');
      status.className = 'rz-muted'; status.style.textAlign = 'center';

      // ---------- categories ----------
      const pickCategory = taxonomy => { api.setQuery({ taxonomy }); markCategory(); search(); };
      const markCategory = () => el.querySelectorAll('[data-tax]').forEach(b => b.setAttribute('aria-current', b.dataset.tax === q('taxonomy')));
      api.get('roblox-catalog/categories').then(r => {
        if (!alive) return;
        const button = (c, cls, all) => `<button type="button" class="${cls}" data-tax="${all ? '' : esc(c.taxonomy)}">${esc(c.name)}</button>`;
        $('[data-cats]').innerHTML = r.data.map(c => button(c, '', c.name === 'All') + c.subcategories.map(s => button(s, 'sub')).join('')).join('') + '<button type="button" data-limiteds>Limiteds</button>';
        markCategory();
      }).catch(e => { if (alive) api.fail($('[data-cats]'), e); });
      $('[data-cats]').onclick = e => {
        const b = e.target.closest('button'); if (!b) return;
        if ('limiteds' in b.dataset) { form.sales.value = 'limiteds'; form.offSale.checked = true; saveFilters(); pickCategory(''); } else pickCategory(b.dataset.tax);
      };

      // ---------- search ----------
      const saveFilters = () => {
        const f = Object.fromEntries(new FormData(form));
        api.setQuery({ ...f, keyword: f.keyword.trim(), creatorName: f.creatorName.trim(), sort: f.sort === '0' ? '' : f.sort, creatorType: f.creatorType === 'User' ? '' : f.creatorType, offSale: f.offSale ? 'true' : '' });
      };
      form.onsubmit = e => { e.preventDefault(); saveFilters(); search(); };
      form.querySelectorAll('select, [type=checkbox]').forEach(f => { f.onchange = () => { saveFilters(); search(); }; });

      function search() { run++; next = null; busy = false; empties = 0; shown.clear(); grid.replaceChildren(); more.hidden = true; load(); }

      async function load() {
        if (busy) return;
        const mine = run; busy = true; more.hidden = true;
        status.innerHTML = '<span class="rz-spin"></span> Loading…';
        const params = new URLSearchParams(api.query); if (next) params.set('cursor', next);
        if (params.get('madeBy') === 'roblox') { params.set('creatorName', 'Roblox'); params.set('creatorType', 'User'); }
        try {
          const r = await api.get('roblox-catalog/search?' + params);
          if (!alive || mine !== run) return;
          next = r.next; empties = r.data.length ? 0 : empties + 1;
          const fresh = r.data.map(x => ({ ...x.card, itemId: x.itemId })).filter(c => !shown.has(key(c))); fresh.forEach(c => shown.add(key(c)));
          grid.append(...fresh.map(tile));
          status.textContent = next ? '' : grid.childElementCount ? 'That\'s everything.' : 'No items match.';
          if (next && empties >= EMPTY_PAGES) status.textContent = 'No matches in the last few pages.';
        } catch (e) {
          if (!alive || mine !== run) return;
          status.innerHTML = `<span class="rz-error" role="alert">${esc(e.message)}</span>`; empties = EMPTY_PAGES; next ??= '';
        }
        busy = false; more.hidden = next == null || empties < EMPTY_PAGES; fill();
      }
      // Loads while the end of the list is on screen; the observer only reports changes, so load() asks again itself.
      const fill = () => { if (next && !busy && empties < EMPTY_PAGES && el.isConnected && status.getBoundingClientRect().top < innerHeight + 600) load(); };
      const seen = new IntersectionObserver(fill, { rootMargin: '600px' }); seen.observe(status);
      more.onclick = () => { empties = 0; load(); };

      // ---------- cards ----------
      function tile(c) {
        const box = h(`<div class="rz-rc-item">
          <button type="button" class="rz-rc-pic" aria-label="Preview ${esc(c.name)}"><img alt="" loading="lazy" src="${picture(c)}">${LIMITED[c.limited] ? `<span class="rz-badge">${LIMITED[c.limited]}</span>` : ''}</button>
          <span class="rz-rc-name" title="${esc(c.name)}">${esc(c.name)}</span>
          <span class="rz-rc-by rz-small rz-muted">By ${esc(c.creatorName ?? 'unknown')}</span>
          <span class="rz-small"><b>${price(c)}</b></span><div class="act"></div></div>`);
        box.querySelector('img').onerror = e => { e.target.style.visibility = 'hidden'; };
        box.querySelector('.rz-rc-pic').onclick = () => preview(c);
        c.draw = () => {
          box.querySelector('.rz-check')?.remove();
          const act = box.querySelector('.act');
          if (c.itemId) act.innerHTML = `<a class="rz-badge green" href="${link(c)}" target="_blank" rel="noopener">Copied · #${c.itemId}</a>`;
          else if (!c.op) act.innerHTML = `<span class="rz-small rz-faint">${esc(c.unsupported)}</span>`;
          else {
            act.replaceChildren(h('<button type="button" class="rz-btn sm">Copy</button>')); act.firstChild.onclick = () => preview(c);
            const check = h(`<label class="rz-check"><input type="checkbox" aria-label="Select ${esc(c.name)}" ${picked.has(key(c)) ? 'checked' : ''}></label>`);
            check.firstChild.onchange = e => { e.target.checked ? picked.set(key(c), c) : picked.delete(key(c)); drawBulk(); c.draw(); };
            box.append(check);
          }
          box.classList.toggle('picked', picked.has(key(c)));
        };
        c.draw(); return box;
      }
      const key = c => c.kind + '/' + c.id;
      const drawBulk = () => { $('[data-bulk]').hidden = !picked.size; $('[data-count]').textContent = `${picked.size} selected`; };
      const unpick = cards => { cards.forEach(c => { picked.delete(key(c)); c.draw(); }); drawBulk(); };
      $('[data-clear]').onclick = () => unpick([...picked.values()]);

      // ---------- copying ----------
      const limitedFields = (value, hidden) => `<div class="rz-grid cols-2" ${hidden ? 'hidden' : ''}>
        <label class="rz-field"><span>Limited</span><select class="rz-input" name="limited">${options([['none', 'Not limited'], ['limited', 'Limited'], ['limitedu', 'Limited U']], value)}</select></label>
        <label class="rz-field" data-stock><span>Stock</span><input class="rz-input" type="number" min="1" max="1000000" name="quantity"></label></div>
        <div class="rz-row" data-limited-only><label class="rz-check"><input type="checkbox" name="serials" checked>Serial numbers</label><label class="rz-check"><input type="checkbox" name="onePer" checked>One per person</label></div>`;
      const timerField = '<label class="rz-field"><span>Sale timer (hours, empty = none)</span><input class="rz-input" type="number" min="0.1" max="43920" step="any" name="hours"></label>';
      const creatorField = () => `<label class="rz-field"><span>Creator (username or user ID)</span><input class="rz-input" name="creator" required maxlength="50" autocomplete="off" list="rz-rc-users" value="${esc(lastCreator)}"><datalist id="rz-rc-users"></datalist><span class="help" data-who></span></label>`;
      let lastCreator = '#1'; // the official account, like Asset Copy; then whoever was used last

      // "7" and "#7" are user ids, anything else (or "@7") a username.
      async function findCreator(text) {
        const t = text.trim(), id = /^#?(\d+)$/.exec(t)?.[1], name = t.replace(/^@/, '').toLowerCase();
        const { users } = await api.get('panel/search?q=' + encodeURIComponent(id ?? name));
        return { users, user: users.find(u => id ? String(u.id) === id : u.username.toLowerCase() === name) };
      }
      function wireCreator(f) {
        const who = f.querySelector('[data-who]'); let timer = 0, turn = 0;
        const look = async () => {
          const mine = ++turn, text = f.creator.value; if (!text.trim()) { who.textContent = ''; return; }
          try {
            const { users, user } = await findCreator(text); if (mine !== turn) return;
            f.querySelector('datalist').innerHTML = users.map(u => `<option value="${esc(u.username)}">${esc(u.displayName)}</option>`).join('');
            who.textContent = user ? `${user.displayName} (@${user.username}, #${user.id})` : 'No user with that name.';
          } catch (e) { if (mine === turn) who.textContent = e.message; }
        };
        f.creator.oninput = () => { clearTimeout(timer); timer = setTimeout(look, 250); }; look();
      }
      function wire(f) {
        const sync = () => {
          f.querySelector('[data-price]').hidden = f.sale.value !== 'price'; f.price.required = f.sale.value === 'price';
          f.querySelector('[data-stock]').hidden = f.querySelector('[data-limited-only]').hidden = f.limited.value === 'none'; f.quantity.required = f.limited.value === 'limitedu';
        };
        f.onchange = sync; sync(); wireCreator(f);
      }
      // The form's choices with the creator looked up; throws when there is no such user.
      async function chosen(f) {
        const { user } = await findCreator(f.creator.value);
        if (!user) throw new Error('There is no Ryzon user with that name or ID.');
        lastCreator = f.creator.value.trim();
        return { sale: f.sale.value, price: f.price.value, limited: f.limited.value, quantity: f.quantity.value, hours: f.hours.value, creator: user.id,
          noSerials: !f.serials.checked, multiBuy: !f.onePer.checked, name: f.querySelector('[name=name]')?.value.trim(), description: f.description?.value.trim() };
      }

      // Runs the item's own op; returns {state: 'copied' | 'exists' | 'failed', note}.
      async function copy(c, o) {
        if (c.itemId && !o.again) return { state: 'exists', note: `item ${c.itemId}` };
        const body = c.op === 'bundle-copy' ? { robloxBundleId: String(c.id) } : { robloxAssetIds: String(c.id) };
        body.creatorUserId = String(o.creator);
        if (o.hours) body.offsaleHours = o.hours; if (o.name) body.name = o.name; if (o.description) body.description = o.description; if (o.again) body.allowDuplicate = 'true';
        if (o.sale === 'price') body.price = o.price; else if (o.sale === 'roblox' && c.price != null) body.price = String(c.price);
        if (c.op === 'asset-copy' && o.limited !== 'none') { body.limited = o.limited; if (o.quantity) body.quantity = o.quantity; }
        try {
          const r = await api.post('ops/' + c.op, body);
          if (r.status !== 'success') return { state: /already copied/.test(r.message) ? 'exists' : 'failed', note: r.message };
          c.itemId = r.rows[0][0];
        } catch (e) { return { state: 'failed', note: e.message }; }
        if (body.limited && (o.noSerials || o.multiBuy))
          try { await api.post('item-flags/' + c.itemId, { noSerials: o.noSerials, multiBuy: o.multiBuy }); }
          catch (e) { api.toast(`${c.name} was copied, but its serial and one-per-person settings were not saved: ${e.message} Set them in Limited options.`, 'error'); }
        return { state: 'copied', note: `item ${c.itemId}` };
      }

      function preview(c) {
        const body = h(`<div class="rz-rc-preview"><img alt="" src="${picture(c)}"><div class="rz-stack">
          <div><span class="rz-badge">${esc(c.type)}</span> ${LIMITED[c.limited] ? `<span class="rz-badge amber">${LIMITED[c.limited]}${c.stock ? ' · ' + fmt.num(c.stock) : ''}</span>` : ''}</div>
          <div class="rz-small rz-muted">By ${esc(c.creatorName ?? 'unknown')} · Roblox price: ${price(c)} · <span class="rz-mono">${c.id}</span>${api.copyHtml(String(c.id), 'Roblox id')}</div>
          ${c.op ? '' : `<div class="rz-rc-desc rz-small">${esc(c.description || 'No description.')}</div>`}<div data-act></div></div></div>`);
        const act = body.querySelector('[data-act]');
        const dialog = api.modal(c.name, body, { wide: true });
        if (c.itemId) { act.innerHTML = `<div class="rz-alert success"><span>Already on Ryzon: <a href="${link(c)}" target="_blank" rel="noopener">item ${c.itemId}</a></span></div>`; if (c.op !== 'asset-copy' && c.op !== 'bundle-copy') return; }
        if (!c.op) { act.innerHTML = `<div class="rz-alert warn">${esc(c.unsupported)}</div>`; return; }
        const asset = c.op === 'asset-copy';
        const again = !!c.itemId;
        const f = h(`<form class="rz-stack">
          <label class="rz-field"><span>Name</span><input class="rz-input" name="name" maxlength="50" value="${esc(c.name.slice(0, 50))}"></label>
          <label class="rz-field"><span>Description</span><textarea class="rz-input" name="description" rows="3" maxlength="1000">${esc(c.description.slice(0, 1000))}</textarea><span class="help">Empty uses Roblox's name or description.</span></label>
          ${creatorField()}
          <div class="rz-grid cols-2"><label class="rz-field"><span>On Ryzon</span><select class="rz-input" name="sale">${options([['price', 'On sale'], ['off', 'Off sale']], c.price == null ? 'off' : 'price')}</select></label>
          <label class="rz-field" data-price><span>Price (R$, 0 = free)</span><input class="rz-input" type="number" min="0" max="1000000000" name="price" value="${c.price ?? ''}"></label></div>
          ${limitedFields(!asset || c.limited === 'none' ? 'none' : c.limited === 'limited' ? 'limited' : 'limitedu', !asset)}
          ${timerField}
          ${asset ? '' : `<span class="rz-small rz-muted">${c.kind === 'bundle' ? 'Bundles' : 'Backgrounds'} can't be limited.</span>`}
          <div class="rz-error" role="alert" hidden></div>
          <div class="rz-form-actions"><button class="rz-btn rz-btn-primary">${again ? 'Copy again' : 'Copy'}</button></div></form>`);
        wire(f);
        if (again) { const b = h('<button type="button" class="rz-btn sm" style="margin-top:10px">Copy it again</button>'); b.onclick = () => b.replaceWith(f); act.append(b); } else act.append(f);
        f.onsubmit = async e => {
          e.preventDefault();
          const b = f.querySelector('.rz-btn-primary'), err = f.querySelector('.rz-error'); b.disabled = true; b.textContent = 'Copying…'; err.hidden = true;
          const r = await chosen(f).then(o => copy(c, { ...o, again }), e => ({ note: e.message }));
          if (r.state === 'copied') { unpick([c]); dialog.close(); api.toast(`Copied ${c.name}.`, 'success'); return; }
          err.textContent = r.note; err.hidden = false; b.disabled = false; b.textContent = again ? 'Copy again' : 'Copy';
        };
      }

      $('[data-copy-all]').onclick = () => {
        const cards = [...picked.values()];
        const body = h(`<form class="rz-stack">
          <div class="rz-grid cols-2"><label class="rz-field"><span>On Ryzon</span><select class="rz-input" name="sale">${options([['roblox', 'On sale at Roblox\'s price'], ['price', 'On sale at one price'], ['off', 'Off sale']], 'roblox')}</select></label>
          <label class="rz-field" data-price><span>Price (R$, 0 = free)</span><input class="rz-input" type="number" min="0" max="1000000000" name="price"></label></div>
          ${limitedFields('none')}
          <div class="rz-grid cols-2">${creatorField()}${timerField}</div>
          <span class="rz-small rz-muted">Items that are off sale on Roblox stay off sale unless you set one price. Bundles and backgrounds are never limited.</span>
          <div class="rz-error" role="alert" hidden></div><div data-results></div>
          <div class="rz-form-actions"><button class="rz-btn rz-btn-primary">Copy ${cards.length} item${cards.length === 1 ? '' : 's'}</button></div></form>`);
        wire(body); const dialog = api.modal('Copy selected', body, { wide: true });
        body.onsubmit = async e => {
          e.preventDefault();
          const b = body.querySelector('.rz-btn-primary'), err = body.querySelector('.rz-error'), rows = cards.map(c => ({ c, state: 'waiting', note: '' })); b.disabled = true; err.hidden = true;
          let o; try { o = await chosen(body); } catch (x) { err.textContent = x.message; err.hidden = false; b.disabled = false; return; }
          const draw = () => body.querySelector('[data-results]').replaceChildren(api.table([
            { key: 'name', label: 'Item', render: r => esc(r.c.name) },
            { key: 'state', label: 'Result', render: r => `<span class="rz-badge ${{ copied: 'green', exists: 'amber', failed: 'red' }[r.state] ?? ''}">${{ exists: 'already exists' }[r.state] ?? r.state}</span>` },
            { key: 'note', label: '', render: r => r.c.itemId ? `<a href="${link(r.c)}" target="_blank" rel="noopener">item ${r.c.itemId}</a>` : esc(r.note) }], rows));
          draw();
          for (const r of rows) { r.state = 'copying'; draw(); Object.assign(r, await copy(r.c, o)); if (r.state !== 'failed') unpick([r.c]); draw(); }
          const n = s => rows.filter(r => r.state === s).length;
          api.toast(`${n('copied')} copied, ${n('exists')} already there, ${n('failed')} failed.`, n('failed') ? 'warn' : 'success');
          b.replaceWith(h('<button type="button" class="rz-btn" data-done>Done</button>')); body.querySelector('[data-done]').onclick = dialog.close;
        };
      };

      search();
      return () => { alive = false; seen.disconnect(); };
    },
  });
})();
