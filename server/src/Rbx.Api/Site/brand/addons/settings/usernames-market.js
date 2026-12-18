// Settings › Account info › Username Market (Site/Usernames/UsernameMarket.cs), under Owned Usernames: sell a username you
// own for Robux, buy listed ones, and trade usernames (plus Robux) with other players, active names included.
// Same Foundation markup and API helper as usernames-owned.js. Anything that changes who owns what reloads the page,
// so Owned Usernames and the header show the new names.
(() => {
  let csrf = (document.querySelector('meta[name="csrf-token"]') || {}).dataset?.token || '';
  async function api(path, body) {
    for (let attempt = 0; attempt < 2; attempt++) {
      const r = await fetch(path, body === undefined ? { credentials: 'include' } :
        { method: 'POST', credentials: 'include', headers: { 'content-type': 'application/json', 'x-csrf-token': csrf }, body: JSON.stringify(body) });
      if (r.status === 403 && r.headers.get('x-csrf-token') && attempt === 0) { csrf = r.headers.get('x-csrf-token'); continue; }
      const j = await r.json().catch(() => ({}));
      if (!r.ok) throw new Error(j.errors?.[0]?.message || 'Something went wrong. Try again.');
      return j;
    }
  }
  const esc = s => String(s ?? '').replace(/[&<>"']/g, c => '&#' + c.charCodeAt(0) + ';');
  const fmt = n => Number(n).toLocaleString('en-US');
  const robux = n => '<span class="rz-um-robux"><span class="icon-robux-16x16" aria-hidden="true"></span>' + fmt(n) + '</span>';
  const STATE = '<div aria-hidden="true" class="absolute inset-[0] transition-colors group-hover/interactable:bg-[var(--color-state-hover)] group-active/interactable:bg-[var(--color-state-press)]"></div>';
  const BTN = 'foundation-web-button relative clip group/interactable flex items-center justify-center stroke-standard radius-medium height-1000 padding-x-medium text-label-medium bg-shift-300 content-action-utility stroke-none cursor-pointer';
  const PRIMARY = 'foundation-web-button relative clip group/interactable flex items-center justify-center stroke-standard radius-medium height-1000 padding-x-medium text-label-medium bg-action-emphasis content-action-emphasis stroke-none cursor-pointer';
  const INPUT = 'foundation-web-input bg-none stroke-standard radius-medium height-1000 padding-x-medium text-body-medium stroke-contrast-alpha content-default';
  const button = (cls, label, attrs) => '<button type="button" class="' + cls + '" ' + (attrs || '') + '>' + STATE + esc(label) + '</button>';

  function mount(el) {
    let mine = null, market = [], trades = { incoming: [], outgoing: [], history: [] }, query = '', busy = false, note = null;

    async function load() {
      [mine, market, trades] = await Promise.all([
        api('/_h/ryzon/usernames'),
        api('/_h/ryzon/usernames/market?q=' + encodeURIComponent(query)).then(r => r.listings),
        api('/_h/ryzon/usernames/trades'),
      ]);
      render();
    }
    async function run(fn, okText, reload) {
      if (busy) return; busy = true; note = null;
      try {
        await fn();
        if (reload) { location.reload(); return; }
        note = { ok: true, text: okText };
        await load();
      } catch (e) { note = { ok: false, text: e.message }; render(); }
      finally { busy = false; }
    }

    function render() {
      const sellable = mine.owned.filter(o => !o.active);
      const giveOptions = '<option value="">No username</option>' + mine.owned.map(o => '<option value="' + esc(o.username) + '">' + esc(o.username) + (o.active ? ' (active)' : '') + '</option>').join('');
      const tradeRow = (t, incoming) => '<div class="rz-um-row">' +
        '<div class="text-body-medium content-default">' + (incoming
          ? '<b class="content-emphasis">' + esc(t.fromName) + '</b> wants <b class="content-emphasis">' + esc(t.want) + '</b> for '
          : 'You offered <b class="content-emphasis">' + esc(t.toName) + '</b> ') +
        [t.give ? '<b class="content-emphasis">' + esc(t.give) + '</b>' : '', t.robux ? robux(t.robux) : ''].filter(Boolean).join(' + ') +
        (incoming ? '' : ' for <b class="content-emphasis">' + esc(t.want) + '</b>') + '</div>' +
        '<div class="rz-um-actions">' + (incoming
          ? button(PRIMARY, 'Accept', 'data-accept="' + t.id + '"') + button(BTN, 'Decline', 'data-decline="' + t.id + '"')
          : button(BTN, 'Cancel', 'data-decline="' + t.id + '"')) + '</div></div>';

      el.innerHTML =
        // Selling
        '<h3 class="text-title-medium content-emphasis margin-none">Sell a username</h3>' +
        (sellable.length
          ? sellable.map(o => '<div class="rz-um-row"><span class="text-body-medium content-emphasis">' + esc(o.username) +
              (o.source !== 'claim' ? ' <span class="text-body-small content-muted">(' + esc(o.source === 'purchase' ? 'bought' : 'traded') + ')</span>' : '') + '</span>' +
              '<div class="rz-um-actions">' + (o.listedPrice != null
                ? '<span class="text-body-small content-default">Listed for ' + robux(o.listedPrice) + '</span>' + button(BTN, 'Unlist', 'data-unlist="' + esc(o.username) + '"')
                : '<input type="number" min="1" step="1" placeholder="Price" aria-label="Price for ' + esc(o.username) + '" class="' + INPUT + ' rz-um-price" data-for="' + esc(o.username) + '">' +
                  button(BTN, 'List', 'data-sell="' + esc(o.username) + '"')) + '</div></div>').join('')
          : '<p class="text-body-small content-muted margin-none">Only usernames you aren\'t using can be listed. Switch to another name first, or offer your active name in a trade.</p>') +

        // Buying
        '<h3 class="text-title-medium content-emphasis margin-none rz-um-h">Buy a username</h3>' +
        '<div class="rz-um-search"><input type="text" maxlength="20" placeholder="Search usernames for sale" aria-label="Search usernames for sale" class="' + INPUT + '" value="' + esc(query) + '">' + button(BTN, 'Search', 'data-search') + '</div>' +
        (market.length
          ? market.map(l => '<div class="rz-um-row"><span class="text-body-medium content-emphasis">' + esc(l.username) +
              ' <span class="text-body-small content-muted">from ' + esc(l.sellerName) + '</span></span><div class="rz-um-actions">' + robux(l.price) +
              (l.sellerId === mine.userId ? '<span class="text-body-small content-muted">Your listing</span>'
                : button(PRIMARY, 'Buy', 'data-buy="' + esc(l.username) + '" data-price="' + l.price + '"')) + '</div></div>').join('')
          : '<p class="text-body-small content-muted margin-none">' + (query ? 'No usernames for sale match "' + esc(query) + '".' : 'No usernames are for sale right now.') + '</p>') +

        // Trading
        '<h3 class="text-title-medium content-emphasis margin-none rz-um-h">Trade usernames</h3>' +
        '<p class="text-body-small content-muted margin-none">Offer one of your usernames, Robux or both for a username someone else owns, even the one they use. If you give away the name you\'re using, you switch to the one you get. The other player receives 70% of any Robux you add.</p>' +
        '<div class="rz-um-offer">' +
          '<input type="text" maxlength="20" placeholder="Username you want" aria-label="Username you want" class="' + INPUT + ' rz-um-want">' +
          '<select aria-label="Username you give" class="' + INPUT + ' rz-um-give">' + giveOptions + '</select>' +
          '<input type="number" min="0" step="1" placeholder="Robux" aria-label="Robux you add" class="' + INPUT + ' rz-um-robux-in">' +
          button(PRIMARY, 'Send offer', 'data-offer') + '</div>' +
        (trades.incoming.length ? '<p class="text-label-medium content-emphasis margin-none">Offers for you</p>' + trades.incoming.map(t => tradeRow(t, true)).join('') : '') +
        (trades.outgoing.length ? '<p class="text-label-medium content-emphasis margin-none">Your offers</p>' + trades.outgoing.map(t => tradeRow(t, false)).join('') : '') +
        (note ? '<p class="text-body-small margin-none ' + (note.ok ? 'rz-um-ok' : 'rz-um-error') + '" role="alert">' + esc(note.text) + '</p>' : '');
      wire();
    }

    function wire() {
      el.onclick = e => {
        const b = e.target.closest('button'); if (!b) return;
        const d = b.dataset;
        if (d.sell !== undefined) {
          const price = parseInt(el.querySelector('.rz-um-price[data-for="' + CSS.escape(d.sell) + '"]').value, 10);
          if (!(price >= 1)) { note = { ok: false, text: 'Enter a price in Robux.' }; render(); return; }
          run(() => api('/_h/ryzon/usernames/sell', { username: d.sell, price }), '"' + d.sell + '" is listed for ' + fmt(price) + ' Robux.');
        } else if (d.unlist !== undefined) run(() => api('/_h/ryzon/usernames/unlist', { username: d.unlist }), '"' + d.unlist + '" is no longer for sale.');
        else if (d.search !== undefined) { query = el.querySelector('.rz-um-search input').value.trim(); run(async () => {}, ''); }
        else if (d.buy !== undefined) {
          if (!confirm('Buy "' + d.buy + '" for ' + fmt(d.price) + ' Robux? It becomes yours to use or trade.')) return;
          run(() => api('/_h/ryzon/usernames/buy', { username: d.buy, expectedPrice: +d.price }), '', true);
        } else if (d.offer !== undefined) {
          const want = el.querySelector('.rz-um-want').value.trim(), give = el.querySelector('.rz-um-give').value, rb = parseInt(el.querySelector('.rz-um-robux-in').value || '0', 10) || 0;
          if (!want) { note = { ok: false, text: 'Enter the username you want.' }; render(); return; }
          run(() => api('/_h/ryzon/usernames/trades', { want, give: give || null, robux: rb }), 'Offer sent to the owner of "' + want + '".');
        } else if (d.accept !== undefined) {
          if (!confirm('Accept this trade? The usernames change hands right away.')) return;
          run(() => api('/_h/ryzon/usernames/trades/' + d.accept + '/accept', {}), '', true);
        } else if (d.decline !== undefined) run(() => api('/_h/ryzon/usernames/trades/' + d.decline + '/decline', {}), 'Offer closed.');
      };
      const search = el.querySelector('.rz-um-search input');
      if (search) search.onkeydown = e => { if (e.key === 'Enter') { query = search.value.trim(); run(async () => {}, ''); } };
    }

    el.innerHTML = '<p class="text-body-small content-muted margin-none">Loading…</p>';
    load().catch(() => { el.innerHTML = '<p class="text-body-small rz-um-error margin-none">Couldn\'t load the username market. Refresh to try again.</p>'; });
  }

  (window.rzSettings = window.rzSettings || []).push({ key: 'username-market', tab: 'info', slot: 'after-discord', order: 11, title: 'Username Market', description: 'Sell usernames you own, buy listed ones, and trade usernames with other players.', mount });
})();
