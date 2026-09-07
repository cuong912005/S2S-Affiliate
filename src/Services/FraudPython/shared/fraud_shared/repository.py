import json
import logging
import os
from datetime import datetime, timezone
from time import monotonic
from typing import Protocol
from uuid import UUID

from .models import FraudDecision, FraudEvaluationRequest, FraudEvaluationResponse, FraudRuleSnapshot
from .rule_engine import default_rules

logger = logging.getLogger(__name__)


class RuleRepository(Protocol):
    def load_active_rules(self) -> list[FraudRuleSnapshot]: ...


class FraudRepository:
    def __init__(self, database_url: str) -> None:
        self._database_url = database_url
        self._connect_timeout_seconds = int(os.getenv("DATABASE_CONNECT_TIMEOUT_SECONDS", "3"))

    @classmethod
    def from_environment(cls) -> "FraudRepository | None":
        database_url = os.getenv("DATABASE_URL")
        return cls(database_url) if database_url else None

    def _connect(self):
        import psycopg

        return psycopg.connect(self._database_url, connect_timeout=self._connect_timeout_seconds)

    def load_active_rules(self) -> list[FraudRuleSnapshot]:
        with self._connect() as connection, connection.cursor() as cursor:
            cursor.execute(
                """
                select id, name, condition_expression, action, risk_score, priority
                from fraud_rules
                where status = 3 and not is_deleted
                order by priority, id
                """
            )
            return [
                FraudRuleSnapshot(
                    ruleId=row[0],
                    name=row[1],
                    conditionExpression=row[2],
                    action=row[3],
                    riskScore=float(row[4]),
                    status="Active",
                    priority=row[5],
                )
                for row in cursor.fetchall()
            ]

    def save_result(
        self,
        result_id: UUID,
        request: FraudEvaluationRequest,
        response: FraudEvaluationResponse,
    ) -> None:
        now = datetime.now(timezone.utc)
        decision = 2 if response.decision == FraudDecision.suspicious else 1
        with self._connect() as connection, connection.cursor() as cursor:
            cursor.execute(
                """
                insert into fraud_results
                (
                    id, object_type, object_id, campaign_id, publisher_id, risk_score,
                    decision, matched_rules_json, reason, evaluated_at, created_at, is_deleted
                )
                values (%s, %s, %s, %s, %s, %s, %s, %s, %s, %s, %s, false)
                on conflict (id) do update
                set risk_score = excluded.risk_score,
                    decision = excluded.decision,
                    matched_rules_json = excluded.matched_rules_json,
                    reason = excluded.reason,
                    evaluated_at = excluded.evaluated_at,
                    updated_at = excluded.evaluated_at,
                    is_deleted = false
                """,
                (
                    result_id,
                    request.object_type,
                    request.object_id,
                    request.campaign_id,
                    request.publisher_id,
                    response.risk_score,
                    decision,
                    json.dumps(response.matched_rules, ensure_ascii=False),
                    response.reason,
                    now,
                    now,
                ),
            )


class CachedRuleProvider:
    def __init__(self, repository: RuleRepository, ttl_seconds: float | None = None) -> None:
        self._repository = repository
        self._ttl_seconds = ttl_seconds or float(os.getenv("FRAUD_RULE_CACHE_SECONDS", "30"))
        self._rules: list[FraudRuleSnapshot] = default_rules()
        self._expires_at = 0.0

    def __call__(self) -> list[FraudRuleSnapshot]:
        now = monotonic()
        if now < self._expires_at:
            return self._rules

        try:
            loaded_rules = self._repository.load_active_rules()
            self._rules = loaded_rules
        except Exception:
            logger.exception("Could not refresh fraud rules; keeping the last known rule set")

        self._expires_at = now + self._ttl_seconds
        return self._rules
