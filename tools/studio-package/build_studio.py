#!/usr/bin/env python3
"""Builds the Ryzon Studio deployment from Roblox's own pinned 0.742 Studio (version-9b554450a0fc4e65), the way Roblox
ships Studio: the same 34 packages and rbxPkgManifest.txt, published under a new version hash, plus the Studio installer
(RobloxStudioInstaller.exe), which reads clientsettingscdn /v2/client-version/WindowsStudio64 and downloads the packages
from the setup host.

usage: build_studio.py <deploy root> [--cache DIR] [--domain ryzonx.xyz] [--setup-host setup.ryzonx.xyz]

Roblox's files are downloaded from setup.rbxcdn.com (anonymous, checked against the pinned hashes) into the cache and are
never stored in this repository. Only three files change, all by same-length, in-place string patches so every offset in
the binaries stays valid:
  RobloxStudioBeta.exe (in RobloxStudio.zip)  hosts, the ryzonx-studio protocols, registry root, product name, icons
  OAuth2Config.json (ApplicationConfig.zip)   the sign-in metadata URL
  RobloxStudioInstaller.exe                   setup host, hosts, protocols, install folder, registry, file types, wording
Writes <root>/<hash>/version-<hash>-<package> for every package, the manifest and the installer, then <root>/studio.json
({version, clientVersionUpload, bootstrapperVersion}), which the API serves as the WindowsStudio64 client version.
Built-in plugins carry Roblox's embedded signatures and are shipped unchanged.
"""
import hashlib, io, json, os, pathlib, re, shutil, struct, sys, urllib.request, zipfile

PIN = 'version-9b554450a0fc4e65'
VERSION = '0.742.0.7421053'
INSTALLER_SHA256 = 'cb66149bcba139135afa26de2404bb5867eaa509a48ae1e0abe74a88a1b185ad'
STUDIO_SHA256 = '0dbf33f09b53ed29dc39d8fe95d32dfbb7be3c05e7446168a8a9f2fbd17907e5'
RECIPE = 'ryzon-studio-3'  # bump when a patch changes, so the build gets a new version hash
SOURCE = 'https://setup.rbxcdn.com/'
BRAND = pathlib.Path(__file__).resolve().parents[2] / 'server' / 'src' / 'Rbx.Api' / 'Site' / 'brand'


def wide(s): return s.encode('utf-16le')


def sub(data, old, new, name, minimum, report, region=None):
    assert len(old) == len(new), f'{name}: {len(old)} != {len(new)}'
    lo, hi = region or (0, len(data))
    n, i = 0, data.find(old, lo, hi)
    while i != -1:
        data[i:i + len(old)] = new; n += 1
        i = data.find(old, i + len(old), hi)
    report.append((name, n))
    if n < minimum: raise SystemExit(f"patch '{name}' matched {n} time(s), expected at least {minimum}: wrong build?")


def strip_signature(data):
    """Drops the Authenticode signature (it no longer matches) and the PE checksum."""
    pe = struct.unpack_from('<I', data, 0x3C)[0]; opt = pe + 24
    dd = opt + (96 if struct.unpack_from('<H', data, opt)[0] == 0x10B else 112)
    off, size = struct.unpack_from('<II', data, dd + 32)
    if off and off + size == len(data): del data[off:]
    struct.pack_into('<II', data, dd + 32, 0, 0)
    struct.pack_into('<I', data, opt + 64, 0)


def pe_icons(data):
    """Yields (offset, size) of every RT_ICON image in the resource section."""
    pe = struct.unpack_from('<I', data, 0x3C)[0]; opt = pe + 24
    nsec = struct.unpack_from('<H', data, pe + 6)[0]; optsize = struct.unpack_from('<H', data, pe + 20)[0]
    dd = opt + (96 if struct.unpack_from('<H', data, opt)[0] == 0x10B else 112)
    rva = struct.unpack_from('<I', data, dd + 16)[0]
    secs = [struct.unpack_from('<8sIIII', data, pe + 24 + optsize + 40 * k) for k in range(nsec)]
    def off(r):
        for _, vsize, va, rawsize, raw in secs:
            if va <= r < va + max(vsize, rawsize): return raw + r - va
        raise ValueError(r)
    base = off(rva)
    def entries(d):
        named, ids = struct.unpack_from('<HH', data, d + 12)
        for k in range(named + ids):
            yield struct.unpack_from('<II', data, d + 16 + 8 * k)
    for name, ptr in entries(base):
        if name != 3 or not ptr & 0x80000000: continue
        for _, p2 in entries(base + (ptr & 0x7FFFFFFF)):
            for _, p3 in entries(base + (p2 & 0x7FFFFFFF)):
                drva, dsize = struct.unpack_from('<II', data, base + p3)
                yield off(drva), dsize


def png_exact(im, size):
    """Encodes im as a PNG of exactly `size` bytes (padded with a private chunk), or None."""
    import zlib
    from PIL import Image
    for colors in (None, 256, 128, 64, 32):
        buf = io.BytesIO()
        (im if colors is None else im.quantize(colors, method=Image.FASTOCTREE)).save(buf, 'PNG', optimize=True)
        b = buf.getvalue()
        if len(b) == size: return b
        if len(b) <= size - 12:
            pad = size - len(b) - 12
            return b[:-12] + struct.pack('>I', pad) + b'prVt' + bytes(pad) + struct.pack('>I', zlib.crc32(b'prVt' + bytes(pad))) + b[-12:]
    return None


def brand_icons(data, report):
    """Puts the Ryzon app icon into the executable's icons (PNG and 32-bit images; others keep their art)."""
    from PIL import Image
    icon = Image.open(BRAND / 'app-icon.png').convert('RGBA')
    done = 0
    for o, size in pe_icons(data):
        blob = bytes(data[o:o + size])
        if blob[:8] == b'\x89PNG\r\n\x1a\n':
            w, h = struct.unpack('>II', blob[16:24])
            new = png_exact(icon.resize((w, h), Image.LANCZOS), size)
        else:
            hsize, w, h2, _, bpp = struct.unpack_from('<IiiHH', blob, 0); h = h2 // 2
            if hsize != 40 or bpp != 32: continue
            px = icon.resize((w, h), Image.LANCZOS).transpose(Image.FLIP_TOP_BOTTOM).tobytes('raw', 'BGRA')
            mask = bytes(((w + 31) // 32 * 4) * h)
            new = blob[:40] + px + mask
            if len(new) != size: continue
        if new: data[o:o + size] = new; done += 1
    report.append(('icons', done))


def brand_installer_images(data, report):
    """Replaces the installer's pictures (icons, spinning logo, wordmarks, the 'successfully installed' banners) with
    Ryzon art of the same pixel size; each new PNG is padded to the old one's exact length."""
    from PIL import Image, ImageDraw, ImageFont
    def font(size):
        for f in ('/usr/share/fonts/truetype/liberation/LiberationSans-Regular.ttf', '/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf'):
            try: return ImageFont.truetype(f, size)
            except OSError: pass
        return ImageFont.load_default()
    def fit(im, w, h):
        im = im.convert('RGBA'); im.thumbnail((w, h), Image.LANCZOS)
        out = Image.new('RGBA', (w, h), (0, 0, 0, 0)); out.paste(im, ((w - im.width) // 2, (h - im.height) // 2), im); return out
    def banner(w, h, title, line):
        im = Image.new('RGBA', (w, h), (255, 255, 255, 255)); dr = ImageDraw.Draw(im)
        for text, size, y in ((title, 20, 2), (line, 14, 28)):
            f = font(size)
            while dr.textlength(text, font=f) > w - 8 and size > 10: size -= 1; f = font(size)
            dr.text(((w - dr.textlength(text, font=f)) / 2, y), text, fill=(20, 20, 24, 255), font=f)
        return im
    def studio_wordmark(w, h):
        im = Image.new('RGBA', (w, h), (0, 0, 0, 0)); word = Image.open(BRAND / 'wordmark.png').convert('RGBA')
        word.thumbnail((w, h - 10), Image.LANCZOS); im.paste(word, (0, (h - word.height) // 2), word)
        dr = ImageDraw.Draw(im); dr.text((word.width + 6, 4), 'Studio', fill=(255, 255, 255, 255), font=font(21)); return im
    icon, mark, word = (Image.open(BRAND / n) for n in ('app-icon.png', 'mark.png', 'wordmark.png'))
    banners = iter([('RYZON STUDIO IS SUCCESSFULLY INSTALLED!', "Click 'Launch Studio' to start building your game."),
                    ('RYZON IS SUCCESSFULLY INSTALLED!', "Click the 'Play' button on any game to join the action!")])
    pos, done = 0, 0
    while True:
        i = data.find(b'\x89PNG\r\n\x1a\n', pos)
        if i < 0: break
        j = i + 8
        while True:
            ln, = struct.unpack('>I', data[j:j + 4]); t = bytes(data[j + 4:j + 8]); j += 12 + ln
            if t == b'IEND': break
        w, h = struct.unpack('>II', data[i + 16:i + 24]); size = j - i; pos = j
        if (w, h) in ((16, 16), (32, 32), (48, 48), (256, 256)): im = fit(icon, w, h)
        elif (w, h) == (254, 254): im = fit(mark, w, h)
        elif (w, h) == (103, 32): im = fit(word, w, h)
        elif (w, h) == (169, 32): im = studio_wordmark(w, h)
        elif (w, h) == (450, 48): im = banner(w, h, *next(banners))
        else: continue
        blob = png_exact(im, size)
        if blob is None: report.append((f'picture {w}x{h} too large to fit', 0)); continue
        data[i:i + size] = blob; done += 1
    report.append(('pictures', done))


def patch_studio(data, domain, report):
    if hashlib.sha256(data).hexdigest() != STUDIO_SHA256: raise SystemExit('RobloxStudioBeta.exe is not the pinned 0.742 build')
    sub(data, b'roblox.com', domain.encode(), 'hosts', 60, report)
    sub(data, wide('roblox.com'), wide(domain), 'hosts (wide)', 1, report)
    # The browser sign-in comes back on ryzonx-studio-auth:/, and pages open Studio through ryzonx-studio:, which the
    # installer below registers instead of Roblox's protocols, so a real Roblox Studio on the same PC is left alone.
    sub(data, b'roblox-studio', b'ryzonx-studio', 'protocols', 3, report)
    sub(data, wide('SOFTWARE\\ROBLOX Corporation'), wide('SOFTWARE\\RYZONX Corporation'), 'registry root', 1, report)
    # The sign-in redirect scheme (FUN_1473fe370 formats "{}{}:/" from roblox-studio-auth plus FUN_1473fdec0's suffix):
    # the suffix is empty only when the base URL's second host label is "roblox", otherwise "-<label>", so
    # www.ryzonx.xyz asked for ryzonx-studio-auth-ryzonx:/, which nothing registers. Comparing against "ryzonx"
    # gives ryzonx-studio-auth:/, the protocol the installer registers. The string is matched with its neighbours
    # (".", "-", "-qq", "{}{}:/") because "roblox" alone is everywhere.
    sub(data, b'.\x00\x00\x00-\x00\x00\x00roblox\x00\x00-qq\x00{}{}:/', b'.\x00\x00\x00-\x00\x00\x00ryzonx\x00\x00-qq\x00{}{}:/',
        'sign-in scheme environment label', 1, report)
    # rbxthumb:// results (the ribbon's headshot, ImageLabels with rbxthumb) are kept only when the image host is one of
    # Studio's trusted image hosts: Roblox's CDN hosts or the one std::string initialised from "img.youtube.com" (RVA
    # 0xc76b740, length 15 in .data); any other host becomes an empty URL ("HttpError: InvalidUrl"). Make that one host
    # imgs.<domain>, which the site gives Studio for thumbnails (PlatformController.ImageHost, thumbfix image_host).
    sub(data, b'img.youtube.com\x00', ('imgs.' + domain).encode() + b'\x00', 'trusted image host', 1, report)
    # The product name. A trailing space is dropped by Windows in paths and is invisible in titles.
    for old in (b'Roblox Studio\x00', b'Roblox Studio Qt'):
        sub(data, wide(old.decode()), wide(old.decode().replace('Roblox Studio', 'Ryzon Studio ')), 'product name (wide)', 0, report)
    i = data.find(b'\x00Roblox Studio\x00')
    if i >= 0: data[i + 1:i + 14] = b'Ryzon Studio '; report.append(('window title', 1))
    brand_icons(data, report)
    strip_signature(data)


def patch_installer(data, domain, setup, report):
    if hashlib.sha256(data).hexdigest() != INSTALLER_SHA256: raise SystemExit('RobloxStudioInstaller.exe is not the pinned 0.742 installer')
    sub(data, b'setup.rbxcdn.com', setup.encode(), 'setup host', 1, report)
    sub(data, b'roblox.com', domain.encode(), 'hosts', 4, report)
    sub(data, wide('roblox.com'), wide(domain), 'hosts (wide)', 3, report)
    sub(data, b'roblox-studio', b'ryzonx-studio', 'protocols', 2, report)
    sub(data, wide('SOFTWARE\\ROBLOX Corporation'), wide('SOFTWARE\\RYZONX Corporation'), 'registry root', 3, report)
    sub(data, wide('Roblox Corporation'), wide('Ryzonx Corporation'), 'publisher', 1, report)
    sub(data, wide('URL: Roblox Protocol'), wide('URL: Ryzonx Protocol'), 'protocol title', 1, report)
    # Its own install folder (%LOCALAPPDATA%\Ryzonx), temp folder and place file type, so it never touches Roblox's.
    sub(data, wide('\\Roblox\x00'), wide('\\Ryzonx\x00'), 'install folder', 1, report)
    sub(data, wide('{}\\Temp\\Roblox\\{}'), wide('{}\\Temp\\Ryzonx\\{}'), 'temp folder', 1, report)
    sub(data, wide('Roblox.Place'), wide('Ryzonx.Place'), 'place file type', 5, report)
    sub(data, wide('Roblox Place'), wide('Ryzonx Place'), 'place file type name', 1, report)
    sub(data, wide('Roblox Studio\x00'), wide('Ryzon Studio \x00'), 'shortcut name', 1, report)
    # The installer's own windows and messages (the string table at the end of the file).
    res = data.find(wide('setup.' + domain))
    if res < 0: raise SystemExit('installer string table not found')
    for old, new in (('Roblox', 'Ryzon '), ('ROBLOX', 'RYZON '), ('roblox', 'ryzon ')):
        sub(data, wide(old), wide(new), f'wording {old}', 0, report, region=(res - 4096, len(data)))
    brand_installer_images(data, report)
    strip_signature(data)


def fetch(cache, name, md5=None, sha256=None):
    path = cache / f'{PIN}-{name}'
    def ok():
        if not path.exists(): return False
        b = path.read_bytes()
        return (md5 is None or hashlib.md5(b).hexdigest() == md5) and (sha256 is None or hashlib.sha256(b).hexdigest() == sha256)
    if not ok():
        print('download', name, flush=True)
        with urllib.request.urlopen(SOURCE + f'{PIN}-{name}', timeout=120) as r, open(str(path) + '.part', 'wb') as f:
            shutil.copyfileobj(r, f, 1 << 20)
        os.replace(str(path) + '.part', path)
        if not ok(): raise SystemExit(f'{name} does not match the pinned manifest')
    return path


def rezip(src, patch):
    """Writes the zip again with each member passed through patch(name, bytes); names and order are kept."""
    out = io.BytesIO()
    with zipfile.ZipFile(src) as zin, zipfile.ZipFile(out, 'w', zipfile.ZIP_DEFLATED, compresslevel=6) as zout:
        for info in zin.infolist():
            body = zin.read(info)
            new = zipfile.ZipInfo(info.filename, info.date_time)
            new.compress_type = zipfile.ZIP_STORED if info.filename.endswith(('/', '\\')) else zipfile.ZIP_DEFLATED
            new.external_attr = info.external_attr
            zout.writestr(new, patch(info.filename, body))
    return out.getvalue()


def main(argv):
    if len(argv) < 2 or argv[1].startswith('-'): raise SystemExit(__doc__)
    root = pathlib.Path(argv[1])
    arg = lambda k, d: argv[argv.index(k) + 1] if k in argv else d
    domain = arg('--domain', 'ryzonx.xyz'); setup = arg('--setup-host', 'setup.' + domain)
    if len(domain) != 10 or len(setup) != 16: raise SystemExit('the domain must be 10 characters and the setup host 16, like roblox.com and setup.rbxcdn.com')
    cache = pathlib.Path(arg('--cache', root / 'studio-cache')); cache.mkdir(parents=True, exist_ok=True)

    manifest = fetch(cache, 'rbxPkgManifest.txt').read_text().split()
    if manifest[0] != 'v0': raise SystemExit('unknown manifest format')
    packages = [(manifest[i], manifest[i + 1]) for i in range(1, len(manifest), 4)]
    files = {name: fetch(cache, name, md5=md5) for name, md5 in packages}

    report = []
    def studio_member(name, body):
        if name != 'RobloxStudioBeta.exe': return body
        b = bytearray(body); patch_studio(b, domain, report); return bytes(b)
    def config_member(name, body):
        if not name.endswith('OAuth2Config.json'): return body
        return body.replace(b'https://apis.roblox.com/', f'https://apis.{domain}/'.encode())
    patched = {'RobloxStudio.zip': rezip(files['RobloxStudio.zip'], studio_member),
               'ApplicationConfig.zip': rezip(files['ApplicationConfig.zip'], config_member)}
    installer = bytearray(fetch(cache, 'RobloxStudioInstaller.exe', sha256=INSTALLER_SHA256).read_bytes())
    patch_installer(installer, domain, setup, report)

    digest = hashlib.sha256((RECIPE + PIN + domain + setup).encode())
    for name in sorted(patched): digest.update(hashlib.sha256(patched[name]).digest())
    digest.update(hashlib.sha256(installer).digest())
    version = 'version-' + digest.hexdigest()[:16]
    out = root / version[8:]; tmp = root / (version[8:] + '.tmp')
    shutil.rmtree(tmp, ignore_errors=True); tmp.mkdir(parents=True)

    lines = ['v0']
    for name, _ in packages:
        dst = tmp / f'{version}-{name}'
        if name in patched: dst.write_bytes(patched[name])
        else:
            try: os.link(files[name], dst)
            except OSError: shutil.copyfile(files[name], dst)
        body = dst.read_bytes()
        with zipfile.ZipFile(io.BytesIO(body)) as z: unpacked = sum(i.file_size for i in z.infolist())
        lines += [name, hashlib.md5(body).hexdigest(), str(len(body)), str(unpacked)]
    (tmp / f'{version}-rbxPkgManifest.txt').write_text('\r\n'.join(lines) + '\r\n')
    # Studio's bootstrapper is its own package, like Roblox's: RobloxStudioInstaller.exe, listed in
    # rbxInstallerPkgManifest.txt (name, md5, size, size), which the 0.742 installer fetches before installing.
    # Roblox publishes no RobloxStudioLauncherBeta.exe for this version, so neither do we.
    (tmp / f'{version}-RobloxStudioInstaller.exe').write_bytes(installer)
    installer_md5 = hashlib.md5(installer).hexdigest()
    (tmp / f'{version}-rbxInstallerPkgManifest.txt').write_bytes(
        ('\r\n'.join(['v0', 'RobloxStudioInstaller.exe', installer_md5, str(len(installer)), str(len(installer))]) + '\r\n').encode())
    shutil.rmtree(out, ignore_errors=True); os.replace(tmp, out)
    current = {'version': VERSION, 'clientVersionUpload': version, 'bootstrapperVersion': VERSION}
    (root / 'studio.json.tmp').write_text(json.dumps(current)); os.replace(root / 'studio.json.tmp', root / 'studio.json')
    for name, n in report: print(f'{n:5d}  {name}')
    print('published', version, 'to', out)


if __name__ == '__main__':
    main(sys.argv)
