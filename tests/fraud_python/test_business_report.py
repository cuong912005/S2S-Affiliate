import csv
import json
import math
import sys
from datetime import datetime, timezone
from pathlib import Path

import numpy as np
import pytest

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "src/Services/FraudPython/shared"))
sys.path.insert(0, str(ROOT / "src/Services/FraudPython/training"))

from fraud_training.business_report import (
    build_business_report, export_business_report, probability_quality, review_budget_metrics,
)
from fraud_training.dataset import TrainingSample, sha256_file, write_snapshot
from fraud_training.evaluate import evaluate_business_report
from fraud_training.train import train


def _samples(labels: list[int], ids: list[str] | None = None) -> list[TrainingSample]:
    return [TrainingSample(ids[index] if ids else f"sample-{index:03}", datetime(2026, 1, 1, tzinfo=timezone.utc),
                           label, {"click_to_conversion_seconds": float(index), "channel": "site:1"})
            for index, label in enumerate(labels)]


def test_review_budgets_count_selected_fraud_and_round_up() -> None:
    samples = _samples([1, 0, 1] + [0] * 18)
    result = review_budget_metrics(samples, np.linspace(1, 0, 21))

    assert [row["k"] for row in result] == [2, 3, 5]
    assert [row["precision"] for row in result] == pytest.approx([0.5, 2 / 3, 0.4])
    assert [row["recall"] for row in result] == [0.5, 1, 1]
    assert result[0]["reviewRate"] == pytest.approx(2 / 21)


def test_ties_use_id_not_label_or_input_order() -> None:
    samples = _samples([1, 0, 1], ["c", "a", "b"])
    first = review_budget_metrics(samples, [0.5] * 3, [1 / 3])[0]
    reversed_result = review_budget_metrics(list(reversed(samples)), [0.5] * 3, [1 / 3])[0]

    assert first == reversed_result
    assert first["precision"] == 0  # Chọn "a" dù giá trị này nằm trong nhóm bình thường.
    assert first["tieCountAtCutoff"] == 3
    assert first["tieCrossesBoundary"] is True


def test_probability_quality_bin_edges_empty_bins_and_hand_calculated_scores() -> None:
    quality = probability_quality(_samples([0, 1, 1, 0]), [0, 0.2, 1, 0.8])

    assert [row["sampleCount"] for row in quality["bins"]] == [1, 1, 0, 0, 2]
    assert quality["bins"][2]["meanProbability"] is None
    assert quality["bins"][4]["observedFraudRate"] == 0.5
    assert quality["brierScore"] == pytest.approx(0.32)
    assert quality["logLoss"] == pytest.approx(-math.log(0.2) / 2)


def test_no_positive_labels_have_undefined_recall_and_finite_quality() -> None:
    samples = _samples([0, 0])
    assert review_budget_metrics(samples, [0.2, 0.1])[0]["recall"] is None
    assert math.isfinite(probability_quality(samples, [0.2, 0.1])["logLoss"])


@pytest.mark.parametrize("values", [[float("nan"), 0.5], [float("inf"), 0.5], [-0.1, 0.5], [1.1, 0.5], [0.1], [[0.1], [0.2]]])
def test_invalid_probabilities_are_rejected(values: list) -> None:
    with pytest.raises(ValueError, match="Probabilities"):
        review_budget_metrics(_samples([0, 1]), values)


def test_exports_reconcile_threshold_errors_topk_flags_and_checksums(tmp_path: Path) -> None:
    samples = _samples([0, 1, 0, 1])
    before = [0.1, 0.2, 0.9, 0.8]
    after = [0.1, 0.4, 0.5, 0.8]
    report = build_business_report(samples, before, after, 0.5)
    paths = export_business_report(tmp_path, report, samples, before, after)

    assert report["thresholdDecision"]["confusionMatrix"] == {"tn": 1, "fp": 1, "fn": 1, "tp": 1}
    with (tmp_path / "false_positives.csv").open(encoding="utf-8", newline="") as handle:
        false_positives = list(csv.DictReader(handle))
    with (tmp_path / "false_negatives.csv").open(encoding="utf-8", newline="") as handle:
        false_negatives = list(csv.DictReader(handle))
    assert [row["sampleId"] for row in false_positives] == ["sample-002"]
    assert [row["sampleId"] for row in false_negatives] == ["sample-001"]
    assert json.loads(false_negatives[0]["featuresJson"])["channel"] == "site:1"
    assert (tmp_path / "reliability_diagram.png").read_bytes().startswith(b"\x89PNG")
    assert "<svg" in (tmp_path / "reliability_diagram.svg").read_text(encoding="utf-8")
    checksums = json.loads((tmp_path / "sha256sums.json").read_text(encoding="utf-8"))
    assert len(paths) == len(checksums) + 1
    assert all(sha256_file(tmp_path / name) == expected for name, expected in checksums.items())
    with (tmp_path / "predictions.csv").open(encoding="utf-8", newline="") as handle:
        predictions = list(csv.DictReader(handle))
    assert sum(int(row["selectedTop10Percent"]) for row in predictions) == report["afterCalibration"]["reviewBudgets"][1]["k"]


def test_empty_error_exports_still_include_header(tmp_path: Path) -> None:
    samples = _samples([0, 1])
    values = [0.1, 0.9]
    report = build_business_report(samples, values, values, 0.5)
    export_business_report(tmp_path, report, samples, values, values)
    with (tmp_path / "false_negatives.csv").open(encoding="utf-8", newline="") as handle:
        reader = csv.DictReader(handle)
        assert "reviewThreshold" in reader.fieldnames
        assert list(reader) == []


def test_retrospective_report_cannot_write_into_model_package(tmp_path: Path) -> None:
    with pytest.raises(ValueError, match="immutable"):
        evaluate_business_report(tmp_path / "run", tmp_path / "run" / "report")


def test_retrospective_report_rejects_corrupt_model_before_loading(tmp_path: Path) -> None:
    run = tmp_path / "run"
    run.mkdir()
    (run / "model.skops").write_bytes(b"changed")
    (run / "sha256sums.json").write_text(json.dumps({"model.skops": "invalid"}), encoding="utf-8")
    with pytest.raises(ValueError, match="checksum.*model.skops"):
        evaluate_business_report(run, tmp_path / "report")


def test_training_packages_report_and_retrospective_replay_matches(tmp_path: Path, monkeypatch: pytest.MonkeyPatch) -> None:
    import yaml

    monkeypatch.chdir(tmp_path)
    samples = [TrainingSample(sample.sample_id, sample.event_time, sample.label,
                              {**sample.features, "order_amount_log": 0.0})
               for sample in _samples([index % 2 for index in range(200)])]
    snapshot = tmp_path / "snapshot.jsonl"
    write_snapshot(snapshot, samples, {
        "validRows": 200, "positiveCount": 100, "negativeCount": 100,
        "eventTimeFrom": samples[0].event_time.isoformat(), "eventTimeTo": samples[-1].event_time.isoformat(),
        "datasetScope": "poc-external", "splitStrategy": "test fixture order",
    })
    config = {
        "dataset_path": str(snapshot), "seed": 42, "review_recall_target": 0.8,
        "hgb_candidates": [{"max_iter": 5, "max_leaf_nodes": 3, "min_samples_leaf": 5}],
        "quality_gate": {"precision": 0.9, "recall": 0.8, "false_positive_rate": 0.02},
        "dataset_scope": "poc-external", "model_name": "report-test", "model_version": "test",
        "output_root": str(tmp_path / "runs"),
    }
    config_path = tmp_path / "config.yaml"
    config_path.write_text(yaml.safe_dump(config), encoding="utf-8")
    run = train(config_path)
    checksums = json.loads((run / "sha256sums.json").read_text(encoding="utf-8"))
    assert "business-report/reliability_diagram.svg" in checksums
    assert all(sha256_file(run / name) == expected for name, expected in checksums.items())
    metrics = json.loads((run / "metrics.json").read_text(encoding="utf-8"))
    original = metrics["businessEvaluation"]
    replayed = evaluate_business_report(run, tmp_path / "replayed", snapshot)
    assert replayed["thresholdDecision"] == original["thresholdDecision"]
    assert replayed["afterCalibration"] == original["afterCalibration"]
    assert replayed["beforeCalibration"] == original["beforeCalibration"]
    assert metrics["productionGatePassed"] is False
