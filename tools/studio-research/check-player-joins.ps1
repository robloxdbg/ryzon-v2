[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$LogPath,
    [switch]$Follow
)
$ErrorActionPreference = 'Stop'
$last = ''
do {
    $connections = @{}
    $runId = $null
    $started = $false
    $stopped = $false
    $stream = [IO.File]::Open($LogPath, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
    $reader = New-Object IO.StreamReader($stream)
    try { $lines = $reader.ReadToEnd() -split "\r?\n" } finally { $reader.Dispose() }
    foreach ($line in $lines) {
        if (-not $line.Trim()) { continue }
        try { $entry = $line | ConvertFrom-Json } catch { continue } # A writer may be midway through a line.
        if ($entry.stage -eq 'server_started') { $started = $true; $runId = $entry.runId }
        if ($entry.stage -eq 'server_stopped') { $stopped = $true }
        if ($entry.connection -eq 'server' -or -not $entry.connection) { continue }
        if (-not $connections.ContainsKey($entry.connection)) {
            $connections[$entry.connection] = @{ admitted = $false; replication = $false; physics = $false; connected = $false }
        }
        $state = $connections[$entry.connection]
        switch ($entry.stage) {
            'transport_connected' { $state.connected = $true }
            'player_admitted' { $state.admitted = $true }
            'join_replication_sent' { $state.replication = $true }
            'client_physics_received' { $state.physics = $true }
        }
    }
    $states = @($connections.Values)
    $result = [ordered]@{
        runId = $runId
        serverStarted = $started
        serverStopped = $stopped
        transportConnections = @($states | Where-Object { $_.connected }).Count
        authenticatedAdmissions = @($states | Where-Object { $_.admitted }).Count
        replicationSentAfterAdmission = @($states | Where-Object { $_.admitted -and $_.replication }).Count
        clientPhysicsAfterAdmission = @($states | Where-Object { $_.admitted -and $_.physics }).Count
        renderedGameplayVerified = $false # Server logs cannot establish that a game window rendered.
    }
    $output = $result | ConvertTo-Json -Compress
    if ($output -ne $last) { Write-Output $output; $last = $output }
    if ($Follow) { Start-Sleep -Seconds 2 }
} while ($Follow)
