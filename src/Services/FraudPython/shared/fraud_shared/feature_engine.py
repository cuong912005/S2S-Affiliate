"""Chuyển dữ liệu từ FraudEvaluationRequest sang bộ đặc trưng để đánh giá gian lận. Các đặc trưng được tính toán từ dữ liệu thô và lịch sử hành vi của người dùng."""
import logging
from datetime import datetime, timezone
from typing import Protocol

from .models import FraudEvaluationRequest

FEATURE_SCHEMA_VERSION = "fraud_features_v2"
logger = logging.getLogger(__name__)


class BehaviorFeatureProvider(Protocol):
    def load_behavior_features(self, request: FraudEvaluationRequest) -> dict[str, str | int | float | bool | None]: ...


class CompositeFeatureProvider:
    def __init__(self, providers: list[BehaviorFeatureProvider]) -> None:
        self._providers = providers

    def load_behavior_features(self, request: FraudEvaluationRequest) -> dict[str, str | int | float | bool | None]:
        for provider in self._providers:
            try:
                values = provider.load_behavior_features(request)
            except Exception:
                logger.exception("Fraud feature provider failed; continuing with the remaining providers")
                continue
            # Tỷ lệ và các số đếm tương ứng phải lấy từ cùng một ảnh chụp dữ liệu.
            return values
        return {}


class FeatureExtractor:
    def __init__(self, provider: BehaviorFeatureProvider | None = None, *, strict: bool = False) -> None:
        self._provider = provider
        self._strict = strict

    def enrich(self, request: FraudEvaluationRequest) -> FraudEvaluationRequest:
        # Gắn bộ đặc trưng vào bản sao của yêu cầu gốc.
        return request.model_copy(update={"features": self.extract(request)})

    # Giữ ngữ cảnh request và lịch sử trong cùng lần trích xuất để các tỷ lệ không ghép từ snapshot lệch nhau.
    def extract(self, request: FraudEvaluationRequest) -> dict[str, str | int | float | bool | None]:
        metadata = request.metadata or {}
        features: dict[str, str | int | float | bool | None] = {
            "missing_ip": not bool(request.ip_address),
            "missing_user_agent": not bool(request.user_agent),
            "order_amount": request.order_amount,
            "event_hour_utc": request.occurred_at.hour,
            "event_weekday_utc": request.occurred_at.weekday(),
            "has_device_id": bool(metadata.get("deviceId")),
            "repeat_order": _as_bool(metadata.get("repeat_order") or metadata.get("repeatOrder")),
            "signature_valid": _as_optional_bool(metadata.get("signatureValid")),
        }

        for key in ("velocity_5m", "velocity_1h", "velocity_24h", "click_rate"):
            value = _as_number(metadata.get(key))
            if value is not None:
                features[key] = value

        click_timestamp = metadata.get("clickTimestamp")
        if click_timestamp:
            try:
                clicked_at = datetime.fromisoformat(click_timestamp.replace("Z", "+00:00"))
                clicked_at = clicked_at.replace(tzinfo=timezone.utc) if clicked_at.tzinfo is None else clicked_at.astimezone(timezone.utc)
                # Khoảng cách 0 giây có nghĩa hai mốc trùng nhau. Lượt nhấp ở tương lai được đánh dấu riêng.
                duration = (request.occurred_at - clicked_at).total_seconds()
                features["click_to_conversion_seconds"] = duration if duration >= 0 else None
                features["invalid_click_time"] = duration < 0
            except ValueError:
                features["click_to_conversion_seconds"] = None

        if self._provider is not None:
            try:
                # Dùng giá trị từ lịch sử đã tính nếu trùng tên với trường lấy từ metadata.
                features.update(self._provider.load_behavior_features(request))
            except Exception:
                if self._strict:
                    raise
                logger.exception("Could not load historical fraud features; using request-local features")

        return features


def _as_number(value: str | None) -> float | None:
    if value is None:
        return None
    try:
        return float(value)
    except (TypeError, ValueError):
        return None


def _as_bool(value: str | None) -> bool:
    return bool(_as_optional_bool(value))


def _as_optional_bool(value: str | None) -> bool | None:
    if value is None:
        return None
    normalized = str(value).strip().lower()
    if normalized in {"1", "true", "yes", "on"}:
        return True
    if normalized in {"0", "false", "no", "off"}:
        return False
    return None
