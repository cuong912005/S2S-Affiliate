import importlib
import sys
from types import SimpleNamespace

import pytest

from fraud_shared.kafka_config import common_kafka_config


def test_kafka_sasl_requires_credentials(monkeypatch):
    monkeypatch.setenv("KAFKA_SECURITY_PROTOCOL", "SASL_SSL")
    monkeypatch.delenv("KAFKA_SASL_USERNAME", raising=False)
    with pytest.raises(ValueError, match="KAFKA_SASL_USERNAME"):
        common_kafka_config("broker:9096")


def test_kafka_security_reaches_client_config(monkeypatch):
    monkeypatch.setenv("KAFKA_SECURITY_PROTOCOL", "SASL_SSL")
    monkeypatch.setenv("KAFKA_SASL_USERNAME", "test-user")
    monkeypatch.setenv("KAFKA_SASL_PASSWORD", "test-password")
    config = common_kafka_config("broker:9096")
    assert config["security.protocol"] == "SASL_SSL"
    assert config["sasl.mechanism"] == "SCRAM-SHA-512"
    assert config["sasl.username"] == "test-user"


def test_aws_client_uses_credential_chain(monkeypatch):
    calls = []
    monkeypatch.setenv("AWS_REGION", "ap-southeast-1")
    monkeypatch.setitem(sys.modules, "boto3", SimpleNamespace(client=lambda *a, **kw: calls.append((a, kw))))
    from fraud_shared.aws_s3 import s3_client
    s3_client()
    assert calls == [(("s3",), {"region_name": "ap-southeast-1"})]


def test_aws_archive_needs_no_minio_keys_or_bucket_admin(monkeypatch):
    from datetime import datetime, timezone
    from uuid import uuid4
    calls = []
    client = SimpleNamespace(put_object=lambda **kw: calls.append(kw))
    monkeypatch.setenv("S3_BACKEND", "aws")
    monkeypatch.setenv("FRAUD_STORAGE_ENABLED", "true")
    monkeypatch.setenv("FRAUD_RAW_BUCKET", "test-raw")
    from fraud_shared import aws_s3
    monkeypatch.setattr(aws_s3, "s3_client", lambda: client)
    from fraud_shared.raw_archive import RawEventArchive
    archive = RawEventArchive.from_environment()
    assert archive is not None
    archive.put(uuid4(), "test.event", datetime.now(timezone.utc), '{"value":1}')
    assert calls[0]["Bucket"] == "test-raw"
    assert calls[0]["Key"].startswith("bronze/test.event/")


def test_required_fraud_database_does_not_fall_back(monkeypatch):
    from fraud_shared.repository import FraudRepository
    monkeypatch.setenv("FRAUD_REQUIRE_DATABASE", "true")
    monkeypatch.delenv("DATABASE_URL", raising=False)
    with pytest.raises(ValueError, match="DATABASE_URL"):
        FraudRepository.from_environment()
