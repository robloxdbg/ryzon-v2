#!/usr/bin/env bash
set -euo pipefail

here="$(cd "$(dirname "$0")" && pwd)"
commit=8387cfb461b38ce09e37c1e4c2811538ef1bf5cb
hash=09284ce7c2d51ada45026fe5449bea93c2a6125f0e865fdc2df62dcbe7eb838f
reference="$here/../reference"
luau="$reference/luau-0.742"
out="${1:-}"

if [ ! -f "$luau/.source-commit" ] || [ "$(tr -d '\r\n ' < "$luau/.source-commit")" != "$commit" ]; then
    [ -e "$luau" ] && { echo "$luau exists but is not the pinned revision" >&2; exit 1; }
    mkdir -p "$reference"
    archive="$reference/luau-$commit.zip"
    [ -f "$archive" ] || curl -fsSL "https://codeload.github.com/luau-lang/luau/zip/$commit" -o "$archive"
    echo "$hash  $archive" | sha256sum -c --quiet - || { echo "Luau archive checksum mismatch" >&2; exit 1; }
    staging="$(mktemp -d "$reference/.fetch-XXXXXX")"
    unzip -q "$archive" -d "$staging"
    mv "$staging/luau-$commit" "$luau"
    rmdir "$staging"
    printf '%s' "$commit" > "$luau/.source-commit"
fi

flags=(-std=c++20 -O2 -DNDEBUG -fPIC)
includes=(-I"$luau/Common/include" -I"$luau/Ast/include" -I"$luau/Bytecode/include" -I"$luau/Compiler/include")
common_sources=("$luau"/Common/src/*.cpp "$luau"/Ast/src/*.cpp "$luau"/Bytecode/src/*.cpp "$luau"/Compiler/src/*.cpp)
jobs="$(nproc 2>/dev/null || echo 2)"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

compile() { # compile <object dir> <cpp|c> <sources...>; uses ${flags[@]} and ${extra[@]}
    local dir="$1" lang="$2"; shift 2
    mkdir -p "$dir"
    local running=0 src obj
    for src in "$@"; do
        obj="$dir/$(printf '%s' "$src" | md5sum | cut -c1-8)_$(basename "$src").o"
        if [ "$lang" = c ]; then
            gcc -std=c11 -O2 -fPIC -DBLAKE3_NO_SSE2 -DBLAKE3_NO_SSE41 -DBLAKE3_NO_AVX2 -DBLAKE3_NO_AVX512 -c "$src" -o "$obj" &
        else
            g++ "${flags[@]}" "${extra[@]}" -c "$src" -o "$obj" &
        fi
        running=$((running + 1))
        if [ "$running" -ge "$jobs" ]; then wait -n; running=$((running - 1)); fi
    done
    while [ "$running" -gt 0 ]; do wait -n; running=$((running - 1)); done
}

signer="$here/luauc/signer"
extra=("${includes[@]}" -I"$signer" -I"$signer/include" -I"$signer/vendor/blake3" -DBLAKE3_NO_SSE2 -DBLAKE3_NO_SSE41 -DBLAKE3_NO_AVX2 -DBLAKE3_NO_AVX512)
compile "$work/luauc" cpp "${common_sources[@]}" "$here/luauc/ryzon-luauc.cpp" "$signer/src/bits.cpp" "$signer/src/solver.cpp" "$signer/src/signer.cpp"
compile "$work/luauc" c "$signer/vendor/blake3/blake3.c" "$signer/vendor/blake3/blake3_dispatch.c" "$signer/vendor/blake3/blake3_portable.c"
compiler_out="${out:-$here/luauc}"
mkdir -p "$compiler_out"
g++ -O2 "$work"/luauc/*.o -o "$compiler_out/ryzon-luauc"
echo "built $compiler_out/ryzon-luauc"

extra=("${includes[@]}" -I"$luau/VM/include" -I"$luau/VM/src" '-DLUA_API=extern "C" __attribute__((visibility("default")))' '-DLUACODE_API=extern "C" __attribute__((visibility("default")))')
compile "$work/luauvm" cpp "${common_sources[@]}" "$luau"/VM/src/*.cpp "$here/luauvm/ryzon-luau.cpp"
vm_out="${out:-$here/luauvm}"
mkdir -p "$vm_out"
g++ -shared -O2 "$work"/luauvm/*.o -o "$vm_out/libryzon-luau.so"
echo "built $vm_out/libryzon-luau.so"
