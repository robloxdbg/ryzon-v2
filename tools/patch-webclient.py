#!/usr/bin/env python3
"""Patches Roblox's web client engine (WebClient.wasm) for Ryzon's game servers.

The engine checks every property in a NewInstance item against an obfuscated per-build property group (the
"Invalid property id: wrong property group" error, Replicator::readProperties). Ryzon's RCC writes the 0.742 grouping,
so that check is turned off: its `local.get 3; i32.ne; br_if 4` becomes `local.get 3; i32.ne; drop; nop` (same size).

usage: patch-webclient.py <engine dir>   (idempotent; keeps WebClient.wasm.orig)
"""
import os
import shutil
import sys



def main(engine):
    wasm = os.path.join(engine, "WebClient.wasm")
    orig = wasm + ".orig"
    if not os.path.exists(orig):
        shutil.copyfile(wasm, orig)
    data = bytearray(open(orig, "rb").read())
    # br_if 4 = 0d 04  ->  drop, nop = 1a 01
    pattern = bytes.fromhex("4108772003470d040b20")
    at = data.find(pattern)
    if at < 0 or data.find(pattern, at + 1) >= 0:
        sys.exit("property group check not found exactly once: this engine build needs a new patch (see tools/patch-webclient.py)")
    data[at + 6:at + 8] = bytes.fromhex("1a01")
    tmp = wasm + ".tmp"
    open(tmp, "wb").write(data)
    os.replace(tmp, wasm)
    print("patched", wasm, "at", at + 6)


if __name__ == "__main__":
    main(sys.argv[1])
