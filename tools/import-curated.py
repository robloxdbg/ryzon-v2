
"""Seed a small, hand-checked catalog: N items per asset type, taken from the cached develop-API metadata of a Roblox
inventory import (tools/import-roblox-inventory.py). Prices are deterministic and cheap (5-15 R$).

    python3 tools/import-curated.py [--per-type 30] [--meta /tmp/rbx-inventory-import/80254-meta.json]
"""
import argparse
import json
import os
import subprocess
import sys

CACHE = '/tmp/rbx-inventory-import'
TYPES = {
    2: 'T-Shirt', 8: 'Hat', 11: 'Shirt', 12: 'Pants', 18: 'Face', 19: 'Gear',
    41: 'Hair', 42: 'Face Accessory', 43: 'Neck Accessory', 44: 'Shoulder Accessory',
    45: 'Front Accessory', 46: 'Waist Accessory', 47: 'Hat',
}


def esc(v):
    return str(v or '').replace('\\', r'\\').replace('\t', ' ').replace('\r', ' ').replace('\n', r'\n')


def pick(meta, per_type):
    rows, seen = [], set()
    for type_id in TYPES:
        picked = 0
        for aid, m in sorted(meta.items(), key=lambda kv: int(kv[0])):
            if m.get('typeId') != type_id or picked >= per_type:
                continue
            name = (m.get('name') or '').strip()
            if not name or name.lower() in seen:
                continue
            seen.add(name.lower())
            creator = m.get('creator') or {}
            price = 5 + int(aid) % 11
            rows.append('\t'.join([
                str(type_id), esc(name[:50]), esc((m.get('description') or '')[:1000]),
                '1' if creator.get('type') == 'User' else '2', str(creator.get('targetId') or 1),
                str(price), str(aid)]))
            picked += 1
    return rows


SQL = r"""
\set ON_ERROR_STOP on
BEGIN;
CREATE TEMP TABLE imp(asset_type int, name text, descr text, creator_type int, creator_id bigint, price bigint, asset_id bigint);
\copy imp FROM '{tsv}'
DELETE FROM user_worn_items WHERE "CatalogItemId" IN (SELECT "Id" FROM catalog_items WHERE "ItemType" = 1);
DELETE FROM user_assets WHERE "CatalogItemId" IN (SELECT "Id" FROM catalog_items WHERE "ItemType" = 1);
DELETE FROM item_favorites WHERE "CatalogItemId" IN (SELECT "Id" FROM catalog_items WHERE "ItemType" = 1);
DELETE FROM catalog_items WHERE "ItemType" = 1;
INSERT INTO catalog_items ("ItemType","AssetTypeId","Name","Description","CreatorType","CreatorTargetId",
  "IsForSale","PriceRobux","PremiumOnly","TotalQuantity","RemainingQuantity","OffSaleAt","FavoriteCount",
  "CreatedAt","UpdatedAt","Source","SourceAssetId","Limited","RecentAveragePrice","BundleType","TakedownReason","TakenDownAt")
SELECT 1, i.asset_type, left(i.name,50), left(i.descr,1000), i.creator_type, i.creator_id, true, i.price,
  false, NULL, NULL, NULL, 0, now(), now(), 2, i.asset_id, 0, 0, NULL, '', NULL
FROM imp i;
COMMIT;
"""


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--per-type', type=int, default=30)
    ap.add_argument('--meta', default=os.path.join(CACHE, '80254-meta.json'))
    a = ap.parse_args()
    meta = json.load(open(a.meta))
    rows = pick(meta, a.per_type)
    if not rows:
        sys.exit('no items picked; is the metadata cache present?')
    tsv = os.path.join(CACHE, 'curated.tsv')
    open(tsv, 'w').write('\n'.join(rows) + '\n')
    env = dict(os.environ, PGPASSWORD=os.environ.get('PGPASSWORD', 'devpassword'))
    subprocess.run(['psql', '-h', '127.0.0.1', '-p', os.environ.get('PGPORT', '5433'), '-U', 'postgres',
                    '-d', 'rbx', '-f', '-'], input=SQL.format(tsv=tsv), text=True, check=True, env=env)
    print(f'{len(rows)} items imported')


if __name__ == '__main__':
    main()
