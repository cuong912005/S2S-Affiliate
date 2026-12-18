import csv
import hashlib
import json
import math
from dataclasses import dataclass
from datetime import datetime, timedelta, timezone
from pathlib import Path
from typing import Any
from uuid import NAMESPACE_URL, UUID, uuid5

from fraud_shared.ml.feature_schema import FEATURE_SCHEMA_VERSION, build_model_features, schema_document
from fraud_shared.models import FraudEvaluationRequest
from fraud_shared.behavior_history import BehaviorHistory, SEMANTICS_VERSION
from fraud_shared.feature_engine import FeatureExtractor


@dataclass(frozen=True)
class TrainingSample:
    sample_id: str
    event_time: datetime
    label: int
    features: dict[str, float | str]


# Dựng lịch sử theo thứ tự thông tin sẵn có để đặc trưng không dùng sự kiện hoặc nhãn của tương lai.
def build_samples(source: Path) -> tuple[list[TrainingSample], dict[str, Any]]:
    raw_rows: list[dict[str, str]] = []
    with source.open(encoding="utf-8-sig", newline="") as handle:
        reader = csv.DictReader(handle)
        required = {"sample_id", "object_type", "order_amount", "occurred_at", "metadata", "label"}
        missing = required.difference(reader.fieldnames or [])
        if missing:
            raise ValueError(f"Dataset is missing required columns: {sorted(missing)}")
        raw_rows.extend(reader)
    history = BehaviorHistory()
    extractor = FeatureExtractor(history, strict=True)
    samples: list[TrainingSample] = []
    parsed = []
    seen = set()
    dropped = 0
    for row in raw_rows:
        try:
            sample_id = row["sample_id"].strip()
            event_time = _utc(datetime.fromisoformat(row["occurred_at"].replace("Z", "+00:00")))
            received_time = _utc(datetime.fromisoformat((row.get("received_at") or row["occurred_at"]).replace("Z", "+00:00")))
            object_type = row["object_type"].strip().title()
            label = int(row["label"]) if object_type == "Conversion" else None
            amount = float(row["order_amount"]) if row["order_amount"] else None
            metadata = json.loads(row.get("metadata") or "{}")
            if not sample_id or sample_id in seen or object_type not in {"Click", "Conversion"}:
                raise ValueError("duplicate/invalid identity")
            if not isinstance(metadata, dict) or (object_type == "Conversion" and (label not in {0, 1} or amount is None)):
                raise ValueError("invalid values")
            if amount is not None and (amount < 0 or not math.isfinite(amount)):
                raise ValueError("invalid amount")
            metadata = {str(key): str(value) for key, value in metadata.items() if value is not None}
            metadata.setdefault("source", row.get("scenario") or "Unknown")
            metadata.setdefault("currency", "Unknown")
            # Chỉ áp dụng cho thử nghiệm thương mại điện tử từ nguồn bên ngoài. Luôn ưu tiên dấu thời gian nhấp được cung cấp rõ ràng.
            if "clickTimestamp" not in metadata and "signupToPurchaseSeconds" in metadata:
                duration = float(metadata["signupToPurchaseSeconds"])
                if not math.isfinite(duration) or duration < 0:
                    raise ValueError("invalid attribution duration")
                metadata["clickTimestamp"] = (event_time - timedelta(seconds=duration)).isoformat()
            request = FraudEvaluationRequest(objectType=object_type, objectId=uuid5(NAMESPACE_URL, sample_id),
                campaignId=_entity_id(metadata.get("campaignId"), "campaign"),
                publisherId=_entity_id(metadata.get("publisherId"), "publisher"),
                ipAddress=row.get("ip_address") or None, userAgent=row.get("user_agent") or None,
                orderAmount=amount, occurredAt=event_time, metadata=metadata)
            seen.add(sample_id)
            parsed.append((received_time, event_time, sample_id, label, request))
        except (KeyError, TypeError, ValueError, OverflowError, json.JSONDecodeError):
            dropped += 1
    # Đọc theo thứ tự dữ liệu có sẵn để mô phỏng sự kiện đến trễ. Bộ lọc theo thời gian sự kiện vẫn
    # loại mọi quan sát đến từ tương lai hoặc có cùng dấu thời gian khỏi các cửa sổ đặc trưng.
    for _, event_time, sample_id, label, request in sorted(parsed, key=lambda item: item[:3]):
        enriched = extractor.enrich(request)
        if request.object_type == "Conversion":
            samples.append(TrainingSample(sample_id, event_time, label, build_model_features(enriched)))
        history.record(request)
    samples.sort(key=lambda item: (item.event_time, item.sample_id))

    if not samples or len({sample.label for sample in samples}) != 2:
        raise ValueError("Training dataset must contain both fraud and normal samples")
    manifest = {
        "featureSchema": schema_document(),
        "featureSchemaVersion": FEATURE_SCHEMA_VERSION,
        "behaviorSemanticsVersion": SEMANTICS_VERSION,
        "availabilityTimeProvided": any(row.get("received_at") for row in raw_rows),
        "sourcePath": str(source),
        "sourceSha256": sha256_file(source),
        "inputRows": len(raw_rows),
        "validRows": len(samples),
        "droppedRows": dropped,
        "positiveCount": sum(item.label for item in samples),
        "negativeCount": sum(not item.label for item in samples),
        "eventTimeFrom": samples[0].event_time.isoformat(),
        "eventTimeTo": samples[-1].event_time.isoformat(),
        "pointInTimeCorrect": True,
        "identityFeaturesPersisted": False,
        "pocCaveat": "signupToPurchaseSeconds is used as an attribution-time proxy only for the external POC dataset",
    }
    return samples, manifest


def write_snapshot(path: Path, samples: list[TrainingSample], manifest: dict[str, Any]) -> Path:
    path.parent.mkdir(parents=True, exist_ok=True)
    with path.open("w", encoding="utf-8", newline="\n") as handle:
        for item in samples:
            handle.write(json.dumps({"sampleId": item.sample_id, "eventTime": item.event_time.isoformat(), "label": item.label, "features": item.features}, sort_keys=True) + "\n")
    manifest = {"featureSchemaVersion": FEATURE_SCHEMA_VERSION, "behaviorSemanticsVersion": SEMANTICS_VERSION,
                **manifest, "snapshotPath": str(path), "snapshotSha256": sha256_file(path)}
    manifest_path = path.with_suffix(".manifest.json")
    manifest_path.write_text(json.dumps(manifest, indent=2, sort_keys=True) + "\n", encoding="utf-8")
    return manifest_path


# Kiểm checksum và schema trước huấn luyện để snapshot cũ không bị dùng với định nghĩa đặc trưng mới.
def validate_training_snapshot(path: Path) -> dict[str, Any]:
    manifest = json.loads(path.with_suffix(".manifest.json").read_text(encoding="utf-8"))
    if manifest.get("featureSchemaVersion") != FEATURE_SCHEMA_VERSION:
        raise ValueError("Rebuild the dataset for the current feature schema before training")
    if manifest.get("snapshotSha256") != sha256_file(path):
        raise ValueError("Training snapshot checksum mismatch")
    return manifest


def load_snapshot(path: Path) -> list[TrainingSample]:
    samples: list[TrainingSample] = []
    with path.open(encoding="utf-8") as handle:
        for line in handle:
            item = json.loads(line)
            samples.append(TrainingSample(item["sampleId"], _utc(datetime.fromisoformat(item["eventTime"])), int(item["label"]), item["features"]))
    if len({item.sample_id for item in samples}) != len(samples):
        raise ValueError("Snapshot contains duplicate sample IDs")
    if samples != sorted(samples, key=lambda item: (item.event_time, item.sample_id)):
        raise ValueError("Snapshot is not ordered by event time")
    return samples


def sha256_file(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as handle:
        for chunk in iter(lambda: handle.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


def _entity_id(value: str | None, namespace: str) -> UUID | None:
    if not value:
        return None
    try:
        return UUID(value)
    except ValueError:
        return uuid5(NAMESPACE_URL, f"{namespace}:{value}")


def _utc(value: datetime) -> datetime:
    return value.replace(tzinfo=timezone.utc) if value.tzinfo is None else value.astimezone(timezone.utc)
