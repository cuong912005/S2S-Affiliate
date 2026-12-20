"""Tính toán các đặc trưng hành vi từ lịch sử sự kiện để đánh giá gian lận. Các đặc trưng được tính toán từ dữ liệu thô và lịch sử hành vi của người dùng.

Quy tắc tính lịch sử theo thời điểm phát sinh, dùng chung khi dự đoán và huấn luyện.
Với sự kiện tại mốc t, mỗi đối tượng chỉ được tính một lần trong khoảng
[t - độ dài cửa sổ, t). Các sự kiện xảy ra đúng tại t được loại khỏi lịch sử.
Khóa nhận diện có thể là mã băm có thêm salt trong PostgreSQL hoặc ID tạm
khi huấn luyện. Đầu vào được tách khỏi nhãn và kết quả nghiệp vụ về sau.
"""
from bisect import bisect_left, bisect_right
from dataclasses import dataclass
from datetime import datetime, timedelta, timezone
from typing import Callable, Iterable

from .models import FraudEvaluationRequest

SEMANTICS_VERSION = "behavior_event_time_v2"


def utc(value: datetime) -> datetime:
    return value.replace(tzinfo=timezone.utc) if value.tzinfo is None else value.astimezone(timezone.utc)


@dataclass(frozen=True)
class Observation:
    object_type: str
    object_id: str
    occurred_at: datetime
    campaign: str | None = None
    publisher: str | None = None
    ip: str | None = None
    device: str | None = None
    order: str | None = None
    amount: float | None = None
    currency: str | None = None
    signature_valid: bool | None = None

    @classmethod
    def from_request(cls, request: FraudEvaluationRequest, identity: Callable = lambda namespace, value: value):
        metadata = request.metadata or {}
        signature = metadata.get("signatureValid", "").lower()
        return cls(request.object_type, str(request.object_id), utc(request.occurred_at),
            str(request.campaign_id) if request.campaign_id else None,
            str(request.publisher_id) if request.publisher_id else None,
            identity("ip", request.ip_address), identity("device", metadata.get("deviceId")),
            identity("order", metadata.get("orderId")), request.order_amount,
            metadata.get("currency", "").strip().upper() or None,
            True if signature in {"true", "1"} else False if signature in {"false", "0"} else None)

    @property
    def key(self):
        return self.object_type, self.object_id


# Chỉ dùng quan sát trước thời điểm đích và loại trùng đối tượng để không đếm chính sự kiện đang chấm.
def behavior_features(target: Observation, observations: Iterable[Observation]) -> dict:
    # Lần đầu quan sát một đối tượng quyết định dữ liệu sử dụng, kể cả khi ID sự kiện bị trùng.
    distinct = {}
    for item in observations:
        if item.key != target.key and target.occurred_at - timedelta(days=30) <= item.occurred_at < target.occurred_at:
            distinct.setdefault(item.key, item)
    conversions = [item for item in distinct.values() if item.object_type == "Conversion"]

    def count(rows, field, value, seconds):
        return sum(getattr(item, field) == value and item.occurred_at >= target.occurred_at - timedelta(seconds=seconds)
                   for item in rows) if value is not None else 0

    # Cùng một lịch sử tạo các số đếm theo IP, thiết bị và publisher cho từng cửa sổ.
    result = {}
    for field, prefix, windows in (("ip", "ip", (300, 3600, 86400)),
                                    ("device", "device", (3600, 86400)),
                                    ("publisher", "publisher", (3600, 86400))):
        for seconds in windows:
            suffix = {300: "5m", 3600: "1h", 86400: "24h"}[seconds]
            result[f"{prefix}_conversion_count_{suffix}"] = count(conversions, field, getattr(target, field), seconds)
    clicks = [item for item in distinct.values() if item.object_type == "Click"]
    result["publisher_click_count_1h"] = count(clicks, "publisher", target.publisher, 3600)
    # Tỷ lệ bằng số đơn chia cho số click trong 1 giờ, mặc định 0 khi chưa có click.
    result["publisher_conversion_rate_1h"] = (result["publisher_conversion_count_1h"] / result["publisher_click_count_1h"]
        if result["publisher_click_count_1h"] else 0.0)
    result["duplicate_order_count_30d"] = sum(item.order == target.order and item.campaign == target.campaign
        for item in conversions) if target.order and target.campaign else 0
    # Mức tham chiếu giá trị đơn lấy từ cùng publisher và cùng loại tiền trong 30 ngày.
    amounts = [item.amount for item in conversions if target.publisher and target.currency
        and target.currency != "UNKNOWN" and item.publisher == target.publisher
        and item.currency == target.currency and item.amount is not None]
    average = sum(amounts) / len(amounts) if amounts else None
    result["publisher_avg_amount_30d"] = average
    result["amount_vs_publisher_avg_30d"] = target.amount / average if average and target.amount is not None else None
    result["failed_signature_count_1h"] = count([item for item in conversions if item.signature_valid is False], "ip", target.ip, 3600)
    return result


class BehaviorHistory:
    """Lập chỉ mục lịch sử theo thời gian để huấn luyện và kiểm thử phát lại nhất quán."""
    def __init__(self):
        self._records = {}
        self._indexes = {}

    # Một đối tượng giữ quan sát đầu tiên để phát lại không làm tăng các chỉ số tốc độ.
    def record(self, request: FraudEvaluationRequest) -> None:
        item = Observation.from_request(request)
        if item.key in self._records:
            if self._records[item.key] != item:
                raise ValueError("Conflicting observation for the same business object")
            return
        self._records[item.key] = item
        for field in ("ip", "device", "publisher", "order"):
            value = getattr(item, field)
            if value is None:
                continue
            times, keys = self._indexes.setdefault((field, value), ([], []))
            # Chèn thời điểm và khóa ở cùng vị trí để hai danh sách luôn đồng bộ.
            index = bisect_right(times, item.occurred_at)
            times.insert(index, item.occurred_at)
            keys.insert(index, item.key)

    def load_behavior_features(self, request: FraudEvaluationRequest) -> dict:
        target = Observation.from_request(request)
        candidates = set()
        for field, days in (("ip", 1), ("device", 1), ("publisher", 30), ("order", 30)):
            times, keys = self._indexes.get((field, getattr(target, field)), ([], []))
            # Lấy cả đầu cửa sổ và loại các sự kiện đúng thời điểm đang chấm.
            lower = bisect_left(times, target.occurred_at - timedelta(days=days))
            upper = bisect_left(times, target.occurred_at)
            candidates.update(keys[lower:upper])
        return behavior_features(target, (self._records[key] for key in sorted(candidates)))
