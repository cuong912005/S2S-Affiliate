[CmdletBinding()]
param(
    [switch]$PrepareOnly,
    [ValidateSet('root', 'ghcr')][string]$Kind = 'root'
)

$ErrorActionPreference = 'Stop'
$taskRepository = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../..'))
$taskPrivateDirectory = Join-Path $taskRepository 'artifacts/vps-private'
$taskCredentialPath = Join-Path $taskPrivateDirectory ($Kind + '-credential.xml')

if (-not (Test-Path -LiteralPath $taskPrivateDirectory)) {
    New-Item -ItemType Directory -Path $taskPrivateDirectory -Force | Out-Null
}

# Đặt quyền truy cập thư mục trước khi ghi thông tin xác thực. Export-Clixml mã hóa SecureString bằng
# DPAPI của Windows. Chỉ đúng người dùng trên chính máy Windows đó mới giải mã được.
$taskIdentity = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
# Chỉ đổi DACL. Truyền một DirectorySecurity mới cho Set-Acl có thể khiến lệnh
# yêu cầu thêm quyền kiểm toán hoặc quyền chủ sở hữu trên thư mục hiện có.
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

$taskPrompt = if ($Kind -eq 'root') { 'Root password for the VPS (hidden input)' } else { 'GHCR classic PAT with read:packages (hidden input)' }
$taskUsername = if ($Kind -eq 'root') { 'root' } else { 'cuong912005' }
$taskPassword = Read-Host $taskPrompt -AsSecureString
if ($taskPassword.Length -eq 0) {
    throw 'Password is empty. No credential was saved.'
}
$taskCredential = New-Object Management.Automation.PSCredential($taskUsername, $taskPassword)
$taskCredential | Export-Clixml -LiteralPath $taskCredentialPath -Force
$taskPassword.Dispose()
Write-Host 'Credential saved with Windows DPAPI in the Git-ignored private directory.'
Write-Host 'Reply in chat: da nhap. Do not paste the password into chat.'
