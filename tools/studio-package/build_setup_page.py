#!/usr/bin/env python3
"""Builds the Download Studio page (create host /docs/studio/setup) from the Creator Hub's own page.

usage: build_setup_page.py [capture.json] [out dir]
  capture.json  from capture_setup_page.js (default reference/captures/studio-setup/capture.json): the rendered page,
                every CSS rule it had at runtime, and the two states of its Studio dialog
  out dir       default server/src/Rbx.Api/Site/studio-download

The markup, classes and styles are Roblox's, unchanged; only the content is rebranded: Roblox becomes Ryzon, the Studio
logo is the Ryzon mark, nothing links to roblox.com (links to pages Ryzon doesn't have are left without a target), Mac
lines are gone (there is no Mac build), and scripts are replaced by setup.js. Needs bs4, lxml and Pillow.
"""
import json, pathlib, re, sys
from bs4 import BeautifulSoup, NavigableString, Comment

REPO = pathlib.Path(__file__).resolve().parents[2]
CAP = pathlib.Path(sys.argv[1]) if len(sys.argv) > 1 else REPO / 'reference' / 'captures' / 'studio-setup' / 'capture.json'
OUT = pathlib.Path(sys.argv[2]) if len(sys.argv) > 2 else REPO / 'server' / 'src' / 'Rbx.Api' / 'Site' / 'studio-download'
MARK = '/_h/create-brand/system-mark-white.png'
SELF = '/docs/studio/setup'


def rebrand(text):
    text = text.replace('RobloxStudio.exe', 'RyzonStudio.exe').replace('roblox.com', 'ryzon.wtf')
    text = re.sub(r'\bRoblox\b', 'Ryzon', text)
    return text.replace('available on Windows and Mac', 'available on Windows')


def clean(soup):
    for t in soup.find_all(['script', 'noscript', 'next-route-announcer', 'iframe']): t.decompose()
    for t in soup.find_all(string=lambda s: isinstance(s, Comment)): t.extract()
    for t in soup.find_all(attrs={'data-llm-content-discovery': True}): t.decompose()
    for t in soup.find_all('link'):
        if t.get('rel') and t['rel'][0] in ('stylesheet', 'preload', 'prefetch', 'modulepreload', 'preconnect', 'dns-prefetch', 'icon', 'alternate', 'canonical', 'manifest'):
            t.decompose()
    for t in soup.find_all('style'): t.decompose()  # every rule is in setup.css
    for t in soup.find_all('meta'):
        if t.get('property') or t.get('name') not in ('viewport',) and not t.get('charset'): t.decompose()


def links(soup):
    for a in soup.find_all('a'):
        h = a.get('href', '')
        text = a.get_text(' ', strip=True)
        if h.startswith('#'): continue
        if h in ('https://create.roblox.com/', 'https://create.roblox.com') : a['href'] = '/'
        elif h == '/docs' or h.rstrip('/').endswith('/docs/studio/setup') or h.endswith('/docs/en-us/studio/setup'): a['href'] = SELF
        elif h in ('https://roblox.com/', 'https://www.roblox.com/'): a['href'] = '/'; a['data-main'] = '/home'
        elif re.match(r'https://www\.roblox\.com/info/(terms|privacy|accessibility|help)$', h): a['href'] = '/'; a['data-main'] = h[len('https://www.roblox.com'):]
        elif h == 'https://www.roblox.com/' and text == 'roblox.com': a['href'] = '/'; a['data-main'] = '/'; a['data-main-host'] = ''
        elif h == '' and text == 'Download Studio': a['href'] = SELF; a['data-studio-download'] = ''
        else: del a['href']
    # Sign in goes to the site's sign-in page.
    for b in soup.find_all(['a', 'button']):
        if b.get_text(strip=True) == 'Sign in': b['data-sign-in'] = ''
    # Roblox's social links have no Ryzon counterpart.
    for a in soup.find_all('a', attrs={'href': False}):
        if a.find('svg') and not a.get_text(strip=True) and a.parent and len(a.parent.find_all('a')) >= 4: a.decompose()


def logos(soup):
    for img in soup.find_all('img'):
        src = img.get('src', '')
        if 'StudioLogo' in src: img['src'] = MARK; img['alt'] = 'Ryzon Studio Logo'
        elif 'Toolbar-Update-Available' in src: img['src'] = '/_h/studio-download/toolbar-update.png'
        img.attrs.pop('srcset', None)
    for src in soup.find_all('source'): src.decompose()
    # The Roblox tilted-square logo drawn inline (rail header, Roblox.com rail item) becomes the Ryzon mark.
    for svg in soup.find_all('svg'):
        p = svg.find('path')
        # The tilted-square Roblox logo and the Studio logo (rail header, Roblox.com and Studio rail items).
        if p and p.get('d', '').startswith(('M3.38116 0L0 12.6188', 'M6.78817 0.975342')):
            img = soup.new_tag('img', alt='', src=MARK, style='width: 24px; height: 24px; display: block;')
            svg.replace_with(img)


def no_mac(soup):
    for li in soup.find_all('li'):
        if not li.find('li') and 'Studio.dmg' in li.get_text(): li.decompose()
    for t in soup.find_all(string=re.compile(r'macOS')):
        parent = t.parent
        t.replace_with('')
        prev = parent.find_previous_sibling() if parent else None
    for br in soup.find_all('br'):
        nxt = br.next_sibling
        if nxt is None or (isinstance(nxt, NavigableString) and not nxt.strip() and nxt.next_sibling is None): br.decompose()


def text(soup):
    for t in soup.find_all(string=True):
        if t.parent and t.parent.name in ('style', 'script'): continue
        new = rebrand(str(t))
        if new != t: t.replace_with(new)
    for tag in soup.find_all(True):
        for k in ('alt', 'title', 'aria-label', 'content'):
            if isinstance(tag.get(k), str): tag[k] = rebrand(tag[k])


def css(rules, external):
    rules = re.sub(r'/\* cross-origin (\S+) \*/', lambda m: external.get(m.group(1), ''), rules)
    rules = re.sub(r'@font-face\s*\{[^}]*KaTeX[^}]*\}', '', rules)  # math fonts; the page has no math
    # The Builder faces the docs bundle ships itself are the ones /brand/fonts serves.
    rules = re.sub(r'url\(https://assets\.create\.roblox\.com/[^)]*/media/(Builder(?:Sans|Extended|Mono)-[A-Za-z]+)\.[0-9a-f]+\.woff2\)',
                   r'url("/brand/fonts/\1.woff2")', rules)
    rules = re.sub(r',\s*url\(https://assets\.create\.roblox\.com/[^)]*\.(?:woff|ttf)\)\s*format\("(?:woff|truetype)"\)', '', rules)
    rules = re.sub(r'url\("?https://cdn\.foundation\.roblox\.com/current/fonts/builder-[a-z]+/(Builder[A-Za-z]+-[A-Za-z]+)\.woff2"?\)',
                   r'url("/brand/fonts/\1.woff2")', rules)
    rules = re.sub(r',\s*url\("?https://cdn\.foundation\.roblox\.com/current/fonts/[^)]*\.woff"?\)\s*format\("woff"\)', '', rules)
    rules = re.sub(r'url\("?https://cdn\.foundation\.roblox\.com/current/fonts/[^)]*\.woff"?\)\s*format\("woff"\)\s*,?', '', rules)
    left = set(re.findall(r'https?://[a-z0-9.-]*roblox[a-z0-9.-]*', rules))
    if left: raise SystemExit(f'stylesheet still references {sorted(left)}')
    return rules


def dialog(html):
    d = BeautifulSoup(html, 'lxml').body.contents[0]
    logos(d); text(d)
    for b in d.find_all('button'):
        if b.get('aria-label') == 'close': b['data-studio-close'] = ''
        elif 'Download Studio' in b.get_text(): b['data-studio-get'] = ''
    return str(d)


def toolbar(src, dst):
    """Roblox's toolbar screenshot with the Studio logo on its Update button replaced by the Ryzon mark."""
    from PIL import Image, ImageDraw
    im = Image.open(src).convert('RGBA')
    mark = Image.open(REPO / 'server' / 'src' / 'Rbx.Api' / 'Site' / 'brand' / 'system-mark-white.png').convert('RGBA').resize((30, 30), Image.LANCZOS)
    ImageDraw.Draw(im).rectangle((848, 20, 884, 54), fill=im.getpixel((900, 22)))
    im.alpha_composite(mark, (851, 22))
    im.save(dst, optimize=True)


def main():
    cap = json.loads(CAP.read_text())
    soup = BeautifulSoup(cap['html'], 'lxml')
    clean(soup); links(soup); logos(soup); no_mac(soup); text(soup)
    soup.html['lang'] = 'en-US'
    soup.title.string = 'Ryzon Studio setup | Documentation - Ryzon Creator Hub'
    soup.head.append(BeautifulSoup('<link rel="icon" href="/brand/favicon.png"><link rel="stylesheet" href="/_h/studio-download/setup.css">', 'lxml').head)
    tpl = soup.new_tag('template', id='studio-dialog-checking'); tpl.append(BeautifulSoup(dialog(cap['checking']), 'html.parser'))
    soup.body.append(tpl)
    tpl = soup.new_tag('template', id='studio-dialog-download'); tpl.append(BeautifulSoup(dialog(cap['ready']), 'html.parser'))
    soup.body.append(tpl)
    soup.body.append(soup.new_tag('script', src='/_h/studio-download/setup.js'))
    html = '<!DOCTYPE html>' + str(soup)
    left = re.findall(r'https?://[a-z0-9.-]*roblox[a-z0-9.-]*[^"\s<]*', html)
    if left: raise SystemExit(f'page still links to {left[:5]}')
    OUT.mkdir(parents=True, exist_ok=True)
    (OUT / 'setup.html').write_text(html)
    (OUT / 'setup.css').write_text(css(cap['css2'], cap.get('external', {})))
    if (CAP.parent / 'toolbar.png').exists(): toolbar(CAP.parent / 'toolbar.png', OUT / 'toolbar-update.png')
    print('wrote', OUT, len(html), 'bytes of html')


if __name__ == '__main__':
    main()
