// Coloured verified badges (Toolbox › Verified Badge Colour): finds every verified badge on the page, works out whose
// it is from the nearest profile link (or the page / signed-in user) and tints it with the user's colour.
(() => {
  // Every Foundation badge has a backplate icon; older markup uses an image (people search) or a badge class.
  const SELECTOR = '.icon-filled-verified-backplate, [data-rblx-verified-badge-icon], img.player-search-verified-badge, img[alt="Verified Badge Icon"]';
  let colors = null;

  const me = () => {
    const meta = document.querySelector('meta[name="user-data"]');
    return meta && meta.dataset.userid;
  };
  const idFromHref = href => {
    if (!href) return null;
    let m = href.match(/\/users\/(\d+)(?:\/|$|\?)/);
    if (m) return m[1];
    if (/\/users\/profile(?:$|[/?#])/.test(href)) return me();
    return null;
  };
  const ownerOf = el => {
    const link = el.closest('a[href]');
    const fromLink = link && idFromHref(link.getAttribute('href'));
    if (fromLink) return fromLink;
    const card = el.closest('[data-userid], [data-user-id], [data-creatorid]');
    if (card) return card.dataset.userid || card.dataset.userId || card.dataset.creatorid;
    // A badge inside a container with a profile link (people search cards, friend tiles).
    let up = el.parentElement;
    for (let i = 0; up && i < 6; i++, up = up.parentElement) {
      const a = up.querySelector('a[href*="/users/"]');
      if (a) { const id = idFromHref(a.getAttribute('href')); if (id) return id; }
    }
    // The profile header's name on /users/<id>/profile (no link around it).
    const title = el.closest('.profile-header, [class*="profile-header"]') || el.parentElement?.closest('span, div');
    if (title && title.parentElement?.querySelector('#profile-header-title-container-name')) return idFromHref(location.pathname);
    return null;
  };

  // Foundation badges are masked spans: the backplate's background is the badge colour, the check stays white.
  // Image badges (people search) are SVG data URIs: their non-white fills are swapped for the colour.
  const tint = (el, color) => {
    const plates = [...el.querySelectorAll('.icon-filled-verified-backplate')];
    if (el.matches('.icon-filled-verified-backplate')) plates.push(el);
    // Only when it differs: setting a style is a mutation, and the observer would call paint again.
    plates.forEach(b => { if (b.style.getPropertyValue('background-color') !== color) b.style.setProperty('background-color', color, 'important'); });
    const imgs = el.tagName === 'IMG' ? [el] : [...el.querySelectorAll('img')];
    imgs.forEach(img => {
      const src = img.getAttribute('src') || '';
      if (img.dataset.ryzonTinted === src) return;
      const m = src.match(/^data:image\/svg\+xml(;base64)?,(.*)$/s);
      if (!m) return;
      let svg = m[1] ? atob(m[2]) : decodeURIComponent(m[2]);
      svg = svg.replace(/(fill|stop-color)=(["'])(?!white|#fff\b|#ffffff\b|none)[^"']*\2/gi, `$1=$2${color}$2`);
      const tinted = 'data:image/svg+xml,' + encodeURIComponent(svg);
      img.dataset.ryzonTinted = tinted;
      img.setAttribute('src', tinted);
    });
  };

  // The coloured badge is a second badge next to the blue verified one (which stays as it is): a copy of the badge,
  // tinted, right after it.
  const rootOf = el => el.matches('.icon-filled-verified-backplate') ? el.parentElement : (el.closest('[data-rblx-verified-badge-icon]') || el);
  const paint = () => {
    if (!colors) return;
    const roots = new Set();
    document.querySelectorAll(SELECTOR).forEach(el => { if (!el.closest('[data-ryzon-extra]')) roots.add(rootOf(el)); });
    roots.forEach(root => {
      if (!root || !root.parentElement) return;
      const id = ownerOf(root);
      const color = id && colors[id];
      const next = root.nextElementSibling;
      const extra = next && next.dataset.ryzonExtra !== undefined ? next : null;
      if (!color) { if (extra) extra.remove(); return; }
      if (extra && extra.dataset.ryzonExtra === color) return;
      if (extra) extra.remove();
      const copy = root.cloneNode(true);
      copy.dataset.ryzonExtra = color;
      copy.removeAttribute('id');
      copy.querySelectorAll('[id]').forEach(x => x.removeAttribute('id'));
      copy.style.marginLeft = '2px';
      copy.setAttribute('aria-label', 'Pink Badge');
      tint(copy, color);
      root.after(copy);
    });
  };

  let queued = false;
  const schedule = () => { if (queued) return; queued = true; requestAnimationFrame(() => { queued = false; paint(); }); };

  fetch('/_h/ryzon/badge-colors', { credentials: 'omit' }).then(r => r.ok ? r.json() : null).then(data => {
    if (!data || !data.users || !data.users.length) return;
    colors = {};
    data.users.forEach(u => { colors[String(u.userId)] = u.color; });
    paint();
    new MutationObserver(schedule).observe(document.documentElement, { childList: true, subtree: true });
  }).catch(() => {});
})();
