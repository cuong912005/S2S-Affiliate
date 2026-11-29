# S2S Affiliate Tracking Engine

S2S Affiliate Tracking Engine ghi nhận lượt nhấp qua tracking link, tiếp nhận chuyển đổi qua server-to-server postback và hỗ trợ phát hiện gian lận, đối soát, hóa đơn và báo cáo.

## 1. Hướng dẫn cài đặt

### Yêu cầu

- Git và quyền đọc repository.
- Docker đang chạy và có Docker Compose v2.

### Khởi động trên máy local

Chạy các lệnh sau trong PowerShell.

```powershell
git clone https://github.com/cuong912005/S2S-Affiliate.git
Set-Location S2S-Affiliate
Copy-Item deploy/docker/.env.example deploy/docker/.env
docker compose --env-file deploy/docker/.env -f deploy/docker/docker-compose.yml up -d --build
docker compose --env-file deploy/docker/.env -f deploy/docker/docker-compose.yml ps
```

Với repo đã clone, chạy lệnh từ thư mục gốc và giữ file `.env` nếu đã cấu hình. Compose khởi tạo cơ sở dữ liệu và dữ liệu mẫu. Mở dashboard tại `http://localhost:5173`.

| Tài khoản mẫu local | Vai trò |
| --- | --- |
| `admin@example.com` | Admin |
| `advertiser@example.com` | Advertiser |
| `publisher@example.com` | Publisher |

Mật khẩu của các tài khoản mẫu local là `123456`. Gateway chạy tại `http://localhost:8080`, Kibana tại `http://localhost:5601` và Grafana tại `http://localhost:3000`. Xem các cổng và lệnh vận hành khác trong [hướng dẫn Docker và vận hành](deploy/OPERATIONS.md).

Để dừng các dịch vụ local, chạy lệnh sau.

```powershell
docker compose --env-file deploy/docker/.env -f deploy/docker/docker-compose.yml down
```

## 2. Cách triển khai

Bản chính thức chạy tại **https://103.77.208.178/**.

### Đưa tính năng vào bản phát hành

| Nhánh | Vai trò |
| --- | --- |
| `main` | Mã nguồn phát hành chính thức lên VPS. |
| `develop` | Tích hợp tính năng mới và chạy CI cho push và PR hướng vào nhánh. |
| `feature/*` | Tách từ `develop` và mở PR về `develop` khi hoàn thành tính năng. |
| `gitops-vps` | Chứa Helm chart và image digest mà Argo CD đồng bộ lên VPS. Workflow phát hành cập nhật nhánh này. |

```powershell
git fetch origin
git switch develop
git pull --ff-only
git switch -c feature/ten-tinh-nang
```

Khi `develop` sẵn sàng phát hành, mở PR từ `develop` vào `main` và merge sau khi kiểm tra đạt.

### Phát hành và xác nhận trên VPS

1. Push hoặc merge vào `main` kích hoạt CI. Khi mọi kiểm tra đạt, CI xuất bản các image theo SHA lên GitHub Container Registry. [Workflow CI](.github/workflows/ci.yml)
2. Khi `VPS_DEPLOY_ENABLED=true`, workflow triển khai sao lưu dữ liệu và cập nhật Helm chart cùng image digest trên `gitops-vps`. [Workflow triển khai VPS](.github/workflows/vps-deploy.yml)
3. Argo CD đồng bộ `gitops-vps` vào K3s, chạy migration trước khi cập nhật dịch vụ. Workflow kiểm tra Argo CD, các dịch vụ và HTTPS trước khi báo thành công. [Argo CD Application](deploy/argocd/s2s-affiliate-vps.yaml) · [Cấu hình VPS](deploy/vps/values.yaml) · [Quy trình migration](deploy/MIGRATIONS.md)

Để xác nhận phiên bản đã lên VPS, vào **Actions → Deploy tested release to VPS**, kiểm tra lượt chạy ứng với commit trên `main` đã thành công, rồi mở địa chỉ HTTPS ở trên.
