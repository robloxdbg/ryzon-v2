// Drop telemetry (anti-sniping evidence). Runs ONLY on keyed drop pages: /catalog/{id}/{slug}/{10-char key}.
// What it sends to POST /_h/ryzon/drops/telemetry (signed-in users only), at most twice per page:
//   - itemId (from the URL; the key itself is NEVER sent),
//   - pageLoadMs: navigation start -> load event,
//   - interaction: the TYPE of the first trusted input event (pointer / keyboard / touch) and when it happened (ms since
//     navigation start) - not which key, not where, not what,
//   - visibility: whether the tab was visible,
//   - clickMs: when a buy/purchase button was clicked (ms since navigation start), plus the client clock (clientNow).
// No keystrokes, no coordinates, no fingerprinting (no canvas/fonts/plugins/UA hashing), no cookies of its own.
// Server timestamps are authoritative; these values are stored in separate client columns.
(() => {
  const m = location.pathname.match(/^\/catalog\/(\d+)\/[^/]+\/[A-Za-z0-9]{10}\/?$/);
  if (!m) return;
  const itemId = Number(m[1]);
  const csrf = () => (document.querySelector('meta[name="csrf-token"]') || {}).dataset?.token || '';
  let first = null, firstMs = null, loadSent = false, clickSent = false;
  const now = () => Math.round(performance.now());
  const send = (body) => {
    const go = (token, retry) => fetch('/_h/ryzon/drops/telemetry', {
      method: 'POST', credentials: 'include', keepalive: true,
      headers: { 'content-type': 'application/json', 'x-csrf-token': token },
      body: JSON.stringify(Object.assign({ itemId, interaction: first, interactionMs: firstMs, visibility: document.visibilityState, clientNow: Date.now() }, body)),
    }).then(r => { if (r.status === 403 && retry && r.headers.get('x-csrf-token')) return go(r.headers.get('x-csrf-token'), false); }).catch(() => {});
    go(csrf(), true);
  };
  const mark = (type) => (e) => { if (first === null && e.isTrusted) { first = type; firstMs = now(); } };
  addEventListener('pointerdown', (e) => mark(e.pointerType === 'touch' ? 'touch' : 'pointer')(e), { capture: true, passive: true });
  addEventListener('touchstart', mark('touch'), { capture: true, passive: true });
  addEventListener('keydown', mark('keyboard'), { capture: true, passive: true });
  const loaded = () => {
    if (loadSent) return; loadSent = true;
    const nav = performance.getEntriesByType('navigation')[0];
    send({ kind: 'load', pageLoadMs: nav && nav.loadEventStart > 0 ? Math.round(nav.loadEventStart) : now() });
  };
  if (document.readyState === 'complete') setTimeout(loaded, 0); else addEventListener('load', () => setTimeout(loaded, 0));
  // Buy buttons differ per website year; match by text/class, capture phase so it runs before the purchase request.
  addEventListener('click', (e) => {
    const b = e.target.closest && e.target.closest('button, a, [role="button"], input[type="submit"]');
    if (!b || clickSent) return;
    const label = ((b.textContent || b.value || '') + ' ' + b.className + ' ' + (b.id || '')).toLowerCase();
    if (!/\bbuy\b|purchase|get item|btn-buy/.test(label)) return;
    clickSent = true;
    send({ kind: 'click', clickMs: now() });
  }, { capture: true, passive: true });
})();
