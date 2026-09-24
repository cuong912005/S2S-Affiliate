import hashlib
import os
from datetime import timezone
from typing import Any

from .models import FraudEvaluationRequest


class RedisBehaviorFeatureStore:
    def __init__(self, client: Any, hash_salt: str) -> None:
        self._client = client
        self._hash_salt = hash_salt

    @classmethod
    def from_environment(cls) -> "RedisBehaviorFeatureStore | None":
        url = os.getenv("REDIS_URL")
        if not url:
            return None
        from redis import Redis

        return cls(Redis.from_url(url, decode_responses=True), os.getenv("FRAUD_HASH_SALT", "local-development-salt"))

    def load_behavior_features(self, request: FraudEvaluationRequest) -> dict[str, int | float]:
        timestamp = request.occurred_at.astimezone(timezone.utc).timestamp()
        keys = self._keys(request)
        pipe = self._client.pipeline(transaction=False)
        for key, window in keys:
            pipe.zremrangebyscore(key, 0, timestamp - window)
            pipe.zcount(key, timestamp - window, timestamp)
        results = pipe.execute()
        counts = [int(results[index]) for index in range(1, len(results), 2)]
        names = [name for name, _, _ in self._feature_keys(request)]
        features = dict(zip(names, counts, strict=True))
        click_count = features.get("publisher_click_count_1h", 0)
        features["publisher_conversion_rate_1h"] = (
            features.get("publisher_conversion_count_1h", 0) / click_count if click_count else 0
        )
        return features

    def record(self, request: FraudEvaluationRequest) -> None:
        timestamp = request.occurred_at.astimezone(timezone.utc).timestamp()
        member = str(request.object_id)
        pipe = self._client.pipeline(transaction=False)
        signature_valid = str((request.metadata or {}).get("signatureValid", "")).strip().lower()
        for name, key, window in self._feature_keys(request):
            if name == "publisher_click_count_1h" and request.object_type != "Click":
                continue
            if name == "publisher_conversion_count_1h" and request.object_type != "Conversion":
                continue
            if name == "failed_signature_count_1h" and signature_valid not in {"0", "false", "no", "off"}:
                continue
            pipe.zadd(key, {member: timestamp})
            pipe.expire(key, int(window) + 300)
        pipe.execute()

    def _keys(self, request: FraudEvaluationRequest) -> list[tuple[str, int]]:
        return [(key, window) for _, key, window in self._feature_keys(request)]

    def _feature_keys(self, request: FraudEvaluationRequest) -> list[tuple[str, str, int]]:
        metadata = request.metadata or {}
        dimensions = [
            ("ip_conversion_count_5m", "ip", request.ip_address, 300),
            ("ip_conversion_count_1h", "ip", request.ip_address, 3600),
            ("device_conversion_count_1h", "device", metadata.get("deviceId"), 3600),
            ("failed_signature_count_1h", "failed-signature", request.ip_address, 3600),
            ("publisher_click_count_1h", "publisher-click", str(request.publisher_id) if request.publisher_id else None, 3600),
            ("publisher_conversion_count_1h", "publisher", str(request.publisher_id) if request.publisher_id else None, 3600),
        ]
        return [
            (name, f"fraud:velocity:{namespace}:{self._hash(namespace, value)}:{window}", window)
            for name, namespace, value, window in dimensions
            if value
        ]

    def _hash(self, namespace: str, value: str) -> str:
        return hashlib.sha256(f"{self._hash_salt}:{namespace}:{value.strip()}".encode("utf-8")).hexdigest()
