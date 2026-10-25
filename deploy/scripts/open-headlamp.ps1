param(
  [string]$Kubeconfig = "artifacts/staging/kubeconfig",
  [switch]$CopyToken
)
$ErrorActionPreference = "Stop"
if ($CopyToken) {
  $viewerToken = & kubectl --kubeconfig $Kubeconfig -n s2s-ops create token s2s-observer --duration=1h
  if ($LASTEXITCODE -ne 0) { throw "Could not create viewer token" }
  Set-Clipboard -Value $viewerToken
  Write-Host "Viewer token copied to clipboard (expires in 1 hour). Paste it into Headlamp."
} else {
  Write-Host "Headlamp: http://127.0.0.1:4466"
  Write-Host "In another terminal: ./deploy/scripts/open-headlamp.ps1 -CopyToken"
  & kubectl --kubeconfig $Kubeconfig -n s2s-ops port-forward --address 127.0.0.1 svc/headlamp 4466:80
}
