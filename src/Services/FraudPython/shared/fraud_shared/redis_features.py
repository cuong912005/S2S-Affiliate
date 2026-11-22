"""Cache-aside for committed immutable inputs, not a second velocity calculator.

Never merge partial Redis windows with DB counts. Eviction/outage only causes a DB
read; cache population happens strictly after the input transaction commits.
"""
import hashlib
import json
import os
from typing import Any
from uuid import UUID

from .behavior_history import SEMANTICS_VERSION
from .models import FraudEvaluationRequest


class RedisFeatureSnapshotCache:
    def __init__(self, client: Any, ttl_seconds: int = 3600) -> None:
        self._client = client
        self._ttl_seconds = ttl_seconds

    @classmethod
    def from_environment(cls):
        url = os.getenv("REDIS_URL")
        if not url:
            return None
        from redis import Redis
        return cls(Redis.from_url(url, decode_responses=True, socket_timeout=2, socket_connect_timeout=2))

    def _key(self, event_id: UUID) -> str:
        return f"fraud:feature-input:{SEMANTICS_VERSION}:{event_id}"

    # Kiểm checksum snapshot trước khi dùng cache để dữ liệu lỗi không thay thế đầu vào đã chốt trong DB.
    def get(self, event_id: UUID) -> FraudEvaluationRequest | None:
        raw = self._client.get(self._key(event_id))
        if raw is None:
            return None
        envelope = json.loads(raw)
        payload = envelope["request"]
        if hashlib.sha256(payload.encode()).hexdigest() != envelope["sha256"]:
            return None
        return FraudEvaluationRequest.model_validate_json(payload)

    # Chỉ ghi nếu khóa chưa tồn tại để cache không sửa lại snapshot bất biến của cùng event.
    def put(self, event_id: UUID, request: FraudEvaluationRequest) -> None:
        payload = request.model_dump_json(by_alias=True)
        self._client.set(self._key(event_id), json.dumps({"request": payload,
            "sha256": hashlib.sha256(payload.encode()).hexdigest()}), ex=self._ttl_seconds, nx=True)
