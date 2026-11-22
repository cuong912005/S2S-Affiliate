import argparse
import csv
import hashlib
from datetime import datetime, timezone
from pathlib import Path
from typing import Any
from uuid import NAMESPACE_URL, uuid5

from fraud_shared.ml.feature_schema import FEATURE_SCHEMA_VERSION, build_model_features, schema_document
from fraud_shared.models import FraudEvaluationRequest

from .dataset import TrainingSample, sha256_file, write_snapshot


SOURCE_NAME = "Times Internet Digital Advertising conversion fraud"
SOURCE_URL = "https://www.kaggle.com/datasets/anmolkumar/digital-advertising-conversion-fraud"
DEFAULTED_FEATURES = (
    "order_amount_log",
    "duplicate_order_count_30d",
    "ip_conversion_count_5m",
    "ip_conversion_count_1h",
    "ip_conversion_count_24h",
    "device_conversion_count_1h",
    "device_conversion_count_24h",
    "publisher_conversion_count_1h",
    "publisher_conversion_count_24h",
    "publisher_conversion_rate_1h",
    "amount_vs_publisher_avg_30d",
    "failed_signature_count_1h",
    "signature_valid",
    "missing_user_agent",
    "currency",
)
PROXY_FEATURES = {
    "channel": "siteId_cr",
    "browser_family": "browserId_cr",
}


# Chuẩn hóa dữ liệu quảng cáo về schema serving nhưng giữ phạm vi PoC để không nhầm là nhãn affiliate thật.
def build_samples(source: Path) -> tuple[list[TrainingSample], dict[str, Any]]:
    with source.open(encoding="utf-8-sig", newline="") as handle:
        reader = csv.DictReader(handle)
        required = {
            "imprid_cr",
            "conversiontime_cr",
            "conversionDurationInMillis_cr",
            "siteId_cr",
            "browserId_cr",
            "ip_cr",
            "conversion_fraud",
        }
        missing = required.difference(reader.fieldnames or [])
        if missing:
            raise ValueError(f"Digital Advertising dataset is missing columns: {sorted(missing)}")
        rows = list(reader)

    samples: list[TrainingSample] = []
    dropped = 0
    for row_number, row in enumerate(rows, start=1):
        try:
            label = _label(row["conversion_fraud"])
            event_time = _timestamp(row["conversiontime_cr"])
            impression_id = row["imprid_cr"].strip()
            if not impression_id:
                raise ValueError("missing impression id")
            sample_hash = hashlib.sha256(f"{impression_id}|{row_number}".encode()).hexdigest()[:24]
            sample_id = f"times-ad-{sample_hash}"

            duration_seconds = _duration_seconds(row["conversionDurationInMillis_cr"])
            online: dict[str, float] = {}
            if duration_seconds is not None:
                online["click_to_conversion_seconds"] = duration_seconds

            request = FraudEvaluationRequest(
                objectType="Conversion",
                objectId=uuid5(NAMESPACE_URL, sample_id),
                ipAddress="masked" if row["ip_cr"].strip() else None,
                userAgent=None,
                orderAmount=0.0,
                occurredAt=event_time,
                metadata={
                    "channel": _category("site", row["siteId_cr"]),
                    "currency": "Unknown",
                    "browser": _category("browser-id", row["browserId_cr"]),
                },
                features=online,
            )
            samples.append(TrainingSample(sample_id, event_time, label, build_model_features(request)))
        except (KeyError, TypeError, ValueError, OverflowError):
            dropped += 1

    samples.sort(key=lambda item: (item.event_time, item.sample_id))
    if len(samples) < 100 or len({sample.label for sample in samples}) != 2:
        raise ValueError("Digital Advertising POC needs at least 100 valid rows and both labels")

    distinct_times = len({sample.event_time for sample in samples})
    manifest = {
        "datasetName": SOURCE_NAME,
        "datasetScope": "poc-external",
        "sourceUrl": SOURCE_URL,
        "sourcePath": str(source),
        "sourceSha256": sha256_file(source),
        "sourceLicense": "Other; terms were not stated in the downloaded dataset description",
        "featureSchema": schema_document(),
        "featureSchemaVersion": FEATURE_SCHEMA_VERSION,
        "inputRows": len(rows),
        "validRows": len(samples),
        "droppedRows": dropped,
        "positiveCount": sum(item.label for item in samples),
        "negativeCount": sum(not item.label for item in samples),
        "eventTimeFrom": samples[0].event_time.isoformat(),
        "eventTimeTo": samples[-1].event_time.isoformat(),
        "distinctEventTimeCount": distinct_times,
        "pointInTimeCorrect": False,
        "splitStrategy": "deterministic hash order within rounded source timestamps",
        "defaultedFeatures": list(DEFAULTED_FEATURES),
        "proxyFeatures": PROXY_FEATURES,
        "pocCaveat": (
            "Source timestamps are rounded and the dataset omits order, currency, user-agent, signature, "
            "and historical velocity inputs. Metrics are POC-only and must not support production promotion."
        ),
    }
    return samples, manifest


def convert(source: Path, output: Path) -> Path:
    samples, manifest = build_samples(source)
    return write_snapshot(output, samples, manifest)


def _label(value: str) -> int:
    normalized = value.strip().lower()
    if normalized in {"true", "1"}:
        return 1
    if normalized in {"false", "0"}:
        return 0
    raise ValueError(f"unsupported fraud label: {value!r}")


def _timestamp(value: str) -> datetime:
    timestamp_ms = float(value)
    if timestamp_ms <= 0:
        raise ValueError("invalid conversion timestamp")
    return datetime.fromtimestamp(timestamp_ms / 1000.0, tz=timezone.utc)


# Nguồn dùng mili giây còn đặc trưng serving dùng giây nên cần quy đổi trước khi tạo mẫu.
def _duration_seconds(value: str) -> float | None:
    normalized = value.strip()
    if not normalized:
        return None
    duration_ms = float(normalized)
    if duration_ms < 0:
        raise ValueError("negative conversion duration")
    return duration_ms / 1000.0


def _category(prefix: str, value: str) -> str:
    normalized = value.strip()
    return f"{prefix}:{normalized}" if normalized else "Unknown"


def main() -> None:
    parser = argparse.ArgumentParser(description="Convert Times Digital Advertising labels into a POC snapshot")
    parser.add_argument("--input", type=Path, required=True, help="Path to the downloaded train.csv")
    parser.add_argument(
        "--output",
        type=Path,
        default=Path("artifacts/fraud-training/datasets/times-digital-advertising-poc-v1.jsonl"),
    )
    args = parser.parse_args()
    manifest_path = convert(args.input, args.output)
    print(f"Snapshot={args.output}")
    print(f"Manifest={manifest_path}")


if __name__ == "__main__":
    main()
