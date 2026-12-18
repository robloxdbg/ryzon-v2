#!/usr/bin/env bash

set -u
INTERVAL="${1:-600}"
HERE="$(cd "$(dirname "$0")" && pwd)"
while true; do
  "$HERE/db-backup.sh" || echo "$(date -u +%FT%TZ) backup failed"
  sleep "$INTERVAL"
done
