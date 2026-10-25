param([string]$Python = ".venv-fraud/Scripts/python.exe")
$ErrorActionPreference = "Stop"
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "../..")).Path
Push-Location $repoRoot
try {
  $kubeconfig = "artifacts/staging/kubeconfig"
  $context = & kubectl --kubeconfig $kubeconfig config current-context
  if ($LASTEXITCODE -ne 0 -or $context -ne "kind-s2s-staging") {
    throw "GitOps bootstrap only supports kind-s2s-staging."
  }
  $version = "v3.5.6"
  $manifest = "artifacts/gitops/argocd-install-$version.yaml"
  New-Item -ItemType Directory -Force -Path artifacts/gitops | Out-Null
  if (-not (Test-Path -LiteralPath $manifest)) {
    Invoke-WebRequest -UseBasicParsing "https://raw.githubusercontent.com/argoproj/argo-cd/$version/manifests/install.yaml" -OutFile $manifest
  }
  '{"apiVersion":"v1","kind":"Namespace","metadata":{"name":"argocd"}}' | & kubectl --kubeconfig $kubeconfig apply -f -
  if ($LASTEXITCODE -ne 0) { throw "Could not create Argo namespace." }
  & kubectl --kubeconfig $kubeconfig apply --server-side -n argocd -f $manifest
  if ($LASTEXITCODE -ne 0) { throw "Could not install Argo CD." }
  & $Python deploy/scripts/bootstrap_gitops.py
  if ($LASTEXITCODE -ne 0) { throw "GitHub/credential bootstrap failed." }
  & kubectl --kubeconfig $kubeconfig apply -f deploy/argocd/s2s-affiliate-staging.yaml
  if ($LASTEXITCODE -ne 0) { throw "Could not create staging Application." }
  Write-Host "Argo CD: https://127.0.0.1:18443"
  Write-Host "Run ./deploy/scripts/open-argocd.ps1 -Background, then -CopyPassword."
} finally {
  Pop-Location
}
