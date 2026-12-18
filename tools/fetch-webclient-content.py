#!/usr/bin/env python3
                                                                                                                     
import os, sys, urllib.parse, urllib.request
from concurrent.futures import ThreadPoolExecutor
d, base = sys.argv[1], sys.argv[2]
                                                                                                     
rows = []; prev = ''
for l in open(os.path.join(d, 'WebClient.fsindex.txt'), encoding='utf-8').read().split('\n')[1:]:
    if not l: continue
    n, suf, size = l.split('\t'); prev = prev[:int(n)] + suf; rows.append((0, prev, size))
def get(r):
    path, size = r[1], int(r[2])
    dst = d + path
    if os.path.isfile(dst) and os.path.getsize(dst) == size: return 0
    os.makedirs(os.path.dirname(dst), exist_ok=True)
    try:
        data = urllib.request.urlopen(base + urllib.parse.quote(path)).read()
        open(dst, 'wb').write(data); return 0
    except Exception as e:
        print('failed:', path, e, file=sys.stderr); return 1
with ThreadPoolExecutor(16) as ex: bad = sum(ex.map(get, rows))
print(f'content: {len(rows)} files, {bad} failed')
