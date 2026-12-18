/* Ryzon-specific reward policy; modal and subscription cards use the captured Roblox client. */
(() => {
  boostWelcome();
  const path = location.pathname;
  const profile = /^\/users\/(\d+)\/profile\/?$/.exec(path);
  if (profile) { profileBoostMark(profile[1]); return; }
  const economy = /^\/(upgrades\/robux|robux|plus|premium\/membership)\/?$/.test(path);
  const isPlus = path === '/plus' || path === '/premium/membership';
  const TILE = '[data-testid^="subscription-tile-"],[data-testid^="plus-bundle-card-"]';
  const auth = ['/', '/login', '/newlogin', '/createaccount', '/signup'].includes(path.toLowerCase());
  if (!economy && !auth) return;
  if (auth) {
    // Add Account (signed in): the sign-in form is an iframe in the site's page; the notice was seen at the first sign-in.
    if (document.getElementById('rz-add-account') || window.top !== window) return;
    if (!sessionStorage.getItem('ryzon-affiliation-v4')) affiliationGate();
    return;
  }

  // Plain DOM so the gate does not depend on the captured React bundles.
  function affiliationGate() {
    const gate = document.createElement('div');
    gate.className = 'ryzon-gate';
    gate.innerHTML = '<div class="ryzon-gate-card" role="dialog" aria-modal="true" aria-labelledby="ryzon-gate-title">'
      + '<h2 id="ryzon-gate-title">A quick heads-up</h2>'
      + '<p>Ryzon is a fan-built project and has no affiliation with, endorsement from, or connection to Roblox Corporation.</p>'
      + '<p>Use a password you have not used anywhere else, and do not enter your Roblox password or private details such as your real name, address or school.</p>'
      + '<p>Roblox and related names and logos are trademarks of Roblox Corporation.</p>'
      + '<label class="ryzon-gate-opt"><input type="checkbox" data-gate-private checked><span>I will keep private details to myself and use a unique password</span></label>'
      + '<label class="ryzon-gate-opt"><input type="checkbox" data-gate-unofficial><span>I understand Ryzon is unofficial and unaffiliated with Roblox</span></label>'
      + '<button class="ryzon-gate-accept loading" type="button" aria-disabled="true">'
      + '<svg aria-hidden="true" width="24" height="24" viewBox="0 0 20 20" fill="none">'
      + '<circle cx="10" cy="10" r="8" stroke="currentColor" stroke-width="1.5" stroke-linecap="round" stroke-dasharray="38 12"/>'
      + '</svg><span>Continue</span></button>'
      + '</div>';
    document.body.appendChild(gate);
    const first = gate.querySelector('[data-gate-private]');
    const second = gate.querySelector('[data-gate-unofficial]');
    const accept = gate.querySelector('.ryzon-gate-accept');
    let ready = false;
    const sync = () => {
      const open = first.checked && second.checked;
      if (ready && open) accept.removeAttribute('aria-disabled');
      else accept.setAttribute('aria-disabled', 'true');
    };
    first.addEventListener('change', sync);
    second.addEventListener('change', sync);
    setTimeout(() => { ready = true; accept.classList.remove('loading'); sync(); }, 3000);
    accept.addEventListener('click', () => {
      if (!ready || !(first.checked && second.checked)) return;
      sessionStorage.setItem('ryzon-affiliation-v4', '1');
      gate.remove();
    });
  }
  const ready = setInterval(() => {
    if (!window.React || !window.ReactDOM || !window.ReactStyleGuide?.SimpleModal) return;
    clearInterval(ready);
    const R = window.React, D = window.ReactDOM, Modal = window.ReactStyleGuide.SimpleModal;
    const el = R.createElement;
    function dialog(title, body, seconds = 0, action = 'OK', onAction) {
      const host = document.createElement('div'); document.body.append(host);
      const root = D.createRoot ? D.createRoot(host) : {render: node => D.render(node, host), unmount: () => D.unmountComponentAtNode(host)};
      function Content() {
        const [left, setLeft] = R.useState(seconds);
        R.useEffect(() => { if (!left) return; const t = setTimeout(() => setLeft(left - 1), 1000); return () => clearTimeout(t); }, [left]);
        const close = () => { if (left > 0) return; root.unmount(); host.remove(); onAction?.(); };
        return el(Modal, {show:true, title, body, actionButtonShow:true, actionButtonText:left ? `Please wait (${left})` : action,
          disableActionButton:left > 0, closeable:false, onAction:close, size:'sm'});
      }
      root.render(el(Content));
    }
    if (auth) return;
    let csrf = document.querySelector('meta[name="csrf-token"]')?.dataset.token || '';
    async function request(url, data) {
      const options = data === undefined ? {} : {method:'POST', headers:{'content-type':'application/json','x-csrf-token':csrf}, body:JSON.stringify(data)};
      let response = await fetch(url, options);
      if (response.status === 403 && response.headers.get('x-csrf-token') && data !== undefined) {
        csrf = response.headers.get('x-csrf-token'); options.headers['x-csrf-token'] = csrf; response = await fetch(url, options);
      }
      const body = await response.json();
      if (!response.ok) throw new Error(body.errors?.[0]?.message || 'Please try again.');
      return body;
    }
    // React owns these text nodes: change the node's value in place. Replacing it (textContent) leaves React holding a
    // detached node, and its next update of that button throws and unmounts the page.
    function setText(node, text) {
      const t = [...node.childNodes].find(c => c.nodeType === 3);
      if (!t) { if (!node.firstChild) node.appendChild(document.createTextNode(text)); return; }
      if (t.nodeValue !== text) t.nodeValue = text;
    }
    let state;
    async function claimPlus() {
      const result = await request('/v1/economy/plus/claim', {});
      dialog('Plus reward claimed', `${result.amount.toLocaleString()} Ryzon currency has been added to your account.`);
    }
    async function load() {
      state = await request('/v1/economy/status').catch(() => null);
    }
    // The hero "Subscribe" button claims Plus (it is free and verified through Discord).
    document.addEventListener('click', event => {
      const hero = isPlus && event.target.closest('button,a');
      if (!hero || hero.closest(TILE) || !/^(Subscribe|Claim Plus)$/.test(hero.textContent.trim())) return;
      event.preventDefault(); event.stopPropagation();
      claimPlus().catch(error => dialog('Plus membership', error.message));
    }, true);
    // Each tile's button says what it does for this account (both started as "Claim monthly reward"), and claims in place.
    // The tier comes from the tile's title (outside its buttons) and is remembered on the tile: reading the whole tile
    // would see our own "Included with Boost Plus" label, flip the tier, relabel, flip back, and never stop.
    const tierOf = tile => {
      if (tile.dataset.rzTier) return Number(tile.dataset.rzTier);
      const title = [...tile.querySelectorAll('*')].find(n => !n.children.length && !n.closest('button,a') && /(Boost|Ryzon) Plus|Plus 2000|Plus 150/.test(n.textContent));
      if (!title) return 150;
      const tier = /Boost|2000/.test(title.textContent) ? 2000 : 150;
      tile.dataset.rzTier = String(tier);
      return tier;
    };
    const nextDate = () => state?.nextPlusClaim ? new Date(state.nextPlusClaim).toLocaleDateString(undefined, { month: 'short', day: 'numeric' }) : '';
    function tileAction(tier) {
      if (!state) return null;
      if (!state.discordMember) return { text: 'Join Discord to claim', go: true };
      if (tier === 2000 && !state.booster) return { text: 'Boost to unlock', go: true };
      if (tier === 2000) return { text: 'Active · paid weekly', go: false };
      if (tier === 150 && state.booster) return { text: 'Included with Boost Plus', go: false };
      if (state.plusClaimable) return { text: `Claim ${tier.toLocaleString()} Robux`, go: true };
      return { text: nextDate() ? `Claimed · next ${nextDate()}` : 'Claimed', go: false };
    }
    const labelTiles = () => document.querySelectorAll(TILE).forEach(tile => {
      tile.querySelectorAll('*').forEach(n => { if (!n.children.length && /2,000 Robux every month/.test(n.textContent)) setText(n, '+200 Robux a week per boost (400 with 2), while you stay boosted'); });
      const action = tileAction(tierOf(tile)); if (!action) return;
      tile.querySelectorAll('button,a').forEach(b => {
        const leaf = [...b.querySelectorAll('*')].find(x => !x.children.length && x.textContent.trim()) || b;
        if (!/^(Claim|Claimed|Included|Active|Boost to|Join Discord|\$)/.test(leaf.textContent.trim())) return;
        setText(leaf, action.text);
        b.style.opacity = action.go ? '' : '.6'; b.style.cursor = action.go ? '' : 'default';
      });
    });
    document.addEventListener('click', event => {
      const tile = event.target.closest(TILE);
      if (!tile || !event.target.closest('button,a')) return;
      event.preventDefault(); event.stopPropagation();
      const tier = tierOf(tile), action = tileAction(tier);
      if (!state?.discordMember) { dialog('Ryzon Plus', 'Join the Ryzon Discord server and link your account with /link. Your membership is picked up automatically.', 0, 'Open Discord', () => window.open(state?.inviteUrl || 'https://discord.gg/qJT2P7JsNg', '_blank')); return; }
      if (tier === 2000 && !state.booster) { dialog('Boost Plus', 'Boost the Ryzon Discord server to unlock Boost Plus. It starts automatically as soon as you boost, and pays 200 Robux a week per boost (400 with 2 boosts) for every full week you stay boosted. Unboosting restarts the week.', 0, 'Open Discord', () => window.open(state?.inviteUrl || 'https://discord.gg/qJT2P7JsNg', '_blank')); return; }
      if (!action?.go) return;
      claimPlus().then(load).then(labelTiles).catch(error => dialog('Plus membership', error.message));
    }, true);
    load().then(labelTiles);
    new MutationObserver(labelTiles).observe(document.body, { childList: true, subtree: true, characterData: true });
    // Plus is free: the tiles carry no price
    const hidePrices = () => document.querySelectorAll(TILE.split(',').map(x => x + ' *').join(',')).forEach(n => {
      if (!n.children.length && !n.closest('button,a') && /^(Free|[$€£]\s?\d[\d.,]*(\s*\/\s*\w+)?)$/i.test(n.textContent.trim())) n.style.display = 'none';
    });
    // Plus is free: no "Starts at $x/month" line, no billing text, and claim buttons instead of price buttons
    const tidyPlus = () => {
      if (!isPlus) return;
      document.querySelectorAll('span,p,div').forEach(n => {
        const t = n.textContent.trim();
        if (!n.children.length || n.children.length <= 1) {
          if (/^Starts at\b/.test(t) && n.closest('div')) n.style.display = 'none';
          if (/^By clicking "Subscribe"/.test(t)) n.style.display = 'none';
          // Plus is free, so "Keep your Plus benefits for $0.00/month" says nothing.
          if (/^Keep your (Ryzon |Boost )?Plus benefits for/.test(t)) n.style.display = 'none';
        }
      });
      document.querySelectorAll('[data-testid^="plus-bundle-card-"] span').forEach(n => {
        const t = n.textContent.trim();
        if (!n.children.length && t === 'Plus 150') setText(n, 'Ryzon Plus');
        if (!n.children.length && t === 'Plus 2000') setText(n, 'Boost Plus');
      });
      document.querySelectorAll('h1 > span').forEach(n => {
        const t = n.textContent.trim();
        if (t === 'Our best deal.') setText(n, 'Free to join.');
        if (t === 'Unlock 20% off.') setText(n, 'Boost for 10% off.');
      });
      document.querySelectorAll('button,a').forEach(b => {
        const t = b.textContent.trim(), inTile = b.closest(TILE);
        if (inTile && /^\$0(\.00)?\s*\/\s*month$/i.test(t)) { const leaf = [...b.querySelectorAll('*')].find(x => !x.children.length && x.textContent.trim() === t) || b; setText(leaf, 'Claim'); }
        if (!inTile && t === 'Subscribe') { const leaf = [...b.querySelectorAll('*')].find(x => !x.children.length && x.textContent.trim() === 'Subscribe') || b; setText(leaf, 'Claim Plus'); }
      });
    };
    hidePrices(); tidyPlus();
    new MutationObserver(() => { hidePrices(); tidyPlus(); }).observe(document.body, { childList: true, subtree: true });
    // The plan marks in front of each tile's name: the Plus icon (Ryzon Plus) and the Boost Plus glyph (behind Features:BoostIcon)
    fetch('/brand/flags.json').then(r => r.json()).catch(() => ({})).then(flags => {
      const mark = () => document.querySelectorAll(TILE).forEach(tile => {
        if (tile.querySelector('.rz-boost, .rz-plus-mark')) return;
        const title = [...tile.querySelectorAll('*')].find(n => !n.children.length && /^(Boost|Ryzon) Plus$/.test(n.textContent.trim()));
        if (!title) return;
        const icon = document.createElement('i'); icon.setAttribute('aria-hidden', 'true');
        if (title.textContent.trim() === 'Boost Plus') {
          if (!flags.boostIcon) return;
          icon.className = 'rz-boost'; icon.style.marginRight = '6px'; icon.style.fontSize = '1.15em';
        } else icon.className = 'icon icon-regular-roblox-plus rz-plus-mark';
        title.insertBefore(icon, title.firstChild);
      });
      mark(); new MutationObserver(mark).observe(document.body, { childList: true, subtree: true });
    });
  }, 100);
  setTimeout(() => clearInterval(ready), 60000);
})();

// Boost Plus members get the original, full-colour mark beside their name on the profile (Features:BoostIcon).
function profileBoostMark(userId) {
  Promise.all([
    fetch('/brand/flags.json').then(r => r.json()).catch(() => ({})),
    fetch('/v1/users/' + userId + '/boost-plus', { credentials: 'same-origin' }).then(r => r.ok ? r.json() : {}).catch(() => ({})),
  ]).then(([flags, who]) => {
    if (!flags.boostIcon || !who.isBoostPlus) return;
    const place = () => {
      if (document.querySelector('.rz-boost-badge')) return;
      // the profile header's badge group (verified / Plus / staff), right after the name; every icon in it is 24x24 with a 4px gap
      const name = document.getElementById('profile-header-title-container-name');
      const row = name && name.nextElementSibling && name.nextElementSibling.classList.contains('inline-flex') ? name.nextElementSibling : null;
      if (!row) return;
      // Same element and size classes as the built-in verified / Plus / staff icons, so it gets their exact box. Built-ins are
      // single-colour masks; this mark is full colour, so it is a background drawn at the same 26/32 inset as their SVGs.
      const icon = document.createElement('span');
      icon.setAttribute('aria-label', 'Boost Plus'); icon.title = 'Boost Plus';
      icon.className = 'grow-0 shrink-0 basis-auto icon size-[var(--icon-size-large)] rz-boost-badge';
      icon.style.cssText = 'background:url(/brand/boost-plus.png) center/81.25% no-repeat;-webkit-mask:none;mask:none';
      row.appendChild(icon);
    };
    place(); new MutationObserver(place).observe(document.body, { childList: true, subtree: true });
  });
}

/* Footer links (Discord, Redeem): hard-coded DOM fallback so they appear even when the bundle patch doesn't apply. */
(function () {
  function ensure() {
    var uls = document.querySelectorAll('.footer ul.footer-links, footer ul.footer-links');
    for (var u = 0; u < uls.length; u++) {
      var ul = uls[u], priv = null, have = {}, items = ul.children;
      for (var i = 0; i < items.length; i++) {
        var txt = items[i].textContent.trim();
        if (/^Your Privacy Choices/.test(txt)) { priv = items[i]; items[i].style.display = ''; }
        else if (txt === 'Discord' || txt === 'Redeem') { have[txt] = items[i]; items[i].style.display = ''; }
        else if (items[i].style.display !== 'none') items[i].style.display = 'none';
      }
      function add(label, href, ext) {
        if (have[label]) return;
        var li = document.createElement('li'); li.className = 'footer-link';
        var a = document.createElement('a'); a.className = 'text-footer-nav'; a.href = href; a.rel = 'noreferrer'; a.target = ext ? '_blank' : '_self'; a.textContent = label;
        li.appendChild(a); ul.insertBefore(li, priv || null);
      }
      add('Discord', 'https://discord.gg/M2nr4J5VtQ', true);
      add('Redeem', '/redeem', false);
    }
  }
  var t = null; function sched() { if (t) return; t = setTimeout(function () { t = null; try { ensure(); } catch (e) { } }, 50); }
  new MutationObserver(sched).observe(document.documentElement, { childList: true, subtree: true }); sched();
})();

/* Account settings > Account info: the Email row is the linked Discord (label renamed, its button links Discord). */
(function () {
  if (!/^\/my\/account/i.test(location.pathname)) return;
  // The Email row's label is built into the component (not a translation): it reads Discord, like the rest of the row.
  function rename() {
    document.querySelectorAll('.account-info-inline-label').forEach(function (l) { var v = l.textContent.trim(); if (/^Email:?$/.test(v)) l.textContent = l.textContent.replace('Email', 'Discord'); else if (/^Passkey:?$/.test(v)) l.textContent = l.textContent.replace('Passkey', 'Discord Login'); });
  }
  var t = null; function sched() { if (t) return; t = setTimeout(function () { t = null; try { rename(); } catch (e) { } }, 100); }
  new MutationObserver(sched).observe(document.documentElement, { childList: true, subtree: true }); sched();
  // Account info's Email row is the linked Discord (renamed in the translations): its Add / edit button links Discord
  // instead of opening Roblox's email form.
  document.addEventListener('click', function (e) {
    var b = e.target && e.target.closest ? e.target.closest('button, a') : null;
    if (!b) return;
    for (var row = b.parentElement; row && row !== document.body; row = row.parentElement) {
      var labels = row.querySelectorAll('.account-info-inline-label');
      if (labels.length > 1) return;
      if (labels.length === 1) {
        if (!/^Discord:?$/.test(labels[0].textContent.trim())) return;
        e.preventDefault(); e.stopImmediatePropagation();
        location.href = '/auth/discord?return=' + encodeURIComponent('/my/account');
        return;
      }
    }
  }, true);
})();

/* Roblox's "add an email" prompts (Finish Account Setup at logout, purchases): the account's email is its linked Discord,
   so the email field is hidden and the button links Discord, coming back to the page. The wording is ChromeTrim's. */
(function () {
  function isEmailForm(modal) { return !!(modal && modal.querySelector('input.verification-upsell-modal-input[type=email]')); }
  if (!document.getElementById('rz-discord-upsell-css')) {
    var st = document.createElement('style'); st.id = 'rz-discord-upsell-css';
    st.textContent = 'input.verification-upsell-modal-input[type=email]{display:none!important}';
    document.head.appendChild(st);
  }
  document.addEventListener('click', function (e) {
    var b = e.target && e.target.closest ? e.target.closest('.verification-upsell-btn') : null;
    if (!b || !isEmailForm(b.closest('.modal-content'))) return;
    e.preventDefault(); e.stopImmediatePropagation();
    location.href = '/auth/discord?return=' + encodeURIComponent(location.pathname + location.search);
  }, true);
})();

// Avatar page: the desktop app's Accessory Adjustment (sliders) and Edit Profile Picture (person + camera) buttons,
// next to the 2D/3D toggle and styled like it, opening /my/avatar/adjust and /my/avatar/profile-picture
(function () {
  if (!/^\/my\/(avatar|character\.aspx)\/?$/i.test(location.pathname)) return;
  if (!document.getElementById('ryz-builder-icons')) {
    const st = document.createElement('style'); st.id = 'ryz-builder-icons';
    st.textContent = "@font-face{font-family:'BuilderIcons';src:url('/avatar-studio/BuilderIcons-Regular.woff2') format('woff2');font-display:block}"
      + '.ryz-avatar-tools{position:absolute;display:flex;gap:8px;z-index:2}'
      + ".ryz-avatar-tools button{min-width:0;width:40px;padding:0;display:inline-flex;align-items:center;justify-content:center}"
      + ".ryz-avatar-tools i{font-family:'BuilderIcons';font-style:normal;font-size:22px;line-height:1;font-feature-settings:'liga';-webkit-font-smoothing:antialiased}";
    document.head.appendChild(st);
  }
  const TOOLS = [['three-sliders-horizontal', '/my/avatar/adjust', 'Accessory Adjustment'], ['person-photo-camera', '/my/avatar/profile-picture', 'Edit Profile Picture']];
  function place() {
    const toggle = document.querySelector('#UserAvatar .toggle-three-dee');
    const holder = toggle && toggle.parentElement;
    if (!holder) return;
    if (holder.querySelector('.ryz-avatar-tools')) return align();
    const box = document.createElement('div'); box.className = 'ryz-avatar-tools';
    for (const [icon, href, label] of TOOLS) {
      const b = document.createElement('button'); b.type = 'button'; b.className = toggle.className.replace('toggle-three-dee', '').trim();
      b.title = label; b.setAttribute('aria-label', label);
      const i = document.createElement('i'); i.textContent = icon; b.appendChild(i);
      b.addEventListener('click', () => {
        const dark=document.body.classList.contains('dark-theme')||document.documentElement.classList.contains('dark-theme');
        const light=document.body.classList.contains('light-theme')||document.documentElement.classList.contains('light-theme');
        const theme=dark?'dark':light?'light':document.documentElement.dataset.theme;
        if(theme==='dark'||theme==='light'){try{sessionStorage.setItem('ryzon-avatar-theme',theme);}catch(e){}location.href=href+'?theme='+theme;}
        else location.href=href;
      });
      box.appendChild(b);
    }
    if (getComputedStyle(holder).position === 'static') holder.style.position = 'relative';
    holder.appendChild(box);
    align();
  }
  // same row as the toggle, at the left edge of the avatar thumbnail (the toggle sits at its right edge)
  function align() {
    const toggle = document.querySelector('#UserAvatar .toggle-three-dee'), box = document.querySelector('.ryz-avatar-tools'), frame = document.getElementById('UserAvatar');
    if (!toggle || !box || !frame) return;
    const h = box.parentElement.getBoundingClientRect(), t = toggle.getBoundingClientRect(), f = frame.getBoundingClientRect();
    box.style.top = (t.top - h.top) + 'px'; box.style.bottom = 'auto';
    box.style.left = Math.max(0, f.left - h.left + (f.right - t.right)) + 'px';
  }
  addEventListener('resize', align);
  new MutationObserver(place).observe(document.documentElement, { childList: true, subtree: true });
  place();
})();

// Keep standalone avatar screens consistent with the theme currently displayed by the site.
(function(){
 function remember(){
  const h=document.documentElement,b=document.body;
  const dark=h.classList.contains('dark-theme')||b?.classList.contains('dark-theme');
  const light=h.classList.contains('light-theme')||b?.classList.contains('light-theme');
  const theme=dark?'dark':light?'light':h.dataset.theme;
  if(theme==='dark'||theme==='light')try{sessionStorage.setItem('ryzon-avatar-theme',theme);}catch(e){}
 }
 const observer=new MutationObserver(remember);
 observer.observe(document.documentElement,{attributes:true,attributeFilter:['class','data-theme']});
 if(document.body)observer.observe(document.body,{attributes:true,attributeFilter:['class']});
 remember();document.addEventListener('DOMContentLoaded',()=>{if(document.body)observer.observe(document.body,{attributes:true,attributeFilter:['class']});remember();});
})();

// Avatar page: the equipped background behind the avatar preview, in 2D and 3D alike (the 3D viewer's canvas is
// transparent, so painting .avatar-back shows through it). Animated GIF and WebP backgrounds play. It follows the
// editor live: equipping or removing a background (the avatar PATCH's backgroundRequestModel) and reloads of the avatar.
(function () {
  if (!/^\/my\/(avatar|character\.aspx)\/?$/i.test(location.pathname)) return;
  // Background pictures are stored under 8e15 + the item id (ProfileBackgrounds.ImageAssetId).
  const url = id => id ? '/uploaded-assets/' + (8000000000000000n + BigInt(id)).toString() : null;
  let current = null;
  function paint() {
    const back = document.querySelector('#UserAvatar .avatar-back') || document.querySelector('.avatar-back');
    if (!back) return;
    const want = current ? 'url("' + current + '")' : '';
    if (back.dataset.ryzBackground === (current || '')) return;
    back.dataset.ryzBackground = current || '';
    if (want) {
      back.style.setProperty('background-image', want, 'important');
      back.style.setProperty('background-size', 'cover', 'important');
      back.style.setProperty('background-position', 'center', 'important');
      // a wide picture is stretched to fit rather than cropped
      const pic = new Image(), mine = current;
      pic.onload = () => { if (current === mine && pic.naturalWidth > pic.naturalHeight) back.style.setProperty('background-size', '100% 100%', 'important'); };
      pic.src = current;
      back.style.setProperty('background-repeat', 'no-repeat', 'important');
    } else ['background-image', 'background-size', 'background-position', 'background-repeat'].forEach(p => back.style.removeProperty(p));
  }
  function set(id) { const next = url(id); if (next === current) return; current = next; const b = document.querySelector('.avatar-back'); if (b) delete b.dataset.ryzBackground; paint(); }
  function fromAvatar(o) {
    if (!o || typeof o !== 'object') return;
    if ('equippedBackgroundAssetId' in o) return set(o.equippedBackgroundAssetId);
    const c = o.avatarConfigurations; if (c && typeof c === 'object') set(c.background && c.background.backgroundAsset && c.background.backgroundAsset.id);
  }
  function fromRequest(body) {
    if (typeof body !== 'string' || body.indexOf('backgroundRequestModel') < 0) return;
    try { const o = JSON.parse(body); const m = (o.updateAvatarConfig || o.updateOutfitConfig || {}).backgroundRequestModel; if (m) set(m.id); } catch (e) { }
  }
  const isAvatar = u => /\/avatar\/v\d\/avatar(\?|$)/.test(u || '');
  const open = XMLHttpRequest.prototype.open, send = XMLHttpRequest.prototype.send;
  XMLHttpRequest.prototype.open = function (m, u) { this._ryzUrl = String(u); this._ryzMethod = String(m).toUpperCase(); return open.apply(this, arguments); };
  XMLHttpRequest.prototype.send = function (body) {
    if (isAvatar(this._ryzUrl)) {
      if (this._ryzMethod !== 'GET') fromRequest(body);
      else this.addEventListener('load', function () { if (this.status === 200) try { fromAvatar(JSON.parse(this.responseText)); } catch (e) { } });
    }
    return send.apply(this, arguments);
  };
  const f = window.fetch;
  if (f) window.fetch = function (input, init) {
    const u = typeof input === 'string' ? input : input && input.url, m = ((init && init.method) || (input && input.method) || 'GET').toUpperCase();
    if (isAvatar(u) && m !== 'GET') fromRequest(init && init.body);
    const r = f.apply(this, arguments);
    if (isAvatar(u) && m === 'GET') r.then(x => x.ok && x.clone().json().then(fromAvatar)).catch(() => { });
    return r;
  };
  // The avatar as saved when the page opened (the editor's own first load may have run before this script).
  (f || fetch)('/_h/avatar/v4/avatar', { credentials: 'include' }).then(r => r.ok ? r.json() : null).then(fromAvatar).catch(() => { });
  new MutationObserver(paint).observe(document.documentElement, { childList: true, subtree: true });
})();

// Profile: the avatar header keeps the user's background in 3D. Roblox's profile swaps the header to its default
// background (profile-avatar-background-empty-state) while the 3D viewer is open; put the equipped background back
// (animated ones too) since the viewer's canvas is transparent.
(function () {
  const m = location.pathname.match(/^\/users\/(\d+)\/profile\/?$/i);
  if (!m) return;
  const With = 'profile-avatar-background-with-image', Empty = 'profile-avatar-background-empty-state';
  let image = null;
  // Roblox draws the header picture at 250% of its height, which only its own wide artwork is broad enough for: a square one
  // leaves bare strips at the sides. Pictures fill the header instead; a wide one is stretched to it, not cropped to a strip.
  const sizes = {};
  function fit(e) {
    const url = (getComputedStyle(e).backgroundImage.match(/url\("?(.*?)"?\)/) || [])[1];
    if (!url) return;
    if (!(url in sizes)) { sizes[url] = 0; const i = new Image(); i.onload = () => { sizes[url] = i.naturalWidth / i.naturalHeight; fitAll(); }; i.src = url; }
    const size = sizes[url] > 1 ? '100% 100%' : 'cover';
    if (e.style.backgroundSize === size) return;
    e.style.setProperty('background-size', size, 'important'); e.style.setProperty('background-position', 'center', 'important');
  }
  const fitAll = () => document.querySelectorAll('.' + With).forEach(fit);
  addEventListener('resize', fitAll);
  function keep() {
    if (image) for (const e of document.querySelectorAll('.' + Empty)) {
      e.classList.remove(Empty); e.classList.add(With); e.dataset.ryzBackground = '1';
      e.style.setProperty('background-image', 'url("' + image + '")', 'important');
    }
    fitAll();
  }
  const csrf = () => (document.querySelector('meta[name="csrf-token"]') || {}).dataset?.token || '';
  function load(token) {
    return fetch('/_h/apis/profile-platform-api/v1/profiles/get', {
      method: 'POST', credentials: 'include', headers: { 'content-type': 'application/json', 'x-csrf-token': token || csrf() },
      body: JSON.stringify({ profileId: m[1], profileType: 'User', components: [{ component: 'ProfileBackground' }] }),
    }).then(r => r.status === 403 && r.headers.get('x-csrf-token') && !token ? load(r.headers.get('x-csrf-token')) : r.ok ? r.json() : null);
  }
  load().then(o => {
    const id = o && o.components && o.components.ProfileBackground && o.components.ProfileBackground.assetId;
    if (!id) return;
    image = '/uploaded-assets/' + (8000000000000000n + BigInt(id)).toString();
    keep();
  }).catch(() => { });
  new MutationObserver(keep).observe(document.documentElement, { childList: true, subtree: true, attributes: true, attributeFilter: ['class'] });
})();

// Game pages: a grey "Play in Browser" button under the Play button, which opens the browser player.
(() => {
  const match = location.pathname.match(/^(?:\/[a-z]{2})?\/games\/(\d+)(?:\/|$)/);
  if (!match) return;
  const style = document.createElement('style');
  style.textContent = '#ryzon-play-web{display:flex;align-items:center;justify-content:center;gap:8px;box-sizing:border-box;width:100%;'
    + 'min-height:44px;margin:8px 0 0;padding:8px 16px;border-radius:8px;background:#393b3d;color:#fff !important;'
    + 'font-size:16px;font-weight:600;text-decoration:none !important;cursor:pointer;transition:background .15s}'
    + '#ryzon-play-web:hover{background:#4a4c4f}#ryzon-play-web:active{background:#2c2e30}'
    + '#ryzon-play-web svg{width:18px;height:18px;fill:currentColor;flex:none}';
  document.head.appendChild(style);
  const add = () => {
    const play = document.getElementById('game-details-play-button-container');
    if (!play) return;
    let link = document.getElementById('ryzon-play-web');
    if (!link) {
      link = document.createElement('a');
      link.id = 'ryzon-play-web';
      link.href = '/games/start?placeId=' + match[1];
      link.title = 'Play in your browser, no install needed';
      link.innerHTML = '<svg viewBox="0 0 24 24" aria-hidden="true"><path d="M12 2a10 10 0 1 0 0 20 10 10 0 0 0 0-20zm6.9 6h-2.9a15.7 15.7 0 0 0-1.4-3.6A8 8 0 0 1 18.9 8zM12 4c.8 1.2 1.5 2.5 1.9 4h-3.8c.4-1.4 1.1-2.8 1.9-4zM4.3 14a8.2 8.2 0 0 1 0-4h3.4a16.5 16.5 0 0 0 0 4H4.3zm.8 2h2.9c.3 1.3.8 2.5 1.4 3.6A8 8 0 0 1 5.1 16zM8 8H5.1a8 8 0 0 1 4.3-3.6C8.8 5.5 8.3 6.7 8 8zm4 12c-.8-1.2-1.5-2.5-1.9-4h3.8c-.4 1.4-1.1 2.8-1.9 4zm2.3-6H9.7a14.7 14.7 0 0 1 0-4h4.6a14.7 14.7 0 0 1 0 4zm.3 5.6c.6-1.1 1.1-2.3 1.4-3.6h2.9a8 8 0 0 1-4.3 3.6zm1.7-5.6a16.5 16.5 0 0 0 0-4h3.4a8.2 8.2 0 0 1 0 4h-3.4z"/></svg><span>Play in Browser</span>';
    }
    if (link.previousElementSibling !== play) play.insertAdjacentElement('afterend', link);
    const button = play.querySelector('button');
    if (button && button.offsetWidth) link.style.maxWidth = button.offsetWidth + 'px';
  };
  new MutationObserver(add).observe(document.documentElement, { childList: true, subtree: true });
  add();
})();

// "You're now a member of Boost Plus": once, on the first page visited after boosting (EconomyController.BoostWelcome).
// Checked at most every two minutes per browser so ordinary browsing doesn't ask on every page.
function boostWelcome() {
  if (window.top !== window || !/data-userid="\d+"/.test(document.querySelector('meta[name="user-data"]')?.outerHTML || '')) return;
  try { if (Date.now() - Number(localStorage.getItem('rz-boost-welcome-at') || 0) < 120000) return; localStorage.setItem('rz-boost-welcome-at', String(Date.now())); } catch (e) {}
  fetch('/v1/economy/boost-welcome', { credentials: 'same-origin' }).then(r => r.ok ? r.json() : null).catch(() => null).then(w => {
    if (!w?.show) return;
    const show = () => {
      const css = document.createElement('style');
      css.textContent = '.rz-bw{position:fixed;inset:0;z-index:10050;display:flex;align-items:center;justify-content:center;background:rgba(0,0,0,.6)}'
        + '.rz-bw-card{width:min(400px,calc(100vw - 32px));box-sizing:border-box;padding:32px 24px 24px;border-radius:16px;background:#fff;color:#121215;text-align:center;font-family:"Builder Sans",HCo Gotham SSm,Helvetica Neue,Helvetica,Arial,sans-serif;box-shadow:0 12px 40px rgba(0,0,0,.35)}'
        + '.dark-theme .rz-bw-card{background:#232527;color:#fff}'
        + '.rz-bw-card img{width:72px;height:72px;margin:0 auto 16px;display:block}'
        + '.rz-bw-card h2{margin:0 0 8px;font-size:22px;font-weight:700;line-height:28px}'
        + '.rz-bw-card p{margin:0 0 24px;font-size:15px;line-height:22px;opacity:.8}'
        + '.rz-bw-card button{width:100%;height:44px;border:0;border-radius:8px;background:#335fff;color:#fff;font:inherit;font-size:16px;font-weight:700;cursor:pointer}'
        + '.rz-bw-card button:hover{background:#2a50e0}';
      const gate = document.createElement('div'); gate.className = 'rz-bw';
      const until = w.expiresAt ? new Date(w.expiresAt).toLocaleDateString(undefined, { month: 'long', day: 'numeric' }) : '';
      gate.innerHTML = '<div class="rz-bw-card" role="dialog" aria-modal="true" aria-labelledby="rz-bw-title"><img src="/brand/boost-plus.png" alt="">'
        + '<h2 id="rz-bw-title">You&#39;re now a member of Boost Plus</h2>'
        + '<p>Thanks for boosting!' + (until ? ' Boost Plus is active until ' + until + '.' : '') + ' You get 200 Robux for every full week you stay boosted (400 with 2 boosts).</p>'
        + '<button type="button">Continue</button></div>';
      document.head.appendChild(css); document.body.appendChild(gate);
      gate.querySelector('button').addEventListener('click', () => {
        gate.remove();
        const csrf = document.querySelector('meta[name="csrf-token"]')?.dataset.token || '';
        const send = token => fetch('/v1/economy/boost-welcome/seen', { method: 'POST', credentials: 'same-origin', headers: { 'content-type': 'application/json', 'x-csrf-token': token }, body: '{}' });
        send(csrf).then(r => { const t = r.headers.get('x-csrf-token'); if (r.status === 403 && t) send(t); }).catch(() => {});
      });
    };
    if (document.body) show(); else document.addEventListener('DOMContentLoaded', show);
  });
}
