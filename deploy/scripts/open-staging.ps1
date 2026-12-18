param(
  [ValidateRange(1024, 65535)][int]$Port = 18000,
  [switch]$Background
)
$ErrorActionPreference = "Stop"
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "../..")).Path
$kubeconfig = Join-Path $repoRoot "artifacts/staging/kubeconfig"
$context = & kubectl --kubeconfig $kubeconfig config current-context
if ($LASTEXITCODE -ne 0 -or $context -ne "kind-s2s-staging") { throw "Only local staging is supported." }
Write-Host "Application: http://127.0.0.1:$Port"
$client = New-Object Net.Sockets.TcpClient
try {
  try { $client.Connect("127.0.0.1", $Port) } catch { }
  if ($client.Connected) {
    Write-Host "Port $Port is already open; use the existing URL."
    return
  }
} finally { $client.Dispose() }
if ($Background) {
  $logs = Join-Path $repoRoot "artifacts/staging"
  New-Item -ItemType Directory -Force -Path $logs | Out-Null
  $watchArgs = @("-NoProfile", "-ExecutionPolicy", "Bypass", "-File", ('"' + $PSCommandPath + '"'), "-Port", $Port)
  $watcher = Start-Process -FilePath powershell.exe -ArgumentList $watchArgs -WindowStyle Hidden -PassThru `
    -RedirectStandardOutput (Join-Path $logs "frontend-port-forward.log") `
    -RedirectStandardError (Join-Path $logs "frontend-port-forward-error.log")
  Start-Sleep -Milliseconds 500
  if ($watcher.HasExited) { throw "Frontend watcher failed. Check artifacts/staging/frontend-port-forward-error.log." }
  Write-Host "Frontend port-forward watcher running (PID $($watcher.Id))."
  return
}
# Chuyển tiếp cổng qua Service thực tế kết nối với một Pod. Kết nối lại khi GitOps thay Pod.
while ($true) {
  & kubectl --kubeconfig $kubeconfig -n s2s-staging port-forward --address 127.0.0.1 svc/frontend "${Port}:80"
  Write-Host "Frontend Pod changed or connection closed; reconnecting."
  Start-Sleep -Seconds 2
}
