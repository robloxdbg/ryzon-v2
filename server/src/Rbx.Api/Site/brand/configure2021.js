/* Configure Group, in Roblox's 2021 classes, over this site's group endpoints. */
(function () {
  var root = document.getElementById('rz-configure');
  if (!root) return;
  var id = Number(root.dataset.group);
  var G = '/_h/groups/v1/groups/' + id;
  var token = '';

  function esc(s) { var d = document.createElement('div'); d.textContent = s == null ? '' : String(s); return d.innerHTML.replace(/"/g, '&quot;'); }
  function num(n) { return Number(n || 0).toLocaleString('en-US'); }

  function api(method, url, body) {
    var options = { method: method, credentials: 'same-origin', headers: {} };
    if (token) options.headers['x-csrf-token'] = token;
    if (body instanceof FormData) options.body = body;
    else if (body !== undefined) { options.headers['content-type'] = 'application/json'; options.body = JSON.stringify(body); }
    return fetch(url, options).then(function (r) {
      var fresh = r.headers.get('x-csrf-token');
      if (r.status === 403 && fresh && fresh !== token) { token = fresh; return api(method, url, body); }
      return r.text().then(function (text) {
        var data = {};
        try { data = text ? JSON.parse(text) : {}; } catch (e) { data = {}; }
        if (!r.ok) throw new Error((data.errors && data.errors[0] && data.errors[0].message) || 'Something went wrong.');
        return data;
      });
    });
  }

  var tabs = [['information', 'Information'], ['settings', 'Settings'], ['members', 'Members'], ['roles', 'Roles'], ['revenue', 'Revenue']];
  var tab = (location.hash.replace('#!/', '') || 'information');

  root.innerHTML = '<div class="rz-back"><a class="text-link" href="/groups/' + id + '/group">&#8249; Back to Group</a></div>' +
    '<h1>Configure Group</h1><div class="rz-cols"><ul class="menu-vertical submenus rz-menu">' +
    tabs.map(function (t) { return '<li class="menu-option" data-tab="' + t[0] + '"><a class="menu-option-content" href="#!/' + t[0] + '"><span class="font-caption-header">' + t[1] + '</span></a></li>'; }).join('') +
    '</ul><div class="rz-panel"><div id="rz-status" role="status"></div><div id="rz-body"></div></div></div>';
  var body = document.getElementById('rz-body');
  var status = document.getElementById('rz-status');

  function say(text, bad) { status.className = text ? (bad ? 'alert alert-warning' : 'alert alert-success') : ''; status.textContent = text || ''; }
  function fail(e) { say(e.message, true); }
  function done(text) { return function () { say(text); }; }
  function head(title) { return '<div class="container-header"><h2>' + title + '</h2></div>'; }
  function box(inner) { return '<div class="section-content">' + inner + '</div>'; }

  var pages = {
    information: function () {
      return api('GET', G).then(function (g) {
        body.innerHTML = head('Emblem') + box('<input type="file" id="rz-emblem" accept="image/png,image/jpeg"/> <button type="button" class="btn-control-md" id="rz-emblem-save">Upload</button>') +
          head('Name') + box('<input class="form-control input-field" id="rz-name" maxlength="50" value="' + esc(g.name) + '"/><button type="button" class="btn-control-md rz-gap" id="rz-name-save">Save</button>') +
          head('Description') + box('<textarea class="form-control input-field" id="rz-desc" rows="8" maxlength="1000">' + esc(g.description) + '</textarea><button type="button" class="btn-primary-md rz-gap" id="rz-desc-save">Save</button>');
        document.getElementById('rz-desc-save').onclick = function () { api('PATCH', G + '/description', { description: document.getElementById('rz-desc').value }).then(done('Description saved.'), fail); };
        document.getElementById('rz-name-save').onclick = function () { api('PATCH', G + '/name', { name: document.getElementById('rz-name').value }).then(done('Name saved.'), fail); };
        document.getElementById('rz-emblem-save').onclick = function () {
          var file = document.getElementById('rz-emblem').files[0];
          if (!file) return say('Choose a picture first.', true);
          var form = new FormData(); form.append('file', file);
          api('PATCH', '/_h/groups/v1/groups/icon?groupId=' + id, form).then(done('Emblem uploaded.'), fail);
        };
      });
    },

    settings: function () {
      var rows = [['isApprovalRequired', 'Manual Approval', 'People must be accepted before they join.'],
        ['areEnemiesAllowed', 'Enemy Declarations', 'Allow other groups to declare this one an enemy.'],
        ['areGroupFundsVisible', 'Public Funds', 'Show the group funds to everyone.'],
        ['areGroupGamesVisible', 'Public Games', 'Show the group games to everyone.']];
      return api('GET', G + '/settings').then(function (s) {
        body.innerHTML = head('Settings') + box(rows.filter(function (r) { return r[0] in s; }).map(function (r) {
          return '<div class="rz-row"><label><input type="checkbox" data-key="' + r[0] + '"' + (s[r[0]] ? ' checked' : '') + '/> <span class="font-header-2">' + r[1] + '</span></label><p class="text-description">' + r[2] + '</p></div>';
        }).join(''));
        body.querySelectorAll('[data-key]').forEach(function (c) {
          c.onchange = function () { var change = {}; change[c.dataset.key] = c.checked; api('PATCH', G + '/settings', change).then(done('Setting saved.'), function (e) { c.checked = !c.checked; fail(e); }); };
        });
      });
    },

    members: function () {
      return Promise.all([api('GET', G + '/roles'), api('GET', G), api('GET', G + '/join-requests?limit=50').catch(function () { return { data: [] }; })]).then(function (r) {
        var roles = r[0].roles.filter(function (x) { return x.rank > 0; }), owner = r[1].owner && r[1].owner.userId, waiting = r[2].data || [];
        return Promise.all(roles.map(function (role) {
          return api('GET', G + '/roles/' + role.id + '/users?limit=100&sortOrder=Asc').then(function (u) { return u.data.map(function (m) { m.role = role.id; return m; }); });
        })).then(function (lists) {
          var members = [].concat.apply([], lists);
          body.innerHTML = (waiting.length ? head('Join Requests') + box(waiting.map(function (w) {
            var u = w.requester || w;
            return '<div class="rz-row"><a class="text-name" href="/users/' + u.userId + '/profile">' + esc(u.username) + '</a> <button type="button" class="btn-growth-xs" data-accept="' + u.userId + '">Accept</button> <button type="button" class="btn-control-xs" data-decline="' + u.userId + '">Decline</button></div>';
          }).join('')) : '') + head('Members (' + members.length + ')') + box(members.map(function (m) {
            var pick = m.userId === owner ? '<span class="text-label">Owner</span>' :
              '<select class="input-field rz-role" data-user="' + m.userId + '">' + roles.filter(function (x) { return x.rank < 255; }).map(function (x) { return '<option value="' + x.id + '"' + (x.id === m.role ? ' selected' : '') + '>' + esc(x.name) + '</option>'; }).join('') + '</select> <button type="button" class="btn-control-xs" data-kick="' + m.userId + '">Kick</button>';
            return '<div class="rz-row rz-member"><a class="text-name" href="/users/' + m.userId + '/profile">' + esc(m.username) + '</a><span>' + pick + '</span></div>';
          }).join(''));
          body.querySelectorAll('[data-user]').forEach(function (s) { s.onchange = function () { api('PATCH', G + '/users/' + s.dataset.user, { roleId: Number(s.value) }).then(done('Role changed.'), fail); }; });
          body.querySelectorAll('[data-kick]').forEach(function (b) { b.onclick = function () { if (confirm('Remove this member from the group?')) api('DELETE', G + '/users/' + b.dataset.kick).then(function () { say('Member removed.'); show(); }, fail); }; });
          body.querySelectorAll('[data-accept]').forEach(function (b) { b.onclick = function () { api('POST', G + '/join-requests/users/' + b.dataset.accept).then(function () { say('Accepted.'); show(); }, fail); }; });
          body.querySelectorAll('[data-decline]').forEach(function (b) { b.onclick = function () { api('DELETE', G + '/join-requests/users/' + b.dataset.decline).then(function () { say('Declined.'); show(); }, fail); }; });
        });
      });
    },

    roles: function () {
      return api('GET', G + '/roles').then(function (r) {
        var roles = r.roles.slice().sort(function (a, b) { return a.rank - b.rank; });
        body.innerHTML = head('Roles') + box(roles.map(function (x) {
          var fixed = x.rank === 0 || x.rank === 255;
          return '<div class="rz-row rz-rolerow" data-role="' + x.id + '"><input class="form-control input-field" data-f="name" value="' + esc(x.name) + '"' + (fixed ? ' disabled' : '') + '/>' +
            '<input class="form-control input-field rz-rank" data-f="rank" type="number" min="1" max="254" value="' + x.rank + '"' + (fixed ? ' disabled' : '') + '/>' +
            '<span class="text-label">' + num(x.memberCount) + ' members</span>' +
            (fixed ? '' : '<button type="button" class="btn-control-xs" data-save>Save</button> <button type="button" class="btn-control-xs" data-remove>Delete</button>') + '</div>';
        }).join('')) + head('New Role') + box('<div class="rz-row rz-rolerow"><input class="form-control input-field" id="rz-newname" placeholder="Name"/><input class="form-control input-field rz-rank" id="rz-newrank" type="number" min="1" max="254" placeholder="Rank"/><button type="button" class="btn-growth-xs" id="rz-newrole">Create</button></div>');
        body.querySelectorAll('[data-role]').forEach(function (row) {
          var values = function () { return { name: row.querySelector('[data-f=name]').value, description: '', rank: Number(row.querySelector('[data-f=rank]').value) }; };
          var save = row.querySelector('[data-save]'), remove = row.querySelector('[data-remove]');
          if (save) save.onclick = function () { api('PATCH', G + '/rolesets/' + row.dataset.role, values()).then(function () { say('Role saved.'); show(); }, fail); };
          if (remove) remove.onclick = function () { if (confirm('Delete this role?')) api('DELETE', G + '/rolesets/' + row.dataset.role).then(function () { say('Role deleted.'); show(); }, fail); };
        });
        document.getElementById('rz-newrole').onclick = function () {
          api('POST', G + '/rolesets/create', { name: document.getElementById('rz-newname').value, description: '', rank: Number(document.getElementById('rz-newrank').value) }).then(function () { say('Role created.'); show(); }, fail);
        };
      });
    },

    revenue: function () {
      return Promise.all([api('GET', '/_h/economy/v1/groups/' + id + '/currency').catch(function () { return {}; }), api('GET', G + '/payouts').catch(function () { return { data: [] }; })]).then(function (r) {
        var paid = r[1].data || [];
        body.innerHTML = head('Summary') + box('<span class="text-label">Group Funds</span> <span class="icon-robux-16x16"></span> <span class="text-robux">' + num(r[0].robux) + '</span>') +
          head('Recurring Payouts') + box(paid.length ? paid.map(function (p) {
            return '<div class="rz-row rz-member"><a class="text-name" href="/users/' + p.user.userId + '/profile">' + esc(p.user.username) + '</a><span>' + num(p.percentage) + '%</span></div>';
          }).join('') : '<p class="text-description">No recurring payouts.</p>');
      });
    }
  };

  function show() {
    if (!pages[tab]) tab = 'information';
    root.querySelectorAll('[data-tab]').forEach(function (li) { li.classList.toggle('active', li.dataset.tab === tab); });
    return pages[tab]().catch(fail);
  }
  window.addEventListener('hashchange', function () { tab = location.hash.replace('#!/', ''); say(''); show(); });
  show();
})();
