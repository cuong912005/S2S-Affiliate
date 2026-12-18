"""Generate the deterministic, labelled Fraud Service benchmark dataset."""

import csv
import json
from pathlib import Path


DATASET_PATH = Path(__file__).with_name("data") / "fraud_transactions.csv"


def build_rows() -> list[dict[str, str | int | float]]:
    rows: list[dict[str, str | int | float]] = []

    def add_group(
        count: int,
        prefix: str,
        object_type: str,
        label: int,
        scenario: str,
        *,
        ip_address: str = "203.0.113.10",
        user_agent: str = "Mozilla/5.0",
        amount_start: float | None = None,
        metadata: dict[str, str] | None = None,
    ) -> None:
        for index in range(1, count + 1):
            amount = "" if amount_start is None else amount_start + index * 10_000
            rows.append(
                {
                    "sample_id": f"{prefix}-{index:03d}",
                    "object_type": object_type,
                    "ip_address": ip_address,
                    "user_agent": user_agent,
                    "order_amount": amount,
                    "metadata": json.dumps(metadata or {}, ensure_ascii=False, separators=(",", ":")),
                    "label": label,
                    "scenario": scenario,
                }
            )

    # Lưu lượng hợp lệ gồm 45 trường hợp âm tính rõ ràng và 5 trường hợp biên thực tế
    # kích hoạt quy tắc hiện tại, như đơn giá trị cao hoặc lượt nhấp bị giới hạn dữ liệu vì quyền riêng tư.
    add_group(20, "normal-click", "Click", 0, "normal_click")
    add_group(25, "normal-order", "Conversion", 0, "normal_order", amount_start=200_000)
    add_group(3, "normal-high-value", "Conversion", 0, "legitimate_high_value", amount_start=4_000_000)
    add_group(
        2,
        "normal-private-click",
        "Click",
        0,
        "privacy_context_missing",
        ip_address="",
        user_agent="",
        metadata={"consent": "denied"},
    )

    # Lưu lượng gian lận gồm 35 trường hợp mà quy tắc mặc định nhận diện được và 15 trường hợp cố ý nằm
    # ngoài phạm vi để bộc lộ những ca bị bỏ lọt mà không mã hóa nhãn trực tiếp vào quy tắc.
    add_group(
        20,
        "fraud-high-value",
        "Conversion",
        1,
        "fraudulent_high_value",
        amount_start=8_000_000,
        metadata={"chargeback_cluster": "true"},
    )
    add_group(
        15,
        "fraud-anonymous-click",
        "Click",
        1,
        "automated_click_missing_context",
        ip_address="",
        user_agent="",
        metadata={"source": "botnet"},
    )
    add_group(
        10,
        "fraud-low-value",
        "Conversion",
        1,
        "repeated_low_value_fraud",
        amount_start=500_000,
        metadata={"repeat_order": "true", "velocity_1h": "25"},
    )
    add_group(
        5,
        "fraud-bot-click",
        "Click",
        1,
        "bot_with_complete_context",
        metadata={"source": "headless_browser", "click_rate": "120"},
    )
    return rows


def write_dataset(path: Path = DATASET_PATH) -> Path:
    rows = build_rows()
    path.parent.mkdir(parents=True, exist_ok=True)
    with path.open("w", encoding="utf-8", newline="") as handle:
        writer = csv.DictWriter(handle, fieldnames=list(rows[0]))
        writer.writeheader()
        writer.writerows(rows)
    return path


if __name__ == "__main__":
    output = write_dataset()
    print(f"Wrote {len(build_rows())} labelled samples to {output}")
