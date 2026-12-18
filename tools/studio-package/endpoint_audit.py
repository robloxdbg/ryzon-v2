"""Lists the web API paths Studio 0.742's built-in plugins call and reports the ones the site has no route for.

Usage: python3 tools/studio-package/endpoint_audit.py [cache-dir]
Downloads BuiltInPlugins.zip and BuiltInStandalonePlugins.zip of the pinned build (version-9b554450a0fc4e65) from
setup.rbxcdn.com into cache-dir (default /tmp/studio-audit; never commit them), decompresses every .rbxm chunk (LZ4 or
zstd; pip install lz4 zstandard), pulls out every "vN/..." path, and matches each against the [Http*] routes under
server/src (ignoring the /_h/<service> prefix). Paths are fragments of the plugins' string constants, so some lines are
partial or carry a stray leading byte; read the list, don't trust it blindly."""
import glob, io, os, re, struct, sys, urllib.request, zipfile
import lz4.block, zstandard

PIN = 'version-9b554450a0fc4e65'
ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), '..', '..'))
cache = sys.argv[1] if len(sys.argv) > 1 else '/tmp/studio-audit'
os.makedirs(cache, exist_ok=True)

def package(name):
    path = os.path.join(cache, name)
    if not os.path.exists(path):
        with urllib.request.urlopen(f'https://setup.rbxcdn.com/{PIN}-{name}', timeout=600) as r, open(path, 'wb') as f: f.write(r.read())
    return path

def chunks(blob):
    dctx = zstandard.ZstdDecompressor(); p = 32
    while p + 16 <= len(blob):
        name = blob[p:p + 4]; clen, ulen = struct.unpack_from('<II', blob, p + 4); p += 16
        data = blob[p:p + (clen or ulen)]; p += clen or ulen
        if clen:
            try: data = dctx.decompress(data, max_output_size=ulen) if data[:4] == b'\x28\xb5\x2f\xfd' else lz4.block.decompress(data, uncompressed_size=ulen)
            except Exception: continue
        if name == b'PROP': yield data
        if name == b'END\x00': break

paths = {}
for pkg in ('BuiltInPlugins.zip', 'BuiltInStandalonePlugins.zip'):
    z = zipfile.ZipFile(package(pkg))
    for info in z.infolist():
        if not info.filename.lower().endswith('.rbxm'): continue
        blob = z.read(info)
        if not blob.startswith(b'<roblox!'): continue
        for data in chunks(blob):
            for m in re.finditer(rb'[a-z0-9-]*/?v[0-9](?:\.[0-9])?/[A-Za-z0-9/_%{}.:=-]{3,}', data):
                p = m.group().decode('ascii', 'replace').split('?')[0]
                paths[p] = paths.get(p, 0) + 1

routes = []
for f in glob.glob(os.path.join(ROOT, 'server/src/**/*.cs'), recursive=True):
    if '/bin/' in f or '/obj/' in f: continue
    s = open(f, errors='ignore').read()
    prefix = (re.search(r'\[Route\("([^"]+)"\)\]', s) or [None, ''])[1]
    for r in re.findall(r'\[Http(?:Get|Post|Patch|Put|Delete)\("([^"]+)"', s):
        routes.append((r if r.startswith('/') else prefix.rstrip('/') + '/' + r).lower())

def strip(r):
    r = r.lstrip('/'); m = re.match(r'_h/(?:\{[^}]+\}|[^/]+)/(.*)', r)
    return m.group(1) if m else r
def rx(t):
    t = re.sub(r'\{\*\*[^}]+\}', '\x01', t); t = re.sub(r'\{[^}]+\}', '\x00', t)
    return re.escape(t).replace('\x00', '[^/]+').replace('\x01', '.*')
compiled = [re.compile('^' + rx(strip(r)) + '$') for r in routes if not strip(r).startswith('{')]

missing = []
for p, n in paths.items():
    q = re.sub(r'%[ds*]|\{[^}]*\}?|\d{4,}', '1', p.strip('/')).split('%')[0].rstrip('/')
    if len(q) < 6: continue
    if not any(c.match(x.lower()) for x in {q, q[1:], q[2:]} for c in compiled): missing.append((n, q))
print(f'{len(routes)} routes, {len(paths)} plugin paths, {len(missing)} without a route:')
for n, q in sorted(set(missing), key=lambda x: -x[0]): print(f'{n:5} {q}')
