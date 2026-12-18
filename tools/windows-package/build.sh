#!/bin/sh
                                                                          
set -e
here=$(cd "$(dirname "$0")" && pwd); archive=$1; out=$(cd "$(dirname "$2")" && pwd)/$(basename "$2")
work=$(mktemp -d)
                                                                                                          
7zz x -o"$work/src" "$archive" '-xr!RobloxPlayerBeta.exe.WebView2' '-xr!launch.bat' '-xr!proxy.py' '-xr!*launcher*.exe' '-xr!.DS_Store' >/dev/null
mkdir "$work/pkg"; mv "$work/src/2026E" "$work/pkg/client"
rm -f "$work/pkg/client/launcherthingy.exe"
(cd "$here/../launcher" && x86_64-w64-mingw32-windres launcher.rc "$work/launcher.res.o")
x86_64-w64-mingw32-g++ -O2 -static -s -w "$here/../launcher/launcherthingy.cpp" "$work/launcher.res.o" -o "$work/pkg/client/launcherthingy.exe" -lpsapi
cp "$here/../launcher/ryzon.ico" "$work/pkg/client/"
python3 "$here/../brand-client.py" "$work/pkg/client" "$work/brand-originals"
sed -i '' 's|<BaseUrl>[^<]*</BaseUrl>|<BaseUrl>http://www.ryzonx.xyz</BaseUrl>|' "$work/pkg/client/AppSettings.xml"
cp "$here/Install.cmd" "$here/Uninstall.cmd" "$here/install.ps1" "$here/uninstall.ps1" "$here/README.txt" "$work/pkg/"
rm -f "$out"; (cd "$work/pkg" && zip -qr -X "$out" .)
rm -rf "$work"; ls -l "$out"
