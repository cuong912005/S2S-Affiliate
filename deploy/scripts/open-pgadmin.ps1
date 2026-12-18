param(
  [string]$Kubeconfig = "artifacts/staging/kubeconfig",
  [ValidateRange(1024, 65535)][int]$Port = 5050,
  [switch]$CopyPassword,
  [switch]$Background
)
$ErrorActionPreference = "Stop"
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "../..")).Path
if (-not [IO.Path]::IsPathRooted($Kubeconfig)) {
  $Kubeconfig = Join-Path $repoRoot $Kubeconfig
}
$Kubeconfig = (Resolve-Path -LiteralPath $Kubeconfig).Path
$context = & kubectl --kubeconfig $Kubeconfig config current-context
if ($LASTEXITCODE -ne 0 -or $context -ne "kind-s2s-staging") {
  throw "This script only supports the isolated kind-s2s-staging context."
}

if ($CopyPassword) {
  $encodedPassword = & kubectl --kubeconfig $Kubeconfig -n s2s-staging get secret s2s-pgadmin -o jsonpath='{.data.password}'
  if ($LASTEXITCODE -ne 0) { throw "Start pgAdmin first by running this script without -CopyPassword." }
  Set-Clipboard -Value ([Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($encodedPassword)))
  Write-Host "pgAdmin password copied to clipboard. Login: admin@s2s.dev"
  return
}

$existingSecret = & kubectl --kubeconfig $Kubeconfig -n s2s-staging get secret s2s-pgadmin --ignore-not-found -o name
if ($LASTEXITCODE -ne 0) { throw "Could not check pgAdmin credentials." }
if (-not $existingSecret) {
  $randomBytes = New-Object byte[] 32
  $generator = [Security.Cryptography.RandomNumberGenerator]::Create()
  try { $generator.GetBytes($randomBytes) } finally { $generator.Dispose() }
  $password = [Convert]::ToBase64String($randomBytes)
  $secret = @{
    apiVersion = "v1"
    kind = "Secret"
    metadata = @{name = "s2s-pgadmin"; namespace = "s2s-staging"}
    type = "Opaque"
    data = @{password = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($password))}
  }
  $secret | ConvertTo-Json -Depth 5 -Compress | & kubectl --kubeconfig $Kubeconfig create -f -
  if ($LASTEXITCODE -ne 0) { throw "Could not create pgAdmin credentials." }
  Remove-Variable password, secret, randomBytes
}

& kubectl --kubeconfig $Kubeconfig apply -f (Join-Path $repoRoot "deploy/staging/pgadmin.yaml")
if ($LASTEXITCODE -ne 0) { throw "Could not deploy pgAdmin." }
& kubectl --kubeconfig $Kubeconfig -n s2s-staging rollout status deployment/pgadmin --timeout=300s
if ($LASTEXITCODE -ne 0) { throw "pgAdmin did not become ready. Check its pod events and logs." }

Write-Host "pgAdmin: http://127.0.0.1:$Port"
Write-Host "Login: admin@s2s.dev"
Write-Host "Copy password: ./deploy/scripts/open-pgadmin.ps1 -CopyPassword"
if (Get-NetTCPConnection -LocalPort $Port -State Listen -ErrorAction SilentlyContinue) {
  throw "Port $Port is already in use. Use the existing pgAdmin URL or choose another port with -Port."
}
$forwardArgs = @("--kubeconfig", $Kubeconfig, "-n", "s2s-staging", "port-forward", "--address", "127.0.0.1", "svc/pgadmin", "${Port}:80")
if ($Background) {
  $logDirectory = Join-Path $repoRoot "artifacts/staging"
  New-Item -ItemType Directory -Force -Path $logDirectory | Out-Null
  # Start-Process ghép các đối số thành một dòng lệnh. Đặt đường dẫn kubeconfig trong dấu ngoặc kép.
  $forwardArgs[1] = '"' + $Kubeconfig + '"'
  $forward = Start-Process -FilePath (Get-Command kubectl).Source -ArgumentList $forwardArgs -WindowStyle Hidden -PassThru `
    -RedirectStandardOutput (Join-Path $logDirectory "pgadmin-port-forward.log") `
    -RedirectStandardError (Join-Path $logDirectory "pgadmin-port-forward-error.log")
  Start-Sleep -Milliseconds 500
  if ($forward.HasExited) { throw "Port-forward failed. Check artifacts/staging/pgadmin-port-forward-error.log." }
  Write-Host "Port-forward started in background (PID $($forward.Id))."
} else {
  & kubectl @forwardArgs
  if ($LASTEXITCODE -ne 0) { throw "pgAdmin port-forward stopped with an error." }
}
