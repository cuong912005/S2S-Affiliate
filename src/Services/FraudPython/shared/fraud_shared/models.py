from datetime import datetime, timezone
from enum import Enum
from math import isfinite
from typing import Any
from uuid import UUID

from pydantic import BaseModel, Field, field_validator


class FraudDecision(str, Enum):
    valid = "Valid"
    suspicious = "Suspicious"


class FraudDecisionAction(str, Enum):
    allow = "Allow"
    review = "Review"
    block_recommended = "BlockRecommended"


class FraudModelStatus(str, Enum):
    candidate = "Candidate"
    shadow = "Shadow"
    canary = "Canary"
    active = "Active"
    retired = "Retired"
    rejected = "Rejected"


class FraudRuleStatus(str, Enum):
    draft = "Draft"
    testing = "Testing"
    active = "Active"
    disabled = "Disabled"
    archived = "Archived"


class FraudEvaluationRequest(BaseModel):
    object_type: str = Field(alias="objectType", min_length=1, max_length=20)
    object_id: UUID = Field(alias="objectId")
    campaign_id: UUID | None = Field(default=None, alias="campaignId")
    publisher_id: UUID | None = Field(default=None, alias="publisherId")
    ip_address: str | None = Field(default=None, alias="ipAddress", max_length=45)
    user_agent: str | None = Field(default=None, alias="userAgent", max_length=2048)
    order_amount: float | None = Field(default=None, alias="orderAmount", ge=0)
    occurred_at: datetime = Field(alias="occurredAt")
    metadata: dict[str, str] | None = None
    features: dict[str, str | int | float | bool | None] = Field(default_factory=dict)

    model_config = {"populate_by_name": True}

    @field_validator("occurred_at")
    @classmethod
    def normalize_event_time(cls, value: datetime) -> datetime:
        # Máy khách cũ gửi thời điểm UTC không kèm múi giờ. Tiếp tục diễn giải rõ ràng theo UTC.
        return value.replace(tzinfo=timezone.utc) if value.tzinfo is None else value.astimezone(timezone.utc)

    @field_validator("object_type")
    @classmethod
    def normalize_object_type(cls, value: str) -> str:
        normalized = value.strip().lower()
        if normalized not in {"click", "conversion"}:
            raise ValueError("objectType must be Click or Conversion")
        return normalized.title()

    @field_validator("ip_address", "user_agent", mode="before")
    @classmethod
    def normalize_optional_text(cls, value: object) -> object:
        return value.strip() or None if isinstance(value, str) else value

    @field_validator("order_amount")
    @classmethod
    # Loại NaN và vô hạn vì chúng làm phép so ngưỡng rủi ro cho kết quả không xác định.
    def require_finite_order_amount(cls, value: float | None) -> float | None:
        if value is not None and not isfinite(value):
            raise ValueError("orderAmount must be finite")
        return value

    @field_validator("metadata")
    @classmethod
    def limit_metadata(cls, value: dict[str, str] | None) -> dict[str, str] | None:
        if value is None:
            return None
        if len(value) > 50:
            raise ValueError("metadata must contain at most 50 entries")
        if any(len(key) > 100 or len(item) > 500 for key, item in value.items()):
            raise ValueError("metadata keys or values are too long")
        return value


class FraudEvaluationResponse(BaseModel):
    decision: FraudDecision
    risk_score: float = Field(alias="riskScore", ge=0, le=100)
    matched_rules: list[str] = Field(alias="matchedRules", max_length=100)
    reason: str | None = Field(default=None, max_length=1000)
    reason_codes: list[str] = Field(default_factory=list, alias="reasonCodes", max_length=100)
    rule_score: float | None = Field(default=None, alias="ruleScore", ge=0, le=100)
    model_score: float | None = Field(default=None, alias="modelScore", ge=0, le=100)
    ml_probability: float | None = Field(default=None, alias="mlProbability", ge=0, le=1)
    model_id: UUID | None = Field(default=None, alias="modelId")
    model_version: str | None = Field(default=None, alias="modelVersion")
    decision_action: FraudDecisionAction = Field(default=FraudDecisionAction.allow, alias="decisionAction")
    policy_version: int | None = Field(default=None, alias="policyVersion")
    scoring_mode: str | None = Field(default=None, alias="scoringMode")
    inference_ms: float | None = Field(default=None, alias="inferenceMs", ge=0)
    model_features: dict[str, Any] | None = Field(default=None, exclude=True)

    model_config = {"populate_by_name": True}


class FraudRuleSnapshot(BaseModel):
    rule_id: UUID = Field(alias="ruleId")
    name: str = Field(min_length=1, max_length=200)
    condition_expression: str = Field(alias="conditionExpression", min_length=1, max_length=4000)
    action: str = Field(min_length=1, max_length=100)
    risk_score: float = Field(alias="riskScore", ge=0, le=100)
    status: FraudRuleStatus
    priority: int = Field(ge=0)
    version: int = Field(default=1, ge=1)

    model_config = {"populate_by_name": True}


class IntegrationEvent(BaseModel):
    event_id: UUID | None = Field(default=None, alias="eventId")
    event_type: str | None = Field(default=None, alias="eventType")
    occurred_at: datetime | None = Field(default=None, alias="occurredAt")
    correlation_id: str | None = Field(default=None, alias="correlationId")
    schema_version: int = Field(default=1, alias="schemaVersion")

    model_config = {"populate_by_name": True, "extra": "allow"}


class ClickReceivedEvent(IntegrationEvent):
    click_id: UUID = Field(alias="clickId")
    tracking_link_id: UUID = Field(alias="trackingLinkId")
    campaign_id: UUID = Field(alias="campaignId")
    publisher_id: UUID = Field(alias="publisherId")
    ip_address: str | None = Field(default=None, alias="ipAddress")
    user_agent: str | None = Field(default=None, alias="userAgent")
    clicked_at: datetime = Field(alias="clickedAt")
    source: str | None = None
    sub_id: str | None = Field(default=None, alias="subId")


class ConversionCreatedEvent(IntegrationEvent):
    conversion_id: UUID = Field(alias="conversionId")
    click_id: UUID | None = Field(default=None, alias="clickId")
    campaign_id: UUID = Field(alias="campaignId")
    publisher_id: UUID | None = Field(default=None, alias="publisherId")
    order_id: str = Field(alias="orderId")
    order_amount: float = Field(alias="orderAmount")
    commission_amount: float = Field(alias="commissionAmount")
    converted_at: datetime = Field(alias="convertedAt")
    clicked_at: datetime | None = Field(default=None, alias="clickedAt")
    ip_address: str | None = Field(default=None, alias="ipAddress")
    user_agent: str | None = Field(default=None, alias="userAgent")
    currency: str | None = None
    source: str | None = None
    sub_id: str | None = Field(default=None, alias="subId")
    signature_valid: bool | None = Field(default=None, alias="signatureValid")


class FraudEvaluatedEvent(IntegrationEvent):
    evaluation_id: UUID = Field(alias="evaluationId")
    object_type: str = Field(alias="objectType")
    object_id: UUID = Field(alias="objectId")
    decision: FraudDecision
    risk_score: float = Field(alias="riskScore")
    matched_rules: list[str] = Field(alias="matchedRules")
    reason_codes: list[str] = Field(default_factory=list, alias="reasonCodes")
    rule_score: float | None = Field(default=None, alias="ruleScore")
    model_score: float | None = Field(default=None, alias="modelScore")
    rule_version: str | None = Field(default=None, alias="ruleVersion")
    model_version: str | None = Field(default=None, alias="modelVersion")
    feature_schema_version: str = Field(default="fraud_features_v2", alias="featureSchemaVersion")
    evaluated_at: datetime = Field(alias="evaluatedAt")
    decision_action: FraudDecisionAction = Field(default=FraudDecisionAction.allow, alias="decisionAction")
    policy_version: int | None = Field(default=None, alias="policyVersion")
    scoring_mode: str | None = Field(default=None, alias="scoringMode")
    ml_probability: float | None = Field(default=None, alias="mlProbability")

    model_config = {"populate_by_name": True}


JsonDict = dict[str, Any]


class FraudRuleWriteRequest(BaseModel):
    name: str = Field(min_length=1, max_length=200)
    condition_expression: str = Field(alias="conditionExpression", min_length=1, max_length=4000)
    action: str = Field(min_length=1, max_length=100)
    risk_score: float = Field(alias="riskScore", ge=0, le=100)
    priority: int = Field(ge=0)

    model_config = {"populate_by_name": True}


class FraudRulePublishRequest(BaseModel):
    expected_version: int = Field(alias="expectedVersion", ge=1)

    model_config = {"populate_by_name": True}


class FraudRuleRollbackRequest(BaseModel):
    target_version: int = Field(alias="targetVersion", ge=1)

    model_config = {"populate_by_name": True}


class FraudReviewCase(BaseModel):
    review_id: UUID = Field(alias="reviewId")
    evaluation_id: UUID = Field(alias="evaluationId")
    object_type: str = Field(alias="objectType")
    object_id: UUID = Field(alias="objectId")
    risk_score: float = Field(alias="riskScore")
    priority: str
    status: str
    assignee_id: UUID | None = Field(default=None, alias="assigneeId")
    due_at: datetime = Field(alias="dueAt")
    resolution: str | None = None
    note: str | None = None
    evidence: dict[str, Any] | None = None
    created_at: datetime = Field(alias="createdAt")
    updated_at: datetime | None = Field(default=None, alias="updatedAt")
    resolved_at: datetime | None = Field(default=None, alias="resolvedAt")

    model_config = {"populate_by_name": True}


class FraudReviewUpdateRequest(BaseModel):
    status: str = Field(pattern="^(Assigned|Escalated|Resolved)$")
    assignee_id: UUID | None = Field(default=None, alias="assigneeId")
    resolution: str | None = Field(default=None, pattern="^(Valid|Fraud|Inconclusive)$")
    note: str | None = Field(default=None, max_length=2000)
    evidence: dict[str, Any] | None = None

    model_config = {"populate_by_name": True}


class FraudReviewResolveRequest(BaseModel):
    resolution: str = Field(pattern="^(Valid|Fraud|Inconclusive)$")
    action: str = Field(default="RecordOnly", pattern="^(RecordOnly|Reopen)$")
    expected_updated_at: datetime = Field(alias="expectedUpdatedAt")
    expected_conversion_version: str | None = Field(default=None, alias="expectedConversionVersion", max_length=200)
    idempotency_key: str = Field(alias="idempotencyKey", min_length=1, max_length=100)
    note: str = Field(min_length=1, max_length=2000)
    model_config = {"populate_by_name": True}


class FraudAlert(BaseModel):
    alert_id: UUID = Field(alias="alertId")
    evaluation_id: UUID = Field(alias="evaluationId")
    severity: str
    status: str
    adapter: str
    payload: dict[str, Any]
    attempts: int
    created_at: datetime = Field(alias="createdAt")
    delivered_at: datetime | None = Field(default=None, alias="deliveredAt")
    acknowledged_at: datetime | None = Field(default=None, alias="acknowledgedAt")

    model_config = {"populate_by_name": True}


class FraudModelVersion(BaseModel):
    model_id: UUID = Field(alias="modelId")
    name: str
    object_type: str = Field(alias="objectType")
    version: str
    dataset_scope: str = Field(alias="datasetScope")
    status: FraudModelStatus
    artifact_uri: str = Field(alias="artifactUri")
    artifact_sha256: str = Field(alias="artifactSha256")
    feature_schema_version: str = Field(alias="featureSchemaVersion")
    dataset_manifest_sha256: str = Field(alias="datasetManifestSha256")
    dependency_lock_sha256: str = Field(alias="dependencyLockSha256")
    code_revision: str | None = Field(default=None, alias="codeRevision")
    positive_count: int = Field(alias="positiveCount", ge=0)
    negative_count: int = Field(alias="negativeCount", ge=0)
    metrics: dict[str, Any]
    thresholds: dict[str, Any]
    model_card: str = Field(alias="modelCard")
    created_at: datetime = Field(alias="createdAt")
    activated_at: datetime | None = Field(default=None, alias="activatedAt")

    model_config = {"populate_by_name": True}


class FraudModelRegisterRequest(BaseModel):
    name: str = Field(min_length=1, max_length=150)
    object_type: str = Field(alias="objectType", pattern="^Conversion$")
    version: str = Field(min_length=1, max_length=100)
    dataset_scope: str = Field(alias="datasetScope", pattern="^(poc-external|affiliate-domain)$")
    artifact_uri: str = Field(alias="artifactUri", min_length=1, max_length=1000)
    artifact_sha256: str = Field(alias="artifactSha256", pattern="^[a-f0-9]{64}$")
    feature_schema_version: str = Field(alias="featureSchemaVersion", min_length=1, max_length=100)
    dataset_manifest_sha256: str = Field(alias="datasetManifestSha256", pattern="^[a-f0-9]{64}$")
    dependency_lock_sha256: str = Field(alias="dependencyLockSha256", pattern="^[a-f0-9]{64}$")
    code_revision: str | None = Field(default=None, alias="codeRevision", max_length=100)
    trained_from: datetime | None = Field(default=None, alias="trainedFrom")
    trained_to: datetime | None = Field(default=None, alias="trainedTo")
    label_cutoff: datetime | None = Field(default=None, alias="labelCutoff")
    positive_count: int = Field(alias="positiveCount", ge=0)
    negative_count: int = Field(alias="negativeCount", ge=0)
    metrics: dict[str, Any]
    thresholds: dict[str, Any]
    model_card: str = Field(alias="modelCard", min_length=1)

    model_config = {"populate_by_name": True}


class FraudModelTransitionRequest(BaseModel):
    target_status: FraudModelStatus = Field(alias="targetStatus")

    model_config = {"populate_by_name": True}


class FraudKillSwitchRequest(BaseModel):
    enabled: bool


class FraudDecisionPolicy(BaseModel):
    policy_id: UUID = Field(alias="policyId")
    version: int
    status: str
    review_threshold: float = Field(alias="reviewThreshold", ge=0, le=1)
    block_threshold: float = Field(alias="blockThreshold", ge=0, le=1)
    canary_percentage: float = Field(alias="canaryPercentage", ge=0, le=100)
    auto_action_enabled: bool = Field(alias="autoActionEnabled")
    kill_switch_enabled: bool = Field(alias="killSwitchEnabled")
    max_auto_actions_per_hour: int = Field(alias="maxAutoActionsPerHour", ge=0)
    segment_thresholds: dict[str, Any] = Field(default_factory=dict, alias="segmentThresholds")
    created_at: datetime = Field(alias="createdAt")

    model_config = {"populate_by_name": True}


class FraudDecisionPolicyWriteRequest(BaseModel):
    review_threshold: float = Field(alias="reviewThreshold", ge=0, le=1)
    block_threshold: float = Field(alias="blockThreshold", ge=0, le=1)
    canary_percentage: float = Field(default=5, alias="canaryPercentage", ge=0, le=100)
    auto_action_enabled: bool = Field(default=False, alias="autoActionEnabled")
    kill_switch_enabled: bool = Field(default=True, alias="killSwitchEnabled")
    max_auto_actions_per_hour: int = Field(default=0, alias="maxAutoActionsPerHour", ge=0)
    segment_thresholds: dict[str, Any] = Field(default_factory=dict, alias="segmentThresholds")

    model_config = {"populate_by_name": True}

    @field_validator("block_threshold")
    @classmethod
    # Ngưỡng chặn không được thấp hơn ngưỡng review để các vùng quyết định không đảo nghĩa.
    def block_must_not_be_lower_than_review(cls, value: float, info: Any) -> float:
        review = info.data.get("review_threshold")
        if review is not None and value < review:
            raise ValueError("blockThreshold must be greater than or equal to reviewThreshold")
        return value
