                                                                                  
                                                                                  
param([switch]$Quiet)
$ErrorActionPreference = 'Stop'
$source = Join-Path $PSScriptRoot 'client'
$dest = Join-Path $env:LOCALAPPDATA 'Ryzon\Player'
$uninstallKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\RyzonPlayer'
$protocolKey = 'HKCU:\Software\Classes\ryzonx-player'
try {
    if (-not (Test-Path (Join-Path $source 'RobloxPlayerBeta.exe'))) {
        throw "The 'client' folder is missing. Extract the whole zip first, then run Install.cmd."
    }
                                                                        
    if (Test-Path (Join-Path $dest 'uninstall.ps1')) { & (Join-Path $dest 'uninstall.ps1') -Quiet }

    Write-Host "Installing to $dest ..."
    New-Item -ItemType Directory -Force $dest | Out-Null
    $root = (Resolve-Path -LiteralPath $source).Path
    $files = Get-ChildItem -LiteralPath $root -Recurse -File -Force
    $installed = foreach ($file in $files) {
        $relative = $file.FullName.Substring($root.Length + 1)
        $target = Join-Path $dest $relative
        [IO.Directory]::CreateDirectory((Split-Path $target)) | Out-Null
        Copy-Item -LiteralPath $file.FullName -Destination $target -Force
        Unblock-File -LiteralPath $target
        $relative
    }
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'uninstall.ps1') -Destination $dest -Force
                                                           
    @($installed) + 'uninstall.ps1' + 'files.txt' | Set-Content -LiteralPath (Join-Path $dest 'files.txt') -Encoding UTF8

    $launcher = Join-Path $dest 'launcherthingy.exe'
    $icon = Join-Path $dest 'ryzon.ico'
    $menu = Join-Path ([Environment]::GetFolderPath('Programs')) 'Ryzon Player'
    New-Item -ItemType Directory -Force $menu | Out-Null
    $shell = New-Object -ComObject WScript.Shell
    $uninstallArgs = "-NoProfile -ExecutionPolicy Bypass -File `"$dest\uninstall.ps1`""
    foreach ($spec in @(
            @((Join-Path $menu 'Ryzon Player.lnk'), $launcher, ''),
            @((Join-Path ([Environment]::GetFolderPath('Desktop')) 'Ryzon Player.lnk'), $launcher, ''),
            @((Join-Path $menu 'Uninstall Ryzon Player.lnk'), 'powershell.exe', $uninstallArgs))) {
        $link = $shell.CreateShortcut($spec[0])
        $link.TargetPath = $spec[1]; $link.Arguments = $spec[2]; $link.IconLocation = "$icon,0"
        if ($spec[1] -eq $launcher) { $link.WorkingDirectory = $dest }
        $link.Save()
    }

                                                                   
    New-Item -Path "$protocolKey\shell\open\command" -Force | Out-Null
    Set-ItemProperty -Path $protocolKey -Name '(default)' -Value 'URL:Ryzon Player'
    Set-ItemProperty -Path $protocolKey -Name 'URL Protocol' -Value ''
    Set-ItemProperty -Path "$protocolKey\shell\open\command" -Name '(default)' -Value "`"$launcher`" `"%1`""

                                  
    New-Item -Path $uninstallKey -Force | Out-Null
    $size = [int](($files | Measure-Object Length -Sum).Sum / 1KB)
    $values = @{ DisplayName = 'Ryzon Player'; DisplayVersion = '1.0'; Publisher = 'ryzonx.xyz'; InstallLocation = $dest
        DisplayIcon = $icon; UninstallString = "powershell.exe $uninstallArgs"; QuietUninstallString = "powershell.exe $uninstallArgs -Quiet" }
    foreach ($name in $values.Keys) { Set-ItemProperty -Path $uninstallKey -Name $name -Value $values[$name] }
    foreach ($pair in @(@('EstimatedSize', $size), @('NoModify', 1), @('NoRepair', 1))) {
        New-ItemProperty -Path $uninstallKey -Name $pair[0] -Value $pair[1] -PropertyType DWord -Force | Out-Null
    }

    $webview = 'Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}'
    if (-not (@("HKLM:\SOFTWARE\WOW6432Node\$webview", "HKLM:\SOFTWARE\$webview", "HKCU:\Software\$webview") | Where-Object { Test-Path $_ })) {
        $setup = Join-Path $dest 'WebView2RuntimeInstaller\MicrosoftEdgeWebview2Setup.exe'
        $signature = if (Test-Path -LiteralPath $setup) { Get-AuthenticodeSignature -LiteralPath $setup }
        if ($signature -and $signature.Status -eq 'Valid' -and $signature.SignerCertificate.Subject -match 'O=Microsoft Corporation') {
            Write-Host 'Installing the Microsoft Edge WebView2 Runtime ...'
            Start-Process -FilePath $setup -ArgumentList '/silent', '/install' -Wait
        } else {
            Write-Warning 'Microsoft Edge WebView2 Runtime was not found. Install it from Microsoft if the player does not open.'
        }
    }
    Write-Host 'Done. Start "Ryzon Player" from the desktop or the Start menu.'
    $code = 0
} catch {
    Write-Host "Install failed: $($_.Exception.Message)" -ForegroundColor Red
    $code = 1
}
if (-not $Quiet) { Read-Host 'Press Enter to close' | Out-Null }
exit $code
