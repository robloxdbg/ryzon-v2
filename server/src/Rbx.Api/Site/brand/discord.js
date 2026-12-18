(function () {
  var ICON = '<svg viewBox="0 0 127.14 96.36" width="20" height="20" fill="currentColor" aria-hidden="true" focusable="false">'
    + '<path d="M107.7,8.07A105.15,105.15,0,0,0,81.47,0a72.06,72.06,0,0,0-3.36,6.83A97.68,97.68,0,0,0,49,6.83,72.37,72.37,0,0,0,45.64,0,105.89,105.89,0,0,0,19.39,8.09C2.79,32.65-1.71,56.6.54,80.21h0A105.73,105.73,0,0,0,32.71,96.36,77.7,77.7,0,0,0,39.6,85.25a68.42,68.42,0,0,1-10.85-5.18c.91-.66,1.8-1.34,2.66-2a75.57,75.57,0,0,0,64.32,0c.87.71,1.76,1.39,2.66,2a68.68,68.68,0,0,1-10.87,5.19,77,77,0,0,0,6.89,11.1A105.25,105.25,0,0,0,126.6,80.22h0C129.24,52.84,122.09,29.11,107.7,8.07ZM42.45,65.69C36.18,65.69,31,60,31,53s5-12.74,11.43-12.74S54,46,53.89,53,48.84,65.69,42.45,65.69Zm42.24,0C78.41,65.69,73.25,60,73.25,53s5-12.74,11.44-12.74S96.23,46,96.12,53,91.08,65.69,84.69,65.69Z"/>'
    + '</svg>';

  function el(tag, cls, text) {
    var node = document.createElement(tag);
    if (cls) node.className = cls;
    if (text) node.textContent = text;
    return node;
  }

  // The login page switches between log in and sign up without reloading, so the
  // mode has to be read every time the button is painted, not once at startup.
  function isSignup() {
    var birthday = document.querySelector('#birthday');
    return document.body.classList.contains('signup')
      || /(^|[?&])mode=signup/.test(location.search)
      || /^\/(signup|CreateAccount)/i.test(location.pathname)
      || (birthday !== null && birthday.offsetParent !== null);
  }

  // Only the account page has this exact form; other pages have forms too (search,
  // settings) and used to get a stray Discord button.
  function isAuthPage() {
    return !!(document.getElementById('form') && document.getElementById('username') && document.getElementById('password'));
  }

  var box = null;
  var state = { verified: false };

  function paint() {
    if (!isAuthPage()) {
      if (box && box.parentNode) box.parentNode.removeChild(box);
      box = null;
      return;
    }
    if (!box || !box.parentNode) box = document.querySelector('.ryzon-discord-verify');
    if (!box) {
      box = el('div', 'ryzon-discord-verify');
      var form = document.getElementById('form');
      if (form && form.parentNode) form.parentNode.insertBefore(box, form);
      else return;
    }
    var signup = isSignup();
    box.textContent = '';

    var label = state.verified ? 'Discord verified' : (signup ? 'Verify with Discord' : 'Login with Discord');
    var button = el('a', 'ryzon-discord-btn');
    button.href = state.verified ? '#' : '/auth/discord?signup=1';
    button.innerHTML = ICON + '<span>' + label + '</span>';
    if (state.verified) {
      button.classList.add('is-verified');
      button.setAttribute('aria-disabled', 'true');
    }
    box.appendChild(button);

  }

  function refresh() {
    return fetch('/auth/discord/verified?ts=' + Date.now(), { credentials: 'same-origin', cache: 'no-store' })
      .then(function (response) { return response.json(); })
      .then(function (next) { state = next || { verified: false }; paint(); })
      .catch(function () { state = { verified: false }; paint(); });
  }

  paint();
  refresh();
  addEventListener('pageshow', refresh);
  addEventListener('focus', refresh);
  addEventListener('popstate', paint);
  document.addEventListener('visibilitychange', function () { if (!document.hidden) refresh(); });
  // The tab links rewrite their own hrefs, so watch the body class instead.
  new MutationObserver(paint).observe(document.body, { attributes: true, attributeFilter: ['class'] });
  document.addEventListener('click', function (e) {
    var a = e.target && e.target.closest ? e.target.closest('a') : null;
    if (a && (a.id === 'tab-login' || a.id === 'tab-signup')) setTimeout(paint, 0);
  }, true);
})();

// ---- Passkeys by Discord ---------------------------------------------------------------------------------------------
// Roblox's passkey dialogs call navigator.credentials.create/get. Here the "authenticator" is the Ryzon bot: it DMs a six-digit
// code to the linked Discord account, the person types it in a small prompt, and the code travels back inside the credential
// object the dialogs already know how to serialise. The server (PasskeyController) checks it instead of a signature.
(function () {
  if (window.__ryzonPasskeys) return;
  window.__ryzonPasskeys = true;

  function b64url(bytes) {
    var s = ''; bytes = new Uint8Array(bytes);
    for (var i = 0; i < bytes.length; i++) s += String.fromCharCode(bytes[i]);
    return btoa(s).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
  }
  function utf8(text) { return new TextEncoder().encode(text).buffer; }
  function cancelled() { var e = new Error('The prompt was cancelled.'); e.name = 'NotAllowedError'; e.code = 11; return e; }

  function csrf() { var m = document.querySelector('meta[name="csrf-token"]'); return m ? (m.getAttribute('data-token') || m.content || '') : ''; }
  function post(path, body, token) {
    return fetch(path, {
      method: 'POST', credentials: 'include',
      headers: { 'content-type': 'application/json', 'x-csrf-token': token || csrf() },
      body: JSON.stringify(body)
    }).then(function (r) {
      if (r.status === 403 && !token && r.headers.get('x-csrf-token')) return post(path, body, r.headers.get('x-csrf-token'));
      return r.text().then(function (t) {
        var j = null; try { j = JSON.parse(t); } catch (e) { }
        if (!r.ok) throw new Error((j && j.errors && j.errors[0] && j.errors[0].message) || 'Something went wrong.');
        return j;
      });
    });
  }

  // The code prompt is Roblox's own passkey dialog (the "Add a Passkey" modal's markup and classes), with a code field.
  var DIALOG = '<div data-state="open" class="foundation-web-dialog-overlay padding-medium foundation-web-portal-zindex bg-common-backdrop modal-modern" style="pointer-events:auto">'
    + '<div role="dialog" aria-modal="true" aria-labelledby="ryz-pk-title" data-state="open" class="relative radius-large bg-surface-100 stroke-muted stroke-standard foundation-web-dialog-content shadow-transient-high modal-dialog" data-size="Medium" tabindex="-1" style="background:none;border:none;pointer-events:auto">'
    + '<div class="modal-content"><div class="result-fido-credential-modal">'
    + '<div class="modal-header"><div class="modal-modern-header-button"><button type="button" class="close ryz-pk-no"><span aria-hidden="true"><span class="icon-close"></span></span><span class="sr-only">Close</span></button></div>'
    + '<div class="modal-title"><h4 class="fido-credential-header" id="ryz-pk-title">Check your Discord</h4></div></div>'
    + '<div class="modal-body"><div class="fido-credential-description-centered"><p class="ryz-pk-msg"></p></div>'
    + '<div class="form-group" style="margin:12px 0 0"><input class="form-control input-field verification-code-input ryz-pk-code" type="text" inputmode="numeric" maxlength="6" autocomplete="one-time-code" placeholder="Enter 6-digit Code" aria-label="Code">'
    + '<p class="form-control-label text-error ryz-pk-err" role="alert" style="margin-top:6px"></p></div></div>'
    + '<div class="modal-footer"><div class="fido-credential-dual-button-container">'
    + '<button type="button" class="btn-control-md btn-full-width ryz-pk-no" style="display:inline">Cancel</button>'
    + '<button type="button" class="btn-growth-md btn-full-width ryz-pk-ok" style="display:inline" disabled>Continue</button>'
    + '</div></div></div></div></div></div>';

  // Sends the DM and asks for the code. Resolves with the code, rejects when the person cancels.
  function askCode(what) {
    return new Promise(function (resolve, reject) {
      var wrap = document.createElement('div');
      wrap.innerHTML = DIALOG;
      wrap = wrap.firstChild;
      var q = function (s) { return wrap.querySelector(s); };
      var msg = q('.ryz-pk-msg'), input = q('.ryz-pk-code'), err = q('.ryz-pk-err'), ok = q('.ryz-pk-ok');
      msg.textContent = 'Sending a code to your Discord direct messages…';
      function done(fn, v) { if (wrap.parentNode) wrap.parentNode.removeChild(wrap); window.removeEventListener('keydown', esc, true); fn(v); }
      function esc(e) { if (e.key === 'Escape') { e.stopImmediatePropagation(); done(reject, cancelled()); } }
      wrap.querySelectorAll('.ryz-pk-no').forEach(function (b) { b.onclick = function () { done(reject, cancelled()); }; });
      ok.onclick = function () { done(resolve, input.value.trim()); };
      input.oninput = function () { input.value = input.value.replace(/\D/g, ''); ok.disabled = input.value.length !== 6; };
      input.onkeydown = function (e) { if (e.key === 'Enter' && !ok.disabled) ok.click(); };
      // Roblox's own dialog (still open underneath) traps focus with Radix; keep its focus scope from pulling focus back.
      function keepFocus(e) { if (wrap.contains(e.target) || (e.relatedTarget && wrap.contains(e.relatedTarget))) e.stopImmediatePropagation(); }
      window.addEventListener('focusin', keepFocus, true); window.addEventListener('focusout', keepFocus, true);
      var release = function () { window.removeEventListener('focusin', keepFocus, true); window.removeEventListener('focusout', keepFocus, true); };
      var finish = done; done = function (fn, v) { release(); finish(fn, v); };
      // Clicks in this prompt are not "outside" clicks that would close the dialog underneath.
      ['pointerdown', 'mousedown', 'touchstart'].forEach(function (t) { wrap.addEventListener(t, function (e) { e.stopPropagation(); }); });
      window.addEventListener('keydown', esc, true);
      document.body.appendChild(wrap);
      post('/v1/discord/dm-code/send', { purpose: 'passwordless' }).then(function () {
        msg.textContent = 'We sent a 6-digit code to your Discord direct messages. Enter it to ' + what + '.';
        input.focus();
      }).catch(function (e) { msg.textContent = ''; err.textContent = e.message; });
    });
  }

  function clientData(type, challenge, code) {
    return utf8(JSON.stringify({ type: type, challenge: b64url(challenge || new Uint8Array(0)), origin: location.origin, ryzonCode: code }));
  }

  // A browser without WebAuthn still gets the passkey cards: the bot is the authenticator.
  if (typeof window.PublicKeyCredential === 'undefined') {
    window.PublicKeyCredential = function PublicKeyCredential() { };
  }
  window.PublicKeyCredential.isUserVerifyingPlatformAuthenticatorAvailable = function () { return Promise.resolve(true); };
  window.PublicKeyCredential.isConditionalMediationAvailable = function () { return Promise.resolve(false); };

  var creds = navigator.credentials || {};
  try {
    Object.defineProperty(navigator, 'credentials', {
      configurable: true,
      value: {
        get: function (opts) {
          if (!opts || !opts.publicKey) return creds.get ? creds.get.apply(creds, arguments) : Promise.resolve(null);
          return askCode('confirm it is you').then(function (code) {
            var id = (opts.publicKey.allowCredentials && opts.publicKey.allowCredentials[0] && opts.publicKey.allowCredentials[0].id) || crypto.getRandomValues(new Uint8Array(16)).buffer;
            return {
              id: b64url(id), rawId: id, type: 'public-key', authenticatorAttachment: 'platform',
              response: { authenticatorData: new Uint8Array(37).buffer, clientDataJSON: clientData('webauthn.get', opts.publicKey.challenge, code), signature: new Uint8Array(0).buffer, userHandle: new Uint8Array(0).buffer },
              getClientExtensionResults: function () { return {}; }
            };
          });
        },
        create: function (opts) {
          if (!opts || !opts.publicKey) return creds.create ? creds.create.apply(creds, arguments) : Promise.resolve(null);
          return askCode('add this passkey').then(function (code) {
            var id = crypto.getRandomValues(new Uint8Array(16)).buffer;
            return {
              id: b64url(id), rawId: id, type: 'public-key', authenticatorAttachment: 'platform',
              response: {
                attestationObject: utf8('ryzon-discord'), clientDataJSON: clientData('webauthn.create', opts.publicKey.challenge, code),
                getTransports: function () { return ['internal']; }
              },
              getClientExtensionResults: function () { return {}; }
            };
          });
        },
        store: function () { return Promise.resolve(); },
        preventSilentAccess: function () { return Promise.resolve(); }
      }
    });
  } catch (e) { }
})();
