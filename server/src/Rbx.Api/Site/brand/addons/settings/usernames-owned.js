// Settings › Account info › Owned Usernames (Site/Usernames/OwnedUsernames.cs): donors own up to 4 names; a dropdown
// (Website year's Foundation combobox markup, see era.js) switches the active one, a field claims more, rows release.
// Registered into the Settings redesign's info:after-discord slot (docs/expansion/SETTINGS-LAYOUT.md).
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
  const esc = s => String(s).replace(/[&<>"']/g, c => '&#' + c.charCodeAt(0) + ';');
  const STATE = '<div aria-hidden="true" class="absolute inset-[0] transition-colors group-hover/interactable:bg-[var(--color-state-hover)] group-active/interactable:bg-[var(--color-state-press)]"></div>';
  const BTN = 'foundation-web-button relative clip group/interactable flex items-center justify-center stroke-standard radius-medium height-1000 padding-x-medium text-label-medium bg-shift-300 content-action-utility stroke-none cursor-pointer';

  function mount(el) {
    let st = null, busy = false;
    const msg = (text, ok) => { const m = el.querySelector('.rz-un-msg'); if (m) { m.textContent = text || ''; m.className = 'rz-un-msg text-body-small margin-none ' + (ok ? 'rz-un-ok' : 'rz-un-error'); m.hidden = !text; } };
    async function run(fn, okText) {
      if (busy) return; busy = true;
      try { st = await fn(); render(); msg(okText, true); } catch (e) { msg(e.message); } finally { busy = false; }
    }

    function render() {
      const eligible = st.limit > 1;
      el.innerHTML =
        '<p class="text-body-medium content-default margin-none">Active: <b class="content-emphasis">' + esc(st.active) + '</b></p>' +
        '<p class="text-body-small content-muted margin-none">' + (eligible
          ? 'You own ' + st.count + ' of ' + st.limit + ' usernames. Switching changes your username and display name; your profile, friends and items stay the same.'
          : 'Donors can claim more than one username: $50 to own 2 names, $100 for 3, $200 for 4. Anyone can buy or trade for usernames in the Username Market below.') + '</p>' +
        (st.count > st.limit ? '<p class="text-body-small rz-un-error margin-none">Your donor perk now covers ' + st.limit + ' username(s). Your names stay reserved for you; release some to switch again.</p>' : '') +
        (st.owned.length > 1 ?
          '<div class="rz-un-field flex flex-col gap-small" style="margin-top:12px">' +
          '<button type="button" role="combobox" aria-haspopup="listbox" aria-expanded="false" aria-label="Active username" class="relative clip group/interactable outline-none foundation-web-input flex items-center justify-between width-full cursor-pointer bg-none stroke-standard radius-medium height-1200 padding-x-large text-body-large stroke-contrast-alpha content-default">' +
          STATE + '<div class="grow-1 text-truncate-split text-align-x-left"><span class="foundation-web-menu-item-title content-emphasis">' + esc(st.active) + '</span></div>' +
          '<span aria-hidden="true" class="size-600 icon icon-regular-chevron-large-down content-default">▼</span></button>' +
          '<div class="rz-un-menu foundation-web-portal-zindex" hidden><div role="listbox" tabindex="-1" class="foundation-web-menu bg-surface-100 stroke-standard stroke-default shadow-transient-high radius-large"><div role="group" class="padding-small">' +
          st.owned.map(o => '<div role="option" data-name="' + esc(o.username) + '" aria-selected="' + o.active + '" tabindex="-1" class="relative clip group/interactable foundation-web-menu-item flex items-center justify-between gap-medium content-default cursor-pointer stroke-none bg-none text-align-x-left width-full text-body-large padding-x-large padding-y-medium radius-medium">' +
            STATE + '<span class="foundation-web-menu-item-title content-emphasis">' + esc(o.username) + (o.active ? ' (active)' : '') + '</span>' +
            (o.active ? '' : '<button type="button" class="' + BTN + '" data-release="' + esc(o.username) + '" aria-label="Release ' + esc(o.username) + '">' + STATE + 'Release</button>') + '</div>').join('') +
          '</div></div></div></div>' : '') +
        (st.canClaim ?
          '<div class="rz-un-claim" style="margin-top:12px"><input type="text" maxlength="20" autocomplete="off" spellcheck="false" placeholder="Claim a username" aria-label="Username to claim" class="foundation-web-input bg-none stroke-standard radius-medium height-1000 padding-x-medium text-body-medium stroke-contrast-alpha content-default">' +
          '<button type="button" class="' + BTN + ' rz-un-claim-btn" disabled>' + STATE + 'Claim</button></div>' : '') +
        '<p class="rz-un-msg text-body-small margin-none" role="alert" hidden></p>';
      wire();
    }

    function wire() {
      const btn = el.querySelector('[role=combobox]'), menu = el.querySelector('.rz-un-menu');
      if (btn) {
        const options = [...el.querySelectorAll('[role=option]')];
        const close = f => { menu.hidden = true; btn.setAttribute('aria-expanded', 'false'); if (f) btn.focus(); };
        const open = () => { menu.hidden = false; btn.setAttribute('aria-expanded', 'true'); (options.find(o => o.getAttribute('aria-selected') === 'true') || options[0]).focus(); };
        const choose = name => {
          close(true);
          if (name.toLowerCase() === st.active.toLowerCase()) return;
          if (!confirm('Switch your active username to "' + name + '"? Everyone will see you as ' + name + '. "' + st.active + '" stays yours.')) return;
          run(() => api('/_h/ryzon/usernames/switch', { username: name }), 'You are now ' + name + '.');
        };
        btn.addEventListener('click', () => (menu.hidden ? open() : close(true)));
        btn.addEventListener('keydown', e => { if (['ArrowDown', 'ArrowUp', 'Enter', ' '].includes(e.key)) { e.preventDefault(); open(); } });
        menu.addEventListener('click', e => {
          const r = e.target.closest('[data-release]');
          if (r) { close(true); if (confirm('Release "' + r.dataset.release + '"? Anyone will be able to take it, and you may not get it back.')) run(() => api('/_h/ryzon/usernames/release', { username: r.dataset.release }), '"' + r.dataset.release + '" released.'); return; }
          const o = e.target.closest('[role=option]'); if (o) choose(o.dataset.name);
        });
        menu.addEventListener('keydown', e => {
          const i = options.indexOf(document.activeElement);
          if (e.key === 'ArrowDown') { e.preventDefault(); options[Math.min(i + 1, options.length - 1)].focus(); }
          else if (e.key === 'ArrowUp') { e.preventDefault(); options[Math.max(i - 1, 0)].focus(); }
          else if (e.key === 'Escape' || e.key === 'Tab') close(e.key === 'Escape');
          else if ((e.key === 'Enter' || e.key === ' ') && i >= 0) { e.preventDefault(); choose(options[i].dataset.name); }
        });
        document.addEventListener('pointerdown', e => { if (!menu.hidden && !el.querySelector('.rz-un-field')?.contains(e.target)) close(false); });
      }
      const input = el.querySelector('.rz-un-claim input'), claim = el.querySelector('.rz-un-claim-btn');
      if (input) {
        let timer, seq = 0;
        input.addEventListener('input', () => {
          clearTimeout(timer); claim.disabled = true; msg('');
          const name = input.value.trim(), my = ++seq;
          if (!name) return;
          // the signup form's own availability check (it knows owned names)
          timer = setTimeout(async () => {
            try {
              const r = await api('/_h/auth/v1/usernames/validate', { username: name, context: 'UsernameChange' });
              if (my !== seq) return;
              if (r.code === 0) { claim.disabled = false; msg('"' + name + '" is available.', true); }
              else msg(r.code === 1 ? 'That username is taken.' : 'Usernames are 3-20 letters or numbers, with at most one underscore (not first or last).');
            } catch (e) { if (my === seq) msg(e.message); }
          }, 350);
        });
        claim.addEventListener('click', () => {
          const name = input.value.trim();
          if (name) run(() => api('/_h/ryzon/usernames/claim', { username: name }), 'You now own "' + name + '".');
        });
      }
    }

    el.innerHTML = '<p class="text-body-small content-muted margin-none">Loading…</p>';
    api('/_h/ryzon/usernames').then(s => { st = s; render(); })
      .catch(() => { el.innerHTML = '<p class="text-body-small rz-un-error margin-none">Couldn\'t load your usernames. Refresh to try again.</p>'; });
  }

  (window.rzSettings = window.rzSettings || []).push({ key: 'usernames', tab: 'info', slot: 'after-discord', order: 10, title: 'Owned Usernames', description: 'Usernames you own. Only you can use them; switch which one is active.', mount });
})();
