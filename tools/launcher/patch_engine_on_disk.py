#!/usr/bin/env python3
"""Experiment: write a copy of RobloxPlayerBeta.exe whose host strings are already rewritten (same length, in the file),
so it can be started directly with no runtime patcher.   usage: patch_engine_on_disk.py <in.exe> <out.exe> [domain=ryzonx.xyz]
Prints how many strings were rewritten. Nothing else in the file changes (every replacement has the same length)."""
import sys
src, dst = sys.argv[1], sys.argv[2]
domain = sys.argv[3] if len(sys.argv) > 3 else 'ryzonx.xyz'
if len(domain) != len('roblox.com'): sys.exit('the domain must be exactly 10 characters, like roblox.com')
d = bytearray(open(src, 'rb').read())
pairs = [
    (b'roblox.com', domain.encode(), 'host (ascii)'),
    ('roblox.com'.encode('utf-16le'), domain.encode('utf-16le'), 'host (utf-16)'),
    (b'ROBLOX_singletonMutex', b'RYZONX_singletonMutex', 'mutex'),
    (b'ROBLOX_singletonEvent', b'RYZONX_singletonEvent', 'event'),
]
for old, new, label in pairs:
    assert len(old) == len(new)
    n = 0; i = d.find(old)
    while i >= 0:
        d[i:i + len(old)] = new; n += 1; i = d.find(old, i + len(old))
    print(f'{label}: {n}')
open(dst, 'wb').write(d)
print('wrote', dst, len(d), 'bytes')
