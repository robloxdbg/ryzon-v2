#!/bin/sh
# Builds studio_rcc.dll and studio_rcc_inject.exe with llvm-mingw (set LLVM_MINGW to its bin folder).
# Needs the pinned Luau source (../fetch-luau.ps1) and the signer in ../luauc/signer. At run time the DLL loads
# signer/tables next to itself.
set -e
cd "$(dirname "$0")"
PATH="${LLVM_MINGW:?set LLVM_MINGW to llvm-mingw/bin}:$PATH"
L=../../reference/luau-0.742; S=../luauc/signer
mkdir -p obj
I="-I$L/Common/include -I$L/Ast/include -I$L/Bytecode/include -I$L/Compiler/include -I$S -I$S/include -I$S/vendor/blake3"
for f in $L/Common/src/*.cpp $L/Ast/src/*.cpp $L/Bytecode/src/*.cpp $L/Compiler/src/*.cpp $S/src/bits.cpp $S/src/solver.cpp $S/src/signer.cpp; do
  o=obj/$(basename "$(dirname "$(dirname "$f")")")_$(basename "$f" .cpp).o
  [ -f "$o" ] || clang++ -O2 -std=c++20 -DNDEBUG $I -c "$f" -o "$o"
done
for f in $S/vendor/blake3/blake3.c $S/vendor/blake3/blake3_dispatch.c $S/vendor/blake3/blake3_portable.c; do
  clang -O2 -DBLAKE3_NO_SSE2 -DBLAKE3_NO_SSE41 -DBLAKE3_NO_AVX2 -DBLAKE3_NO_AVX512 -c "$f" -o obj/$(basename "$f" .c).o
done
clang++ -O2 -std=c++20 -DNDEBUG $I -c studio_rcc.cpp -o obj/studio_rcc.o
clang++ -shared -static -o studio_rcc.dll obj/*.o
clang++ -O2 -std=c++20 -municode -static -o studio_rcc_inject.exe inject.cpp
echo built studio_rcc.dll studio_rcc_inject.exe
