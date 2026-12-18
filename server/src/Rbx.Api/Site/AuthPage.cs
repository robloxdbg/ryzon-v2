using System.Text.Json;

namespace Rbx.Api.Site;

// The public account page (log in / sign up). It is laid out like the Roblox app's own sign-in screens and built from the
// same assets: the Foundation design-system stylesheet (tokens, typography, dark colour mode), Builder Sans, and the app's
// BuilderIcons ligature font, rebranded. It does not depend on a captured page. discord.js (injected by
// LocaleHtmlMiddleware) relies on the ids form, username, password, birthday, tab-login and tab-signup and on the
// body's "signup" class.
public static class AuthPage
{
    public static string Html(IConfiguration cfg) => Page.Replace("__AUTH_CONFIG__", JsonSerializer.Serialize(new
    {
        siteKey = cfg["Turnstile:SiteKey"] ?? "",
        challengeRequired = !string.IsNullOrWhiteSpace(cfg["Turnstile:Secret"]),
    })).Replace("__RBX_CSS__", Stack).Replace("__RBX_JS__", Scripts);

    // Roblox's account-integrity challenge stack from the login page (served from /cdn): the 2-Step Verification modal
    // is Roblox's own Challenge.js, its strings patched for Discord by ChromeTrim. Order matters: each bundle uses the ones before it.
    static readonly string[] ChallengeCss =
    [
        "30513cf72cd0250d8aa76fb9de723a952c18fa620a8e2ab676ffcd238c4672ac-ReactStyleGuide",
        "221ade875d1e8b815363ae697e20ceef32c90fffec39186f59d1cdc43f9b25c0-StyleGuide",
        "b8f8f15a57a66e73469ae72eea7d8905346afa78b9f2397627cd099f7dcc779a-CaptchaCore",
        "a1e67690ea675055cc824a3b7d98902332cece3d52c18b7420c72e53873f641c-EmailVerifyCodeModal",
        "a352f44e24213028a9a7ed8ad5a3e59b95375069a37d44a3cbc8aa355789a43d-Challenge"
    ];
    static readonly string[] ChallengeJs =
    [
        "50fc9b1cd8481cba36f39a8a3241048d",
        "fc00826f9e0f8fd2f6bfe2152fb652d4f73e1a12e1ad50ad234d2f60854a311c-Polyfill",
        "2f0fd0c2760ff1898187af6df3b764f4b08f77a315d0a33654f105f61b0ea6d0",
        "ddf71f4bf086237706507ee77fae4381d9213ff637c663a5613da97ef27d1e8a-EnvironmentUrls",
        "69792ba68738c4df0266885d6e3f59a121c1a727d1399b3fb83590023892b9b7-HeaderScripts",
        "f3a217cc73f72b82894dc26c4057369ae7a26d8b60e579dc807fc1963ff91598-InternationalCore",
        "d16e6f3b83d217e09e5c46ddcc078aeca8fa3b69fc40979b173ea1c0079cf481-TranslationResources",
        "4bae454bf5dab3028073fea1e91b6f19",
        "3549e188c34f5a2d6fd6ff275813b3bc",
        "5d22e5e6628d3812d09c8cdd2aef7569afe36d624a9e7fb7a14f5148c6c9a56b-CoreUtilities",
        "b1eec88f581c575b721433689f5e4e1b5b47ec1df1bfbe5595660480ba2b104c-React",
        "c2842bfcd97e55a576b1e191a6db391103a029714ef58c8932cd301be2bede05-WebBlox",
        "350730ac37c2d24576b0ac806e102b17df06273610b1769a41eeb28eb9569276-ReactUtilities",
        "35639994051921a3460fc6295c3c45138ea72a065cab1d4f846279ac36a0ff3a-Experimentation",
        "e33477c956a2adf0925fd9ce93004152929801c5bfc09f91ac19caa377b8e99f-ReactStyleGuide",
        "4a852a00887fba4111ace530165b849dbf020ab8a943a976a9e919fb500eb311-Sentry",
        "8e79851738baf4a99514ce726568faa52a0155d6298e0ed7521a210bde79c688-CaptchaCore",
        "9924a686bd1dc1a2f4f42ea04ea587397602739b7977c06a3a43bc90df38bc9e-EmailVerifyCodeModal",
        "a4b0c9da07a5fb32b884384b0599fba8162acb049588e3e16bac318aababc5a9",
        "8bb519e5ff19cfc45bbf0fb7bfcf333106922bf91abce540c3ff310336604cda",
        "cfcd81415cfff6b93a5e4b3af0fc378467122eb075bc63b1934c6136ae6cf8ac",
        "eea8de1ac382f0f9c757f8a274118b3680e3ffb9abb28402b8e8d273fe15d181-Challenge",
        "5fbd8389fb24177a5be64285e12645c445dee91f0a686d5bed5865f0e009d387",
        "88bacf62dae20f1d352d30afbd3df4c64ba7a24c551c6ee02152719cfb11b830",
        "726682c0c066e0150513ead10cf4b31f2d98410c67109a38fe3adf1216e8688f",
        "44ff0f2cc820b734456e36bcd3528a30460f0576ff6ff17478b2d84824b64abd",
        "39fc596fe35569666d5a3de2830296da4164ebf2ab50e1268b6f4617cb51ce43",
        "e7e3731285889059db29156a67cd4e5358a2dbf2102a88f49403c524cab2ba91",
        "94a14bf31ad0a75d3878f6772e6d5a251e7da9b64894e2176a07f65f4d79d8a3",
        "993eb6cb9b2ed18baadeca1088086e99ede5c9877cb7fe9700e0c6854bfeefe0",
        "730fcbf0eba6dd82de9b0029e157627f023e6f448059c5b4c6a4f356222b3ac0",
        "b41227fe1ecc1f4409f2e33f02d4d968f6d6389349d2221f481ff3b34e01a257",
        "e92d027c197738388b36f7a8164dd7bdfc61a638ac1acaeb577a92fb77a98857",
        "264d4bed21a614e8a15806c5d97af0aa92f26a99f5bf89b2e94cd705728b9f1f",
        "2da1b676b979a60ce3b9471d919f53c6523c606f10e6ba75fa3c168945b8455a",
        "5b220b5a67a737eb342362cad0f4b9de482619f2d0bf2c2fdaacda58261b79cd",
        "0fe97bffcb328f446dd0f247d2d42e740d354ef70bd54b9371ece139569a5e72",
        "3fec2c529efef400a78a26a5c0a2d33e3e7ec0a13971616a31cd958214c71e37",
        "e8589b4de7e49cffa448d5ced862119339a4a366e7a9df35b7e886b68b3f9453",
        "31bf401f9158c39cc2383cb2f432630b5ed2cdf1f40a5618fc790a9fc74377af"
    ];
    static readonly string Stack = JsonSerializer.Serialize(ChallengeCss.Select(c => "/cdn/css/" + c + ".css"));
    static readonly string Scripts = JsonSerializer.Serialize(ChallengeJs.Select(j => "/cdn/js/" + j + ".js"));

    const string Page = """
<!doctype html>
<html lang="en" class="color-mode-dark">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<meta name="color-scheme" content="dark">
<title>Log in · Ryzon</title>
<link rel="icon" href="/brand/favicon.png">
<link rel="preload" href="/brand/login-bg.jpg" as="image">
<link rel="preload" href="/brand/fonts/BuilderSans-Regular.woff2" as="font" type="font/woff2" crossorigin>
<link rel="preload" href="/brand/fonts/BuilderIcons-Regular.woff2" as="font" type="font/woff2" crossorigin>
<link rel="stylesheet" href="/cdn/css/d6aa98dfd1ba8892105715594e7cf0cf691b3988dce84a992a7b32e486c46f87-Builder.css">
<link rel="stylesheet" href="/cdn/css/e1fd6307af4f760271d32305a4ceb11e1c38ebe1aee501edcacb46437f9f7099-FoundationCss.css">
<style>
@font-face{font-family:BuilderIcons;src:url(/brand/fonts/BuilderIcons-Regular.woff2) format("woff2");font-weight:400;font-style:normal;font-display:block}
*{box-sizing:border-box}
html,body{margin:0;min-height:100%;background:var(--color-surface-0);color:var(--color-content-default)}
body{font-family:"Builder Sans",Arial,sans-serif;min-height:100vh;min-height:100dvh;display:flex;flex-direction:column;align-items:center;padding:40px 20px;position:relative}
/* The desktop app's sign-in backdrop: the moving wall of experiences, darkened, behind everything. */
.backdrop{position:fixed;inset:0;z-index:0;overflow:hidden;background:#07080b url(/brand/login-bg.jpg) center/cover no-repeat;pointer-events:none;user-select:none}
.backdrop video{position:absolute;inset:0;width:100%;height:100%;object-fit:cover}
.backdrop::after{content:"";position:absolute;inset:0;background:radial-gradient(ellipse at center,rgba(7,8,11,.35) 0%,rgba(7,8,11,.75) 100%)}
main,footer{position:relative;z-index:1}
@media (prefers-reduced-motion:reduce){.backdrop video{display:none}}
.bi{font-family:BuilderIcons;font-feature-settings:"liga";font-style:normal;font-weight:400;font-size:24px;line-height:1;display:inline-block;width:1em;text-align:center;-webkit-font-smoothing:antialiased;speech:none;user-select:none}
main{width:100%;max-width:464px;margin:auto 0;display:flex;flex-direction:column;gap:24px;padding:32px;border-radius:var(--radius-large);background:var(--color-surface-0);box-shadow:0 0 0 1px var(--color-stroke-default),0 24px 64px rgba(0,0,0,.5)}
@media (max-width:520px){body{padding:24px 12px}main{padding:24px 16px}}
.brand{display:flex;justify-content:center}
.brand img{height:28px;width:auto}
h1{margin:0;text-align:center;color:var(--color-content-emphasis)}
form{display:flex;flex-direction:column;gap:16px;margin:0}
.field{display:flex;flex-direction:column;gap:8px}
.field>label,.field>.label{color:var(--color-content-emphasis)}
.hint{color:var(--color-content-muted);margin:0}
.input{display:flex;align-items:center;height:var(--size-1200);border-radius:var(--radius-medium);background:var(--color-shift-100);box-shadow:inset 0 0 0 var(--stroke-standard,1px) var(--color-stroke-default);transition:box-shadow .12s}
.input:hover{box-shadow:inset 0 0 0 var(--stroke-standard,1px) var(--color-stroke-emphasis)}
.input:focus-within{box-shadow:inset 0 0 0 2px var(--color-content-emphasis)}
.input.invalid{box-shadow:inset 0 0 0 2px var(--color-system-alert)}
.input input,.input select{flex:1;min-width:0;height:100%;border:0;outline:0;background:transparent;color:var(--color-content-emphasis);font:inherit;padding:0 16px;appearance:none;-webkit-appearance:none;font:var(--typography-body-large-font)}
.input input::placeholder{color:var(--color-content-muted)}
.input select{cursor:pointer;padding-right:40px}
.input select option{background:var(--color-surface-100);color:var(--color-content-emphasis)}
.input select:invalid{color:var(--color-content-muted)}
.input .trail{margin-right:12px;color:var(--color-content-default);background:none;border:0;padding:4px;cursor:pointer;border-radius:var(--radius-small,4px);display:flex}
.select{position:relative;flex:1}
.select .bi{position:absolute;right:12px;top:50%;transform:translateY(-50%);pointer-events:none;color:var(--color-content-default)}
.birthday-row{display:flex;gap:8px}
.birthday-row .select{min-width:0}
.birthday-row .select:first-child{flex:1.4}
.btn{display:flex;align-items:center;justify-content:center;gap:8px;width:100%;height:var(--size-1200);border:0;border-radius:var(--radius-medium);font-family:inherit;cursor:pointer;position:relative;overflow:hidden}
.btn::after{content:"";position:absolute;inset:0;background:transparent;transition:background .12s}
.btn:hover::after{background:var(--color-state-hover)}
.btn:active::after{background:var(--color-state-press)}
.btn-primary{background:var(--color-action-emphasis-background);color:var(--color-action-emphasis-foreground)}
.btn-standard{background:var(--color-action-standard-background,var(--color-shift-200));color:var(--color-content-emphasis)}
.btn-text{background:transparent;color:var(--color-content-emphasis);height:auto;padding:8px}
.btn:disabled{opacity:.5;cursor:wait}
.btn:disabled::after{background:transparent}
.message{display:flex;gap:8px;align-items:flex-start;margin:0}
.message:empty{display:none}
#error{color:var(--color-system-alert)}
#error .bi .bi{font-size:20px}
#notice{color:var(--color-content-default);padding:12px 16px;border-radius:var(--radius-medium);background:var(--color-shift-100)}
#notice .bi{font-size:20px;color:var(--color-content-emphasis)}
#challenge{display:flex;justify-content:center;width:100%}
#challenge:empty{display:none}
.switch{text-align:center;color:var(--color-content-default);margin:0}
.switch a{color:var(--color-content-emphasis);font-weight:600;text-decoration:underline;text-underline-offset:3px}
body.signup #switch-login-row,body.signup #forgot-row{display:none}
body:not(.signup) #switch-signup-row{display:none}
footer{color:var(--color-content-default);text-align:center;margin-top:32px;text-shadow:0 1px 2px rgba(0,0,0,.6)}
a{color:inherit}
[hidden]{display:none!important}
/* Switching between log in and sign up: the panel content fades out, swaps, and fades back in while the panel's
   height eases to the new size. */
main{transition:height .28s cubic-bezier(.2,0,0,1);overflow:hidden}
main>*:not(.brand){transition:opacity .16s ease,transform .16s ease}
main.fading>*:not(.brand){opacity:0;transform:translateY(6px)}
@media (prefers-reduced-motion:reduce){main,main>*:not(.brand){transition:none}}
:focus-visible{outline:2px solid var(--color-content-emphasis);outline-offset:2px}
/* discord.js renders its button above #form; give it the app's button shape. */
.ryzon-discord-verify{margin:0;font-family:inherit}
.ryzon-discord-btn{height:var(--size-1200)!important;min-height:0;border-radius:var(--radius-medium)!important;box-shadow:none!important;font:var(--typography-title-large-font)!important}
/* Accounts still signed in on this browser (Roblox's account switcher, after logging out of one of them). */
.accounts{display:flex;flex-direction:column;gap:8px}
.accounts .label{color:var(--color-content-emphasis);margin:0}
.account{display:flex;align-items:center;gap:12px;width:100%;padding:8px 12px;border:0;border-radius:var(--radius-medium);background:var(--color-shift-100);color:var(--color-content-emphasis);font-family:inherit;text-align:left;cursor:pointer;position:relative;overflow:hidden}
.account::after{content:"";position:absolute;inset:0;background:transparent;transition:background .12s}
.account:hover::after{background:var(--color-state-hover)}
.account:active::after{background:var(--color-state-press)}
.account:disabled{opacity:.5;cursor:wait}
.account img{width:40px;height:40px;border-radius:50%;background:var(--color-shift-200);flex:none}
.account .names{display:flex;flex-direction:column;min-width:0;flex:1}
.account .names span{overflow:hidden;text-overflow:ellipsis;white-space:nowrap}
.account .names .text-caption-medium{color:var(--color-content-muted)}
body.signup #accounts{display:none}
/* Test sites have no Discord verification. */
.divider{display:flex;align-items:center;gap:12px;color:var(--color-content-muted)}
.divider::before,.divider::after{content:"";flex:1;height:1px;background:var(--color-stroke-default)}
</style>
</head>
<body>
<div class="backdrop" aria-hidden="true" oncontextmenu="return false"><video src="/brand/login-bg.mp4" poster="/brand/login-bg.jpg" autoplay muted loop playsinline preload="auto" disablepictureinpicture disableremoteplayback controlslist="nodownload nofullscreen noremoteplayback" tabindex="-1"></video></div>
<main aria-labelledby="heading">
<div class="brand"><img src="/brand/wordmark.png" alt="Ryzon"></div>
<h1 id="heading" class="text-heading-medium">Log in to Ryzon</h1>
<p id="notice" class="message text-body-medium" role="status"></p>
<section id="accounts" class="accounts" aria-labelledby="accounts-label" hidden>
<p id="accounts-label" class="label text-title-medium">Switch accounts</p>
<div id="account-list" class="accounts"></div>
<div class="divider text-caption-medium">or log in to another account</div>
</section>
<form id="form" novalidate>
<div class="divider text-caption-medium" id="divider">or</div>
<div class="field">
<label for="username" class="text-title-medium">Username</label>
<div class="input"><input id="username" name="username" class="text-body-large" autocomplete="username" maxlength="50" placeholder="Username" required aria-describedby="username-hint"></div>
<p id="username-hint" class="hint text-caption-medium" hidden>3-20 characters. Letters, numbers and one underscore.</p>
</div>
<div class="field">
<label for="password" class="text-title-medium">Password</label>
<div class="input"><input id="password" name="password" class="text-body-large" type="password" autocomplete="current-password" maxlength="200" placeholder="Password" required aria-describedby="password-hint">
<button id="show-password" class="trail" type="button" aria-label="Show password" aria-pressed="false"><span class="bi" aria-hidden="true">eye</span></button></div>
<p id="password-hint" class="hint text-caption-medium" hidden>At least 8 characters.</p>
</div>
<div id="birthday-field" class="field" role="group" aria-labelledby="birthday-label" hidden>
<span id="birthday-label" class="label text-title-medium">Birthday</span>
<div class="birthday-row">
<div class="select input"><select id="bday-month" class="text-body-large" aria-label="Month" required><option value="" disabled selected>Month</option></select><span class="bi" aria-hidden="true">chevron-small-down</span></div>
<div class="select input"><select id="bday-day" class="text-body-large" aria-label="Day" required><option value="" disabled selected>Day</option></select><span class="bi" aria-hidden="true">chevron-small-down</span></div>
<div class="select input"><select id="bday-year" class="text-body-large" aria-label="Year" required><option value="" disabled selected>Year</option></select><span class="bi" aria-hidden="true">chevron-small-down</span></div>
</div>
<input id="birthday" name="birthday" type="hidden" disabled>
</div>
<div id="challenge"></div>
<p id="error" class="message text-body-medium" role="alert"></p>
<button id="submit" class="btn btn-primary text-title-large" type="submit">Log in</button>
</form>
<p class="switch text-body-medium" id="forgot-row"><a href="/login/forgot-password-or-username">Forgot Password or Username?</a></p>
<p class="switch text-body-medium" id="switch-signup-row">Already have an account? <a id="tab-login" href="/?mode=login">Log in</a></p>
<p class="switch text-body-medium" id="switch-login-row">Don't have an account? <a id="tab-signup" href="/?mode=signup">Sign up</a></p>
<noscript><p class="text-body-medium">Enable JavaScript to log in or sign up.</p></noscript>
</main>
<footer class="text-caption-medium">©2026 Ryzon. Not affiliated with, endorsed by or connected to Roblox Corporation.</footer>
<script>
(() => {
  'use strict';
  const config = __AUTH_CONFIG__;
  const $ = id => document.getElementById(id);
  const params = new URLSearchParams(location.search);
  let signup = false, busy = false, csrf = '', widget = null, token = '';
  const MONTHS = ['January','February','March','April','May','June','July','August','September','October','November','December'];
  function returnPath() {
    const value = params.get('returnUrl') || params.get('ReturnUrl') || '/home';
    return value.startsWith('/') && !value.startsWith('//') && !/[\\\x00-\x20]/.test(value) ? value : '/home';
  }
  function icon(name) { const s = document.createElement('span'); s.className = 'bi'; s.setAttribute('aria-hidden', 'true'); s.textContent = name; return s; }
  // Messages carry an icon like the app's inline alerts; an empty message hides itself.
  function say(id, text, iconName) {
    const el = $(id); el.textContent = '';
    if (!text) return;
    if (iconName) el.appendChild(icon(iconName));
    const span = document.createElement('span'); span.textContent = text; el.appendChild(span);
  }
  function resetChallenge() {
    token = '';
    if (widget !== null && window.turnstile) window.turnstile.reset(widget);
  }
  // Birthday: Month / Day / Year pickers, as in the app, composed into #birthday (yyyy-mm-dd).
  (function fillBirthday() {
    MONTHS.forEach((m, i) => $('bday-month').add(new Option(m, String(i + 1).padStart(2, '0'))));
    for (let d = 1; d <= 31; d++) $('bday-day').add(new Option(String(d), String(d).padStart(2, '0')));
    const now = new Date().getFullYear();
    for (let y = now; y >= now - 100; y--) $('bday-year').add(new Option(String(y), String(y)));
  })();
  function syncBirthday() {
    const y = $('bday-year').value, m = $('bday-month').value, d = $('bday-day').value;
    const days = y && m ? new Date(+y, +m, 0).getDate() : 31;
    for (const o of $('bday-day').options) if (o.value) o.disabled = +o.value > days;
    if (d && +d > days) $('bday-day').value = '';
    $('birthday').value = y && m && $('bday-day').value ? y + '-' + m + '-' + $('bday-day').value : '';
  }
  for (const id of ['bday-month','bday-day','bday-year']) $(id).addEventListener('change', syncBirthday);
  function mode() {
    if (busy) return;
    const current = new URLSearchParams(location.search);
    signup = current.get('mode') === 'signup' || (!current.has('mode') && current.get('discord') === 'verified');
    document.body.classList.toggle('signup', signup);
    $('heading').textContent = signup ? 'Create your Ryzon account' : 'Log in to Ryzon';
    document.title = (signup ? 'Sign up' : 'Log in') + ' · Ryzon';
    $('submit').textContent = signup ? 'Sign up' : 'Log in';
    $('birthday-field').hidden = !signup;
    $('birthday').disabled = !signup;
    $('username-hint').hidden = !signup;
    $('password-hint').hidden = !signup;
    $('password').autocomplete = signup ? 'new-password' : 'current-password';
    $('password').minLength = signup ? 8 : 1;
    $('username').maxLength = signup ? 20 : 50;
    say('error', '');
    say('notice', signup ? 'Verify with Discord before signing up.' : '', 'circle-i');
    for (const name of ['login', 'signup']) {
      const link = $('tab-' + name);
      const url = new URL(location.href); url.searchParams.set('mode', name);
      link.href = url.pathname + url.search;
    }
    for (const el of document.querySelectorAll('.input.invalid')) el.classList.remove('invalid');
    resetChallenge();
  }
  async function post(path, body, headers = {}) {
    const send = () => fetch(path, {method:'POST', credentials:'same-origin',
      headers:{'content-type':'application/json', 'x-csrf-token':csrf, ...headers}, body:JSON.stringify(body)});
    let response = await send();
    const nextCsrf = response.headers.get('x-csrf-token');
    if (response.status === 403 && nextCsrf && nextCsrf !== csrf) { csrf = nextCsrf; response = await send(); }
    const data = await response.json().catch(() => ({}));
    if (!response.ok) {
      const error = new Error(data.errors?.[0]?.message || 'Unable to complete the request. Try again.');
      error.response = response; throw error;
    }
    return data;
  }
  // Roblox's challenge stack, loaded the first time a login needs 2-Step Verification.
  const RBX_CSS = __RBX_CSS__, RBX_JS = __RBX_JS__;
  let challengeStack = null;
  function loadChallengeStack() {
    return challengeStack ||= (async () => {
      const metas = {'environment-meta':{'data-domain':'roblox.com','data-is-testing-site':'false'},
        'locale-data':{'data-language-code':'en_us','data-language-name':'English','data-url-locale':'','data-override-language-header':'false'},
        'csrf-token':{'data-token':csrf}, 'device-meta':{'data-device-type':'computer','data-is-desktop':'true'},
        'page-meta':{'data-internal-page-name':'Login'}};
      for (const [name, attrs] of Object.entries(metas)) {
        if (document.querySelector('meta[name="' + name + '"]')) continue;
        const m = document.createElement('meta'); m.name = name;
        for (const [k, v] of Object.entries(attrs)) m.setAttribute(k, v);
        document.head.append(m);
      }
      for (const href of RBX_CSS) { const l = document.createElement('link'); l.rel = 'stylesheet'; l.href = href; document.head.append(l); }
      for (const src of RBX_JS) await new Promise(resolve => {
        const s = document.createElement('script'); s.src = src; s.onload = s.onerror = resolve; document.body.append(s);
      });
      if (!window.Roblox?.AccountIntegrityChallengeService?.Generic) throw new Error('Unable to start verification. Try again.');
    })().catch(error => { challengeStack = null; throw error; });
  }
  function setBusy(value) {
    busy = value;
    $('submit').disabled = value;
  }
  // The form is novalidate so errors use the page's own alert style; this does the browser's checks.
  function invalid() {
    for (const el of document.querySelectorAll('.input.invalid')) el.classList.remove('invalid');
    const mark = (el, text) => { el.closest('.input').classList.add('invalid'); el.focus(); return text; };
    if (!$('username').value.trim()) return mark($('username'), 'Enter your username.');
    if (!$('password').value) return mark($('password'), 'Enter your password.');
    if (signup) {
      if ($('password').value.length < 8) return mark($('password'), 'Passwords must be at least 8 characters.');
      for (const id of ['bday-month','bday-day','bday-year']) if (!$(id).value) return mark($(id), 'Enter your birthday.');
    }
    return '';
  }
  $('form').addEventListener('submit', async event => {
    event.preventDefault(); if (busy) return;
    say('error', '');
    const problem = invalid();
    if (problem) { say('error', problem, 'triangle-exclamation'); return; }
    if (config.challengeRequired && !token) { say('error', 'Please complete the verification challenge.', 'triangle-exclamation'); return; }
    const body = signup ? {username:$('username').value.trim(), password:$('password').value, birthday:$('birthday').value, turnstileToken:token}
      : {ctype:'Username', cvalue:$('username').value.trim(), password:$('password').value, turnstileToken:token};
    setBusy(true);
    try {
      await post(signup ? '/v1/signup' : '/v2/login', body);
      $('password').value = '';
      location.assign(signup ? '/home?nu=true' : returnPath());
    } catch (error) {
      const response = error.response;
      if (!signup && response?.headers.get('rblx-challenge-type') === 'twostepverification') {
        // Roblox's own 2-Step Verification modal (Challenge.js), as on roblox.com; the code is DMed on Discord.
        try {
          await loadChallengeStack();
          await window.Roblox.AccountIntegrityChallengeService.Generic.interceptChallenge({
            retryRequest: (challengeId, metadataBase64) => post('/v2/login', body,
              {'rblx-challenge-id':challengeId, 'rblx-challenge-type':'twostepverification', 'rblx-challenge-metadata':metadataBase64}),
            containerId:'login-challenge',
            challengeId:response.headers.get('rblx-challenge-id'),
            challengeTypeRaw:response.headers.get('rblx-challenge-type'),
            challengeMetadataJsonBase64:response.headers.get('rblx-challenge-metadata')});
          $('password').value = '';
          location.assign(returnPath());
        } catch (challengeError) {
          // Closing the modal abandons the challenge and leaves the form as it was, as on Roblox.
          const abandoned = challengeError?.kind === 'abandoned' || /Kind: abandoned/.test(String(challengeError?.message));
          if (!abandoned) say('error', /^Got \(/.test(String(challengeError?.message)) ? 'Unable to verify. Please try again.' : challengeError.message, 'triangle-exclamation');
        }
      } else say('error', error.message, 'triangle-exclamation');
    } finally { setBusy(false); resetChallenge(); }
  });
  $('show-password').addEventListener('click', () => {
    const show = $('password').type === 'password';
    $('password').type = show ? 'text' : 'password';
    $('show-password').firstElementChild.textContent = show ? 'eye-slash' : 'eye';
    $('show-password').setAttribute('aria-label', show ? 'Hide password' : 'Show password');
    $('show-password').setAttribute('aria-pressed', String(show));
  });
  for (const id of ['username','password']) $(id).addEventListener('input', () => $(id).closest('.input').classList.remove('invalid'));
  // Fade the panel out, switch mode, then fade back in while the panel's height animates to fit.
  let switching = false;
  const reduced = matchMedia('(prefers-reduced-motion: reduce)');
  function switchMode(apply) {
    if (reduced.matches) { apply(); return; }
    if (switching) return;
    switching = true;
    const main = document.querySelector('main');
    const from = main.offsetHeight;
    main.style.height = from + 'px';
    main.classList.add('fading');
    setTimeout(() => {
      apply();
      main.style.height = 'auto';
      const next = main.offsetHeight;
      main.style.height = from + 'px';
      void main.offsetHeight;
      requestAnimationFrame(() => {
        main.style.height = next + 'px';
        main.classList.remove('fading');
        setTimeout(() => { main.style.height = ''; switching = false; }, 300);
      });
    }, 160);
  }
  for (const name of ['login','signup']) $('tab-' + name).addEventListener('click', event => {
    event.preventDefault(); if (busy) return;
    const href = $('tab-' + name).href;
    switchMode(() => { history.pushState(null, '', href); mode(); });
  });
  addEventListener('popstate', () => switchMode(mode));
  // The "or" divider only makes sense once discord.js has put its button above the form.
  // Only childList is watched (and the value is only written when it changes) so updating the divider can't re-trigger it.
  function syncDivider() {
    const hide = !document.querySelector('.ryzon-discord-verify .ryzon-discord-btn');
    if ($('divider').hidden !== hide) $('divider').hidden = hide;
  }
  new MutationObserver(syncDivider).observe(document.querySelector('main'), {childList:true, subtree:true});
  syncDivider();
  // Accounts this browser is still signed in to (Roblox's account switcher): pick one to continue as it.
  (async function accounts() {
    try {
      const meta = await post('/_h/apis/account-switcher/v1/getLoggedInUsersMetadata', {encrypted_users_data_blob:'', remove_invalid_active_user:true});
      if (meta.active_user_id) return;
      const ids = (meta.logged_in_users_metadata || []).map(u => Number(u.user_id)).filter(Boolean);
      if (!ids.length) return;
      const users = (await post('/_h/users/v1/users', {userIds:ids})).data || [];
      const thumbs = await fetch('/_h/thumbnails/v1/users/avatar-headshot?size=48x48&format=Png&isCircular=false&userIds=' + ids.join(','))
        .then(r => r.json()).then(r => Object.fromEntries((r.data || []).map(t => [t.targetId, t.imageUrl]))).catch(() => ({}));
      const list = $('account-list');
      for (const id of ids) {
        const u = users.find(x => x.id === id); if (!u) continue;
        const b = document.createElement('button'); b.type = 'button'; b.className = 'account';
        const img = document.createElement('img'); img.alt = ''; if (thumbs[id]) img.src = thumbs[id];
        const names = document.createElement('span'); names.className = 'names';
        const dn = document.createElement('span'); dn.className = 'text-title-medium'; dn.textContent = u.displayName;
        const un = document.createElement('span'); un.className = 'text-caption-medium'; un.textContent = '@' + u.name;
        names.append(dn, un);
        b.append(img, names, icon('chevron-small-right'));
        b.addEventListener('click', async () => {
          if (busy) return; setBusy(true); b.disabled = true; say('error', '');
          try {
            const r = await post('/_h/apis/account-switcher/v1/switch', {switched_to_user_id:String(id), encrypted_users_data_blob:''});
            if (r.errors?.length) { b.remove(); if (!list.children.length) $('accounts').hidden = true; say('error', 'Your session for ' + u.name + ' has ended. Log in again.', 'triangle-exclamation'); return; }
            location.assign(returnPath());
          } catch (error) { say('error', error.message, 'triangle-exclamation'); }
          finally { setBusy(false); b.disabled = false; }
        });
        list.append(b);
      }
      $('accounts').hidden = !list.children.length;
    } catch {}
  })();
  mode();
  if (config.challengeRequired) {
    if (!config.siteKey) say('error', 'Verification is unavailable. Please try again later.', 'triangle-exclamation');
    else {
      window.onAuthChallengeReady = () => {
        widget = window.turnstile.render('#challenge', {sitekey:config.siteKey, theme:'dark',
          callback:value => { token = value; }, 'expired-callback':() => { token = ''; },
          'error-callback':() => { token = ''; say('error', 'Verification failed to load. Please reload and try again.', 'triangle-exclamation'); }});
      };
      const script = document.createElement('script');
      script.src = 'https://challenges.cloudflare.com/turnstile/v0/api.js?onload=onAuthChallengeReady&render=explicit';
      script.async = true;
      script.onerror = () => { say('error', 'Verification failed to load. Please reload and try again.', 'triangle-exclamation'); };
      document.head.appendChild(script);
    }
  }
})();
</script>
</body>
</html>
""";
}
