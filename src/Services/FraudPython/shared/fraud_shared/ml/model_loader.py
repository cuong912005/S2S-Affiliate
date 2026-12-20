'''Đánh giá gian lận theo model học máy. Model được lưu trong Fraud DB và tải từ S3'''

import hashlib
import logging
import os
from dataclasses import dataclass
from pathlib import Path
from tempfile import NamedTemporaryFile
from threading import Lock
from time import monotonic, perf_counter
from typing import Any, Protocol
from urllib.parse import urlparse
from urllib.request import url2pathname
from uuid import UUID

from ..models import FraudEvaluationRequest, FraudModelVersion
from .feature_schema import FEATURE_SCHEMA_VERSION, build_model_features

logger = logging.getLogger(__name__)


class ModelRegistryProvider(Protocol):
    def load_serving_models(self, object_type: str) -> list[FraudModelVersion]: ...


@dataclass(frozen=True)
class ModelScore:
    model_id: UUID
    model_version: str
    probability: float
    score: float
    mode: str
    inference_ms: float
    features: dict[str, float | str]


@dataclass(frozen=True)
class _LoadedModel:
    metadata: FraudModelVersion
    estimator: Any


class ModelScorer:
    def __init__(self, registry: ModelRegistryProvider, refresh_seconds: float | None = None) -> None:
        self._registry = registry
        self._refresh_seconds = refresh_seconds if refresh_seconds is not None else float(os.getenv("FRAUD_MODEL_REFRESH_SECONDS", "30"))
        self._loaded: dict[UUID, _LoadedModel] = {}
        self._expires_at = 0.0
        self._lock = Lock()
        self._last_error: str | None = None

    @property
    def status(self) -> dict[str, str | None]:
        return {
            "modelVersion": ",".join(sorted(item.metadata.version for item in self._loaded.values())) or None,
            "mode": ",".join(sorted(item.metadata.status.value for item in self._loaded.values())) or None,
            "lastError": self._last_error,
        }

    # invalidate cache để tải lại model từ S3 trong lần score tiếp theo. Dùng khi có thông báo model mới.
    def invalidate(self) -> None:
        self._expires_at = 0.0

    def score(self, request: FraudEvaluationRequest) -> ModelScore | None:
        if request.object_type != "Conversion":
            return None
        loaded = self._get_model(request)
        if loaded is None:
            return None
        features = build_model_features(request)
        started = perf_counter()
        # Một dòng đặc trưng cho một Conversion. Cột 1 là xác suất lớp gian lận.
        probability = float(loaded.estimator.predict_proba([features])[0][1])
        elapsed_ms = (perf_counter() - started) * 1000
        if not 0 <= probability <= 1:
            raise ValueError("Model returned an invalid probability")
        return ModelScore(
            model_id=loaded.metadata.model_id,
            model_version=loaded.metadata.version,
            probability=probability,
            score=round(probability * 100, 4),
            mode=loaded.metadata.status.value,
            inference_ms=elapsed_ms,
            features=features,
        )

    def _get_model(self, request: FraudEvaluationRequest) -> _LoadedModel | None:
        now = monotonic()
        if now < self._expires_at:
            return self._select_model(request)
        with self._lock:
            if monotonic() < self._expires_at:
                return self._select_model(request)
            try:
                candidates = self._registry.load_serving_models("Conversion")
                refreshed: dict[UUID, _LoadedModel] = {}
                for candidate in candidates:
                    existing = self._loaded.get(candidate.model_id)
                    if existing and existing.metadata.artifact_sha256 == candidate.artifact_sha256 and existing.metadata.status == candidate.status:
                        refreshed[candidate.model_id] = existing
                        continue
                    refreshed[candidate.model_id] = _LoadedModel(candidate, _load_estimator(candidate))
                    logger.info("Loaded fraud model %s in %s mode", candidate.version, candidate.status.value)
                self._loaded = refreshed
                self._last_error = None
            except Exception as error:
                self._last_error = f"{type(error).__name__}: {error}"[:500]
                logger.exception("Could not refresh fraud model; keeping last-known-good or rule-only fallback")
            self._expires_at = monotonic() + self._refresh_seconds
            return self._select_model(request)

    # Ưu tiên đúng chế độ canary, active hoặc shadow để model thử không vô tình thay model chính.
    def _select_model(self, request: FraudEvaluationRequest) -> _LoadedModel | None:
        by_mode = {item.metadata.status.value: item for item in self._loaded.values()}
        canary = by_mode.get("Canary")
        if canary and _canary_selected(self._registry, request):
            return canary
        # Ngoài nhóm chạy thử, dùng Active nếu có. Shadow chỉ dùng khi không có Canary.
        return by_mode.get("Active") or (None if canary else by_mode.get("Shadow"))


def _canary_selected(registry: ModelRegistryProvider, request: FraudEvaluationRequest) -> bool:
    try:
        load_policy = getattr(registry, "load_active_policy")
        percentage = float(load_policy().canary_percentage)
    except Exception:
        logger.exception("Could not load canary percentage; canary scoring is disabled for this request")
        percentage = 0.0
    bucket = int(hashlib.sha256(str(request.object_id).encode("ascii")).hexdigest()[:8], 16) % 10_000
    return bucket < int(percentage * 100)


# Kiểm tra lược đồ, checksum và định dạng được phép trước khi nạp model.
def _load_estimator(metadata: FraudModelVersion) -> Any:
    if metadata.feature_schema_version != FEATURE_SCHEMA_VERSION:
        raise ValueError(f"Unsupported feature schema {metadata.feature_schema_version}")
    path, temporary = _materialize(metadata.artifact_uri)
    try:
        if _sha256(path) != metadata.artifact_sha256:
            raise ValueError("Model artifact checksum mismatch")
        import skops.io as sio

        unknown = sio.get_untrusted_types(file=path)
        allowed_prefixes = ("sklearn.", "numpy.", "fraud_shared.")
        if any(not item.startswith(allowed_prefixes) for item in unknown):
            raise ValueError(f"Model artifact contains untrusted type(s): {unknown}")
        estimator = sio.load(path, trusted=unknown)
        # Chạy thử dự đoán bằng một mẫu cố định để phát hiện model không nhận schema hiện tại.
        estimator.predict_proba([build_model_features(_golden_request())])
        return estimator
    finally:
        if temporary:
            path.unlink(missing_ok=True)


def _materialize(uri: str) -> tuple[Path, bool]:
    parsed = urlparse(uri)
    if parsed.scheme in {"", "file"}:
        raw_path = url2pathname(parsed.path) if parsed.scheme else uri
        if parsed.scheme == "file" and parsed.netloc:
            raw_path = f"//{parsed.netloc}{raw_path}"
        return Path(raw_path).resolve(), False
    if parsed.scheme != "s3":
        raise ValueError("Only file:// and s3:// model artifacts are supported")
    if os.getenv("S3_BACKEND", "minio") == "aws":
        from fraud_shared.aws_s3 import s3_client

        temporary = NamedTemporaryFile(prefix="fraud-model-", suffix=".skops", delete=False)
        temporary.close()
        try:
            s3_client().download_file(parsed.netloc, parsed.path.lstrip("/"), temporary.name)
        except Exception:
            Path(temporary.name).unlink(missing_ok=True)
            raise
        return Path(temporary.name), True
    from minio import Minio

    endpoint = os.environ["MINIO_ENDPOINT"]
    client = Minio(
        endpoint,
        access_key=os.environ["MINIO_ACCESS_KEY"],
        secret_key=os.environ["MINIO_SECRET_KEY"],
        secure=os.getenv("MINIO_SECURE", "false").lower() in {"1", "true", "yes"},
    )
    temporary = NamedTemporaryFile(prefix="fraud-model-", suffix=".skops", delete=False)
    temporary.close()
    client.fget_object(parsed.netloc, parsed.path.lstrip("/"), temporary.name)
    return Path(temporary.name), True


def _sha256(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as handle:
        for chunk in iter(lambda: handle.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


def _golden_request() -> FraudEvaluationRequest:
    return FraudEvaluationRequest(
        objectType="Conversion",
        objectId="00000000-0000-0000-0000-000000000001",
        orderAmount=1_000_000,
        occurredAt="2026-01-01T00:00:00Z",
        metadata={"channel": "Unknown", "currency": "VND", "browser": "Unknown"},
    )
