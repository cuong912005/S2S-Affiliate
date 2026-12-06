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

## 2. Chạy lại thực nghiệm trong khóa luận

Các bước dưới đây tái lập các bảng trên dữ liệu Times trong Chương 3 **Triển khai và thực nghiệm**. Chạy lệnh trong PowerShell từ thư mục gốc của repo. Cần Docker Compose v2 chạy Linux containers và đủ RAM cho container 6 GB. Benchmark chạy trên CPU và dùng một Compose riêng. Lần đầu cần mạng để tải các gói và trọng số TabPFN.

### Chuẩn bị dữ liệu Times

Lấy `train.csv` từ bộ **Digital Advertising** và đặt vào `tests/fraud_python/data/external/digital-advertising/raw/train.csv`. Nếu workspace đã có file, dùng lại file đó. [Nguồn dữ liệu Times trên Kaggle](https://www.kaggle.com/datasets/anmolkumar/digital-advertising-conversion-fraud)

```powershell
$compose = 'deploy/docker/docker-compose.fraud-experiments.yml'
$configs = 'src/Services/FraudPython/training/configs'
$raw = 'tests/fraud_python/data/external/digital-advertising/raw/train.csv'
$snapshot = 'artifacts/fraud-training/datasets/times-digital-advertising-poc-v1.jsonl'
Get-FileHash -Algorithm SHA256 $raw
docker compose -f $compose build fraud-experiments
```

SHA-256 của `train.csv` đã dùng trong báo cáo là `ee74de01a006973b608f14444bd3b4bd4105fdee6fb2e174bbb4d33657732879`. Nếu chưa có snapshot và manifest đi kèm, tạo chúng từ file đã kiểm tra.

```powershell
docker compose -f $compose run --no-deps --rm --entrypoint python fraud-experiments -m fraud_training.import_digital_advertising --input $raw --output $snapshot
```

Nguồn có 965 dòng. Khi lập kế hoạch, runner loại trùng và dùng 961 mẫu, gồm 131 mẫu gian lận và 830 mẫu hợp lệ thuộc 77 site.

### Chạy benchmark mô hình

```powershell
$benchmark = "$configs/experiments_times_v2.yaml"
$plan = docker compose -f $compose run --no-deps --rm fraud-experiments --config $benchmark --plan-only | ConvertFrom-Json
$plan | ConvertTo-Json
$runDir = $plan.runDir
docker compose -f $compose run --no-deps --rm fraud-experiments --config $benchmark
```

Kế hoạch cho biết `runDir`, `rows`, `fraud` và số lượt chia của hai giao thức `record` và `unseen_site`. Mỗi giao thức có năm lượt. Lệnh cuối chạy đủ 150 tác vụ. Nếu lượt chạy bị gián đoạn, chạy lại lệnh này để tiếp tục từ checkpoint.

Đối soát kết quả trong `$runDir`. Thư mục tham chiếu của khóa luận là `artifacts/fraud-training/experiments/times-nested-benchmark-v2-7add2df3664f`.

```powershell
docker compose -f $compose run --no-deps --rm --entrypoint python fraud-experiments -m fraud_training.experiment_verify $runDir
Import-Csv "$runDir/summary.csv" |
    Format-Table protocol, model, featureSet, variant, meanAP, meanPrecisionAt10, meanRecallAt10, meanBrier
```

Kiểm tra `validation.json` có `passed: true` và `failures.json` là `[]`. Dùng `splits.json` để đối chiếu số mẫu theo lượt và `predictions.csv` để xem điểm từng mẫu. CSV lưu chỉ số tỷ lệ ở dạng 0–1.

| Bảng trong khóa luận | Dòng và cột cần xem trong `summary.csv` | Mốc đối chiếu |
| --- | --- | --- |
| So sánh mô hình | `record`, `full`. Dùng `sigmoid` cho `logistic`, `hgb`, `catboost` và `raw` cho `dummy`, `tabpfn`. Xem `meanAP`, `meanPrecisionAt10`, `meanRecallAt10`. | CatBoost AP **0,6997**, P@10% **74,84%**, R@10% **56,97%**. |
| Mở rộng đặc trưng | `record`, `catboost`, `sigmoid`, so sánh `full` và `engineered`. | AP **0,6997 → 0,7033**, R@10% **56,97% → 58,40%**. |
| Hiệu chỉnh xác suất | `record`, `catboost`, `engineered`, so sánh `raw` và `sigmoid` theo `meanBrier`. | Brier Score **0,0946 → 0,0694**. |
| Tỷ lệ hồ sơ được xem | `record`, `catboost`, `engineered`, `sigmoid`. Xem `totalReviewsAt5/10/20`, `totalTPAt5/10/20` và `meanRecallAt5/10/20`. FP = số hồ sơ đã xem trừ TP. FN = 131 trừ TP. | Xem **50 / 99 / 195** hồ sơ và tìm đúng **49 / 76 / 84** mẫu gian lận. |
| Trang quảng cáo chưa gặp | `unseen_site`. Bảng dùng `hgb/runtime_schema/raw`, `catboost/duration_browser/raw`, `catboost/engineered/raw`, `catboost/engineered/sigmoid` và `tabpfn/full/raw`. | CatBoost `engineered/sigmoid` đạt AP **0,2173**, R@10% **19,99%**. |

### Tính lại bảng CatBoost–Gemini

Phép chạy dùng phản hồi đã lưu của `gemini-3.1-flash-lite` và tự tính lại điểm CatBoost, trọng số kết hợp và ngưỡng F1. Hai đầu vào lịch sử dưới đây nằm trong workspace đã chạy thực nghiệm và được lưu ngoài Git. Nếu chạy trên máy khác, chép cả hai từ workspace đó và giữ nguyên đường dẫn tương đối.

```text
artifacts/fraud-training/llm-experiments/times-gemini-batch-v4-a9e98fc68417/protocol.json
artifacts/fraud-training/llm-cache/
```

Chạy với thư mục kết quả riêng. Lệnh dùng cache và dừng nếu thiếu phản hồi lịch sử. Không cần API key.

```powershell
$replay = 'artifacts/fraud-training/llm-research/replay-times-v2'
$replayConfig = "$replay/config.yaml"
New-Item -ItemType Directory -Force $replay | Out-Null
(Get-Content "$configs/llm_research_v2.yaml" -Raw).Replace(
    'output: artifacts/fraud-training/llm-research/v2', "output: $replay"
) | Set-Content -Encoding Ascii $replayConfig
docker compose -f $compose run --no-deps --rm --entrypoint python fraud-experiments -m fraud_training.llm_cached_f1 --config $replayConfig
Get-Content "$replay/cached/status.json"
Import-Csv "$replay/cached/summary.csv" |
    Where-Object { $_.method -in 'catboost_cached_f1', 'catboost_llm_current_cached_f1' } |
    Format-Table method, folds, pooledPrecision, pooledRecall, pooledF1, tp, fp, fn, tn
```

`status.json` phải có `status: complete` và `accounting.calls: 0`. Bảng sau gộp 961 dự đoán kiểm tra của năm lượt `record`, áp dụng ngưỡng tối đa F1 chọn riêng trên tập chọn ngưỡng của mỗi lượt.

| Phương án | Precision | Recall | F1 | TP | FP | FN | TN |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| CatBoost | 75,79% | 54,96% | 63,72% | 72 | 23 | 59 | 807 |
| CatBoost + Gemini, chỉ dùng dữ liệu mẫu đang xét | 82,76% | 54,96% | 66,06% | 72 | 15 | 59 | 815 |

`cached/record-0.json` đến `cached/record-4.json` chứa dự đoán và ngưỡng từng lượt. Lượt 3 tương ứng với `record-2.json`, nơi số cảnh báo sai giảm từ 8 xuống 0. Kết quả gốc nằm ở `artifacts/fraud-training/llm-research/v2/cached/summary.csv`.

## 3. Cách triển khai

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
