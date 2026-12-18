import json
import re
from typing import Any

from .models import FraudDecision, FraudEvaluationRequest, FraudEvaluationResponse, FraudRuleSnapshot

_SAFE_KEY = re.compile(r"^[A-Za-z][A-Za-z0-9_]{0,99}$")
_MAX_DSL_DEPTH = 10
_MAX_DSL_NODES = 100


class RuleEngine:
    def __init__(self, rules: list[FraudRuleSnapshot] | None = None) -> None:
        source_rules = default_rules() if rules is None else rules
        self._rules = sorted(
            (rule for rule in source_rules if rule.status.value == "Active"),
            key=lambda rule: rule.priority,
        )

    def evaluate(self, request: FraudEvaluationRequest) -> FraudEvaluationResponse:
        matched: list[str] = []
        reason_codes: list[str] = []
        risk_score = 0.0

        # Mỗi luật Active khớp sẽ cộng điểm và để lại mã gồm ID luật và phiên bản.
        for rule in self._rules:
            if _matches(rule.condition_expression, request):
                matched.append(rule.name)
                reason_codes.append(f"rule:{rule.rule_id}:v{rule.version}")
                risk_score += rule.risk_score

        # Chặn điểm trong khoảng 0–100. Mốc 60 là tín hiệu bắt buộc kiểm duyệt ở bước chính sách.
        risk_score = max(0.0, min(risk_score, 100.0))
        decision = FraudDecision.suspicious if risk_score >= 60 else FraudDecision.valid
        return FraudEvaluationResponse(
            decision=decision,
            riskScore=risk_score,
            matchedRules=matched,
            reason=", ".join(matched) if matched else None,
            reasonCodes=reason_codes,
            ruleScore=risk_score,
        )


def _matches(condition: str, request: FraudEvaluationRequest) -> bool:
    stripped = condition.strip()
    if stripped.startswith("{"):
        try:
            expression = json.loads(stripped)
            return _evaluate_expression(expression, request, depth=0, counter=[0])
        except (json.JSONDecodeError, TypeError, ValueError, OverflowError):
            return False

    return _matches_legacy(stripped, request)


def _matches_legacy(condition: str, request: FraudEvaluationRequest) -> bool:
    normalized = condition.lower()
    object_type = request.object_type.strip().lower()

    # Hai luật thiếu ngữ cảnh mặc định dành cho Click. Conversion có các cờ đặc trưng riêng.
    if normalized == "missing_ip":
        return object_type == "click" and not request.ip_address
    if normalized == "missing_user_agent":
        return object_type == "click" and not request.user_agent
    if normalized.startswith("amount_gt:"):
        try:
            threshold = float(normalized.split(":", 1)[1])
        except ValueError:
            return False
        return object_type == "conversion" and request.order_amount is not None and request.order_amount > threshold
    if normalized.startswith("metadata_equals:"):
        parts = condition.split(":", 2)
        if len(parts) != 3:
            return False
        _, key, value = parts
        return (request.metadata or {}).get(key) == value
    return False


# Giới hạn độ sâu và số nút để rule cấu hình không chiếm tài nguyên vô hạn khi đánh giá.
def _evaluate_expression(expression: Any, request: FraudEvaluationRequest, *, depth: int, counter: list[int]) -> bool:
    counter[0] += 1
    if counter[0] > _MAX_DSL_NODES or depth > _MAX_DSL_DEPTH or not isinstance(expression, dict):
        raise ValueError("Fraud rule expression exceeds safety limits")

    if set(expression) == {"all"}:
        children = expression["all"]
        return isinstance(children, list) and bool(children) and all(
            _evaluate_expression(child, request, depth=depth + 1, counter=counter) for child in children
        )
    if set(expression) == {"any"}:
        children = expression["any"]
        return isinstance(children, list) and bool(children) and any(
            _evaluate_expression(child, request, depth=depth + 1, counter=counter) for child in children
        )
    if set(expression) == {"not"}:
        return not _evaluate_expression(expression["not"], request, depth=depth + 1, counter=counter)

    if not set(expression).issubset({"field", "op", "value", "denominator"}) or not {"field", "op"}.issubset(expression):
        raise ValueError("Unknown fraud rule expression")

    actual = _get_field(str(expression["field"]), request)
    operation = str(expression["op"]).lower()
    if operation == "missing":
        return actual is None or actual == ""
    if operation == "equals":
        return actual == expression.get("value")
    if operation == "in":
        expected = expression.get("value")
        return isinstance(expected, list) and actual in expected
    if operation in {"gt", "gte", "lt", "lte"}:
        left = _as_float(actual)
        right = _as_float(expression.get("value"))
        if left is None or right is None:
            return False
        return {"gt": left > right, "gte": left >= right, "lt": left < right, "lte": left <= right}[operation]
    if operation == "ratio_gt":
        denominator = _as_float(_get_field(str(expression.get("denominator", "")), request))
        numerator = _as_float(actual)
        threshold = _as_float(expression.get("value"))
        return bool(denominator and numerator is not None and threshold is not None and numerator / denominator > threshold)
    raise ValueError("Unsupported fraud rule operator")


# Chỉ đọc trường trong hợp đồng cho phép để DSL không truy cập thuộc tính tùy ý của request.
def _get_field(path: str, request: FraudEvaluationRequest) -> Any:
    direct = {
        "objectType": request.object_type,
        "object_type": request.object_type,
        "orderAmount": request.order_amount,
        "order_amount": request.order_amount,
        "ipAddress": request.ip_address,
        "ip_address": request.ip_address,
        "userAgent": request.user_agent,
        "user_agent": request.user_agent,
    }
    if path in direct:
        return direct[path]

    prefix, separator, key = path.partition(".")
    if not separator or not _SAFE_KEY.fullmatch(key):
        raise ValueError("Unsafe fraud rule field")
    if prefix == "metadata":
        return (request.metadata or {}).get(key)
    if prefix == "features":
        return request.features.get(key)
    raise ValueError("Unknown fraud rule field")


def _as_float(value: Any) -> float | None:
    try:
        return float(value) if value is not None else None
    except (TypeError, ValueError, OverflowError):
        return None


def default_rules() -> list[FraudRuleSnapshot]:
    return [
        FraudRuleSnapshot(ruleId="11111111-1111-1111-1111-111111111111", name="Missing IP", conditionExpression="missing_ip", action="flag", riskScore=30, status="Active", priority=10, version=1),
        FraudRuleSnapshot(ruleId="22222222-2222-2222-2222-222222222222", name="Missing User Agent", conditionExpression="missing_user_agent", action="flag", riskScore=30, status="Active", priority=20, version=1),
        FraudRuleSnapshot(ruleId="33333333-3333-3333-3333-333333333333", name="High Order Amount", conditionExpression="amount_gt:3000000", action="flag", riskScore=70, status="Active", priority=30, version=1),
    ]
