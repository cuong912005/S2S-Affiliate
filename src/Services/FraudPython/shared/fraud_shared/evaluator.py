'''Trả về quyết định đánh giá gian lận dựa trên luật, model và chính sách. Các luật và chính sách được lưu trong Fraud DB.'''

from collections.abc import Callable
import logging
from threading import Lock

from .llm_analyzer import LlmFraudAnalyzer
from .models import FraudDecision, FraudEvaluationRequest, FraudEvaluationResponse, FraudRuleSnapshot
from .ml.decision_policy import DecisionPolicyEngine
from .ml.model_loader import ModelScorer
from .rule_engine import RuleEngine, default_rules

logger = logging.getLogger(__name__)


class FraudEvaluator:
    def __init__(
        self,
        rule_engine: RuleEngine | None = None,
        llm_analyzer: LlmFraudAnalyzer | None = None,
        rule_provider: Callable[[], list[FraudRuleSnapshot]] | None = None,
        model_scorer: ModelScorer | None = None,
        policy_engine: DecisionPolicyEngine | None = None,
    ) -> None:
        self._rule_engine = rule_engine or RuleEngine(default_rules())
        self._llm_analyzer = llm_analyzer or LlmFraudAnalyzer()
        self._rule_provider = rule_provider
        self._rule_snapshot: list[FraudRuleSnapshot] | None = None
        self._model_scorer = model_scorer
        self._policy_engine = policy_engine or DecisionPolicyEngine()
        self._engine_lock = Lock()

    # Kết hợp rule, model và policy trước khi thêm LLM để quyết định vẫn theo chế độ triển khai đã chọn.
    def evaluate(self, request: FraudEvaluationRequest) -> FraudEvaluationResponse:
        rule_engine = self._get_rule_engine()
        rule_result = rule_engine.evaluate(request)
        model_result = None
        try:
            model_result = self._model_scorer.score(request) if self._model_scorer else None
        except Exception:
            logger.exception("Fraud model inference failed; falling back to rules")
        # Chính sách dựa vào kết quả luật và dự đoán để chọn hành động.
        policy = self._policy_engine.decide(
            request,
            rule_result.decision == FraudDecision.suspicious,
            model_result,
        )
        risk_score = rule_result.risk_score
        # Điểm tổng hợp dùng điểm lớn hơn khi policy cho phép model tác động.
        if model_result and policy.model_applied:
            risk_score = max(risk_score, model_result.score)
        # Review và BlockRecommended đều được lưu dưới kết quả Suspicious.
        decision = FraudDecision.suspicious if policy.action.value != "Allow" else FraudDecision.valid
        reason_codes = [*rule_result.reason_codes, policy.reason_code]
        if model_result:
            reason_codes.append(f"model:{model_result.model_version}:{model_result.mode.lower()}")
        combined = FraudEvaluationResponse(
            decision=decision,
            riskScore=risk_score,
            matchedRules=rule_result.matched_rules,
            reason=rule_result.reason,
            reasonCodes=reason_codes,
            ruleScore=rule_result.rule_score,
            modelScore=model_result.score if model_result else None,
            mlProbability=model_result.probability if model_result else None,
            modelId=model_result.model_id if model_result else None,
            modelVersion=model_result.model_version if model_result else None,
            decisionAction=policy.action,
            policyVersion=policy.policy_version,
            scoringMode=model_result.mode if model_result else None,
            inferenceMs=model_result.inference_ms if model_result else None,
            model_features=model_result.features if model_result else None,
        )
        # Đưa kết quả đã chấm vào LLM để bổ sung diễn giải và các nhãn chú thích.
        llm_result = self._llm_analyzer.analyze(request, combined)

        if llm_result is None:
            return combined

        return _merge_results(combined, llm_result)

    # Chỉ dựng lại engine khi snapshot rule đổi để các request dùng cùng phiên bản trong một lần đánh giá.
    def _get_rule_engine(self) -> RuleEngine:
        if self._rule_provider is None:
            return self._rule_engine

        rules = self._rule_provider()
        if rules is self._rule_snapshot:
            return self._rule_engine

        with self._engine_lock:
            if rules is not self._rule_snapshot:
                self._rule_engine = RuleEngine(rules)
                self._rule_snapshot = rules
        return self._rule_engine


def _merge_results(rule_result: FraudEvaluationResponse, llm_result: FraudEvaluationResponse) -> FraudEvaluationResponse:
    # Tham số rule_result tại đây là kết quả đã qua cả luật, model và chính sách.
    # Giữ điểm, quyết định và hành động đó khi hợp nhất phần giải thích.
    risk_score = rule_result.risk_score
    decision = rule_result.decision
    matched_rules = [*rule_result.matched_rules]

    for rule in llm_result.matched_rules:
        if rule not in matched_rules:
            matched_rules.append(rule)

    reason_parts = [part for part in [rule_result.reason, llm_result.reason] if part]
    reason_codes = [*rule_result.reason_codes]
    for code in llm_result.reason_codes:
        if code not in reason_codes:
            reason_codes.append(code)
    return FraudEvaluationResponse(
        decision=decision,
        riskScore=risk_score,
        matchedRules=matched_rules,
        reason=" | ".join(reason_parts) if reason_parts else None,
        reasonCodes=reason_codes,
        ruleScore=rule_result.rule_score if rule_result.rule_score is not None else rule_result.risk_score,
        modelScore=rule_result.model_score,
        mlProbability=rule_result.ml_probability,
        modelId=rule_result.model_id,
        modelVersion=rule_result.model_version,
        decisionAction=rule_result.decision_action,
        policyVersion=rule_result.policy_version,
        scoringMode=rule_result.scoring_mode,
        inferenceMs=rule_result.inference_ms,
        model_features=rule_result.model_features,
    )
