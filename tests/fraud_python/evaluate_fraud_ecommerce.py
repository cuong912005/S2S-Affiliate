"""Clean and evaluate the public Fraud Ecommerce dataset with FraudEvaluator."""

import argparse
import csv
import hashlib
import json
import math
import os
import statistics
import sys
from collections import Counter
from dataclasses import dataclass
from datetime import datetime
from ipaddress import IPv4Address
from pathlib import Path
from typing import Any
from uuid import NAMESPACE_URL, uuid5


os.environ["LLM_ENABLED"] = "false"

REPOSITORY_ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(REPOSITORY_ROOT / "src/Services/FraudPython/shared"))

from fraud_shared.evaluator import FraudEvaluator
from fraud_shared.models import FraudEvaluationRequest


DEFAULT_INPUT = Path(__file__).with_name("data") / "external/fraud-ecommerce/Fraud_Data.csv"
DEFAULT_CLEANED_OUTPUT = Path(__file__).with_name("data") / "external/fraud-ecommerce/fraud_ecommerce_test_clean.csv"
DEFAULT_REPORT_OUTPUT = Path(__file__).with_name("data") / "fraud_ecommerce_evaluation_results.json"
REQUIRED_COLUMNS = {
    "user_id",
    "signup_time",
    "purchase_time",
    "purchase_value",
    "device_id",
    "source",
    "browser",
    "ip_address",
    "class",
}


@dataclass(frozen=True)
class CleanRow:
    sample_id: str
    occurred_at: datetime
    ip_address: str
    user_agent: str
    purchase_value: float
    label: int
    source: str
    browser: str
    device_id: str
    signup_to_purchase_seconds: int


def safe_divide(numerator: int, denominator: int) -> float:
    return numerator / denominator if denominator else 0.0


def sha256_file(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as handle:
        for chunk in iter(lambda: handle.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


def calculate_metrics(tp: int, fp: int, tn: int, fn: int) -> dict[str, float]:
    precision = safe_divide(tp, tp + fp)
    recall = safe_divide(tp, tp + fn)
    return {
        "precision": precision,
        "recall": recall,
        "f1": safe_divide(2 * precision * recall, precision + recall),
        "accuracy": safe_divide(tp + tn, tp + fp + tn + fn),
        "falsePositiveRate": safe_divide(fp, fp + tn),
    }


def parse_datetime(value: str) -> datetime:
    return datetime.strptime(value.strip(), "%Y-%m-%d %H:%M:%S")


def normalize_ip(value: str) -> str:
    numeric_ip = int(float(value.strip()))
    return str(IPv4Address(numeric_ip))


def load_and_clean(path: Path) -> tuple[list[CleanRow], dict[str, int]]:
    rows: list[CleanRow] = []
    stats = Counter(inputRows=0, droppedInvalidRows=0, removedDuplicateRows=0)
    seen_sample_ids: set[str] = set()

    with path.open(encoding="utf-8-sig", newline="") as handle:
        reader = csv.DictReader(handle)
        missing_columns = REQUIRED_COLUMNS.difference(reader.fieldnames or [])
        if missing_columns:
            raise ValueError(f"Dataset is missing columns: {sorted(missing_columns)}")

        for raw in reader:
            stats["inputRows"] += 1
            try:
                user_id = raw["user_id"].strip()
                signup_at = parse_datetime(raw["signup_time"])
                purchase_at = parse_datetime(raw["purchase_time"])
                purchase_value = float(raw["purchase_value"])
                label = int(raw["class"])
                browser = raw["browser"].strip()
                source = raw["source"].strip()
                device_id = raw["device_id"].strip()
                ip_address = normalize_ip(raw["ip_address"])

                if (
                    not user_id
                    or not browser
                    or not source
                    or not device_id
                    or label not in {0, 1}
                    or not math.isfinite(purchase_value)
                    or purchase_value < 0
                    or purchase_at < signup_at
                ):
                    raise ValueError("invalid value")
            except (KeyError, TypeError, ValueError, OverflowError):
                stats["droppedInvalidRows"] += 1
                continue

            sample_id = f"fraudecom-{user_id}"
            if sample_id in seen_sample_ids:
                stats["removedDuplicateRows"] += 1
                continue
            seen_sample_ids.add(sample_id)
            rows.append(
                CleanRow(
                    sample_id=sample_id,
                    occurred_at=purchase_at,
                    ip_address=ip_address,
                    user_agent=browser,
                    purchase_value=purchase_value,
                    label=label,
                    source=source,
                    browser=browser,
                    device_id=device_id,
                    signup_to_purchase_seconds=int((purchase_at - signup_at).total_seconds()),
                )
            )

    rows.sort(key=lambda item: (item.occurred_at, item.sample_id))
    stats["validRows"] = len(rows)
    return rows, dict(stats)


def select_temporal_test(rows: list[CleanRow], test_fraction: float) -> tuple[list[CleanRow], int]:
    if not 0 < test_fraction < 1:
        raise ValueError("test_fraction must be between 0 and 1")
    if not rows:
        raise ValueError("No valid rows remain after cleaning")

    split_index = max(1, min(len(rows) - 1, int(len(rows) * (1 - test_fraction))))
    return rows[split_index:], split_index


def write_cleaned_test(path: Path, rows: list[CleanRow], amount_scale: float) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    fieldnames = [
        "sample_id",
        "object_type",
        "ip_address",
        "user_agent",
        "order_amount",
        "occurred_at",
        "metadata",
        "label",
        "scenario",
    ]
    with path.open("w", encoding="utf-8", newline="") as handle:
        writer = csv.DictWriter(handle, fieldnames=fieldnames)
        writer.writeheader()
        for row in rows:
            writer.writerow(
                {
                    "sample_id": row.sample_id,
                    "object_type": "Conversion",
                    "ip_address": row.ip_address,
                    "user_agent": row.user_agent,
                    "order_amount": round(row.purchase_value * amount_scale, 4),
                    "occurred_at": row.occurred_at.isoformat(),
                    "metadata": json.dumps(
                        {
                            "source": row.source,
                            "browser": row.browser,
                            "deviceId": row.device_id,
                            "signupToPurchaseSeconds": str(row.signup_to_purchase_seconds),
                        },
                        separators=(",", ":"),
                    ),
                    "label": row.label,
                    "scenario": row.source,
                }
            )


def evaluate(rows: list[CleanRow], amount_scale: float) -> dict[str, Any]:
    evaluator = FraudEvaluator()
    confusion = Counter(tp=0, fp=0, tn=0, fn=0)
    source_stats: dict[str, Counter[str]] = {}

    for row in rows:
        request = FraudEvaluationRequest(
            objectType="Conversion",
            objectId=uuid5(NAMESPACE_URL, row.sample_id),
            ipAddress=row.ip_address,
            userAgent=row.user_agent,
            orderAmount=row.purchase_value * amount_scale,
            occurredAt=row.occurred_at,
            metadata={
                "source": row.source,
                "browser": row.browser,
                "deviceId": row.device_id,
                "signupToPurchaseSeconds": str(row.signup_to_purchase_seconds),
            },
        )
        predicted = int(evaluator.evaluate(request).decision.value == "Suspicious")
        bucket = "tp" if row.label == predicted == 1 else "tn" if row.label == predicted == 0 else "fp" if predicted else "fn"
        confusion[bucket] += 1
        source_stats.setdefault(row.source, Counter())[bucket] += 1

    counts = dict(confusion)
    return {
        "confusionMatrix": {key.upper(): value for key, value in counts.items()},
        "metrics": {key: round(value, 6) for key, value in calculate_metrics(**counts).items()},
        "breakdownBySource": {name: dict(stats) for name, stats in sorted(source_stats.items())},
    }


def summarize_amounts(rows: list[CleanRow], amount_scale: float) -> dict[str, Any]:
    threshold_in_source_units = 3_000_000 / amount_scale
    result: dict[str, Any] = {
        "serviceThreshold": 3_000_000,
        "thresholdInSourceUnits": round(threshold_in_source_units, 6),
        "byClass": {},
    }
    for label, name in ((0, "normal"), (1, "fraud")):
        values = sorted(row.purchase_value for row in rows if row.label == label)
        result["byClass"][name] = {
            "count": len(values),
            "min": min(values),
            "median": statistics.median(values),
            "p95": values[int(0.95 * (len(values) - 1))],
            "max": max(values),
            "aboveThreshold": sum(value > threshold_in_source_units for value in values),
        }
    return result


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--input", type=Path, default=DEFAULT_INPUT)
    parser.add_argument("--cleaned-output", type=Path, default=DEFAULT_CLEANED_OUTPUT)
    parser.add_argument("--report-output", type=Path, default=DEFAULT_REPORT_OUTPUT)
    parser.add_argument("--test-fraction", type=float, default=0.20)
    parser.add_argument("--use-all-rows", action="store_true")
    parser.add_argument(
        "--amount-scale",
        type=float,
        default=25_000.0,
        help="Explicit unit conversion applied before the service's 3,000,000 amount rule.",
    )
    args = parser.parse_args()
    if not math.isfinite(args.amount_scale) or args.amount_scale <= 0:
        raise ValueError("amount_scale must be a positive finite number")

    rows, cleaning = load_and_clean(args.input)
    if args.use_all_rows:
        test_rows, split_index = rows, 0
        split_name = "all cleaned rows"
    else:
        test_rows, split_index = select_temporal_test(rows, args.test_fraction)
        split_name = "latest rows by purchase_time"
    write_cleaned_test(args.cleaned_output, test_rows, args.amount_scale)
    evaluation = evaluate(test_rows, args.amount_scale)

    report = {
        "sourceDataset": "Fraud Ecommerce (Kaggle: vbinh002/fraud-ecommerce)",
        "sourceUrl": "https://www.kaggle.com/datasets/vbinh002/fraud-ecommerce",
        "sourceLicenseCaveat": "The source does not declare a license; do not redistribute the raw dataset.",
        "inputSha256": sha256_file(args.input),
        "evaluationMode": "FraudEvaluator default rules, LLM disabled",
        "split": split_name,
        "testFraction": round(len(test_rows) / len(rows), 6),
        "amountScale": args.amount_scale,
        "amountScaleCaveat": "Source currency is not documented; 25,000 is an explicit test assumption, not a learned value.",
        "browserMappingCaveat": "The source browser category is used as a non-empty user-agent proxy.",
        "cleaning": cleaning,
        "developmentRows": split_index,
        "testRows": len(test_rows),
        "testDateRange": {
            "from": test_rows[0].occurred_at.isoformat(),
            "to": test_rows[-1].occurred_at.isoformat(),
        },
        "testClassDistribution": {
            "normal": sum(row.label == 0 for row in test_rows),
            "fraud": sum(row.label == 1 for row in test_rows),
        },
        "amountSummary": summarize_amounts(test_rows, args.amount_scale),
        **evaluation,
    }
    args.report_output.parent.mkdir(parents=True, exist_ok=True)
    args.report_output.write_text(json.dumps(report, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")

    matrix = report["confusionMatrix"]
    metrics = report["metrics"]
    print(f"Cleaned {cleaning['validRows']}/{cleaning['inputRows']} rows; evaluation rows={len(test_rows)}")
    print(f"TP={matrix['TP']} FP={matrix['FP']} TN={matrix['TN']} FN={matrix['FN']}")
    print(f"Precision={metrics['precision']:.4f} Recall={metrics['recall']:.4f} F1={metrics['f1']:.4f} Accuracy={metrics['accuracy']:.4f}")
    print(f"Report: {args.report_output}")


if __name__ == "__main__":
    main()
