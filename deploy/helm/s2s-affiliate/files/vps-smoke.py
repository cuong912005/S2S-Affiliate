"""HTTP boundaries and a correlated outbox/CDC/worker transaction."""
from datetime import datetime, timezone
import json
import os
import re
import time
from urllib.error import HTTPError
from urllib.request import Request, urlopen
from uuid import uuid4

import psycopg
from confluent_kafka import Consumer, TopicPartition
from fraud_shared.kafka_config import common_kafka_config

checks = {}


def http(path, body=None):
    request = Request("http://frontend" + path, data=json.dumps(body).encode() if body is not None else None,
                      headers={"Content-Type": "application/json"} if body is not None else {})
    try:
        with urlopen(request, timeout=10) as response:
            return response.status, response.read()
    except HTTPError as error:
        return error.code, error.read()


def main():
    status, html = http("/")
    checks["frontend"] = status == 200
    asset = re.search(r'src="([^"]+\.js)"', html.decode())
    checks["frontendAsset"] = bool(asset) and http(asset[1])[0] == 200
    status, challenge = http("/management/api/v1/auth/captcha")
    checks["captchaChallenge"] = status == 200 and json.loads(challenge)["data"]["imageDataUrl"].startswith("data:image/png;base64,")
    status, body = http("/management/api/v1/auth/login", {"email": "vps-probe@example.invalid", "password": "invalid-probe-password"})
    checks["captchaRequired"] = status == 400 and json.loads(body).get("errorCode") == "captcha_required"
    checks["protectedApiRejectsAnonymous"] = http("/management/api/v1/auth/me")[0] == 401
    if not all(checks.values()):
        raise RuntimeError("HTTP smoke failed")
    values = dict(part.split("=", 1) for part in os.environ["ConnectionStrings__CoreDatabase"].split(";") if "=" in part)
    core = psycopg.connect(host=values["Host"], port=values.get("Port", "5432"), dbname=values["Database"],
                           user=values["Username"], password=values["Password"], connect_timeout=10)
    object_id, event_id = str(uuid4()), str(uuid4())
    consumer = Consumer({**common_kafka_config(), "group.id": "vps-release-" + str(uuid4()),
                         "enable.auto.commit": False, "auto.offset.reset": "latest"})
    try:
        topic = "fraud.evaluated"
        metadata = consumer.list_topics(topic, timeout=15).topics[topic]
        if metadata.error:
            raise RuntimeError("Output topic unavailable")
        parts = []
        for pid in sorted(metadata.partitions):
            partition = TopicPartition(topic, pid)
            _, end = consumer.get_watermark_offsets(partition, timeout=10)
            parts.append(TopicPartition(topic, pid, end))
        consumer.assign(parts)
        now = datetime.now(timezone.utc).isoformat()
        event = {"eventId": event_id, "eventType": "ConversionCreated", "occurredAt": now, "conversionId": object_id,
                 "campaignId": str(uuid4()), "orderId": "vps-cd-" + object_id, "orderAmount": 100000,
                 "commissionAmount": 1000, "convertedAt": now, "currency": "VND"}
        with core:
            core.execute("insert into outbox_messages(id,topic,message_key,payload_json,occurred_at,created_at,row_version) "
                         "values(%s,'conversion.created',%s,%s,now(),now(),decode('0000000000000001','hex'))",
                         (event_id, object_id, json.dumps(event)))
        deadline = time.monotonic() + 90
        while time.monotonic() < deadline:
            message = consumer.poll(1)
            if message is None or message.error():
                continue
            result = json.loads(message.value())
            if result.get("objectId") == object_id:
                checks["coreOutboxCdcKafkaWorker"] = True
                break
        else:
            raise RuntimeError("Correlated worker output timed out")
        with psycopg.connect(os.environ["DATABASE_URL"], connect_timeout=10) as fraud:
            checks["fraudResultPersisted"] = fraud.execute("select count(*) from fraud_results where object_id=%s", (object_id,)).fetchone()[0] == 1
        if not all(checks.values()):
            raise RuntimeError("Data pipeline smoke failed")
        print(json.dumps({"passed": True, "sha": os.environ["RELEASE_SHA"], "checks": checks,
                          "scoringMode": result.get("scoringMode"), "modelVersion": result.get("modelVersion")}))
    finally:
        consumer.close()
        core.close()


try:
    main()
except Exception as error:
    print(json.dumps({"passed": False, "checks": checks, "error_type": type(error).__name__}))
    raise SystemExit(1) from None
