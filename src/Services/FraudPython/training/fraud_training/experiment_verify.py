"""Check exported results against partitions, predictions and artifact checksums."""

import argparse
import csv
import importlib.metadata
import json
import math
from collections import defaultdict
from pathlib import Path

import numpy as np
from sklearn.metrics import average_precision_score

from .dataset import sha256_file


# Đối chiếu dự đoán, phân vùng và checksum để số liệu xuất có thể truy ngược về đúng mẫu thử.
def verify_run(output: Path) -> dict:
    checksums = json.loads((output / "sha256sums.json").read_text(encoding="utf-8"))
    for name, expected in checksums.items():
        path = (output / name).resolve()
        if not path.is_relative_to(output.resolve()) or sha256_file(path) != expected:
            raise ValueError(f"Artifact checksum mismatch: {name}")
    protocol = json.loads((output / "protocol.json").read_text(encoding="utf-8"))
    settings = protocol["config"]
    for name, expected in protocol["packages"].items():
        if importlib.metadata.version(name) != expected:
            raise ValueError(f"Verification environment differs: {name}")
    for name, expected in protocol["code"].items():
        if sha256_file(Path(__file__).with_name(name)) != expected:
            raise ValueError(f"Benchmark source has changed since the run: {name}")
    manifest = json.loads((output / "dataset_manifest.json").read_text(encoding="utf-8"))
    if sha256_file(Path(settings["source_path"])) != manifest["sourceSha256"]:
        raise ValueError("Source checksum mismatch")
    if sha256_file(Path(settings["snapshot_path"])) != manifest["historicalSnapshotSha256"]:
        raise ValueError("Historical snapshot changed")
    metrics = json.loads((output / "metrics.json").read_text(encoding="utf-8"))
    if metrics["failures"] or json.loads((output / "failures.json").read_text()):
        raise ValueError("Run contains failed jobs")
    jobs = json.loads((output / "jobs.json").read_text())
    for job in jobs:
        name = f"{job['protocol']}-{job['fold']}-{job['model']}-{job['featureSet']}"
        checkpoint = output / "checkpoints" / f"{name}.json"
        if not checkpoint.exists() or sha256_file(checkpoint) != checkpoint.with_suffix(".sha256").read_text().strip():
            raise ValueError(f"Missing/corrupt job: {name}")
    with (output / "predictions.csv").open(encoding="utf-8", newline="") as handle:
        predictions = list(csv.DictReader(handle))
    groups = defaultdict(list)
    labels_by_id = {}
    sites_by_id = {}
    for row in predictions:
        key = (row["protocol"], row["model"], row["featureSet"], row["variant"])
        groups[key].append(row)
        sample_id, label, probability = row["sampleId"], int(row["label"]), float(row["probability"])
        if sample_id in labels_by_id and labels_by_id[sample_id] != label:
            raise ValueError("Labels differ between model exports")
        labels_by_id[sample_id] = label
        sites_by_id[sample_id] = row["site"]
        if label not in (0, 1) or not math.isfinite(probability) or not 0 <= probability <= 1:
            raise ValueError("Invalid prediction")
        for threshold, decision in (("recallTargetThreshold", "predictedRecallTarget"), ("budgetThreshold", "predictedBudgetThreshold")):
            if int(row[decision]) != int(probability >= float(row[threshold])):
                raise ValueError("Threshold prediction mismatch")
    expected_ids = set(manifest["sourceGroups"])
    if set(labels_by_id) != expected_ids or sum(labels_by_id.values()) != manifest["evaluationPositiveCount"]:
        raise ValueError("Exported dataset identity/labels differ from manifest")
    split_manifests = json.loads((output / "splits.json").read_text())
    test_ids = {}
    for name, folds in split_manifests.items():
        coverage = []
        for fold in folds:
            partitions = [fold[part] for part in ("fitting", "calibration", "threshold", "test")]
            ids = [set(part["sampleIds"]) for part in partitions]
            if set.union(*ids) != expected_ids:
                raise ValueError("Partition coverage mismatch")
            for part, members in zip(partitions, ids, strict=True):
                positives = sum(labels_by_id[sample_id] for sample_id in members)
                if len(members) != part["sampleCount"] or positives != part["positiveCount"]:
                    raise ValueError("Partition counts disagree with exported labels")
                if positives < settings["minimum_partition_positives"] or len(members) - positives < settings["minimum_partition_negatives"]:
                    raise ValueError("Partition class support below frozen minimum")
            for left in range(4):
                for right in range(left + 1, 4):
                    if ids[left] & ids[right]:
                        raise ValueError("Outer partition sample leakage")
                    if {manifest["sourceGroups"][sample_id] for sample_id in ids[left]} & {
                        manifest["sourceGroups"][sample_id] for sample_id in ids[right]}:
                        raise ValueError("Source impression leakage")
                    if name == "unseen_site" and set(partitions[left]["sites"]) & set(partitions[right]["sites"]):
                        raise ValueError("Site leakage")
            if len(ids[3]) < settings["minimum_test_samples"]:
                raise ValueError("Test support below frozen minimum")
            for inner in fold["inner"]:
                train, validation = set(inner["trainIds"]), set(inner["validationIds"])
                if train & validation or train | validation != ids[0]:
                    raise ValueError("Inner folds must contain fitting samples only")
                if {manifest["sourceGroups"][sample_id] for sample_id in train} & {
                    manifest["sourceGroups"][sample_id] for sample_id in validation}:
                    raise ValueError("Inner source impression leakage")
                if name == "unseen_site" and {sites_by_id[sample_id] for sample_id in train} & {
                    sites_by_id[sample_id] for sample_id in validation}:
                    raise ValueError("Inner site leakage")
            test_ids[name, str(fold["fold"])] = ids[3]
            coverage.extend(ids[3])
        if len(coverage) != len(expected_ids) or set(coverage) != expected_ids:
            raise ValueError("Outer test coverage must include every sample once")
    expected_variants = set()
    for job in jobs:
        for variant in (["raw", "sigmoid"] if job["model"] in settings["calibrated_models"] else ["raw"]):
            expected_variants.add((job["protocol"], job["model"], job["featureSet"], variant))
    if set(groups) != expected_variants:
        raise ValueError("Missing model/feature/variant coverage")
    summary_by_key = {(row["protocol"], row["model"], row["featureSet"], row["variant"]): row for row in metrics["summaries"]}
    for key, rows in groups.items():
        if len(rows) != len(expected_ids) or {row["sampleId"] for row in rows} != expected_ids:
            raise ValueError("Each variant needs one OOF prediction per sample")
        by_fold = defaultdict(list)
        for row in rows:
            by_fold[row["fold"]].append(row)
        ap, precision, recall, tp_total, reviews = [], [], [], 0, 0
        for fold, records in by_fold.items():
            if {row["sampleId"] for row in records} != test_ids[key[0], fold]:
                raise ValueError("Prediction fold does not match its frozen outer test")
            ordered = sorted(records, key=lambda row: (-float(row["probability"]), row["sampleId"]))
            k = math.ceil(0.1 * len(records))
            selected_ids = {row["sampleId"] for row in ordered[:k]}
            if selected_ids != {row["sampleId"] for row in records if int(row["selectedTop10Percent"])}:
                raise ValueError("Top-k flags/tie-breaking mismatch")
            tp = sum(int(row["label"]) for row in ordered[:k])
            precision.append(tp / k)
            recall.append(tp / sum(int(row["label"]) for row in records))
            tp_total += tp
            reviews += k
            ap.append(average_precision_score([int(row["label"]) for row in records], [float(row["probability"]) for row in records]))
        row = summary_by_key[key]
        for field, actual in (("meanAP", np.mean(ap)), ("meanPrecisionAt10", np.mean(precision)), ("meanRecallAt10", np.mean(recall)),
                              ("totalTPAt10", tp_total), ("totalReviewsAt10", reviews)):
            if not np.isclose(row[field], actual, rtol=0, atol=1e-12):
                raise ValueError(f"Summary does not reconcile with OOF predictions: {key}/{field}")
    assets = json.loads((output / "model_assets.json").read_text())
    if not assets["checkpoints"]:
        raise ValueError("TabPFN weight checksums were not captured")
    for asset in assets["checkpoints"]:
        if sha256_file(Path(asset["path"])) != asset["sha256"]:
            raise ValueError("TabPFN checkpoint changed")
    source_dir = output / "source"
    source_dir.mkdir(exist_ok=True)
    for name in [*protocol["code"], Path(__file__).name]:
        target = source_dir / name
        target.write_bytes(Path(__file__).with_name(name).read_bytes())
        checksums[target.relative_to(output).as_posix()] = sha256_file(target)
    result = {"passed": True, "jobs": len(jobs), "completeVariants": len(groups), "predictionRows": len(predictions),
              "datasetRows": len(expected_ids), "checkedArtifacts": len(checksums),
              "verifierSha256": sha256_file(Path(__file__)),
              "checks": ["artifact/source/weight checksums", "frozen dependencies and benchmark code",
                         "class support and complete partitions", "sample/impression/site isolation",
                         "complete job/variant/OOF coverage", "threshold predictions", "top-k ties", "summary reconciliation"]}
    (output / "validation.json").write_text(json.dumps(result, indent=2) + "\n", encoding="utf-8")
    checksums["validation.json"] = sha256_file(output / "validation.json")
    (output / "sha256sums.json").write_text(json.dumps(checksums, indent=2, sort_keys=True) + "\n", encoding="utf-8")
    return result


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("run_dir", type=Path)
    print(json.dumps(verify_run(parser.parse_args().run_dir)))
