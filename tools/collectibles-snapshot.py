#!/usr/bin/env python3
"""Refreshes the bundled nameplate and profile effect catalogs (server/src/Rbx.Api/Site/collectibles/).

Discord's own catalog endpoints (collectibles-categories, profile effects) need a signed-in user, so meowcord leaves its
collectibles.json / profile-effects.json empty. These snapshots come from elwey.fr's public collectibles list instead,
which mirrors Discord's catalog with each item's art and animation timings:
  nameplates       art on Discord's CDN: cdn.discordapp.com/assets/collectibles/<path>static.png and asset.webm (448x84),
                   or elwey.fr's copy at the same path where Discord's CDN no longer has it ("source": "elwey")
  profile effects  art on elwey.fr: /assets/collectibles/profile_effects/<id>_thumb.png and <id>_l<n>.png (450x880 APNG)
  avatar decorations  art on Discord's CDN: cdn.discordapp.com/avatar-decoration-presets/<id>.png (APNG); these are the
                   picker's avatar frames

Each effect's preview (900x1760) is also saved small, as effect-thumbs/<id>.webp, for the picker's grid.

Usage: python3 tools/collectibles-snapshot.py
"""
import io
import json
import pathlib
import re
import urllib.request
from concurrent.futures import ThreadPoolExecutor

from PIL import Image  # pip install pillow

OUT = pathlib.Path(__file__).resolve().parent.parent / "server/src/Rbx.Api/Site/collectibles"
API = "https://elwey.fr/api/collectibles?type="
PALETTES = {"crimson", "berry", "sky", "teal", "forest", "bubble_gum", "violet", "cobalt", "clover", "lemon", "white", "black"}


def get(url):
    req = urllib.request.Request(url, headers={"user-agent": "ryzon-collectibles-snapshot"})
    with urllib.request.urlopen(req, timeout=120) as r:
        return r.read()


def exists(url):
    req = urllib.request.Request(url, headers={"user-agent": "ryzon-collectibles-snapshot", "range": "bytes=0-0"})
    try:
        with urllib.request.urlopen(req, timeout=60) as r:
            return r.status in (200, 206)
    except Exception:
        return False


def fetch(kind):
    return json.loads(get(API + kind))["categories"][0]["items"]


def thumb(effect_id):
    out = OUT / "effect-thumbs" / f"{effect_id}.webp"
    if out.exists():
        return
    im = Image.open(io.BytesIO(get(f"https://elwey.fr/assets/collectibles/profile_effects/{effect_id}_thumb.png"))).convert("RGBA")
    im.resize((240, 469), Image.LANCZOS).save(out, "WEBP", quality=82, method=6)


def title(item):
    # displayName is the shop product's English name; an item sold in a bundle carries the bundle's name
    name = (item.get("displayName") or item.get("name") or "").strip()
    return re.sub(r"\s+Bundle$", "", name)


def nameplates():
    out = {}
    for item in fetch("nameplates"):
        # nameplates/<name>/<sku id>/ for newer ones, nameplates/<collection>/<name>/ for the first collections
        m = re.fullmatch(r"assets/collectibles/(nameplates/([a-z0-9_]+)/([a-z0-9_]+)/)static\.png", item.get("staticPath", ""))
        if not m or item.get("webmPath") != f"assets/collectibles/{m.group(1)}asset.webm":
            continue
        key = f"{m.group(2)}_{m.group(3)}"
        out[key] = {
            "id": key,
            "name": title(item),
            "palette": item["palette"] if item.get("palette") in PALETTES else None,
            "path": m.group(1),
            "order": int(m.group(3)) if m.group(3).isdigit() else 0,
        }
    def source(x):
        for name, origin in (("discord", "https://cdn.discordapp.com/assets/collectibles/"), ("elwey", "https://elwey.fr/assets/collectibles/")):
            if exists(origin + x["path"] + "static.png") and exists(origin + x["path"] + "asset.webm"):
                return name
        return None

    with ThreadPoolExecutor(12) as pool:
        for x, src in zip(list(out.values()), pool.map(source, list(out.values()))):
            if src is None:
                print("nameplate without art, left out:", x["path"])
                del out[x["id"]]
            else:
                x["source"] = src
    # newest first (sku ids are snowflakes); the first collections, which have no id in their path, after them
    items = sorted(out.values(), key=lambda x: (-x["order"], x["path"]))
    for x in items:
        del x["order"]
    return items


def decorations():
    out = {}
    for item in fetch("avatar_decorations"):
        if re.fullmatch(r"(?:a_)?[0-9a-f]{32}", item.get("asset", "")) and title(item):
            out[item["asset"]] = {"id": item["asset"], "name": title(item), "animated": item["asset"].startswith("a_")}

    def ok(x):
        return exists(f"https://cdn.discordapp.com/avatar-decoration-presets/{x['id']}.png")

    with ThreadPoolExecutor(12) as pool:
        for x, good in zip(list(out.values()), pool.map(ok, list(out.values()))):
            if not good:
                print("avatar decoration without art, left out:", x["id"], x["name"])
                del out[x["id"]]
    return list(out.values())


def effects():
    out = {}
    for item in fetch("profile_effects"):
        if not re.fullmatch(r"\d{17,20}", item.get("asset", "")):
            continue
        layers = []
        for i, layer in enumerate(item.get("layers") or []):
            if layer.get("asset") != f"{item['asset']}_l{i}":
                break
            layers.append({k: layer[k] for k in ("loop", "duration", "start", "loopDelay", "zIndex")})
        if not layers or len(layers) != len(item["layers"]):
            continue
        out[item["asset"]] = {"id": item["asset"], "name": title(item), "layers": layers}

    def complete(x):
        base = f"https://elwey.fr/assets/collectibles/profile_effects/{x['id']}_"
        return all(exists(f"{base}l{i}.png") for i in range(len(x["layers"]))) and exists(base + "thumb.png")

    with ThreadPoolExecutor(12) as pool:
        for x, ok in zip(list(out.values()), pool.map(complete, list(out.values()))):
            if not ok:
                print("profile effect without art, left out:", x["id"], x["name"])
                del out[x["id"]]
    return sorted(out.values(), key=lambda x: -int(x["id"]))


if __name__ == "__main__":
    OUT.mkdir(parents=True, exist_ok=True)
    for file, data in (("avatar-decorations.json", decorations()), ("nameplates.json", nameplates()), ("profile-effects.json", effects())):
        (OUT / file).write_text(json.dumps(data, ensure_ascii=False, separators=(",", ":")) + "\n", encoding="utf-8")
        print(file, len(data))
    (OUT / "effect-thumbs").mkdir(exist_ok=True)
    ids = {e["id"] for e in json.loads((OUT / "profile-effects.json").read_text())}
    for stale in (OUT / "effect-thumbs").glob("*.webp"):
        if stale.stem not in ids:
            stale.unlink()
    with ThreadPoolExecutor(8) as pool:
        list(pool.map(thumb, sorted(ids)))
    print("effect thumbs", len(list((OUT / "effect-thumbs").glob("*.webp"))))
