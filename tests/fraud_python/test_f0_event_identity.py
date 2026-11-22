"""Core outbox replay keeps the existing Fraud worker's business effect stable."""
import importlib.util
import json
from pathlib import Path
from uuid import uuid4

import pytest


@pytest.fixture
def worker(monkeypatch):
    pytest.importorskip("confluent_kafka", reason="Run worker identity tests in its Python 3.12 runtime; Kafka client 2.8 has no Python 3.14 wheel.")
    for key in ("DATABASE_URL", "REDIS_URL", "RAW_EVENT_ARCHIVE_DIR"):
        monkeypatch.delenv(key, raising=False)
    monkeypatch.setenv("FRAUD_REQUIRE_DATABASE", "false")
    monkeypatch.setenv("FRAUD_STORAGE_ENABLED", "false")
    monkeypatch.setenv("LLM_ENABLED", "false")
    path = Path(__file__).resolve().parents[2] / "src/Services/FraudPython/fraud-worker/app/main.py"
    spec = importlib.util.spec_from_file_location("f0_identity_worker", path)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


class Inbox:
    def __init__(self):
        self.statuses = {}
        self.saved = []

    def begin_event(self, event_id, *args):
        return self.statuses.get(event_id, "Pending")

    def load_event_output(self, event_id):
        return None

    def freeze_event_request(self, event_id, request, cache):
        from fraud_shared.feature_engine import FeatureExtractor
        return FeatureExtractor().enrich(request)

    def save_result(self, event_id, *args):
        self.saved.append(event_id)
        return args[-1]

    def mark_event(self, event_id, status, *args):
        self.statuses[event_id] = status


class Producer:
    def __init__(self):
        self.messages = []

    def produce(self, topic, key, value, on_delivery):
        self.messages.append((topic, key, json.loads(value)))
        on_delivery(None, None)

    def flush(self, timeout):
        return 0


@pytest.mark.parametrize("topic", ["click.received", "conversion.created"])
def test_replayed_outbox_event_does_not_repeat_fraud_save_or_publish(worker, topic):
    object_id = str(uuid4())
    payload = {
        "eventId": str(uuid4()), "schemaVersion": 1, "correlationId": "f0-cdc",
        "occurredAt": "2026-11-01T00:00:00Z", "campaignId": str(uuid4()), "publisherId": str(uuid4()),
    }
    if topic == "click.received":
        payload.update(clickId=object_id, trackingLinkId=str(uuid4()), clickedAt=payload["occurredAt"],
                       eventType="ClickReceivedEvent", ipAddress="127.0.0.1", userAgent="f0-test")
    else:
        payload.update(conversionId=object_id, clickId=str(uuid4()), orderId="test-order", orderAmount=100,
                       commissionAmount=10, convertedAt=payload["occurredAt"], eventType="ConversionCreatedEvent")
    inbox, producer = Inbox(), Producer()
    worker.repository = inbox
    worker.raw_archive = None
    worker.redis_feature_store = None
    assert worker.process_message(topic, 0, 1, json.dumps(payload), payload, producer) is True
    assert worker.process_message(topic, 0, 2, json.dumps(payload), payload, producer) is False
    assert len(inbox.saved) == 1
    assert len(producer.messages) == 1
    assert producer.messages[0][1] == object_id
    assert producer.messages[0][2]["correlationId"] == "f0-cdc"
