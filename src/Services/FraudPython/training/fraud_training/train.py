import argparse
import hashlib
import json
import platform
import subprocess
import sys
from datetime import datetime, timezone
from pathlib import Path
from time import perf_counter
from typing import Any

import numpy as np
import yaml
from sklearn.calibration import CalibratedClassifierCV
from sklearn.dummy import DummyClassifier
from sklearn.ensemble import HistGradientBoostingClassifier
from sklearn.feature_extraction import DictVectorizer
from sklearn.inspection import permutation_importance
from sklearn.linear_model import LogisticRegression
from sklearn.metrics import (
    average_precision_score,
    brier_score_loss,
    confusion_matrix,
    f1_score,
    log_loss,
    precision_recall_curve,
    precision_score,
    recall_score,
    roc_auc_score,
)
from sklearn.pipeline import Pipeline

from fraud_shared.ml.feature_schema import FEATURE_SCHEMA_VERSION, schema_document

from .business_report import build_business_report, export_business_report
from .dataset import TrainingSample, load_snapshot, sha256_file
from .split import temporal_split


def _xy(samples: list[TrainingSample]) -> tuple[list[dict[str, float | str]], np.ndarray]:
    return [item.features for item in samples], np.asarray([item.label for item in samples], dtype=int)


def _pipeline(classifier: Any) -> Pipeline:
    return Pipeline([("vectorizer", DictVectorizer(sparse=False)), ("classifier", classifier)])


def _metrics(y_true: np.ndarray, probability: np.ndarray, threshold: float) -> dict[str, Any]:
    predicted = (probability >= threshold).astype(int)
    tn, fp, fn, tp = confusion_matrix(y_true, predicted, labels=[0, 1]).ravel()
    return {
        "averagePrecision": float(average_precision_score(y_true, probability)),
        "rocAuc": float(roc_auc_score(y_true, probability)),
        "brierScore": float(brier_score_loss(y_true, probability)),
        "logLoss": float(log_loss(y_true, probability, labels=[0, 1])),
        "precision": float(precision_score(y_true, predicted, zero_division=0)),
        "recall": float(recall_score(y_true, predicted, zero_division=0)),
        "f1": float(f1_score(y_true, predicted, zero_division=0)),
        "falsePositiveRate": float(fp / (fp + tn)) if fp + tn else 0.0,
        "falseNegativeRate": float(fn / (fn + tp)) if fn + tp else 0.0,
        "reviewRate": float(predicted.mean()),
        "confusionMatrix": {"tn": int(tn), "fp": int(fp), "fn": int(fn), "tp": int(tp)},
        "sampleCount": int(len(y_true)),
    }


def _select_threshold(y_true: np.ndarray, probability: np.ndarray, recall_target: float) -> float:
    precision, recall, thresholds = precision_recall_curve(y_true, probability)
    candidates = [
        (float(precision[index]), float(recall[index]), float(threshold))
        for index, threshold in enumerate(thresholds)
        if recall[index] >= recall_target
    ]
    if not candidates:
        return 0.5
    return max(candidates, key=lambda item: (item[0], item[2]))[2]


# Giữ estimator đã fit khi calibration để bước chỉnh xác suất không huấn luyện lại trên tập dành riêng.
def _calibrate_prefit(estimator: Pipeline, features: list[dict[str, float | str]], labels: np.ndarray) -> Any:
    try:
        from sklearn.frozen import FrozenEstimator

        calibrated = CalibratedClassifierCV(FrozenEstimator(estimator), method="sigmoid")
    except ImportError:
        calibrated = CalibratedClassifierCV(estimator, method="sigmoid", cv="prefit")
    calibrated.fit(features, labels)
    return calibrated


def _git_revision() -> str | None:
    try:
        return subprocess.check_output(["git", "rev-parse", "HEAD"], text=True, stderr=subprocess.DEVNULL).strip()
    except (OSError, subprocess.SubprocessError):
        head_path = Path(".git/HEAD")
        if not head_path.exists():
            return None
        head = head_path.read_text(encoding="utf-8").strip()
        if not head.startswith("ref: "):
            return head or None
        reference = head.removeprefix("ref: ")
        loose_ref = Path(".git") / reference
        if loose_ref.exists():
            return loose_ref.read_text(encoding="utf-8").strip() or None
        packed_refs = Path(".git/packed-refs")
        if packed_refs.exists():
            for line in packed_refs.read_text(encoding="utf-8").splitlines():
                if line and not line.startswith(("#", "^")) and line.endswith(f" {reference}"):
                    return line.split(" ", 1)[0]
        return None


# Chọn model, hiệu chỉnh xác suất và ngưỡng trên các phần riêng trước khi đánh giá tập test đã khóa.
def train(config_path: Path) -> Path:
    from .dataset import validate_training_snapshot
    config = yaml.safe_load(config_path.read_text(encoding="utf-8"))
    dataset_path = Path(config["dataset_path"])
    if config.get("feature_schema_version", FEATURE_SCHEMA_VERSION) != FEATURE_SCHEMA_VERSION:
        raise ValueError("Training config has an incompatible feature schema")
    manifest = validate_training_snapshot(dataset_path)
    samples = load_snapshot(dataset_path)
    # Chia theo thời gian và dành tập riêng cho chọn cấu hình, hiệu chỉnh, chọn ngưỡng và kiểm thử.
    splits = temporal_split(samples)
    x_train, y_train = _xy(splits.train)
    x_validation, y_validation = _xy(splits.validation)
    x_calibration, y_calibration = _xy(splits.calibration)
    x_threshold, y_threshold = _xy(splits.threshold)
    x_test, y_test = _xy(splits.test)
    seed = int(config["seed"])

    dummy = _pipeline(DummyClassifier(strategy="prior", random_state=seed)).fit(x_train, y_train)
    logistic = _pipeline(LogisticRegression(max_iter=500, class_weight="balanced", random_state=seed)).fit(x_train, y_train)
    validation_reports: list[tuple[float, dict[str, Any], Pipeline]] = []
    # Chọn tham số HistGradientBoosting bằng Average Precision trên tập validation.
    for candidate in config["hgb_candidates"]:
        estimator = _pipeline(HistGradientBoostingClassifier(**candidate, class_weight="balanced", early_stopping=False, random_state=seed))
        estimator.fit(x_train, y_train)
        probability = estimator.predict_proba(x_validation)[:, 1]
        validation_reports.append((float(average_precision_score(y_validation, probability)), candidate, estimator))
    validation_reports.sort(key=lambda item: item[0], reverse=True)
    best_parameters = validation_reports[0][1]

    x_refit = x_train + x_validation
    y_refit = np.concatenate([y_train, y_validation])
    best = _pipeline(HistGradientBoostingClassifier(**best_parameters, class_weight="balanced", early_stopping=False, random_state=seed))
    best.fit(x_refit, y_refit)
    # Sau khi fit lại, dùng tập calibration cho xác suất và tập threshold để chọn ngưỡng.
    calibrated = _calibrate_prefit(best, x_calibration, y_calibration)
    threshold_probability = calibrated.predict_proba(x_threshold)[:, 1]
    review_threshold = _select_threshold(y_threshold, threshold_probability, float(config["review_recall_target"]))

    latency: list[float] = []
    test_probability: list[float] = []
    for features in x_test:
        started = perf_counter()
        test_probability.append(float(calibrated.predict_proba([features])[0][1]))
        latency.append((perf_counter() - started) * 1000)
    probabilities = np.asarray(test_probability)
    locked_test = _metrics(y_test, probabilities, review_threshold)
    logistic_validation = _metrics(y_validation, logistic.predict_proba(x_validation)[:, 1], 0.5)
    hgb_validation = _metrics(y_validation, validation_reports[0][2].predict_proba(x_validation)[:, 1], 0.5)
    dummy_validation = _metrics(y_validation, dummy.predict_proba(x_validation)[:, 1], 0.5)
    rule_probability = np.asarray([1.0 if np.expm1(float(item["order_amount_log"])) > 3_000_000 else 0.0 for item in x_test])

    transformed = best.named_steps["vectorizer"].transform(x_validation[: min(2000, len(x_validation))])
    importance = permutation_importance(
        best.named_steps["classifier"], transformed, y_validation[: len(transformed)],
        n_repeats=2, random_state=seed, scoring="average_precision", n_jobs=1,
    )
    feature_names = best.named_steps["vectorizer"].get_feature_names_out()
    top_features = [
        {"feature": str(feature_names[index]), "importance": float(importance.importances_mean[index])}
        for index in np.argsort(importance.importances_mean)[::-1][:15]
    ]

    gate = config["quality_gate"]
    candidate_gate = (
        hgb_validation["averagePrecision"] >= logistic_validation["averagePrecision"]
        and hgb_validation["recall"] >= logistic_validation["recall"]
    )
    production_gate = (
        config["dataset_scope"] == "affiliate-domain"
        and locked_test["precision"] >= float(gate["precision"])
        and locked_test["recall"] >= float(gate["recall"])
        and locked_test["falsePositiveRate"] <= float(gate["false_positive_rate"])
        and sum(item.label for item in samples) >= 1000
    )
    drift_bins = np.linspace(0.0, 1.0, 11)
    drift_counts, _ = np.histogram(probabilities, bins=drift_bins)
    metrics = {
        "candidateGatePassed": bool(candidate_gate),
        "productionGatePassed": bool(production_gate),
        "validation": {"dummyPrior": dummy_validation, "logisticRegression": logistic_validation, "histGradientBoosting": hgb_validation},
        "lockedTest": locked_test,
        "ruleOnlyLockedTest": _metrics(y_test, rule_probability, 0.5),
        "dummyLockedTest": _metrics(y_test, dummy.predict_proba(x_test)[:, 1], 0.5),
        "inferenceLatencyMs": {
            "p50": float(np.percentile(latency, 50)),
            "p95": float(np.percentile(latency, 95)),
            "p99": float(np.percentile(latency, 99)),
        },
        "bestParameters": best_parameters,
        "topPermutationFeatures": top_features,
        "predictionReference": {
            "bins": [float(item) for item in drift_bins],
            "proportions": [float(item / len(probabilities)) for item in drift_counts],
            "sampleCount": int(len(probabilities)),
        },
    }
    thresholds = {"review": review_threshold, "block": 0.95, "blockEnabled": False}
    manifest_path = dataset_path.with_suffix(".manifest.json")
    run_id = f"{config['model_name']}-{config['model_version']}-{manifest['snapshotSha256'][:8]}"
    run_dir = Path(config["output_root"]) / run_id
    run_dir.mkdir(parents=True, exist_ok=True)
    before_probability = best.predict_proba(x_test)[:, 1]
    business_report = build_business_report(
        splits.test, before_probability, probabilities, review_threshold,
        context={
            "runId": run_id, "datasetScope": config["dataset_scope"],
            "datasetSnapshotSha256": manifest["snapshotSha256"],
            "splitStrategy": manifest.get("splitStrategy", "temporal order"),
            "pocCaveat": manifest.get("pocCaveat"),
        },
    )
    business_artifacts = export_business_report(
        run_dir / "business-report", business_report, splits.test, before_probability, probabilities,
    )
    metrics["businessEvaluation"] = business_report

    import sklearn
    import skops
    import skops.io as sio

    artifact_path = run_dir / "model.skops"
    sio.dump(calibrated, artifact_path)
    import matplotlib

    lock_text = f"python=={platform.python_version()}\nnumpy=={np.__version__}\nscikit-learn=={sklearn.__version__}\nskops=={skops.__version__}\nmatplotlib=={matplotlib.__version__}\n"
    (run_dir / "requirements.lock").write_text(lock_text, encoding="utf-8")
    (run_dir / "feature_schema.json").write_text(json.dumps(schema_document(), indent=2, sort_keys=True) + "\n", encoding="utf-8")
    (run_dir / "thresholds.json").write_text(json.dumps(thresholds, indent=2, sort_keys=True) + "\n", encoding="utf-8")
    (run_dir / "metrics.json").write_text(json.dumps(metrics, indent=2, sort_keys=True) + "\n", encoding="utf-8")
    (run_dir / "dataset_manifest.json").write_text(json.dumps(manifest, indent=2, sort_keys=True) + "\n", encoding="utf-8")
    model_card = _model_card(config, metrics, thresholds, manifest)
    (run_dir / "model_card.md").write_text(model_card, encoding="utf-8")
    immutable_artifacts = (
        "model.skops", "requirements.lock", "feature_schema.json", "thresholds.json",
        "metrics.json", "dataset_manifest.json", "model_card.md",
    )
    checksums = {name: sha256_file(run_dir / name) for name in immutable_artifacts}
    checksums.update({path.relative_to(run_dir).as_posix(): sha256_file(path) for path in business_artifacts})
    (run_dir / "sha256sums.json").write_text(json.dumps(checksums, indent=2, sort_keys=True) + "\n", encoding="utf-8")
    registration = {
        "name": config["model_name"], "objectType": "Conversion", "version": config["model_version"],
        "datasetScope": config["dataset_scope"], "artifactUri": artifact_path.resolve().as_uri(),
        "artifactSha256": checksums["model.skops"], "featureSchemaVersion": FEATURE_SCHEMA_VERSION,
        "datasetManifestSha256": sha256_file(run_dir / "dataset_manifest.json"),
        "dependencyLockSha256": checksums["requirements.lock"], "codeRevision": _git_revision(),
        "trainedFrom": manifest["eventTimeFrom"], "trainedTo": manifest["eventTimeTo"],
        "labelCutoff": manifest["eventTimeTo"], "positiveCount": manifest["positiveCount"],
        "negativeCount": manifest["negativeCount"], "metrics": metrics, "thresholds": thresholds,
        "modelCard": model_card,
    }
    (run_dir / "registration.json").write_text(json.dumps(registration, indent=2, sort_keys=True) + "\n", encoding="utf-8")
    (run_dir / "run.json").write_text(json.dumps({"runId": run_id, "config": config, "seed": seed, "createdAt": datetime.now(timezone.utc).isoformat()}, indent=2, sort_keys=True) + "\n", encoding="utf-8")
    return run_dir


def _model_card(config: dict[str, Any], metrics: dict[str, Any], thresholds: dict[str, Any], manifest: dict[str, Any]) -> str:
    locked = metrics["lockedTest"]
    return f"""# Model card: {config['model_name']} {config['model_version']}

- Algorithm: calibrated HistGradientBoostingClassifier
- Dataset scope: `{config['dataset_scope']}`
- Feature schema: `{FEATURE_SCHEMA_VERSION}`
- Training rows: {manifest['validRows']} ({manifest['positiveCount']} positive / {manifest['negativeCount']} negative)
- Temporal range: {manifest['eventTimeFrom']} to {manifest['eventTimeTo']}
- Point-in-time correct: {manifest.get('pointInTimeCorrect', False)}
- Split strategy: {manifest.get('splitStrategy', 'temporal order')}
- Review threshold: {thresholds['review']:.6f}
- Locked test AP: {locked['averagePrecision']:.6f}
- Locked test precision/recall/FPR: {locked['precision']:.6f} / {locked['recall']:.6f} / {locked['falsePositiveRate']:.6f}
- Candidate gate: {metrics['candidateGatePassed']}
- Production gate: {metrics['productionGatePassed']}

## Intended use

Conversion fraud risk ranking. `poc-external` artifacts may run in Shadow only and must never be activated.

## Limitations and safety

The external POC dataset is not affiliate-domain ground truth. Auto-block is disabled; promotion to Canary/Active is enforced by registry gates and requires an `affiliate-domain` model with sufficient confirmed labels.

Dataset caveat: {manifest.get('pocCaveat', 'None recorded.')}
"""


def main() -> None:
    parser = argparse.ArgumentParser(description="Train, calibrate, evaluate and package the fraud model")
    parser.add_argument("--config", type=Path, required=True)
    args = parser.parse_args()
    run_dir = train(args.config)
    print(f"Training run completed: {run_dir}")
    print((run_dir / "metrics.json").read_text(encoding="utf-8"))


if __name__ == "__main__":
    main()
