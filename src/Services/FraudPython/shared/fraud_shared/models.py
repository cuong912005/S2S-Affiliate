from datetime import datetime
from enum import Enum
from typing import Any
from uuid import UUID

from pydantic import BaseModel, Field


class FraudDecision(str, Enum):
    valid = "Valid"
    suspicious = "Suspicious"


class FraudRuleStatus(str, Enum):
    draft = "Draft"
    testing = "Testing"
    active = "Active"
    disabled = "Disabled"
    archived = "Archived"


class FraudEvaluationRequest(BaseModel):
    object_type: str = Field(alias="objectType")
    object_id: UUID = Field(alias="objectId")
    campaign_id: UUID | None = Field(default=None, alias="campaignId")
    publisher_id: UUID | None = Field(default=None, alias="publisherId")
    ip_address: str | None = Field(default=None, alias="ipAddress")
    user_agent: str | None = Field(default=None, alias="userAgent")
    order_amount: float | None = Field(default=None, alias="orderAmount")
    occurred_at: datetime = Field(alias="occurredAt")
    metadata: dict[str, str] | None = None

    model_config = {"populate_by_name": True}


class FraudEvaluationResponse(BaseModel):
    decision: FraudDecision
    risk_score: float = Field(alias="riskScore")
    matched_rules: list[str] = Field(alias="matchedRules")
    reason: str | None = None

    model_config = {"populate_by_name": True}


class FraudRuleSnapshot(BaseModel):
    rule_id: UUID = Field(alias="ruleId")
    name: str
    condition_expression: str = Field(alias="conditionExpression")
    action: str
    risk_score: float = Field(alias="riskScore")
    status: FraudRuleStatus
    priority: int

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


class ConversionCreatedEvent(IntegrationEvent):
    conversion_id: UUID = Field(alias="conversionId")
    click_id: UUID | None = Field(default=None, alias="clickId")
    campaign_id: UUID = Field(alias="campaignId")
    publisher_id: UUID | None = Field(default=None, alias="publisherId")
    order_id: str = Field(alias="orderId")
    order_amount: float = Field(alias="orderAmount")
    commission_amount: float = Field(alias="commissionAmount")
    converted_at: datetime = Field(alias="convertedAt")


class FraudEvaluatedEvent(IntegrationEvent):
    object_type: str = Field(alias="objectType")
    object_id: UUID = Field(alias="objectId")
    decision: FraudDecision
    risk_score: float = Field(alias="riskScore")
    matched_rules: list[str] = Field(alias="matchedRules")

    model_config = {"populate_by_name": True}


JsonDict = dict[str, Any]
