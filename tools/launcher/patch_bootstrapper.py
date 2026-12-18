#!/usr/bin/env python3
"""Turns Roblox's real 742 bootstrapper (version-cec3ad5889b447cf-RobloxPlayerInstaller.exe, from setup.rbxcdn.com)
into the Ryzon one by same-length, in-place string patches. Nothing is inserted or removed, so every offset in the
binary stays valid. Roblox's binary is never stored in this repo: build-launcher.ps1 downloads it and runs this.

usage: patch_bootstrapper.py <in.exe> <out.exe> [--domain ryzonx.xyz] [--setup-host setup.ryzonx.xyz] [--no-branding]
The setup host replaces setup.rbxcdn.com and must also be exactly 16 characters (e.g. setup1.ryzon.wtf for the live setup service).
The domain must be exactly as long as "roblox.com" (10): the engine patch (RyzonxPlayerBeta shim) replaces it in place too.
"""
import hashlib, re, struct, sys

EXPECT_SHA256 = 'bbdac8da525c3e266a3ef84c77f15bc84b1df2cce40aa27b99a50d9df37ca401'
EXPECT_SIZE = 13575632

def sub(data, old, new, name, minimum, region=None, report=None):
    assert len(old) == len(new), f"{name}: length {len(old)} != {len(new)}"
    lo, hi = region or (0, len(data))
    n = 0
    i = data.find(old, lo, hi)
    while i != -1:
        data[i:i + len(old)] = new
        n += 1
        i = data.find(old, i + len(old), hi)
    if report is not None: report.append((name, n))
    if n < minimum: raise SystemExit(f"patch '{name}' matched {n} time(s), expected at least {minimum}: wrong bootstrapper build?")
    return n


BRAND_DIR = None                                                              

def brand_images(data, report):
    """Replaces the installer's embedded PNGs (spinning logo frames, ROBLOX wordmark, "ROBLOX IS SUCCESSFULLY INSTALLED!"
    banner, app icons) with Ryzon art of the same pixel size. The resource directory is untouched, so each new PNG must not
    be longer than the old one; it is padded to the exact length with a private ancillary chunk."""
    import io, pathlib, zlib
    from PIL import Image, ImageDraw, ImageFont
    brand = pathlib.Path(__file__).resolve().parent.parent.parent / 'server' / 'src' / 'Rbx.Api' / 'Site' / 'brand'
    def fit(im, w, h):
        im = im.convert('RGBA'); im.thumbnail((w, h), Image.LANCZOS)
        out = Image.new('RGBA', (w, h), (0, 0, 0, 0)); out.paste(im, ((w - im.width) // 2, (h - im.height) // 2), im); return out
    def banner(w, h):
        im = Image.new('RGBA', (w, h), (255, 255, 255, 255)); dr = ImageDraw.Draw(im)
        try:
            big = ImageFont.truetype('/usr/share/fonts/truetype/liberation/LiberationSans-Regular.ttf', 22)
            small = ImageFont.truetype('/usr/share/fonts/truetype/liberation/LiberationSans-Regular.ttf', 15)
        except OSError: big = small = ImageFont.load_default()
        for text, font, y in (('RYZON IS SUCCESSFULLY INSTALLED!', big, 2), ("Click the 'Play' button on any game to join the action!", small, 29)):
            dr.text(((w - dr.textlength(text, font=font)) / 2, y), text, fill=(20, 20, 24, 255), font=font)
        return im
    mark, icon, word = Image.open(brand / 'mark.png'), Image.open(brand / 'icon.png'), Image.open(brand / 'wordmark.png')
    art = {(254, 254): lambda w, h: fit(mark, w, h), (103, 32): lambda w, h: fit(word, w, h), (450, 48): None,
           (16, 16): lambda w, h: fit(icon, w, h), (32, 32): lambda w, h: fit(icon, w, h), (48, 48): lambda w, h: fit(icon, w, h), (256, 256): lambda w, h: fit(icon, w, h)}
    pos, done, banners = 0, 0, 0
    while True:
        i = data.find(b'\x89PNG\r\n\x1a\n', pos)
        if i < 0: break
        j = i + 8
        while True:
            ln, = struct.unpack('>I', data[j:j + 4]); t = bytes(data[j + 4:j + 8]); j += 12 + ln
            if t == b'IEND': break
        w, h = struct.unpack('>II', data[i + 16:i + 24]); size = j - i; pos = j
        maker = art.get((w, h))
        if (w, h) == (450, 48):                                                                                                      
            banners += 1
            maker = banner if banners == 2 else None
        if maker is None: continue
        im = maker(w, h)
        blob = None
        for colors in (None, 128, 64, 32, 16, 8):
            buf = io.BytesIO()
            (im if colors is None else im.quantize(colors, method=Image.FASTOCTREE)).save(buf, 'PNG', optimize=True)
            b = buf.getvalue()
            if len(b) == size or len(b) <= size - 12: blob = b; break
        if blob is None: report.append((f'png {w}x{h} at {i}: too large to fit ({len(b)} > {size})', 0)); continue
        if len(blob) < size:                                                                              
            pad = size - len(blob) - 12
            chunk = struct.pack('>I', pad) + b'prVt' + bytes(pad) + struct.pack('>I', zlib.crc32(b'prVt' + bytes(pad)))
            blob = blob[:-12] + chunk + blob[-12:]
        assert len(blob) == size
        data[i:i + size] = blob; done += 1
    report.append(('embedded images', done))

def wide(s): return s.encode('utf-16le')

def main(argv):
    if len(argv) < 3: raise SystemExit(__doc__)
    src, dst = argv[1], argv[2]
    domain = argv[argv.index('--domain') + 1] if '--domain' in argv else 'ryzonx.xyz'
    if len(domain) != len('roblox.com'): raise SystemExit(f"domain must be {len('roblox.com')} characters, got {len(domain)}: {domain!r}")
    setup = argv[argv.index('--setup-host') + 1] if '--setup-host' in argv else 'setup.' + domain
    if len(setup) != len('setup.rbxcdn.com'): raise SystemExit(f"setup host must be {len('setup.rbxcdn.com')} characters, got {len(setup)}: {setup!r}")
    data = bytearray(open(src, 'rb').read())
    if len(data) != EXPECT_SIZE: raise SystemExit(f"unexpected size {len(data)} (want {EXPECT_SIZE}): this is not the 742 bootstrapper")
    if hashlib.sha256(data).hexdigest() != EXPECT_SHA256: raise SystemExit('bootstrapper does not match the pinned official 742 package')
    rep = []
                                                      
    sub(data, b'setup.rbxcdn.com', setup.encode(), 'setup host', 1, report=rep)                                    
    sub(data, b'roblox.com', domain.encode(), 'roblox.com (ascii)', 5, report=rep)                                                
    sub(data, wide('roblox.com'), wide(domain), 'roblox.com (wide)', 3, report=rep)
                                                                                                                                 
    sub(data, b'roblox-player', b'ryzonx-player', 'player protocol', 1, report=rep)
    sub(data, wide('SOFTWARE\\ROBLOX Corporation'), wide('SOFTWARE\\RYZONX Corporation'), 'registry root', 4, report=rep)
    sub(data, wide('Roblox Corporation'), wide('Ryzonx Corporation'), 'publisher', 1, report=rep)
    sub(data, wide('URL: Roblox Protocol'), wide('URL: Ryzonx Protocol'), 'protocol title', 1, report=rep)
    sub(data, wide('RobloxPlayerInstaller'), wide('RyzonxPlayerInstaller'), 'installer name', 2, report=rep)
    sub(data, b'RobloxPlayerInstaller', b'RyzonxPlayerInstaller', 'installer name (ascii)', 0, report=rep)
    sub(data, wide('RobloxPlayerLauncher.exe'), wide('RyzonxPlayerLauncher.exe'), 'launcher name', 1, report=rep)
                                                                                                                                
    sub(data, wide('RobloxPlayerBeta.exe'), wide('RyzonxPlayerBeta.exe'), 'engine name', 1, report=rep)
    # 742 discovers the installed player using this wildcard before using the
    # fallback filename above. Keep discovery on the Ryzon GUI entry point.
    sub(data, wide('Roblox*.exe'), wide('Ryzonx*.exe'), 'player discovery pattern', 1, report=rep)
    sub(data, wide('{}\\Temp\\Roblox\\{}_{}'), wide('{}\\Temp\\Ryzonx\\{}_{}'), 'temp dir', 0, report=rep)
                                                                                                        
    if '--no-branding' not in argv:
        res = (data.find(wide('setup.' + domain)) - 4096, len(data))
        if res[0] < 0: raise SystemExit('setup host text not found in the resource block')
        for old, new in (('Roblox', 'Ryzon '), ('ROBLOX', 'RYZON '), ('roblox', 'ryzon ')):
            sub(data, wide(old), wide(new), f'ui {old}', 0, region=res, report=rep)
                                                                                                                                                                                
        if '--no-images' not in argv: brand_images(data, rep)
                                                                                                              
    pe = struct.unpack_from('<I', data, 0x3C)[0]
    opt = pe + 24
    magic = struct.unpack_from('<H', data, opt)[0]
    dd = opt + (96 if magic == 0x10B else 112)
    cert_off, cert_len = struct.unpack_from('<II', data, dd + 4 * 8)
    if cert_off and cert_off + cert_len == len(data): del data[cert_off:]
    struct.pack_into('<II', data, dd + 4 * 8, 0, 0)
    struct.pack_into('<I', data, opt + 64, 0)            
    open(dst, 'wb').write(data)
    for name, n in rep: print(f'{n:4d}  {name}')
    print('wrote', dst, len(data), 'bytes, sha256', hashlib.sha256(data).hexdigest())

if __name__ == '__main__':
    main(sys.argv)
