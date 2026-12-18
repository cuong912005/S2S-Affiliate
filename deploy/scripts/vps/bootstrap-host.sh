#!/usr/bin/env bash
set -Eeuo pipefail
umask 077

# Chỉ chạy khi bước kiểm tra xác nhận đúng VPS mới cần cài đặt. Không truyền bí mật qua đối số,
# không bật chế độ in vết lệnh shell và giữ nguyên các bản cài đặt hiện có.
test "$(id -u)" = 0
. /etc/os-release
test "$ID" = ubuntu
test "$VERSION_ID" = 24.04
test "$(uname -m)" = x86_64
test "$(awk '/MemTotal/ { print int($2 / 1024) }' /proc/meminfo)" -ge 6500
test "$(df -Pk / | awk 'NR==2 {print $4}')" -ge 15728640
if systemctl is-active --quiet k3s && ! test -f /opt/s2s/bootstrap/managed-host; then
  printf '%s\n' 'Existing unmanaged K3s detected; refusing to replace it.' >&2
  exit 20
fi
for service in nginx apache2; do
  if systemctl is-active --quiet "$service"; then
    printf '%s\n' 'Existing web server detected; review before allocating ports.' >&2
    exit 21
  fi
done
install -d -m 0750 /opt/s2s/bootstrap /opt/s2s/reports /opt/s2s/backups
install -d -m 0700 /opt/s2s/private
export DEBIAN_FRONTEND=noninteractive
export NEEDRESTART_MODE=a
apt-get update -qq
apt-get install -y -qq ca-certificates curl python3 python3-cryptography openssl ufw jq unattended-upgrades
apt-get upgrade -y -qq

install -d -m 0755 /etc/systemd/journald.conf.d
cat > /etc/systemd/journald.conf.d/s2s-retention.conf <<'EOF'
[Journal]
SystemMaxUse=256M
RuntimeMaxUse=64M
MaxRetentionSec=7day
EOF
systemctl restart systemd-journald

install -d -m 0700 /etc/rancher/k3s
if ! test -e /etc/rancher/k3s/config.yaml; then
  cat > /etc/rancher/k3s/config.yaml <<'EOF'
node-name: s2s-vps
write-kubeconfig-mode: "0600"
secrets-encryption: true
tls-san:
  - "103.77.208.178"
kubelet-arg:
  - "container-log-max-size=10Mi"
  - "container-log-max-files=3"
  - "image-gc-high-threshold=75"
  - "image-gc-low-threshold=65"
EOF
fi

# Ghim cả nguồn bộ cài và đúng phiên bản K3s. Bộ cài tải tệp nhị phân
# và kiểm tra checksum của bản phát hành trước khi cài.
if ! systemctl is-active --quiet k3s; then
  curl --fail --silent --show-error --location \
    'https://raw.githubusercontent.com/k3s-io/k3s/v1.36.6+k3s1/install.sh' \
    --output /opt/s2s/bootstrap/k3s-install.sh
  INSTALL_K3S_VERSION='v1.36.6+k3s1' sh /opt/s2s/bootstrap/k3s-install.sh
fi
timeout 180 bash -c 'until k3s kubectl get nodes --no-headers 2>/dev/null | grep -q " Ready "; do sleep 3; done'

# Duy trì truy cập SSH khi áp dụng quy tắc tường lửa. Cho phép các dải CIDR nội bộ của Pod và Service.
# Các dịch vụ dữ liệu phải dùng ClusterIP và tránh mở hostPort hoặc NodePort.
task_ssh_port="${SSH_CONNECTION##* }"
if ! [[ "$task_ssh_port" =~ ^[0-9]+$ ]]; then task_ssh_port=22; fi
ufw allow "$task_ssh_port/tcp" >/dev/null
ufw allow 80/tcp >/dev/null
ufw allow 443/tcp >/dev/null
ufw allow from 10.42.0.0/16 >/dev/null
ufw allow from 10.43.0.0/16 >/dev/null
ufw route allow from 10.42.0.0/16 >/dev/null
ufw default deny incoming >/dev/null
ufw --force enable >/dev/null

k3s kubectl apply -f - <<'EOF'
apiVersion: storage.k8s.io/v1
kind: StorageClass
metadata:
  name: local-path-retain
provisioner: rancher.io/local-path
volumeBindingMode: WaitForFirstConsumer
reclaimPolicy: Retain
---
apiVersion: v1
kind: Namespace
metadata:
  name: s2s-vps
  labels:
    app.kubernetes.io/part-of: s2s-affiliate
---
apiVersion: v1
kind: Namespace
metadata:
  name: argocd
EOF
touch /opt/s2s/bootstrap/managed-host
printf '%s\n' 'Host bootstrap completed. Credentials were not emitted.'
test ! -f /var/run/reboot-required || printf '%s\n' 'A reboot is required before final acceptance.'
