
"""Mirror a real Roblox account's inventory into this catalog.

Four sources, because Roblox splits the metadata across services:

  inventory.roblox.com/v2/users/{id}/inventory/{assetTypeId}  ids only (name is null)
  inventory.roblox.com/v1/users/{id}/assets/collectibles      every limited: serial, stock, RAP
  develop.roblox.com/v1/assets?assetIds=...                   name, description, type, creator (50 per call)
  catalog.roblox.com/v1/catalog/items/details                 price + restrictions (120 per call, 1 request/minute)

Limited status and resale price come from the collectibles feed, which is authoritative and cheap. Prices for
non-limited items are the shop price (--min-price..--max-price, assigned deterministically per asset id) because
almost everything in an old inventory is off sale.

Usage: import-roblox-inventory.py <robloxUserId> [--min-price 5] [--max-price 50] [--dry-run]
Needs render/.secrets/alt.cookie (a logged-in .ROBLOSECURITY) for the develop and catalog endpoints.
"""
import argparse, json, os, re, subprocess, sys, time, urllib.error, urllib.request

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
COOKIE_FILE = os.path.join(ROOT, 'render', '.secrets', 'alt.cookie')
CACHE = '/tmp/rbx-inventory-import'
AVATAR_TYPES = [2, 8, 11, 12, 17, 18, 19, 27, 28, 29, 30, 31, 41, 42, 43, 44, 45, 46, 47, 61,
                64, 65, 66, 67, 68, 69, 70, 71, 72, 76, 77, 78, 79]


def cookie_header():
    raw = open(COOKIE_FILE).read().strip()
    return raw if raw.startswith('.ROBLOSECURITY=') else '.ROBLOSECURITY=' + raw


def fetch(url, headers=None, data=None, tries=30):
    """Retries on 429/5xx, honouring Retry-After. Returns None on a 400 (bad asset type, unknown id)."""
    for _ in range(tries):
        try:
            req = urllib.request.Request(url, data=data, headers=headers or {'User-Agent': 'Mozilla/5.0'})
            with urllib.request.urlopen(req, timeout=40) as r:
                return json.load(r)
        except urllib.error.HTTPError as e:
            if e.code == 400:
                return None
            ra = e.headers.get('retry-after') if e.headers else None
            time.sleep(float(ra) if ra else 3)
        except Exception:
            time.sleep(3)
    return None


def cached(name, produce):
    os.makedirs(CACHE, exist_ok=True)
    path = os.path.join(CACHE, name)
    if os.path.exists(path):
        return json.load(open(path))
    value = produce()
    json.dump(value, open(path, 'w'))
    return value


def inventory_ids(uid):
    def go():
        items = {}
        for t in AVATAR_TYPES:
            cursor = ''
            while True:
                url = f"https://inventory.roblox.com/v2/users/{uid}/inventory/{t}?limit=100&sortOrder=Asc"
                if cursor:
                    url += f"&cursor={cursor}"
                d = fetch(url)
                if d is None:
                    break
                for it in d.get('data') or []:
                    items[str(it['assetId'])] = {'type': t}
                cursor = d.get('nextPageCursor')
                if not cursor:
                    break
                time.sleep(0.6)
            print(f"  type {t}: {len(items)} so far", flush=True)
        return items
    return cached(f'{uid}-ids.json', go)


def collectibles(uid):
    def go():
        out, cursor = {}, ''
        while True:
            url = f"https://inventory.roblox.com/v1/users/{uid}/assets/collectibles?limit=100&sortOrder=Asc"
            if cursor:
                url += f"&cursor={cursor}"
            d = fetch(url)
            if d is None:
                break
            for it in d.get('data') or []:
                out[str(it['assetId'])] = {'serial': it.get('serialNumber'), 'stock': it.get('assetStock'),
                                           'rap': it.get('recentAveragePrice'), 'name': it.get('name')}
            cursor = d.get('nextPageCursor')
            if not cursor:
                break
            time.sleep(0.6)
        return out
    return cached(f'{uid}-collectibles.json', go)


def asset_meta(uid, ids):
    def go():
        hdr = {'User-Agent': 'Mozilla/5.0', 'Accept': 'application/json', 'Cookie': cookie_header()}
        out = {}
        for i in range(0, len(ids), 50):
            chunk = ids[i:i + 50]
            d = fetch("https://develop.roblox.com/v1/assets?assetIds=" + ",".join(map(str, chunk)), headers=hdr)
            for it in (d or {}).get('data') or []:
                out[str(it['id'])] = it
            if i % 500 == 0:
                print(f"  metadata {i}/{len(ids)}", flush=True)
            time.sleep(0.3)
        return out
    return cached(f'{uid}-meta.json', go)


def esc(value):
    if value is None:
        return ''
    return str(value).replace('\\', r'\\').replace('\t', ' ').replace('\r', ' ').replace('\n', r'\n')


IGNORE_LIMITEDS = False


def build_tsv(ids, meta, col, lo, hi):
    rows, stats = [], {'limited': 0, 'unique': 0, 'sale': 0, 'skipped': 0}
    for aid, info in ids.items():
        m = meta.get(aid) or {}
        name = m.get('name') or (col.get(aid) or {}).get('name') or ''
        if not name:
            stats['skipped'] += 1          
            continue
        c = col.get(aid)
        limited = 0 if IGNORE_LIMITEDS else 2 if (c and c.get('serial') is not None) else 1 if c else 0
        price = lo + (int(aid) % (hi - lo + 1)) if limited == 0 else None
        total = remain = None
        if limited == 2:
            total = (c or {}).get('stock') or None
            remain = 0 if total else None
        creator = m.get('creator') or {}
        rows.append('\t'.join([
            str(m.get('typeId') or info['type']), esc(name[:50]), esc((m.get('description') or '')[:1000]),
            '1' if creator.get('type') == 'User' else '2', str(creator.get('targetId') or 1),
            't' if price is not None else 'f', str(price) if price is not None else r'\N',
            str(total) if total else r'\N', str(remain) if remain is not None else r'\N',
            '0', str(limited), str(int((c or {}).get('rap') or 0)), str(aid)]))
        stats['limited' if limited == 1 else 'unique' if limited == 2 else 'sale'] += 1
    path = os.path.join(CACHE, 'import.tsv')
    open(path, 'w').write('\n'.join(rows) + '\n')
    return path, stats


SQL = r"""
\set ON_ERROR_STOP on
BEGIN;
CREATE TEMP TABLE imp(asset_type int, name text, descr text, creator_type int, creator_id bigint,
  for_sale boolean, price bigint, total int, remain int, favs bigint, limited int, recent bigint, asset_id bigint);
\copy imp FROM '{tsv}'
UPDATE catalog_items c SET "AssetTypeId"=i.asset_type, "Name"=COALESCE(NULLIF(left(i.name,50),''), c."Name"),
  "Description"=COALESCE(NULLIF(left(i.descr,1000),''), c."Description"), "CreatorType"=i.creator_type,
  "CreatorTargetId"=i.creator_id, "IsForSale"=i.for_sale, "PriceRobux"=i.price, "TotalQuantity"=i.total,
  "RemainingQuantity"=i.remain, "FavoriteCount"=i.favs, "Limited"=i.limited, "RecentAveragePrice"=i.recent,
  "UpdatedAt"=now()
FROM imp i WHERE c."SourceAssetId"=i.asset_id AND c."ItemType"=1;
INSERT INTO catalog_items ("ItemType","AssetTypeId","Name","Description","CreatorType","CreatorTargetId",
  "IsForSale","PriceRobux","PremiumOnly","TotalQuantity","RemainingQuantity","OffSaleAt","FavoriteCount",
  "CreatedAt","UpdatedAt","Source","SourceAssetId","Limited","RecentAveragePrice","BundleType","TakedownReason","TakenDownAt")
SELECT 1, i.asset_type, left(i.name,50), left(i.descr,1000), i.creator_type, i.creator_id, i.for_sale, i.price,
  false, i.total, i.remain, NULL, i.favs, now(), now(), 2, i.asset_id, i.limited, i.recent, NULL, '', NULL
FROM imp i WHERE NOT EXISTS (SELECT 1 FROM catalog_items c WHERE c."SourceAssetId"=i.asset_id AND c."ItemType"=1);
COMMIT;
"""


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('user_id', type=int)
    ap.add_argument('--min-price', type=int, default=5)
    ap.add_argument('--max-price', type=int, default=15)
    ap.add_argument('--no-limiteds', action='store_true', help='import every asset as a normal item at the price band')
    ap.add_argument('--dry-run', action='store_true')
    a = ap.parse_args()
    global IGNORE_LIMITEDS
    IGNORE_LIMITEDS = a.no_limiteds
    if a.max_price < a.min_price:
        sys.exit('--max-price must be >= --min-price')

    print(f"inventory of {a.user_id}")
    ids = inventory_ids(a.user_id)
    print(f"  {len(ids)} assets")
    col = collectibles(a.user_id)
    print(f"  {len(col)} collectibles")
    meta = asset_meta(a.user_id, sorted(ids, key=int))
    print(f"  {len(meta)} metadata records")
    tsv, stats = build_tsv(ids, meta, col, a.min_price, a.max_price)
    print(f"  {stats}")
    if a.dry_run:
        print(f"dry run; {tsv} left in place")
        return
    sql = os.path.join(CACHE, 'import.sql')
    open(sql, 'w').write(SQL.format(tsv=tsv))
    env = dict(os.environ, PGPASSWORD=os.environ.get('PGPASSWORD', 'devpassword'))
    subprocess.run(['psql', '-q', '-h', '127.0.0.1', '-p', '5433', '-U', 'postgres', '-d', 'rbx', '-f', sql],
                   env=env, check=True)


if __name__ == '__main__':
    main()
