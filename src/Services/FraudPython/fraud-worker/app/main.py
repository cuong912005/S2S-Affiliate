import json
import os
import signal
from datetime import datetime
from typing import Any

from confluent_kafka import Consumer, Producer

from fraud_shared.evaluator import FraudEvaluator
from fraud_shared.models import (
    ClickReceivedEvent,
    ConversionCreatedEvent,
    FraudEvaluatedEvent,
    FraudEvaluationRequest,
)

KAFKA_BOOTSTRAP_SERVERS = os.getenv("KAFKA_BOOTSTRAP_SERVERS", "localhost:9092")
GROUP_ID = os.getenv("FRAUD_WORKER_GROUP_ID", "fraud-worker")
CLICK_TOPIC = os.getenv("CLICK_TOPIC", "click.received")
CONVERSION_TOPIC = os.getenv("CONVERSION_TOPIC", "conversion.created")
FRAUD_TOPIC = os.getenv("FRAUD_TOPIC", "fraud.evaluated")

running = True
evaluator = FraudEvaluator()


def stop_worker(signum: int, frame: object) -> None:
    global running
    running = False


def build_consumer() -> Consumer:
    consumer = Consumer(
        {
            "bootstrap.servers": KAFKA_BOOTSTRAP_SERVERS,
            "group.id": GROUP_ID,
            "auto.offset.reset": "earliest",
            "enable.auto.commit": False,
        }
    )
    consumer.subscribe([CLICK_TOPIC, CONVERSION_TOPIC])
    return consumer


def build_producer() -> Producer:
    return Producer({"bootstrap.servers": KAFKA_BOOTSTRAP_SERVERS})


def to_evaluation_request(topic: str, payload: dict[str, Any]) -> FraudEvaluationRequest:
    if topic == CLICK_TOPIC:
        event = ClickReceivedEvent.model_validate(payload)
        return FraudEvaluationRequest(
            objectType="Click",
            objectId=event.click_id,
            campaignId=event.campaign_id,
            publisherId=event.publisher_id,
            ipAddress=event.ip_address,
            userAgent=event.user_agent,
            orderAmount=None,
            occurredAt=event.clicked_at,
            metadata=None,
        )

    event = ConversionCreatedEvent.model_validate(payload)
    return FraudEvaluationRequest(
        objectType="Conversion",
        objectId=event.conversion_id,
        campaignId=event.campaign_id,
        publisherId=event.publisher_id,
        ipAddress=None,
        userAgent=None,
        orderAmount=event.order_amount,
        occurredAt=event.converted_at,
        metadata={"orderId": event.order_id},
    )


def process_message(topic: str, payload: dict[str, Any], producer: Producer) -> None:
    request = to_evaluation_request(topic, payload)
    response = evaluator.evaluate(request)
    result = FraudEvaluatedEvent(
        objectType=request.object_type,
        objectId=request.object_id,
        decision=response.decision,
        riskScore=response.risk_score,
        matchedRules=response.matched_rules,
        occurredAt=datetime.utcnow(),
        correlationId=payload.get("correlationId"),
    )
    producer.produce(
        FRAUD_TOPIC,
        key=str(request.object_id),
        value=result.model_dump_json(by_alias=True),
    )
    producer.flush()


def run() -> None:
    signal.signal(signal.SIGINT, stop_worker)
    signal.signal(signal.SIGTERM, stop_worker)
    consumer = build_consumer()
    producer = build_producer()

    try:
        while running:
            message = consumer.poll(1.0)

            if message is None:
                continue

            if message.error():
                print(f"kafka error: {message.error()}", flush=True)
                continue

            payload = json.loads(message.value().decode("utf-8"))
            process_message(message.topic(), payload, producer)
            consumer.commit(message)
    finally:
        consumer.close()


if __name__ == "__main__":
    run()
