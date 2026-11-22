from collections import Counter
from threading import Lock


class FraudMetrics:
    def __init__(self) -> None:
        self._lock = Lock()
        self._events: Counter[tuple[str, str]] = Counter()
        self._rule_hits: Counter[str] = Counter()
        self._consumer_lag: dict[tuple[str, int], int] = {}
        self._duration_count = 0
        self._duration_sum = 0.0
        self._model_predictions: Counter[tuple[str, str, str]] = Counter()
        self._model_fallbacks: Counter[str] = Counter()
        self._model_duration_count = 0
        self._model_duration_sum_ms = 0.0

    def record_evaluation(self, source: str, decision: str, duration_seconds: float, rules: list[str]) -> None:
        with self._lock:
            self._events[(source, decision)] += 1
            self._duration_count += 1
            self._duration_sum += duration_seconds
            self._rule_hits.update(rules)

    def record_event(self, source: str, result: str) -> None:
        with self._lock:
            self._events[(source, result)] += 1

    def set_consumer_lag(self, topic: str, partition: int, lag: int) -> None:
        with self._lock:
            self._consumer_lag[(topic, partition)] = max(0, lag)

    def record_model(
        self,
        model_version: str | None,
        mode: str | None,
        action: str,
        inference_ms: float | None,
        fallback_reason: str | None = None,
    ) -> None:
        with self._lock:
            if model_version:
                self._model_predictions[(model_version, mode or "Unknown", action)] += 1
                if inference_ms is not None:
                    self._model_duration_count += 1
                    self._model_duration_sum_ms += inference_ms
            if fallback_reason:
                self._model_fallbacks[fallback_reason] += 1

    # Đọc metric dưới khóa để request scrape không thấy bộ đếm đang cập nhật một phần.
    def render(self) -> str:
        with self._lock:
            lines = [
                "# HELP fraud_events_total Fraud events and evaluations by source and result.",
                "# TYPE fraud_events_total counter",
            ]
            for (source, result), value in sorted(self._events.items()):
                lines.append(f'fraud_events_total{{source="{_escape(source)}",result="{_escape(result)}"}} {value}')
            lines.extend(
                [
                    "# HELP fraud_evaluation_duration_seconds Fraud evaluation duration.",
                    "# TYPE fraud_evaluation_duration_seconds summary",
                    f"fraud_evaluation_duration_seconds_count {self._duration_count}",
                    f"fraud_evaluation_duration_seconds_sum {self._duration_sum:.9f}",
                    "# HELP fraud_rule_hits_total Number of fraud rule matches.",
                    "# TYPE fraud_rule_hits_total counter",
                ]
            )
            for rule, value in sorted(self._rule_hits.items()):
                lines.append(f'fraud_rule_hits_total{{rule="{_escape(rule)}"}} {value}')
            lines.extend(
                [
                    "# HELP fraud_consumer_lag Kafka records behind the high watermark.",
                    "# TYPE fraud_consumer_lag gauge",
                ]
            )
            for (topic, partition), value in sorted(self._consumer_lag.items()):
                lines.append(f'fraud_consumer_lag{{topic="{_escape(topic)}",partition="{partition}"}} {value}')
            lines.extend(
                [
                    "# HELP fraud_model_predictions_total Model predictions by version, serving mode and policy action.",
                    "# TYPE fraud_model_predictions_total counter",
                ]
            )
            for (version, mode, action), value in sorted(self._model_predictions.items()):
                lines.append(
                    f'fraud_model_predictions_total{{version="{_escape(version)}",mode="{_escape(mode)}",action="{_escape(action)}"}} {value}'
                )
            lines.extend(
                [
                    "# HELP fraud_model_inference_milliseconds Model inference duration in milliseconds.",
                    "# TYPE fraud_model_inference_milliseconds summary",
                    f"fraud_model_inference_milliseconds_count {self._model_duration_count}",
                    f"fraud_model_inference_milliseconds_sum {self._model_duration_sum_ms:.9f}",
                    "# HELP fraud_model_fallback_total Rule-only fallbacks by reason.",
                    "# TYPE fraud_model_fallback_total counter",
                ]
            )
            for reason, value in sorted(self._model_fallbacks.items()):
                lines.append(f'fraud_model_fallback_total{{reason="{_escape(reason)}"}} {value}')
            return "\n".join(lines) + "\n"


metrics = FraudMetrics()


def _escape(value: str) -> str:
    return value.replace("\\", "\\\\").replace('"', '\\"').replace("\n", "\\n")
