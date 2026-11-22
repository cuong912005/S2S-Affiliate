#!/usr/bin/env bash
set -Eeuo pipefail
umask 077
test -f /opt/s2s/bootstrap/managed-host
test -s /opt/s2s/bootstrap/ip-certificate.yaml
test -s /opt/s2s/bootstrap/public-https.yaml
curl --fail --silent --show-error --location \
  'https://github.com/cert-manager/cert-manager/releases/download/v1.21.3/cert-manager.yaml' \
  --output /opt/s2s/bootstrap/cert-manager-v1.21.3.yaml
k3s kubectl apply --server-side --force-conflicts -f /opt/s2s/bootstrap/cert-manager-v1.21.3.yaml
k3s kubectl -n cert-manager set resources deployment/cert-manager \
  --requests=cpu=25m,memory=64Mi --limits=cpu=500m,memory=256Mi
k3s kubectl -n cert-manager set resources deployment/cert-manager-cainjector \
  --requests=cpu=25m,memory=64Mi --limits=cpu=500m,memory=256Mi
k3s kubectl -n cert-manager set resources deployment/cert-manager-webhook \
  --requests=cpu=25m,memory=32Mi --limits=cpu=500m,memory=128Mi
k3s kubectl -n cert-manager rollout status deployment/cert-manager --timeout=240s
k3s kubectl -n cert-manager rollout status deployment/cert-manager-webhook --timeout=240s
k3s kubectl apply -f - <<'EOF'
apiVersion: cert-manager.io/v1
kind: Issuer
metadata:
  name: s2s-ip-staging
  namespace: s2s-vps
spec:
  acme:
    server: https://acme-staging-v02.api.letsencrypt.org/directory
    profile: shortlived
    privateKeySecretRef:
      name: s2s-ip-staging-account
    solvers:
      - http01:
          ingress:
            ingressClassName: traefik
            serviceType: ClusterIP
---
apiVersion: cert-manager.io/v1
kind: Certificate
metadata:
  name: s2s-ip-staging
  namespace: s2s-vps
spec:
  secretName: s2s-ip-staging-tls
  ipAddresses: ["103.77.208.178"]
  duration: 160h
  renewBefore: 48h
  privateKey:
    algorithm: ECDSA
    size: 256
    rotationPolicy: Always
  issuerRef:
    name: s2s-ip-staging
    kind: Issuer
EOF
k3s kubectl -n s2s-vps wait --for=condition=Ready certificate/s2s-ip-staging --timeout=300s
printf '%s\n' 'IP certificate validated against ACME staging.'
k3s kubectl apply -f /opt/s2s/bootstrap/ip-certificate.yaml
k3s kubectl -n s2s-vps wait --for=condition=Ready certificate/s2s-ip-production --timeout=300s
k3s kubectl apply -f /opt/s2s/bootstrap/public-https.yaml
printf '%s\n' 'Public IP HTTPS enabled. Verify trust from an external client.'
