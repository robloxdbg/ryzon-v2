param(
    [Parameter(Mandatory)][string]$MetadataPath,
    [Parameter(Mandatory)][string]$InstallerPath,
    [Parameter(Mandatory)][string]$OutputPath,
    [string]$SignToolPath,
    [string]$SigningLibraryPath = (Join-Path $env:LOCALAPPDATA 'Microsoft\MicrosoftArtifactSigningClientTools\Azure.CodeSigning.Dlib.dll')
)

$ErrorActionPreference = 'Stop'
$installer = (Resolve-Path -LiteralPath $InstallerPath).Path
$metadataFile = (Resolve-Path -LiteralPath $MetadataPath).Path
$metadata = Get-Content -LiteralPath $metadataFile -Raw | ConvertFrom-Json
foreach ($field in @('Endpoint', 'CodeSigningAccountName', 'CertificateProfileName')) {
    if (!$metadata.$field) { throw "Signing metadata is missing $field" }
}
if (!$SignToolPath) {
    $sdk = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\bin'
    $SignToolPath = Get-ChildItem -LiteralPath $sdk -Directory |
        Sort-Object Name -Descending |
        ForEach-Object { Join-Path $_.FullName 'x64\signtool.exe' } |
        Where-Object { Test-Path -LiteralPath $_ } |
        Select-Object -First 1
}
if (!$SignToolPath -or !(Test-Path -LiteralPath $SignToolPath)) { throw 'Install Microsoft Artifact Signing Client Tools to provide SignTool.' }
if (!(Test-Path -LiteralPath $SigningLibraryPath)) { throw 'Microsoft Artifact Signing client library is missing.' }

$output = [IO.Path]::GetFullPath($OutputPath)
if ($output -eq $installer) { throw 'Choose a separate output file so the input installer is preserved.' }
if (Test-Path -LiteralPath $output) { throw 'Output file already exists. Choose a new output path.' }
$directory = [IO.Path]::GetDirectoryName($output)
New-Item -ItemType Directory -Force -Path $directory | Out-Null
$temporary = Join-Path $directory ('.signing-' + [guid]::NewGuid().ToString('N') + '.exe')
try {
    Copy-Item -LiteralPath $installer -Destination $temporary
    & $SignToolPath sign /fd SHA256 /tr 'http://timestamp.acs.microsoft.com' /td SHA256 /dlib $SigningLibraryPath /dmdf $metadataFile $temporary
    if ($LASTEXITCODE -ne 0) { throw "Artifact Signing failed with exit code $LASTEXITCODE" }
    & $SignToolPath verify /pa /all $temporary
    if ($LASTEXITCODE -ne 0) { throw 'SignTool could not verify the signed installer.' }
    $signature = Get-AuthenticodeSignature -LiteralPath $temporary
    if ($signature.Status -ne 'Valid') { throw "Windows signature verification returned $($signature.Status)" }
    Move-Item -LiteralPath $temporary -Destination $output
    Write-Output "Signed and verified $output"
}
finally {
    if (Test-Path -LiteralPath $temporary) { Remove-Item -LiteralPath $temporary }
}
