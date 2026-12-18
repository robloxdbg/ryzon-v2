#!/usr/bin/env python3
"""Ryzon names and logos on the web client's engine files.

usage: brand-webclient.py <engine dir> <backup dir>

Runs tools/brand-client.py over the downloaded engine content (translations and logo textures), then writes the new
file sizes into WebClient.fsindex.txt, which the engine uses to load them."""
import importlib.util
import os
import pathlib
import sys

here = pathlib.Path(__file__).resolve().parent
spec = importlib.util.spec_from_file_location("brand_client", here / "brand-client.py")
brand = importlib.util.module_from_spec(spec)
spec.loader.exec_module(brand)


def resize_index(engine):
    path = engine / "WebClient.fsindex.txt"
    lines = path.read_text(encoding="utf-8").split("\n")
    out, prev, changed = [lines[0]], "", 0
    for line in lines[1:]:
        if not line:
            out.append(line)
            continue
        shared, suffix, size = line.split("\t")
        prev = prev[:int(shared)] + suffix
        local = str(engine) + prev
        if os.path.isfile(local) and os.path.getsize(local) != int(size):
            size = str(os.path.getsize(local))
            changed += 1
        out.append("\t".join((shared, suffix, size)))
    path.write_text("\n".join(out), encoding="utf-8")
    print(f"fsindex: {changed} sizes updated")


if __name__ == "__main__":
    if len(sys.argv) != 3:
        sys.exit(__doc__)
    engine = pathlib.Path(sys.argv[1]).resolve()
    brand.main(engine, pathlib.Path(sys.argv[2]).resolve())
    resize_index(engine)
