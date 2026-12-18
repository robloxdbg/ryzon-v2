                                                                                                            
                                                                                                              
param([string]$Domain = 'ryzon.wtf', [string]$Address = '127.0.0.1')
$ErrorActionPreference = 'Stop'
$subs = Get-Content (Join-Path $PSScriptRoot 'subdomains.txt') | ForEach-Object Trim | Where-Object { $_ }                                   
$names = @($Domain) + ($subs | ForEach-Object { "$_.$Domain" })
$hosts = "$env:SystemRoot\System32\drivers\etc\hosts"
$existing = Get-Content $hosts
$pattern = '^\s*\S+\s+(' + (($names | ForEach-Object { [regex]::Escape($_) }) -join '|') + ')\s*$'
$kept = $existing | Where-Object { $_ -notmatch $pattern -and $_ -ne "# $Domain (Ryzon)" }
Copy-Item $hosts "$hosts.bak-ryzon" -Force
$lines = @($kept) + @('', "# $Domain (Ryzon)") + ($names | ForEach-Object { "$Address`t$_" })
[IO.File]::WriteAllLines($hosts, $lines)
ipconfig /flushdns | Out-Null
Write-Host "hosts: $($names.Count) names for $Domain -> $Address (backup at $hosts.bak-ryzon)"
