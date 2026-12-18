// Profile style (Site/ProfileStyle/ProfileStyle.cs) on a profile: the owner's display-name and About-text colour and font.
// Values come only from the server (already validated and tier-checked), are checked again here, and are set as CSS
// custom properties with style.setProperty, never written into stylesheet text. Only the 1–2 fonts in use are loaded.
(() => {
  const id = (location.pathname.match(/^\/users\/(\d+)\/profile\/?$/i) || [])[1];
  if (!id) return;
  const V = (document.currentScript && new URL(document.currentScript.src).searchParams.get('v')) || '';
  const COLOR = /^#[0-9A-F]{6}$/, FONT = /^[a-z0-9-]{1,40}$/;
  const root = document.documentElement;

  function font(prop, fontId) {
    if (!FONT.test(fontId || '') || !window.FontFace) return;
    const face = new FontFace('rzpf-' + fontId, 'url(/brand/fonts/profile/' + fontId + '.woff2?v=' + encodeURIComponent(V) + ')', { weight: '1 1000', display: 'swap' });
    document.fonts.add(face);
    // Fallback stays the page's font until the file is in, so a failed load changes nothing.
    face.load().then(() => { root.style.setProperty(prop, '"rzpf-' + fontId + '"'); root.dataset[prop === '--rz-ps-name-font' ? 'rzPsNameFont' : 'rzPsTextFont'] = ''; }).catch(() => {});
  }

  fetch('/_h/ryzon/profile-style/users?userIds=' + id, { credentials: 'same-origin' }).then(r => (r.ok ? r.json() : null)).then(d => {
    const s = d && d.data && d.data.find(x => String(x.userId) === id);
    if (!s) return;
    if (COLOR.test(s.nameColor || '')) { root.style.setProperty('--rz-ps-name-color', s.nameColor); root.dataset.rzPsNameColor = ''; }
    if (COLOR.test(s.textColor || '')) { root.style.setProperty('--rz-ps-text-color', s.textColor); root.dataset.rzPsTextColor = ''; }
    font('--rz-ps-name-font', s.nameFont);
    if (s.textFont !== s.nameFont) font('--rz-ps-text-font', s.textFont);
    else if (s.textFont) root.dataset.rzPsSameFont = '';
  }).catch(() => {});
})();
