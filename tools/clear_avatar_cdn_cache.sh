#!/usr/bin/env bash


cd "$(dirname "$0")/.." || exit 1; n=0
for u in $(cat research/avatar-2025/live-bundles/bundle-urls.txt); do
  h=$(echo "$u" | sed -E 's#https://([a-z]+)\.rbxcdn\.com/.*#\1#'); p=$(echo "$u" | sed -E 's#https://[a-z]+\.rbxcdn\.com/##')
  k=$(echo -n "$h/$p" | sha256sum | cut -c1-64 | tr a-f A-F)
  for e in bin type; do [ -f "pages/cache/$k.$e" ] && rm "pages/cache/$k.$e" && n=$((n+1)); done
done; echo "removed $n cache files"
