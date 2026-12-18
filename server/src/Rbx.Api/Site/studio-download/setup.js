// The Download Studio flow of the Creator Hub's Studio setup page: "Checking for Ryzon Studio..." tries to open an
// installed Studio through the ryzonx-studio: protocol (the Ryzon Studio installer registers it); if the page keeps
// focus, Studio isn't installed and the dialog offers the download, which is /download/studio on the main site.
(function () {
  var host = location.hostname;
  var main = /^create\./.test(host) ? location.protocol + '//www.' + host.slice(7) + (location.port ? ':' + location.port : '') : '';
  document.querySelectorAll('a[data-main]').forEach(function (a) { a.href = main + a.getAttribute('data-main'); });
  var site = /^create\./.test(host) ? host.slice(7) : host;
  document.querySelectorAll('a[data-main-host]').forEach(function (a) { a.textContent = site; });
  document.querySelectorAll('[data-sign-in]').forEach(function (b) {
    b.addEventListener('click', function (e) { e.preventDefault(); location.href = main + '/login?returnUrl=' + encodeURIComponent(location.href); });
  });
  fetch('/creator-hub/api/session', { credentials: 'include' }).then(function (r) { return r.ok ? r.json() : null; }).then(function (s) {
    if (s && (s.userId || s.id || s.user)) document.querySelectorAll('[data-sign-in]').forEach(function (b) {
      // The button and the background layer drawn beside it; the top bar keeps its height.
      if (b.closest('[class*="railContainer"]')) b.parentElement.style.display = 'none'; else b.parentElement.style.visibility = 'hidden';
    });
  }).catch(function () {});

  var open = null;
  function show(id) {
    close();
    var node = document.getElementById(id).content.firstElementChild.cloneNode(true);
    document.body.appendChild(node); open = node;
    document.body.style.overflow = 'hidden';
    node.querySelector('.MuiBackdrop-root').addEventListener('click', function () { if (id !== 'studio-dialog-checking') close(); });
    var x = node.querySelector('[data-studio-close]'); if (x) x.addEventListener('click', close);
    var get = node.querySelector('[data-studio-get]');
    if (get) get.addEventListener('click', function () { location.href = main + '/download/studio'; });
  }
  function close() { if (open) { open.remove(); open = null; document.body.style.overflow = ''; } }
  document.addEventListener('keydown', function (e) { if (e.key === 'Escape' && open && !open.querySelector('[data-testid="studio-dialog-loading"]')) close(); });

  function start(e) {
    e.preventDefault();
    if (!/Windows/.test(navigator.userAgent)) { show('studio-dialog-download'); return; }
    show('studio-dialog-checking');
    var left = false, onBlur = function () { left = true; };
    window.addEventListener('blur', onBlur);
    var frame = document.createElement('iframe'); frame.style.display = 'none'; document.body.appendChild(frame);
    try { frame.contentWindow.location.href = 'ryzonx-studio:1+launchmode:edit'; } catch (err) {}
    setTimeout(function () {
      window.removeEventListener('blur', onBlur); frame.remove();
      if (left) close(); else show('studio-dialog-download');
    }, 3000);
  }
  document.querySelectorAll('[data-studio-download]').forEach(function (b) { b.addEventListener('click', start); });
  document.querySelectorAll('button').forEach(function (b) {
    if (b.textContent.trim() === 'Download Studio' && !b.closest('template')) b.addEventListener('click', start);
  });
})();
