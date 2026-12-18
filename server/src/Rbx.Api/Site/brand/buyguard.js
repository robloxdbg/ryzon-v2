// Buying needs two real clicks (Buy, then Buy in the dialog). The server only accepts a purchase that carries a one-time
// ticket (Site/BuyGuard.cs). This opens the ticket at the first Buy click and adds it to
// the purchase request. Loaded first in <head>, before the page's own code can send anything.
(function () {
  if (window.RzBuyGuard) return; window.RzBuyGuard = true;
  var BUY = /\/purchases\/products\/([^/?]+)|\/marketplace-sales\/v1\/item\/([^/?]+)\/purchase-(?:item|resale)|\/avatar-marketplace-orders(?:[?]|$)/;
  var FIRST = '.PurchaseButton,.reseller-purchase-button,.shopping-cart-buy-button,[data-buy]';
  var clicks = 0, current = null;

  document.addEventListener('click', function (e) {
    if (!e.isTrusted || !e.target.closest) return;
    var b = e.target.closest('button,a,[role=button]'); if (!b) return;
    clicks++;
    var page = /^\/(?:catalog|bundles)\/(\d+)/.exec(location.pathname);
    if (page && b.matches(FIRST)) prepare([page[1]]);
  }, true);
  var confirm0 = window.confirm;   // the 2021 theme confirms with the browser's own dialog
  window.confirm = function () { var ok = confirm0.apply(window, arguments); if (ok) clicks++; return ok; };

  function toast(text) {
    var d = document.createElement('div'); d.setAttribute('role', 'alert'); d.textContent = text;
    d.style.cssText = 'position:fixed;left:50%;bottom:32px;transform:translateX(-50%);z-index:2147483647;max-width:min(420px,calc(100vw - 32px));padding:12px 18px;border-radius:10px;background:#232527;color:#fff;font:600 15px/20px "Builder Sans",Arial,sans-serif;box-shadow:0 8px 28px rgba(0,0,0,.45)';
    document.body.appendChild(d); setTimeout(function () { d.remove(); }, 6000);
  }
  // -> Promise<ticket|null>. Kept until a purchase uses it, so the wait runs while the dialog is being read.
  function prepare(ids) {
    var key = ids.join(), now = Date.now();
    if (current && current.key === key && now - current.at < 150000) return current.ready;
    var mine = current = { key: key, at: now };
    var token = (document.querySelector('meta[name="csrf-token"]') || {}).dataset, csrf = token && token.token || '';
    var ask = function (c) { return window.fetch('/v1/buy/ticket', { method: 'POST', credentials: 'same-origin', headers: { 'content-type': 'application/json', 'x-csrf-token': c }, body: JSON.stringify({ items: ids }) }); };
    return mine.ready = ask(csrf).then(function (r) { var c = r.headers.get('x-csrf-token'); return r.status === 403 && c ? ask(c) : r; })
      .then(function (r) { if (!r.ok) throw 0; return r.json(); })
      .then(function (t) {
        if (!t.needed) return null;
        return new Promise(function (ok) { setTimeout(ok, t.minMs + 50, t.ticket); });
      }).catch(function () { if (current === mine) current = null; return null; });
  }
  // The purchase's item ids, from its address or (cart) its body.
  function itemsOf(url, body) {
    var m = BUY.exec(url); if (!m) return null;
    if (m[1] || m[2]) {
      var page = /^\/(?:catalog|bundles)\/(\d+)/.exec(location.pathname), id = m[1] || m[2], hex = id.replace(/-/g, '');
      var n = /^[0-9a-f]{32}$/i.test(hex) ? String(parseInt(hex.slice(20), 16)) : id;
      return [page && page[1] === n ? page[1] : id];
    }
    try {
      var ids = []; JSON.parse(body).fulfillmentGroups.forEach(function (g) { (g.lineItems || []).forEach(function (l) { ids.push(String(l.virtualEconomyProductId || l.collectibleProductId)); }); });
      return ids;
    } catch (e) { return []; }
  }
  function pass(ids) { return clicks >= 2 && ids.length ? prepare(ids) : Promise.resolve(null); }
  function finished(status, csrfRetry, text) {
    if (csrfRetry) return;   // the page repeats this request with the right token: the ticket is still unused
    current = null; clicks = 0;
    if (status >= 400) { var m; try { m = JSON.parse(text).errors[0].message; } catch (e) {} toast(m || 'The purchase did not go through. Please try again.'); }
  }

  var fetch0 = window.fetch;
  window.fetch = function (input, init) {
    var req = typeof Request !== 'undefined' && input instanceof Request, url = req ? input.url : String(input);
    var ids = itemsOf(url, init && init.body); if (!ids) return fetch0.apply(this, arguments);
    return pass(ids).then(function (t) {
      init = Object.assign({}, init); var h = new Headers(init.headers || (req ? input.headers : {}));
      if (t) h.set('X-Buy-Ticket', t);
      init.headers = h;
      return fetch0.call(window, input, init);
    }).then(function (r) { r.clone().text().then(function (x) { finished(r.status, r.status === 403 && r.headers.get('x-csrf-token'), x); }); return r; });
  };
  var X = XMLHttpRequest.prototype, open0 = X.open, send0 = X.send;
  X.open = function (m, u, async) { this.__rzBuy = async === false ? null : String(u); return open0.apply(this, arguments); };
  X.send = function (body) {
    var x = this, ids = x.__rzBuy && itemsOf(x.__rzBuy, body); if (!ids) return send0.apply(x, arguments);
    x.addEventListener('load', function () { var t = ''; try { t = x.responseType && x.responseType !== 'text' ? JSON.stringify(x.response) : x.responseText; } catch (e) {} finished(x.status, x.status === 403 && x.getResponseHeader('x-csrf-token'), t); });
    pass(ids).then(function (t) {
      if (x.readyState !== 1) return;   // aborted meanwhile
      if (t) x.setRequestHeader('X-Buy-Ticket', t);
      send0.call(x, body);
    });
  };
})();
