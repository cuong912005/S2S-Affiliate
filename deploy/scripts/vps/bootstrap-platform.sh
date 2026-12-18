#!/usr/bin/env bash
set -Eeuo pipefail
umask 077
test -f /opt/s2s/bootstrap/managed-host
curl --fail --silent --show-error --location \
  'https://raw.githubusercontent.com/argoproj/argo-cd/v3.6.2/manifests/install.yaml' \
  --output /opt/s2s/bootstrap/argocd-v3.6.2.yaml
k3s kubectl apply --server-side --force-conflicts -n argocd -f /opt/s2s/bootstrap/argocd-v3.6.2.yaml
# Một ứng dụng trên một VPS có thể chạy mà không cần bộ điều khiển ApplicationSet hay SSO.
k3s kubectl -n argocd scale deployment argocd-applicationset-controller argocd-dex-server argocd-notifications-controller --replicas=0
k3s kubectl -n argocd set resources statefulset/argocd-application-controller \
  --requests=cpu=100m,memory=128Mi --limits=cpu=1,memory=512Mi
k3s kubectl -n argocd set resources deployment/argocd-repo-server \
  --requests=cpu=50m,memory=128Mi --limits=cpu=1,memory=512Mi
k3s kubectl -n argocd set resources deployment/argocd-server \
  --requests=cpu=50m,memory=64Mi --limits=cpu=500m,memory=256Mi
k3s kubectl -n argocd set resources deployment/argocd-redis \
  --requests=cpu=25m,memory=32Mi --limits=cpu=500m,memory=128Mi
k3s kubectl -n argocd rollout status statefulset/argocd-application-controller --timeout=300s
k3s kubectl -n argocd rollout status deployment/argocd-repo-server --timeout=300s
k3s kubectl -n argocd rollout status deployment/argocd-server --timeout=300s
printf '%s\n' 'Argo CD installed with private ClusterIP access.'
