#!/usr/bin/env bash



set -euo pipefail
cd "$(dirname "$0")/.."

ENVF="${KANYE_R2_ENV:-$HOME/.kanye/r2.env}"
[ -f "$ENVF" ] || { echo "no $ENVF; cannot restore"; exit 1; }

set -a; . "$ENVF"; set +a   

KEY="${1:-db/latest.sql.gz}"
TMP="$(mktemp -d)"
trap 'rm -rf "$TMP"' EXIT

python3 - "$KEY" "$TMP/dump.sql.gz" <<'PY'
import os, sys
import boto3
from botocore.config import Config

key, out = sys.argv[1], sys.argv[2]
s3 = boto3.client(
    "s3",
    endpoint_url=os.environ["R2_ENDPOINT"],
    aws_access_key_id=os.environ["R2_ACCESS_KEY_ID"],
    aws_secret_access_key=os.environ["R2_SECRET_ACCESS_KEY"],
    config=Config(signature_version="s3v4"),
    region_name="auto",
)
s3.download_file(os.environ["R2_BUCKET"], key, out)
print("downloaded", key)
PY

export PGPASSWORD="${PGPASSWORD:-devpassword}"
PG="psql -q -h 127.0.0.1 -p 5433 -U postgres"

$PG -d postgres -c "SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = 'rbx' AND pid <> pg_backend_pid()" > /dev/null
$PG -d postgres -c 'DROP DATABASE IF EXISTS rbx' > /dev/null
$PG -d postgres -c 'CREATE DATABASE rbx' > /dev/null
gunzip -c "$TMP/dump.sql.gz" | $PG -d rbx -v ON_ERROR_STOP=1 > /dev/null
echo "restored $KEY into rbx"
