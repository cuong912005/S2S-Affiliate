'''Các công cụ hỗ trợ LLM đánh giá gian lận.'''

from typing import Any

from .models import FraudEvaluationRequest, FraudEvaluationResponse


def tool_definitions() -> list[dict[str, Any]]:
    return [
        {
            "type": "function",
            "function": {
                "name": "check_ip_signal",
                "description": "Check whether the request IP address has basic fraud risk signals.",
                "parameters": {
                    "type": "object",
                    "properties": {},
                    "additionalProperties": False,
                },
            },
        },
        {
            "type": "function",
            "function": {
                "name": "check_order_amount_signal",
                "description": "Check whether the order amount is unusually high for affiliate conversion review.",
                "parameters": {
                    "type": "object",
                    "properties": {},
                    "additionalProperties": False,
                },
            },
        },
        {
            "type": "function",
            "function": {
                "name": "check_metadata_signal",
                "description": "Check metadata fields for suspicious demo signals.",
                "parameters": {
                    "type": "object",
                    "properties": {},
                    "additionalProperties": False,
                },
            },
        },
        {
            "type": "function",
            "function": {
                "name": "get_rule_engine_result",
                "description": "Get the deterministic rule engine result already calculated by the service.",
                "parameters": {
                    "type": "object",
                    "properties": {},
                    "additionalProperties": False,
                },
            },
        },
    ]


class FraudToolRegistry:
    def __init__(self, request: FraudEvaluationRequest, rule_result: FraudEvaluationResponse) -> None:
        self._request = request
        self._rule_result = rule_result

    # Chỉ cho gọi công cụ trong danh sách cố định để yêu cầu từ LLM không thực thi tên hàm tùy ý.
    def execute(self, name: str) -> dict[str, Any]:
        if name == "check_ip_signal":
            return self._check_ip_signal()

        if name == "check_order_amount_signal":
            return self._check_order_amount_signal()

        if name == "check_metadata_signal":
            return self._check_metadata_signal()

        if name == "get_rule_engine_result":
            return self._rule_result.model_dump(by_alias=True, mode="json")

        return {"risk": "unknown", "score": 0, "reason": f"Unknown tool: {name}"}

    def _check_ip_signal(self) -> dict[str, Any]:
        ip_address = (self._request.ip_address or "").strip()

        if not ip_address:
            return {"risk": "medium", "score": 30, "reason": "Thiếu địa chỉ IP."}

        if ip_address.startswith(("127.", "10.", "192.168.")):
            return {
                "risk": "low",
                "score": 5,
                "reason": "IP thuộc dải private/local, phù hợp dữ liệu demo.",
            }

        return {"risk": "low", "score": 0, "reason": "Chưa phát hiện tín hiệu bất thường từ IP."}

    def _check_order_amount_signal(self) -> dict[str, Any]:
        amount = self._request.order_amount

        if amount is None:
            return {"risk": "low", "score": 0, "reason": "Không có giá trị đơn hàng để kiểm tra."}

        if amount >= 50_000_000:
            return {"risk": "high", "score": 70, "reason": "Giá trị đơn hàng vượt ngưỡng rất cao."}

        if amount >= 3_000_000:
            return {"risk": "medium", "score": 35, "reason": "Giá trị đơn hàng cao, nên kiểm tra thêm."}

        return {"risk": "low", "score": 0, "reason": "Giá trị đơn hàng nằm trong ngưỡng bình thường."}

    def _check_metadata_signal(self) -> dict[str, Any]:
        metadata = self._request.metadata or {}
        signals: list[str] = []
        score = 0

        if metadata.get("channel", "").lower() in {"unknown", "spam"}:
            signals.append("Kênh chuyển đổi không đáng tin cậy.")
            score += 40

        if metadata.get("customerType", "").lower() == "returning" and self._request.order_amount and self._request.order_amount >= 3_000_000:
            signals.append("Khách quay lại có đơn giá trị cao, cần kiểm tra hành vi trước đó.")
            score += 20

        if not signals:
            signals.append("Metadata chưa có dấu hiệu bất thường.")

        return {
            "risk": "medium" if score >= 40 else "low",
            "score": min(score, 100),
            "reason": " ".join(signals),
        }
