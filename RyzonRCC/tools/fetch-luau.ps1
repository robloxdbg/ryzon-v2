param([string]$ArchivePath)

$ErrorActionPreference = 'Stop'
$commit = '8387cfb461b38ce09e37c1e4c2811538ef1bf5cb'
$expectedHash = '09284ce7c2d51ada45026fe5449bea93c2a6125f0e865fdc2df62dcbe7eb838f'
$reference = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\reference'))
$destination = Join-Path $reference 'luau-0.742'
$marker = Join-Path $destination '.source-commit'
if (Test-Path -LiteralPath $destination) {
    if (!(Test-Path -LiteralPath $marker) -or [IO.File]::ReadAllText($marker).Trim() -ne $commit) {
        throw 'Existing Luau source does not identify the pinned revision. Preserve it and provide the pinned source in reference/luau-0.742.'
    }
    Write-Output "Pinned Luau source already available at $destination"
    return
}

New-Item -ItemType Directory -Force -Path $reference | Out-Null
if (!$ArchivePath) {
    $ArchivePath = Join-Path $reference "luau-$commit.zip"
    if (!(Test-Path -LiteralPath $ArchivePath)) {
        Invoke-WebRequest -UseBasicParsing -Uri "https://codeload.github.com/luau-lang/luau/zip/$commit" -OutFile $ArchivePath
    }
}
if ((Get-FileHash -LiteralPath $ArchivePath -Algorithm SHA256).Hash -ne $expectedHash) {
    throw 'Luau source archive checksum does not match the pinned revision.'
}

Add-Type -AssemblyName System.IO.Compression.FileSystem
$staging = Join-Path $reference ('.fetch-' + [guid]::NewGuid().ToString('N'))
[IO.Compression.ZipFile]::ExtractToDirectory((Resolve-Path -LiteralPath $ArchivePath).Path, $staging)
$source = Join-Path $staging "luau-$commit"
if (![IO.Path]::GetFullPath($source).StartsWith($reference + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Source directory is outside the reference workspace.'
}
if (!(Test-Path -LiteralPath (Join-Path $source 'Compiler\include\Luau\Compiler.h'))) {
    throw 'Pinned archive does not contain the expected compiler source.'
}
Move-Item -LiteralPath $source -Destination $destination
[IO.File]::WriteAllText($marker, $commit)
Remove-Item -LiteralPath $staging
Write-Output "Verified Luau 0.742 source at $destination"
