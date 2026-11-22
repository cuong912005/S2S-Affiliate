[CmdletBinding()]
param([switch]$PrepareOnly)

$ErrorActionPreference = 'Stop'
$taskRepository = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../..'))
$taskPrivateDirectory = Join-Path $taskRepository 'artifacts/vps-private'
$taskCredentialPath = Join-Path $taskPrivateDirectory 'root-credential.xml'

if (-not (Test-Path -LiteralPath $taskPrivateDirectory)) {
    New-Item -ItemType Directory -Path $taskPrivateDirectory -Force | Out-Null
}

# Protect the directory before writing the credential. Export-Clixml uses Windows
# DPAPI for the SecureString; decryption is tied to this Windows user and machine.
$taskIdentity = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
# Change only the DACL. A new DirectorySecurity object passed to Set-Acl may
# also request audit/owner privileges on an existing directory.
$taskGrant = '*' + $taskIdentity + ':(OI)(CI)F'
$taskAclOutput = & icacls.exe $taskPrivateDirectory /grant:r $taskGrant /inheritance:r /Q 2>&1
if ($LASTEXITCODE -ne 0) {
    throw 'Could not restrict credential directory permissions. No password was requested or changed.'
}
$taskRules = (Get-Acl -LiteralPath $taskPrivateDirectory).GetAccessRules(
    $true, $true, [Security.Principal.SecurityIdentifier])
foreach ($taskRule in $taskRules) {
    if ($taskRule.AccessControlType -eq [Security.AccessControl.AccessControlType]::Allow -and
        $taskRule.IdentityReference.Value -ne $taskIdentity) {
        throw 'Credential directory has an unexpected access grant. No password was requested or changed.'
    }
}
if ($PrepareOnly) {
    Write-Host 'Private directory permissions verified without requesting a password.'
    return
}

$taskPassword = Read-Host 'Root password for the VPS (hidden input)' -AsSecureString
if ($taskPassword.Length -eq 0) {
    throw 'Password is empty. No credential was saved.'
}
$taskCredential = New-Object Management.Automation.PSCredential('root', $taskPassword)
$taskCredential | Export-Clixml -LiteralPath $taskCredentialPath -Force
$taskPassword.Dispose()
Write-Host 'Credential saved with Windows DPAPI in the Git-ignored private directory.'
Write-Host 'Reply in chat: da nhap. Do not paste the password into chat.'
