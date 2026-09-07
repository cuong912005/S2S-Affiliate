import json
import logging
import os
import signal
from datetime import datetime, timezone
from typing import Any
from uuid import NAMESPACE_URL, UUID, uuid5

from confluent_kafka import Consumer, Producer
from pydantic import ValidationError

from fraud_shared.evaluator import FraudEvaluator
from fraud_shared.models import (
    ClickReceivedEvent,
    ConversionCreatedEvent,
    FraudEvaluatedEvent,
    FraudEvaluationRequest,
)
from fraud_shared.repository import CachedRuleProvider, FraudRepository

KAFKA_BOOTSTRAP_SERVERS = os.getenv("KAFKA_BOOTSTRAP_SERVERS", "localhost:9092")
GROUP_ID = os.getenv("FRAUD_WORKER_GROUP_ID", "fraud-worker")
CLICK_TOPIC = os.getenv("CLICK_TOPIC", "click.received")
CONVERSION_TOPIC = os.getenv("CONVERSION_TOPIC", "conversion.created")
FRAUD_TOPIC = os.getenv("FRAUD_TOPIC", "fraud.evaluated")
DEAD_LETTER_TOPIC = os.getenv("FRAUD_DEAD_LETTER_TOPIC", "fraud.dead-letter")
PUBLISH_TIMEOUT_SECONDS = float(os.getenv("KAFKA_PUBLISH_TIMEOUT_SECONDS", "10"))

running = True
logger = logging.getLogger(__name__)
repository = FraudRepository.from_environment()
rule_provider = CachedRuleProvider(repository) if repository else None
evaluator = FraudEvaluator(rule_provider=rule_provider)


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
    result_id = _result_id(topic, payload, request)
    result = FraudEvaluatedEvent(
        eventId=result_id,
        eventType="FraudEvaluatedEvent",
        objectType=request.object_type,
        objectId=request.object_id,
        decision=response.decision,
        riskScore=response.risk_score,
        matchedRules=response.matched_rules,
        occurredAt=datetime.now(timezone.utc),
        correlationId=payload.get("correlationId"),
        schemaVersion=1,
    )
    if repository:
        repository.save_result(result_id, request, response)
    publish_and_wait(producer, FRAUD_TOPIC, str(request.object_id), result.model_dump_json(by_alias=True))


def _result_id(topic: str, payload: dict[str, Any], request: FraudEvaluationRequest) -> UUID:
    event_id = payload.get("eventId")
    if event_id:
        try:
            source_event_id = UUID(str(event_id))
            return uuid5(NAMESPACE_URL, f"fraud-evaluated:{source_event_id}")
        except ValueError:
            pass
    return uuid5(NAMESPACE_URL, f"{topic}:{request.object_type}:{request.object_id}")


def publish_and_wait(producer: Producer, topic: str, key: str, value: str) -> None:
    delivery_errors: list[str] = []

    def delivered(error: object, message: object) -> None:
        if error is not None:
            delivery_errors.append(str(error))

    producer.produce(topic, key=key, value=value, on_delivery=delivered)
    remaining = producer.flush(PUBLISH_TIMEOUT_SECONDS)
    if remaining or delivery_errors:
        detail = delivery_errors[0] if delivery_errors else f"{remaining} message(s) not delivered"
        raise RuntimeError(f"Kafka publish failed: {detail}")


def publish_dead_letter(producer: Producer, topic: str, raw_payload: str, error: Exception) -> None:
    value = json.dumps(
        {
            "sourceTopic": topic,
            "payload": raw_payload,
            "errorType": type(error).__name__,
            "occurredAt": datetime.now(timezone.utc).isoformat(),
        },
        ensure_ascii=False,
    )
    publish_and_wait(producer, DEAD_LETTER_TOPIC, topic, value)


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

            raw_payload = "<invalid utf-8>"
            try:
                raw_payload = message.value().decode("utf-8")
                payload = json.loads(raw_payload)
                process_message(message.topic(), payload, producer)
            except (json.JSONDecodeError, UnicodeDecodeError, ValidationError, ValueError) as error:
                logger.warning("Invalid fraud event sent to dead-letter topic: %s", type(error).__name__)
                publish_dead_letter(producer, message.topic(), raw_payload, error)
            consumer.commit(message)
    finally:
        consumer.close()


if __name__ == "__main__":
    run()
