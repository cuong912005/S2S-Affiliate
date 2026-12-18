"""Tính chỉ số xếp hạng theo số hồ sơ được xem và đo chất lượng xác suất."""

import csv
import json
import math
from pathlib import Path
from typing import Any, Sequence

import numpy as np
from sklearn.metrics import brier_score_loss, log_loss

from .dataset import TrainingSample, sha256_file

DEFAULT_BUDGETS = (0.05, 0.10, 0.20)


def _inputs(samples: Sequence[TrainingSample], probability: Sequence[float]) -> tuple[np.ndarray, np.ndarray]:
    labels = np.asarray([sample.label for sample in samples])
    values = np.asarray(probability, dtype=float)
    if not samples or len({sample.sample_id for sample in samples}) != len(samples):
        raise ValueError("Evaluation requires nonempty samples with unique IDs")
    if not np.isin(labels, [0, 1]).all():
        raise ValueError("Evaluation labels must be binary")
    if values.shape != labels.shape or not np.isfinite(values).all() or ((values < 0) | (values > 1)).any():
        raise ValueError("Probabilities must be aligned, finite and within [0, 1]")
    return labels, values


def _ranking(samples: Sequence[TrainingSample], probability: np.ndarray) -> list[int]:
    # Xếp điểm giảm dần. Nếu bằng điểm, xếp theo mã mẫu tăng dần.
    return sorted(range(len(samples)), key=lambda index: (-probability[index], samples[index].sample_id))


def _decision_metrics(labels: np.ndarray, selected: np.ndarray) -> dict[str, Any]:
    # TP là mẫu gian lận được chọn xem, FN là mẫu gian lận ngoài danh sách.
    tp = int(((labels == 1) & selected).sum())
    fp = int(((labels == 0) & selected).sum())
    fn = int(((labels == 1) & ~selected).sum())
    tn = int(((labels == 0) & ~selected).sum())
    return {
        "precision": tp / (tp + fp) if tp + fp else None,
        "recall": tp / (tp + fn) if tp + fn else None,
        "falsePositiveRate": fp / (fp + tn) if fp + tn else None,
        "reviewCount": int(selected.sum()),
        "reviewRate": float(selected.mean()),
        "confusionMatrix": {"tn": tn, "fp": fp, "fn": fn, "tp": tp},
    }


# Chọn top-k theo ngân sách review để đo khả năng phát hiện trong giới hạn nhân lực thực tế.
def review_budget_metrics(
    samples: Sequence[TrainingSample], probability: Sequence[float], budgets: Sequence[float] = DEFAULT_BUDGETS,
) -> list[dict[str, Any]]:
    labels, values = _inputs(samples, probability)
    ordered = _ranking(samples, values)
    result = []
    for budget in budgets:
        if not math.isfinite(budget) or not 0 < budget <= 1:
            raise ValueError("Review budgets must be within (0, 1]")
        # Làm tròn số hồ sơ cần xem lên. Ví dụ 10% của 191 mẫu thành 20.
        k = math.ceil(budget * len(samples))
        selected = np.zeros(len(samples), dtype=bool)
        selected[ordered[:k]] = True
        cutoff = float(values[ordered[k - 1]])
        result.append({
            "budgetFraction": float(budget), "k": k, **_decision_metrics(labels, selected),
            "cutoffScore": cutoff, "tieCountAtCutoff": int((values == cutoff).sum()),
            "tieCrossesBoundary": bool(k < len(samples) and values[ordered[k]] == cutoff),
        })
    return result


# Tách chất lượng xác suất khỏi ngưỡng quyết định để đánh giá được mức tin cậy của điểm model.
def probability_quality(
    samples: Sequence[TrainingSample], probability: Sequence[float], n_bins: int = 5,
) -> dict[str, Any]:
    labels, values = _inputs(samples, probability)
    if not isinstance(n_bins, int) or isinstance(n_bins, bool) or n_bins < 1:
        raise ValueError("Reliability diagram requires a positive integer bin count")
    membership = np.minimum((values * n_bins).astype(int), n_bins - 1)
    bins = []
    for index in range(n_bins):
        mask = membership == index
        count = int(mask.sum())
        bins.append({
            "bin": index, "lower": index / n_bins, "upper": (index + 1) / n_bins,
            "sampleCount": count, "fraudCount": int(labels[mask].sum()),
            "meanProbability": float(values[mask].mean()) if count else None,
            "observedFraudRate": float(labels[mask].mean()) if count else None,
        })
    return {
        "brierScore": float(brier_score_loss(labels, values)),
        "logLoss": float(log_loss(labels, values, labels=[0, 1])),
        "binStrategy": "equal-width; [lower, upper), final bin includes 1",
        "bins": bins,
    }


def build_business_report(
    samples: Sequence[TrainingSample], before: Sequence[float], after: Sequence[float], review_threshold: float,
    *, context: dict[str, Any] | None = None,
) -> dict[str, Any]:
    labels, calibrated = _inputs(samples, after)
    _inputs(samples, before)
    if not math.isfinite(review_threshold) or not 0 <= review_threshold <= 1:
        raise ValueError("Review threshold must be within [0, 1]")
    return {
        "schemaVersion": 1, "context": context or {},
        "sampleCount": len(samples), "positiveCount": int(labels.sum()),
        "negativeCount": int((labels == 0).sum()),
        "rankingPolicy": "descending probability, ascending sample ID; k = ceil(budget * N)",
        "beforeCalibration": {
            "reviewBudgets": review_budget_metrics(samples, before),
            "probabilityQuality": probability_quality(samples, before),
        },
        "afterCalibration": {
            "reviewBudgets": review_budget_metrics(samples, after),
            "probabilityQuality": probability_quality(samples, after),
        },
        "thresholdDecision": {
            "reviewThreshold": float(review_threshold), "comparison": "probability >= threshold",
            **_decision_metrics(labels, calibrated >= review_threshold),
        },
        "limitations": [
            "Offline ranking evaluation against existing dataset labels; no human or LLM review was performed.",
            "Top-k budgets do not guarantee the same review rate at a fixed threshold on future traffic.",
            "Lower Brier score or log loss alone does not prove better calibration; inspect bin support and the reliability diagram.",
            "FP/FN exports use the calibrated review threshold, not a top-k decision.",
            "The report does not retune the model, calibrator or threshold using test labels.",
        ],
    }


def _csv(path: Path, rows: list[dict[str, Any]], fields: list[str]) -> None:
    with path.open("w", encoding="utf-8", newline="") as handle:
        writer = csv.DictWriter(handle, fieldnames=fields)
        writer.writeheader()
        writer.writerows(rows)


def _prediction_rows(
    samples: Sequence[TrainingSample], before: Sequence[float], after: Sequence[float], threshold: float,
) -> list[dict[str, Any]]:
    _, raw = _inputs(samples, before)
    _, calibrated = _inputs(samples, after)
    before_ranks = {index: rank for rank, index in enumerate(_ranking(samples, raw), start=1)}
    after_ranks = {index: rank for rank, index in enumerate(_ranking(samples, calibrated), start=1)}
    rows = []
    for index, sample in enumerate(samples):
        predicted = int(calibrated[index] >= threshold)
        outcome = ("TP" if predicted else "FN") if sample.label else ("FP" if predicted else "TN")
        rows.append({
            "sampleId": sample.sample_id, "eventTime": sample.event_time.isoformat(), "label": sample.label,
            "probabilityBefore": float(raw[index]), "probabilityAfter": float(calibrated[index]),
            "rankBefore": before_ranks[index], "rankAfter": after_ranks[index],
            "selectedTop5Percent": int(after_ranks[index] <= math.ceil(0.05 * len(samples))),
            "selectedTop10Percent": int(after_ranks[index] <= math.ceil(0.10 * len(samples))),
            "selectedTop20Percent": int(after_ranks[index] <= math.ceil(0.20 * len(samples))),
            "reviewThreshold": threshold, "predictedReview": predicted, "outcome": outcome,
            "thresholdMargin": float(calibrated[index] - threshold),
            "channel": sample.features.get("channel", ""),
            "browserFamily": sample.features.get("browser_family", ""),
            "clickToConversionSeconds": sample.features.get("click_to_conversion_seconds", ""),
            "featuresJson": json.dumps(sample.features, sort_keys=True, allow_nan=False),
        })
    return rows


def _markdown(report: dict[str, Any]) -> str:
    context = report["context"]
    lines = [
        "# Fraud PoC: review budget and calibration", "",
        f"Run: `{context.get('runId', 'training')}`. Evaluation: {report['sampleCount']} samples, "
        f"{report['positiveCount']} fraud, {report['negativeCount']} normal.", "",
        f"Split: {context.get('splitStrategy', 'see dataset manifest')}.", "",
        "## Review budgets", "",
        "| Model probabilities | Budget | Reviewed (actual rate) | TP | FP | Precision | Recall |",
        "|---|---:|---:|---:|---:|---:|---:|",
    ]
    for name in ("beforeCalibration", "afterCalibration"):
        for row in report[name]["reviewBudgets"]:
            cm = row["confusionMatrix"]
            recall = f"{row['recall']:.2%}" if row["recall"] is not None else "undefined"
            lines.append(f"| {name} | {row['budgetFraction']:.0%} | {row['k']} ({row['reviewRate']:.2%}) "
                         f"| {cm['tp']} | {cm['fp']} | {row['precision']:.2%} | {recall} |")
    lines += ["", report["rankingPolicy"], "", "## Probability quality", "",
              "| Probabilities | Brier score | Log loss |", "|---|---:|---:|"]
    for name in ("beforeCalibration", "afterCalibration"):
        quality = report[name]["probabilityQuality"]
        lines.append(f"| {name} | {quality['brierScore']:.6f} | {quality['logLoss']:.6f} |")
    decision = report["thresholdDecision"]
    cm = decision["confusionMatrix"]
    lines += ["", "![Reliability diagram and bin support](reliability_diagram.png)", "",
              "## Errors at the existing calibrated threshold", "",
              f"Threshold: {decision['reviewThreshold']:.6f}; TN={cm['tn']}, FP={cm['fp']}, "
              f"FN={cm['fn']}, TP={cm['tp']}.", "",
              "`false_positives.csv` and `false_negatives.csv` contain IDs, probabilities, ranks, "
              "the decision threshold and input features. `predictions.csv` includes all samples.", "",
              "## Interpretation limits", ""]
    lines += [f"- {item}" for item in report["limitations"]]
    tied_budgets = [f"{row['budgetFraction']:.0%} ({row['tieCountAtCutoff']} equal scores)"
                   for row in report["afterCalibration"]["reviewBudgets"] if row["tieCrossesBoundary"]]
    if tied_budgets:
        lines.append("- Score ties cross the top-k boundary at " + ", ".join(tied_budgets)
                     + "; reported metrics use the declared sample-ID tie-break.")
    if context.get("pocCaveat"):
        lines.append(f"- Source caveat: {context['pocCaveat']}")
    return "\n".join(lines) + "\n"


def _plot_reliability(output: Path, report: dict[str, Any]) -> list[Path]:
    import matplotlib

    matplotlib.use("Agg")
    import matplotlib.pyplot as plt

    figure, (curve, support) = plt.subplots(2, 1, figsize=(7, 8), sharex=True, height_ratios=[3, 1])
    curve.plot([0, 1], [0, 1], "--", color="gray", label="Perfect calibration")
    for offset, name, label, color in (
        (-0.04, "beforeCalibration", "Before calibration", "#d97706"),
        (0.04, "afterCalibration", "After sigmoid calibration", "#2563eb"),
    ):
        bins = report[name]["probabilityQuality"]["bins"]
        # Dùng NaN để biểu thị khoảng trống ở các nhóm rỗng, tránh tạo dữ liệu quan sát giả.
        curve.plot([row["meanProbability"] if row["sampleCount"] else np.nan for row in bins],
                   [row["observedFraudRate"] if row["sampleCount"] else np.nan for row in bins],
                   "o-", color=color, label=label)
        support.bar([(row["lower"] + row["upper"]) / 2 + offset for row in bins],
                    [row["sampleCount"] for row in bins], width=0.075, color=color, label=label)
    curve.set(xlim=(0, 1), ylim=(0, 1), ylabel="Observed fraud fraction",
              title=f"Locked test reliability ({report['sampleCount']} samples; 5 equal-width bins)")
    curve.legend(loc="upper left")
    curve.grid(alpha=0.2)
    support.set(xlabel="Predicted fraud probability", ylabel="Bin count")
    figure.tight_layout()
    paths = [output / "reliability_diagram.png", output / "reliability_diagram.svg"]
    for path in paths:
        figure.savefig(path, dpi=180)
    plt.close(figure)
    return paths


def export_business_report(
    output: Path, report: dict[str, Any], samples: Sequence[TrainingSample],
    before: Sequence[float], after: Sequence[float],
) -> list[Path]:
    output.mkdir(parents=True, exist_ok=True)
    rows = _prediction_rows(samples, before, after, report["thresholdDecision"]["reviewThreshold"])
    fields = list(rows[0])
    paths = []
    for filename, records in (
        ("predictions.csv", rows),
        ("false_positives.csv", [row for row in rows if row["outcome"] == "FP"]),
        ("false_negatives.csv", [row for row in rows if row["outcome"] == "FN"]),
    ):
        path = output / filename
        _csv(path, records, fields)
        paths.append(path)
    budgets, bins = [], []
    for name in ("beforeCalibration", "afterCalibration"):
        for row in report[name]["reviewBudgets"]:
            flat = {key: value for key, value in row.items() if key != "confusionMatrix"}
            budgets.append({"probabilities": name, **flat, **row["confusionMatrix"]})
        bins.extend({"probabilities": name, **row} for row in report[name]["probabilityQuality"]["bins"])
    for filename, records in (("review_budget.csv", budgets), ("calibration_bins.csv", bins)):
        path = output / filename
        _csv(path, records, list(records[0]))
        paths.append(path)
    report_path = output / "business_report.json"
    report_path.write_text(json.dumps(report, indent=2, sort_keys=True, allow_nan=False) + "\n", encoding="utf-8")
    markdown = output / "report.md"
    markdown.write_text(_markdown(report), encoding="utf-8")
    paths.extend([report_path, markdown, *_plot_reliability(output, report)])
    checksum_path = output / "sha256sums.json"
    checksum_path.write_text(json.dumps({path.name: sha256_file(path) for path in paths}, indent=2, sort_keys=True) + "\n",
                             encoding="utf-8")
    return [*paths, checksum_path]
