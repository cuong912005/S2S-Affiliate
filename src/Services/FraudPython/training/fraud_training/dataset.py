import csv
import hashlib
import json
import math
from collections import defaultdict, deque
from dataclasses import dataclass
from datetime import datetime, timedelta, timezone
from pathlib import Path
from typing import Any
from uuid import NAMESPACE_URL, uuid5

from fraud_shared.ml.feature_schema import FEATURE_SCHEMA_VERSION, build_model_features, schema_document
from fraud_shared.models import FraudEvaluationRequest


@dataclass(frozen=True)
class TrainingSample:
    sample_id: str
    event_time: datetime
    label: int
    features: dict[str, float | str]


def build_samples(source: Path) -> tuple[list[TrainingSample], dict[str, Any]]:
    raw_rows: list[dict[str, str]] = []
    with source.open(encoding="utf-8-sig", newline="") as handle:
        reader = csv.DictReader(handle)
        required = {"sample_id", "object_type", "order_amount", "occurred_at", "metadata", "label"}
        missing = required.difference(reader.fieldnames or [])
        if missing:
            raise ValueError(f"Dataset is missing required columns: {sorted(missing)}")
        raw_rows.extend(reader)
    raw_rows.sort(key=lambda row: (row["occurred_at"], row["sample_id"]))

    seen: set[str] = set()
    ip_windows: dict[str, deque[datetime]] = defaultdict(deque)
    device_windows: dict[str, deque[datetime]] = defaultdict(deque)
    publisher_windows: dict[str, deque[datetime]] = defaultdict(deque)
    samples: list[TrainingSample] = []
    dropped = 0
    for row in raw_rows:
        try:
            sample_id = row["sample_id"].strip()
            event_time = _utc(datetime.fromisoformat(row["occurred_at"].replace("Z", "+00:00")))
            label = int(row["label"])
            amount = float(row["order_amount"])
            metadata = json.loads(row.get("metadata") or "{}")
            if sample_id in seen or row["object_type"].strip().lower() != "conversion":
                raise ValueError("duplicate/non-conversion")
            if label not in {0, 1} or amount < 0 or not math.isfinite(amount) or not isinstance(metadata, dict):
                raise ValueError("invalid values")
            seen.add(sample_id)
            ip = row.get("ip_address", "").strip()
            device = str(metadata.get("deviceId", "")).strip()
            publisher = str(metadata.get("publisherId", "")).strip()
            online: dict[str, float | int | bool | None] = {
                "ip_conversion_count_5m": _count(ip_windows[ip], event_time, timedelta(minutes=5)) if ip else 0,
                "ip_conversion_count_1h": _count(ip_windows[ip], event_time, timedelta(hours=1)) if ip else 0,
                "ip_conversion_count_24h": _count(ip_windows[ip], event_time, timedelta(hours=24)) if ip else 0,
                "device_conversion_count_1h": _count(device_windows[device], event_time, timedelta(hours=1)) if device else 0,
                "device_conversion_count_24h": _count(device_windows[device], event_time, timedelta(hours=24)) if device else 0,
                "publisher_conversion_count_1h": _count(publisher_windows[publisher], event_time, timedelta(hours=1)) if publisher else 0,
                "publisher_conversion_count_24h": _count(publisher_windows[publisher], event_time, timedelta(hours=24)) if publisher else 0,
                "signature_valid": True,
            }
            signup_seconds = metadata.get("signupToPurchaseSeconds")
            if signup_seconds is not None:
                online["click_to_conversion_seconds"] = max(0.0, float(signup_seconds))
            request = FraudEvaluationRequest(
                objectType="Conversion",
                objectId=uuid5(NAMESPACE_URL, sample_id),
                ipAddress=ip or None,
                userAgent=row.get("user_agent") or None,
                orderAmount=amount,
                occurredAt=event_time,
                metadata={
                    "source": str(metadata.get("source", row.get("scenario", "Unknown"))),
                    "browser": str(metadata.get("browser", row.get("user_agent", "Unknown"))),
                    "currency": str(metadata.get("currency", "Unknown")),
                },
                features=online,
            )
            samples.append(TrainingSample(sample_id, event_time, label, build_model_features(request)))
            if ip:
                ip_windows[ip].append(event_time)
            if device:
                device_windows[device].append(event_time)
            if publisher:
                publisher_windows[publisher].append(event_time)
        except (KeyError, TypeError, ValueError, OverflowError, json.JSONDecodeError):
            dropped += 1

    if not samples or len({sample.label for sample in samples}) != 2:
        raise ValueError("Training dataset must contain both fraud and normal samples")
    manifest = {
        "featureSchema": schema_document(),
        "featureSchemaVersion": FEATURE_SCHEMA_VERSION,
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
    manifest = {**manifest, "snapshotPath": str(path), "snapshotSha256": sha256_file(path)}
    manifest_path = path.with_suffix(".manifest.json")
    manifest_path.write_text(json.dumps(manifest, indent=2, sort_keys=True) + "\n", encoding="utf-8")
    return manifest_path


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


def _count(values: deque[datetime], now: datetime, window: timedelta) -> int:
    cutoff = now - window
    # A single deque feeds several windows. Mutating it for the shortest window
    # would erase observations needed by the 1h/24h features.
    return sum(1 for value in reversed(values) if value >= cutoff)


def _utc(value: datetime) -> datetime:
    return value.replace(tzinfo=timezone.utc) if value.tzinfo is None else value.astimezone(timezone.utc)
