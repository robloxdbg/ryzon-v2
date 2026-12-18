                                                                                                              
                                                                                  
param([switch]$Quiet)
$ErrorActionPreference = 'Stop'
$dest = $PSScriptRoot
$list = Join-Path $dest 'files.txt'
if (-not (Test-Path -LiteralPath $list)) {
    Write-Host 'Nothing to uninstall here: this script belongs in the installed folder.'
    if (-not $Quiet) { Read-Host 'Press Enter to close' | Out-Null }
    return
}
try {
    Get-Process -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path.StartsWith("$dest\", 'OrdinalIgnoreCase') } |
        ForEach-Object { Stop-Process -Id $_.Id -Force; $_.WaitForExit(10000) | Out-Null }

    $files = Get-Content -LiteralPath $list -Encoding UTF8
    foreach ($relative in $files) {
        if (-not $relative -or $relative.Contains('..') -or [IO.Path]::IsPathRooted($relative)) { continue }
        $path = Join-Path $dest $relative
        if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path -Force }
    }
    $profileDir = Join-Path $dest 'RobloxPlayerBeta.exe.WebView2'
    if (Test-Path -LiteralPath $profileDir) { Remove-Item -LiteralPath $profileDir -Recurse -Force }
                                               
    Get-ChildItem -LiteralPath $dest -Recurse -Directory -Force | Sort-Object { $_.FullName.Length } -Descending |
        Where-Object { -not (Get-ChildItem -LiteralPath $_.FullName -Force) } | ForEach-Object { Remove-Item -LiteralPath $_.FullName -Force }

    $menu = Join-Path ([Environment]::GetFolderPath('Programs')) 'Ryzon Player'
    if (Test-Path -LiteralPath $menu) { Remove-Item -LiteralPath $menu -Recurse -Force }
    $desktop = Join-Path ([Environment]::GetFolderPath('Desktop')) 'Ryzon Player.lnk'
    if (Test-Path -LiteralPath $desktop) { Remove-Item -LiteralPath $desktop -Force }

    $protocolKey = 'HKCU:\Software\Classes\ryzonx-player'
    $command = (Get-ItemProperty -Path "$protocolKey\shell\open\command" -ErrorAction SilentlyContinue).'(default)'
    if ($command -and $command.Contains("$dest\")) { Remove-Item -Path $protocolKey -Recurse -Force }
    Remove-Item -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\RyzonPlayer' -Recurse -Force -ErrorAction SilentlyContinue

    foreach ($folder in @($dest, (Split-Path $dest))) {
        if ((Test-Path -LiteralPath $folder) -and -not (Get-ChildItem -LiteralPath $folder -Force)) {
            Remove-Item -LiteralPath $folder -Force -ErrorAction SilentlyContinue
        }
    }
    if (Test-Path -LiteralPath $dest) { Write-Host "Uninstalled. Files that were not installed by the setup remain in $dest" }
    else { Write-Host 'Ryzon Player was uninstalled.' }
} catch {
    Write-Host "Uninstall failed: $($_.Exception.Message)" -ForegroundColor Red
}
if (-not $Quiet) { Read-Host 'Press Enter to close' | Out-Null }
