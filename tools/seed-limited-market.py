
"""Seed a resale market for the imported limiteds.

Roblox's RAP for this inventory spans 0 to 28M, which is useless as a price ladder, so each limited is repriced on a
square-root curve (8*sqrt(rap), floored at 50 and capped at 50k) and given a handful of listed copies spread over a
set of seller accounts. Buying a copy goes through the normal resale purchase path, so the seller is paid 70% and the
item's RAP walks toward the sale price.

Usage: seed-limited-market.py [--sellers 10] [--copies 4] [--reset]
"""
import argparse, json, math, os, random, subprocess, sys, urllib.request

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
API = 'http://127.0.0.1:12000'
PSQL = ['psql', '-q', '-h', '127.0.0.1', '-p', '5433', '-U', 'postgres', '-d', 'rbx']
SELLERS = ['LimitedVault', 'TixCollector', 'HatHoarder', 'SerialSeller', 'DominusDealer',
           'SparkleStash', 'BlueBandit', 'MarketMaven', 'RareFinds', 'OldSchoolTrader',
           'NoobTrader', 'ResaleRandy', 'CollectibleKing', 'RareHatRick', 'TradingPost',
           'VaultKeeper']
PRICE_FACTORS = [0.92, 0.97, 1.0, 1.06, 1.12, 1.2]


def psql(sql, env):
    return subprocess.run(PSQL + ['-tAF', '\t', '-c', sql], env=env, check=True, capture_output=True, text=True).stdout


def sql_file(path, env):
    subprocess.run(PSQL + ['-f', path], env=env, check=True)


def signup(username):
    body = json.dumps({'Username': username, 'Password': os.urandom(16).hex(), 'Birthday': '1998-04-12'}).encode()
    req = urllib.request.Request(API + '/v1/signup', data=body,
                                 headers={'Content-Type': 'application/json', 'User-Agent': 'seed'})
    try:
        with urllib.request.urlopen(req, timeout=20) as r:
            return json.load(r)['userId']
    except urllib.error.HTTPError as e:
        if e.code == 400:
            return None          
        raise


def fair_price(rap):
    return max(50, min(50_000, round(8 * math.sqrt(max(rap, 0)))))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--sellers', type=int, default=10)
    ap.add_argument('--copies', type=int, default=4, help='max listed copies per item')
    ap.add_argument('--reset', action='store_true', help='drop listings and sale history first')
    ap.add_argument('--accounts-only', action='store_true', help='create the seller accounts and stop')
    a = ap.parse_args()

    env = dict(os.environ, PGPASSWORD=os.environ.get('PGPASSWORD', 'devpassword'))
    rnd = random.Random(20261127)

    for name in SELLERS[:a.sellers]:
        signup(name)
    ids = psql("select string_agg(\"Id\"::text, ',') from users where \"Username\" in (" +
               ','.join(f"'{n}'" for n in SELLERS[:a.sellers]) + ")", env).strip()
    seller_ids = [int(x) for x in ids.split(',') if x]
    if not seller_ids:
        sys.exit('no seller accounts')

    if a.accounts_only:
        print(f'{len(seller_ids)} seller accounts ready')
        return

    if a.reset:
        psql("delete from resale_sales; delete from user_assets where \"Collectible\";", env)

    rows = [r.split('\t') for r in psql(
        'select "Id", "RecentAveragePrice", coalesce("TotalQuantity",0) from catalog_items '
        'where "Limited" > 0 and "ItemType" = 1 order by "Id"', env).splitlines() if r]

    copies = []
    for item_id, rap, stock in rows:
        item_id, rap, stock = int(item_id), int(rap), int(stock)
        fair = fair_price(rap)
        n = min(a.copies, 2 + (1 if stock > 500 else 0) + (1 if stock > 2000 else 0))
        serials = list(range(1, n + 1))
        for i in range(n):
            seller = seller_ids[(item_id + i) % len(seller_ids)]
            price = max(5, round(fair * PRICE_FACTORS[i % len(PRICE_FACTORS)]))
            copies.append((item_id, seller, price, fair, rnd.randint(3, 400)))

    with open('/tmp/seed_copies.tsv', 'w') as f:
        for item_id, seller, price, fair, days in copies:
            f.write(f'{item_id}\t{seller}\t{price}\t{fair}\t{days}\n')

    with open('/tmp/seed_copies.sql', 'w') as f:
        f.write("""
\\set ON_ERROR_STOP on
BEGIN;
CREATE TEMP TABLE seed(item_id bigint, seller bigint, price bigint, fair bigint, days int);
\\copy seed FROM '/tmp/seed_copies.tsv'
-- one copy per (item, seller) with a per-item serial; limited-unique serials start at 1
INSERT INTO user_assets ("UserId","CatalogItemId","Acquisition","SerialNumber","PricePaid","AcquiredAt","Collectible","ResalePrice")
SELECT s.seller, s.item_id, 1,
       CASE WHEN c."Limited" = 2 THEN row_number() OVER (PARTITION BY s.item_id ORDER BY s.seller) END,
       s.fair, now() - (s.days || ' days')::interval, true, s.price
FROM seed s JOIN catalog_items c ON c."Id" = s.item_id;
-- repricing the ladder also resets the average price the item page shows
UPDATE catalog_items c SET "RecentAveragePrice" = s.fair
FROM (SELECT item_id, max(fair) AS fair FROM seed GROUP BY item_id) s WHERE c."Id" = s.item_id;
COMMIT;
""")
    sql_file('/tmp/seed_copies.sql', env)

    
    with open('/tmp/seed_sales.sql', 'w') as f:
        f.write("""
\\set ON_ERROR_STOP on
BEGIN;
INSERT INTO resale_sales ("CatalogItemId","UserAssetId","SellerId","BuyerId","Price","CreatedAt")
SELECT pick.item_id, pick.ua_id, pick.seller, pick.buyer, pick.price, now() - (pick.days || ' days')::interval
FROM (
  SELECT DISTINCT ON (ua."CatalogItemId", k.i)
         ua."CatalogItemId" AS item_id, ua."Id" AS ua_id, ua."UserId" AS seller,
         (SELECT u."Id" FROM users u WHERE u."Id" <> ua."UserId" ORDER BY (u."Id" + ua."CatalogItemId" + k.i) % 7 LIMIT 1) AS buyer,
         GREATEST(5, round(ua."ResalePrice" * k.f)::bigint) AS price, k.days
  FROM user_assets ua
  JOIN (VALUES (1, 1.00, 150), (2, 1.04, 95), (3, 0.97, 40)) AS k(i, f, days) ON true
  WHERE ua."Collectible" AND ua."ResalePrice" IS NOT NULL
  ORDER BY ua."CatalogItemId", k.i, ua."Id"
) pick
WHERE pick.buyer IS NOT NULL;
COMMIT;
""")
    sql_file('/tmp/seed_sales.sql', env)

    print(psql('select count(*) listings, count(distinct "CatalogItemId") items from user_assets where "Collectible" and "ResalePrice" is not null', env))
    print(psql('select count(*) sales, round(avg("Price")) avg_price from resale_sales', env))


if __name__ == '__main__':
    main()
