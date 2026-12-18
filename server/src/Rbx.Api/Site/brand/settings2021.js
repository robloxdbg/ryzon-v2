/* Roblox's own 2021 My Settings app, plus the sections only the current Ryzon settings page has (content and privacy, Robux, preferences), added to its menu. */
(function () {
  var root = document.getElementById('rz-settings');
  if (!root) return;
  var me = Number(root.dataset.user);
  var themes = root.dataset.themes.split(',');
  var premium = root.dataset.premium === 'true';
  var token = '';

  function esc(s) { var d = document.createElement('div'); d.textContent = s == null ? '' : String(s); return d.innerHTML.replace(/"/g, '&quot;'); }
  function api(method, url, body) {
    var options = { method: method, credentials: 'same-origin', headers: {} };
    if (token) options.headers['x-csrf-token'] = token;
    if (body !== undefined) { options.headers['content-type'] = 'application/json'; options.body = JSON.stringify(body); }
    return fetch(url, options).then(function (r) {
      var fresh = r.headers.get('x-csrf-token');
      if (r.status === 403 && fresh && fresh !== token) { token = fresh; return api(method, url, body); }
      return r.text().then(function (text) {
        var data = {};
        try { data = text ? JSON.parse(text) : {}; } catch (e) { data = {}; }
        var problem = data.errors && data.errors[0];
        if (!r.ok || problem) throw new Error((problem && (problem.message || problem.userFacingMessage)) || 'Something went wrong.');
        return data;
      });
    });
  }
  var quiet = function (value) { return function () { return value; }; };

  // The Email row of Account Info is the linked Discord here: its Add / edit controls link a Discord instead of opening Roblox's email form.
  document.addEventListener('click', function (e) {
    var hit = e.target && e.target.closest && e.target.closest('a, button, [ng-click], .text-name, .icon-edit, [class*=edit]');
    var row = hit && hit.closest('.form-group');
    var label = row && row.querySelector('.account-settings-label, .text-label');
    if (!label || !/^\s*Discord:?\s*$/i.test(label.textContent)) return;
    e.preventDefault(); e.stopImmediatePropagation();
    location.href = '/auth/discord?return=' + encodeURIComponent('/my/account');
  }, true);

  var extra = [['content', 'Content & Privacy'], ['robux', 'Robux'], ['preferences', 'Preferences']];
  var alias = { 'browser-preferences': 'preferences', privacy: 'content' };
  var body, status, ext, tab = 'content';
  var $ = function (id) { return document.getElementById(id); };

  function say(text, bad) { status.className = text ? (bad ? 'alert alert-warning' : 'alert alert-success') : ''; status.textContent = text || ''; }
  function fail(e) { say(e.message, true); }
  function head(title) { return '<div class="container-header"><h3>' + title + '</h3></div>'; }
  function box(inner) { return '<div class="section-content">' + inner + '</div>'; }
  function row(label, control, note) {
    return '<div class="rz-row"><div><span class="font-header-2">' + label + '</span>' + (note ? '<p class="text-description">' + note + '</p>' : '') + '</div><div class="rz-control">' + control + '</div></div>';
  }
  function input(id, type, value, placeholder) { return '<input class="form-control input-field" id="' + id + '" type="' + type + '" value="' + esc(value || '') + '" placeholder="' + (placeholder || '') + '" autocomplete="off"/>'; }
  function button(id, label, kind) { return '<button type="button" class="' + (kind || 'btn-control-md') + '" id="' + id + '">' + label + '</button>'; }

  var words = {
    AllUsers: 'Everyone', All: 'Everyone', NoOne: 'No one', Friends: 'Friends', Following: 'Friends and people I follow', Followers: 'Friends, people I follow and followers',
    TrustedFriends: 'Trusted friends', TrustedConnectionsOnly: 'Trusted friends only', AllConnections: 'All friends', FriendsFollowingAndFollowers: 'Friends, people I follow and followers',
    FriendsAndFollowing: 'Friends and people I follow', Enabled: 'On', Disabled: 'Off', Yes: 'On', No: 'Off', Allowed: 'On', Disallowed: 'Off', None: 'None', Low: 'Low', Medium: 'Medium', High: 'High',
    Discoverable: 'Anyone with my number', NotDiscoverable: 'No one', Default: 'Default', AllAges: 'Minimal (all ages)', NinePlus: 'Mild (9+)', ThirteenPlus: 'Moderate (13+)', SeventeenPlus: 'Restricted (17+)'
  };
  var word = function (v) { return words[v] || String(v).replace(/([a-z])([A-Z0-9])/g, '$1 $2'); };

  // Only settings the server enforces (Infrastructure/Privacy.cs, MessagesController): the rest of Roblox's list
  // (chat, party, voice, screen time, ads, social links, phone, email notifications, private servers) has no effect on Ryzon.
  var privacy = [
    ['Visibility', [['whoCanJoinMeInExperiences', 'Who can see which experience I am in']]],
    ['Messages', [['privateMessagePrivacy', 'Who can message me', ['AllUsers', 'FriendsFollowingAndFollowers', 'FriendsAndFollowing', 'Friends', 'NoOne']]]],
    ['Trading & Inventory', [['whoCanTradeWithMe', 'Who can trade with me'], ['whoCanSeeMyInventory', 'Who can see my inventory']]]
  ];

  // Settings kept in one place on the server, each saved as soon as it is changed.
  function choices(groups) {
    return Promise.all([api('GET', '/_h/apis/user-settings-api/v1/user-settings'), api('GET', '/_h/apis/user-settings-api/v1/user-settings/settings-and-options')]).then(function (r) {
      var values = r[0], offered = r[1];
      return {
        html: groups.map(function (g) {
          return head(g[0]) + box(g[1].map(function (s) {
            var key = s[0], value = values[key];
            var list = ((offered[key] && offered[key].options) || []).map(function (o) { return o.option.optionValue; });
            if (!list.length) list = s[2] || [];
            if (!list.length || typeof value === 'object') return '';
            if (list.indexOf(value) < 0 && value != null) list = [value].concat(list);
            return row(s[1], '<select class="input-field rz-select" data-setting="' + key + '">' + list.map(function (o) {
              return '<option value="' + esc(o) + '"' + (o === value ? ' selected' : '') + '>' + esc(word(o)) + '</option>';
            }).join('') + '</select>');
          }).join(''));
        }).join(''),
        values: values
      };
    });
  }
  function wireChoices() {
    body.querySelectorAll('[data-setting]').forEach(function (s) {
      var before = s.value;
      s.onchange = function () {
        var change = {}; change[s.dataset.setting] = s.value;
        api('POST', '/_h/apis/user-settings-api/v1/user-settings', change).then(function () { before = s.value; say('Setting saved.'); }, function (e) { s.value = before; fail(e); });
      };
    });
  }

  var pages = {
    content: function () {
      return Promise.all([choices(privacy), api('GET', '/_h/apis/user-blocking-api/v1/users/get-detailed-blocked-users').catch(function () {
        return api('GET', '/_h/accountsettings/v1/users/get-detailed-blocked-users');
      }).catch(quiet({ blockedUsers: [] }))]).then(function (r) {
        var blocked = r[1].blockedUsers || [];
        body.innerHTML = r[0].html +
          head('Blocked Users (' + blocked.length + ')') + box(blocked.length ? blocked.map(function (u) {
            return row('<a class="text-name" href="/users/' + u.userId + '/profile">' + esc(u.name) + '</a>', '<button type="button" class="btn-control-xs" data-unblock="' + u.userId + '">Unblock</button>');
          }).join('') : '<p class="text-description">You have not blocked anyone.</p>');
        wireChoices();
        body.querySelectorAll('[data-unblock]').forEach(function (b) {
          b.onclick = function () { api('POST', '/_h/apis/user-blocking-api/v1/users/' + b.dataset.unblock + '/unblock-user', {}).then(function () { say('Unblocked.'); show(); }, fail); };
        });
      });
    },

    robux: function () {
      return api('GET', '/_h/apis/transfer/v1/robux-transfer/user-transfer-limit').catch(quiet({})).then(function (limit) {
        body.innerHTML = head('Transfer Limits') + box(row('Daily limit', '<span class="text-robux">' + (limit.dailyLimit || 0) + '</span>') + row('Monthly limit', '<span class="text-robux">' + (limit.monthlyLimit || 0) + '</span>')) +
          head('Robux Transactions') + box(row('Transaction history', '<a class="btn-control-md" href="/transactions">View</a>') + row('Gift cards and codes', '<a class="btn-control-md" href="/redeem">Redeem</a>'));
      });
    },

    preferences: function () {
      return Promise.all([api('GET', '/_h/ryzon/website-year'), api('GET', '/_h/apis/user-settings-api/v1/user-settings')]).then(function (r) {
        var year = r[0], settings = r[1], years = [];
        for (var y = year.last; y >= year.first; y--) years.push(y);
        var option = function (v, label, chosen) { return '<option value="' + v + '"' + (chosen ? ' selected' : '') + '>' + label + '</option>'; };
        body.innerHTML = head('Preferences') + box(
          row('Website year', '<select class="input-field rz-select" id="rz-year">' + years.map(function (y) { return option(y, y, y === year.year); }).join('') + '</select>',
            'Browse Ryzon as the Roblox website looked in any year from ' + year.first + ' to ' + year.last + '.') +
          row('Mode', '<select class="input-field rz-select" id="rz-mode">' + ['Light', 'Dark'].map(function (m) { return option(m, m, settings.themeType === m); }).join('') + '</select>', 'Your other devices will not be affected.') +
          row('App theme', '<select class="input-field rz-select" id="rz-theme"' + (premium ? '' : ' disabled') + '>' + themes.map(function (t) { return option(t, esc(word(t)), settings.accountTheme === t); }).join('') + '</select>',
            premium ? 'Plus themes show on the 2022 to 2026 websites.' : 'Exclusive themes need Plus.') +
          row('Language', '<span class="text-label">English</span>'));
        $('rz-year').onchange = function () { api('POST', '/_h/ryzon/website-year', { year: Number($('rz-year').value) }).then(function () { location.reload(); }, fail); };
        $('rz-mode').onchange = function () { api('POST', '/_h/accountsettings/v1/themes/user', { themeType: $('rz-mode').value }).then(function () { location.reload(); }, fail); };
        $('rz-theme').onchange = function () { api('POST', '/_h/apis/user-settings-api/v1/user-settings', { accountTheme: $('rz-theme').value }).then(function () { say('Theme saved.'); }, fail); };
      });
    }
  };

  function show() { return pages[tab]().catch(fail); }

  function mount() {
    var content = document.querySelector('#settings-container .tab-content'), menu = document.getElementById('vertical-menu');
    if (!content || !menu || !menu.querySelector('li.menu-option')) return false;
    if (document.getElementById('rz-ext')) return true;
    ext = document.createElement('div'); ext.id = 'rz-ext'; ext.style.display = 'none';
    ext.innerHTML = '<div id="rz-status" role="status"></div><div id="rz-body"></div>';
    content.appendChild(ext);
    body = document.getElementById('rz-body'); status = document.getElementById('rz-status');
    function close() {
      ext.style.display = 'none'; say('');
      [].forEach.call(content.children, function (c) { if (c !== ext) c.style.display = ''; });
      [].forEach.call(menu.querySelectorAll('.rz-extra'), function (li) { li.classList.remove('active'); });
    }
    function open(name) {
      tab = name; say('');
      [].forEach.call(content.children, function (c) { if (c !== ext) c.style.display = 'none'; });
      ext.style.display = '';
      [].forEach.call(menu.querySelectorAll('li.menu-option'), function (li) { li.classList.toggle('active', li.dataset.rz === name); });
      show();
    }
    extra.forEach(function (t) {
      var li = document.createElement('li');
      li.className = 'menu-option rz-extra'; li.dataset.rz = t[0];
      li.innerHTML = '<a class="rbx-tab-heading"><span class="font-caption-header">' + t[1] + '</span></a>';
      li.onclick = function () { open(t[0]); };
      menu.appendChild(li);
    });
    menu.addEventListener('click', function (e) {
      var li = e.target.closest && e.target.closest('li.menu-option');
      if (li && !li.classList.contains('rz-extra')) close();
    });
    // On a phone the tabs are a drop-down list (Angular builds and rebuilds it): the extra sections go into it too.
    function mobile() {
      var drop = document.querySelector('.tab-dropdown'), ul = drop && drop.querySelector('ul.dropdown-menu'), label = drop && drop.querySelector('.rbx-selection-label');
      if (!ul) return;
      extra.forEach(function (t) {
        if (ul.querySelector('[data-rzm="' + t[0] + '"]')) return;
        var li = document.createElement('li'); li.dataset.rzm = t[0]; li.innerHTML = '<a>' + t[1] + '</a>';
        li.onclick = function () { open(t[0]); if (label) label.textContent = t[1]; };
        ul.appendChild(li);
      });
      if (!ul.dataset.rzWired) {
        ul.dataset.rzWired = '1';
        ul.addEventListener('click', function (e) {
          var li = e.target.closest && e.target.closest('li');
          if (!li || li.dataset.rzm) return;
          close();
          if (label) label.textContent = li.textContent.trim();
        });
      }
    }
    new MutationObserver(mobile).observe(document.querySelector('.tab-dropdown') || document.body, { childList: true, subtree: true });
    mobile();
    var want = new URLSearchParams(location.search).get('tab'); want = alias[want] || want;
    if (extra.some(function (t) { return t[0] === want; })) open(want);
    return true;
  }
  var tries = 0, timer = setInterval(function () { if (mount() || ++tries > 80) clearInterval(timer); }, 250);
})();
