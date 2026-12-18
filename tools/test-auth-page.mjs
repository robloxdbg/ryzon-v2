// Run with: node --test tools/test-auth-page.mjs
import { readFileSync } from 'node:fs';
import vm from 'node:vm';
import test from 'node:test';
import assert from 'node:assert/strict';

const source = readFileSync(new URL('../server/src/Rbx.Api/Site/AuthPage.cs', import.meta.url), 'utf8');
const script = source.split('<script>')[1].split('</script>')[0];

function page(search = '', responses = [], challengeRequired = false) {
  const nodes = new Map();
  for (const id of source.matchAll(/id="([^"]+)"/g)) nodes.set(id[1], {
    value:'', hidden:false, type:id[1] === 'password' ? 'password' : 'text', attributes:{}, listeners:{},
    addEventListener(event, fn) { this.listeners[event] = fn; },
    setAttribute(name, value) { this.attributes[name] = value; },
    removeAttribute(name) { delete this.attributes[name]; }, focus() {}
  });
  const location = {search, href:'https://ryzon.test/' + search, assign(path) { this.destination = path; }};
  const calls = [];
  const document = {getElementById:id => nodes.get(id), body:{classList:{toggle() {}}},
    createElement:() => ({}), head:{appendChild() {}}};
  const context = {document, location, URLSearchParams, URL, console, window:{},
    history:{pushState(_, __, url) { const next = new URL(url, location.href); location.href = next.href; location.search = next.search; }},
    addEventListener() {}, atob:s => Buffer.from(s, 'base64').toString(), btoa:s => Buffer.from(s).toString('base64'),
    fetch:async (path, options) => {
      calls.push({path, body:JSON.parse(options.body), headers:options.headers});
      const next = responses.shift(); assert.ok(next, 'Unexpected request: ' + path);
      return {status:next.status || 200, ok:!next.status || next.status < 400,
        headers:new Headers(next.headers), json:async () => next.data || {}};
    }};
  vm.runInNewContext(script.replace('__AUTH_CONFIG__', JSON.stringify({siteKey:'',challengeRequired})), context);
  return {nodes, location, calls, async fire(id, event = 'submit') {
    await nodes.get(id).listeners[event]({preventDefault() {}});
  }};
}

test('sign up uses current backend fields and returns to the new-user home', async () => {
  const p = page('?mode=signup', [{}]);
  assert.equal(p.nodes.get('birthday').required, true);
  p.nodes.get('username').value = ' example '; p.nodes.get('password').value = 'test-password';
  p.nodes.get('birthday').value = '2000-01-01';
  await p.fire('form');
  assert.equal(p.calls[0].path, '/v1/signup');
  assert.deepEqual(p.calls[0].body, {username:'example',password:'test-password',birthday:'2000-01-01',turnstileToken:''});
  assert.equal(p.location.destination, '/home?nu=true');
  assert.equal(p.nodes.get('password').value, '');
});

test('Discord verification callback returns to signup', () => {
  assert.equal(page('?discord=verified').nodes.get('birthday').required, true);
});

test('switching forms preserves query parameters and updates password autofill', async () => {
  const p = page('?returnUrl=%2Fsettings');
  await p.fire('tab-signup', 'click');
  assert.equal(p.nodes.get('password').autocomplete, 'new-password');
  assert.equal(new URL(p.location.href).searchParams.get('returnUrl'), '/settings');
  await p.fire('tab-login', 'click');
  assert.equal(p.nodes.get('birthday').disabled, true);
  assert.equal(p.nodes.get('password').autocomplete, 'current-password');
});

test('login honors local return paths and rejects external or ambiguous redirects', async () => {
  for (const [value, expected] of [['/settings','/settings'],['//other.test','/home'],['/\\other.test','/home'],['/\n/other.test','/home'],['https://other.test','/home']]) {
    const p = page('?returnUrl=' + encodeURIComponent(value), [{}]);
    p.nodes.get('username').value = 'example'; p.nodes.get('password').value = 'test-password';
    await p.fire('form');
    assert.equal(p.calls[0].body.ctype, 'Username');
    assert.equal(p.location.destination, expected);
  }
});

test('backend errors are shown without navigating', async () => {
  const p = page('', [{status:403,data:{errors:[{message:'Incorrect username or password.'}]}}]);
  await p.fire('form');
  assert.equal(p.nodes.get('error').textContent, 'Incorrect username or password.');
  assert.equal(p.location.destination, undefined);
  assert.equal(p.nodes.get('submit').disabled, false);
});

test('required human verification is never skipped', async () => {
  const p = page('', [], true); await p.fire('form');
  assert.equal(p.calls.length, 0);
  assert.equal(p.nodes.get('error').textContent, 'Please complete the verification challenge.');
});

test('CSRF retry carries the returned token', async () => {
  const p = page('', [{status:403,headers:{'x-csrf-token':'new-token'}},{}]);
  await p.fire('form');
  assert.equal(p.calls[1].headers['x-csrf-token'], 'new-token');
  assert.equal(p.location.destination, '/home');
});

test('two-step login sends, verifies, continues and redeems the existing challenge', async () => {
  const metadata = Buffer.from(JSON.stringify({userId:'123',challengeId:'challenge-1'})).toString('base64');
  const p = page('', [{status:403,headers:{'rblx-challenge-type':'twostepverification','rblx-challenge-id':'challenge-1','rblx-challenge-metadata':metadata}},
    {}, {data:{verificationToken:'verified-token'}}, {}, {}]);
  p.nodes.get('password').value = 'test-password';
  await p.fire('form');
  assert.equal(p.nodes.get('two-step').hidden, false);
  assert.equal(p.location.destination, undefined);
  p.nodes.get('code').value = '123456'; await p.fire('two-step');
  assert.deepEqual(p.calls.map(c => c.path), ['/v2/login',
    '/_h/twostepverification/v1/users/123/challenges/email/send-code',
    '/_h/twostepverification/v1/users/123/challenges/email/verify',
    '/_h/apis/challenge/v1/continue', '/v2/login']);
  assert.equal(p.calls[4].headers['rblx-challenge-id'], 'challenge-1');
  assert.equal(JSON.parse(Buffer.from(p.calls[4].headers['rblx-challenge-metadata'], 'base64')).verificationToken, 'verified-token');
  assert.equal(p.location.destination, '/home');
  assert.equal(p.nodes.get('password').value, '');
});

test('canceling two-step verification clears credentials without signing in', async () => {
  const metadata = Buffer.from(JSON.stringify({userId:'123'})).toString('base64');
  const p = page('', [{status:403,headers:{'rblx-challenge-type':'twostepverification','rblx-challenge-id':'challenge-1','rblx-challenge-metadata':metadata}},{}]);
  p.nodes.get('password').value = 'test-password'; await p.fire('form');
  await p.fire('cancel', 'click');
  assert.equal(p.nodes.get('two-step').hidden, true);
  assert.equal(p.nodes.get('password').value, '');
  assert.equal(p.location.destination, undefined);
});
