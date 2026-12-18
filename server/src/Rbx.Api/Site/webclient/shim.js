// Runs first on /games/start and at the top of the engine's worker scripts (WebClientController prepends it to WebClient.js).
// Roblox's page and engine call *.roblox.com / *.rbxcdn.com directly; here those requests go to this site's /proxy/<url>,
// which the API maps onto its own /_h/<service> routes (same origin, so the session cookie is sent).
(() => {
  if (self.__ryzonShim) return;
  self.__ryzonShim = true;
  const origin = self.location.origin;
  // The play page's own wording says Ryzon. Legal lines that name the company ("Roblox Corporation", "not affiliated")
  // are left as they are. Pages only: the engine's worker has no document.
  if (typeof document !== 'undefined') {
    const word = /\bRoblox\b(?![._][A-Za-z0-9])/g;
    const keep = /affiliated|Roblox Corporation|endorsed by/i;
    const swap = (s) => (s && !keep.test(s) ? s.replace(word, 'Ryzon').replace(/\bROBLOX\b/g, 'RYZON') : s);
    const text = (n) => { const v = swap(n.nodeValue); if (v !== n.nodeValue) n.nodeValue = v; };
    const element = (el) => {
      for (const a of ['title', 'alt', 'aria-label', 'placeholder']) {
        const v = el.getAttribute && el.getAttribute(a);
        if (v) { const s = swap(v); if (s !== v) el.setAttribute(a, s); }
      }
    };
    const walk = (node) => {
      if (node.nodeType === 3) { if (!/^(SCRIPT|STYLE)$/.test(node.parentNode?.nodeName)) text(node); return; }
      if (node.nodeType !== 1 || /^(SCRIPT|STYLE)$/.test(node.nodeName)) return;
      element(node);
      for (const child of node.childNodes) walk(child);
    };
    // Not before React has taken over the server-drawn page: changing its text first breaks hydration (errors 418/425).
    const start = () => {
    new MutationObserver((changes) => {
      for (const c of changes) {
        if (c.type === 'characterData') walk(c.target);
        else if (c.type === 'attributes') element(c.target);
        else for (const n of c.addedNodes) walk(n);
      }
      const title = swap(document.title);
      if (title !== document.title) document.title = title;
    }).observe(document.documentElement, { subtree: true, childList: true, characterData: true, attributes: true, attributeFilter: ['title', 'alt', 'aria-label', 'placeholder'] });
    walk(document.documentElement);
    };
    addEventListener('load', () => setTimeout(start, 1000), { once: true });
  }
  const hostRe = /(^|\.)(roblox\.com|rbxcdn\.com|rbxinfra\.com|robloxlabs\.com)$/;
  const toProxy = (u) => origin + '/proxy/' + u;
  const rewrite = (u) => {
    try {
      const x = new URL(u, self.location.href);
      if (x.origin !== origin && hostRe.test(x.hostname)) return toProxy(x.href);
    } catch (e) {}
    return u;
  };
  // Pictures the page draws itself (the loading screen's game icon and background: img.src = https://tr.rbxcdn.com/...) load
  // through /proxy/ too; the browser would otherwise ask Roblox's CDN, which doesn't have this site's images.
  if (typeof HTMLImageElement !== 'undefined') {
    const src = Object.getOwnPropertyDescriptor(HTMLImageElement.prototype, 'src');
    if (src && src.set) Object.defineProperty(HTMLImageElement.prototype, 'src', { ...src, set(v) { src.set.call(this, rewrite(String(v))); } });
    const setAttribute = Element.prototype.setAttribute;
    Element.prototype.setAttribute = function (name, value) {
      if (this instanceof HTMLImageElement && String(name).toLowerCase() === 'src') value = rewrite(String(value));
      return setAttribute.call(this, name, value);
    };
  }
  // The play page's "leave for www.roblox.com" step (patched in by WebClientController). Sign-in goes to this site's login; any other
  // reason is shown on the page. A page that already came back with wasmRedirect=1 never redirects again (no loop).
  self.__ryzonRedirect = (reason, path) => {
    console.error('[Ryzon] web client refused to start:', reason, path);
    if (/^\/login/.test(path) && !/[?&]wasmRedirect=1/.test(self.location.search)) { self.location.replace(path); return; }
    const box = document.createElement('div');
    box.style.cssText = 'position:fixed;left:0;right:0;top:0;z-index:2147483647;background:#1b1d22;color:#fff;font:14px sans-serif;padding:14px 18px';
    box.textContent = 'The web client could not start (' + reason + '). Use the Ryzon app to play: ' + self.location.origin + '/games/' + (new URLSearchParams(self.location.search).get('placeId') || '');
    (document.body || document.documentElement).appendChild(box);
  };
  // Leaving a game (patched into WasmPlayer.js by WebClientController): Roblox closes the tab or blanks it; here it goes back to
  // the game's page on Ryzon (only a tab Ryzon opened for the game is closed, since the page behind it is still there).
  self.__ryzonLeft = () => {
    const place = new URLSearchParams(self.location.search).get('placeId') || '';
    if (self.opener) self.close();
    self.location.replace(/^\d+$/.test(place) ? '/games/' + place : '/home');
  };
  // Belt and braces: whatever else tries to send this page to Roblox's own site is cancelled and reported.
  if (self.navigation && self.navigation.addEventListener) self.navigation.addEventListener('navigate', (e) => {
    try {
      const u = new URL(e.destination.url);
      if (u.origin !== self.location.origin && hostRe.test(u.hostname) && e.cancelable) {
        e.preventDefault();
        self.__ryzonRedirect('navigation to ' + u.hostname, u.pathname + u.search);
      }
    } catch (x) {}
  });
  const proxy = { url: toProxy, authHeaders: () => ({}) };
  // WasmPlayer.js only takes this path off *.roblox.com. The session is the browser's own cookie on this origin (sent with every
  // /proxy/ request), so the engine's "auth cookie" is a placeholder; baseUrl keeps the engine building https://<service>.roblox.com URLs.
  self.__wasmDevSettings = Object.assign(self.__wasmDevSettings || {}, {
    apiProxy: proxy, cdnProxy: proxy, baseUrl: 'www.roblox.com', authCookie: 'ryzon-session',
    isCookieFromPool: () => false, allocateCookieFromPool: async () => null, setAuthCookie: () => {},
    getFlagOverrides: () => (self.__rbxLocalFlagOverrides || {}),
  });
  const nativeFetch = self.fetch && self.fetch.bind(self);
  if (nativeFetch) self.fetch = (input, init) => {
    if (typeof input === 'string' || input instanceof URL) return nativeFetch(rewrite(String(input)), init);
    if (input && input.url) { const u = rewrite(input.url); if (u !== input.url) return nativeFetch(new Request(u, input), init); }
    return nativeFetch(input, init);
  };
  if (self.XMLHttpRequest) {
    const open = XMLHttpRequest.prototype.open;
    XMLHttpRequest.prototype.open = function (m, u, ...rest) { return open.call(this, m, rewrite(String(u)), ...rest); };
  }
  if (self.navigator && navigator.sendBeacon) {
    const beacon = navigator.sendBeacon.bind(navigator);
    navigator.sendBeacon = (u, d) => beacon(rewrite(String(u)), d);
  }
  // The engine's local-relay transport (WebSocket -> UDP on the API host) is this site's /local-relay.
  const NativeWS = self.WebSocket;
  self.__ryzonNativeWebSocket = NativeWS;
  if (NativeWS) {
    self.WebSocket = function (url, protocols) {
      const s = String(url);
      if (s === 'wss://localhost/local-relay') url = (self.location.protocol === 'https:' ? 'wss' : 'ws') + '://' + self.location.host + '/local-relay';
      return protocols === undefined ? new NativeWS(url) : new NativeWS(url, protocols);
    };
    self.WebSocket.prototype = NativeWS.prototype;
    Object.assign(self.WebSocket, { CONNECTING: 0, OPEN: 1, CLOSING: 2, CLOSED: 3 });
  }
  // The engine reaches game servers over WebTransport (RbxTransport on unidirectional streams and datagrams). Ryzon's game servers
  // are reached through this site's /wt-relay WebSocket instead, carrying the same streams and datagrams as frames:
  // [kind u8][stream u32 BE][bytes]; kind 1 = client opens a stream, 2 = stream data, 3 = stream finished, 4 = datagram,
  // 5 = server opens a stream, 6 = close (u32 code + UTF-8 reason), 7 = stream reset.
  if (NativeWS && self.ReadableStream) {
    const enc = (kind, id, bytes) => {
      const b = new Uint8Array(5 + (bytes ? bytes.byteLength : 0));
      b[0] = kind; new DataView(b.buffer).setUint32(1, id >>> 0);
      if (bytes) b.set(bytes instanceof Uint8Array ? bytes : new Uint8Array(bytes), 5);
      return b;
    };
    class RelayTransport {
      constructor(url) {
        const ws = new NativeWS((self.location.protocol === 'https:' ? 'wss' : 'ws') + '://' + self.location.host + '/wt-relay?u=' + encodeURIComponent(String(url)));
        ws.binaryType = 'arraybuffer';
        this._ws = ws; this._next = 2; this._in = new Map(); this._done = false;
        let ready, fail, closed;
        this.ready = new Promise((a, b) => { ready = a; fail = b; });
        this.closed = new Promise((a) => { closed = a; });
        this.ready.catch(() => {});
        let dgIn, streamsIn;
        this.datagrams = {
          maxDatagramSize: 1200, incomingHighWaterMark: 64, outgoingHighWaterMark: 64,
          readable: new ReadableStream({ start: (c) => { dgIn = c; } }),
          writable: new WritableStream({ write: (chunk) => this._datagram(chunk) }),
        };
        this.datagrams.createWritable = () => new WritableStream({ write: (chunk) => this._datagram(chunk) });
        this.incomingUnidirectionalStreams = new ReadableStream({ start: (c) => { streamsIn = c; } });
        this.incomingBidirectionalStreams = new ReadableStream({});
        const finish = (info) => {
          if (this._done) return; this._done = true;
          for (const c of this._in.values()) { try { c.error(new Error('session closed')); } catch (e) {} }
          try { dgIn.close(); } catch (e) {} try { streamsIn.close(); } catch (e) {}
          fail(Object.assign(new Error('WebTransport connection failed'), { source: 'session' }));
          closed(info);
        };
        // voice.js (on the page) needs the game's port; the engine may run this in its worker, so it is announced, once the
        // player is in the game: the first physics packet (0x1b) the client sends ([wire id][u16 seq][packet] datagrams),
        // or 45 seconds after connecting, so the mic button doesn't appear on the loading screen.
        const port = (() => { try { return Number(new URL(String(url)).port) || 0; } catch (e) { return 0; } })();
        const announce = (p) => { try { const c = new BroadcastChannel('ryzon-game'); c.postMessage({ port: p }); c.close(); } catch (e) {} };
        let announced = false, fallback = 0;
        this._live = () => { if (announced || !port || this._done) return; announced = true; clearTimeout(fallback); announce(port); };
        ws.onopen = () => { ready(); fallback = setTimeout(this._live, 45000); };
        ws.onerror = () => finish({ closeCode: 0, reason: '' });
        ws.onclose = () => { finish({ closeCode: 0, reason: '' }); clearTimeout(fallback); if (announced) announce(0); };
        ws.onmessage = (e) => {
          const b = new Uint8Array(e.data); if (b.byteLength < 5) return;
          const kind = b[0], id = new DataView(b.buffer, b.byteOffset).getUint32(1), body = b.subarray(5);
          if (kind === 4) { try { dgIn.enqueue(body); } catch (x) {} }
          else if (kind === 5) { let c; streamsIn.enqueue(new ReadableStream({ start: (x) => { c = x; } })); this._in.set(id, c); }
          else if (kind === 2) { const c = this._in.get(id); if (c) c.enqueue(body); }
          else if (kind === 3 || kind === 7) { const c = this._in.get(id); this._in.delete(id); if (c) { try { kind === 3 ? c.close() : c.error(Object.assign(new Error('reset'), { streamErrorCode: 0 })); } catch (x) {} } }
          else if (kind === 6) { const code = body.byteLength >= 4 ? new DataView(body.buffer, body.byteOffset).getUint32(0) : 0; finish({ closeCode: code, reason: new TextDecoder().decode(body.subarray(4)) }); try { ws.close(); } catch (x) {} }
        };
      }
      _datagram(chunk) {
        if (this._live && chunk && chunk.byteLength > 3 && chunk[3] === 0x1b) { this._live(); this._live = null; }
        return this._send(4, 0, chunk);
      }
      _send(kind, id, bytes) {
        if (this._ws.readyState !== 1) return Promise.reject(new Error('session closed'));
        this._ws.send(enc(kind, id, bytes)); return Promise.resolve();
      }
      async createUnidirectionalStream() {
        await this.ready;
        const id = this._next; this._next += 4;
        await this._send(1, id);
        return new WritableStream({ write: (chunk) => this._send(2, id, chunk), close: () => this._send(3, id), abort: () => this._send(7, id) });
      }
      createBidirectionalStream() { return Promise.reject(new Error('not supported')); }
      close(info) {
        if (this._done) return;
        const reason = new TextEncoder().encode((info && info.reason) || ''), b = new Uint8Array(4 + reason.byteLength);
        new DataView(b.buffer).setUint32(0, (info && info.closeCode) >>> 0); b.set(reason, 4);
        this._send(6, 0, b).catch(() => {});
        try { this._ws.close(); } catch (e) {}
      }
    }
    self.WebTransport = RelayTransport;
  }
})();
