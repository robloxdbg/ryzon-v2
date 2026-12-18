#!/bin/sh
                                                                                                                 
                                                                                                                                      
set -e
cd "$(dirname "$0")"
URL="${1:-https://setup1.ryzon.wtf/}"
python3 -I make-logo.py ../../../server/src/Rbx.Api/Site/brand
# RyzonLauncher.exe (embedded below as resource 10) is launcherthingy.cpp, built as a GUI program (-mwindows) so joining
# a game never opens a console window. The window players see stays ryzon-setup's own.
x86_64-w64-mingw32-windres -O coff -I .. ../launcher.rc -o launcher.res.o
x86_64-w64-mingw32-g++ -std=c++17 -O2 -w -mwindows -static -static-libgcc -static-libstdc++ \
  ../launcherthingy.cpp launcher.res.o -o RyzonLauncher.exe -lpsapi -lshell32 -lole32 -loleaut32
x86_64-w64-mingw32-strip RyzonLauncher.exe
rm -f launcher.res.o
x86_64-w64-mingw32-windres -O coff setup.rc -o setup.res.o
x86_64-w64-mingw32-g++ -std=c++17 -O2 -Wall -Wno-missing-field-initializers -municode -mwindows -static -static-libgcc -static-libstdc++ \
  -DRYZON_SETUP_URL="L\"$URL\"" ryzon-setup.cpp setup.res.o -o ryzon-setup.exe \
  -lwinhttp -ladvapi32 -lshell32 -lshlwapi -lole32 -luuid -lwintrust -lgdi32 -luser32 -lcrypt32
x86_64-w64-mingw32-strip ryzon-setup.exe
rm -f setup.res.o
ls -l ryzon-setup.exe
