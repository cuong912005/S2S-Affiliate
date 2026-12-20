[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [ValidateSet('advertiser', 'publisher')]
    [string]$Role,
    [switch]$CopyPassword
)

$ErrorActionPreference = 'Stop'
$managementScript = Join-Path $PSScriptRoot 'manage.py'
$result = & python $managementScript run --public-output --timeout 30 --command 'cat /opt/s2s/private/demo-seed-accounts.json; echo'
if ($LASTEXITCODE -ne 0) {
    throw 'Unable to read demo accounts from the VPS.'
}
$accounts = ($result | Select-Object -First 1) | ConvertFrom-Json
$account = $accounts.$Role
Write-Host ('Demo username: ' + $account.email)
if ($CopyPassword) {
    Set-Clipboard -Value $account.password
    Write-Host 'Password copied to clipboard.'
}
else {
    Write-Host 'Use -CopyPassword to copy the password without printing it.'
}
