param(
  [ValidateRange(1024, 65535)][int]$Port = 18443,
  [switch]$CopyPassword,
  [switch]$Background
)
$ErrorActionPreference = "Stop"
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "../..")).Path
$kubeconfig = Join-Path $repoRoot "artifacts/staging/kubeconfig"
$context = & kubectl --kubeconfig $kubeconfig config current-context
if ($LASTEXITCODE -ne 0 -or $context -ne "kind-s2s-staging") { throw "Only local staging is supported." }
if ($CopyPassword) {
  $encoded = & kubectl --kubeconfig $kubeconfig -n argocd get secret argocd-initial-admin-secret -o jsonpath='{.data.password}'
  if ($LASTEXITCODE -ne 0) { throw "Initial password is unavailable; use your updated Argo account password." }
  Set-Clipboard ([Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($encoded)))
  Write-Host "Argo admin password copied to clipboard. Username: admin"
  return
}
Write-Host "Argo CD: https://127.0.0.1:$Port (local certificate)"
$client = New-Object Net.Sockets.TcpClient
try {
  try { $client.Connect("127.0.0.1", $Port) } catch { }
  if ($client.Connected) {
    Write-Host "Port $Port is already open; use the existing URL."
    return
  }
} finally { $client.Dispose() }
$forwardArgs = @("--kubeconfig", $kubeconfig, "-n", "argocd", "port-forward", "--address", "127.0.0.1", "svc/argocd-server", "${Port}:443")
if ($Background) {
  $logs = Join-Path $repoRoot "artifacts/gitops"
  New-Item -ItemType Directory -Force -Path $logs | Out-Null
  $forwardArgs[1] = '"' + $kubeconfig + '"'
  $process = Start-Process -FilePath (Get-Command kubectl).Source -ArgumentList $forwardArgs -WindowStyle Hidden -PassThru `
    -RedirectStandardOutput (Join-Path $logs "argocd-port-forward.log") `
    -RedirectStandardError (Join-Path $logs "argocd-port-forward-error.log")
  Start-Sleep -Milliseconds 500
  if ($process.HasExited) { throw "Argo port-forward failed. Check artifacts/gitops/argocd-port-forward-error.log." }
  Write-Host "Argo port-forward running (PID $($process.Id))."
} else {
  & kubectl @forwardArgs
  if ($LASTEXITCODE -ne 0) { throw "Argo port-forward stopped with an error." }
}
