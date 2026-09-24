"""Evaluate the real FraudEvaluator against a labelled CSV benchmark."""

import argparse
import csv
import json
import os
import sys
from collections.abc import Callable
from collections import Counter
from pathlib import Path
from time import sleep
from typing import Any
from uuid import NAMESPACE_URL, uuid5

import httpx


# This benchmark is the deterministic rule-only baseline, independent of the
# caller's shell environment. A separate labelled run is required for an LLM.
os.environ.setdefault("LLM_ENABLED", "false")

REPOSITORY_ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(REPOSITORY_ROOT / "src/Services/FraudPython/shared"))

from fraud_shared.evaluator import FraudEvaluator
from fraud_shared.models import FraudEvaluationRequest


DEFAULT_DATASET = Path(__file__).with_name("data") / "fraud_transactions.csv"
DEFAULT_OUTPUT = Path(__file__).with_name("data") / "fraud_evaluation_results.json"
DEFAULT_LLM_OUTPUT = Path(__file__).with_name("data") / "fraud_evaluation_results_gemini.json"


def safe_divide(numerator: int, denominator: int) -> float:
    return numerator / denominator if denominator else 0.0


def calculate_metrics(tp: int, fp: int, tn: int, fn: int) -> dict[str, float]:
    precision = safe_divide(tp, tp + fp)
    recall = safe_divide(tp, tp + fn)
    return {
        "precision": precision,
        "recall": recall,
        "f1": safe_divide(2 * precision * recall, precision + recall),
        "accuracy": safe_divide(tp + tn, tp + fp + tn + fn),
    }


def evaluate_dataset(
    dataset_path: Path,
    *,
    progress: Callable[[int, int], None] | None = None,
    request_delay_seconds: float = 0,
    max_retries: int = 0,
    retry_delay_seconds: float = 15,
) -> dict[str, Any]:
    evaluator = FraudEvaluator()
    confusion = Counter({"tp": 0, "fp": 0, "tn": 0, "fn": 0})
    scenario_stats: dict[str, Counter[str]] = {}
    predictions: list[dict[str, Any]] = []

    with dataset_path.open(encoding="utf-8", newline="") as handle:
        rows = list(csv.DictReader(handle))

    if not rows:
        raise ValueError("Dataset must contain at least one sample")

    sample_ids = [row["sample_id"] for row in rows]
    if len(sample_ids) != len(set(sample_ids)):
        raise ValueError("sample_id values must be unique")

    for index, row in enumerate(rows):
        label = int(row["label"])
        if label not in {0, 1}:
            raise ValueError(f"Invalid label for {row['sample_id']}: {label}")

        metadata = json.loads(row["metadata"] or "{}")
        request = FraudEvaluationRequest(
            objectType=row["object_type"],
            objectId=uuid5(NAMESPACE_URL, row["sample_id"]),
            ipAddress=row["ip_address"] or None,
            userAgent=row["user_agent"] or None,
            orderAmount=float(row["order_amount"]) if row["order_amount"] else None,
            occurredAt=f"2026-01-{index % 28 + 1:02d}T10:00:00Z",
            metadata=metadata,
        )
        for attempt in range(max_retries + 1):
            try:
                result = evaluator.evaluate(request)
                break
            except httpx.HTTPStatusError as error:
                retryable = error.response.status_code in {429, 500, 502, 503, 504}
                if not retryable or attempt == max_retries:
                    raise

                retry_after = error.response.headers.get("Retry-After")
                delay = retry_delay_seconds * (2**attempt)
                if retry_after:
                    try:
                        delay = max(delay, float(retry_after))
                    except ValueError:
                        pass
                delay = min(delay, 60)
                print(
                    f"LLM HTTP {error.response.status_code}; retrying sample {index + 1} "
                    f"in {delay:.1f}s (attempt {attempt + 1}/{max_retries})",
                    flush=True,
                )
                sleep(delay)
        predicted = int(result.decision.value == "Suspicious")
        bucket = "tp" if label == predicted == 1 else "tn" if label == predicted == 0 else "fp" if predicted else "fn"
        confusion[bucket] += 1
        scenario_stats.setdefault(row["scenario"], Counter())[bucket] += 1
        predictions.append(
            {
                "sampleId": row["sample_id"],
                "label": label,
                "prediction": predicted,
                "decision": result.decision.value,
                "riskScore": result.risk_score,
                "matchedRules": result.matched_rules,
            }
        )
        if progress:
            progress(index + 1, len(rows))
        if request_delay_seconds > 0 and index + 1 < len(rows):
            sleep(request_delay_seconds)

    counts = dict(confusion)
    metrics = calculate_metrics(**counts)
    try:
        dataset_name = dataset_path.resolve().relative_to(REPOSITORY_ROOT).as_posix()
    except ValueError:
        dataset_name = str(dataset_path)

    return {
        "dataset": dataset_name,
        "evaluationMode": (
            f"FraudEvaluator with LLM enabled ({os.getenv('LLM_MODEL', 'unspecified model')}, strict mode)"
            if os.getenv("LLM_ENABLED", "false").lower() in {"1", "true", "yes", "on"}
            else "FraudEvaluator with LLM disabled (default rule baseline)"
        ),
        "positiveClass": "fraud / Suspicious",
        "sampleCount": len(rows),
        "classDistribution": {
            "normal": sum(int(row["label"]) == 0 for row in rows),
            "fraud": sum(int(row["label"]) == 1 for row in rows),
        },
        "confusionMatrix": {key.upper(): value for key, value in counts.items()},
        "metrics": {key: round(value, 4) for key, value in metrics.items()},
        "scenarioBreakdown": {name: dict(stats) for name, stats in scenario_stats.items()},
        "predictions": predictions,
    }


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dataset", type=Path, default=DEFAULT_DATASET)
    parser.add_argument("--output", type=Path)
    parser.add_argument("--llm", action="store_true", help="Enable the configured live LLM and fail instead of falling back.")
    parser.add_argument("--request-delay-seconds", type=float, default=0)
    parser.add_argument("--max-retries", type=int, default=8)
    parser.add_argument("--retry-delay-seconds", type=float, default=15)
    args = parser.parse_args()

    if args.request_delay_seconds < 0 or args.max_retries < 0 or args.retry_delay_seconds <= 0:
        parser.error("delay values must be non-negative and retry delay must be positive")
    if args.llm:
        if not os.getenv("LLM_API_KEY"):
            parser.error("--llm requires LLM_API_KEY")
        os.environ["LLM_ENABLED"] = "true"
        os.environ["LLM_STRICT_MODE"] = "true"
    else:
        os.environ["LLM_ENABLED"] = "false"

    output = args.output or (DEFAULT_LLM_OUTPUT if args.llm else DEFAULT_OUTPUT)
    report = evaluate_dataset(
        args.dataset,
        progress=lambda completed, total: print(f"Progress: {completed}/{total}", flush=True)
        if completed % 5 == 0 or completed == total
        else None,
        request_delay_seconds=args.request_delay_seconds,
        max_retries=args.max_retries if args.llm else 0,
        retry_delay_seconds=args.retry_delay_seconds,
    )
    output.parent.mkdir(parents=True, exist_ok=True)
    output.write_text(json.dumps(report, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")

    matrix = report["confusionMatrix"]
    metrics = report["metrics"]
    print(f"Samples: {report['sampleCount']} (fraud={report['classDistribution']['fraud']}, normal={report['classDistribution']['normal']})")
    print(f"TP={matrix['TP']} FP={matrix['FP']} TN={matrix['TN']} FN={matrix['FN']}")
    print(f"Precision={metrics['precision']:.4f} Recall={metrics['recall']:.4f} F1={metrics['f1']:.4f} Accuracy={metrics['accuracy']:.4f}")
    print(f"Detailed report: {output}")


if __name__ == "__main__":
    main()
