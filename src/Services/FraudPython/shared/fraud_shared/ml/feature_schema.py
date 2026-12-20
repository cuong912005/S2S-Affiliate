"""Schema đặc trưng cho model đánh giá gian lận."""

from math import cos, log1p, pi, sin
from typing import Any

from ..models import FraudEvaluationRequest

FEATURE_SCHEMA_VERSION = "conv_features_v2"

NUMERIC_FEATURES = (
    "order_amount_log",
    "click_to_conversion_seconds",
    "has_attributed_click",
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
    "missing_ip",
    "missing_user_agent",
    "hour_sin",
    "hour_cos",
    "weekday",
)

CATEGORICAL_FEATURES = ("channel", "currency", "browser_family")
FEATURE_NAMES = (*NUMERIC_FEATURES, *CATEGORICAL_FEATURES)
FORBIDDEN_FEATURES = {
    "label",
    "resolution",
    "review_status",
    "fraud_score",
    "fraud_decision",
    "matched_rules",
    "llm_output",
}

# Chuyển dữ liệu từ FraudEvaluationRequest sang bộ đặc trưng để đánh giá gian lận.
# Buộc vector khớp schema đã đăng ký để serving không âm thầm đổi ý nghĩa đầu vào của model.
def build_model_features(request: FraudEvaluationRequest) -> dict[str, float | str]:
    if request.object_type != "Conversion":
        raise ValueError("The conversion model cannot score click events")
    metadata = request.metadata or {}
    online = request.features
    # Biểu diễn giờ bằng hai tọa độ trên vòng tròn 24 giờ để hai mốc sát nửa đêm nằm gần nhau.
    hour = request.occurred_at.hour + request.occurred_at.minute / 60
    result: dict[str, float | str] = {
        "order_amount_log": log1p(max(0.0, request.order_amount or 0.0)),
        # Giá trị -1 đại diện cho thời điểm thiếu hoặc sai thứ tự. 0 là khoảng cách hợp lệ.
        "click_to_conversion_seconds": _number(online.get("click_to_conversion_seconds"), -1),
        "has_attributed_click": float(_number(online.get("click_to_conversion_seconds"), -1) >= 0),
        "duplicate_order_count_30d": _number(online.get("duplicate_order_count_30d"), 0),
        "ip_conversion_count_5m": _number(online.get("ip_conversion_count_5m"), 0),
        "ip_conversion_count_1h": _number(online.get("ip_conversion_count_1h"), 0),
        "ip_conversion_count_24h": _number(online.get("ip_conversion_count_24h"), 0),
        "device_conversion_count_1h": _number(online.get("device_conversion_count_1h"), 0),
        "device_conversion_count_24h": _number(online.get("device_conversion_count_24h"), 0),
        "publisher_conversion_count_1h": _number(online.get("publisher_conversion_count_1h"), 0),
        "publisher_conversion_count_24h": _number(online.get("publisher_conversion_count_24h"), 0),
        "publisher_conversion_rate_1h": _number(online.get("publisher_conversion_rate_1h"), 0),
        "amount_vs_publisher_avg_30d": _number(online.get("amount_vs_publisher_avg_30d"), 0),
        "failed_signature_count_1h": _number(online.get("failed_signature_count_1h"), 0),
        "signature_valid": _bool_number(online.get("signature_valid")),
        "missing_ip": float(not bool(request.ip_address)),
        "missing_user_agent": float(not bool(request.user_agent)),
        "hour_sin": sin(2 * pi * hour / 24),
        "hour_cos": cos(2 * pi * hour / 24),
        "weekday": float(request.occurred_at.weekday()),
        "channel": _category(metadata.get("channel") or metadata.get("source")),
        "currency": _category(metadata.get("currency")),
        "browser_family": _category(metadata.get("browser") or _browser(request.user_agent)),
    }
    if set(result) != set(FEATURE_NAMES):
        raise RuntimeError("Serving feature vector does not match the registered schema")
    return result


def schema_document() -> dict[str, Any]:
    from ..behavior_history import SEMANTICS_VERSION
    return {
        "version": FEATURE_SCHEMA_VERSION,
        "behaviorSemantics": SEMANTICS_VERSION,
        "historyWindow": "[eventTime-window, eventTime)",
        "objectType": "Conversion",
        "numeric": list(NUMERIC_FEATURES),
        "categorical": list(CATEGORICAL_FEATURES),
        "forbidden": sorted(FORBIDDEN_FEATURES),
    }


def _number(value: Any, default: float) -> float:
    try:
        return float(value) if value is not None else default
    except (TypeError, ValueError, OverflowError):
        return default


def _bool_number(value: Any) -> float:
    if isinstance(value, bool):
        return float(value)
    normalized = str(value or "").strip().lower()
    return 1.0 if normalized in {"1", "true", "yes", "on"} else 0.0


def _category(value: Any) -> str:
    normalized = str(value or "Unknown").strip()
    return normalized[:100] or "Unknown"


def _browser(user_agent: str | None) -> str:
    value = (user_agent or "").lower()
    for browser in ("edge", "chrome", "firefox", "safari", "opera"):
        if browser in value:
            return browser.title()
    return "Unknown"
