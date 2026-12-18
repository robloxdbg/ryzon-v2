// Account security: one user's two-step status, email, trusted devices, sessions and security log, plus resetting
// two-step for someone who lost their authenticator. API: Site/Security/SecurityController.cs (/__admin/api/security).
(() => {
  RzAdmin.register({
    key: 'security', title: 'Account security', section: 'People', icon: 'shield', order: 25, roles: ['account_integrity', 'moderators'],
    description: "Two-step status, trusted devices, sessions and the security log for one account; reset two-step when the owner lost their authenticator.",
    mount(el, api) {
      const id = api.params[0] || api.query.get('userId') || '';
      el.innerHTML = `<div class="rz-page-head"><div><h1>Account security</h1><p>Two-step, trusted devices, sessions and security events for one account.</p></div></div>
        <form class="rz-toolbar" id="sf"><div class="rz-field"><label for="s-id">User ID</label><input class="rz-input" id="s-id" inputmode="numeric" value="${api.esc(id)}" placeholder="e.g. 42"></div>
          <button class="rz-btn rz-btn-primary" type="submit">Show</button></form><div id="s-res"></div>`;
      const res = el.querySelector('#s-res');
      el.querySelector('#sf').addEventListener('submit', e => { e.preventDefault(); const v = el.querySelector('#s-id').value.trim().replace(/^#/, ''); if (/^\d+$/.test(v)) api.go('/security/' + v); else api.toast('Enter a numeric user ID.', 'warn'); });
      if (!id) { res.innerHTML = '<div class="rz-card rz-empty">Enter a user ID above, or open Account security from a user\'s page.</div>'; return; }
      if (!/^\d+$/.test(id)) { api.fail(res, 'Not a user ID.'); return; }
      const dt = v => v ? api.esc(api.fmt.date(v)) : '—';
      async function load() {
        api.loading(res);
        try {
          const r = await api.get('security/events?userId=' + id + '&limit=200');
          const t = r.twoStep;
          const badge = (on, yes, no) => on ? `<span class="rz-badge green">${yes}</span>` : `<span class="rz-badge">${no}</span>`;
          const E = api.esc, ip = x => x ? `<span class="rz-mono">${E(x)}</span>${api.copyHtml(x, "IP")}` : "";
          res.innerHTML = `<div class="rz-stack"><div class="rz-card rz-row" id="s-who" style="justify-content:space-between"></div>
            <div class="rz-grid cols-2"><section class="rz-card"><div class="rz-row" style="justify-content:space-between;margin-bottom:12px"><h2>Two-step</h2>
                <button class="rz-btn sm rz-btn-danger" id="s-reset" ${t.authenticatorSince || t.discordCodes ? "" : "disabled title=\"Two-step is already off\""}>Reset two-step…</button></div>
              <dl class="rz-kv"><dt>Authenticator</dt><dd>${badge(t.authenticatorSince, "On", "Off")}${t.authenticatorSince ? " <span class=\"rz-faint\">since " + api.when(t.authenticatorSince) + "</span>" : ""}</dd>
                <dt>Discord codes</dt><dd>${badge(t.discordCodes, "On", "Off")}</dd><dt>Recovery codes left</dt><dd>${api.fmt.num(t.recoveryCodes)}</dd>
                <dt>Email</dt><dd>${r.email.address ? E(r.email.address) + api.copyHtml(r.email.address, "email") + (r.email.verified ? " <span class=\"rz-badge green\">verified</span>" : " <span class=\"rz-badge amber\">unverified</span>") : "<span class=\"rz-faint\">none</span>"}</dd></dl></section>
              <section class="rz-card flush" id="s-dev"><div class="rz-card-h"><h2>Trusted devices <span class="rz-faint">${r.devices.length}</span></h2></div></section></div>
            <section class="rz-card flush" id="s-ses"><div class="rz-card-h"><h2>Sessions <span class="rz-faint">${r.sessions.length}</span></h2></div></section>
            <section class="rz-card flush" id="s-ev"><div class="rz-card-h"><h2>Security events</h2><span class="rz-faint rz-small">latest 200</span></div></section></div>`;
          res.querySelector("#s-who").append(api.user(id), api.h(`<span class="rz-row"><a class="rz-btn sm" href="/users/${id}" data-link>User page</a>${api.can("account_integrity") ? `<a class="rz-btn sm" href="/activity/${id}" data-link>Activity</a>` : ""}</span>`));
          res.querySelector("#s-dev").append(api.table([{ key: "label", label: "Device" }, { key: "ip", label: "IP", render: d => ip(d.ip) }, { key: "lastUsedAt", label: "Last used", render: d => api.when(d.lastUsedAt) }, { key: "expiresAt", label: "Expires", render: d => E(api.fmt.day(d.expiresAt)) }], r.devices, { empty: "No trusted devices." }));
          res.querySelector("#s-ses").append(api.table([{ key: "device", label: "Device", cls: "long" }, { key: "ip", label: "IP", render: s => ip(s.ip) }, { key: "createdAt", label: "Signed in", render: s => api.when(s.createdAt) }, { key: "lastSeenAt", label: "Last seen", render: s => api.when(s.lastSeenAt) }], r.sessions, { empty: "No active sessions." }));
          res.querySelector("#s-ev").append(api.table([{ key: "createdAt", label: "When", render: e => api.when(e.createdAt) }, { key: "kind", label: "Event" }, { key: "device", label: "Device" }, { key: "ip", label: "IP", render: e => ip(e.ip) }, { key: "details", label: "Details", cls: "long" }], r.events, { empty: "Nothing recorded." }));
          res.querySelector("#s-reset").addEventListener("click", () => {
            const f = api.h(`<form class="rz-form"><div class="rz-field"><label for="s-why">Why are you resetting two-step? <span class="rz-faint">(saved in the audit log)</span></label><textarea class="rz-input" id="s-why" required rows="3" placeholder="e.g. Lost phone, identity confirmed via Discord ticket #123"></textarea></div>
              <p class="rz-muted rz-small" style="margin:0">This turns off two-step, removes recovery codes and trusted devices, and signs the account out everywhere. Its next sign-in needs only the password.</p>
              <div class="rz-form-actions"><button type="button" class="rz-btn" data-close>Cancel</button><button class="rz-btn rz-btn-danger" type="submit">Continue…</button></div></form>`);
            const m = api.modal("Reset two-step", f); f.querySelector("textarea").focus();
            f.addEventListener("submit", async ev => {
              ev.preventDefault(); const reason = f.querySelector("textarea").value.trim();
              if (!reason) { f.querySelector(".rz-field").classList.add("err"); return; }
              m.close();
              if (!await api.confirm("Turn off two-step for this account, remove its recovery codes and trusted devices, and sign it out everywhere? Its next sign-in needs only the password.")) return;
              try { await api.post("security/reset-2fa", { userId: Number(id), reason }); api.toast("Two-step reset.", "success"); load(); }
              catch (e) { api.toast(e.message, "error"); }
            });
          });
        } catch (e) { api.fail(res, e); }
      }
      load();
    },
  });
})();
