

(function () {
  var root = document.getElementById('trades-app'); if (!root) return;
  var me = +root.getAttribute('data-me');
  var csrf = '';
  function api(method, url, body) {
    var o = { method: method, credentials: 'include', headers: { 'content-type': 'application/json', 'x-csrf-token': csrf } };
    if (body !== undefined) o.body = JSON.stringify(body);
    return fetch(url, o).then(function (r) {
      if (r.status === 403 && r.headers.get('x-csrf-token') && !o._retried) { csrf = r.headers.get('x-csrf-token'); o.headers['x-csrf-token'] = csrf; o._retried = 1; return fetch(url, o); }
      return r;
    }).then(function (r) { return r.text().then(function (t) { var j = t ? JSON.parse(t) : {}; if (!r.ok) throw j; return j; }); });
  }
  var esc = function (s) { return String(s == null ? '' : s).replace(/[&<>"']/g, function (c) { return '&#' + c.charCodeAt(0) + ';'; }); };
  var robux = '<span class="icon-robux-16x16"></span>';
  var fmt = function (n) { return (n || 0).toLocaleString('en-US'); };
  var date = function (s) { var d = new Date(s); return (d.getMonth() + 1) + '/' + d.getDate() + '/' + d.getFullYear(); };
  
  function thumbs(kind, ids) {
    if (!ids.length) return Promise.resolve({});
    var u = kind === 'user' ? '/_h/thumbnails/v1/users/avatar-headshot?size=150x150&format=Png&userIds=' : '/_h/thumbnails/v1/assets?size=150x150&format=Png&assetIds=';
    return api('GET', u + ids.join(',')).then(function (r) { var m = {}; (r.data || []).forEach(function (t) { m[t.targetId] = t.imageUrl; }); return m; }).catch(function () { return {}; });
  }
  var img = function (src) { return src ? '<img src="' + esc(src) + '" alt="">' : ''; };

  var path = location.pathname.replace(/\/+$/, '');
  var mNew = path.match(/^\/users\/(\d+)\/trade$/), mCounter = path.match(/^\/trades\/(\d+)\/counter$/);
  if (mNew || mCounter) return tradeWindow(mNew ? +mNew[1] : null, mCounter ? +mCounter[1] : null);

  
  var types = ['Inbound', 'Outbound', 'Completed', 'Inactive'];
  var state = { type: (new URLSearchParams(location.search).get('tab') || 'Inbound'), rows: [], sel: null };
  if (types.indexOf(state.type) < 0) state.type = 'Inbound';
  function shell() {
    root.className = '';
    root.innerHTML = '<div class="tr-left"><div class="tr-head"><h1>Trades</h1><select id="tr-type">' +
      types.map(function (t) { return '<option value="' + t + '"' + (t === state.type ? ' selected' : '') + '>' + t + '</option>'; }).join('') +
      '</select></div><a class="tr-how" href="https://en.help.roblox.com/hc/articles/203313570" target="_blank" rel="noopener">How do I trade?</a>' +
      (state.type === 'Inbound' ? '<div class="tr-filter"><span>Trade quality filter</span><select disabled><option>None</option></select></div>' : '') +
      '<div class="tr-list" id="tr-list"></div></div><div class="tr-right" id="tr-detail"></div>';
    document.getElementById('tr-type').onchange = function (e) { state.type = e.target.value; history.replaceState(null, '', '/trades?tab=' + state.type); load(); };
  }
  function load() {
    shell();
    api('GET', '/_h/trades/v1/trades/' + state.type + '?limit=25&sortOrder=Desc').then(function (r) {
      state.rows = r.data || [];
      var list = document.getElementById('tr-list');
      if (!state.rows.length) { list.style.borderTop = '0'; list.innerHTML = '<div class="tr-empty">You have no ' + state.type.toLowerCase() + ' trade requests.</div>'; return; }
      list.innerHTML = state.rows.map(function (t, i) {
        return '<div class="tr-row" data-i="' + i + '"><div class="tr-av" data-u="' + (t.user && t.user.id) + '"></div><div><div class="tr-name">' + esc(t.user && t.user.displayName) +
          '</div><div class="tr-st">' + esc(t.status) + '</div></div><div class="tr-date">' + date(t.created) + '</div></div>';
      }).join('');
      list.onclick = function (e) { var row = e.target.closest('.tr-row'); if (row) select(+row.getAttribute('data-i')); };
      thumbs('user', state.rows.map(function (t) { return t.user && t.user.id; }).filter(Boolean)).then(function (m) {
        list.querySelectorAll('.tr-av').forEach(function (a) { a.innerHTML = img(m[a.getAttribute('data-u')]); });
      });
      select(0);
    }).catch(function () { document.getElementById('tr-list').innerHTML = '<div class="tr-empty">Something went wrong. Please try again later.</div>'; });
  }
  function itemsHtml(items, m) {
    return '<div class="tr-items">' + items.map(function (it) {
      return '<div class="tr-card"><div class="tr-thumb">' + img(m[it.itemTarget.targetId]) + (it.serialNumber ? '<span class="tr-serial">#' + it.serialNumber + '</span>' : '') +
        '</div><div class="tr-iname">' + esc(it.itemName) + '</div><div class="tr-rap">' + robux + fmt(it.recentAveragePrice) + '</div></div>';
    }).join('') + '</div>';
  }
  var total = function (o) { return o.items.reduce(function (a, it) { return a + (it.recentAveragePrice || 0); }, 0); };
  function select(i) {
    state.sel = state.rows[i]; if (!state.sel) return;
    document.querySelectorAll('#tr-list .tr-row').forEach(function (r) { r.classList.toggle('sel', +r.getAttribute('data-i') === i); });
    var row = state.sel, box = document.getElementById('tr-detail');
    api('GET', '/_h/trades/v2/trades/' + row.id).then(function (d) {
      var mine = d.participantAOffer.user.id === me ? d.participantAOffer : d.participantBOffer;
      var theirs = mine === d.participantAOffer ? d.participantBOffer : d.participantAOffer;
      var open = d.status === 'Open', done = d.status === 'Completed';
      var give = open ? 'Items you will give' : done ? 'Items you gave' : 'Items you would have given';
      var get = open ? 'Items you will receive' : done ? 'Items you received' : 'Items you would have received';
      var ids = mine.items.concat(theirs.items).map(function (it) { return it.itemTarget.targetId; });
      thumbs('asset', ids).then(function (m) {
        var side = function (title, o) {
          return '<h3>' + title + '</h3>' + itemsHtml(o.items, m) + (o.robux ? '<div class="tr-total"><span>Robux Offered:</span><b>' + robux + fmt(o.robux) + '</b></div>' : '') +
            '<div class="tr-total"><span>Total Value:</span><b>' + robux + fmt(total(o) + (o.robux || 0)) + '</b></div>';
        };
        var inbound = open && d.participantBOffer.user.id === me;
        box.innerHTML = '<h2>Trade with ' + esc(theirs.user.displayName) + ' <span>@' + esc(theirs.user.name) + '</span></h2>' +
          (open ? '<div class="tr-exp">Expires on ' + date(row.expiration) + '</div>' : '<div class="tr-exp">&nbsp;</div>') +
          side(give, mine) + side(get, theirs) +
          (inbound ? '<div class="tr-btns"><button class="tr-btn em" data-a="accept">Accept</button><button class="tr-btn" data-a="counter">Counter</button><button class="tr-btn" data-a="decline">Decline</button></div>'
            : open ? '<div class="tr-btns"><button class="tr-btn" data-a="decline">Decline</button></div>' : '') + '<div class="tr-msg" id="tr-msg"></div>';
        box.querySelectorAll('[data-a]').forEach(function (b) { b.onclick = function () { act(b.getAttribute('data-a'), d.tradeId); }; });
      });
    });
  }
  function act(a, id) {
    var msg = document.getElementById('tr-msg');
    if (a === 'counter') { location.href = '/trades/' + id + '/counter'; return; }
    if (!confirm(a === 'accept' ? 'Are you sure you want to accept this trade?' : 'Are you sure you want to decline this trade?')) return;
    document.querySelectorAll('#tr-detail [data-a]').forEach(function (b) { b.disabled = true; });
    api('POST', '/_h/trades/v1/trades/' + id + '/' + a).then(function () {
      msg.textContent = a === 'accept' ? 'Successfully accepted. The trade is now being processed by our system.' : 'Successfully declined trade.';
      setTimeout(load, 1200);
    }).catch(function (e) { msg.textContent = (e && e.errors && e.errors[0] && e.errors[0].message) || 'An error occurred.'; });
  }
  load();

  
  function tradeWindow(partnerId, counterId) {
    root.className = 'win';
    var st = { partner: null, offer: [], request: [], inv: { mine: [], theirs: [] }, q: { mine: '', theirs: '' }, page: { mine: 0, theirs: 0 } };
    var PER = 10;
    var start = counterId ? api('GET', '/_h/trades/v2/trades/' + counterId).then(function (d) {
      var other = d.participantAOffer.user.id === me ? d.participantBOffer : d.participantAOffer;
      var mine = other === d.participantAOffer ? d.participantBOffer : d.participantAOffer;
      partnerId = other.user.id; st.partner = other.user;
      st.offer = mine.items.map(function (i) { return i.collectibleItemInstanceId; }); st.request = other.items.map(function (i) { return i.collectibleItemInstanceId; });
    }) : api('GET', '/_h/users/v1/users/' + partnerId).then(function (u) { st.partner = { id: u.id, name: u.name, displayName: u.displayName }; });
    start.then(function () { return Promise.all([inventory(me), inventory(partnerId)]); }).then(function (r) { st.inv.mine = r[0]; st.inv.theirs = r[1]; render(); })
      .catch(function () { root.innerHTML = '<div class="tr-empty">Something went wrong. Please try again later.</div>'; });
    function inventory(uid) {
      return api('GET', '/_h/trades/v2/users/' + uid + '/tradableItems?sortBy=CreationTime&sortOrder=Desc&limit=100').then(function (r) {
        var out = []; (r.items || []).forEach(function (g) { (g.instances || []).forEach(function (x) { out.push(x); }); }); return out;
      }).then(function (list) { return thumbs('asset', list.map(function (x) { return x.itemTarget.targetId; })).then(function (m) { list.forEach(function (x) { x.img = m[x.itemTarget.targetId]; }); return list; }); });
    }
    function grid(key, title, empty) {
      var all = st.inv[key].filter(function (x) { return !st.q[key] || x.itemName.toLowerCase().indexOf(st.q[key].toLowerCase()) >= 0; });
      var pages = Math.max(1, Math.ceil(all.length / PER)); st.page[key] = Math.min(st.page[key], pages - 1);
      var chosen = key === 'mine' ? st.offer : st.request;
      return '<div class="tw-inv"><h3><span>' + title + '</span><input type="text" placeholder="Search" data-q="' + key + '" value="' + esc(st.q[key]) + '"></h3>' +
        (all.length ? '<div class="tw-grid">' + all.slice(st.page[key] * PER, st.page[key] * PER + PER).map(function (x) {
          var on = chosen.indexOf(x.collectibleItemInstanceId) >= 0;
          return '<div class="tr-card tw-card' + (on ? ' on' : '') + '" data-k="' + key + '" data-id="' + x.collectibleItemInstanceId + '"><div class="tr-thumb">' + img(x.img) +
            (x.serialNumber ? '<span class="tr-serial">#' + x.serialNumber + '</span>' : '') + (on ? '<span class="tw-check">&#10003;</span>' : '') +
            '</div><div class="tr-iname">' + esc(x.itemName) + '</div><div class="tr-rap">' + robux + fmt(x.recentAveragePrice) + '</div></div>';
        }).join('') + '</div>' : '<div class="tr-empty">' + empty + '</div>') +
        '<div class="tw-pager"><a href="#" data-p="' + key + ':-1">&lsaquo;</a><span>Page ' + (st.page[key] + 1) + '</span><a href="#" data-p="' + key + ':1">&rsaquo;</a></div></div>';
    }
    function sideBox(title, key, ids) {
      var inv = st.inv[key], picked = ids.map(function (id) { return inv.filter(function (x) { return x.collectibleItemInstanceId === id; })[0]; }).filter(Boolean);
      var slots = ''; for (var i = 0; i < 4; i++) { var x = picked[i]; slots += '<div class="tw-slot">' + (x ? img(x.img) + '<div><div>' + esc(x.itemName) + '</div><div class="tr-rap">' + robux + fmt(x.recentAveragePrice) + '</div></div>' : '') + '</div>'; }
      var value = picked.reduce(function (a, x) { return a + (x.recentAveragePrice || 0); }, 0);
      return '<h3>' + title + '</h3>' + slots + '<div class="tw-robux">' + robux + '<input type="number" min="0" placeholder="Plus Robux amount" data-r="' + key + '" value="' + (st['robux_' + key] || '') + '"></div>' +
        '<div class="tr-total"><span>Total Value:</span><b>' + robux + fmt(value) + '</b></div>';
    }
    function render() {
      var name = st.partner.displayName || st.partner.name;
      root.innerHTML = '<div>' + grid('mine', 'Your Inventory', 'You have no items in this category.') + grid('theirs', esc(name) + '\'s Inventory', 'This user has no items in this category.') +
        '<a href="/trades" class="tr-how">Back to Trades List</a></div><div class="tw-side">' + sideBox('Your Offer', 'mine', st.offer) + sideBox('Your Request', 'theirs', st.request) +
        '<button class="tr-btn em" id="tw-send" style="width:100%">Make Offer</button><div class="tr-msg" id="tr-msg"></div></div>';
      root.querySelectorAll('.tw-card').forEach(function (c) {
        c.onclick = function () {
          var list = c.getAttribute('data-k') === 'mine' ? st.offer : st.request, id = c.getAttribute('data-id'), i = list.indexOf(id);
          if (i >= 0) list.splice(i, 1); else if (list.length < 4) list.push(id); render();
        };
      });
      root.querySelectorAll('[data-q]').forEach(function (s) { s.onchange = function () { st.q[s.getAttribute('data-q')] = s.value; st.page[s.getAttribute('data-q')] = 0; render(); }; });
      root.querySelectorAll('[data-r]').forEach(function (s) { s.onchange = function () { st['robux_' + s.getAttribute('data-r')] = Math.max(0, parseInt(s.value) || 0); render(); }; });
      root.querySelectorAll('[data-p]').forEach(function (a) { a.onclick = function (e) { e.preventDefault(); var p = a.getAttribute('data-p').split(':'); st.page[p[0]] = Math.max(0, st.page[p[0]] + +p[1]); render(); }; });
      document.getElementById('tw-send').onclick = send;
    }
    function send() {
      var msg = document.getElementById('tr-msg');
      if (!st.offer.length || !st.request.length) { msg.textContent = 'Both sides of the trade must have at least one item.'; return; }
      if (!confirm('Are you sure you want to send a trade request?')) return;
      var body = { senderOffer: { userId: me, robux: st.robux_mine || 0, collectibleItemInstanceIds: st.offer }, recipientOffer: { userId: partnerId, robux: st.robux_theirs || 0, collectibleItemInstanceIds: st.request } };
      api('POST', counterId ? '/_h/trades/v2/trades/' + counterId + '/counter' : '/_h/trades/v2/trades/send', body)
        .then(function () { msg.textContent = counterId ? 'Successfully countered trade.' : 'Trade sent!'; setTimeout(function () { location.href = '/trades?tab=Outbound'; }, 1000); })
        .catch(function (e) { msg.textContent = (e && e.errors && e.errors[0] && e.errors[0].message) || 'An error occurred.'; });
    }
  }
})();
