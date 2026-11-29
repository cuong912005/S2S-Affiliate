[CmdletBinding()]
param([switch]$CopyPassword)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Security
$taskRepository = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../..'))
$taskPath = Join-Path $taskRepository 'artifacts/vps-private/elk-account.dpapi'
$taskBytes = [Security.Cryptography.ProtectedData]::Unprotect(
    [IO.File]::ReadAllBytes($taskPath), $null, [Security.Cryptography.DataProtectionScope]::CurrentUser)
try {
    $taskAccount = [Text.Encoding]::UTF8.GetString($taskBytes) | ConvertFrom-Json
    Write-Host ('Kibana URL: ' + $taskAccount.url)
    Write-Host ('Kibana username: ' + $taskAccount.username)
    if ($CopyPassword) {
        Set-Clipboard -Value $taskAccount.password
        Write-Host 'Password copied to clipboard. It was not printed.'
    } else {
        Write-Host 'Use -CopyPassword to copy the password without printing it.'
    }
} finally {
    [Array]::Clear($taskBytes, 0, $taskBytes.Length)
}
