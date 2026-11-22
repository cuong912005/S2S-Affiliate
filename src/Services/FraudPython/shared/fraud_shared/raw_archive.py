import json
import os
from datetime import datetime
from uuid import UUID


class RawEventArchive:
    def __init__(self, endpoint: str, access_key: str, secret_key: str, bucket: str, secure: bool = False) -> None:
        from minio import Minio

        self._client = Minio(endpoint, access_key=access_key, secret_key=secret_key, secure=secure)
        self._bucket = bucket
        self._initialized = False

    @classmethod
    # Chỉ bật lưu trữ theo cấu hình để môi trường không có kho object vẫn khởi tạo được dịch vụ.
    def from_environment(cls) -> "RawEventArchive | None":
        if os.getenv("FRAUD_STORAGE_ENABLED", "").lower() == "false":
            return None
        if os.getenv("S3_BACKEND") == "aws":
            if os.getenv("FRAUD_STORAGE_ENABLED", "false").lower() != "true":
                return None
            return AwsRawEventArchive(os.environ["FRAUD_RAW_BUCKET"])
        endpoint = os.getenv("MINIO_ENDPOINT")
        access_key = os.getenv("MINIO_ACCESS_KEY")
        secret_key = os.getenv("MINIO_SECRET_KEY")
        if not endpoint or not access_key or not secret_key:
            return None
        return cls(
            endpoint,
            access_key,
            secret_key,
            os.getenv("FRAUD_RAW_BUCKET", "fraud-raw"),
            os.getenv("MINIO_SECURE", "false").lower() in {"1", "true", "yes", "on"},
        )

    def put(self, event_id: UUID, topic: str, occurred_at: datetime, payload: str) -> None:
        from io import BytesIO

        if not self._initialized:
            if not self._client.bucket_exists(self._bucket):
                self._client.make_bucket(self._bucket)
            self._initialized = True
        day = occurred_at.astimezone().strftime("%Y/%m/%d")
        object_name = f"bronze/{topic}/{day}/{event_id}.json"
        body = json.dumps(
            {"eventId": str(event_id), "topic": topic, "archivedAt": datetime.now().astimezone().isoformat(), "payload": json.loads(payload)},
            ensure_ascii=False,
            separators=(",", ":"),
        ).encode("utf-8")
        self._client.put_object(self._bucket, object_name, BytesIO(body), len(body), content_type="application/json")


class AwsRawEventArchive(RawEventArchive):
    def __init__(self, bucket: str) -> None:
        from fraud_shared.aws_s3 import s3_client

        self._client = s3_client()
        self._bucket = bucket

    def put(self, event_id: UUID, topic: str, occurred_at: datetime, payload: str) -> None:
        day = occurred_at.astimezone().strftime("%Y/%m/%d")
        body = json.dumps(
            {"eventId": str(event_id), "topic": topic,
             "archivedAt": datetime.now().astimezone().isoformat(), "payload": json.loads(payload)},
            ensure_ascii=False, separators=(",", ":"),
        ).encode("utf-8")
        self._client.put_object(
            Bucket=self._bucket, Key=f"bronze/{topic}/{day}/{event_id}.json",
            Body=body, ContentType="application/json",
        )
