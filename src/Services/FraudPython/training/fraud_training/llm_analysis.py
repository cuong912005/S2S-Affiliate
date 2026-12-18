"""Conditional paired bootstrap and exportable figures for a verified experiment run."""

import argparse
import json
from pathlib import Path

import numpy as np
from sklearn.metrics import average_precision_score

from .dataset import sha256_file
from .llm_evidence import digest
from .llm_experiments import verify_run
from .experiments import write_json


# Dùng cùng lượt lấy mẫu cho hai phương pháp để độ bất định phản ánh chênh lệch trên cùng dữ liệu.
def paired_ap(labels, reference, candidate, groups, repeats=1000, seed=20261017):
    members = {}
    for index, group in enumerate(groups):
        members.setdefault(group, []).append(index)
    blocks = list(members.values())
    rng = np.random.default_rng(seed)
    differences = []
    for _ in range(repeats):
        draw = np.concatenate([blocks[i] for i in rng.integers(0, len(blocks), len(blocks))])
        if len(np.unique(labels[draw])) != 2:
            continue
        differences.append(average_precision_score(labels[draw], candidate[draw]) -
                           average_precision_score(labels[draw], reference[draw]))
    if not differences:
        raise ValueError("No valid bootstrap draws")
    return {"pooledAPDelta": float(average_precision_score(labels, candidate)-average_precision_score(labels, reference)),
            "pairedPooledAPDeltaCI95": [float(value) for value in np.percentile(differences, [2.5, 97.5])],
            "draws": len(differences)}


def analyze(run, output):
    verify_run(run)
    predictions = json.loads((run / "predictions.json").read_text())
    protocol = json.loads((run / "protocol.json").read_text())
    manifest = json.loads((run / "dataset_manifest.json").read_text())
    rows = json.loads((run / "metrics.json").read_text())
    output.mkdir(parents=True, exist_ok=True)
    # Xác định các nhóm trang web từ cách phân tập đã cố định, trong đó mỗi trang web và lượt hiển thị chỉ thuộc một tập.
    from .experiment_data import evaluation_groups, audited_samples
    samples, _ = audited_samples(Path(protocol["config"]["source_path"]), Path(protocol["config"]["snapshot_path"]))
    result = []
    for name in protocol["config"]["protocols"]:
        group_by_id = dict(zip([sample.sample_id for sample in samples],
                               evaluation_groups(samples, manifest["sourceGroups"], name), strict=True))
        ids = sorted(protocol["sampleIds"])
        labels = np.array([protocol["labels"][key] for key in ids])
        vectors = {}
        for method in sorted({row["method"] for row in rows}):
            by_id = {row["sampleId"]: row["score"] for row in predictions
                     if row["protocol"] == name and row["method"] == method and row["variant"] == "raw_rank"}
            vectors[method] = np.array([by_id[key] for key in ids])
        for method, scores in vectors.items():
            result.append({"protocol": name, "method": method,
                           **paired_ap(labels, vectors["catboost"], scores, [group_by_id[key] for key in ids])})
    write_json(output / "analysis.json", {"run": str(run), "runInventorySha256": sha256_file(run / "sha256sums.json"),
                                         "analysisSourceSha256": sha256_file(Path(__file__)), "results": result,
                                         "limitations": "CI conditional on fitted OOF predictions; pooled AP is not mean-fold AP; "
                                         "no retraining, no correction for method selection or prior dataset reuse."})
    import matplotlib
    matplotlib.use("Agg")
    import matplotlib.pyplot as plt
    for name in protocol["config"]["protocols"]:
        selected = [row for row in rows if row["protocol"] == name and row["variant"] == "raw_rank"]
        labels = [row["method"] for row in selected]
        figure, axes = plt.subplots(1, 2, figsize=(15, max(4, .48*len(selected)+1)))
        axes[0].barh(labels, [row["meanAP"] for row in selected], color="#2563eb")
        axes[1].barh(labels, [row["meanRecallAt10"] for row in selected], color="#0d9488")
        for axis in axes:
            axis.invert_yaxis()
            axis.set_xlim(0, 1)
        axes[0].set_title("Mean outer-fold AP")
        axes[1].set_title("Mean recall at 10% review")
        figure.suptitle(f"{name}: offline controls; live LLM not included" if not protocol["liveLlm"] else name)
        figure.tight_layout()
        for suffix in ("png", "svg"):
            figure.savefig(output / f"{name}.{suffix}", dpi=180)
        plt.close(figure)
    write_json(output / "sha256sums.json", {path.name: sha256_file(path) for path in output.iterdir()
                                           if path.is_file() and path.name != "sha256sums.json"})
    return result


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("run", type=Path)
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    print(json.dumps(analyze(args.run, args.output)))


if __name__ == "__main__":
    main()
