// Creator Hub (create.<domain>): trims the mirrored create.roblox.com app down to Creations and puts our branding on it.
(function () {
  var q = 0;

  function trimDashboard() {
    var rails = Array.from(document.querySelectorAll('[data-testid="primary-rail-body"],nav,aside,[role="navigation"]'));
    document.querySelectorAll('a[href*="/dashboard/creations"]').forEach(function (a) {
      for (var p = a.parentElement, depth = 0; p && depth < 6; p = p.parentElement, depth++) {
        var links = p.querySelectorAll('a[href]');
        if (links.length > 25) break;
        if (Array.from(links).some(function (x) { return /\/dashboard\/analytics/.test(x.getAttribute('href') || ''); })) { rails.push(p); break; }
      }
    });
    rails.forEach(function (rail) {
      if (!rail.querySelector('a[href*="/dashboard/creations"]')) return;
      rail.querySelectorAll('a[href]').forEach(function (a) {
        var path; try { path = new URL(a.href, location.href).pathname; } catch (e) { return; }
        var label = (a.textContent || a.getAttribute('aria-label') || '').trim();
        if (label === 'Creator' || label === 'Ryzon') return;
        if (/^(Roblox|Roblox Website)$/.test(label)) { a.textContent = 'Ryzon'; a.href = location.origin.replace('//create.', '//') + '/'; return; }
        if (!/^\/dashboard\/(creations|analytics|collaboration|groups?)(\/|$)/.test(path)) a.hidden = true;
      });
      rail.querySelectorAll('button').forEach(function (b) {
        var label = (b.getAttribute('aria-label') || b.textContent || '').trim();
        if (/^(All tools|Studio|Open Studio)$/i.test(label)) b.hidden = true;
      });
    });
    document.querySelectorAll('[role="menuitem"]').forEach(function (item) { if (/^(Share links|Shared with me)$/i.test(item.textContent.trim())) item.hidden = true; });
    document.querySelectorAll('button[role="tab"],a[role="tab"],fieldset button').forEach(function (t) { if ((t.textContent || '').trim() === 'Avatars') { t.hidden = true; t.style.display = 'none'; } });
    document.querySelectorAll('button[aria-label="Search"],button[aria-label="Notifications"]').forEach(function (b) { b.hidden = true; });
    document.querySelectorAll('a').forEach(function (a) {
      if ((a.textContent || '').trim() === 'Creator' && a.querySelector('svg') && !a.querySelector('[data-ryzon-mark]')) {
        var svg = a.querySelector('svg'), img = document.createElement('img'); img.src = '/_h/create-brand/system-mark-white.png'; img.alt = ''; img.width = 24; img.height = 24; img.dataset.ryzonMark = 'true'; svg.replaceWith(img);
      }
    });
  }

  function sweep() {
    trimDashboard();
    ugcSweep();
  }

  // ---- UGC upload (whitelisted users) ------------------------------------------------------------------------------
  var ugcStatus = null, ugcLoading = false, csrf = '';
  var STYLE = '.ugc-drop{box-sizing:border-box;flex:0 0 100%;align-self:stretch;width:min(800px,100%);margin:24px auto;padding:48px 24px;border:1px dashed #393b3d;border-radius:8px;text-align:center;color:#bdbebe;font-size:12px;display:flex;flex-direction:column;align-items:center;gap:8px}.ugc-drop .ugc-up{background:#e3e5e8;color:#121215;border:0;border-radius:8px;padding:8px 14px;font:600 14px inherit;font-family:inherit;cursor:pointer;margin-bottom:8px}.ugc-drop .ugc-up:hover{background:#fff}.ugc-drop .ugc-b{color:#fff;font-weight:600;font-size:14px}.ugc-box{margin:24px 0;padding:0 8px;color:#fff;font-family:inherit}.ugc-head{display:flex;align-items:center;justify-content:space-between;margin-bottom:16px}.ugc-head h2{margin:0;font-size:20px;font-weight:700}' +
    '.ugc-btn{background:#335fff;color:#fff;border:0;border-radius:8px;padding:10px 18px;font:600 14px inherit;font-family:inherit;cursor:pointer}.ugc-btn:hover{background:#4a72ff}.ugc-btn.sec{background:#393b3d}.ugc-btn[disabled]{opacity:.5;cursor:default}' +
    '.ugc-tbl{width:100%;border-collapse:collapse;font-size:14px}.ugc-tbl th{text-align:left;color:#bdbebe;font-weight:600;padding:8px 10px;border-bottom:1px solid #393b3d}.ugc-tbl td{padding:10px;border-bottom:1px solid #2a2c2e}' +
    '.ugc-chip{display:inline-block;border-radius:100px;padding:2px 10px;font-size:12px;font-weight:600;background:#393b3d}.ugc-chip.Approved{background:#1f6f3a}.ugc-chip.Rejected{background:#8a2b2b}' +
    '.ugc-ov{position:fixed;inset:0;background:rgba(0,0,0,.6);z-index:2000;display:flex;align-items:center;justify-content:center}.ugc-md{background:#232527;color:#fff;border-radius:12px;width:min(480px,92vw);max-height:90vh;overflow:auto;box-shadow:0 8px 32px rgba(0,0,0,.5)}' +
    '.ugc-md h3{margin:0;padding:20px 24px 8px;font-size:20px;font-weight:700;text-align:center}.ugc-md .bd{padding:8px 24px 16px;font-size:15px;line-height:1.5;color:#e0e0e0}.ugc-md .ft{padding:8px 24px 24px;display:flex;gap:10px}.ugc-md .ft .ugc-btn{flex:1}' +
    '.ugc-tabs{display:flex;border-bottom:1px solid #393b3d;margin:0 24px}.ugc-tabs button{flex:1;background:none;border:0;border-bottom:2px solid transparent;color:#bdbebe;padding:12px;font:600 14px inherit;font-family:inherit;cursor:pointer}.ugc-tabs button.on{color:#fff;border-bottom-color:#fff}' +
    '.ugc-md label{display:block;font-size:13px;color:#bdbebe;margin:12px 0 4px}.ugc-md input[type=text],.ugc-md select,.ugc-md textarea{width:100%;box-sizing:border-box;background:#121215;border:1px solid #5a5c5e;border-radius:8px;color:#fff;padding:10px;font:14px inherit;font-family:inherit}' +
    '.ugc-err{color:#ff7a7a;font-size:13px;margin-top:10px;min-height:16px}.ugc-rules{margin:12px 0 0;padding:12px 14px;background:#121215;border-radius:8px;font-weight:600;text-align:center}';

  function el(tag, cls, html) { var e = document.createElement(tag); if (cls) e.className = cls; if (html != null) e.innerHTML = html; return e; }
  function esc(t) { return String(t == null ? '' : t).replace(/[&<>"]/g, function (c) { return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c]; }); }

  function post(path, body, isForm, method) {
    function go() {
      var h = { 'x-csrf-token': csrf };
      if (!isForm) h['content-type'] = 'application/json';
      return fetch(path, { method: method || 'POST', credentials: 'include', headers: h, body: isForm ? body : JSON.stringify(body) });
    }
    return go().then(function (r) {
      if (r.status === 403 && r.headers.get('x-csrf-token')) { csrf = r.headers.get('x-csrf-token'); return go(); }
      return r;
    }).then(function (r) { return r.json().catch(function () { return {}; }).then(function (j) { if (!r.ok) throw new Error((j.errors && j.errors[0] && j.errors[0].message) || 'Something went wrong. Try again.'); return j; }); });
  }

  function modal(title, bodyHtml, buttons) {
    var ov = el('div', 'ugc-ov'), md = el('div', 'ugc-md');
    md.appendChild(el('h3', '', esc(title))); var bd = el('div', 'bd', bodyHtml); md.appendChild(bd);
    var ft = el('div', 'ft'); buttons.forEach(function (b) { var x = el('button', 'ugc-btn' + (b.sec ? ' sec' : ''), esc(b.text)); x.onclick = function () { b.fn(ov, bd, x); }; ft.appendChild(x); });
    md.appendChild(ft); ov.appendChild(md); ov.addEventListener('mousedown', function (e) { if (e.target === ov) ov.remove(); });
    document.body.appendChild(ov); return { ov: ov, bd: bd };
  }

  function uploadDialog() {
    var m = modal('Upload UGC', '<div class="ugc-tabs"><button class="on" data-t="f">Fetch ID</button><button data-t="u">Upload file</button></div><div id="ugc-pane" style="padding:4px 0"></div><div class="ugc-err" id="ugc-err"></div>',
      [{ text: 'Cancel', sec: true, fn: function (ov) { ov.remove(); } }, { text: 'Submit', fn: submit }]);
    var mode = 'f', pane = m.bd.querySelector('#ugc-pane'), err = m.bd.querySelector('#ugc-err');
    var types = (ugcStatus.types || []).map(function (t) { return '<option>' + esc(t) + '</option>'; }).join('');
    function draw() {
      pane.innerHTML = mode === 'f'
        ? '<label>Roblox item link or ID</label><input type="text" id="u-link" placeholder="https://www.roblox.com/catalog/123456789/Item"><label>Name (optional)</label><input type="text" id="u-name" maxlength="60">'
        : '<label>Name</label><input type="text" id="u-name" maxlength="60"><label>Description</label><textarea id="u-desc" rows="3"></textarea><label>Accessory type</label><select id="u-type">' + types + '</select><label>Model file (.rbxm)</label><input type="file" id="u-file" accept=".rbxm" style="color:#bdbebe">';
    }
    draw();
    m.bd.querySelectorAll('.ugc-tabs button').forEach(function (b) { b.onclick = function () { mode = b.dataset.t; m.bd.querySelectorAll('.ugc-tabs button').forEach(function (x) { x.classList.toggle('on', x === b); }); err.textContent = ''; draw(); }; });
    function submit(ov, bd, btn) {
      err.textContent = ''; btn.disabled = true;
      var p;
      if (mode === 'f') p = post('/_h/create-api/ugc/fetch', { link: bd.querySelector('#u-link').value, name: bd.querySelector('#u-name').value || null });
      else {
        var f = bd.querySelector('#u-file').files[0]; if (!f) { err.textContent = 'Choose a .rbxm file.'; btn.disabled = false; return; }
        var fd = new FormData(); fd.append('file', f); fd.append('name', bd.querySelector('#u-name').value); fd.append('description', bd.querySelector('#u-desc').value); fd.append('assetType', bd.querySelector('#u-type').value);
        p = post('/_h/create-api/ugc/upload', fd, true);
      }
      p.then(function () { ov.remove(); ugcStatus = null; ugcLoading = false; var box = document.getElementById('ryz-ugc'); if (box) box.remove(); sweep(); },
        function (e) { err.textContent = e.message; btn.disabled = false; });
    }
  }

  function rulesPopup() {
    modal('UGC Rules', 'Before you upload, make sure your item follows these rules:<div class="ugc-rules">No copy of a Roblox limited or a retexture, must be appropriate</div><div style="margin-top:12px;color:#bdbebe">Submitting an accessory costs <b>' + (ugcStatus.fee || 20) + ' Robux</b>, charged when you submit. It is refunded if the item is rejected.</div>',
      [{ text: 'Cancel', sec: true, fn: function (ov) { ov.remove(); } }, { text: 'Accept', fn: function (ov) { ov.remove(); uploadDialog(); } }]);
  }

  // The native Avatar items page lists what you made and has its own "Upload Asset" flow for classic clothing.
  // Accessories and layered clothing are UGC: for whitelisted creators the same button opens the rules popup and the UGC dialog instead.
  function onUgcTab() { return /^AvatarItems/.test(new URLSearchParams(location.search).get('activeTab') || ''); }
  function accTab() { return /Acc/.test(new URLSearchParams(location.search).get('activeTab') || ''); }
  function startAccessory() { if (ugcStatus && ugcStatus.whitelisted) rulesPopup(); else modal('Upload UGC', 'You are not approved to upload UGC accessories yet.', [{ text: 'OK', fn: function (ov) { ov.remove(); } }]); }
  document.addEventListener('click', function (e) {
    var b = e.target.closest && e.target.closest('button');
    if (!b || !/^(Upload Asset|Create asset|Create Asset)$/.test((b.innerText || '').trim()) || !onUgcTab()) return;
    e.preventDefault(); e.stopPropagation();
    if (accTab()) startAccessory(); else clothingDialog();
  }, true);

  function clothingDialog() {
    var m = modal('Upload clothing', '<label>Type</label><select id="c-type"><option value="Shirt">Shirt</option><option value="Pants">Pants</option><option value="TShirt">T-Shirt</option></select><label>Name</label><input type="text" id="c-name" maxlength="50"><label>Description</label><textarea id="c-desc" rows="3"></textarea><label>Price (Robux)</label><input type="number" id="c-price" min="0" max="1000000000" step="1" value="0" style="width:140px"><label>Image (PNG)</label><input type="file" id="c-file" accept="image/png" style="color:#bdbebe"><div style="margin-top:8px;color:#bdbebe;font-size:12px">Shirts and pants use the 585 \u00d7 559 template. Uploading clothing is free. Set the price to 0 to give the item away.</div><div class="ugc-err" id="c-err"></div>',
      [{ text: 'Cancel', sec: true, fn: function (ov) { ov.remove(); } }, { text: 'Upload', fn: go }]);
    var err = m.bd.querySelector('#c-err');
    function go(ov, bd, btn) {
      err.textContent = ''; var f = bd.querySelector('#c-file').files[0], nm = bd.querySelector('#c-name').value.trim();
      if (!nm) { err.textContent = 'Give the item a name.'; return; } if (!f) { err.textContent = 'Choose a PNG image.'; return; }
      var pr = parseInt(bd.querySelector('#c-price').value || '0', 10);
      if (isNaN(pr) || pr < 0 || pr > 1000000000) { err.textContent = 'Enter a price between 0 and 1,000,000,000 Robux.'; return; }
      btn.disabled = true;
      var fd = new FormData(); fd.append('kind', bd.querySelector('#c-type').value); fd.append('name', nm); fd.append('description', bd.querySelector('#c-desc').value); fd.append('price', String(pr)); fd.append('file', f);
      post('/creator-hub/api/uploads', fd, true).then(function () { ov.remove(); location.reload(); }, function (e) { err.textContent = e.message; btn.disabled = false; });
    }
  }

  // Every Avatar items category gets the native "Add avatar items" upload box (dashed drop area with the grey Upload Asset button).
  // Where the page already has one (Classics) it is left alone; elsewhere (Clothing, Accessories, the item lists) the same design is added.
  // Its button, like the native one, is routed by the click interceptor above: accessories -> UGC rules popup, everything else -> the custom clothing dialog.
  function emptyState() {
    var h = Array.from(document.querySelectorAll('h1,h2,h3,h4,h5,h6,p,span,div')).find(function (n) { return n.children.length === 0 && /^Add avatar items$/.test((n.textContent || '').trim()); });
    return h ? h.parentElement : null;
  }
  function nativeDropzone() {
    return Array.from(document.querySelectorAll('div,span,p')).some(function (n) { return n.children.length === 0 && /^Drag and drop media here to upload$/.test((n.textContent || '').trim()) && !n.closest('#ryz-ugc'); });
  }
  function typeSection() {
    var l = Array.from(document.querySelectorAll('label,span,p,div')).filter(function (n) { return n.children.length === 0 && /^(Folder|Clothing Type|Accessories Type|Classics Type|Type)$/.test((n.textContent || '').trim()); })[0];
    if (!l) return null;
    var node = l; while (node.parentElement && node.parentElement.querySelectorAll('[role="combobox"],[role="button"],select,button').length === 0) node = node.parentElement;
    return node.parentElement && node.parentElement !== document.body ? node.parentElement : node;
  }
  function drawCreate(tab) {
    var kind = /Acc/.test(tab) ? 'a' : 'c';
    var box = document.getElementById('ryz-ugc');
    if (nativeDropzone()) { if (box) box.remove(); return; }
    var card = document.querySelector('[data-testid="item-card-testId"]'), grid = card && card.closest('.relative') && card.closest('.relative').parentElement;
    var es = emptyState(), anchor = es || grid || typeSection();
    if (!anchor) { if (box) box.remove(); return; }
    if (box && box.dataset.k === kind && box.previousElementSibling === anchor) return;
    if (box) box.remove();
    box = el('div', 'ugc-drop'); box.id = 'ryz-ugc'; box.dataset.k = kind;
    box.innerHTML = '<button class="ugc-up" type="button">Upload Asset</button><div class="ugc-s">Drag and drop media here to upload</div>' +
      '<div class="ugc-b">Max number of files: 1</div><div class="ugc-b">Format: ' + (kind === 'a' ? '*.rbxm, *.rbxmx' : '*.jpg, *.png') + '</div><div class="ugc-b">Max size per file: ' + (kind === 'a' ? '20 MB' : '6 MB') + '</div>';
    var go = function () { if (kind === 'a') startAccessory(); else clothingDialog(); };
    box.querySelector('.ugc-up').onclick = go;
    ['dragover', 'drop'].forEach(function (ev) { box.addEventListener(ev, function (e) { e.preventDefault(); if (ev === 'drop') go(); }); });
    anchor.parentElement.insertBefore(box, anchor.nextSibling);
  }

  function ugcSweep() {
    var tab = new URLSearchParams(location.search).get('activeTab') || '';
    var on = /\/dashboard\/creations$/.test(location.pathname.replace(/\/$/, '')) && /^AvatarItems/.test(tab);
    var box = document.getElementById('ryz-ugc');
    if (!on) { if (box) box.remove(); return; }
    if (!document.getElementById('ryz-ugc-css')) { var st = el('style'); st.id = 'ryz-ugc-css'; st.textContent = STYLE; document.head.appendChild(st); }
    if (ugcStatus) { drawCreate(tab); return; }
    if (ugcLoading) return; ugcLoading = true;
    fetch('/_h/create-api/ugc/status', { credentials: 'include' }).then(function (r) { return r.json(); }).then(function (j) { ugcStatus = j; ugcLoading = false; sweep(); }, function () { ugcLoading = false; });
  }


  // ---- Game upload (Experiences) ---------------------------------------------------------------------------------
  new MutationObserver(function () { if (!q) q = setTimeout(function () { q = 0; sweep(); }, 30); }).observe(document.documentElement, { childList: true, subtree: true });
  sweep();
})();
