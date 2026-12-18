import json
import logging
import os
import signal
from datetime import datetime, timezone
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from threading import Thread
from time import perf_counter, sleep
from typing import Any
from uuid import NAMESPACE_URL, UUID, uuid5

from confluent_kafka import Consumer, Producer, TopicPartition
from pydantic import ValidationError

from fraud_shared.evaluator import FraudEvaluator
from fraud_shared.kafka_config import common_kafka_config
from fraud_shared.feature_engine import FEATURE_SCHEMA_VERSION, FeatureExtractor
from fraud_shared.event_mapping import evaluation_request
from fraud_shared.models import ClickReceivedEvent, ConversionCreatedEvent, FraudEvaluatedEvent, FraudEvaluationRequest
from fraud_shared.monitoring import metrics
from fraud_shared.ml.decision_policy import DecisionPolicyEngine
from fraud_shared.ml.feature_schema import FEATURE_SCHEMA_VERSION as MODEL_FEATURE_SCHEMA_VERSION
from fraud_shared.ml.model_loader import ModelScorer
from fraud_shared.raw_archive import RawEventArchive
from fraud_shared.redis_features import RedisFeatureSnapshotCache
from fraud_shared.repository import CachedRuleProvider, FraudRepository, RepositoryConflictError
from fraud_shared.review_bridge import dispatch_review_commands

KAFKA_BOOTSTRAP_SERVERS = os.getenv("KAFKA_BOOTSTRAP_SERVERS", "localhost:9092")
GROUP_ID = os.getenv("FRAUD_WORKER_GROUP_ID", "fraud-worker")
CLICK_TOPIC = os.getenv("CLICK_TOPIC", "click.received")
CONVERSION_TOPIC = os.getenv("CONVERSION_TOPIC", "conversion.created")
FRAUD_TOPIC = os.getenv("FRAUD_TOPIC", "fraud.evaluated")
RULE_TOPIC = os.getenv("FRAUD_RULE_TOPIC", "fraud.rule.published")
MODEL_TOPIC = os.getenv("FRAUD_MODEL_TOPIC", "fraud.model.activated")
POLICY_TOPIC = os.getenv("FRAUD_POLICY_TOPIC", "fraud.policy.activated")
RETRY_TOPIC = os.getenv("FRAUD_RETRY_TOPIC", "fraud.retry")
DEAD_LETTER_TOPIC = os.getenv("FRAUD_DEAD_LETTER_TOPIC", "fraud.dead-letter")
REVIEW_APPLIED_TOPIC = "fraud.review.applied.v1"
PUBLISH_TIMEOUT_SECONDS = float(os.getenv("KAFKA_PUBLISH_TIMEOUT_SECONDS", "10"))
RETRY_DELAY_SECONDS = float(os.getenv("FRAUD_RETRY_DELAY_SECONDS", "2"))
MAX_RETRY_ATTEMPTS = int(os.getenv("FRAUD_MAX_RETRY_ATTEMPTS", "5"))

running = True
logger = logging.getLogger(__name__)
repository = FraudRepository.from_environment()
rule_provider = CachedRuleProvider(repository) if repository else None
redis_feature_store = RedisFeatureSnapshotCache.from_environment()
feature_extractor = FeatureExtractor(repository, strict=True)
model_scorer = ModelScorer(repository) if repository else None
evaluator = FraudEvaluator(
    rule_provider=rule_provider,
    model_scorer=model_scorer,
    policy_engine=DecisionPolicyEngine(repository),
)
raw_archive = RawEventArchive.from_environment()


def stop_worker(signum: int, frame: object) -> None:
    global running
    running = False


def build_consumer() -> Consumer:
    consumer = Consumer(
        {
            **common_kafka_config(KAFKA_BOOTSTRAP_SERVERS),
            "group.id": GROUP_ID,
            "auto.offset.reset": "earliest",
            "enable.auto.commit": False,
        }
    )
    consumer.subscribe([CLICK_TOPIC, CONVERSION_TOPIC, RULE_TOPIC, MODEL_TOPIC, POLICY_TOPIC, RETRY_TOPIC, REVIEW_APPLIED_TOPIC])
    return consumer


def build_producer() -> Producer:
    return Producer(common_kafka_config(KAFKA_BOOTSTRAP_SERVERS))


def to_evaluation_request(topic: str, payload: dict[str, Any]) -> FraudEvaluationRequest:
    return evaluation_request("click.received" if topic == CLICK_TOPIC else "conversion.created", payload)


# Dùng kết quả đã lưu khi phát lại để lỗi sau commit không chấm lại bằng lịch sử mới.
def process_message(
    topic: str,
    partition: int,
    offset: int,
    raw_payload: str,
    payload: dict[str, Any],
    producer: Producer,
) -> bool:
    started = perf_counter()
    # Đưa bản tin Click hoặc Conversion về cùng kiểu dữ liệu chấm điểm.
    request = to_evaluation_request(topic, payload)
    # ID này nối bản tin gốc với bộ đặc trưng và kết quả lưu trong Fraud DB.
    result_id = _result_id(topic, payload, request)
    schema_version = int(payload.get("schemaVersion", 1))

    if repository:
        status = repository.begin_event(result_id, topic, partition, offset, raw_payload, request, schema_version)
        if status == "Published":
            metrics.record_event("worker", "duplicate")
            return False
        saved_output = repository.load_event_output(result_id)
        if saved_output:
            # Nếu tiến trình dừng sau khi commit DB nhưng trước khi ACK Kafka, phát lại kết quả giống từng byte.
            publish_and_wait(producer, FRAUD_TOPIC, str(request.object_id), saved_output)
            repository.mark_event(result_id, "Published")
            return True
    if raw_archive:
        raw_archive.put(result_id, topic, request.occurred_at, raw_payload)

    # Bổ sung đặc trưng cho yêu cầu và dùng lại bộ đặc trưng đã lưu nếu có.
    enriched_request = (repository.freeze_event_request(result_id, request, redis_feature_store)
                        if repository else feature_extractor.enrich(request))
    response = evaluator.evaluate(enriched_request)
    now = datetime.now(timezone.utc)
    result = FraudEvaluatedEvent(
        eventId=result_id,
        evaluationId=result_id,
        eventType="FraudEvaluatedEvent",
        objectType=enriched_request.object_type,
        objectId=enriched_request.object_id,
        decision=response.decision,
        riskScore=response.risk_score,
        matchedRules=response.matched_rules,
        reasonCodes=response.reason_codes,
        ruleScore=response.rule_score,
        modelScore=response.model_score,
        ruleVersion=_rule_version(response.reason_codes),
        modelVersion=response.model_version,
        featureSchemaVersion=MODEL_FEATURE_SCHEMA_VERSION if response.model_version else FEATURE_SCHEMA_VERSION,
        evaluatedAt=now,
        occurredAt=now,
        correlationId=payload.get("correlationId"),
        schemaVersion=2,
        decisionAction=response.decision_action,
        policyVersion=response.policy_version,
        scoringMode=response.scoring_mode,
        mlProbability=response.ml_probability,
    )
    output = result.model_dump_json(by_alias=True)
    # Lưu kết quả và JSON sự kiện trước khi phát Kafka để lần thử lại có thể dùng đúng đầu ra cũ.
    if repository:
        output = repository.save_result(result_id, enriched_request, response, payload.get("correlationId"), output)
        repository.mark_event(result_id, "Processed")
    publish_and_wait(producer, FRAUD_TOPIC, str(enriched_request.object_id), output)
    if repository:
        repository.mark_event(result_id, "Published")
    metrics.record_evaluation("worker", response.decision.value, perf_counter() - started, response.matched_rules)
    metrics.record_model(
        response.model_version, response.scoring_mode, response.decision_action.value, response.inference_ms,
        "no-serving-model" if model_scorer and enriched_request.object_type == "Conversion" and response.model_version is None else None,
    )
    return True


# Sinh ID ổn định từ sự kiện gốc để các lần retry cùng trỏ về một kết quả đánh giá.
def _result_id(topic: str, payload: dict[str, Any], request: FraudEvaluationRequest) -> UUID:
    event_id = payload.get("eventId")
    if event_id:
        try:
            return uuid5(NAMESPACE_URL, f"fraud-evaluated:{UUID(str(event_id))}")
        except ValueError:
            pass
    return uuid5(NAMESPACE_URL, f"{topic}:{request.object_type}:{request.object_id}")


# Chờ broker xác nhận trước khi tiến trạng thái để lỗi phát tin không làm mất kết quả Fraud.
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


def publish_dead_letter(producer: Producer, topic: str, partition: int, offset: int, raw_payload: str, error: Exception) -> None:
    value = json.dumps(
        {
            "sourceTopic": topic,
            "sourcePartition": partition,
            "sourceOffset": offset,
            "payload": raw_payload,
            "errorType": type(error).__name__,
            "occurredAt": datetime.now(timezone.utc).isoformat(),
        },
        ensure_ascii=False,
    )
    publish_and_wait(producer, DEAD_LETTER_TOPIC, f"{topic}:{partition}:{offset}", value)


def run() -> None:
    signal.signal(signal.SIGINT, stop_worker)
    signal.signal(signal.SIGTERM, stop_worker)
    consumer = build_consumer()
    producer = build_producer()
    metrics_server = _start_metrics_server()

    try:
        while running:
            if repository:
                try:
                    dispatch_review_commands(repository,producer,publish_and_wait)
                except Exception:
                    logger.exception("Review command dispatch will retry from durable storage")
            message = consumer.poll(1.0)
            if message is None:
                continue
            if message.error():
                logger.error("Kafka error: %s", message.error())
                continue

            try:
                _, high_watermark = consumer.get_watermark_offsets(
                    TopicPartition(message.topic(), message.partition()),
                    cached=True,
                )
                metrics.set_consumer_lag(message.topic(), message.partition(), high_watermark - message.offset() - 1)
            except Exception:
                logger.debug("Kafka lag watermark is not available", exc_info=True)

            raw_payload = "<invalid utf-8>"
            source_topic = message.topic()
            source_partition = message.partition()
            source_offset = message.offset()
            source_payload: dict[str, Any] = {}
            source_raw_payload = raw_payload
            retry_count = 0
            try:
                raw_payload = message.value().decode("utf-8")
                payload = json.loads(raw_payload)
                if message.topic() == REVIEW_APPLIED_TOPIC:
                    if repository:
                        repository.apply_review_ack(payload)
                elif message.topic() == RULE_TOPIC:
                    if rule_provider:
                        rule_provider.invalidate()
                    metrics.record_event("worker", "rule-cache-invalidated")
                elif message.topic() in {MODEL_TOPIC, POLICY_TOPIC}:
                    if model_scorer:
                        model_scorer.invalidate()
                    metrics.record_event("worker", "model-policy-cache-invalidated")
                else:
                    if message.topic() == RETRY_TOPIC:
                        source_topic = str(payload["sourceTopic"])
                        source_partition = int(payload.get("sourcePartition", message.partition()))
                        source_offset = int(payload.get("sourceOffset", message.offset()))
                        source_payload = payload["payload"]
                        if not isinstance(source_payload, dict):
                            raise ValueError("Retry payload must be an object")
                        retry_count = int(payload.get("retryCount", 0))
                        source_raw_payload = json.dumps(source_payload, ensure_ascii=False, separators=(",", ":"))
                    else:
                        source_payload = payload
                        source_raw_payload = raw_payload
                    process_message(source_topic, source_partition, source_offset, source_raw_payload, source_payload, producer)
                # Báo Kafka đã xử lý đến vị trí này sau khi công việc hoàn tất.
                consumer.commit(message)
            except RepositoryConflictError as error:
                # Khi trùng ID, giữ nguyên trạng thái bản ghi inbox của sự kiện ban đầu.
                publish_dead_letter(producer, source_topic, message.partition(), message.offset(), source_raw_payload, error)
                metrics.record_event("worker", "event-id-conflict")
                consumer.commit(message)
            except (json.JSONDecodeError, UnicodeDecodeError, ValidationError, ValueError) as error:
                logger.warning("Invalid fraud event sent to dead-letter topic: %s", type(error).__name__)
                publish_dead_letter(producer, source_topic, message.partition(), message.offset(), source_raw_payload, error)
                _mark_source_event(source_topic, source_payload, "DeadLettered", error)
                metrics.record_event("worker", "dead-letter")
                consumer.commit(message)
            except Exception as error:
                logger.exception("Transient fraud processing failure")
                metrics.record_event("worker", "retry")
                if message.topic() == REVIEW_APPLIED_TOPIC:
                    # Xác nhận từ Core không được đóng gói thành yêu cầu thử lại đánh giá.
                    # Phát lại từ offset Kafka ban đầu cho đến khi
                    # cơ sở dữ liệu Fraud lưu được kết quả.
                    consumer.seek(TopicPartition(message.topic(), message.partition(), message.offset()))
                    sleep(RETRY_DELAY_SECONDS)
                    continue
                if retry_count < MAX_RETRY_ATTEMPTS:
                    sleep(RETRY_DELAY_SECONDS)
                    publish_retry(producer, source_topic, source_payload, retry_count + 1, error, source_partition, source_offset)
                    _mark_source_event(source_topic, source_payload, "Pending", error)
                    consumer.commit(message)
                else:
                    publish_dead_letter(producer, source_topic, message.partition(), message.offset(), source_raw_payload, error)
                    _mark_source_event(source_topic, source_payload, "DeadLettered", error)
                    metrics.record_event("worker", "dead-letter")
                    consumer.commit(message)
    finally:
        consumer.close()
        if metrics_server:
            metrics_server.shutdown()


def _string_metadata(value: Any) -> dict[str, str]:
    if not isinstance(value, dict):
        return {}
    return {str(key): str(item) for key, item in value.items() if item is not None}


def _rule_version(reason_codes: list[str]) -> str | None:
    result = ",".join(code for code in reason_codes if code.startswith("rule:"))
    return result[:100] or None


# Giữ nguồn và số lần thử trong payload để retry có giới hạn mà vẫn truy vết được sự kiện gốc.
def publish_retry(producer: Producer, source_topic: str, payload: dict[str, Any], retry_count: int, error: Exception,
                  source_partition: int = 0, source_offset: int = 0) -> None:
    value = json.dumps(
        {
            "sourceTopic": source_topic,
            "sourcePartition": source_partition,
            "sourceOffset": source_offset,
            "payload": payload,
            "retryCount": retry_count,
            "lastError": type(error).__name__,
            "occurredAt": datetime.now(timezone.utc).isoformat(),
        },
        ensure_ascii=False,
        separators=(",", ":"),
    )
    publish_and_wait(producer, RETRY_TOPIC, str(payload.get("eventId", "unknown")), value)


def _mark_source_event(topic: str, payload: dict[str, Any], status: str, error: Exception) -> None:
    if not repository or not payload:
        return
    try:
        request = to_evaluation_request(topic, payload)
        repository.mark_event(_result_id(topic, payload, request), status, str(error))
    except Exception:
        logger.exception("Could not update fraud inbox status to %s", status)


class _MetricsHandler(BaseHTTPRequestHandler):
    # Xuất số liệu giám sát Fraud Worker tại /metrics.
    def do_GET(self) -> None:
        if self.path != "/metrics":
            self.send_response(404)
            self.end_headers()
            return
        body = metrics.render().encode("utf-8")
        self.send_response(200)
        self.send_header("Content-Type", "text/plain; version=0.0.4")
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def log_message(self, format: str, *args: object) -> None:
        return


def _start_metrics_server() -> ThreadingHTTPServer | None:
    port = int(os.getenv("METRICS_PORT", "9091"))
    if port <= 0:
        return None
    server = ThreadingHTTPServer(("0.0.0.0", port), _MetricsHandler)
    Thread(target=server.serve_forever, daemon=True, name="fraud-metrics").start()
    return server


if __name__ == "__main__":
    run()
