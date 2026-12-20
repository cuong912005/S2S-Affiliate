''' Thêm giải thích và nhãn chú thích từ LLM vào kết quả đánh giá gian lận. '''

import json
import os
from typing import Any

import httpx

from .fraud_tools import FraudToolRegistry, tool_definitions
from .models import FraudDecision, FraudEvaluationRequest, FraudEvaluationResponse


class LlmFraudAnalyzer:
    def __init__(
        self,
        api_key: str | None = None,
        base_url: str | None = None,
        model: str | None = None,
        timeout_seconds: float | None = None,
    ) -> None:
        self._api_key = api_key or os.getenv("LLM_API_KEY")
        self._base_url = (base_url or os.getenv("LLM_BASE_URL") or "https://api.openai.com/v1").rstrip("/")
        self._model = model or os.getenv("LLM_MODEL") or "gpt-4o-mini"
        self._timeout_seconds = timeout_seconds or float(os.getenv("LLM_TIMEOUT_SECONDS", "20"))
        self._enabled = os.getenv("LLM_ENABLED", "false").lower() in {"1", "true", "yes", "on"}
        self._strict_mode = os.getenv("LLM_STRICT_MODE", "false").lower() in {"1", "true", "yes", "on"}

    @property
    def is_enabled(self) -> bool:
        return self._enabled and bool(self._api_key)

    # Cho phép bỏ qua LLM khi tắt hoặc gặp lỗi theo chế độ cấu hình để luồng rule vẫn có kết quả.
    def analyze(
        self,
        request: FraudEvaluationRequest,
        rule_result: FraudEvaluationResponse,
    ) -> FraudEvaluationResponse | None:
        if not self.is_enabled:
            return None

        try:
            headers = {
                "Authorization": f"Bearer {self._api_key}",
                "Content-Type": "application/json",
            }
            payload = self._build_payload(request, rule_result)
            response = httpx.post(
                f"{self._base_url}/chat/completions",
                headers=headers,
                json=payload,
                timeout=self._timeout_seconds,
            )
            response.raise_for_status()
            message = response.json()["choices"][0]["message"]
            tool_calls = message.get("tool_calls") or []

            if tool_calls:
                # Công cụ chỉ đọc thông tin từ request và kết quả đã chấm để LLM giải thích.
                registry = FraudToolRegistry(request, rule_result)
                messages = [*payload["messages"], message]

                for tool_call in tool_calls:
                    function = tool_call.get("function") or {}
                    tool_result = registry.execute(str(function.get("name", "")))
                    messages.append(
                        {
                            "role": "tool",
                            "tool_call_id": tool_call.get("id"),
                            "content": json.dumps(tool_result, ensure_ascii=False),
                        }
                    )

                final_payload = {
                    "model": self._model,
                    "temperature": 0.1,
                    "response_format": {"type": "json_object"},
                    "messages": messages,
                }
                response = httpx.post(
                    f"{self._base_url}/chat/completions",
                    headers=headers,
                    json=final_payload,
                    timeout=self._timeout_seconds,
                )
                response.raise_for_status()
                message = response.json()["choices"][0]["message"]

            content = message["content"]
            return self._parse_response(content)
        except Exception:
            if self._strict_mode:
                raise

            return None

    def _build_payload(
        self,
        request: FraudEvaluationRequest,
        rule_result: FraudEvaluationResponse,
    ) -> dict[str, Any]:
        data = {
            "request": request.model_dump(by_alias=True, mode="json"),
            "ruleResult": rule_result.model_dump(by_alias=True, mode="json"),
        }
        return {
            "model": self._model,
            "temperature": 0.1,
            "response_format": {"type": "json_object"},
            "tools": tool_definitions(),
            "tool_choice": "auto",
            "messages": [
                {
                    "role": "system",
                    "content": (
                        "You are a fraud risk analyst for a server-to-server affiliate tracking system. "
                        "Use the provided tools when you need deterministic signals about IP, order amount, metadata, or rule engine result. "
                        "Return only JSON with fields: decision, riskScore, matchedRules, reason. "
                        "decision must be Valid or Suspicious. riskScore must be a number from 0 to 100. "
                        "matchedRules must be an array of short Vietnamese labels. reason must be a concise Vietnamese explanation."
                    ),
                },
                {
                    "role": "user",
                    "content": json.dumps(data, ensure_ascii=False),
                },
            ],
        }

    @staticmethod
    def _parse_response(content: str) -> FraudEvaluationResponse:
        parsed = json.loads(content)
        decision_text = str(parsed.get("decision", FraudDecision.valid.value))
        decision = FraudDecision.suspicious if decision_text.lower() == "suspicious" else FraudDecision.valid
        risk_score = float(parsed.get("riskScore", parsed.get("risk_score", 0)))
        risk_score = max(0.0, min(risk_score, 100.0))
        matched_rules = parsed.get("matchedRules", parsed.get("matched_rules", []))

        if not isinstance(matched_rules, list):
            matched_rules = [str(matched_rules)]

        reason = parsed.get("reason")
        return FraudEvaluationResponse(
            decision=decision,
            riskScore=risk_score,
            matchedRules=[str(rule) for rule in matched_rules],
            reason=str(reason) if reason else None,
        )
