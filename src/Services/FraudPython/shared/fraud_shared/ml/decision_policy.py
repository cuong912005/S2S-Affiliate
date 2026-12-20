'''Quyết định đánh giá gian lận dựa trên chính sách. Các chính sách được lưu trong Fraud DB.'''

import hashlib
import logging
from dataclasses import dataclass
from typing import Protocol

from ..models import FraudDecisionAction, FraudDecisionPolicy, FraudEvaluationRequest
from .model_loader import ModelScore

logger = logging.getLogger(__name__)


class PolicyProvider(Protocol):
    def load_active_policy(self) -> FraudDecisionPolicy: ...


@dataclass(frozen=True)
class PolicyDecision:
    action: FraudDecisionAction
    policy_version: int
    model_applied: bool
    reason_code: str


class DecisionPolicyEngine:
    def __init__(self, provider: PolicyProvider | None = None) -> None:
        self._provider = provider

    # Apply quyết định dựa trên policy
    # Shadow chỉ quan sát; canary và kill switch quyết định khi nào điểm model được tác động tới xử lý.
    def decide(self, request: FraudEvaluationRequest, rule_suspicious: bool, model: ModelScore | None) -> PolicyDecision:
        try:
            policy = self._provider.load_active_policy() if self._provider else default_policy()
        except Exception:
            logger.exception("Could not load fraud policy; using safe review-only defaults")
            policy = default_policy()
        # Luật đã yêu cầu kiểm duyệt thì giữ Review dù model dự đoán xác suất thấp.
        if rule_suspicious:
            return PolicyDecision(FraudDecisionAction.review, policy.version, False, "policy:hard-rule-review")
        if model is None or model.mode == "Shadow":
            return PolicyDecision(FraudDecisionAction.allow, policy.version, False, "policy:rule-only")
        if model.mode == "Canary" and not _in_canary(request, policy.canary_percentage):
            return PolicyDecision(FraudDecisionAction.allow, policy.version, False, "policy:outside-canary")
        if model.probability < policy.review_threshold:
            return PolicyDecision(FraudDecisionAction.allow, policy.version, True, "policy:model-allow")
        # Vượt ngưỡng chặn vẫn cần cờ cho phép đề xuất. Mặc định nhánh này trả Review.
        if model.probability >= policy.block_threshold:
            if policy.kill_switch_enabled or not policy.auto_action_enabled or policy.max_auto_actions_per_hour <= 0:
                return PolicyDecision(FraudDecisionAction.review, policy.version, True, "policy:block-suppressed")
            return PolicyDecision(FraudDecisionAction.block_recommended, policy.version, True, "policy:block-recommended")
        return PolicyDecision(FraudDecisionAction.review, policy.version, True, "policy:model-review")

# Khai báo Policy mặc định.
def default_policy() -> FraudDecisionPolicy:
    return FraudDecisionPolicy(
        policyId="00000000-0000-0000-0000-000000000001",
        version=1,
        status="Active",
        reviewThreshold=0.60,
        blockThreshold=0.95,
        canaryPercentage=5,
        autoActionEnabled=False,
        killSwitchEnabled=True,
        maxAutoActionsPerHour=0,
        segmentThresholds={},
        createdAt="2026-01-01T00:00:00Z",
    )


# Chia nhóm bằng hash ID để cùng đối tượng luôn ở cùng nhánh khi retry hoặc đổi replica.
def _in_canary(request: FraudEvaluationRequest, percentage: float) -> bool:
    bucket = int(hashlib.sha256(str(request.object_id).encode("ascii")).hexdigest()[:8], 16) % 10_000
    return bucket < int(percentage * 100)
