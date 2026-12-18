                                                                                                                      
                                                                                                                       
                                                                                                     
                                                                                                                     
                                  
                                                                                                                            
param([string[]]$Domains = @('ryzon.wtf'), [switch]$Trust, [switch]$Force)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$dir = Join-Path $root '.secrets\tls'; New-Item -ItemType Directory -Force $dir | Out-Null
$pfx = Join-Path $dir 'site.pfx'; $pwFile = "$pfx.password"; $cer = Join-Path $dir 'site.cer'
$names = @($Domains | Where-Object { $_ } | ForEach-Object { $_, "*.$_" }) + 'localhost'
                                                                                                                         
                                                                                                                           
$subs = Get-Content (Join-Path $PSScriptRoot 'subdomains.txt') | ForEach-Object Trim | Where-Object { $_ }
$names += @($Domains | Where-Object { $_ } | ForEach-Object { $d = $_; "$d."; $subs | ForEach-Object { "$_.$d." } })
                                                                                                      
$names += @($Domains | Where-Object { $_ } | ForEach-Object { $d = $_; $subs | Where-Object { $_.Contains('.') } | ForEach-Object { "$_.$d" } })

$current = $null
if ((Test-Path $pfx) -and (Test-Path $pwFile) -and -not $Force) {
    $current = New-Object Security.Cryptography.X509Certificates.X509Certificate2($pfx, (Get-Content $pwFile -Raw).Trim())
    $san = @($current.DnsNameList | ForEach-Object { $_.Unicode })                                                
    $missing = $names | Where-Object { $san -notcontains $_ }
    if ($missing -or $current.NotAfter -lt (Get-Date).AddDays(30)) { $current = $null }
}
if (-not $current) {
    $dns = ($names | ForEach-Object { "dns=$_" }) -join '&'
    $cert = New-SelfSignedCertificate -Subject "CN=$($Domains[0]) (Ryzon local)" -FriendlyName 'Ryzon local site' `
        -TextExtension @("2.5.29.17={text}$dns&ipaddress=127.0.0.1", '2.5.29.19={critical}{text}ca=false') `
        -KeyAlgorithm RSA -KeyLength 2048 -HashAlgorithm SHA256 -KeyExportPolicy Exportable -NotAfter (Get-Date).AddYears(5) `
        -KeyUsage DigitalSignature, KeyEncipherment -CertStoreLocation 'Cert:\CurrentUser\My'
    $bytes = New-Object byte[] 18; [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
    $password = [Convert]::ToBase64String($bytes) -replace '[+/=]', 'x'
    Export-PfxCertificate -Cert $cert -FilePath $pfx -Password (ConvertTo-SecureString $password -AsPlainText -Force) | Out-Null
    [IO.File]::WriteAllText($pwFile, $password)
    Export-Certificate -Cert $cert -FilePath $cer | Out-Null
    Remove-Item "Cert:\CurrentUser\My\$($cert.Thumbprint)"                                      
    $current = $cert
    Write-Host "HTTPS certificate made for $($Domains -join ', ') and their subdomains, $($names.Count) names ($($cert.Thumbprint))"
}
                                                                                                
                                                                                                                         
foreach ($bundle in @('Client', '2026EStudio') | ForEach-Object { Join-Path (Split-Path $root) "$_\ssl\cacert.pem" }) {
    if (-not (Test-Path $bundle)) { continue }
    $text = [IO.File]::ReadAllText($bundle)
    if (-not $text.Contains("sha1 $($current.Thumbprint)")) {
        if (-not (Test-Path "$bundle.backup")) { Copy-Item $bundle "$bundle.backup" }
        $text = [regex]::Replace($text, '\n# Ryzon local site [^\n]*\n-----BEGIN CERTIFICATE-----[\s\S]*?-----END CERTIFICATE-----\n', "`n")
        $b64 = ([Convert]::ToBase64String($current.RawData) -split '(.{64})' | Where-Object { $_ }) -join "`n"
        $text = $text.TrimEnd("`n") + "`n`n# Ryzon local site ($($current.Subject)) sha1 $($current.Thumbprint)`n-----BEGIN CERTIFICATE-----`n$b64`n-----END CERTIFICATE-----`n"
        [IO.File]::WriteAllText($bundle, $text)
        Write-Host "HTTPS certificate added to the game client's CA bundle ($bundle)"
    }
}
if ($Trust) {
    Get-ChildItem Cert:\LocalMachine\Root | Where-Object { $_.Subject -like '*(Ryzon local)*' -and $_.Thumbprint -ne $current.Thumbprint } | Remove-Item
    if (-not (Test-Path "Cert:\LocalMachine\Root\$($current.Thumbprint)")) {
        if (-not (Test-Path $cer)) { [IO.File]::WriteAllBytes($cer, $current.Export('Cert')) }
        Import-Certificate -FilePath $cer -CertStoreLocation Cert:\LocalMachine\Root | Out-Null
        Write-Host 'HTTPS certificate trusted (Local Machine > Trusted Root Certification Authorities)'
    }
} elseif (-not (Test-Path "Cert:\LocalMachine\Root\$($current.Thumbprint)")) {
    Write-Warning "the HTTPS certificate is not trusted yet: run tools\make-local-tls.ps1 -Trust as administrator"
}
