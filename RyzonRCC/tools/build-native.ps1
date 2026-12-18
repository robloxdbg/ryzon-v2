param(
    [Parameter(Mandatory)][ValidateSet('Compiler', 'Vm')][string]$Target,
    [string]$ToolchainRoot = $env:RYZON_LLVM_MINGW_ROOT,
    [string]$OutputDirectory
)

$ErrorActionPreference = 'Stop'
if (!$ToolchainRoot) {
    throw 'Set RYZON_LLVM_MINGW_ROOT to an LLVM-MinGW toolchain directory, or use build.cmd with Visual Studio C++ tools.'
}
$compiler = Join-Path $ToolchainRoot 'bin\clang++.exe'
if (!(Test-Path -LiteralPath $compiler)) { throw "Compiler missing at $compiler" }
$luau = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\reference\luau-0.742'))
$marker = Join-Path $luau '.source-commit'
if (!(Test-Path -LiteralPath $marker) -or [IO.File]::ReadAllText($marker).Trim() -ne '8387cfb461b38ce09e37c1e4c2811538ef1bf5cb') {
    throw 'Run tools/fetch-luau.ps1 to obtain the pinned Luau 0.742 source first.'
}

$folder = if ($Target -eq 'Compiler') { 'luauc' } else { 'luauvm' }
if (!$OutputDirectory) { $OutputDirectory = Join-Path $PSScriptRoot $folder }
New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null
$arguments = @('-std=c++20', '-O2', '-DNDEBUG', '-static')
$sources = @()
foreach ($component in @('Common', 'Ast', 'Bytecode', 'Compiler')) {
    $arguments += '-I' + (Join-Path $luau "$component\include")
    $sources += Get-ChildItem -LiteralPath (Join-Path $luau "$component\src") -Filter '*.cpp' | Select-Object -ExpandProperty FullName
}

if ($Target -eq 'Compiler') {
    $signer = Join-Path $PSScriptRoot 'luauc\signer'
    foreach ($directory in @($signer, "$signer\include", "$signer\vendor\blake3")) { $arguments += '-I' + $directory }
    $definitions = @('SSE2', 'SSE41', 'AVX2', 'AVX512') | ForEach-Object { '-DBLAKE3_NO_' + $_ }
    $arguments += $definitions
    $sources += Join-Path $PSScriptRoot 'luauc\ryzon-luauc.cpp'
    foreach ($file in @('bits.cpp', 'solver.cpp', 'signer.cpp')) { $sources += Join-Path $signer "src\$file" }
    $objects = Join-Path $PSScriptRoot 'luauc\obj'
    New-Item -ItemType Directory -Force -Path $objects | Out-Null
    $cCompiler = Join-Path $ToolchainRoot 'bin\clang.exe'
    foreach ($file in @('blake3.c', 'blake3_dispatch.c', 'blake3_portable.c')) {
        $source = Join-Path $signer "vendor\blake3\$file"
        $object = Join-Path $objects ($file + '.obj')
        & $cCompiler '-std=c11' '-O2' @definitions '-c' $source '-o' $object
        if ($LASTEXITCODE -ne 0) { throw "Failed to build $file" }
        $sources += $object
    }
    $output = Join-Path $OutputDirectory 'ryzon-luauc.exe'
} else {
    $arguments += @('-shared', ('-I' + (Join-Path $luau 'VM\include')), ('-I' + (Join-Path $luau 'VM\src')))
    $sources += Get-ChildItem -LiteralPath (Join-Path $luau 'VM\src') -Filter '*.cpp' | Select-Object -ExpandProperty FullName
    $sources += Join-Path $PSScriptRoot 'luauvm\ryzon-luau.cpp'
    $objects = Join-Path $PSScriptRoot 'luauvm\obj'
    New-Item -ItemType Directory -Force -Path $objects | Out-Null
    $exports = Join-Path $objects 'exports.h'
    [IO.File]::WriteAllLines($exports, @('#define LUA_API extern "C" __declspec(dllexport)', '#define LUACODE_API extern "C" __declspec(dllexport)'))
    $arguments += @('-include', $exports)
    $output = Join-Path $OutputDirectory 'ryzon-luau.dll'
}

& $compiler @arguments @sources '-o' $output
if ($LASTEXITCODE -ne 0) { throw "Native $Target build failed with exit code $LASTEXITCODE" }
Write-Output "Built $output from pinned Luau 0.742 source"
