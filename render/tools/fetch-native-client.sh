#!/usr/bin/env bash
                                                                                                                          
                                                                                                                
                                                                                                           
                                                                                           
set -euo pipefail
V=${1:-version-b130242ed064436f}
DIR="$(cd "$(dirname "$0")/.." && pwd)/content/native-0712"; mkdir -p "$DIR"; cd "$DIR"
for p in shaders:shaders content-textures3:PlatformContent/pc/textures; do
  pkg=${p%%:*}; dst=${p#*:}
  [ -f "$pkg.zip" ] || curl -sfS -m 300 "https://setup.rbxcdn.com/$V-$pkg.zip" -o "$pkg.zip"
  "${PYTHON:-python3}" -I -c "import zipfile,sys,os
z=zipfile.ZipFile(sys.argv[1]); dst=sys.argv[2]
for n in z.namelist():
    p=n.replace('\\\\','/').lstrip('/')
    if not p or p.endswith('/'): continue
    out=os.path.join(dst,p); os.makedirs(os.path.dirname(out),exist_ok=True); open(out,'wb').write(z.read(n))" "$pkg.zip" "$DIR/$dst"
done
for f in shaders/shaders_glsl3.pack PlatformContent/pc/textures/brdfLUT.dds PlatformContent/pc/textures/sky/sky512_up.tex; do
  [ -s "$f" ] || { echo "missing $f" >&2; exit 1; }
done
echo "native client content ready: $DIR"
