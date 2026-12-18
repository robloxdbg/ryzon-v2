

(function () {
  var csrf = '';
  function api(url, body) {
    var options = { method: body ? 'POST' : 'GET', credentials: 'include', headers: {} };
    if (body) { options.headers['content-type'] = 'application/json'; options.headers['x-csrf-token'] = csrf; options.body = JSON.stringify(body); }
    return fetch(url, options).then(function (r) {
      var token = r.headers.get('x-csrf-token');
      if (r.status === 403 && token && token !== csrf) { csrf = token; return api(url, body); }
      return r.json();
    });
  }
  function make(tag, style, text) { var e = document.createElement(tag); if (style) e.style.cssText = style; if (text) e.textContent = text; return e; }
  var box = 'width:100%;box-sizing:border-box;margin:0 0 8px;padding:8px;border-radius:8px;border:1px solid #8888;background:transparent;color:inherit;font:inherit';
  var button = 'padding:9px 16px;border-radius:8px;border:0;cursor:pointer;font:inherit;font-weight:600;background:#335fff;color:#fff';
  function openMessageId() { var m = /messageId=(\d+)|messages\/(\d+)/.exec(location.hash); return m ? +(m[1] || m[2]) : 0; }
  function compose(recipient, replyTo) {
    var shade = make('div', 'position:fixed;inset:0;background:#000a;z-index:100000;display:flex;align-items:center;justify-content:center;padding:16px');
    var dark = !document.body.classList.contains('light-theme');
    var card = make('form', 'width:min(480px,100%);border-radius:12px;padding:20px;background:' + (dark ? '#1b1d21;color:#f7f7f8' : '#fff;color:#202227'));
    card.appendChild(make('h2', 'margin:0 0 12px;font-size:20px', replyTo ? 'Reply' : 'New message'));
    var to = make('input', box); to.placeholder = 'To (username)'; to.setAttribute('aria-label', 'To');
    var subject = make('input', box); subject.placeholder = 'Subject'; subject.maxLength = 256; subject.setAttribute('aria-label', 'Subject');
    var body = make('textarea', box + ';min-height:140px;resize:vertical'); body.placeholder = 'Message'; body.maxLength = 10000; body.setAttribute('aria-label', 'Message');
    var note = make('div', 'min-height:20px;margin:0 0 8px;color:#e5484d'); note.setAttribute('role', 'status');
    var send = make('button', button, 'Send'); send.type = 'submit';
    var cancel = make('button', button + ';background:#8884;color:inherit;margin-left:8px', 'Cancel'); cancel.type = 'button';
    cancel.onclick = function () { shade.remove(); };
    if (replyTo) { to.value = replyTo.sender.name; to.readOnly = true; subject.value = /^RE: /.test(replyTo.subject) ? replyTo.subject : 'RE: ' + replyTo.subject; }
    if (recipient) api('/_h/users/v1/users/' + recipient).then(function (u) { if (u && u.name) to.value = u.name; });
    [to, subject, body, note, send, cancel].forEach(function (e) { card.appendChild(e); });
    card.onsubmit = function (event) {
      event.preventDefault(); send.disabled = true; note.textContent = '';
      var found = replyTo ? Promise.resolve(replyTo.sender.id)
        : api('/_h/users/v1/usernames/users', { usernames: [to.value.trim()] }).then(function (r) { return r.data && r.data[0] && r.data[0].id; });
      found.then(function (id) {
        if (!id) return { success: false, message: 'There is no user with that name.' };
        return api('/_h/privatemessages/v1/messages/send', replyTo ? { replyMessageId: replyTo.id, subject: subject.value, body: body.value, includePreviousMessage: true }
          : { recipientId: id, subject: subject.value, body: body.value });
      }).then(function (r) {
        if (r.success) { shade.remove(); location.reload(); return; }
        note.textContent = r.message || 'The message could not be sent.'; send.disabled = false;
      }).catch(function () { note.textContent = 'The message could not be sent.'; send.disabled = false; });
    };
    shade.appendChild(card); document.body.appendChild(shade); (replyTo ? body : to).focus();
  }
  function start() {
    var bar = make('div', 'position:fixed;right:20px;bottom:20px;z-index:9999;display:flex;gap:8px');
    var reply = make('button', button + ';display:none', 'Reply');
    var current = null;
    function look() {
      var id = openMessageId(); current = null; reply.style.display = 'none';
      if (id) api('/_h/privatemessages/v1/messages/' + id).then(function (m) { if (m && m.sender && !m.isSystemMessage && openMessageId() === id) { current = m; reply.style.display = ''; } });
    }
    reply.onclick = function () { if (current) compose(0, current); };
    bar.appendChild(reply); document.body.appendChild(bar);
    window.addEventListener('hashchange', look); look();
    var wanted = /[?&]compose=(\d+)/.exec(location.search); if (wanted) compose(+wanted[1], null);
  }
  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', start); else start();
})();
