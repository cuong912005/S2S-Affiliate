import csv
import json
import sys
from datetime import datetime, timezone
from pathlib import Path

import numpy as np
import pytest

# Bộ kiểm thử phục vụ và huấn luyện không cần cài các phụ thuộc thử nghiệm tùy chọn.
pytest.importorskip("pandas")
pytest.importorskip("catboost")
pytest.importorskip("tabpfn")

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "src/Services/FraudPython/shared"))
sys.path.insert(0, str(ROOT / "src/Services/FraudPython/training"))

from fraud_training.dataset import TrainingSample, write_snapshot
from fraud_training.experiment_data import audited_samples, make_folds, validate_fold
from fraud_training.experiment_models import Estimator, features
from fraud_training.experiments import run_job, select_threshold
from fraud_training.import_digital_advertising import build_samples


def config():
    return {
        "seed": 17, "outer_folds": 3, "inner_folds": 2,
        "fitting_fraction": 0.6, "calibration_fraction": 0.2, "threshold_fraction": 0.2,
        "review_budget": 0.1, "review_recall_target": 0.8,
        "hgb_candidates": [{"max_iter": 5, "min_samples_leaf": 5, "max_leaf_nodes": 3}],
        "calibrated_models": ["hgb"], "threshold_policies": ["recall_target", "review_budget"],
        "latency_samples": 2, "permutation_repeats": 2,
    }


def samples():
    return [TrainingSample(f"sample-{index:04}", datetime(2026, 1, 1, tzinfo=timezone.utc), int(index % 5 == 0),
                           {"click_to_conversion_seconds": float(index % 7),
                            "channel": f"site:{index // 10}", "browser_family": f"browser:{index % 3}"})
            for index in range(600)]


@pytest.mark.parametrize("protocol", ["record", "unseen_site"])
def test_every_outer_prediction_is_out_of_sample_and_groups_are_disjoint(protocol):
    data = samples()
    event_groups = {sample.sample_id: f"event-{index // 2}" for index, sample in enumerate(data)}
    folds = make_folds(data, config(), protocol, event_groups)
    assert sorted(index for fold in folds for index in fold.test) == list(range(len(data)))
    for fold in folds:
        partitions = [fold.fitting, fold.calibration, fold.threshold, fold.test]
        assert set().union(*(set(part) for part in partitions)) == set(range(len(data)))
        for left in range(4):
            for right in range(left + 1, 4):
                assert not set(partitions[left]) & set(partitions[right])
                assert not {event_groups[data[index].sample_id] for index in partitions[left]} & {
                    event_groups[data[index].sample_id] for index in partitions[right]}
                if protocol == "unseen_site":
                    assert not {data[index].features["channel"] for index in partitions[left]} & {
                        data[index].features["channel"] for index in partitions[right]}


def test_fold_validator_detects_calibration_test_leakage():
    from dataclasses import replace
    data = samples()
    fold = make_folds(data, config(), "record")[0]
    leaking = replace(fold, calibration=np.concatenate([fold.calibration, fold.test[:1]]))
    with pytest.raises(ValueError, match="leakage"):
        validate_fold(leaking, np.array([sample.label for sample in data]), np.array([sample.sample_id for sample in data]), False)


def test_unseen_site_rejects_insufficient_groups():
    data = [TrainingSample(sample.sample_id, sample.event_time, sample.label,
                           {**sample.features, "channel": "one-site"}) for sample in samples()]
    with pytest.raises(ValueError, match="Too few sites"):
        make_folds(data, config(), "unseen_site")


def test_budget_threshold_handles_ties_without_exceeding_calibration_budget():
    labels = np.array([1, 0] * 10)
    probability = np.full(20, 0.9)
    threshold = select_threshold(labels, probability, "review_budget", config())
    assert threshold > 0.9
    assert int((probability >= threshold).sum()) == 0
    assert select_threshold(labels, probability, "recall_target", config()) == 0.9


def test_site_partitions_enforce_class_support():
    data = samples()
    settings = {**config(), "minimum_partition_positives": 5, "minimum_partition_negatives": 5, "minimum_test_samples": 30}
    for fold in make_folds(data, settings, "unseen_site"):
        for indices in (fold.fitting, fold.calibration, fold.threshold, fold.test):
            assert sum(data[index].label for index in indices) >= 5
            assert sum(not data[index].label for index in indices) >= 5
        assert len(fold.test) >= 30
    with pytest.raises(ValueError, match="support"):
        make_folds(data, {**settings, "minimum_partition_positives": 50}, "unseen_site")


def test_runtime_baseline_retains_every_serving_feature():
    from fraud_shared.ml.feature_schema import FEATURE_NAMES, CATEGORICAL_FEATURES
    runtime = {key: "Unknown" if key in CATEGORICAL_FEATURES else 0.0 for key in FEATURE_NAMES}
    runtime["missing_ip"] = 1.0
    sample = TrainingSample("runtime", datetime.now(timezone.utc), 0, runtime)
    assert features([sample], "runtime_schema") == [runtime]
    assert len(features([sample], "runtime_schema")[0]) == len(FEATURE_NAMES)


def test_engineering_handles_missing_duration_without_log_nan():
    sample = TrainingSample("missing", datetime.now(timezone.utc), 0,
                            {"click_to_conversion_seconds": -1, "channel": "new", "browser_family": "unknown"})
    result = features([sample], "engineered")[0]
    assert result["duration_missing"] == 1
    assert result["duration_log"] == 0


def test_ordinal_encoding_does_not_learn_test_categories():
    estimator = Estimator("tabpfn", {"device": "cpu", "n_estimators": 1, "n_jobs": 1}, 42, "full")
    fitting = [{"duration": 1.0, "browser": "known-browser", "site": "known-site"}]
    estimator._input(fitting, fit=True)
    unseen = estimator._input([{"duration": 2.0, "browser": "new-browser", "site": "new-site"}])
    assert unseen[0, 1:].tolist() == [-1, -1]
    assert estimator.encoder.categories_[1].tolist() == ["known-site"]


def test_outer_labels_cannot_change_tuning_scores_predictions_or_thresholds():
    data = samples()
    fold = make_folds(data, config(), "record")[0]
    original = run_job(data, fold, "hgb", "full", config())
    from dataclasses import replace
    test_indices = set(fold.test)
    changed = [replace(sample, label=1 - sample.label) if index in test_indices else sample
               for index, sample in enumerate(data)]
    repeated = run_job(changed, fold, "hgb", "full", config())
    assert repeated["bestParameters"] == original["bestParameters"]
    assert repeated["tuning"] == original["tuning"]
    for before, after in zip(original["predictions"], repeated["predictions"], strict=True):
        assert before["probability"] == after["probability"]
        assert before["recallTargetThreshold"] == after["recallTargetThreshold"]
        assert before["budgetThreshold"] == after["budgetThreshold"]


def test_source_audit_deduplicates_records_without_merging_impression_variants(tmp_path):
    source = tmp_path / "train.csv"
    fields = ["imprid_cr", "conversiontime_cr", "conversionDurationInMillis_cr", "siteId_cr", "browserId_cr", "ip_cr", "conversion_fraud"]
    rows = [{"imprid_cr": f"event-{index}", "conversiontime_cr": "1.62E+12",
             "conversionDurationInMillis_cr": "1000", "siteId_cr": str(index % 10),
             "browserId_cr": "1", "ip_cr": "masked", "conversion_fraud": str(index % 5 == 0)}
            for index in range(200)]
    rows.extend([dict(rows[0]), {**rows[0], "conversionDurationInMillis_cr": "2000"}])
    with source.open("w", encoding="utf-8", newline="") as handle:
        writer = csv.DictWriter(handle, fieldnames=fields)
        writer.writeheader()
        writer.writerows(rows)
    historical, manifest = build_samples(source)
    snapshot = tmp_path / "snapshot.jsonl"
    write_snapshot(snapshot, historical, manifest)
    cleaned, audit = audited_samples(source, snapshot)
    assert len(cleaned) == 201
    assert audit["duplicateEventsRemoved"] == 1
    assert len(set(audit["sourceGroups"].values())) == 200
    assert len({sample.sample_id for sample in cleaned}) == 201
    assert len(json.loads(snapshot.with_suffix(".manifest.json").read_text())["snapshotSha256"]) == 64


def test_artifact_verification_rejects_changed_export_before_reading_metrics(tmp_path):
    from fraud_training.experiment_verify import verify_run
    (tmp_path / "summary.csv").write_text("changed", encoding="utf-8")
    (tmp_path / "sha256sums.json").write_text(json.dumps({"summary.csv": "0" * 64}), encoding="utf-8")
    with pytest.raises(ValueError, match="checksum mismatch"):
        verify_run(tmp_path)
    assert not (tmp_path / "validation.json").exists()

