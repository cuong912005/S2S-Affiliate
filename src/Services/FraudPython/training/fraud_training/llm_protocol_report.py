"""Validate/export a complete protocol from an incomplete run without changing its frozen protocol."""

import argparse
from collections import Counter
import json
import math
from pathlib import Path

import numpy as np
from sklearn.metrics import average_precision_score

from .dataset import sha256_file
from .experiments import write_csv, write_json
from .llm_analysis import paired_ap
from .llm_experiments import summary


# Chỉ xuất protocol đã đủ kết quả để run còn thiếu không bị trình bày như benchmark hoàn tất.
def export_protocol(run, name, output):
    protocol = json.loads((run / "protocol.json").read_text())
    manifest = json.loads((run / "dataset_manifest.json").read_text())
    status = json.loads((run / "status.json").read_text())
    reports, predictions, telemetry, settings = [], [], [], []
    inputs = {"protocol.json": sha256_file(run / "protocol.json"),
              "dataset_manifest.json": sha256_file(run / "dataset_manifest.json"),
              "status.json": sha256_file(run / "status.json")}
    for filename, checksum in protocol["sourceHashes"].items():
        assert sha256_file(run / "source" / filename) == checksum, "Archived source changed"
    for fold in protocol["splits"][name]:
        checkpoint = run / f"{name}-{fold['fold']}.json"
        assert sha256_file(checkpoint) == checkpoint.with_suffix(".sha256").read_text().strip()
        inputs[checkpoint.name] = sha256_file(checkpoint)
        result = json.loads(checkpoint.read_text())
        reports.extend(result["reports"])
        predictions.extend(result["predictions"])
        telemetry.extend({**row, "fold": fold["fold"]} for row in result["telemetry"])
        settings.append({"fold": fold["fold"], **result["settings"]})
    expected_ids = set(protocol["sampleIds"])
    expected_methods = {"catboost", "retrieval", "catboost_retrieval", "offline_feature_search", "llm_feature_search",
                        "llm_current", "llm_retrieved", "catboost_llm_current", "catboost_llm_retrieved", "catboost_llm_routed"}
    assert {(row["method"], row["variant"]) for row in predictions} == {
        (method, variant) for method in expected_methods for variant in ("raw_rank", "sigmoid")}
    for method in expected_methods:
        for variant in ("raw_rank", "sigmoid"):
            rows = [row for row in predictions if row["method"] == method and row["variant"] == variant]
            assert len(rows) == len(expected_ids) and {row["sampleId"] for row in rows} == expected_ids
            for row in rows:
                assert row["protocol"] == name
                assert row["sampleId"] in protocol["splits"][name][row["fold"]]["test"]["sampleIds"]
                assert row["label"] == protocol["labels"][row["sampleId"]]
                assert row["budgetPrediction"] == int(row["score"] >= row["budgetThreshold"])
    for report in reports:
        rows = [row for row in predictions if all(row[key] == report[key] for key in ("fold", "method", "variant"))]
        assert math.isclose(report["metrics"]["averagePrecision"], average_precision_score(
            [row["label"] for row in rows], [row["score"] for row in rows]))
        order = sorted(rows, key=lambda row: (-row["score"], row["sampleId"]))
        for rank, row in enumerate(order, 1):
            assert row["rank"] == rank and row["top10"] == int(rank <= math.ceil(.1*len(rows)))
        budget = next(b for b in report["metrics"]["reviewBudgets"] if b["budgetFraction"] == .1)
        assert sum(row["top10"]*row["label"] for row in rows) == budget["confusionMatrix"]["tp"]
        assert sum(row["top10"] for row in rows) == budget["k"]
    output.mkdir(parents=True, exist_ok=True)
    totals = summary(reports, predictions)
    write_json(output / "metrics.json", totals)
    write_csv(output / "summary.csv", totals)
    write_csv(output / "predictions.csv", predictions)
    write_json(output / "settings.json", settings)
    test_telemetry = [row for row in telemetry if row["partition"] == "outer_queries" and row["sampleId"]
                      in protocol["splits"][name][row["fold"]]["test"]["sampleIds"]]
    coverage = []
    for mode in ("current", "retrieved"):
        rows = [row for row in test_telemetry if row["mode"] == mode]
        assert len(rows) == len(expected_ids) and {row["sampleId"] for row in rows} == expected_ids
        counts = dict(Counter(row["status"] for row in rows))
        elapsed = {row["requestId"]: row["elapsedMs"] for row in rows if not row["cacheHit"]}
        coverage.append({"mode": mode, "cases": len(rows), "statuses": counts,
                         "coverage": counts.get("ok", 0)/len(rows), "uncachedRequests": len(elapsed),
                         "requestP50Ms": float(np.percentile(list(elapsed.values()), 50)) if elapsed else None,
                         "requestP95Ms": float(np.percentile(list(elapsed.values()), 95)) if elapsed else None})
    write_json(output / "coverage.json", coverage)
    if name != "record":
        raise ValueError("Grouped bootstrap in this scoped exporter currently supports record only")
    ids = sorted(expected_ids)
    labels = np.array([protocol["labels"][key] for key in ids])
    groups = [manifest["sourceGroups"][key] for key in ids]
    vectors = {}
    for method in expected_methods:
        by_id = {row["sampleId"]: row["score"] for row in predictions if row["method"] == method and row["variant"] == "raw_rank"}
        vectors[method] = np.array([by_id[key] for key in ids])
    bootstrap = [{"method": method, **paired_ap(labels, vectors["catboost"], values, groups)}
                 for method, values in sorted(vectors.items())]
    write_json(output / "paired_bootstrap.json", bootstrap)
    validation = {"passed": True, "scope": name, "scopeComplete": True, "overallRunStatus": status["status"],
                  "pendingProtocols": [key for key in protocol["config"]["protocols"] if key != name],
                  "folds": len(protocol["splits"][name]), "predictions": len(predictions), "methodVariants": len(totals),
                  "inputChecksums": inputs, "originalProtocolUnchanged": True,
                  "analysisSourceSha256": sha256_file(Path(__file__)),
                  "limitations": "CI conditional on fitted OOF; pooled AP differs from mean-fold AP; no retraining, "
                                  "stochastic-generation replication or correction for prior dataset/model selection."}
    write_json(output / "validation.json", validation)
    write_json(output / "run_status.json", status)
    import matplotlib
    matplotlib.use("Agg")
    import matplotlib.pyplot as plt
    selected = [row for row in totals if row["variant"] == "raw_rank"]
    figure, axes = plt.subplots(1, 2, figsize=(15, 7))
    for axis, field, title in zip(axes, ("meanAP", "meanRecallAt10"), ("Mean outer-fold AP", "Mean recall at 10% review"), strict=True):
        axis.barh([row["method"] for row in selected], [row[field] for row in selected], color="#2563eb")
        axis.invert_yaxis()
        axis.set_xlim(0, 1)
        axis.set_title(title)
    figure.suptitle(f"{name}: Gemini 3.1 Flash-Lite; complete scoped protocol, overall run incomplete")
    figure.tight_layout()
    for suffix in ("png", "svg"):
        figure.savefig(output / f"{name}.{suffix}", dpi=180)
    plt.close(figure)
    write_json(output / "sha256sums.json", {path.name: sha256_file(path) for path in output.iterdir()
                                           if path.is_file() and path.name != "sha256sums.json"})
    print(json.dumps({"validation": validation, "coverage": coverage, "bootstrap": bootstrap}))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("run", type=Path)
    parser.add_argument("--protocol", required=True)
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    export_protocol(args.run, args.protocol, args.output)


if __name__ == "__main__":
    main()
