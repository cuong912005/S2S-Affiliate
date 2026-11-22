import argparse
import json
from importlib.metadata import version
from pathlib import Path

import numpy as np

from .business_report import build_business_report, export_business_report
from .dataset import load_snapshot, sha256_file
from .split import temporal_split


# Đánh giá model đã đóng gói và ghi báo cáo ra ngoài run gốc để không sửa bằng chứng huấn luyện.
def evaluate_business_report(run_dir: Path, output: Path, dataset_path: Path | None = None) -> dict:
    """Evaluate a packaged prefit sigmoid HGB without refitting or changing it."""
    if output.resolve().is_relative_to(run_dir.resolve()):
        raise ValueError("Write the retrospective report outside the immutable model run directory")
    checksums = json.loads((run_dir / "sha256sums.json").read_text(encoding="utf-8"))
    for name in ("model.skops", "metrics.json", "thresholds.json", "dataset_manifest.json", "requirements.lock"):
        if name not in checksums or sha256_file(run_dir / name) != checksums[name]:
            raise ValueError(f"Artifact checksum verification failed: {name}")
    locked_versions = dict(
        line.split("==", 1) for line in (run_dir / "requirements.lock").read_text(encoding="utf-8").splitlines()
        if "==" in line
    )
    for package in ("numpy", "scikit-learn", "skops"):
        if package not in locked_versions or version(package) != locked_versions[package]:
            raise ValueError(f"Use the packaged dependency version for {package}: {locked_versions.get(package)}")
    manifest = json.loads((run_dir / "dataset_manifest.json").read_text(encoding="utf-8"))
    # Historic manifests may have been created on Windows and are replayed in Linux.
    dataset_path = dataset_path or Path(manifest["snapshotPath"].replace("\\", "/"))
    if sha256_file(dataset_path) != manifest["snapshotSha256"]:
        raise ValueError("Evaluation dataset checksum does not match the training snapshot")
    samples = temporal_split(load_snapshot(dataset_path)).test

    import skops.io as sio

    model_path = run_dir / "model.skops"
    unknown = sio.get_untrusted_types(file=model_path)
    if any(not name.startswith(("sklearn.", "numpy.", "fraud_shared.")) for name in unknown):
        raise ValueError("Model artifact contains unsupported untrusted types")
    calibrated = sio.load(model_path, trusted=unknown)
    classifiers = getattr(calibrated, "calibrated_classifiers_", [])
    if len(classifiers) != 1 or getattr(calibrated, "method", None) != "sigmoid":
        raise ValueError("This comparison requires one prefit sigmoid-calibrated classifier")
    base = classifiers[0].estimator
    features = [sample.features for sample in samples]
    before = base.predict_proba(features)[:, 1]
    after = calibrated.predict_proba(features)[:, 1]
    threshold = json.loads((run_dir / "thresholds.json").read_text(encoding="utf-8"))["review"]
    report = build_business_report(samples, before, after, threshold, context={
        "runId": run_dir.name, "modelSha256": checksums["model.skops"],
        "datasetSnapshotSha256": manifest["snapshotSha256"], "datasetScope": manifest.get("datasetScope", "unknown"),
        "splitStrategy": manifest.get("splitStrategy", "temporal order"), "pocCaveat": manifest.get("pocCaveat"),
        "evaluationMode": "retrospective; existing model and existing test, no retraining or tuning",
    })
    historical = json.loads((run_dir / "metrics.json").read_text(encoding="utf-8"))["lockedTest"]
    quality = report["afterCalibration"]["probabilityQuality"]
    if historical["sampleCount"] != len(samples) or historical["confusionMatrix"] != report["thresholdDecision"]["confusionMatrix"]:
        raise ValueError("Replayed predictions do not reproduce the historical locked test")
    for metric in ("brierScore", "logLoss"):
        if not np.isclose(quality[metric], historical[metric], rtol=1e-9, atol=1e-12):
            raise ValueError(f"Replayed predictions do not reproduce historical {metric}")
    export_business_report(output, report, samples, before, after)
    return report


def main() -> None:
    parser = argparse.ArgumentParser(description="Print and validate a locked-test fraud training report")
    parser.add_argument("--run-id", required=True)
    parser.add_argument("--runs-root", type=Path, default=Path("artifacts/fraud-training/runs"))
    parser.add_argument("--locked-test", action="store_true")
    parser.add_argument("--business-report", action="store_true", help="Export top-k, calibration plots and FP/FN without retraining")
    parser.add_argument("--output-dir", type=Path, help="Report directory outside the immutable model run")
    parser.add_argument("--dataset", type=Path, help="Optional snapshot path; its checksum must match the run")
    args = parser.parse_args()
    run_dir = args.runs_root / args.run_id
    if args.business_report:
        output = args.output_dir or Path("artifacts/fraud-training/business-reports") / args.run_id
        evaluate_business_report(run_dir, output, args.dataset)
        print(f"Business report exported: {output}")
        print((output / "report.md").read_text(encoding="utf-8"))
        return
    if args.output_dir is not None or args.dataset is not None:
        parser.error("--output-dir and --dataset require --business-report")
    metrics = json.loads((run_dir / "metrics.json").read_text(encoding="utf-8"))
    report = metrics["lockedTest"] if args.locked_test else metrics
    print(json.dumps(report, indent=2, sort_keys=True))


if __name__ == "__main__":
    main()
