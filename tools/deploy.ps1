$ErrorActionPreference='Continue'
$src='C:\ryzon-local\staging\site-fix'
$dst='C:\ryzon-local\api-rel'
schtasks /end /tn ryzon-api | Out-Null
for($i=0;$i -lt 25;$i++){
  $p = Get-CimInstance Win32_Process -Filter "Name='dotnet.exe'" | Where-Object { $_.CommandLine -match 'Rbx\.Api' }
  if(-not $p){ break }
  $p | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
  Start-Sleep -Milliseconds 800
}
"stopped_after=" + $i
                                                                                                             
                                                                                                       
schtasks /end /tn ryzon-rcc 2>$null | Out-Null
schtasks /change /tn ryzon-rcc /disable 2>$null | Out-Null
Get-CimInstance Win32_Process -Filter "Name='RyzonRccService.exe'" | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue; "stopped game server " + $_.ProcessId }
Start-Sleep 2
                                                                                                 
$rcc = Join-Path (Split-Path $PSScriptRoot) 'RyzonRCC'
& C:\dotnet\dotnet.exe build $rcc -c Release -nologo -v q | Select-Object -Last 2
"rcc_build_exit=$LASTEXITCODE"
$rccExe = Join-Path $rcc 'bin\Release\net8.0\RyzonRCCService.exe'
if ((Test-Path $rccExe) -and -not (Test-Path (Join-Path $rcc 'keys\server.pub'))) { & $rccExe --genkeys }
$out = robocopy $src $dst /E /XF appsettings.json web.config /NFL /NDL /NJH /NP /R:3 /W:2
"copy_exit=$LASTEXITCODE"
($out | Select-String 'ERROR|Rbx.Api.dll') | Select-Object -First 3 | ForEach-Object { "  " + $_.Line.Trim() }
$s = (Get-FileHash "$src\Rbx.Api.dll" -Algorithm SHA256).Hash
$d = (Get-FileHash "$dst\Rbx.Api.dll" -Algorithm SHA256).Hash
"match=" + ($s -eq $d) + " dst_mtime=" + (Get-Item "$dst\Rbx.Api.dll").LastWriteTime
schtasks /run /tn ryzon-api | Out-Null
for($i=0;$i -lt 60;$i++){ if((curl.exe -s -m 2 http://127.0.0.1:12000/health) -match 'ok'){ break }; Start-Sleep 1 }
"health=" + (curl.exe -s -m 5 http://127.0.0.1:12000/health)
$proc = Get-CimInstance Win32_Process -Filter "Name='dotnet.exe'" | Where-Object { $_.CommandLine -match 'Rbx.Api' }
$proc | ForEach-Object { "pid=" + $_.ProcessId + " started=" + $_.CreationDate }
