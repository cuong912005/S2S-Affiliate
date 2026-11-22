[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$taskRepository = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../..'))
$taskListener = Get-NetTCPConnection -LocalAddress 127.0.0.1 -LocalPort 18000 -State Listen -ErrorAction SilentlyContinue
if (-not $taskListener) {
    $taskReports = Join-Path $taskRepository 'artifacts/vps-status'
    New-Item -ItemType Directory -Path $taskReports -Force | Out-Null
    Start-Process -FilePath 'python.exe' -ArgumentList @('deploy/scripts/vps/manage.py', 'open-tunnel') `
        -WorkingDirectory $taskRepository -WindowStyle Hidden `
        -RedirectStandardOutput (Join-Path $taskReports 'tunnel.stdout.log') `
        -RedirectStandardError (Join-Path $taskReports 'tunnel.stderr.log') | Out-Null
    for ($taskAttempt = 0; $taskAttempt -lt 20; $taskAttempt++) {
        Start-Sleep -Milliseconds 500
        if (Get-NetTCPConnection -LocalAddress 127.0.0.1 -LocalPort 18000 -State Listen -ErrorAction SilentlyContinue) { break }
    }
}
Write-Host 'VPS application through encrypted SSH: http://127.0.0.1:18000'
