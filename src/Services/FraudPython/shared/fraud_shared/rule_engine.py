from .models import FraudDecision, FraudEvaluationRequest, FraudEvaluationResponse, FraudRuleSnapshot


class RuleEngine:
    def __init__(self, rules: list[FraudRuleSnapshot] | None = None) -> None:
        self._rules = sorted(rules or default_rules(), key=lambda rule: rule.priority)

    def evaluate(self, request: FraudEvaluationRequest) -> FraudEvaluationResponse:
        matched: list[str] = []
        risk_score = 0.0

        for rule in self._rules:
            if _matches(rule.condition_expression, request):
                matched.append(rule.name)
                risk_score += rule.risk_score

        risk_score = min(risk_score, 100.0)
        decision = FraudDecision.suspicious if risk_score >= 60 else FraudDecision.valid
        reason = ", ".join(matched) if matched else None
        return FraudEvaluationResponse(
            decision=decision,
            riskScore=risk_score,
            matchedRules=matched,
            reason=reason,
        )


def _matches(condition: str, request: FraudEvaluationRequest) -> bool:
    condition = condition.strip().lower()

    if condition == "missing_ip":
        return not request.ip_address

    if condition == "missing_user_agent":
        return not request.user_agent

    if condition.startswith("amount_gt:"):
        threshold = float(condition.split(":", 1)[1])
        return request.order_amount is not None and request.order_amount > threshold

    if condition.startswith("metadata_equals:"):
        _, key, value = condition.split(":", 2)
        return (request.metadata or {}).get(key) == value

    return False


def default_rules() -> list[FraudRuleSnapshot]:
    return [
        FraudRuleSnapshot(
            ruleId="11111111-1111-1111-1111-111111111111",
            name="Missing IP",
            conditionExpression="missing_ip",
            action="flag",
            riskScore=30,
            status="Active",
            priority=10,
        ),
        FraudRuleSnapshot(
            ruleId="22222222-2222-2222-2222-222222222222",
            name="Missing User Agent",
            conditionExpression="missing_user_agent",
            action="flag",
            riskScore=30,
            status="Active",
            priority=20,
        ),
        FraudRuleSnapshot(
            ruleId="33333333-3333-3333-3333-333333333333",
            name="High Order Amount",
            conditionExpression="amount_gt:50000000",
            action="flag",
            riskScore=60,
            status="Active",
            priority=30,
        ),
    ]
