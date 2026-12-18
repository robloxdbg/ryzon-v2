#!/usr/bin/env bash



set -euo pipefail
cd "$(dirname "$0")/.."

ENVF="${KANYE_R2_ENV:-$HOME/.kanye/r2.env}"
[ -f "$ENVF" ] || { echo "no $ENVF; nothing to do"; exit 0; }

. "$ENVF"

KEEP="${1:-20}"
export PGPASSWORD="${PGPASSWORD:-devpassword}"
STAMP="$(date -u +%Y%m%dT%H%M%SZ)"
TMP="$(mktemp -d)"
trap 'rm -rf "$TMP"' EXIT

pg_dump -h 127.0.0.1 -p 5433 -U postgres -d rbx --no-owner --no-privileges | gzip -9 > "$TMP/rbx-$STAMP.sql.gz"
ls -l "$TMP/rbx-$STAMP.sql.gz" | awk '{print "dump:", $5, "bytes"}'

python3 - "$TMP/rbx-$STAMP.sql.gz" "$STAMP" "$KEEP" <<'PY'
import os, sys, glob
import boto3
from botocore.config import Config

path, stamp, keep = sys.argv[1], sys.argv[2], int(sys.argv[3])
s3 = boto3.client(
    "s3",
    endpoint_url=os.environ["R2_ENDPOINT"],
    aws_access_key_id=os.environ["R2_ACCESS_KEY_ID"],
    aws_secret_access_key=os.environ["R2_SECRET_ACCESS_KEY"],
    config=Config(signature_version="s3v4"),
    region_name="auto",
)
bucket = os.environ["R2_BUCKET"]
key = f"db/rbx-{stamp}.sql.gz"
s3.upload_file(path, bucket, key)
s3.upload_file(path, bucket, "db/latest.sql.gz")
print("uploaded", key, "and db/latest.sql.gz")

objs = sorted(
    (o for o in s3.list_objects_v2(Bucket=bucket, Prefix="db/rbx-").get("Contents", []) if o["Key"].endswith(".sql.gz")),
    key=lambda o: o["Key"],
)
for o in objs[:-keep] if len(objs) > keep else []:
    s3.delete_object(Bucket=bucket, Key=o["Key"])
    print("pruned", o["Key"])
PY
