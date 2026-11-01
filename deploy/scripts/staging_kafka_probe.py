"""Run inside fraud-worker via stdin; uses its injected transport credentials."""
from datetime import datetime, timezone
import json
import time
from uuid import uuid4

from confluent_kafka import Consumer, Producer, TopicPartition
from fraud_shared.kafka_config import common_kafka_config

consumer = Consumer({**common_kafka_config(), "group.id": f"staging-smoke-{uuid4()}",
                     "enable.auto.commit": False, "auto.offset.reset": "latest"})
topic = "fraud.evaluated"
topic_metadata = consumer.list_topics(topic, timeout=15).topics[topic]
if topic_metadata.error is not None:
    raise RuntimeError(f"Kafka output topic unavailable: {topic_metadata.error}")
partitions = []
for partition_id in sorted(topic_metadata.partitions):
    partition = TopicPartition(topic, partition_id)
    _, end = consumer.get_watermark_offsets(partition, timeout=15)
    partitions.append(TopicPartition(topic, partition_id, end))
consumer.assign(partitions)
object_id = str(uuid4())
event = {
    "eventId": str(uuid4()), "eventType": "ConversionCreated",
    "occurredAt": datetime.now(timezone.utc).isoformat(),
    "conversionId": object_id, "campaignId": str(uuid4()), "orderId": f"staging-{uuid4()}",
    "orderAmount": 100000, "commissionAmount": 1000,
    "convertedAt": datetime.now(timezone.utc).isoformat(),
}
producer = Producer(common_kafka_config())
errors = []
producer.produce("conversion.created", key=object_id, value=json.dumps(event),
                 on_delivery=lambda error, message: errors.append(str(error)) if error else None)
assert producer.flush(15) == 0 and not errors, "Kafka delivery failed"
deadline = time.monotonic() + 45
try:
    while time.monotonic() < deadline:
        message = consumer.poll(1)
        if message is None or message.error():
            continue
        result = json.loads(message.value())
        if result.get("objectId") == object_id:
            print(json.dumps({"resultReceived": True, "objectId": object_id}))
            break
    else:
        raise RuntimeError("Timed out waiting for correlated fraud.evaluated")
finally:
    consumer.close()
