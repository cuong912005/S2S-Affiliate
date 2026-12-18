import json
import logging
import os
from time import perf_counter
from uuid import UUID, uuid4

from fastapi import Depends, FastAPI, Header, HTTPException, Query, Response, Request

from app.authorization import Permission
from fastapi.middleware.cors import CORSMiddleware

from fraud_shared.evaluator import FraudEvaluator
from fraud_shared.feature_engine import FeatureExtractor
from fraud_shared.models import (
    FraudAlert,
    FraudEvaluationRequest,
    FraudEvaluationResponse,
    FraudDecisionPolicy,
    FraudDecisionPolicyWriteRequest,
    FraudKillSwitchRequest,
    FraudModelRegisterRequest,
    FraudModelTransitionRequest,
    FraudModelVersion,
    FraudReviewCase,
    FraudReviewUpdateRequest,
    FraudReviewResolveRequest,
    FraudRulePublishRequest,
    FraudRuleRollbackRequest,
    FraudRuleSnapshot,
    FraudRuleWriteRequest,
)
from fraud_shared.monitoring import metrics
from fraud_shared.ml.decision_policy import DecisionPolicyEngine
from fraud_shared.ml.model_loader import ModelScorer
from fraud_shared.repository import (
    CachedRuleProvider,
    FraudRepository,
    RepositoryConflictError,
    RepositoryNotFoundError,
)
from fraud_shared.rule_engine import default_rules

logger = logging.getLogger(__name__)

app = FastAPI(title="S2S Fraud Detection API", version="0.3.0")
app.add_middleware(
    CORSMiddleware,
    allow_origins=["http://localhost:5173", "http://127.0.0.1:5173"],
    allow_credentials=False,
    allow_methods=["*"],
    allow_headers=["*"],
)
repository = FraudRepository.from_environment()
rule_provider = CachedRuleProvider(repository) if repository else None
feature_extractor = FeatureExtractor(repository, strict=True)
model_scorer = ModelScorer(repository) if repository else None
evaluator = FraudEvaluator(
    rule_provider=rule_provider,
    model_scorer=model_scorer,
    policy_engine=DecisionPolicyEngine(repository),
)


# Trả trạng thái dịch vụ và thông tin model đang được nạp.
@app.get("/health")
def health() -> dict[str, object]:
    return {
        "status": "ok",
        "mode": "database" if repository else "in-memory",
        "model": model_scorer.status if model_scorer else {"modelVersion": None, "mode": None, "lastError": None},
    }


# Xuất số liệu giám sát Fraud theo định dạng Prometheus.
@app.get("/metrics", response_class=Response)
def prometheus_metrics() -> Response:
    return Response(metrics.render(), media_type="text/plain; version=0.0.4")


# Kiểm tra Fraud DB trước khi báo dịch vụ sẵn sàng.
@app.get("/ready")
def readiness() -> dict[str, str]:
    if repository is None:
        raise HTTPException(status_code=503, detail="Database is required")
    try:
        repository.check_readiness()
    except Exception:
        raise HTTPException(status_code=503, detail="Database is unavailable") from None
    return {"status": "ready"}


# Lỗi lấy lịch sử hoặc lưu kết quả phải trả lỗi để client không coi đánh giá thiếu bằng chứng là hợp lệ.
@app.post("/api/v1/fraud/evaluate", dependencies=[Depends(Permission("fraud-rules.test"))], response_model=FraudEvaluationResponse, response_model_by_alias=True)
def evaluate(
    request: FraudEvaluationRequest,
    x_correlation_id: str | None = Header(default=None),
) -> FraudEvaluationResponse:
    started = perf_counter()
    try:
        # Tạo bản sao yêu cầu có thêm đặc trưng từ dữ liệu gửi lên và lịch sử.
        enriched_request = feature_extractor.enrich(request)
    except Exception as error:
        logger.exception("Could not load fraud feature history")
        raise HTTPException(status_code=503, detail="Fraud feature history is unavailable") from error
    result = evaluator.evaluate(enriched_request)
    if repository:
        try:
            repository.save_result(uuid4(), enriched_request, result, x_correlation_id)
        except Exception as error:
            logger.exception("Could not persist fraud evaluation")
            raise HTTPException(status_code=503, detail="Fraud result persistence is unavailable") from error
    metrics.record_evaluation("api", result.decision.value, perf_counter() - started, result.matched_rules)
    metrics.record_model(
        result.model_version, result.scoring_mode, result.decision_action.value, result.inference_ms,
        "no-serving-model" if model_scorer and enriched_request.object_type == "Conversion" and result.model_version is None else None,
    )
    return result


# Liệt kê các luật gian lận khả dụng cho đánh giá.
@app.get("/api/v1/fraud/rules", dependencies=[Depends(Permission("fraud-rules.read"))], response_model=list[FraudRuleSnapshot], response_model_by_alias=True)
def get_rules() -> list[FraudRuleSnapshot]:
    return rule_provider() if rule_provider else default_rules()


# Tạo luật gian lận mới.
@app.post("/api/v1/fraud/rules", dependencies=[Depends(Permission("fraud-rules.create"))], response_model=FraudRuleSnapshot, response_model_by_alias=True, status_code=201)
def create_rule(request: FraudRuleWriteRequest) -> FraudRuleSnapshot:
    repo = _require_repository()
    try:
        result = repo.create_rule(request)
        rule_provider.invalidate()
        return result
    except Exception as error:
        _raise_repository_error(error)


# Cập nhật nội dung luật và lưu phiên bản mới.
@app.put("/api/v1/fraud/rules/{rule_id}", dependencies=[Depends(Permission("fraud-rules.update"))], response_model=FraudRuleSnapshot, response_model_by_alias=True)
def update_rule(rule_id: UUID, request: FraudRuleWriteRequest) -> FraudRuleSnapshot:
    repo = _require_repository()
    try:
        result = repo.update_rule(rule_id, request)
        rule_provider.invalidate()
        return result
    except Exception as error:
        _raise_repository_error(error)


# Công bố phiên bản luật để áp dụng khi đánh giá.
@app.post("/api/v1/fraud/rules/{rule_id}/publish", dependencies=[Depends(Permission("fraud-rules.change-status"))], response_model=FraudRuleSnapshot, response_model_by_alias=True)
def publish_rule(rule_id: UUID, request: FraudRulePublishRequest) -> FraudRuleSnapshot:
    repo = _require_repository()
    try:
        result = repo.publish_rule(rule_id, request.expected_version)
        rule_provider.invalidate()
        _publish_rule_changed(result)
        return result
    except Exception as error:
        _raise_repository_error(error)


# Khôi phục luật từ phiên bản đã lưu.
@app.post("/api/v1/fraud/rules/{rule_id}/rollback", dependencies=[Depends(Permission("fraud-rules.change-status"))], response_model=FraudRuleSnapshot, response_model_by_alias=True)
def rollback_rule(rule_id: UUID, request: FraudRuleRollbackRequest) -> FraudRuleSnapshot:
    repo = _require_repository()
    try:
        result = repo.rollback_rule(rule_id, request.target_version)
        rule_provider.invalidate()
        _publish_rule_changed(result)
        return result
    except Exception as error:
        _raise_repository_error(error)


# Liệt kê hồ sơ kiểm duyệt theo trạng thái.
@app.get("/api/v1/fraud/reviews", dependencies=[Depends(Permission("fraud-rules.read"))], response_model=list[FraudReviewCase], response_model_by_alias=True)
def get_reviews(
    status: str | None = Query(default=None, pattern="^(Open|Assigned|Escalated|Resolved)$"),
    limit: int = Query(default=100, ge=1, le=500),
) -> list[FraudReviewCase]:
    try:
        return _require_repository().list_reviews(status, limit)
    except Exception as error:
        _raise_repository_error(error)


# Cập nhật trạng thái hoặc thông tin xử lý hồ sơ kiểm duyệt.
@app.patch("/api/v1/fraud/reviews/{review_id}", dependencies=[Depends(Permission("fraud-rules.change-status"))], response_model=FraudReviewCase, response_model_by_alias=True)
def update_review(review_id: UUID, request: FraudReviewUpdateRequest, http_request: Request) -> FraudReviewCase:
    try:
        if request.status == "Resolved":
            raise HTTPException(409, "Use the resolution endpoint with fraud-reviews.resolve permission")
        actor = http_request.state.authenticated_user
        return _require_repository().update_review(review_id, request, UUID(actor["userId"]))
    except Exception as error:
        if isinstance(error, HTTPException):
            raise
        _raise_repository_error(error)


# Lấy actor từ phiên đã xác thực vì body quyết định không phải nguồn danh tính đáng tin.
@app.post("/api/v1/fraud/reviews/{review_id}/resolve", dependencies=[Depends(Permission("fraud-reviews.resolve"))])
def resolve_review(review_id: UUID, request: FraudReviewResolveRequest, http_request: Request):
    actor=http_request.state.authenticated_user
    if actor.get("role") not in {"Admin", 1}:
        raise HTTPException(403,"Admin role is required")
    try:
        return _require_repository().resolve_review(review_id,request,UUID(actor["userId"]))
    except Exception as error:
        _raise_repository_error(error)


# Đọc kết quả áp dụng quyết định kiểm duyệt tại Core.
@app.get("/api/v1/fraud/reviews/{review_id}/application", dependencies=[Depends(Permission("fraud-rules.read"))])
def review_application(review_id: UUID):
    try:
        result=_require_repository().review_application(review_id)
        if result is None:
            raise HTTPException(404,"Review application was not found")
        return result
    except Exception as error:
        if isinstance(error, HTTPException):
            raise
        _raise_repository_error(error)


# Liệt kê cảnh báo rủi ro theo trạng thái.
@app.get("/api/v1/fraud/alerts", dependencies=[Depends(Permission("fraud-rules.read"))], response_model=list[FraudAlert], response_model_by_alias=True)
def get_alerts(
    status: str | None = Query(default="Pending", pattern="^(Pending|Delivered|Failed|Acknowledged)$"),
    limit: int = Query(default=100, ge=1, le=500),
) -> list[FraudAlert]:
    try:
        return _require_repository().list_alerts(status, limit)
    except Exception as error:
        _raise_repository_error(error)


# Liệt kê các phiên bản model đã đăng ký.
@app.get("/api/v1/fraud/models", dependencies=[Depends(Permission("fraud-models.read"))], response_model=list[FraudModelVersion], response_model_by_alias=True)
def get_models() -> list[FraudModelVersion]:
    try:
        return _require_repository().list_models()
    except Exception as error:
        _raise_repository_error(error)


# Đăng ký phiên bản model và thông tin tệp mô hình.
@app.post("/api/v1/fraud/models", dependencies=[Depends(Permission("fraud-models.manage"))], response_model=FraudModelVersion, response_model_by_alias=True, status_code=201)
def register_model(request: FraudModelRegisterRequest) -> FraudModelVersion:
    try:
        return _require_repository().register_model(request)
    except Exception as error:
        _raise_repository_error(error)


# Xóa cache sau chuyển trạng thái để lượt chấm tiếp theo dùng đúng model vừa được chọn.
@app.post("/api/v1/fraud/models/{model_id}/transition", dependencies=[Depends(Permission("fraud-models.manage"))], response_model=FraudModelVersion, response_model_by_alias=True)
def transition_model(model_id: UUID, request: FraudModelTransitionRequest) -> FraudModelVersion:
    try:
        result = _require_repository().transition_model(model_id, request.target_status)
        if model_scorer:
            model_scorer.invalidate()
        _publish_lifecycle("fraud.model.activated", str(model_id), {"modelId": str(model_id), "status": result.status.value, "version": result.version})
        return result
    except Exception as error:
        _raise_repository_error(error)


# Khôi phục model phục vụ cho loại đối tượng đã chọn.
@app.post("/api/v1/fraud/models/rollback/{object_type}", dependencies=[Depends(Permission("fraud-models.manage"))], response_model=FraudModelVersion, response_model_by_alias=True)
def rollback_model(object_type: str) -> FraudModelVersion:
    try:
        result = _require_repository().rollback_model(object_type)
        if model_scorer:
            model_scorer.invalidate()
        _publish_lifecycle("fraud.model.activated", str(result.model_id), {"modelId": str(result.model_id), "status": "Active", "version": result.version})
        return result
    except Exception as error:
        _raise_repository_error(error)


# Đọc chính sách quyết định rủi ro đang áp dụng.
@app.get("/api/v1/fraud/policy", dependencies=[Depends(Permission("fraud-models.read"))], response_model=FraudDecisionPolicy, response_model_by_alias=True)
def get_policy() -> FraudDecisionPolicy:
    try:
        return _require_repository().load_active_policy()
    except Exception as error:
        _raise_repository_error(error)


# Lưu và kích hoạt phiên bản chính sách mới.
@app.put("/api/v1/fraud/policy", dependencies=[Depends(Permission("fraud-models.manage"))], response_model=FraudDecisionPolicy, response_model_by_alias=True)
def activate_policy(request: FraudDecisionPolicyWriteRequest) -> FraudDecisionPolicy:
    try:
        result = _require_repository().activate_policy(request)
        _publish_lifecycle("fraud.policy.activated", str(result.policy_id), {"policyId": str(result.policy_id), "version": result.version})
        return result
    except Exception as error:
        _raise_repository_error(error)


# Bật hoặc tắt cơ chế dừng hành động tự động.
@app.post("/api/v1/fraud/policy/kill-switch", dependencies=[Depends(Permission("fraud-models.manage"))], response_model=FraudDecisionPolicy, response_model_by_alias=True)
def set_kill_switch(request: FraudKillSwitchRequest) -> FraudDecisionPolicy:
    try:
        result = _require_repository().set_kill_switch(request.enabled)
        _publish_lifecycle("fraud.policy.activated", str(result.policy_id), {"policyId": str(result.policy_id), "version": result.version, "killSwitchEnabled": result.kill_switch_enabled})
        return result
    except Exception as error:
        _raise_repository_error(error)


# Trả số liệu tổng hợp giám sát gian lận.
@app.get("/api/v1/fraud/dashboard", dependencies=[Depends(Permission("fraud-rules.read"))])
def get_dashboard() -> dict[str, object]:
    try:
        return _require_repository().dashboard_summary()
    except Exception as error:
        _raise_repository_error(error)


# Tính lại độ lệch phân bố dự đoán của model.
@app.post("/api/v1/fraud/monitoring/drift/recalculate", dependencies=[Depends(Permission("fraud-models.manage"))])
def recalculate_drift(
    object_type: str = Query(default="Conversion", pattern="^Conversion$"),
    hours: int = Query(default=24, ge=1, le=720),
) -> dict[str, object]:
    try:
        return _require_repository().recalculate_drift(object_type, hours)
    except Exception as error:
        _raise_repository_error(error)


# Phát lại kết quả đánh giá đã lưu của sự kiện.
@app.post("/api/v1/fraud/events/{event_id}/replay", dependencies=[Depends(Permission("fraud-rules.change-status"))], status_code=202)
def replay_event(event_id: UUID) -> dict[str, str]:
    try:
        topic, payload = _require_repository().prepare_replay(event_id)
        _publish_message(topic, str(event_id), payload)
        metrics.record_event("api", "replay-requested")
        return {"status": "Accepted", "eventId": str(event_id), "topic": topic}
    except Exception as error:
        _raise_repository_error(error)


def _require_repository() -> FraudRepository:
    if repository is None:
        raise HTTPException(status_code=503, detail="Fraud database is not configured")
    return repository


def _raise_repository_error(error: Exception):
    if isinstance(error, RepositoryNotFoundError):
        raise HTTPException(status_code=404, detail=str(error)) from error
    if isinstance(error, RepositoryConflictError):
        raise HTTPException(status_code=409, detail=str(error)) from error
    logger.exception("Fraud repository operation failed")
    raise HTTPException(status_code=503, detail="Fraud repository is unavailable") from error


def _publish_rule_changed(rule: FraudRuleSnapshot) -> None:
    bootstrap_servers = os.getenv("KAFKA_BOOTSTRAP_SERVERS")
    if not bootstrap_servers:
        return
    try:
        from confluent_kafka import Producer

        _publish_message(
            os.getenv("FRAUD_RULE_TOPIC", "fraud.rule.published"),
            str(rule.rule_id),
            json.dumps({"ruleId": str(rule.rule_id), "version": rule.version, "eventType": "FraudRulePublished", "schemaVersion": 1}, separators=(",", ":")),
        )
    except Exception:
        logger.exception("Fraud rule was published but Kafka cache invalidation failed")


def _publish_message(topic: str, key: str, value: str) -> None:
    bootstrap_servers = os.getenv("KAFKA_BOOTSTRAP_SERVERS")
    if not bootstrap_servers:
        raise RepositoryConflictError("Kafka is not configured")
    from confluent_kafka import Producer

    producer = Producer({"bootstrap.servers": bootstrap_servers})
    producer.produce(topic, key=key, value=value)
    if producer.flush(5):
        raise RepositoryConflictError("Kafka did not accept the replay event")


def _publish_lifecycle(topic: str, key: str, payload: dict[str, object]) -> None:
    if not os.getenv("KAFKA_BOOTSTRAP_SERVERS"):
        return
    _publish_message(topic, key, json.dumps({**payload, "schemaVersion": 1}, separators=(",", ":")))
