import hashlib
import json
import logging
import os
from datetime import datetime, timedelta, timezone
from threading import Lock
from time import monotonic
from typing import Any, Protocol
from uuid import NAMESPACE_URL, UUID, uuid4, uuid5

from .feature_engine import FEATURE_SCHEMA_VERSION
from .ml.drift import population_stability_index
from .models import (
    FraudAlert,
    FraudDecision,
    FraudDecisionAction,
    FraudDecisionPolicy,
    FraudDecisionPolicyWriteRequest,
    FraudEvaluationRequest,
    FraudEvaluationResponse,
    FraudModelRegisterRequest,
    FraudModelStatus,
    FraudModelVersion,
    FraudReviewCase,
    FraudReviewUpdateRequest,
    FraudRuleSnapshot,
    FraudRuleWriteRequest,
)
from .rule_engine import default_rules
from .review_bridge import ReviewBridgeMixin

logger = logging.getLogger(__name__)

_MODEL_SELECT = """
    select id, name, object_type, version, dataset_scope, status, artifact_uri, artifact_sha256,
           feature_schema_version, dataset_manifest_sha256, dependency_lock_sha256, code_revision,
           positive_count, negative_count, metrics_json, thresholds_json, model_card, created_at, activated_at
    from fraud_model_versions
"""

_POLICY_SELECT = """
    select id, version, status, review_threshold, block_threshold, canary_percentage,
           auto_action_enabled, kill_switch_enabled, max_auto_actions_per_hour,
           segment_thresholds_json, created_at
    from fraud_decision_policies
"""


class RuleRepository(Protocol):
    def load_active_rules(self) -> list[FraudRuleSnapshot]: ...


class RepositoryConflictError(RuntimeError):
    pass


class RepositoryNotFoundError(RuntimeError):
    pass


class FraudRepository(ReviewBridgeMixin):
    def __init__(self, database_url: str) -> None:
        self._database_url = database_url
        self._connect_timeout_seconds = int(os.getenv("DATABASE_CONNECT_TIMEOUT_SECONDS", "3"))
        self._hash_salt = os.getenv("FRAUD_HASH_SALT", "s2s-fraud-development-salt")

    @classmethod
    def from_environment(cls) -> "FraudRepository | None":
        database_url = os.getenv("DATABASE_URL")
        if not database_url and os.getenv("FRAUD_REQUIRE_DATABASE", "false").lower() == "true":
            raise ValueError("DATABASE_URL is required for this deployment")
        return cls(database_url) if database_url else None

    def check_readiness(self) -> None:
        with self._connect() as connection, connection.cursor() as cursor:
            cursor.execute("select 1 from fraud_results limit 0")
            cursor.execute("select 1 from fraud_model_versions limit 0")

    def _connect(self):
        import psycopg

        return psycopg.connect(self._database_url, connect_timeout=self._connect_timeout_seconds)

    def load_active_rules(self) -> list[FraudRuleSnapshot]:
        with self._connect() as connection, connection.cursor() as cursor:
            cursor.execute(
                """
                select id, name, condition_expression, action, risk_score, priority, current_version
                from fraud_rules
                where status = 3 and not is_deleted
                order by priority, id
                """
            )
            return [_to_rule(row, "Active") for row in cursor.fetchall()]

    def begin_event(
        self,
        event_id: UUID,
        topic: str,
        partition: int,
        offset: int,
        raw_payload: str,
        request: FraudEvaluationRequest,
        schema_version: int,
    ) -> str:
        now = datetime.now(timezone.utc)
        metadata = request.metadata or {}
        with self._connect() as connection, connection.cursor() as cursor:
            cursor.execute(
                """
                insert into fraud_raw_events
                (
                    event_id, source_topic, source_partition, source_offset, object_type, object_id,
                    campaign_id, publisher_id, ip_hash, device_hash, order_hash, order_amount,
                    schema_version, payload_json, payload_sha256, occurred_at, received_at
                )
                values (%s, %s, %s, %s, %s, %s, %s, %s, %s, %s, %s, %s, %s, %s, %s, %s, %s)
                on conflict (event_id) do nothing
                """,
                (
                    event_id,
                    topic,
                    partition,
                    offset,
                    request.object_type,
                    request.object_id,
                    request.campaign_id,
                    request.publisher_id,
                    self._hash("ip", request.ip_address),
                    self._hash("device", metadata.get("deviceId")),
                    self._hash("order", metadata.get("orderId")),
                    request.order_amount,
                    schema_version,
                    raw_payload,
                    hashlib.sha256(raw_payload.encode("utf-8")).hexdigest(),
                    request.occurred_at,
                    now,
                ),
            )
            cursor.execute(
                """
                insert into fraud_processed_events
                    (event_id, status, attempts, first_seen_at, last_attempt_at)
                values (%s, 'Pending', 1, %s, %s)
                on conflict (event_id) do update
                set attempts = fraud_processed_events.attempts + 1,
                    last_attempt_at = excluded.last_attempt_at,
                    last_error = null
                returning status
                """,
                (event_id, now, now),
            )
            row = cursor.fetchone()
            return str(row[0]) if row else "Pending"

    def mark_event(self, event_id: UUID, status: str, error: str | None = None) -> None:
        if status not in {"Processed", "Published", "DeadLettered", "Pending"}:
            raise ValueError("Unsupported fraud inbox status")
        now = datetime.now(timezone.utc)
        with self._connect() as connection, connection.cursor() as cursor:
            cursor.execute(
                """
                update fraud_processed_events
                set status = %s,
                    last_error = %s,
                    last_attempt_at = %s,
                    processed_at = case when %s in ('Processed', 'Published') then coalesce(processed_at, %s) else processed_at end,
                    published_at = case when %s = 'Published' then %s else published_at end
                where event_id = %s
                """,
                (status, (error or "")[:1000] or None, now, status, now, status, now, event_id),
            )

    def prepare_replay(self, event_id: UUID, actor_id: UUID | None = None) -> tuple[str, str]:
        now = datetime.now(timezone.utc)
        with self._connect() as connection, connection.cursor() as cursor:
            cursor.execute(
                """
                select source_topic, payload_json
                from fraud_raw_events
                where event_id = %s
                for update
                """,
                (event_id,),
            )
            row = cursor.fetchone()
            if not row:
                raise RepositoryNotFoundError("Fraud raw event was not found")
            cursor.execute(
                """
                update fraud_processed_events
                set status = 'Pending', last_error = null, last_attempt_at = %s
                where event_id = %s
                """,
                (now, event_id),
            )
            self._audit(cursor, "event.replay_requested", "FraudRawEvent", event_id, actor_id, None, {"sourceTopic": row[0]}, None)
            return str(row[0]), str(row[1])

    def load_behavior_features(self, request: FraudEvaluationRequest) -> dict[str, str | int | float | bool | None]:
        metadata = request.metadata or {}
        ip_hash = self._hash("ip", request.ip_address)
        device_hash = self._hash("device", metadata.get("deviceId"))
        order_hash = self._hash("order", metadata.get("orderId"))
        with self._connect() as connection, connection.cursor() as cursor:
            cursor.execute(
                """
                select
                    count(*) filter (where ip_hash = %s and occurred_at >= %s - interval '5 minutes') as ip_5m,
                    count(*) filter (where ip_hash = %s and occurred_at >= %s - interval '1 hour') as ip_1h,
                    count(*) filter (where ip_hash = %s and occurred_at >= %s - interval '24 hours') as ip_24h,
                    count(*) filter (where device_hash = %s and occurred_at >= %s - interval '1 hour') as device_1h,
                    count(*) filter (where device_hash = %s and occurred_at >= %s - interval '24 hours') as device_24h,
                    count(*) filter (where publisher_id = %s and object_type = 'Conversion' and occurred_at >= %s - interval '1 hour') as publisher_1h,
                    count(*) filter (where publisher_id = %s and object_type = 'Conversion' and occurred_at >= %s - interval '24 hours') as publisher_24h,
                    count(*) filter (where publisher_id = %s and object_type = 'Click' and occurred_at >= %s - interval '1 hour') as publisher_click_1h,
                    count(*) filter (where order_hash = %s and occurred_at >= %s - interval '30 days') as duplicate_order_30d,
                    avg(order_amount) filter (
                        where publisher_id = %s and order_amount is not null and occurred_at >= %s - interval '30 days'
                    ) as publisher_avg_amount_30d
                from fraud_raw_events
                where occurred_at < %s
                  and occurred_at >= %s - interval '30 days'
                """,
                (
                    ip_hash, request.occurred_at,
                    ip_hash, request.occurred_at,
                    ip_hash, request.occurred_at,
                    device_hash, request.occurred_at,
                    device_hash, request.occurred_at,
                    request.publisher_id, request.occurred_at,
                    request.publisher_id, request.occurred_at,
                    request.publisher_id, request.occurred_at,
                    order_hash, request.occurred_at,
                    request.publisher_id, request.occurred_at,
                    request.occurred_at,
                    request.occurred_at,
                ),
            )
            row = cursor.fetchone()

        average = float(row[9]) if row and row[9] is not None else None
        amount_ratio = None
        if average and request.order_amount is not None:
            amount_ratio = request.order_amount / average
        return {
            "ip_conversion_count_5m": int(row[0] if row else 0),
            "ip_conversion_count_1h": int(row[1] if row else 0),
            "ip_conversion_count_24h": int(row[2] if row else 0),
            "device_conversion_count_1h": int(row[3] if row else 0),
            "device_conversion_count_24h": int(row[4] if row else 0),
            "publisher_conversion_count_1h": int(row[5] if row else 0),
            "publisher_conversion_count_24h": int(row[6] if row else 0),
            "publisher_click_count_1h": int(row[7] if row else 0),
            "publisher_conversion_rate_1h": (float(row[5]) / float(row[7])) if row and row[7] else 0.0,
            "duplicate_order_count_30d": int(row[8] if row else 0),
            "publisher_avg_amount_30d": average,
            "amount_vs_publisher_avg_30d": amount_ratio,
        }

    def save_result(
        self,
        result_id: UUID,
        request: FraudEvaluationRequest,
        response: FraudEvaluationResponse,
        correlation_id: str | None = None,
    ) -> None:
        now = datetime.now(timezone.utc)
        decision = 2 if response.decision == FraudDecision.suspicious else 1
        rule_version = ",".join(response.reason_codes)[:100] or None
        with self._connect() as connection, connection.cursor() as cursor:
            cursor.execute(
                """
                insert into fraud_results
                (
                    id, object_type, object_id, campaign_id, publisher_id, risk_score,
                    decision, matched_rules_json, reason, evaluated_at, created_at, is_deleted,
                    rule_score, model_score, reason_codes_json, rule_version, model_version,
                    feature_schema_version, correlation_id, decision_action, policy_version,
                    scoring_mode, ml_probability
                )
                values (%s, %s, %s, %s, %s, %s, %s, %s, %s, %s, %s, false, %s, %s, %s, %s, %s, %s, %s, %s, %s, %s, %s)
                on conflict (id) do update
                set risk_score = excluded.risk_score,
                    decision = excluded.decision,
                    matched_rules_json = excluded.matched_rules_json,
                    reason = excluded.reason,
                    evaluated_at = excluded.evaluated_at,
                    updated_at = excluded.evaluated_at,
                    rule_score = excluded.rule_score,
                    model_score = excluded.model_score,
                    reason_codes_json = excluded.reason_codes_json,
                    rule_version = excluded.rule_version,
                    model_version = excluded.model_version,
                    feature_schema_version = excluded.feature_schema_version,
                    correlation_id = excluded.correlation_id,
                    decision_action = excluded.decision_action,
                    policy_version = excluded.policy_version,
                    scoring_mode = excluded.scoring_mode,
                    ml_probability = excluded.ml_probability,
                    is_deleted = false
                """,
                (
                    result_id, request.object_type, request.object_id, request.campaign_id, request.publisher_id,
                    response.risk_score, decision, json.dumps(response.matched_rules, ensure_ascii=False), response.reason,
                    now, now, response.rule_score, response.model_score,
                    json.dumps(response.reason_codes, ensure_ascii=False), rule_version, response.model_version,
                    "conv_features_v1" if response.model_version else FEATURE_SCHEMA_VERSION, correlation_id,
                    response.decision_action.value, response.policy_version, response.scoring_mode, response.ml_probability,
                ),
            )
            cursor.execute(
                """
                insert into fraud_feature_snapshots
                    (id, evaluation_id, object_type, object_id, schema_version, features_json, created_at)
                values (%s, %s, %s, %s, %s, %s, %s)
                on conflict (evaluation_id) do update
                set schema_version = excluded.schema_version,
                    features_json = excluded.features_json
                """,
                (
                    uuid5(NAMESPACE_URL, f"fraud-feature:{result_id}"), result_id, request.object_type,
                    request.object_id, "conv_features_v1" if response.model_version else FEATURE_SCHEMA_VERSION,
                    json.dumps(response.model_features or request.features, ensure_ascii=False, sort_keys=True), now,
                ),
            )
            if response.model_id and response.ml_probability is not None and response.model_version:
                cursor.execute(
                    """
                    insert into fraud_model_predictions
                        (id, evaluation_id, model_version_id, probability, score, scoring_mode,
                         decision_action, feature_schema_version, features_json, inference_ms, created_at)
                    values (%s, %s, %s, %s, %s, %s, %s, 'conv_features_v1', %s, %s, %s)
                    on conflict (evaluation_id) do update
                    set model_version_id = excluded.model_version_id,
                        probability = excluded.probability,
                        score = excluded.score,
                        scoring_mode = excluded.scoring_mode,
                        decision_action = excluded.decision_action,
                        features_json = excluded.features_json,
                        inference_ms = excluded.inference_ms
                    """,
                    (
                        uuid5(NAMESPACE_URL, f"fraud-prediction:{result_id}"), result_id, response.model_id,
                        response.ml_probability, response.model_score or 0, response.scoring_mode or "Shadow",
                        response.decision_action.value,
                        json.dumps(response.model_features or request.features, ensure_ascii=False, sort_keys=True), response.inference_ms or 0, now,
                    ),
                )
            if response.decision == FraudDecision.suspicious:
                priority, due_at = _review_priority(response.risk_score, now)
                evidence = json.dumps(
                    {
                        "matchedRules": response.matched_rules,
                        "reasonCodes": response.reason_codes,
                        "ruleScore": response.rule_score,
                        "modelScore": response.model_score,
                        "mlProbability": response.ml_probability,
                        "modelVersion": response.model_version,
                        "decisionAction": response.decision_action.value,
                        "policyVersion": response.policy_version,
                        "featureSchemaVersion": FEATURE_SCHEMA_VERSION,
                        "features": response.model_features or request.features,
                    },
                    ensure_ascii=False,
                    sort_keys=True,
                )
                cursor.execute(
                    """
                    insert into fraud_review_cases
                        (id, evaluation_id, object_type, object_id, risk_score, priority, status, due_at, evidence_json, created_at)
                    values (%s, %s, %s, %s, %s, %s, 'Open', %s, %s, %s)
                    on conflict (evaluation_id) do update
                    set risk_score = excluded.risk_score,
                        priority = excluded.priority,
                        due_at = least(fraud_review_cases.due_at, excluded.due_at),
                        evidence_json = excluded.evidence_json,
                        updated_at = excluded.created_at
                    where fraud_review_cases.status <> 'Resolved'
                    """,
                    (
                        uuid5(NAMESPACE_URL, f"fraud-review:{result_id}"), result_id, request.object_type,
                        request.object_id, response.risk_score, priority, due_at, evidence, now,
                    ),
                )
                if response.risk_score >= 90:
                    cursor.execute(
                        """
                        insert into fraud_alerts
                            (id, evaluation_id, severity, status, adapter, payload_json, created_at)
                        values (%s, %s, 'Critical', 'Pending', 'InApp', %s, %s)
                        on conflict (evaluation_id) do nothing
                        """,
                        (
                            uuid5(NAMESPACE_URL, f"fraud-alert:{result_id}"), result_id,
                            json.dumps({"objectType": request.object_type, "objectId": str(request.object_id), "riskScore": response.risk_score}),
                            now,
                        ),
                    )
            if response.decision_action == FraudDecisionAction.block_recommended:
                cursor.execute(
                    """
                    insert into fraud_auto_actions
                        (id, evaluation_id, policy_version, recommended_action, execution_status, reason, created_at)
                    values (%s, %s, %s, 'BlockRecommended', 'PendingApproval', %s, %s)
                    on conflict (evaluation_id) do nothing
                    """,
                    (
                        uuid5(NAMESPACE_URL, f"fraud-auto-action:{result_id}"), result_id,
                        response.policy_version or 1, "Guarded activation requires explicit downstream approval", now,
                    ),
                )

    def create_rule(self, request: FraudRuleWriteRequest, actor_id: UUID | None = None) -> FraudRuleSnapshot:
        rule_id = uuid4()
        now = datetime.now(timezone.utc)
        with self._connect() as connection, connection.cursor() as cursor:
            cursor.execute(
                """
                insert into fraud_rules
                    (id, name, condition_expression, action, risk_score, status, priority, current_version, created_at, created_by, is_deleted)
                values (%s, %s, %s, %s, %s, 1, %s, 1, %s, %s, false)
                """,
                (rule_id, request.name, request.condition_expression, request.action, request.risk_score, request.priority, now, actor_id),
            )
            self._insert_rule_version(cursor, rule_id, 1, request, 1, now, actor_id)
            self._audit(cursor, "rule.created", "FraudRule", rule_id, actor_id, None, request.model_dump(by_alias=True), None)
        return FraudRuleSnapshot(ruleId=rule_id, status="Draft", version=1, **request.model_dump(by_alias=True))

    def update_rule(self, rule_id: UUID, request: FraudRuleWriteRequest, actor_id: UUID | None = None) -> FraudRuleSnapshot:
        now = datetime.now(timezone.utc)
        with self._connect() as connection, connection.cursor() as cursor:
            cursor.execute("select current_version from fraud_rules where id = %s and not is_deleted for update", (rule_id,))
            row = cursor.fetchone()
            if not row:
                raise RepositoryNotFoundError("Fraud rule was not found")
            version = int(row[0]) + 1
            cursor.execute(
                """
                update fraud_rules
                set name = %s, condition_expression = %s, action = %s, risk_score = %s,
                    status = 1, priority = %s, current_version = %s, updated_at = %s, updated_by = %s
                where id = %s
                """,
                (request.name, request.condition_expression, request.action, request.risk_score, request.priority, version, now, actor_id, rule_id),
            )
            self._insert_rule_version(cursor, rule_id, version, request, 1, now, actor_id)
            self._audit(cursor, "rule.updated", "FraudRule", rule_id, actor_id, None, request.model_dump(by_alias=True), None)
        return FraudRuleSnapshot(ruleId=rule_id, status="Draft", version=version, **request.model_dump(by_alias=True))

    def publish_rule(self, rule_id: UUID, expected_version: int, actor_id: UUID | None = None) -> FraudRuleSnapshot:
        now = datetime.now(timezone.utc)
        with self._connect() as connection, connection.cursor() as cursor:
            cursor.execute(
                """
                select name, condition_expression, action, risk_score, priority, current_version
                from fraud_rules where id = %s and not is_deleted for update
                """,
                (rule_id,),
            )
            row = cursor.fetchone()
            if not row:
                raise RepositoryNotFoundError("Fraud rule was not found")
            if int(row[5]) != expected_version:
                raise RepositoryConflictError("Fraud rule version has changed")
            cursor.execute("update fraud_rules set status = 3, updated_at = %s, updated_by = %s where id = %s", (now, actor_id, rule_id))
            cursor.execute("update fraud_rule_versions set status = 3 where rule_id = %s and version = %s", (rule_id, expected_version))
            self._audit(cursor, "rule.published", "FraudRule", rule_id, actor_id, None, {"version": expected_version}, None)
        return FraudRuleSnapshot(ruleId=rule_id, name=row[0], conditionExpression=row[1], action=row[2], riskScore=float(row[3]), status="Active", priority=row[4], version=row[5])

    def rollback_rule(self, rule_id: UUID, target_version: int, actor_id: UUID | None = None) -> FraudRuleSnapshot:
        now = datetime.now(timezone.utc)
        with self._connect() as connection, connection.cursor() as cursor:
            cursor.execute("select current_version from fraud_rules where id = %s and not is_deleted for update", (rule_id,))
            current = cursor.fetchone()
            if not current:
                raise RepositoryNotFoundError("Fraud rule was not found")
            cursor.execute(
                """
                select name, condition_expression, action, risk_score, priority
                from fraud_rule_versions where rule_id = %s and version = %s
                """,
                (rule_id, target_version),
            )
            snapshot = cursor.fetchone()
            if not snapshot:
                raise RepositoryNotFoundError("Fraud rule version was not found")
            new_version = int(current[0]) + 1
            request = FraudRuleWriteRequest(name=snapshot[0], conditionExpression=snapshot[1], action=snapshot[2], riskScore=float(snapshot[3]), priority=snapshot[4])
            cursor.execute(
                """
                update fraud_rules
                set name = %s, condition_expression = %s, action = %s, risk_score = %s, status = 3,
                    priority = %s, current_version = %s, updated_at = %s, updated_by = %s
                where id = %s
                """,
                (request.name, request.condition_expression, request.action, request.risk_score, request.priority, new_version, now, actor_id, rule_id),
            )
            self._insert_rule_version(cursor, rule_id, new_version, request, 3, now, actor_id)
            self._audit(cursor, "rule.rolled_back", "FraudRule", rule_id, actor_id, None, {"targetVersion": target_version, "newVersion": new_version}, None)
        return FraudRuleSnapshot(ruleId=rule_id, status="Active", version=new_version, **request.model_dump(by_alias=True))

    def list_reviews(self, status: str | None = None, limit: int = 100) -> list[FraudReviewCase]:
        with self._connect() as connection, connection.cursor() as cursor:
            cursor.execute(
                """
                select id, evaluation_id, object_type, object_id, risk_score, priority, status,
                       assignee_id, due_at, resolution, note, evidence_json, created_at, updated_at, resolved_at
                from fraud_review_cases
                where (%s is null or status = %s)
                order by
                    case priority when 'Critical' then 1 when 'High' then 2 when 'Medium' then 3 else 4 end,
                    due_at, created_at
                limit %s
                """,
                (status, status, max(1, min(limit, 500))),
            )
            return [_to_review(row) for row in cursor.fetchall()]

    def update_review(self, review_id: UUID, request: FraudReviewUpdateRequest, actor_id: UUID | None = None) -> FraudReviewCase:
        now = datetime.now(timezone.utc)
        with self._connect() as connection, connection.cursor() as cursor:
            cursor.execute(
                """
                select id, evaluation_id, object_type, object_id, risk_score, priority, status,
                       assignee_id, due_at, resolution, note, evidence_json, created_at, updated_at, resolved_at
                from fraud_review_cases where id = %s for update
                """,
                (review_id,),
            )
            before = cursor.fetchone()
            if not before:
                raise RepositoryNotFoundError("Fraud review case was not found")
            if before[6] == "Resolved":
                raise RepositoryConflictError("Resolved fraud review case cannot be changed")
            if request.status == "Resolved" and request.resolution is None:
                raise RepositoryConflictError("A resolution is required when resolving a review case")
            cursor.execute(
                """
                update fraud_review_cases
                set status = %s, assignee_id = coalesce(%s, assignee_id), resolution = %s,
                    note = %s, evidence_json = %s, updated_at = %s,
                    resolved_at = case when %s = 'Resolved' then %s else null end
                where id = %s
                returning id, evaluation_id, object_type, object_id, risk_score, priority, status,
                          assignee_id, due_at, resolution, note, evidence_json, created_at, updated_at, resolved_at
                """,
                (
                    request.status, request.assignee_id, request.resolution, request.note,
                    json.dumps(request.evidence, ensure_ascii=False) if request.evidence is not None else None,
                    now, request.status, now, review_id,
                ),
            )
            after = cursor.fetchone()
            if request.status == "Resolved" and request.resolution in {"Valid", "Fraud"}:
                cursor.execute(
                    """
                    insert into fraud_labels
                        (id, object_type, object_id, evaluation_id, label, source, confidence, labeled_by, labeled_at)
                    values (%s, %s, %s, %s, %s, 'AnalystReview', 1.0, %s, %s)
                    on conflict (evaluation_id, source) do update
                    set label = excluded.label,
                        confidence = excluded.confidence,
                        labeled_by = excluded.labeled_by,
                        labeled_at = excluded.labeled_at
                    """,
                    (uuid4(), before[2], before[3], before[1], 1 if request.resolution == "Fraud" else 0, actor_id, now),
                )
            self._audit(cursor, "review.updated", "FraudReview", review_id, actor_id, _review_dict(before), _review_dict(after), None)
            return _to_review(after)

    def list_alerts(self, status: str | None = "Pending", limit: int = 100) -> list[FraudAlert]:
        with self._connect() as connection, connection.cursor() as cursor:
            cursor.execute(
                """
                select id, evaluation_id, severity, status, adapter, payload_json, attempts,
                       created_at, delivered_at, acknowledged_at
                from fraud_alerts
                where (%s is null or status = %s)
                order by case severity when 'Critical' then 1 else 2 end, created_at desc
                limit %s
                """,
                (status, status, max(1, min(limit, 500))),
            )
            return [
                FraudAlert(
                    alertId=row[0], evaluationId=row[1], severity=row[2], status=row[3], adapter=row[4],
                    payload=json.loads(row[5]), attempts=row[6], createdAt=row[7], deliveredAt=row[8], acknowledgedAt=row[9],
                )
                for row in cursor.fetchall()
            ]

    def list_models(self) -> list[FraudModelVersion]:
        with self._connect() as connection, connection.cursor() as cursor:
            cursor.execute(_MODEL_SELECT + " order by created_at desc, name, version")
            return [_to_model(row) for row in cursor.fetchall()]

    def load_serving_models(self, object_type: str) -> list[FraudModelVersion]:
        with self._connect() as connection, connection.cursor() as cursor:
            cursor.execute(
                _MODEL_SELECT + " where object_type = %s and status in ('Shadow', 'Canary', 'Active') order by created_at desc",
                (object_type,),
            )
            return [_to_model(row) for row in cursor.fetchall()]

    def register_model(self, request: FraudModelRegisterRequest, actor_id: UUID | None = None) -> FraudModelVersion:
        if request.feature_schema_version != "conv_features_v1":
            raise RepositoryConflictError("Model feature schema is not supported by serving")
        candidate_gate = bool(request.metrics.get("candidateGatePassed"))
        if not candidate_gate:
            raise RepositoryConflictError("Model did not pass the Candidate quality gate")
        model_id = uuid4()
        now = datetime.now(timezone.utc)
        with self._connect() as connection, connection.cursor() as cursor:
            try:
                cursor.execute(
                    """
                    insert into fraud_model_versions
                    (
                        id, name, object_type, version, dataset_scope, status, artifact_uri, artifact_sha256,
                        feature_schema_version, dataset_manifest_sha256, dependency_lock_sha256, code_revision,
                        trained_from, trained_to, label_cutoff, positive_count, negative_count,
                        metrics_json, thresholds_json, model_card, created_at, created_by
                    )
                    values (%s, %s, %s, %s, %s, 'Candidate', %s, %s, %s, %s, %s, %s,
                            %s, %s, %s, %s, %s, %s, %s, %s, %s, %s)
                    """,
                    (
                        model_id, request.name, request.object_type, request.version, request.dataset_scope,
                        request.artifact_uri, request.artifact_sha256, request.feature_schema_version,
                        request.dataset_manifest_sha256, request.dependency_lock_sha256, request.code_revision,
                        request.trained_from, request.trained_to, request.label_cutoff,
                        request.positive_count, request.negative_count,
                        json.dumps(request.metrics, sort_keys=True), json.dumps(request.thresholds, sort_keys=True),
                        request.model_card, now, actor_id,
                    ),
                )
            except Exception as error:
                if "uq_fraud_model_name_version" in str(error) or "duplicate key" in str(error).lower():
                    raise RepositoryConflictError("Model name/version is already registered") from error
                raise
            self._audit(cursor, "model.registered", "FraudModel", model_id, actor_id, None, request.model_dump(by_alias=True, mode="json"), None)
            cursor.execute(_MODEL_SELECT + " where id = %s", (model_id,))
            return _to_model(cursor.fetchone())

    def transition_model(self, model_id: UUID, target: FraudModelStatus, actor_id: UUID | None = None) -> FraudModelVersion:
        now = datetime.now(timezone.utc)
        allowed = {
            "Candidate": {"Shadow", "Rejected"},
            "Shadow": {"Canary", "Retired", "Rejected"},
            "Canary": {"Active", "Retired", "Rejected"},
            "Active": {"Retired"},
            "Retired": {"Shadow"},
            "Rejected": set(),
        }
        with self._connect() as connection, connection.cursor() as cursor:
            cursor.execute(_MODEL_SELECT + " where id = %s for update", (model_id,))
            row = cursor.fetchone()
            if not row:
                raise RepositoryNotFoundError("Fraud model was not found")
            current = _to_model(row)
            if target.value not in allowed[current.status.value]:
                raise RepositoryConflictError(f"Invalid model transition {current.status.value} -> {target.value}")
            if target in {FraudModelStatus.canary, FraudModelStatus.active}:
                _ensure_production_gate(current)
            if target in {FraudModelStatus.shadow, FraudModelStatus.canary, FraudModelStatus.active}:
                cursor.execute(
                    """
                    update fraud_model_versions
                    set status = 'Retired', retired_at = %s
                    where object_type = %s and status = %s and id <> %s
                    """,
                    (now, current.object_type, target.value, model_id),
                )
            cursor.execute(
                """
                update fraud_model_versions
                set status = %s,
                    approved_at = case when %s in ('Canary', 'Active') then %s else approved_at end,
                    approved_by = case when %s in ('Canary', 'Active') then %s else approved_by end,
                    activated_at = case when %s = 'Active' then %s else activated_at end,
                    retired_at = case when %s = 'Retired' then %s else null end
                where id = %s
                """,
                (target.value, target.value, now, target.value, actor_id, target.value, now, target.value, now, model_id),
            )
            self._audit(
                cursor, "model.transitioned", "FraudModel", model_id, actor_id,
                {"status": current.status.value}, {"status": target.value}, None,
            )
            cursor.execute(_MODEL_SELECT + " where id = %s", (model_id,))
            return _to_model(cursor.fetchone())

    def rollback_model(self, object_type: str, actor_id: UUID | None = None) -> FraudModelVersion:
        now = datetime.now(timezone.utc)
        with self._connect() as connection, connection.cursor() as cursor:
            cursor.execute(
                _MODEL_SELECT + " where object_type = %s and status = 'Retired' and dataset_scope = 'affiliate-domain' order by retired_at desc nulls last limit 1 for update",
                (object_type,),
            )
            row = cursor.fetchone()
            if not row:
                raise RepositoryNotFoundError("No retired affiliate-domain model is available for rollback")
            target = _to_model(row)
            _ensure_production_gate(target)
            cursor.execute("update fraud_model_versions set status = 'Retired', retired_at = %s where object_type = %s and status = 'Active'", (now, object_type))
            cursor.execute("update fraud_model_versions set status = 'Active', activated_at = %s, retired_at = null where id = %s", (now, target.model_id))
            self._audit(cursor, "model.rolled_back", "FraudModel", target.model_id, actor_id, None, {"status": "Active"}, None)
            cursor.execute(_MODEL_SELECT + " where id = %s", (target.model_id,))
            return _to_model(cursor.fetchone())

    def load_active_policy(self) -> FraudDecisionPolicy:
        with self._connect() as connection, connection.cursor() as cursor:
            cursor.execute(_POLICY_SELECT + " where status = 'Active' limit 1")
            row = cursor.fetchone()
            if not row:
                raise RepositoryNotFoundError("No active fraud decision policy exists")
            return _to_policy(row)

    def activate_policy(self, request: FraudDecisionPolicyWriteRequest, actor_id: UUID | None = None) -> FraudDecisionPolicy:
        if request.auto_action_enabled and (request.kill_switch_enabled or request.max_auto_actions_per_hour <= 0):
            raise RepositoryConflictError("Auto-action requires kill switch off and a positive hourly cap")
        now = datetime.now(timezone.utc)
        policy_id = uuid4()
        with self._connect() as connection, connection.cursor() as cursor:
            if request.auto_action_enabled:
                cursor.execute(_MODEL_SELECT + " where status = 'Active' and object_type = 'Conversion' limit 1 for update")
                active_model = cursor.fetchone()
                if not active_model:
                    raise RepositoryConflictError("Auto-action requires an Active affiliate-domain model")
                _ensure_production_gate(_to_model(active_model))
            cursor.execute("lock table fraud_decision_policies in share row exclusive mode")
            cursor.execute("select coalesce(max(version), 0) + 1 from fraud_decision_policies")
            version = int(cursor.fetchone()[0])
            cursor.execute("update fraud_decision_policies set status = 'Retired' where status = 'Active'")
            cursor.execute(
                """
                insert into fraud_decision_policies
                    (id, version, status, review_threshold, block_threshold, canary_percentage,
                     auto_action_enabled, kill_switch_enabled, max_auto_actions_per_hour,
                     segment_thresholds_json, created_at, created_by, activated_at)
                values (%s, %s, 'Active', %s, %s, %s, %s, %s, %s, %s, %s, %s, %s)
                """,
                (
                    policy_id, version, request.review_threshold, request.block_threshold,
                    request.canary_percentage, request.auto_action_enabled, request.kill_switch_enabled,
                    request.max_auto_actions_per_hour, json.dumps(request.segment_thresholds, sort_keys=True),
                    now, actor_id, now,
                ),
            )
            self._audit(cursor, "policy.activated", "FraudPolicy", policy_id, actor_id, None, request.model_dump(by_alias=True), None)
            cursor.execute(_POLICY_SELECT + " where id = %s", (policy_id,))
            return _to_policy(cursor.fetchone())

    def set_kill_switch(self, enabled: bool, actor_id: UUID | None = None) -> FraudDecisionPolicy:
        with self._connect() as connection, connection.cursor() as cursor:
            cursor.execute(_POLICY_SELECT + " where status = 'Active' limit 1 for update")
            before = cursor.fetchone()
            if not before:
                raise RepositoryNotFoundError("No active fraud decision policy exists")
            cursor.execute(
                "update fraud_decision_policies set kill_switch_enabled = %s, auto_action_enabled = case when %s then false else auto_action_enabled end where id = %s",
                (enabled, enabled, before[0]),
            )
            self._audit(cursor, "policy.kill_switch", "FraudPolicy", before[0], actor_id, {"enabled": before[7]}, {"enabled": enabled}, None)
            cursor.execute(_POLICY_SELECT + " where id = %s", (before[0],))
            return _to_policy(cursor.fetchone())

    def dashboard_summary(self) -> dict[str, Any]:
        with self._connect() as connection, connection.cursor() as cursor:
            cursor.execute(
                """
                select
                    count(*) filter (where evaluated_at >= now() - interval '24 hours') as evaluations_24h,
                    count(*) filter (where decision = 2 and evaluated_at >= now() - interval '24 hours') as suspicious_24h,
                    avg(risk_score) filter (where evaluated_at >= now() - interval '24 hours') as avg_score_24h,
                    percentile_cont(0.95) within group (order by risk_score) filter (where evaluated_at >= now() - interval '24 hours') as p95_score_24h
                from fraud_results
                """
            )
            result = cursor.fetchone()
            cursor.execute("select status, count(*) from fraud_review_cases group by status")
            reviews = {row[0]: int(row[1]) for row in cursor.fetchall()}
            cursor.execute("select coalesce(model_version, 'rule-only'), count(*) from fraud_results where evaluated_at >= now() - interval '24 hours' group by model_version")
            models = {row[0]: int(row[1]) for row in cursor.fetchall()}
            cursor.execute("select count(*) from fraud_review_cases where status <> 'Resolved' and due_at < now()")
            overdue = int(cursor.fetchone()[0])
            cursor.execute("select count(*) from fraud_alerts where status = 'Pending'")
            pending_alerts = int(cursor.fetchone()[0])
            cursor.execute("select prediction_psi, severity, window_to from fraud_drift_snapshots order by window_to desc limit 1")
            drift = cursor.fetchone()
            total = int(result[0] or 0)
            suspicious = int(result[1] or 0)
            return {
                "evaluations24h": total,
                "suspicious24h": suspicious,
                "suspiciousRate24h": suspicious / total if total else 0,
                "averageScore24h": float(result[2] or 0),
                "p95Score24h": float(result[3] or 0),
                "reviewsByStatus": reviews,
                "predictionsByModel": models,
                "overdueReviews": overdue,
                "pendingAlerts": pending_alerts,
                "latestDrift": {"psi": float(drift[0]), "severity": drift[1], "windowTo": drift[2].isoformat()} if drift else None,
            }

    def recalculate_drift(self, object_type: str = "Conversion", hours: int = 24) -> dict[str, Any]:
        hours = max(1, min(hours, 24 * 30))
        now = datetime.now(timezone.utc)
        window_from = now - timedelta(hours=hours)
        with self._connect() as connection, connection.cursor() as cursor:
            cursor.execute(
                _MODEL_SELECT + " where object_type = %s and status in ('Active', 'Canary', 'Shadow') order by case status when 'Active' then 1 when 'Canary' then 2 else 3 end limit 1",
                (object_type,),
            )
            row = cursor.fetchone()
            if not row:
                raise RepositoryNotFoundError("No serving fraud model is available for drift calculation")
            model = _to_model(row)
            reference = model.metrics.get("predictionReference", {})
            bins = reference.get("bins")
            expected = reference.get("proportions")
            if not bins or not expected:
                raise RepositoryConflictError("Model package does not contain a prediction drift reference")
            cursor.execute(
                """
                select probability, features_json
                from fraud_model_predictions
                where model_version_id = %s and created_at >= %s and created_at < %s
                order by created_at
                """,
                (model.model_id, window_from, now),
            )
            predictions = cursor.fetchall()
            if len(predictions) < 100:
                raise RepositoryConflictError("At least 100 recent predictions are required for drift calculation")
            actual = [float(item[0]) for item in predictions]
            psi = population_stability_index(expected, actual, bins)
            missing_counts: dict[str, int] = {}
            for _, encoded in predictions:
                features = json.loads(encoded) if isinstance(encoded, str) else encoded
                for name, value in (features or {}).items():
                    if value is None or value == "Unknown":
                        missing_counts[name] = missing_counts.get(name, 0) + 1
            missing_rates = {name: count / len(predictions) for name, count in sorted(missing_counts.items())}
            severity = "Critical" if psi >= 0.25 else "Warning" if psi >= 0.10 else "Normal"
            snapshot_id = uuid4()
            cursor.execute(
                """
                insert into fraud_drift_snapshots
                    (id, model_version_id, window_from, window_to, prediction_psi, feature_drift_json,
                     missing_rate_json, sample_count, severity, created_at)
                values (%s, %s, %s, %s, %s, '{}', %s, %s, %s, %s)
                """,
                (snapshot_id, model.model_id, window_from, now, psi, json.dumps(missing_rates), len(predictions), severity, now),
            )
            return {
                "snapshotId": str(snapshot_id), "modelId": str(model.model_id), "modelVersion": model.version,
                "windowFrom": window_from.isoformat(), "windowTo": now.isoformat(), "sampleCount": len(predictions),
                "predictionPsi": psi, "missingRates": missing_rates, "severity": severity,
            }

    def _hash(self, namespace: str, value: str | None) -> str | None:
        if not value:
            return None
        return hashlib.sha256(f"{self._hash_salt}:{namespace}:{value.strip()}".encode("utf-8")).hexdigest()

    @staticmethod
    def _insert_rule_version(cursor: Any, rule_id: UUID, version: int, request: FraudRuleWriteRequest, status: int, now: datetime, actor_id: UUID | None) -> None:
        cursor.execute(
            """
            insert into fraud_rule_versions
                (id, rule_id, version, name, condition_expression, action, risk_score, status, priority, created_at, created_by)
            values (%s, %s, %s, %s, %s, %s, %s, %s, %s, %s, %s)
            """,
            (uuid4(), rule_id, version, request.name, request.condition_expression, request.action, request.risk_score, status, request.priority, now, actor_id),
        )

    @staticmethod
    def _audit(cursor: Any, action: str, object_type: str, object_id: UUID, actor_id: UUID | None, before: Any, after: Any, correlation_id: str | None) -> None:
        cursor.execute(
            """
            insert into fraud_audit_events
                (id, action, object_type, object_id, actor_id, before_json, after_json, correlation_id, created_at)
            values (%s, %s, %s, %s, %s, %s, %s, %s, %s)
            """,
            (
                uuid4(), action, object_type, object_id, actor_id,
                json.dumps(before, ensure_ascii=False, default=str) if before is not None else None,
                json.dumps(after, ensure_ascii=False, default=str) if after is not None else None,
                correlation_id, datetime.now(timezone.utc),
            ),
        )


class CachedRuleProvider:
    def __init__(self, repository: RuleRepository, ttl_seconds: float | None = None) -> None:
        self._repository = repository
        self._ttl_seconds = ttl_seconds if ttl_seconds is not None else float(os.getenv("FRAUD_RULE_CACHE_SECONDS", "30"))
        self._rules: list[FraudRuleSnapshot] = default_rules()
        self._expires_at = 0.0
        self._refresh_lock = Lock()

    def invalidate(self) -> None:
        with self._refresh_lock:
            self._expires_at = 0.0

    def __call__(self) -> list[FraudRuleSnapshot]:
        now = monotonic()
        if now < self._expires_at:
            return self._rules
        with self._refresh_lock:
            now = monotonic()
            if now < self._expires_at:
                return self._rules
            try:
                self._rules = self._repository.load_active_rules()
            except Exception:
                logger.exception("Could not refresh fraud rules; keeping the last known rule set")
            self._expires_at = monotonic() + self._ttl_seconds
            return self._rules


def _to_rule(row: Any, status: str) -> FraudRuleSnapshot:
    return FraudRuleSnapshot(
        ruleId=row[0], name=row[1], conditionExpression=row[2], action=row[3],
        riskScore=float(row[4]), status=status, priority=row[5], version=row[6],
    )


def _review_priority(score: float, now: datetime) -> tuple[str, datetime]:
    if score >= 90:
        return "Critical", now + timedelta(hours=2)
    if score >= 75:
        return "High", now + timedelta(hours=8)
    if score >= 60:
        return "Medium", now + timedelta(hours=24)
    return "Low", now + timedelta(hours=72)


def _to_review(row: Any) -> FraudReviewCase:
    return FraudReviewCase(
        reviewId=row[0], evaluationId=row[1], objectType=row[2], objectId=row[3], riskScore=float(row[4]),
        priority=row[5], status=row[6], assigneeId=row[7], dueAt=row[8], resolution=row[9], note=row[10],
        evidence=json.loads(row[11]) if row[11] else None, createdAt=row[12], updatedAt=row[13], resolvedAt=row[14],
    )


def _review_dict(row: Any) -> dict[str, Any]:
    return _to_review(row).model_dump(by_alias=True, mode="json")


def _to_model(row: Any) -> FraudModelVersion:
    return FraudModelVersion(
        modelId=row[0], name=row[1], objectType=row[2], version=row[3], datasetScope=row[4], status=row[5],
        artifactUri=row[6], artifactSha256=row[7], featureSchemaVersion=row[8],
        datasetManifestSha256=row[9], dependencyLockSha256=row[10], codeRevision=row[11],
        positiveCount=row[12], negativeCount=row[13], metrics=json.loads(row[14]), thresholds=json.loads(row[15]),
        modelCard=row[16], createdAt=row[17], activatedAt=row[18],
    )


def _to_policy(row: Any) -> FraudDecisionPolicy:
    return FraudDecisionPolicy(
        policyId=row[0], version=row[1], status=row[2], reviewThreshold=float(row[3]), blockThreshold=float(row[4]),
        canaryPercentage=float(row[5]), autoActionEnabled=row[6], killSwitchEnabled=row[7],
        maxAutoActionsPerHour=row[8], segmentThresholds=json.loads(row[9]) if row[9] else {}, createdAt=row[10],
    )


def _ensure_production_gate(model: FraudModelVersion) -> None:
    if model.dataset_scope != "affiliate-domain":
        raise RepositoryConflictError("Only affiliate-domain models can enter Canary or Active")
    locked = model.metrics.get("lockedTest", model.metrics)
    precision = float(locked.get("precision", 0))
    recall = float(locked.get("recall", 0))
    false_positive_rate = float(locked.get("falsePositiveRate", 1))
    if precision < 0.90 or recall < 0.80 or false_positive_rate > 0.02:
        raise RepositoryConflictError("Model does not meet precision/recall/FPR production gates")
    if model.positive_count < 1000 or model.negative_count <= 0:
        raise RepositoryConflictError("Model does not have enough confirmed domain labels for production activation")
