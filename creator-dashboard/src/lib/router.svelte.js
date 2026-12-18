// A small client router. The dashboard lives at / on the create host, at /creator-hub on a test site (which has no create
// host) and at /_h/create on the main host (local development), so links are written as app paths and the base is added here.
export const base = /^\/creator-hub(\/|$)/.test(location.pathname) ? '/creator-hub'
  : location.pathname.startsWith('/_h/create') ? '/_h/create' : '';

const strip = p => (base && p.startsWith(base) ? p.slice(base.length) : p) || '/';

export const route = $state({ path: strip(location.pathname), query: new URLSearchParams(location.search) });

export const href = p => base + p;

export function go(p, { replace = false } = {}) {
  const url = new URL(href(p), location.origin);
  history[replace ? 'replaceState' : 'pushState']({}, '', url);
  route.path = strip(url.pathname);
  route.query = url.searchParams;
  document.getElementById('applayout-scroll-container')?.scrollTo(0, 0);
}

addEventListener('popstate', () => { route.path = strip(location.pathname); route.query = new URLSearchParams(location.search); });

// Same-origin anchors inside the app navigate without a reload.
addEventListener('click', e => {
  if (e.defaultPrevented || e.button !== 0 || e.metaKey || e.ctrlKey || e.shiftKey || e.altKey) return;
  const a = e.target.closest?.('a[href]');
  if (!a || a.target || a.hasAttribute('download') || a.origin !== location.origin) return;
  if (base ? !a.pathname.startsWith(base) : a.pathname.startsWith('/_h/') || a.pathname.startsWith('/creator-hub')) return;
  e.preventDefault();
  go(strip(a.pathname) + a.search);
});
