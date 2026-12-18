// Records the Creator Hub's Studio setup page signed out, as a Windows browser (so the Studio dialog appears), for
// build_setup_page.py: the rendered page, every CSS rule it had, and the dialog's two states. Downloads are blocked.
// usage: node capture_setup_page.js [out dir]   (default reference/captures/studio-setup/)
const { chromium } = require('playwright'); const fs = require('fs');
const D = process.argv[2] || require('path').resolve(__dirname, '../../reference/captures/studio-setup') + '/';
(async () => { const b = await chromium.launch(); const ctx = await b.newContext({ viewport: { width: 1440, height: 900 },
  userAgent: 'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36' });
  await ctx.addInitScript(() => { Object.defineProperty(Navigator.prototype, 'platform', { get: () => 'Win32' }); Object.defineProperty(Navigator.prototype, 'userAgentData', { get: () => ({ platform: 'Windows', mobile: false, brands: [], getHighEntropyValues: async () => ({ platform: 'Windows', platformVersion: '15.0.0' }) }) }); });
  await ctx.route(/ingest\.sentry|google|setup\.rbxcdn|download\/studio/, r => r.abort());
  const p = await ctx.newPage();
  await p.goto('https://create.roblox.com/docs/studio/setup', { waitUntil: 'networkidle', timeout: 60000 }); await p.waitForTimeout(2000);
  const css = () => p.evaluate(() => [...document.styleSheets].map(s => { try { return [...s.cssRules].map(r => r.cssText).join('\n'); } catch { return '/* cross-origin ' + s.href + ' */'; } }).join('\n'));
  const page = { html: await p.evaluate(() => document.documentElement.outerHTML), css: await css() };
  await p.getByRole('button', { name: 'Download Studio' }).first().click(); await p.waitForTimeout(700);
  const dialogRoot = () => p.evaluate(() => { const d = document.querySelector('[role=dialog]'); let n = d; while (n.parentElement && n.parentElement !== document.body) n = n.parentElement; return n.outerHTML; });
  page.checking = await dialogRoot();
  await p.waitForSelector('[role=dialog] button:has-text("Download Studio")', { timeout: 30000 }); await p.waitForTimeout(800);
  page.ready = await dialogRoot(); page.css2 = await css();
  page.assets = await p.evaluate(() => [...new Set([...document.querySelectorAll('img,source,link[rel~=icon]')].map(e => e.src || e.srcset || e.href))]);
  // Stylesheets from another origin can't be read through the CSSOM: fetch them so the builder can put them in place.
  page.external = {};
  for (const href of new Set((page.css2.match(/\/\* cross-origin (\S+) \*\//g) || []).map(m => m.split(' ')[2])))
    page.external[href] = await (await fetch(href)).text();
  require('fs').mkdirSync(D, { recursive: true }); fs.writeFileSync(D + 'capture.json', JSON.stringify(page));
  console.log(page.html.length, page.css.length, page.css2.length, page.checking.length, page.ready.length); console.log(page.assets.join('\n'));
  await b.close(); })();
