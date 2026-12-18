using System.Text.Json;
using Microsoft.AspNetCore.Mvc;

namespace Rbx.Api.Site;

// This page returns a real configured human-verification token to the desktop
// webview. It does not authenticate an account or treat a DOM event as proof.
[ApiController]
public sealed class DesktopLoginChallengeController(IConfiguration config) : ControllerBase
{
    [HttpGet("/captcha/app/login")]
    public IActionResult LoginChallenge()
    {
        Response.Headers.CacheControl = "no-store";
        Response.Headers["Referrer-Policy"] = "no-referrer";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        var settings = JsonSerializer.Serialize(new {
            siteKey = config["Turnstile:SiteKey"] ?? "",
            configured = !string.IsNullOrWhiteSpace(config["Turnstile:Secret"])
                && !string.IsNullOrWhiteSpace(config["Turnstile:SiteKey"])
        });
        return Content(Page.Replace("__CONFIG__", settings), "text/html; charset=utf-8");
    }

    const string Page = """
<!doctype html>
<html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
<title>Verification - Ryzon</title>
<link rel="stylesheet" href="/brand/desktop-captcha.css">
<style>
html,body{width:100%;height:100%;margin:0;background:#fff;color:#393b3d;font:16px/1.5 "Builder Sans",Arial,sans-serif}
.app-captcha-container{width:400px;max-width:calc(100% - 24px)}
.app-captcha-container .modal-body{padding:12px 32px 24px;text-align:center;position:relative}
.ryzon-wordmark{display:block;width:104px;height:auto;margin:12px auto 24px}
h1{font-size:20px;line-height:28px;margin:0 0 20px;font-weight:700}
.app-captcha-container .close{position:absolute;right:12px;top:8px;border:0;background:transparent;color:#606162;font-size:28px;line-height:28px;cursor:pointer}
#challenge{width:300px;max-width:100%;min-height:65px;margin:auto}
#status{font-size:13px;line-height:20px;color:#606162;margin:16px 0 0}
</style>
</head><body><main class="app-captcha-container"><div class="modal-dialog"><section class="modal-content" role="dialog" aria-labelledby="verification-title"><div class="modal-body">
<button type="button" class="close" id="close-challenge" aria-label="Close verification">&#215;</button>
<img class="ryzon-wordmark" src="/brand/wordmark.png" alt="Ryzon">
<h1 id="verification-title">Verification</h1>
<div id="challenge" class="captchav2-funcaptcha-modal-body"></div><p id="status" role="status">Loading verification...</p>
<input type="hidden" id="captcha-event-shown"><input type="hidden" id="captcha-event-token"><input type="hidden" id="captcha-event-provider">
</div></section></div></main><script>
(() => {
  'use strict';
  const config = __CONFIG__;
  const status = document.getElementById('status');
  document.getElementById('close-challenge').addEventListener('click', () => window.close());
  function signal(id, value) {
    const element = document.getElementById(id);
    element.value = value;
    element.dispatchEvent(new Event('change', {bubbles: false}));
  }
  function clearToken(message) {
    document.getElementById('captcha-event-token').value = '';
    status.textContent = message;
  }
  window.ryzonVerificationReady = () => {
    window.turnstile.render('#challenge', {
      sitekey: config.siteKey,
      action: 'desktop-login',
      callback: token => {
        if (typeof token !== 'string' || !token) return;
        // LoginRequest.CaptchaToken is verified server-side using Turnstile.
        // Never label a Turnstile token as another provider's token.
        const data = {captchaId: '', captchaToken: token, captchaProvider: 'PROVIDER_TURNSTILE'};
        signal('captcha-event-provider', data.captchaProvider);
        signal('captcha-event-token', JSON.stringify(data));
        const hybrid = window.Roblox && window.Roblox.Hybrid;
        if (hybrid && hybrid.Navigation && typeof hybrid.Navigation.navigateToFeature === 'function') {
          hybrid.Navigation.navigateToFeature({feature: 'CaptchaSuccess', captchaData: data});
        }
        status.textContent = 'Verification complete. Return to the Ryzon app.';
      },
      'expired-callback': () => clearToken('Verification expired. Please try again.'),
      'error-callback': () => clearToken('Verification could not load. Please try again.')
    });
    signal('captcha-event-shown', 'CaptchaShown');
    status.textContent = 'Complete the verification above.';
  };
  if (!config.configured) {
    status.textContent = 'Login verification is unavailable. Please contact the Ryzon site administrator.';
    return;
  }
  const script = document.createElement('script');
  script.src = 'https://challenges.cloudflare.com/turnstile/v0/api.js?onload=ryzonVerificationReady&render=explicit';
  script.async = true;
  script.onerror = () => clearToken('Verification could not load. Please try again.');
  document.head.appendChild(script);
})();
</script></body></html>
""";
}
