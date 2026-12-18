// Voice chat for the web client. Roblox's browser engine has no microphone or WebRTC, so the page does voice itself: a mic button
// beside the engine's top bar, the browser's microphone and WebRTC, straight to the game server's voice relay (the same SFU desktop
// clients use, with its TURN server), and the relay's signalling through the game server over a WebSocket (/web/<port>, the way
// the game itself connects; RyzonRCC Voice.ServeWebAsync). The game port comes from shim.js (BroadcastChannel "ryzon-game").
// Proximity is the relay's: it hears positions from the game server and only forwards nearby speakers.
(() => {
  'use strict';
  if (self.__ryzonVoice || typeof document === 'undefined' || self.top !== self) return;
  self.__ryzonVoice = true;
  if (!self.RTCPeerConnection || !navigator.mediaDevices || !navigator.mediaDevices.getUserMedia || !self.BroadcastChannel) return;

  const S = { port: 0, state: 'off', ws: null, pub: null, sub: null, mic: null, muted: false, ice: null, audios: [], timer: 0, meter: null, ctx: null };
  const NativeWS = self.__ryzonNativeWebSocket || self.WebSocket;

  // ---- UI -------------------------------------------------------------------------------------------------------------
  const MIC = '<path d="M12 14.5a3.5 3.5 0 0 0 3.5-3.5V6a3.5 3.5 0 0 0-7 0v5a3.5 3.5 0 0 0 3.5 3.5Z"/><path d="M18 11a6 6 0 0 1-12 0M12 17v3.5M8.5 20.5h7" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round"/>';
  const MIC_OFF = MIC + '<path d="M4 4l16 16" stroke="currentColor" stroke-width="2" stroke-linecap="round"/>';
  const style = document.createElement('style');
  style.textContent = `
#rz-voice{position:fixed;top:12px;left:172px;z-index:2147483000;width:44px;height:44px;border-radius:22px;border:0;padding:0;
  display:none;align-items:center;justify-content:center;cursor:pointer;color:#fff;background:rgba(18,18,21,.8);
  box-shadow:0 0 0 0 rgba(0,176,111,0);transition:box-shadow .12s,background .12s;-webkit-tap-highlight-color:transparent}
#rz-voice:hover{background:rgba(40,40,46,.9)}
#rz-voice svg{width:24px;height:24px;fill:currentColor}
#rz-voice[data-state=connecting]{opacity:.6;cursor:progress}
#rz-voice[data-state=muted]{color:#ff6b6b}
#rz-voice[data-speaking="1"]{box-shadow:0 0 0 3px rgba(0,176,111,.95)}
#rz-voice-tip{position:fixed;top:62px;left:120px;z-index:2147483000;max-width:280px;padding:8px 12px;border-radius:8px;
  background:rgba(18,18,21,.92);color:#fff;font:500 13px/1.35 "Builder Sans","Source Sans Pro",Arial,sans-serif;display:none;pointer-events:none}`;
  const button = document.createElement('button');
  button.id = 'rz-voice'; button.type = 'button';
  const tip = document.createElement('div');
  tip.id = 'rz-voice-tip';
  let tipTimer = 0;
  function say(text, ms) {
    tip.textContent = text; tip.style.display = text ? 'block' : 'none';
    clearTimeout(tipTimer); if (text && ms) tipTimer = setTimeout(() => { tip.style.display = 'none'; }, ms);
  }
  function render() {
    button.dataset.state = S.state;
    button.innerHTML = '<svg viewBox="0 0 24 24" aria-hidden="true">' + (S.state === 'live' ? MIC : MIC_OFF) + '</svg>';
    const label = { off: 'Join voice chat', connecting: 'Connecting to voice…', live: 'Mute microphone', muted: 'Unmute microphone' }[S.state];
    button.title = label; button.setAttribute('aria-label', label);
    if (S.state !== 'live') button.dataset.speaking = '0';
  }
  function setState(state) { S.state = state; render(); }
  const mount = () => { if (!document.body) return setTimeout(mount, 100); document.head.appendChild(style); document.body.append(button, tip); render(); };
  mount();
  // Clicks must not reach the game, and the game keeps the keyboard afterwards.
  for (const type of ['pointerdown', 'mousedown', 'touchstart']) button.addEventListener(type, (e) => e.stopPropagation(), { passive: true });
  button.addEventListener('click', (e) => {
    e.preventDefault(); e.stopPropagation();
    if (S.state === 'off') start();
    else if (S.state === 'live' || S.state === 'muted') setMuted(S.state === 'live');
    const canvas = document.querySelector('canvas'); if (canvas && canvas.focus) canvas.focus({ preventScroll: true });
  });

  // ---- the game connection (from shim.js, which may run in the engine's worker) ----------------------------------------
  const games = new BroadcastChannel('ryzon-game');
  games.onmessage = (e) => {
    const port = e.data && Number(e.data.port) | 0;
    if (port > 0 && port !== S.port) { if (S.port) stop(); S.port = port; button.style.display = 'flex'; }
    else if (port === 0 && S.port) { stop(); S.port = 0; button.style.display = 'none'; say(''); }
  };

  // ---- signalling ---------------------------------------------------------------------------------------------------
  const ERRORS = {
    unauthorized: 'Voice could not sign you in. Reload the page and try again.',
    'not-in-voice': 'Voice chat is off for you here. Turn it on in Settings › Privacy, then rejoin.',
    unavailable: 'Voice chat is not available on this server.',
  };
  function send(event, args) { if (S.ws && S.ws.readyState === 1) S.ws.send(JSON.stringify({ event, args })); }
  function fail(text) { stop(); say(text, 7000); }

  async function start() {
    if (!S.port) return;
    setState('connecting'); say('');
    let token;
    try {
      const r = await fetch('/web-voice/token?port=' + S.port, { credentials: 'same-origin', cache: 'no-store' });
      if (!r.ok) throw new Error(r.status === 401 ? ERRORS.unauthorized : ERRORS.unavailable);
      token = (await r.json()).token;
      S.mic = await navigator.mediaDevices.getUserMedia({ audio: { echoCancellation: true, noiseSuppression: true, autoGainControl: true } });
    } catch (e) {
      const denied = e && (e.name === 'NotAllowedError' || e.name === 'SecurityError');
      const none = e && e.name === 'NotFoundError';
      return fail(denied ? 'Allow microphone access for this site to use voice chat.' : none ? 'No microphone was found.' : (e && e.message) || ERRORS.unavailable);
    }
    S.muted = false;
    meter(S.mic);
    const ws = new NativeWS((location.protocol === 'https:' ? 'wss://' : 'ws://') + location.host + '/web/' + S.port);
    S.ws = ws;
    ws.onopen = () => ws.send(JSON.stringify({ voice: token }));
    // A game server too old for browser voice never answers the token.
    S.timer = setTimeout(() => { if (S.ws === ws && S.state === 'connecting' && !S.pub) fail(ERRORS.unavailable); }, 10000);
    ws.onmessage = (e) => { if (S.ws !== ws || typeof e.data !== 'string') return; let m; try { m = JSON.parse(e.data); } catch (x) { return; } onMessage(m); };
    ws.onclose = () => { if (S.ws === ws) fail('Voice chat disconnected.'); };
  }

  function onMessage(m) {
    if (m.error) return fail(ERRORS[m.error] || ERRORS.unavailable);
    if (m.ready) { clearTimeout(S.timer); return send('VoiceChatClientVoiceCapability', []); }
    const a = Array.isArray(m.args) ? m.args : [];
    switch (m.event) {
      case 'JoinedVoice': case 'ReJoinedVoice':
        clearTimeout(S.timer); S.timer = setTimeout(publish, 700);     // UserTurnAuth normally follows straight away
        break;
      case 'UserTurnAuth':
        if (Array.isArray(a[4]) && a[4].length) S.ice = [{ urls: a[4], username: String(a[1]), credential: String(a[2]) }];
        clearTimeout(S.timer); publish();
        break;
      case 'PublishingHandshakeAcked':
        if (S.pub) S.pub.setRemoteDescription({ type: 'answer', sdp: unwrap(a[0]) }).catch(() => fail('Voice chat could not connect.'));
        break;
      case 'PublishingHandshakeCompleted':
        setState(S.muted ? 'muted' : 'live'); say('');
        break;
      case 'SubscriptionHandshakeInitiated':
        subscribe(unwrap(a[0]), a[4]);
        break;
      case 'VoiceSetupFailed':
        fail('Voice chat could not connect.');
        break;
    }
  }

  const unwrap = (v) => { if (typeof v !== 'string') return ''; if (v[0] === '{') { try { return JSON.parse(v).sdp || ''; } catch (e) { return ''; } } return v; };

  function gathered(pc) {
    return new Promise((done) => {
      if (pc.iceGatheringState === 'complete') return done();
      const t = setTimeout(done, 4000);
      pc.addEventListener('icegatheringstatechange', () => { if (pc.iceGatheringState === 'complete') { clearTimeout(t); done(); } });
    });
  }

  async function publish() {
    if (S.pub || !S.ws || !S.mic) return;
    const pc = new RTCPeerConnection({ iceServers: S.ice || [] });
    S.pub = pc;
    for (const track of S.mic.getAudioTracks()) { track.enabled = !S.muted; pc.addTrack(track, S.mic); }
    pc.onconnectionstatechange = () => { if (S.pub === pc && pc.connectionState === 'failed') fail('Voice chat could not reach the voice server.'); };
    try {
      await pc.setLocalDescription(await pc.createOffer());
      await gathered(pc);
      if (S.pub === pc) send('PublishingHandshakeInitiated', [pc.localDescription.sdp, S.muted ? 1 : 0]);
    } catch (e) { if (S.pub === pc) fail('Voice chat could not start.'); }
  }

  // The relay offers a new connection whenever the set of speakers you can hear changes.
  async function subscribe(sdp, tag) {
    if (!sdp || typeof tag !== 'number') return;
    closeSubscriber();
    const pc = new RTCPeerConnection({ iceServers: S.ice || [] });
    S.sub = pc;
    pc.ontrack = (e) => {
      if (S.sub !== pc) return;
      const el = new Audio();
      el.autoplay = true;
      el.srcObject = (e.streams && e.streams[0]) || new MediaStream([e.track]);
      el.play().catch(() => {});
      S.audios.push(el);
    };
    try {
      await pc.setRemoteDescription({ type: 'offer', sdp });
      await pc.setLocalDescription(await pc.createAnswer());
      await gathered(pc);
      if (S.sub === pc) send('SubscriptionHandshakeAcked', [tag, pc.localDescription.sdp]);
    } catch (e) { if (S.sub === pc) closeSubscriber(); }
  }

  function closeSubscriber() {
    if (S.sub) { try { S.sub.close(); } catch (e) {} S.sub = null; }
    for (const el of S.audios) { try { el.pause(); el.srcObject = null; } catch (e) {} }
    S.audios = [];
  }

  function setMuted(muted) {
    S.muted = muted;
    if (S.mic) for (const track of S.mic.getAudioTracks()) track.enabled = !muted;
    send('PublishStateChange', [muted ? 1 : 0]);
    setState(muted ? 'muted' : 'live');
  }

  // Green ring while you speak.
  function meter(stream) {
    try {
      const Ctx = self.AudioContext || self.webkitAudioContext; if (!Ctx) return;
      S.ctx = new Ctx();
      const analyser = S.ctx.createAnalyser(); analyser.fftSize = 512;
      S.ctx.createMediaStreamSource(stream).connect(analyser);
      const data = new Uint8Array(analyser.fftSize);
      S.meter = setInterval(() => {
        analyser.getByteTimeDomainData(data);
        let sum = 0; for (let i = 0; i < data.length; i++) { const v = (data[i] - 128) / 128; sum += v * v; }
        button.dataset.speaking = S.state === 'live' && Math.sqrt(sum / data.length) > 0.04 ? '1' : '0';
      }, 100);
    } catch (e) {}
  }

  function stop() {
    clearTimeout(S.timer);
    const ws = S.ws; S.ws = null;
    if (ws) { try { ws.close(); } catch (e) {} }
    if (S.pub) { try { S.pub.close(); } catch (e) {} S.pub = null; }
    closeSubscriber();
    if (S.mic) { for (const t of S.mic.getTracks()) t.stop(); S.mic = null; }
    if (S.meter) { clearInterval(S.meter); S.meter = null; }
    if (S.ctx) { try { S.ctx.close(); } catch (e) {} S.ctx = null; }
    S.ice = null;
    setState('off');
  }
  addEventListener('pagehide', stop);
})();
