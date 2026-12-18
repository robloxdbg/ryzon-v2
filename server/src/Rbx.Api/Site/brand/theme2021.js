// The 2021 theme's pages that have no archived original (they were only shown signed in): home, avatar, inventory,
// item, messages, trade, groups and settings, drawn inside the 2021 header, side menu and stylesheets and filled from
// the site's own API.
(function () {
  'use strict';
  var root = document.getElementById('rz-page');
  if (!root) return;
  var page = root.dataset.page, id = +root.dataset.id || 0, me = { id: +root.dataset.me, name: root.dataset.name }, csrf = '';

  var E = function (s) { return String(s == null ? '' : s).replace(/[&<>"']/g, function (c) { return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]; }); };
  var slug = function (s) { return String(s || 'item').replace(/[^A-Za-z0-9]+/g, '-').replace(/^-|-$/g, '') || 'item'; };
  var n = function (v) { return Number(v || 0).toLocaleString('en-US'); };
  var day = function (s) { return s ? new Date(s).toLocaleDateString('en-US', { month: 'short', day: 'numeric', year: 'numeric' }) : ''; };
  var robux = function (p) { return p ? '<span class="icon-robux-16x16"></span> <span class="text-robux">' + n(p) + '</span>' : '<span class="text-robux">Free</span>'; };
  var BLANK = '/thumbs/default/game-icon.png';

  async function call(url, body, method) {
    var opts = { credentials: 'include', headers: {} };
    if (body !== undefined || method) {
      opts.method = method || 'POST';
      opts.headers['content-type'] = 'application/json';
      opts.headers['x-csrf-token'] = csrf;
      if (body !== undefined) opts.body = JSON.stringify(body);
    }
    var r = await fetch(url, opts);
    if (r.status === 403 && r.headers.get('x-csrf-token') && opts.method) {
      csrf = opts.headers['x-csrf-token'] = r.headers.get('x-csrf-token');
      r = await fetch(url, opts);
    }
    var data = await r.json().catch(function () { return {}; });
    if (!r.ok) throw new Error((data.errors && data.errors[0] && (data.errors[0].message || data.errors[0].userFacingMessage)) || 'Something went wrong (' + r.status + ').');
    return data;
  }
  var get = function (url, fallback) { return call(url).catch(function () { return fallback === undefined ? { data: [] } : fallback; }); };

  // Pictures are asked for after the markup is on the page: <img data-thumb="kind:id">.
  var THUMBS = {
    head: '/_h/thumbnails/v1/users/avatar-headshot?size=150x150&userIds=', body: '/_h/thumbnails/v1/users/avatar?size=420x420&userIds=',
    asset: '/_h/thumbnails/v1/assets?size=150x150&assetIds=', outfit: '/_h/thumbnails/v1/users/outfits?size=150x150&userOutfitIds=', game: '/_h/thumbnails/v1/games/icons?size=150x150&universeIds=', group: '/_h/thumbnails/v1/groups/icons?size=150x150&groupIds='
  };
  async function pictures() {
    var want = {};
    root.querySelectorAll('img[data-thumb]').forEach(function (img) { var p = img.dataset.thumb.split(':'); (want[p[0]] = want[p[0]] || {})[p[1]] = 1; });
    await Promise.all(Object.keys(want).map(async function (kind) {
      var ids = Object.keys(want[kind]).slice(0, 100);
      var r = await get(THUMBS[kind] + ids.join(','));
      (r.data || []).forEach(function (t) {
        if (t.imageUrl) root.querySelectorAll('img[data-thumb="' + kind + ':' + t.targetId + '"]').forEach(function (img) { img.src = t.imageUrl; });
      });
    }));
  }
  var img = function (kind, target, alt) { return '<img src="' + BLANK + '" data-thumb="' + kind + ':' + target + '" alt="' + E(alt) + '">'; };

  function draw(html) { root.innerHTML = html; pictures(); }
  var title = function (t, extra) { return '<div class="rz-title"><h1>' + t + '</h1><div>' + (extra || '') + '</div></div>'; };
  var tabs = function (list, on) {
    return '<div class="rbx-tabs-horizontal"><ul class="nav nav-tabs">' + list.map(function (t) {
      return '<li class="rbx-tab' + (t[0] === on ? ' active' : '') + '" style="width:' + 100 / list.length + '%"><a class="rbx-tab-heading" href="#" data-tab="' + t[0] + '"><span class="text-lead">' + t[1] + '</span></a></li>';
    }).join('') + '</ul></div>';
  };
  var menu = function (list, on) { return '<ul class="rz-menu">' + list.map(function (c) { return '<li class="' + (c[0] === on ? 'on' : '') + '"><a href="#" data-menu="' + c[0] + '">' + c[1] + '</a></li>'; }).join('') + '</ul>'; };
  var empty = function (t) { return '<div class="section-content-off">' + t + '</div>'; };
  var button = function (label, cls, attrs) { return '<button type="button" class="' + (cls || 'btn-control-md') + '" ' + (attrs || '') + '>' + label + '</button>'; };
  var say = function (text) {
    var t = document.createElement('div'); t.className = 'rz-toast'; t.textContent = text; document.body.appendChild(t);
    setTimeout(function () { t.remove(); }, 3500);
  };
  var act = async function (work, done) { try { await work(); if (done) say(done); return true; } catch (e) { say(e.message); return false; } };
  root.addEventListener('click', function (e) { var a = e.target.closest('a[href="#"]'); if (a) e.preventDefault(); });
  var on = function (selector, fn) { root.addEventListener('click', function (e) { var t = e.target.closest(selector); if (t) { e.preventDefault(); fn(t); } }); };

  // ---- home ----
  var gameCard = function (g) {
    var up = g.totalUpVotes || 0, down = g.totalDownVotes || 0, pct = up + down ? Math.round(100 * up / (up + down)) + '%' : '--';
    var uid = g.universeId || g.id, place = g.placeId || g.rootPlaceId || (g.rootPlace && g.rootPlace.id);
    return '<li class="rz-game"><a href="/games/' + place + '/' + slug(g.name) + '">' + img('game', uid, g.name) + '<span class="rz-game-name">' + E(g.name) + '</span>' +
      '<span class="rz-game-info"><i class="rz-i-up"></i>' + pct + '<i class="rz-i-people"></i>' + n(g.playerCount != null ? g.playerCount : g.playing) + '</span></a></li>';
  };
  var row = function (name, list, more) {
    if (!list.length) return '';
    return '<div class="rz-head"><h3>' + name + '</h3><a href="' + (more || '/games') + '">See All <b>&rarr;</b></a></div><div class="rz-track"><button type="button" data-scroll="-1">&#8249;</button><ul class="rz-row">' +
      list.map(gameCard).join('') + '</ul><button type="button" data-scroll="1">&#8250;</button></div>';
  };
  var person = function (u, state) {
    return '<li><a href="/users/' + u.id + '/profile"><span class="rz-pic">' + img('head', u.id, u.name) + '</span>' + (state ? '<i class="rz-state ' + state + '"></i>' : '') + '<span class="rz-pname">' + E(u.displayName || u.name) + '</span></a></li>';
  };
  on('[data-scroll]', function (t) { t.parentNode.querySelector('ul').scrollBy({ left: t.dataset.scroll * 500, behavior: 'smooth' }); });

  async function home() {
    var r = await Promise.all([get('/_h/friends/v1/users/' + me.id + '/friends'), get('/_h/games/v1/games/list?sortToken=popular', { games: [] }),
      get('/_h/games/v2/users/' + me.id + '/favorite/games?limit=10'), get('/_h/games/v1/games/list?sortToken=updated', { games: [] }), get('/_h/games/v1/games/list?sortToken=rated', { games: [] })]);
    var friends = r[0].data || [], online = {};
    if (friends.length) {
      var p = await call('/_h/presence/v1/presence/users', { userIds: friends.slice(0, 40).map(function (f) { return f.id; }) }).catch(function () { return {}; });
      (p.userPresences || []).forEach(function (x) { online[x.userId] = x.userPresenceType === 2 ? 'ingame' : x.userPresenceType ? 'online' : ''; });
    }
    draw('<div class="rz-hello"><a class="rz-bighead" href="/users/' + me.id + '/profile">' + img('head', me.id, me.name) + '</a><h1>' + E(me.name) + '</h1></div>' +
      '<div class="rz-head"><h3>Friends (' + friends.length + ')</h3><a href="/users/friends">See All <b>&rarr;</b></a></div>' +
      (friends.length ? '<ul class="rz-faces">' + friends.slice(0, 18).map(function (f) { return person(f, online[f.id]); }).join('') + '</ul>' : empty('No friends yet.')) +
      row('Continue', (r[3].games || []).slice(0, 14)) + row('Favorites', (r[2].data || []).slice(0, 14), '/users/' + me.id + '/inventory') +
      row('Recommended For You', (r[4].games || []).slice(0, 14)) + row('Popular', (r[1].games || []).slice(0, 14)));
  }

  // ---- avatar editor ----
  var CATS = [
    ['recent', 'Recent', [['all', 'All', null]]],
    ['costumes', 'Costumes', [['mine', 'My Costumes', 'outfits']]],
    ['clothing', 'Clothing', [['shirts', 'Shirts', [11]], ['pants', 'Pants', [12]], ['tshirts', 'T-Shirts', [2]]]],
    ['accessories', 'Accessories', [['hat', 'Head', [8]], ['hair', 'Hair', [41]], ['face', 'Face', [42]], ['neck', 'Neck', [43]], ['shoulder', 'Shoulder', [44]], ['front', 'Front', [45]], ['back', 'Back', [46]], ['waist', 'Waist', [47]], ['gear', 'Gear', [19]]]],
    ['body', 'Body', [['skin', 'Skin Tone', 'skin'], ['heads', 'Heads', [17]], ['faces', 'Faces', [18]], ['torsos', 'Torsos', [27]], ['rarms', 'Right Arms', [28]], ['larms', 'Left Arms', [29]], ['llegs', 'Left Legs', [30]], ['rlegs', 'Right Legs', [31]]]],
    ['animations', 'Animations', [['idle', 'Idle', [51]], ['walk', 'Walk', [55]], ['run', 'Run', [53]], ['jump', 'Jump', [52]], ['fall', 'Fall', [50]], ['climb', 'Climb', [48]], ['swim', 'Swim', [54]], ['emotes', 'Emotes', [61]]]]
  ];
  var SKIN = [[1, '#f2f3f3'], [1001, '#f8f8f8'], [208, '#e5e4df'], [125, '#eab892'], [18, '#cc8e69'], [38, '#a05f35'], [217, '#7c5c46'], [192, '#694028'], [226, '#fdea8d'], [24, '#f5cd30'], [106, '#da8541'], [101, '#da867a'], [9, '#e8bac8'], [23, '#0d69ac'], [102, '#6e99ca'], [37, '#4b974b'], [199, '#635f62'], [194, '#a3a2a5']];
  async function avatar() {
    var cat = 'recent', sub = 'all', inventory = [], look = {}, outfits = [], open = '';
    async function load() {
      var r = await Promise.all([get('/_h/avatar/v1/avatar-inventory?sortOption=recentAdded&pageLimit=200', { avatarInventoryItems: [] }), get('/_h/avatar/v1/users/' + me.id + '/avatar', { assets: [] }),
        get('/_h/avatar/v1/users/' + me.id + '/outfits?itemsPerPage=50&page=1')]);
      inventory = r[0].avatarInventoryItems || []; look = r[1]; outfits = r[2].data || [];
    }
    function show() {
      var group = CATS.filter(function (c) { return c[0] === cat; })[0], part = group[2].filter(function (x) { return x[0] === sub; })[0] || group[2][0];
      var worn = {}; (look.assets || []).forEach(function (a) { worn[a.id] = 1; });
      var body, types = part[2];
      if (types === 'skin') {
        body = '<div class="rz-skin">' + SKIN.map(function (c) { return '<button type="button" style="background:' + c[1] + '" data-skin="' + c[0] + '" class="' + (look.bodyColors && look.bodyColors.torsoColorId === c[0] ? 'on' : '') + '"></button>'; }).join('') + '</div>';
      } else if (types === 'outfits') {
        body = '<div class="rz-newoutfit">' + button('Create New Costume', 'btn-control-md', 'data-newoutfit') + '</div>' + (outfits.length ? '<ul class="rz-grid">' + outfits.map(function (o) {
          return '<li class="rz-item" data-outfit="' + o.id + '">' + img('outfit', o.id, o.name) + '<span>' + E(o.name) + '</span></li>';
        }).join('') + '</ul>' : empty('You don\'t have any costumes.'));
      } else {
        var list = inventory.filter(function (i) { var c = i.itemCategory || {}; return !types || (c.itemType === 1 && types.indexOf(c.itemSubType) >= 0); });
        body = list.length ? '<ul class="rz-grid">' + list.map(function (i) {
          return '<li class="rz-item' + (worn[i.itemId] ? ' selected' : '') + '" data-wear="' + i.itemId + '">' + img('asset', i.itemId, i.itemName) + '<i class="rz-check"></i><span>' + E(i.itemName) + '</span></li>';
        }).join('') + '</ul>' : empty('You don\'t have any items in this category.');
      }
      var scale = Math.round(((look.scales && look.scales.bodyType) || 0) * 100);
      draw('<div class="rz-title rz-editor-title"><h1>Avatar Editor</h1><div><span>Explore the avatar shop to find more clothes!</span><a class="btn-control-md" href="/catalog">Get More</a></div></div>' +
        '<div class="rz-editor"><div class="rz-editor-side"><div class="rz-preview">' + img('body', me.id, me.name) +
        '<div class="rz-rig">' + ['R6', 'R15'].map(function (t) { return button(t, look.playerAvatarType === t ? 'on' : '', 'data-rig="' + t + '"'); }).join('') + '</div></div>' +
        '<div class="rz-scale"><label>Body Type <em>' + scale + '%</em></label><input type="range" min="0" max="100" value="' + scale + '" data-bodytype ' + (look.playerAvatarType === 'R6' ? 'disabled' : '') + '></div>' +
        '<p class="rz-redraw">Avatar isn\'t loading correctly?<br><a href="#" data-redraw>Redraw</a></p></div>' +
        '<div class="rz-main"><ul class="rz-cattabs">' + CATS.map(function (c) {
          return '<li class="' + (c[0] === cat ? 'active' : '') + '"><a href="#" data-cat="' + c[0] + '">' + c[1] + (c[2].length > 1 ? ' <i class="rz-caret"></i>' : '') + '</a>' +
            (open === c[0] && c[2].length > 1 ? '<ul class="rz-drop">' + c[2].map(function (x) { return '<li><a href="#" data-sub="' + c[0] + ':' + x[0] + '">' + x[1] + '</a></li>'; }).join('') + '</ul>' : '') + '</li>';
        }).join('') + '</ul><div class="rz-crumb">' + group[1] + ' <b>&rsaquo;</b> ' + part[1] + '</div>' + body + '</div></div>');
    }
    await load(); show();
    on('[data-cat]', function (t) {
      var c = CATS.filter(function (x) { return x[0] === t.dataset.cat; })[0];
      if (c[2].length > 1) { open = open === c[0] ? '' : c[0]; } else { cat = c[0]; sub = c[2][0][0]; open = ''; }
      show();
    });
    on('[data-sub]', function (t) { var p = t.dataset.sub.split(':'); cat = p[0]; sub = p[1]; open = ''; show(); });
    var redo = async function (work) { if (await act(work)) { await load(); show(); } };
    on('[data-wear]', function (t) { redo(function () { return call('/_h/avatar/v1/avatar/assets/' + t.dataset.wear + (t.classList.contains('selected') ? '/remove' : '/wear'), {}); }); });
    on('[data-rig]', function (t) { redo(function () { return call('/_h/avatar/v1/avatar/set-player-avatar-type', { playerAvatarType: t.dataset.rig }); }); });
    on('[data-skin]', function (t) {
      var c = +t.dataset.skin;
      redo(function () { return call('/_h/avatar/v1/avatar/set-body-colors', { headColorId: c, torsoColorId: c, rightArmColorId: c, leftArmColorId: c, rightLegColorId: c, leftLegColorId: c }); });
    });
    on('[data-outfit]', function (t) { redo(function () { return call('/_h/avatar/v1/outfits/' + t.dataset.outfit + '/wear', {}); }); });
    on('[data-newoutfit]', function () {
      var name = window.prompt('Name your costume');
      if (name) redo(function () { return call('/_h/avatar/v4/outfits/create', { name: name, assets: look.assets, bodyColors: look.bodyColors, scale: look.scales, playerAvatarType: look.playerAvatarType }); });
    });
    on('[data-redraw]', function () { act(function () { return call('/_h/avatar/v1/avatar/redraw-thumbnail', {}); }, 'Your avatar is being redrawn.'); });
    root.addEventListener('change', function (e) {
      if (!e.target.matches('[data-bodytype]')) return;
      var scales = Object.assign({}, look.scales, { bodyType: e.target.value / 100 });
      redo(function () { return call('/_h/avatar/v1/avatar/set-scales', scales); });
    });
  }

  // ---- inventory ----
  var KINDS = [['8', 'Hats'], ['41', 'Hair'], ['42', 'Face Accessories'], ['46', 'Back'], ['3', 'Audio'], ['21', 'Badges'], ['13', 'Decals'], ['18', 'Faces'], ['34', 'Game Passes'], ['19', 'Gear'], ['17', 'Heads'], ['40', 'Meshes'], ['10', 'Models'], ['12', 'Pants'], ['9', 'Places'], ['38', 'Plugins'], ['11', 'Shirts'], ['2', 'T-Shirts']];
  async function inventory() {
    var owner = id || me.id, kind = '8', page_ = 0, per = 28;
    var who = owner === me.id ? me : await get('/_h/users/v1/users/' + owner, { name: 'Player' });
    async function show() {
      var r = await get('/_h/inventory/v2/users/' + owner + '/inventory/' + kind + '?limit=100&sortOrder=Desc', { data: null });
      var list = r.data, slice = (list || []).slice(page_ * per, (page_ + 1) * per);
      var details = {};
      if (slice.length) {
        var d = await call('/_h/catalog/v1/catalog/items/details', { items: slice.map(function (i) { return { itemType: 'Asset', id: i.assetId || i.id }; }) }).catch(function () { return { data: [] }; });
        (d.data || []).forEach(function (x) { details[x.id] = x; });
      }
      var label = KINDS.filter(function (k) { return k[0] === kind; })[0][1];
      draw('<div class="rz-title"><h1>' + (owner === me.id ? 'My' : E(who.name) + '\'s') + ' Inventory</h1></div>' +
        '<div class="rz-cols"><div class="rz-side rz-narrow"><h3 class="rz-cat">Category</h3>' + menu(KINDS, kind) + '</div><div class="rz-main"><div class="rz-crumb">' + label + '</div>' +
        (list === null ? '<p class="rz-none">You cannot see this player\'s inventory.</p>' : !slice.length ? '<p class="rz-none">You don\'t have any ' + label.toLowerCase() + '.</p>' : '<ul class="rz-grid">' + slice.map(function (i) {
          var aid = i.assetId || i.id, name = i.assetName || i.name, x = details[aid] || {};
          return '<li class="rz-card"><a href="/catalog/' + aid + '/' + slug(name) + '">' + img('asset', aid, name) + '<span class="rz-cname">' + E(name) + '</span>' +
            '<span class="rz-by">By ' + E(x.creatorName || '') + '</span><span class="rz-price">' + (x.isForSale ? robux(x.price) : 'Offsale') + '</span></a></li>';
        }).join('') + '</ul>') +
        '<div class="rz-pager">' + button('&#8249;', 'btn-control-md', 'data-page="-1"' + (page_ ? '' : ' disabled')) + '<span>Page ' + (page_ + 1) + '</span>' + button('&#8250;', 'btn-control-md', 'data-page="1"' + ((list || []).length > (page_ + 1) * per ? '' : ' disabled')) + '</div></div></div>');
    }
    await show();
    on('[data-menu]', function (t) { kind = t.dataset.menu; page_ = 0; show(); });
    on('[data-page]', function (t) { page_ += +t.dataset.page; show(); });
  }

  // ---- item ----
  async function item() {
    var r = await call('/_h/catalog/v1/catalog/items/details', { items: [{ itemType: 'Asset', id: id }] }).catch(function () { return {}; });
    var i = r.data && r.data[0];
    if (!i) return draw(empty('This item does not exist.'));
    var owned = await get('/_h/inventory/v1/users/' + me.id + '/items/Asset/' + id + '/is-owned', false);
    var similar = await get('/_h/catalog/v1/search/items?limit=10');
    var others = (similar.data || []).filter(function (s) { return s.id !== id; }).slice(0, 7);
    var det = others.length ? (await call('/_h/catalog/v1/catalog/items/details', { items: others }).catch(function () { return { data: [] }; })).data : [];
    var field = function (label, value) { return '<div class="rz-field"><span>' + label + '</span><div>' + value + '</div></div>'; };
    var resale = (i.lowestResalePrice || 0) > 0, price = i.isForSale ? i.price : resale ? i.lowestResalePrice : null;
    var can = !owned && (i.isForSale || resale);
    document.title = i.name + ' - Ryzon';
    var avatar_ = await get('/_h/avatar/v1/users/' + me.id + '/avatar', { assets: [] });
    var wearing = (avatar_.assets || []).some(function (a) { return a.id === id; });
    var wearable = owned && [2, 8, 11, 12, 17, 18, 19, 27, 28, 29, 30, 31, 41, 42, 43, 44, 45, 46, 47].indexOf(i.assetType) >= 0;
    draw('<div class="section-content rz-item-page"><div class="rz-item-thumb">' + img('asset', id, i.name) + (wearable ? '<div class="rz-thumbbtns">' + button(wearing ? 'Take Off' : 'Try On', 'btn-control-md', 'data-try="' + (wearing ? 'remove' : 'wear') + '"') + '</div>' : '') +
      '<div class="rz-star"><a href="#" data-fav>&#9734; ' + (i.favoriteCount ? n(i.favoriteCount) : '') + '</a></div></div><div class="rz-item-info"><h1>' + E(i.name) + '</h1>' +
      '<p>By <a class="text-name" href="/' + (i.creatorType === 'Group' ? 'groups/' + i.creatorTargetId : 'users/' + i.creatorTargetId + '/profile') + '">' + E(i.creatorName) + '</a>' + (owned ? ' &nbsp; &#10004; Item Owned' : '') + '</p><hr>' +
      (owned ? '<p class="rz-have">This item is available in your inventory.</p>' : '<div class="rz-pricerow">' + field('Price', price == null ? '<span>This item is not currently for sale.</span>' : '<strong class="rz-big">' + robux(price) + '</strong>') + button('Buy', 'btn-growth-lg rz-buy', can ? 'data-buy' : 'disabled') + '</div>') +
      field('Type', E(i.assetTypeName || 'Item')) + (i.totalQuantity ? field('Remaining', n(i.unitsAvailableForConsumption) + ' of ' + n(i.totalQuantity)) : '') + field('Updated', day(i.updated)) +
      field('Genres', 'All') + field('Description', E(i.description) || 'No description.') + '</div></div>' +
      (det.length ? '<h3 class="rz-sub">Recommended</h3><ul class="rz-grid">' + det.map(function (s) {
        return '<li class="rz-item"><a href="/catalog/' + s.id + '/' + slug(s.name) + '">' + img('asset', s.id, s.name) + '<span>' + E(s.name) + '</span><b>' + (s.price == null ? 'Off Sale' : robux(s.price)) + '</b></a></li>';
      }).join('') + '</ul>' : ''));
    on('[data-try]', async function (t) { if (await act(function () { return call('/_h/avatar/v1/avatar/assets/' + id + '/' + t.dataset.try, {}); })) item(); });
    on('[data-buy]', async function () {
      if (!window.confirm('Buy "' + i.name + '" for ' + (price ? n(price) + ' Robux' : 'free') + '?')) return;
      if (await act(function () { return call('/_h/economy/v1/purchases/products/' + id, { expectedPrice: price, expectedCurrency: 1, expectedSellerId: i.creatorTargetId }); }, 'Purchased.')) item();
    });
    on('[data-fav]', function () { act(function () { return call('/_h/catalog/v1/favorites/users/' + me.id + '/assets/' + id + '/favorite', {}); }, 'Added to favorites.'); });
  }

  // ---- messages ----
  async function messages() {
    var tab = 'inbox', pageNo = 0, list = [], total = 1;
    var when = function (s) { if (!s) return ''; var d = new Date(s); return day(s) + ' | ' + d.toLocaleTimeString('en-US', { hour: 'numeric', minute: '2-digit' }); };
    var plain = function (s) { return String(s || '').replace(/<br\s*\/?>/g, '\n').replace(/<[^>]*>/g, ''); };
    var toolbar = function () {
      var acts = tab === 'archive' ? [['unarchive', 'Move To Inbox']] : [['archive', 'Archive'], ['mark-read', 'Mark As Read'], ['mark-unread', 'Mark As Unread']];
      return '<div class="rz-bar"><label><input type="checkbox" data-all> All</label>' + acts.map(function (a) { return button(a[1], 'btn-control-md', 'data-bulk="' + a[0] + '"'); }).join('') + '</div>';
    };
    async function show() {
      var r = tab === 'news' ? await get('/_h/privatemessages/v1/announcements', { collection: [] })
        : await get('/_h/privatemessages/v1/messages?pageNumber=' + pageNo + '&pageSize=20&messageTab=' + tab, { collection: [] });
      list = r.collection || []; total = r.totalPages || 1;
      var bar = tab === 'inbox' || tab === 'archive' ? toolbar() : '';
      draw('<div class="rz-title"><h1>Messages</h1></div>' + tabs([['inbox', 'Inbox'], ['sent', 'Sent'], ['news', 'News'], ['archive', 'Archive']], tab) + bar +
        (list.length ? '<ul class="rz-mail">' + list.map(function (m, k) {
          var from = (tab === 'sent' ? m.recipient : m.sender) || { id: 1, name: 'Ryzon' };
          return '<li class="' + (m.isRead === false && tab === 'inbox' ? 'unread' : '') + '">' + (bar ? '<input type="checkbox" value="' + m.id + '">' : '') +
            '<a href="#" data-open="' + k + '">' + img('head', from.id || 1, '') + '<span class="rz-from">' + E(from.name || 'Ryzon') + '</span><em>' + when(m.created) + '</em>' +
            '<span class="rz-subject"><b>' + E(m.subject) + '</b> - ' + E(plain(m.body).slice(0, 120)) + '</span></a></li>';
        }).join('') + '</ul>' + bar + (total > 1 ? '<div class="rz-pager">' + button('&#8249;', 'btn-control-md', 'data-page="-1"' + (pageNo ? '' : ' disabled')) + '<span>Page ' + (pageNo + 1) + ' of ' + total + '</span>' + button('&#8250;', 'btn-control-md', 'data-page="1"' + (pageNo + 1 < total ? '' : ' disabled')) + '</div>' : '')
          : empty('There is nothing here.')));
    }
    function read(m) {
      var from = (tab === 'sent' ? m.recipient : m.sender) || { id: 1, name: 'Ryzon' };
      if (m.isRead === false && tab === 'inbox') call('/_h/privatemessages/v1/messages/mark-read', { messageIds: [m.id] }).catch(function () { });
      draw('<div class="rz-bar rz-readbar">' + button('&larr;', 'rz-back', 'data-back') + (tab === 'inbox' ? button('Archive', 'btn-control-md', 'data-one="archive" data-id="' + m.id + '"') : '') + '</div>' +
        '<div class="section-content rz-letter"><h3>' + E(m.subject) + '</h3><div class="rz-sender">' + img('head', from.id || 1, '') + '<div><b>' + E(from.name || 'Ryzon') + '</b> <span>@' + E(from.name || 'Ryzon') + '</span><small>' + when(m.created) + '</small></div></div>' +
        '<p class="rz-body">' + E(plain(m.body)) + '</p></div>' +
        (tab === 'inbox' && from.id > 1 ? '<div class="section-content"><textarea class="form-control input-field" rows="4" placeholder="Reply..."></textarea><div class="rz-actions">' + button('Send', 'btn-primary-md', 'data-reply="' + from.id + '" data-msg="' + m.id + '" data-subject="' + E(m.subject) + '"') + '</div></div>' : ''));
    }
    await show();
    on('[data-tab]', function (t) { tab = t.dataset.tab; pageNo = 0; show(); });
    on('[data-page]', function (t) { pageNo += +t.dataset.page; show(); });
    on('[data-open]', function (t) { read(list[+t.dataset.open]); });
    on('[data-back]', show);
    root.addEventListener('change', function (e) { if (e.target.matches('[data-all]')) root.querySelectorAll('input[type=checkbox]').forEach(function (c) { c.checked = e.target.checked; }); });
    var bulk = async function (what, ids) { if (ids.length && await act(function () { return call('/_h/privatemessages/v1/messages/' + what, { messageIds: ids }); })) show(); };
    on('[data-bulk]', function (t) { bulk(t.dataset.bulk, [].map.call(root.querySelectorAll('.rz-mail input:checked'), function (c) { return +c.value; })); });
    on('[data-one]', function (t) { bulk(t.dataset.one, [+t.dataset.id]); });
    on('[data-reply]', async function (t) {
      var body = root.querySelector('textarea').value.trim();
      if (body && await act(function () { return call('/_h/privatemessages/v1/messages/send', { recipientId: +t.dataset.reply, subject: 'RE: ' + t.dataset.subject, body: body, replyMessageId: +t.dataset.msg, includePreviousMessage: true }); }, 'Message sent.')) show();
    });
  }

  // ---- trades ----
  async function trades() {
    var type = 'inbound', list = [];
    var offers = function (t) {
      var sides = t.offers || [t.participantAOffer, t.participantBOffer].filter(Boolean);
      return sides.map(function (o) {
        var who = o.user || {}, assets = o.userAssets || o.items || [];
        return '<h3 class="rz-sub">' + (who.id === me.id ? 'Items you give' : 'Items you receive') + '</h3><ul class="rz-grid">' + assets.map(function (a) {
          var aid = a.assetId || (a.itemTarget && a.itemTarget.targetId), name = a.name || a.itemName || 'Item';
          return '<li class="rz-item">' + img('asset', aid, name) + '<span>' + E(name) + '</span></li>';
        }).join('') + '</ul>' + (o.robux ? '<p>Plus ' + robux(o.robux) + '</p>' : '');
      }).join('<hr>');
    };
    async function show(selected) {
      var r = await get('/_h/trades/v1/trades/' + type + '?limit=25&sortOrder=Desc');
      list = r.data || [];
      var pick = selected || (list[0] && list[0].id);
      var detail = pick ? await get('/_h/trades/v1/trades/' + pick, null) : null;
      draw(title('Trade', '<select class="input-field form-control" data-type>' + ['inbound', 'outbound', 'completed', 'inactive'].map(function (t) { return '<option value="' + t + '"' + (t === type ? ' selected' : '') + '>' + t[0].toUpperCase() + t.slice(1) + '</option>'; }).join('') + '</select>') +
        (list.length ? '<div class="rz-cols"><div class="rz-side">' + menu(list.map(function (t) { var u = t.user || {}; return [String(t.id), E(u.name || 'Player') + '<br><small>' + E(t.status || '') + ' &middot; ' + day(t.created) + '</small>']; }), String(pick)) + '</div>' +
          '<div class="rz-main section-content">' + (detail ? offers(detail) + (type === 'inbound' ? '<div class="rz-actions">' + button('Accept', 'btn-growth-md', 'data-do="accept" data-id="' + pick + '"') + button('Decline', 'btn-control-md', 'data-do="decline" data-id="' + pick + '"') + '</div>' : type === 'outbound' ? '<div class="rz-actions">' + button('Cancel', 'btn-control-md', 'data-do="decline" data-id="' + pick + '"') + '</div>' : '') : '') + '</div></div>'
          : empty('No ' + type + ' trades.')));
    }
    await show();
    root.addEventListener('change', function (e) { if (e.target.matches('[data-type]')) { type = e.target.value; show(); } });
    on('[data-menu]', function (t) { show(+t.dataset.menu); });
    on('[data-do]', async function (t) {
      if (!window.confirm(t.dataset.do === 'accept' ? 'Accept this trade?' : 'Decline this trade?')) return;
      if (await act(function () { return call('/_h/trades/v1/trades/' + t.dataset.id + '/' + t.dataset.do, {}); }, 'Done.')) show();
    });
  }

  // ---- groups ----
  async function groups() {
    var mine = ((await get('/_h/groups/v2/users/' + me.id + '/groups/roles')).data) || [];
    var current = id || (mine[0] && mine[0].group.id), tab = 'about';
    async function show() {
      var side = '<div class="rz-side">' + menu(mine.map(function (m) { return [String(m.group.id), img('group', m.group.id, '') + E(m.group.name)]; }), String(current)) + '</div>';
      if (!current) return draw(title('Groups', '<a class="rz-more" href="/search/users">More Groups &rarr;</a>') + empty('You have not joined any groups yet.'));
      var g = await get('/_h/groups/v1/groups/' + current, null);
      if (!g) return draw(title('Groups') + '<div class="rz-cols">' + side + '<div class="rz-main">' + empty('This group does not exist.') + '</div></div>');
      var role = mine.filter(function (m) { return m.group.id === g.id; })[0];
      var content = '';
      if (tab === 'about') {
        var members = ((await get('/_h/groups/v1/groups/' + g.id + '/users?limit=18&sortOrder=Asc')).data) || [];
        var wall = ((await get('/_h/groups/v2/groups/' + g.id + '/wall/posts?limit=20&sortOrder=Desc', { data: null })).data);
        content = '<h3 class="rz-sub">Description</h3><div class="rz-desc rz-body">' + (E(g.description) || 'No description.') + '</div>' +
          (g.shout && g.shout.body ? '<h3 class="rz-sub">Shout</h3><div class="section-content rz-shout">' + img('head', (g.shout.poster && g.shout.poster.userId) || 1, '') + '<div><b>' + E((g.shout.poster && g.shout.poster.username) || '') + '</b><p>' + E(g.shout.body) + '</p><small>' + day(g.shout.updated) + '</small></div></div>' : '') +
          '<h3 class="rz-sub">Members</h3><div class="section-content"><ul class="rz-faces">' + members.map(function (m) { var u = m.user || m; return person({ id: u.userId || u.id, name: u.username || u.name }); }).join('') + '</ul></div>' +
          (wall === null ? '' : '<h3 class="rz-sub">Wall</h3><div class="section-content">' + (role ? '<div class="rz-post"><input class="form-control input-field" placeholder="Say something..." maxlength="500">' + button('Post', 'btn-control-md', 'data-post') + '</div>' : '') +
            '<ul class="rz-rows">' + (wall || []).map(function (p) { var u = (p.poster && (p.poster.user || p.poster)) || {}; return '<li>' + img('head', u.userId || u.id || 1, '') + '<a href="/users/' + (u.userId || u.id) + '/profile">' + E(u.username || u.name) + '</a><span>' + E(p.body) + '</span><em>' + day(p.created) + '</em></li>'; }).join('') + '</ul></div>');
      } else {
        var games = ((await get('/_h/games/v2/groups/' + g.id + '/games?limit=25')).data) || [];
        content = games.length ? '<ul class="rz-row">' + games.map(gameCard).join('') + '</ul>' : empty('No games.');
      }
      draw('<div class="rz-title"><h1>Groups</h1></div><div class="rz-cols">' + side + '<div class="rz-main"><div class="section-content rz-group">' + img('group', g.id, g.name) + '<div><h2>' + E(g.name) + '</h2>' +
        (g.owner ? '<p>By <a class="text-name" href="/users/' + g.owner.userId + '/profile">' + E(g.owner.username) + '</a></p>' : '') + '<p><b>' + n(g.memberCount) + '</b> Members' + (role ? ' &nbsp; <b>' + E(role.role.name) + '</b> Rank' : '') + '</p></div>' +
        '<div class="rz-group-actions">' + (!role ? button('Join Group', 'btn-primary-md', 'data-join') : (g.owner && g.owner.userId === me.id) ? '' : button('Leave Group', 'btn-control-md', 'data-leave')) + '</div></div>' +
        tabs([['about', 'About'], ['games', 'Games']], tab) + content + '</div></div>');
    }
    await show();
    var reload = async function () { mine = ((await get('/_h/groups/v2/users/' + me.id + '/groups/roles')).data) || []; show(); };
    on('[data-menu]', function (t) { current = +t.dataset.menu; tab = 'about'; show(); });
    on('[data-tab]', function (t) { tab = t.dataset.tab; show(); });
    on('[data-join]', async function () { if (await act(function () { return call('/_h/groups/v1/groups/' + current + '/users', {}); }, 'Joined.')) reload(); });
    on('[data-leave]', async function () { if (window.confirm('Leave this group?') && await act(function () { return call('/_h/groups/v1/groups/' + current + '/users/' + me.id, undefined, 'DELETE'); }, 'You left the group.')) reload(); });
    on('[data-post]', async function () {
      var body = root.querySelector('.rz-post input').value.trim();
      if (body && await act(function () { return call('/_h/groups/v2/groups/' + current + '/wall/posts', { body: body }); })) show();
    });
  }

  // ---- settings ----
  async function settings() {
    var tab = 'info', d = await get('/_h/users/v1/description', { description: '' });
    var theme = root.dataset.theme;
    var field = function (label, value) { return '<div class="rz-field"><span>' + label + '</span><div>' + value + '</div></div>'; };
    var TABS = [['info', 'Account Info'], ['security', 'Security'], ['privacy', 'Privacy'], ['billing', 'Billing'], ['notifications', 'Notifications']];
    function show() {
      var body = tab === 'info' ? '<h3 class="rz-sub">Account Info</h3><div class="section-content">' + field('Username', E(me.name)) + field('Password', '*******') +
        field('Theme', '<select class="form-control input-field rz-select" data-theme-pick>' + [['2021', 'Dark'], ['2021-light', 'Light'], ['off', 'Current Ryzon']].map(function (t) { return '<option value="' + t[0] + '"' + (theme === t[0] ? ' selected' : '') + '>' + t[1] + '</option>'; }).join('') + '</select>') + '</div>' +
        '<h3 class="rz-sub">Personal</h3><div class="section-content"><textarea class="form-control input-field" rows="5" maxlength="1000" placeholder="Describe yourself, what you like, etc.">' + E(d.description) + '</textarea><div class="rz-actions">' + button('Save', 'btn-primary-md', 'data-save') + '</div></div>'
        : '<h3 class="rz-sub">' + TABS.filter(function (t) { return t[0] === tab; })[0][1] + '</h3><div class="section-content"><p>These settings are in the current Ryzon settings page.</p><a class="btn-control-md" href="/themes?set=off">Switch to current Ryzon</a></div>';
      draw('<div class="rz-title"><h1>My Settings</h1></div><div class="rz-cols"><div class="rz-side rz-narrow">' + menu(TABS, tab) + '</div><div class="rz-main">' + body + '</div></div>');
    }
    show();
    on('[data-menu]', function (t) { tab = t.dataset.menu; show(); });
    on('[data-save]', async function () { var v = root.querySelector('textarea').value; if (await act(function () { return call('/_h/users/v1/description', { description: v }); }, 'Saved.')) d.description = v; });
    root.addEventListener('change', function (e) { if (e.target.matches('[data-theme-pick]')) location.href = '/themes?set=' + e.target.value; });
  }

  // ---- Robux, transactions, people search ----
  async function money() {
    var type = 'Purchase';
    async function show() {
      var r = await Promise.all([get('/_h/users/v1/users/authenticated', { robux: 0 }), get('/_h/apis/transaction-records/v1/users/' + me.id + '/transactions?limit=50&transactionType=' + type)]);
      var rows = r[1].data || [];
      draw(title(page === 'robux' ? 'Robux' : 'My Transactions', '<span>My balance: ' + robux(r[0].robux) + '</span> <a class="btn-growth-md" href="/themes?set=off">Buy Robux</a>') +
        tabs([['Purchase', 'Purchases'], ['Sale', 'Sales'], ['CurrencyPurchase', 'Robux Bought'], ['GroupPayout', 'Group Payouts']], type) +
        (rows.length ? '<ul class="section-content rz-rows">' + rows.map(function (t) {
          var who = (t.agent && t.agent.name) || '', what = (t.details && (t.details.name || t.details.type)) || t.transactionType || '', amount = (t.currency && t.currency.amount) || 0;
          return '<li><em>' + day(t.created) + '</em><a href="#">' + E(who) + '</a><span>' + E(what) + '</span><b>' + robux(Math.abs(amount)) + '</b></li>';
        }).join('') + '</ul>' : empty('No transactions.')));
    }
    await show();
    on('[data-tab]', function (t) { type = t.dataset.tab; show(); });
  }

  async function search() {
    var word = new URLSearchParams(location.search).get('keyword') || '';
    async function show() {
      var list = word.length >= 3 ? ((await get('/_h/users/v1/users/search?limit=25&keyword=' + encodeURIComponent(word))).data) || [] : [];
      draw(title('People', '<form class="rz-post"><input class="form-control input-field" name="keyword" placeholder="Search players" value="' + E(word) + '"><button class="btn-control-md" type="submit">Search</button></form>') +
        (list.length ? '<ul class="rz-faces">' + list.map(person).join('') + '</ul>' : empty(word.length < 3 ? 'Type at least 3 characters.' : 'No players found.')));
    }
    await show();
    root.addEventListener('submit', function (e) { e.preventDefault(); word = root.querySelector('input[name=keyword]').value.trim(); show(); });
  }

  var pages = { robux: money, transactions: money, search: search, home: home, avatar: avatar, inventory: inventory, item: item, messages: messages, trades: trades, groups: groups, settings: settings };
  draw('<div class="spinner spinner-default"></div>');
  (pages[page] || function () { draw(empty('This page is not available.')); return Promise.resolve(); })().catch(function (e) { console.error(e); draw(empty('This page could not load.')); });
})();
