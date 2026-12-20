""" 
Snapshot đặc trưng hành vi theo thời điểm sự kiện để đánh giá gian lận. Đảm bảo nhất quán giữa train và inference.
Đọc lịch sử theo thời điểm sự kiện và lưu bộ đặc trưng đã chốt trong Fraud DB.
Nếu xử lý lại sự kiện cũ, không lấy thêm lịch sử đến muộn và không đổi kết quả đã lưu.
"""

import hashlib
import json
import logging
from datetime import datetime, timezone
from uuid import UUID

from .behavior_history import SEMANTICS_VERSION, Observation, behavior_features
from .event_mapping import evaluation_request
from .feature_engine import FeatureExtractor
from .models import FraudDecision, FraudEvaluatedEvent, FraudEvaluationRequest

logger = logging.getLogger(__name__)


class EventTimeFeatureMixin:
    #Truy vấn lịch sử theo thời điểm của sự kiện
    def _history_features(self, cursor, request, observed_before):
        # Băm khóa IP, thiết bị và mã đơn để so với các khóa đã lưu trong PostgreSQL.
        target = Observation.from_request(request, self._hash)
        # Lọc theo lúc xảy ra và lúc nhận, rồi giữ lần nhận đầu của mỗi đối tượng.
        cursor.execute("""
            select distinct on (object_type, object_id)
                object_type, object_id, occurred_at, campaign_id, publisher_id,
                ip_hash, device_hash, order_hash, order_amount, currency, signature_valid
            from fraud_raw_events
            where occurred_at >= %s - interval '30 days' and occurred_at < %s
              and received_at <= %s
              and (ip_hash = %s or device_hash = %s or publisher_id = %s
                   or (order_hash = %s and campaign_id = %s))
            order by object_type, object_id, received_at, event_id
        """, (request.occurred_at, request.occurred_at, observed_before,
              target.ip, target.device, request.publisher_id, target.order, request.campaign_id))
        history = [Observation(row[0], str(row[1]), row[2],
            str(row[3]) if row[3] else None, str(row[4]) if row[4] else None,
            row[5], row[6], row[7], float(row[8]) if row[8] is not None else None,
            row[9], row[10]) for row in cursor.fetchall()]
        return behavior_features(target, history)

    def load_behavior_features(self, request: FraudEvaluationRequest) -> dict:
        with self._connect() as connection, connection.cursor() as cursor:
            return self._history_features(cursor, request, datetime.now(timezone.utc))

    # Chỉ bổ sung ngữ cảnh cho event cũ để không ghi đè snapshot đã có
    def _legacy_click_context(self, cursor, request, observed_before):
        metadata = dict(request.metadata or {})
        if request.object_type != "Conversion" or metadata.get("contextVersion") != "1":
            return request
        try:
            click_id = UUID(metadata.get("clickId", ""))
        except ValueError:
            return request
        cursor.execute("""select payload_json from fraud_raw_events
            where object_type = 'Click' and object_id = %s and campaign_id = %s
              and publisher_id = %s and received_at <= %s and occurred_at <= %s
            order by received_at, event_id limit 1""",
            (click_id, request.campaign_id, request.publisher_id, observed_before, request.occurred_at))
        row = cursor.fetchone()
        if row is None:
            metadata["contextOrigin"] = "legacy-missing"
            return request.model_copy(update={"metadata": metadata})
        click = evaluation_request("click.received", json.loads(row[0]))
        metadata.setdefault("clickTimestamp", click.occurred_at.isoformat())
        for key in ("source", "subId"):
            if (click.metadata or {}).get(key) is not None:
                metadata.setdefault(key, click.metadata[key])
        metadata["contextOrigin"] = "click-projection"
        return request.model_copy(update={"metadata": metadata,
            "ip_address": request.ip_address or click.ip_address,
            "user_agent": request.user_agent or click.user_agent})

    # Tạo và lưu snapshot feature
    # Chốt đầu vào một lần theo event để retry không lấy thêm lịch sử đến muộn và đổi kết quả.
    def freeze_event_request(self, event_id, request, cache=None):
        if cache:
            try:
                # Lấy bộ đặc trưng đã lưu trong Redis
                cached = cache.get(event_id)
                # Chấp nhận bộ đặc trưng trong Redis khi đúng đối tượng và đúng phiên bản.
                if (cached and cached.object_id == request.object_id and cached.object_type == request.object_type
                        and cached.features.get("behavior_semantics_version") == SEMANTICS_VERSION):
                    return cached
            except Exception:
                logger.warning("Feature input cache unavailable; reading durable snapshot", exc_info=True)
        with self._connect() as connection, connection.cursor() as cursor:
            cursor.execute("select request_json, input_sha256 from fraud_event_feature_inputs where event_id = %s", (event_id,))
            saved = cursor.fetchone()
            if not saved:
                # Xử lý tuần tự các lần gửi trùng trong giai đoạn tạo đầu vào lần đầu.
                cursor.execute("select received_at from fraud_raw_events where event_id = %s for update", (event_id,))
                row = cursor.fetchone()
                if not row:
                    raise ValueError("Persist the raw event before freezing its features")
                # Mốc nhận lần đầu được giữ trong bản ghi thô, kể cả khi worker xử lý lại muộn hơn.
                observed_before = row[0]
                # Đọc lại sau khi khóa vì tiến trình khác có thể đã lưu đầu vào.
                cursor.execute("select request_json, input_sha256 from fraud_event_feature_inputs where event_id = %s", (event_id,))
                saved = cursor.fetchone()
            if saved:
                # Đối chiếu mã băm trước khi đọc lại bộ đặc trưng từ cơ sở dữ liệu.
                if hashlib.sha256(saved[0].encode()).hexdigest() != saved[1]:
                    raise ValueError("Feature input checksum mismatch")
                enriched = FraudEvaluationRequest.model_validate_json(saved[0])
            else:
                contextual = self._legacy_click_context(cursor, request, observed_before)
                history = self._history_features(cursor, contextual, observed_before)

                # Bộ cung cấp này trả đúng lịch sử đã lọc theo mốc nhận ban đầu.
                class FrozenProvider:
                    def load_behavior_features(self, _):
                        return history

                enriched = FeatureExtractor(FrozenProvider(), strict=True).enrich(contextual)
                enriched.features["behavior_semantics_version"] = SEMANTICS_VERSION
                payload = enriched.model_dump_json(by_alias=True)
                cursor.execute("""insert into fraud_event_feature_inputs
                    (event_id, semantics_version, event_time, observed_before, request_json, input_sha256)
                    values (%s, %s, %s, %s, %s, %s)""",
                    (event_id, SEMANTICS_VERSION, request.occurred_at, observed_before, payload,
                     hashlib.sha256(payload.encode()).hexdigest()))
        # Chỉ ghi giá trị vào Redis sau khi giao dịch đã commit.
        if cache:
            try:
                cache.put(event_id, enriched)
            except Exception:
                logger.warning("Could not cache committed feature input", exc_info=True)
        return enriched

    # Ưu tiên đầu ra đã lưu để nâng cấp dịch vụ không chấm lại các quyết định lịch sử.
    def load_event_output(self, event_id):
        with self._connect() as connection, connection.cursor() as cursor:
            cursor.execute("select output_event_json from fraud_event_feature_inputs where event_id = %s", (event_id,))
            row = cursor.fetchone()
            if row and row[0] is not None:
                return row[0]
            # Tương thích khi nâng cấp từ phiên bản mà các kết quả đã hoàn tất chưa có đầu vào cố định.
            # Giữ quyết định đã ghi thay vì chấm điểm lại trên dữ liệu lịch sử mới hơn.
            cursor.execute("""select object_type, object_id, decision, risk_score, matched_rules_json,
                reason_codes_json, rule_score, model_score, rule_version, model_version,
                feature_schema_version, evaluated_at, correlation_id, decision_action,
                policy_version, scoring_mode, ml_probability from fraud_results where id = %s""", (event_id,))
            old = cursor.fetchone()
            if old is None:
                return None
            return FraudEvaluatedEvent(eventId=event_id, evaluationId=event_id, eventType="FraudEvaluatedEvent",
                objectType=old[0], objectId=old[1], decision=FraudDecision.suspicious if old[2] == 2 else FraudDecision.valid,
                riskScore=float(old[3]), matchedRules=json.loads(old[4] or "[]"), reasonCodes=json.loads(old[5] or "[]"),
                ruleScore=old[6], modelScore=old[7], ruleVersion=old[8], modelVersion=old[9],
                featureSchemaVersion=old[10] or "fraud_features_v1", evaluatedAt=old[11], occurredAt=old[11],
                correlationId=old[12], decisionAction=old[13] or "Allow", policyVersion=old[14],
                scoringMode=old[15], mlProbability=old[16], schemaVersion=2).model_dump_json(by_alias=True)
