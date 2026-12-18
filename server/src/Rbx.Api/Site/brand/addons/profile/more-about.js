// Profile "More" (the About dialog): the owner's Discord card when they turned on "Show my Discord username on my
// profile", sales statistics and the donor tier under Statistics. Built from the dialog's own markup, so each Website year styles it
// like the rest of the dialog. Social links were removed from Ryzon, so that empty section is hidden.
// Data: GET /_h/ryzon/users/{id}/profile-more (Site/SettingsExtras/DiscordDisplay.cs, Site/SalesStats/SalesStats.cs).
(() => {
  const id = (/\/users\/(\d+)\/profile/.exec(location.pathname) || [])[1];
  if (!id) return;
  let data = null, failed = false;
  const load = () => fetch('/_h/ryzon/users/' + id + '/profile-more', { credentials: 'include' })
    .then(r => (r.ok ? r.json() : Promise.reject(r.status)))
    .then(d => { data = d; failed = false; fill(); }, () => { failed = true; fill(); });
  load();

  const h = (tag, cls, text) => { const e = document.createElement(tag); if (cls) e.className = cls; if (text != null) e.textContent = text; return e; };
  const fmt = n => Number(n).toLocaleString('en-US');

  function section(title) {
    const s = h('div', 'gap-small flex flex-col');
    s.append(h('span', 'group-description-dialog-body-header text-heading-small block', title));
    return s;
  }

  function statRow(text) {
    const r = h('div', 'items-center gap-xsmall flex rz-more-stat');
    const icon = h('span', 'grow-0 shrink-0 basis-auto icon icon-filled-circle-i size-[var(--icon-size-xsmall)]');
    icon.setAttribute('aria-hidden', 'true');
    r.append(icon, h('span', 'text-body-medium', text));
    return r;
  }

  function discordCard(d) {
    const s = section('Discord');
    s.classList.add('rz-more-discord');
    const row = h('div', 'flex items-center gap-medium');
    const img = h('img', 'rz-more-discord-avatar'); img.src = d.avatarUrl; img.alt = ''; img.referrerPolicy = 'no-referrer'; img.width = img.height = 48;
    const names = h('div', 'flex flex-col min-width-0');
    names.append(h('span', 'text-title-medium content-emphasis text-truncate-end text-no-wrap', d.displayName || d.username),
      h('span', 'text-body-medium text-truncate-end text-no-wrap', '@' + d.username),
      h('span', 'text-body-small content-muted', 'ID ' + d.id));
    row.append(img, names);
    s.append(row);
    return s;
  }

  // Website year 2021 serves the archived profile (Theme2021): Statistics is a list of label/value pairs.
  function fill2021() {
    const list = document.querySelector('.profile-stats-container');
    if (!list) return false;
    const section = list.closest('.section') || list.parentElement;
    if (data?.discord && !document.querySelector('.rz-more-discord')) {
      const s = h('div', 'section rz-more-discord'), head = h('div', 'container-header'), box = h('div', 'section-content');
      head.append(h('h3', null, 'Discord'));
      const d = data.discord, img = h('img', 'rz-more-discord-avatar'); img.src = d.avatarUrl; img.alt = ''; img.referrerPolicy = 'no-referrer';
      const names = h('div', 'rz-more-discord-names');
      names.append(h('p', 'text-lead', d.displayName || d.username), h('p', 'text-label', '@' + d.username), h('p', 'text-secondary small', 'ID ' + d.id));
      box.append(img, names); s.append(head, box);
      section.before(s);
    }
    if (data && !list.querySelector('.rz-more-stat')) {
      for (const [label, n] of [['Sales', data.sales.sales], ['Group Sales', data.sales.groupSales], ['Verified Sales', data.sales.verifiedSales]]) {
        const li = h('li', 'profile-stat rz-more-stat');
        li.append(h('p', 'text-label', label), h('p', 'text-lead', fmt(n)));
        list.append(li);
      }
      if (data.donorTier) {
        const li = h('li', 'profile-stat rz-more-stat rz-more-donor');
        li.append(h('p', 'text-label', 'Donator'), h('p', 'text-lead', data.donorTier));
        list.append(li);
      }
    }
    return true;
  }

  // The dialog is React's: find its sections by their headers each time it opens.
  function fill() {
    if (fill2021()) return;
    document.querySelectorAll('[role="dialog"]').forEach(dialog => {
      const headers = [...dialog.querySelectorAll('.group-description-dialog-body-header')];
      if (!headers.some(x => /^About\b/.test(x.textContent.trim()))) return;
      const sectionOf = name => headers.find(x => x.textContent.trim() === name)?.parentElement;
      const social = sectionOf('Social links'), stats = sectionOf('Statistics');
      if (social) social.hidden = true;
      if (data?.discord && !dialog.querySelector('.rz-more-discord')) {
        const anchor = social || sectionOf('Previous names');
        anchor ? anchor.before(discordCard(data.discord)) : stats?.before(discordCard(data.discord));
      }
      if (stats && !stats.querySelector('.rz-more-stat, .rz-more-error') && (data || failed)) {
        if (data) {
          const s = data.sales;
          stats.append(statRow('Sales ' + fmt(s.sales)), statRow('Group Sales ' + fmt(s.groupSales)), statRow('Verified Sales ' + fmt(s.verifiedSales)));
          if (data.donorTier) stats.append(statRow('Donator ' + data.donorTier));
        } else {
          const err = h('button', 'text-body-medium content-muted rz-more-error', "Sales statistics couldn't load. Try again");
          err.type = 'button'; err.onclick = () => { err.remove(); load(); };
          stats.append(err);
        }
      }
    });
  }

  let queued = false;
  new MutationObserver(() => { if (!queued) { queued = true; requestAnimationFrame(() => { queued = false; fill(); }); } })
    .observe(document.body, { childList: true, subtree: true });
})();
