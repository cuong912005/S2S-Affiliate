from collections.abc import Callable

from .llm_analyzer import LlmFraudAnalyzer
from .models import FraudDecision, FraudEvaluationRequest, FraudEvaluationResponse, FraudRuleSnapshot
from .rule_engine import RuleEngine, default_rules


class FraudEvaluator:
    def __init__(
        self,
        rule_engine: RuleEngine | None = None,
        llm_analyzer: LlmFraudAnalyzer | None = None,
        rule_provider: Callable[[], list[FraudRuleSnapshot]] | None = None,
    ) -> None:
        self._rule_engine = rule_engine or RuleEngine(default_rules())
        self._llm_analyzer = llm_analyzer or LlmFraudAnalyzer()
        self._rule_provider = rule_provider

    def evaluate(self, request: FraudEvaluationRequest) -> FraudEvaluationResponse:
        rule_engine = RuleEngine(self._rule_provider()) if self._rule_provider else self._rule_engine
        rule_result = rule_engine.evaluate(request)
        llm_result = self._llm_analyzer.analyze(request, rule_result)

        if llm_result is None:
            return rule_result

        return _merge_results(rule_result, llm_result)


def _merge_results(rule_result: FraudEvaluationResponse, llm_result: FraudEvaluationResponse) -> FraudEvaluationResponse:
    risk_score = max(rule_result.risk_score, llm_result.risk_score)
    decision = (
        FraudDecision.suspicious
        if rule_result.decision == FraudDecision.suspicious or llm_result.decision == FraudDecision.suspicious or risk_score >= 60
        else FraudDecision.valid
    )
    matched_rules = [*rule_result.matched_rules]

    for rule in llm_result.matched_rules:
        if rule not in matched_rules:
            matched_rules.append(rule)

    reason_parts = [part for part in [rule_result.reason, llm_result.reason] if part]
    return FraudEvaluationResponse(
        decision=decision,
        riskScore=risk_score,
        matchedRules=matched_rules,
        reason=" | ".join(reason_parts) if reason_parts else None,
    )
