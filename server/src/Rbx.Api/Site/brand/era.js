// Settings › Browser preferences › Website year (WebsiteYear.cs): a dropdown under Mode, built from the same Foundation
// combobox/menu markup as Mode so every year theme styles it the same way. Picking a year switches in place: the new
// year's stylesheet loads, then replaces the old one; a failed save switches back and says so.
(() => {
  const FIRST = 2018, LAST = 2026;
  const YEARS = Array.from({ length: LAST - FIRST + 1 }, (_, i) => LAST - i);
  let csrf = (document.querySelector('meta[name="csrf-token"]') || {}).dataset?.token || '';

  async function save(year) {
    for (let attempt = 0; attempt < 2; attempt++) {
      const r = await fetch('/_h/ryzon/website-year', { method: 'POST', credentials: 'include', headers: { 'content-type': 'application/json', 'x-csrf-token': csrf }, body: JSON.stringify({ year }) });
      if (r.status === 403 && r.headers.get('x-csrf-token') && attempt === 0) { csrf = r.headers.get('x-csrf-token'); continue; }
      if (!r.ok) throw new Error('HTTP ' + r.status);
      return;
    }
  }

  function apply(year) {
    const old = document.getElementById('rz-era');
    const link = document.createElement('link');
    link.rel = 'stylesheet';
    link.href = old ? old.href.replace(/\/era\/\d{4}\.css/, '/era/' + year + '.css') : '/brand/era/' + year + '.css';
    // Swap only once the new sheet is in, so the page never shows unstyled in between.
    link.onload = () => { document.documentElement.dataset.era = year; if (old) old.remove(); link.id = 'rz-era'; };
    document.head.appendChild(link);
  }

  const STATE = '<div aria-hidden="true" data-testid="foundation-web-state-layer" class="absolute inset-[0] transition-colors group-hover/interactable:bg-[var(--color-state-hover)] group-active/interactable:bg-[var(--color-state-press)] group-disabled/interactable:bg-none"></div>';

  function picker() {
    let current = +document.documentElement.dataset.era || LAST;
    const s = document.createElement('section');
    s.className = 'rz-era-picker flex items-center gap-large';
    s.innerHTML =
      '<div class="fill basis-0 flex flex-col gap-xsmall"><h3 id="rz-era-heading" class="text-title-large content-emphasis padding-none">Website year</h3>' +
      '<p class="text-body-small content-muted margin-none">Browse Ryzon as the Roblox website looked in any year from 2018 to 2026. Saved to your account and this browser.</p>' +
      '<p class="rz-era-error text-body-small margin-none" role="alert" hidden></p></div>' +
      '<div class="rz-era-field flex flex-col gap-small fill basis-0">' +
      '<button type="button" role="combobox" aria-haspopup="listbox" aria-expanded="false" aria-controls="rz-era-list" aria-labelledby="rz-era-heading" class="relative clip group/interactable outline-none foundation-web-input flex items-center justify-between width-full cursor-pointer bg-none stroke-standard radius-medium height-1200 padding-x-large text-body-large stroke-contrast-alpha focus-within:stroke-system-emphasis content-default">' +
      STATE + '<div class="grow-1 text-truncate-split text-align-x-left"><span class="foundation-web-menu-item-title text-no-wrap text-truncate-split content-emphasis rz-era-value"></span></div>' +
      '<span aria-hidden="true" class="size-600 icon icon-regular-chevron-large-down content-default">▼</span></button>' +
      '<div class="rz-era-menu foundation-web-portal-zindex" hidden><div id="rz-era-list" role="listbox" aria-labelledby="rz-era-heading" tabindex="-1" class="foundation-web-menu bg-surface-100 stroke-standard stroke-default shadow-transient-high radius-large"><div role="group" class="padding-small">' +
      YEARS.map(y => '<button type="button" role="option" data-year="' + y + '" tabindex="-1" class="relative clip group/interactable focus-visible:outline-focus foundation-web-menu-item flex items-center content-default cursor-pointer stroke-none bg-none text-align-x-left width-full text-body-large padding-x-large padding-y-medium gap-x-large radius-medium">' +
        STATE + '<div class="grow-1 flex flex-col gap-y-xsmall"><span class="foundation-web-menu-item-title text-no-wrap content-emphasis">' + y + '</span></div></button>').join('') +
      '</div></div></div></div>';

    const btn = s.querySelector('[role=combobox]'), menu = s.querySelector('.rz-era-menu'), value = s.querySelector('.rz-era-value');
    const options = [...s.querySelectorAll('[role=option]')], err = s.querySelector('.rz-era-error');
    const show = () => { value.textContent = current; options.forEach(o => { const on = +o.dataset.year === current; o.setAttribute('aria-selected', on); o.dataset.state = on ? 'checked' : 'unchecked'; }); };
    const open = () => { menu.hidden = false; btn.setAttribute('aria-expanded', 'true'); (options.find(o => +o.dataset.year === current) || options[0]).focus(); };
    const close = (refocus) => { menu.hidden = true; btn.setAttribute('aria-expanded', 'false'); if (refocus) btn.focus(); };

    async function choose(year) {
      close(true);
      if (year === current) return;
      const prev = current;
      current = year; show(); err.hidden = true; apply(year);
      try { await save(year); if (year === 2021) location.reload(); }
      catch { current = prev; show(); apply(prev); err.textContent = "Couldn't save the website year. Try again."; err.hidden = false; }
    }

    btn.addEventListener('click', () => (menu.hidden ? open() : close(true)));
    btn.addEventListener('keydown', e => { if (['ArrowDown', 'ArrowUp', 'Enter', ' '].includes(e.key)) { e.preventDefault(); open(); } });
    menu.addEventListener('click', e => { const o = e.target.closest('[role=option]'); if (o) choose(+o.dataset.year); });
    menu.addEventListener('keydown', e => {
      const i = options.indexOf(document.activeElement);
      if (e.key === 'ArrowDown') { e.preventDefault(); options[Math.min(i + 1, options.length - 1)].focus(); }
      else if (e.key === 'ArrowUp') { e.preventDefault(); options[Math.max(i - 1, 0)].focus(); }
      else if (e.key === 'Home') { e.preventDefault(); options[0].focus(); }
      else if (e.key === 'End') { e.preventDefault(); options[options.length - 1].focus(); }
      else if (e.key === 'Escape' || e.key === 'Tab') { close(e.key === 'Escape'); }
      else if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); if (i >= 0) choose(+options[i].dataset.year); }
    });
    document.addEventListener('pointerdown', e => { if (!menu.hidden && !s.querySelector('.rz-era-field').contains(e.target)) close(false); });
    show();
    return s;
  }

  // React re-renders the tab's content; put the picker back whenever Browser preferences is showing without it.
  function mount() {
    const c = document.querySelector('section.settings-container-v2');
    if (!c || !/browser-preferences/.test(location.hash) || c.querySelector('.rz-era-picker')) return;
    const mode = c.querySelector(':scope > section');
    if (mode) mode.after(picker()); else c.appendChild(picker());
  }
  new MutationObserver(mount).observe(document.getElementById('settings-container') || document.body, { childList: true, subtree: true });
  addEventListener('hashchange', mount);
  mount();
})();
