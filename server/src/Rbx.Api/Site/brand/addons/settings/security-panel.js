// Settings › Security and Account info add-ons (Site/Security): authenticator app + recovery codes, trusted devices
// ("Trust this device for 2 weeks"), recent security activity, and email verification by code. Roblox's own Security
// tab drives the same twostepverification endpoints; these cards cover what it has no UI for and work without it.
// Registered into the Settings redesign's slots (docs/expansion/SETTINGS-LAYOUT.md).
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
  const h = (tag, cls, text) => { const e = document.createElement(tag); if (cls) e.className = cls; if (text != null) e.textContent = text; return e; };
  const STATE = () => { const d = h('div', 'absolute inset-[0] transition-colors group-hover/interactable:bg-[var(--color-state-hover)] group-active/interactable:bg-[var(--color-state-press)]'); d.setAttribute('aria-hidden', 'true'); return d; };
  const BTN = 'foundation-web-button relative clip group/interactable flex items-center justify-center stroke-standard radius-medium height-1000 padding-x-medium text-label-medium stroke-none cursor-pointer ';
  function button(text, kind, onClick) {
    const b = h('button', BTN + (kind === 'primary' ? 'bg-action-emphasis content-action-emphasis' : 'bg-shift-300 content-action-utility'));
    b.type = 'button'; b.append(STATE(), document.createTextNode(text));
    b.addEventListener('click', onClick);
    return b;
  }
  function input(placeholder, type = 'text', extra = {}) {
    const i = h('input', 'foundation-web-input bg-none stroke-standard radius-medium height-1000 padding-x-medium text-body-medium stroke-contrast-alpha content-default');
    Object.assign(i, { type, placeholder, autocomplete: 'off', spellcheck: false }, extra);
    i.setAttribute('aria-label', placeholder);
    return i;
  }
  const when = ms => ms ? new Date(Number(ms)).toLocaleString() : '—';

  // Shared state: one fetch of /_h/ryzon/security feeds every card.
  let shared = null; const listeners = new Set();
  const load = () => (shared = api('/_h/ryzon/security')).then(s => { listeners.forEach(f => f(s)); return s; }, e => { listeners.forEach(f => f(null, e)); });
  function card(el, render) {
    const body = h('div', 'rz-sec'); const msg = h('p', 'rz-sec-msg text-body-small margin-none'); msg.setAttribute('role', 'alert'); msg.hidden = true;
    el.append(body, msg);
    const say = (text, ok) => { msg.textContent = text || ''; msg.className = 'rz-sec-msg text-body-small margin-none ' + (ok ? 'rz-sec-ok' : 'rz-sec-error'); msg.hidden = !text; };
    const run = async (fn, okText, reload = true) => { try { say(''); await fn(); say(okText, true); if (reload) await load(); } catch (e) { say(e.message); } };
    const show = (s, err) => { body.replaceChildren(); if (err || !s) body.append(h('p', 'text-body-small content-muted margin-none', "Couldn't load. Refresh to try again.")); else render(body, s, run, say); };
    listeners.add(show);
    body.append(h('p', 'text-body-small content-muted margin-none', 'Loading…'));
    if (shared) shared.then(s => show(s), e => show(null, e)); else load();
  }

  const KINDS = {
    'login': 'Signed in', 'login-failed': 'Wrong password', 'totp-fail': 'Wrong authenticator code', 'recovery-fail': 'Wrong recovery code',
    'discord-code-fail': 'Wrong Discord code', 'account-recovery-fail': 'Wrong account recovery code',
    'totp-enabled': 'Authenticator app turned on', 'totp-disabled': 'Authenticator app turned off', 'discord-2sv-enabled': 'Discord codes turned on',
    'discord-2sv-disabled': 'Discord codes turned off', 'recovery-codes-regenerated': 'New recovery codes made', 'recovery-codes-cleared': 'Recovery codes removed',
    'recovery-code-used': 'Recovery code used', 'device-trusted': 'Device trusted for 2 weeks', 'device-revoked': 'Trusted device removed',
    'devices-revoked': 'All trusted devices removed', 'password-changed': 'Password changed', 'password-reset': 'Password reset',
    'session-ended': 'Signed out a session', 'signed-out-everywhere': 'Signed out everywhere else', 'email-code-sent': 'Email code sent',
    'email-verified': 'Email verified', 'email-verify-failed': 'Wrong email code', 'email-removed': 'Email removed',
    'discord-login-needs-two-step': 'Discord sign-in asked for two-step', 'two-step-reset-by-staff': 'Two-step reset by Ryzon staff',
  };

  function authenticator(body, s, run) {
    const base = '/_h/twostepverification/v1/users/' + s.userId;
    if (!s.authenticator) {
      body.append(h('p', 'text-body-medium content-default margin-none', 'Use an authenticator app (Google Authenticator, Authy, 1Password…) for a code at sign-in.'));
      if (s.discordCodes) { body.append(h('p', 'text-body-small content-muted margin-none', 'Discord codes are on. Turn them off under 2-Step Verification above first, then set up the app here.')); return; }
      const start = button('Set up authenticator app', 'primary', () => {
        const pw = input('Your password', 'password');
        const go = button('Continue', 'primary', () => run(async () => step2(await api(base + '/configuration/authenticator/enable', { password: pw.value })), '', false));
        const row = h('div', 'rz-sec-row'); row.append(pw, go);
        start.replaceWith(row); pw.focus();
      });
      body.append(start);
      function step2(r) {
        body.replaceChildren();
        body.append(h('p', 'text-body-medium content-default margin-none', 'Scan this code with your authenticator app, then enter the 6-digit code it shows.'));
        const img = h('img', 'rz-sec-qr'); img.src = r.qrCodeImageUrl; img.alt = 'QR code for your authenticator app'; img.width = 200; img.height = 200;
        const key = h('code', 'rz-sec-key', r.manualEntryKey.replace(/(.{4})/g, '$1 ').trim());
        const code = input('6-digit code', 'text', { inputMode: 'numeric', maxLength: 6 });
        const done = button('Turn on', 'primary', async () => {
          try {
            const v = await api(base + '/configuration/authenticator/enable-verify', { setupToken: r.setupToken, code: code.value.trim() });
            showCodes(body, v.recoveryCodes, 'Authenticator app is on. Save these recovery codes somewhere safe: each works once if you lose your phone. They are shown only now.');
          } catch (e) { body.querySelector('.rz-sec-inline-err')?.remove(); body.append(h('p', 'rz-sec-inline-err rz-sec-error text-body-small margin-none', e.message)); }
        });
        const row = h('div', 'rz-sec-row'); row.append(code, done);
        body.append(img, h('p', 'text-body-small content-muted margin-none', "Can't scan? Enter this key:"), key, row);
        code.focus();
      }
      return;
    }
    body.append(h('p', 'text-body-medium content-default margin-none', 'Authenticator app is on since ' + when(s.authenticator) + '. ' + s.recoveryCodes + ' unused recovery code' + (s.recoveryCodes === 1 ? '' : 's') + ' left.'));
    const code = input('Current code or recovery code', 'text', { maxLength: 9 });
    const row = h('div', 'rz-sec-row');
    row.append(code,
      button('New recovery codes', '', () => run(async () => { const r = await api(base + '/recovery-codes/regenerate', { code: code.value.trim() }); showCodes(body, r.recoveryCodes, 'Your old recovery codes no longer work. Save these new ones; they are shown only now.'); }, '', false)),
      button('Turn off', '', () => { if (confirm('Turn off the authenticator app? Signing in will no longer ask for a code.')) run(() => api(base + '/configuration/authenticator/disable', { code: code.value.trim() }), 'Authenticator app turned off.'); }));
    body.append(row);
  }

  function showCodes(body, codes, text) {
    body.replaceChildren(h('p', 'text-body-medium content-default margin-none', text));
    const list = h('pre', 'rz-sec-codes'); list.textContent = codes.join('\n');
    const copy = button('Copy codes', '', () => navigator.clipboard?.writeText(codes.join('\n')));
    const done = button('Done', 'primary', () => load());
    const row = h('div', 'rz-sec-row'); row.append(copy, done);
    body.append(list, row);
  }

  function devices(body, s, run) {
    body.append(h('p', 'text-body-small content-muted margin-none', 'Browsers where you ticked "Trust this device". They skip the sign-in code for 2 weeks. Changing your password or two-step settings removes them all.'));
    if (!s.devices.length) { body.append(h('p', 'text-body-medium content-default margin-none', 'No trusted devices.')); return; }
    for (const d of s.devices) {
      const r = h('div', 'rz-sec-item');
      const t = h('div'); t.append(h('div', 'text-body-medium content-emphasis', d.label), h('div', 'text-body-small content-muted', 'Trusted ' + when(d.created) + ' · last used ' + when(d.lastUsed) + (d.ip ? ' · ' + d.ip : '') + ' · until ' + when(d.expires)));
      r.append(t, button('Remove', '', () => run(() => api('/_h/ryzon/security/devices/' + d.id + '/revoke', {}), 'Device removed.')));
      body.append(r);
    }
    if (s.devices.length > 1) body.append(button('Remove all', '', () => run(() => api('/_h/ryzon/security/devices/revoke-all', {}), 'All trusted devices removed.')));
  }

  function activity(body, s) {
    if (!s.events.length) { body.append(h('p', 'text-body-medium content-default margin-none', 'No security activity yet.')); return; }
    for (const e of s.events) {
      const r = h('div', 'rz-sec-item');
      const t = h('div'); t.append(h('div', 'text-body-medium content-emphasis', KINDS[e.kind] || e.kind), h('div', 'text-body-small content-muted', when(e.at) + ' · ' + e.device + (e.ip ? ' · ' + e.ip : '')));
      r.append(t); body.append(r);
    }
  }

  function email(body, s, run) {
    const m = s.email;
    body.append(h('p', 'text-body-medium content-default margin-none', m.address ? (m.verified ? m.address + ' (verified)' : m.address + ' (not verified)') : 'No email address yet.'));
    if (m.pending) {
      body.append(h('p', 'text-body-small content-muted margin-none', 'We sent a 6-digit code to ' + m.pending + '. It expires in 15 minutes.'));
      const code = input('6-digit code', 'text', { inputMode: 'numeric', maxLength: 6 });
      const row = h('div', 'rz-sec-row');
      row.append(code, button('Verify', 'primary', () => run(() => api('/_h/accountsettings/v1/email/verify-code', { code: code.value.trim() }), 'Email verified.')),
        button('Resend code', '', () => run(() => api('/_h/accountsettings/v1/email/verify', {}), 'New code sent.')));
      body.append(row);
    }
    if (!m.sendingConfigured) { body.append(h('p', 'text-body-small content-muted margin-none', "Email sending isn't set up on Ryzon yet, so addresses can't be added or verified for now.")); return; }
    const addr = input(m.address ? 'New email address' : 'Email address', 'email');
    const pw = input('Your password', 'password');
    const row = h('div', 'rz-sec-row');
    row.append(addr, pw, button(m.address ? 'Change' : 'Add', '', () => run(() => api('/_h/accountsettings/v1/email', { emailAddress: addr.value.trim(), password: pw.value }), 'Code sent. Check your inbox.')));
    body.append(row);
  }

  const reg = window.rzSettings = window.rzSettings || [];
  reg.push(
    { key: 'security-authenticator', tab: 'security', slot: 'end', order: 10, title: 'Authenticator app', description: 'Two-step verification with a code from an app on your phone.', mount: el => card(el, authenticator) },
    { key: 'security-devices', tab: 'security', slot: 'end', order: 20, title: 'Trusted devices', mount: el => card(el, devices) },
    { key: 'security-activity', tab: 'security', slot: 'end', order: 30, title: 'Recent security activity', description: 'Sign-ins and changes to your account security.', mount: el => card(el, activity) },
    { key: 'security-email', tab: 'info', slot: 'after-account', order: 10, title: 'Email address', description: 'Verified with a code from support@ryzon.wtf.', mount: el => card(el, email) },
  );
})();
