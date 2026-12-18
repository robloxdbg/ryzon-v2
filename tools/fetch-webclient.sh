#!/bin/bash
                                                                                                            
                                                                                                                                                                                 
                                                                                                     
                                                                                                                    
set -euo pipefail
cd "$(dirname "$0")/.."
dest=${1:-pages/webclient}
UA="Mozilla/5.0 (X11; Linux x86_64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/141.0.0.0 Safari/537.36"
get() { mkdir -p "$(dirname "$2")"; curl -sfL -A "$UA" -o "$2" "$1" || { echo "failed: $1" >&2; return 1; }; }
# The engine build Ryzon's RCC and tools/patch-webclient.py were tested with (0.750.0.7502041). WEBCLIENT_UPLOAD=latest takes
# Roblox's current one instead, which may need a new patch.
pin=${WEBCLIENT_UPLOAD:-version-caf746c043ce4ed8}
if [ "$pin" = latest ]; then
  ver=$(curl -sf https://clientsettings.roblox.com/v2/client-version/WebClientApp)
else
  ver='{"version":"0.750.0.7502041","clientVersionUpload":"'"$pin"'","bootstrapperVersion":""}'
fi
upload=$(python3 -c 'import sys,json; print(json.load(sys.stdin)["clientVersionUpload"])' <<<"$ver")
eng=$dest/engine/$upload
base=https://setup.rbxcdn.com/webclient/$upload-RobloxWebClient
for f in WebClient.wasm WebClient.js WasmPlayer.js audio-processor-fast.js; do [ -s "$eng/$f" ] || get "$base/$f" "$eng/$f"; done
get "$base/WebClient.fsindex.txt" "$eng/WebClient.fsindex.txt"
python3 "$(dirname "$0")/fetch-webclient-content.py" "$eng" "$base"
python3 "$(dirname "$0")/patch-webclient.py" "$eng"
# Ryzon's name and logos on the engine's own text and textures (needs Pillow).
python3 "$(dirname "$0")/brand-webclient.py" "$eng" "$dest/brand-backup/$upload"
# Roblox's flags for the web client; WebClientController serves them with Ryzon's overrides on top.
get https://clientsettingscdn.roblox.com/v2/settings/application/WindowsWebClientApp "$dest/flags.json"
echo "$ver" > "$eng/client-version.json"; echo "$upload" > "$dest/current"
site=$dest/site
                                                                                                                                      
                                                                                                                                       
start_url=$(curl -s -A "$UA" -H "Accept: text/html" -o "$site.start.tmp" -w '%{http_code} %{redirect_url}' "https://play.roblox.com/games/start?placeId=1") || true
mkdir -p "$site"; mv "$site.start.tmp" "$site/start.html" 2>/dev/null || true
if ! grep -q '/[0-9a-f]\{40\}/_next/' "$site/start.html" 2>/dev/null; then
  echo "play.roblox.com did not return the play page (answer: $start_url). Roblox redirects this machine to its login page." >&2
  echo "Run this script from a normal home connection and copy $dest/ to the host (only start.html and the build files are needed; they are not tied to the machine)." >&2
  rm -f "$site/start.html"; exit 1
fi
for p in $(grep -o '/[0-9a-f]\{40\}/[^"]*' "$site/start.html" | sort -u); do get "https://play.roblox.com$p" "$site$p"; done
build=$(grep -o '/[0-9a-f]\{40\}/' "$site/start.html" | head -1)
for f in WasmLoader.js stub.js; do get "https://play.roblox.com${build}assets/webclient/$f" "$site${build}assets/webclient/$f"; done
for css in $(find "$site" -name '*.css'); do
  for u in $(grep -o 'url([^)]*)' "$css" | sed -E 's/url\(["'"'"']?([^"'"'"')]*)["'"'"']?\)/\1/' | grep -v '^data:' | sort -u); do
    case "$u" in /*) p="$u" ;; *) p="$(dirname "${css#$site}")/$u" ;; esac
    p=$(python3 -c 'import posixpath,sys; print(posixpath.normpath(sys.argv[1]))' "$p")
    [ -s "$site$p" ] || get "https://play.roblox.com$p" "$site$p" || true
  done
done
echo "web client $upload -> $dest"
