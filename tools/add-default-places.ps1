                                                                                                       
                                                                                                        
                                                                                                                   
                                                                             
                                                                                                                  
                                                                                                                 
param(
    [string]$Root = (Split-Path $PSScriptRoot),
    [string]$PgBin, [int]$PgPort = 5433, [string]$PgPassword,
    [string]$Creator                                                                                             
)
$ErrorActionPreference = 'Stop'
$list = Join-Path $Root 'places-default\places.json'
if (-not (Test-Path $list)) { return }
$env:PGPASSWORD = $PgPassword
function Invoke-Sql([string]$sql) {
                                                                                    
    $file = [IO.Path]::GetTempFileName()
    [IO.File]::WriteAllText($file, $sql, (New-Object Text.UTF8Encoding $false))
    try { $out = & "$PgBin\psql.exe" -h 127.0.0.1 -p $PgPort -U postgres -d rbx -tA -q -v ON_ERROR_STOP=1 -f $file }
    finally { Remove-Item $file }
    if ($LASTEXITCODE) { throw "psql failed: $sql" }
    "$out".Trim()
}
function Quote([string]$s) { "'" + $s.Replace("'", "''") + "'" }

                                                                         
if ((Invoke-Sql "select to_regclass('public.experiences') is not null") -ne 't') { Write-Host 'default places: database not migrated yet; skipped'; return }
$owner = if ($Creator) { Invoke-Sql "select ""Id"" from users where lower(""Username"") = lower($(Quote $Creator))" }
         else { Invoke-Sql 'select coalesce((select min("Id") from users where "Source" <> 1), (select min("Id") from users))' }
if (-not $owner) { Write-Host 'default places: no accounts yet; skipped'; return }

$uploads = Join-Path $Root 'server\uploads'
$script:assigned = $false
foreach ($p in (Get-Content $list -Raw | ConvertFrom-Json)) {
    $src = Join-Path $Root "places-default\$($p.file)"
    if (-not (Test-Path $src)) { Write-Warning "default places: $($p.file) is missing"; continue }
    $wanted = if ($p.placeId) { [long]$p.placeId } else { $null }
    $id = Invoke-Sql "select ""Id"" from experiences where ""Name"" = $(Quote $p.name)"
    if (-not $id) {
        $genre = if ($p.genre) { Quote $p.genre } else { 'null' }
        $max = if ($p.maxPlayers) { [int]$p.maxPlayers } else { 30 }
        $cols = '"Name","Description","CreatorType","CreatorTargetId","IsPublic","MaxPlayers","Visits","CreatedAt","UpdatedAt","Source","Genre"'
        $vals = "$(Quote $p.name), $(Quote ([string]$p.description)), 1, $owner, true, $max, 0, now(), now(), 2, $genre"
        if ($wanted) { $cols = '"RootPlaceId",' + $cols; $vals = "$wanted, $vals"; $script:assigned = $true }
                                                                                    
        $id = Invoke-Sql "insert into experiences ($cols) values ($vals) returning ""Id"""
        $id = ($id -split "`n")[0].Trim()
        Write-Host "default places: added '$($p.name)' as experience $id$(if ($wanted) { " at place $wanted" })"
    }
    elseif ($wanted) {
        $current = Invoke-Sql "select ""RootPlaceId"" from experiences where ""Id"" = $id"
        if ([long]$current -ne $wanted) {
            $taken = Invoke-Sql "select ""Id"" from experiences where ""RootPlaceId"" = $wanted and ""Id"" <> $id"
            if ($taken) { Write-Warning "default places: place $wanted already belongs to experience $taken; '$($p.name)' keeps $current" }
            else {
                Invoke-Sql "update experiences set ""RootPlaceId"" = $wanted, ""UpdatedAt"" = now() where ""Id"" = $id" | Out-Null
                $script:assigned = $true
                Write-Host "default places: '$($p.name)' (experience $id) is place $wanted (was $current)"
            }
        }
    }
    $placeFile = Join-Path $uploads "places\$id\v1.rbxlx"
    $data = Join-Path $uploads "creator\$id.json"
    if ((Test-Path $placeFile) -and (Test-Path $data)) { continue }

                                                                                                  
    $xml = [IO.Path]::ChangeExtension($src, '.rbxlx')
    $head = [byte[]]::new(8); $fs = [IO.File]::OpenRead($src); [void]$fs.Read($head, 0, 8); $fs.Close()
    if ([Text.Encoding]::ASCII.GetString($head) -ne '<roblox!') { $xml = $src }
    elseif (-not (Test-Path $xml) -or (Get-Item $xml).LastWriteTime -lt (Get-Item $src).LastWriteTime) {
        Write-Host "default places: converting $($p.file) to XML"
        node (Join-Path $Root 'render\src\place2xml.js') $src $xml
        if ($LASTEXITCODE) { throw "could not convert $src (run npm install in render\)" }
    }
    New-Item -ItemType Directory -Force (Split-Path $placeFile), (Split-Path $data) | Out-Null
    Copy-Item $xml $placeFile -Force
    $version = [ordered]@{ Number = 1; Bytes = (Get-Item $src).Length; UserId = [long]$owner; Created = (Get-Date).ToUniversalTime().ToString('o') }
    $json = [ordered]@{ Published = 1; Versions = @($version); GamePasses = @(); DeveloperProducts = @(); Bans = @()
        Activity = @([ordered]@{ UserId = [long]$owner; Action = 'Published version 1'; At = $version.Created }); SocialLinks = @(); Places = @(); PrivateServers = $false }
    [IO.File]::WriteAllText($data, ($json | ConvertTo-Json -Depth 5))
    Write-Host "default places: '$($p.name)' (experience $id) publishes $($p.file)"
}

                                                                                                                
if ($script:assigned) { Invoke-Sql 'select setval(''place_ids'', greatest(coalesce((select max("RootPlaceId") from experiences), 0), (select last_value from place_ids)))' | Out-Null }
