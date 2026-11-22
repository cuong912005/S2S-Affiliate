"""Report actual LLM coverage, request latency and paired top-k changes separately from fallback."""

import argparse
from collections import Counter
import json
from pathlib import Path

import numpy as np

from .dataset import sha256_file
from .experiments import write_csv, write_json
from .llm_experiments import verify_run


# Tách độ phủ gọi LLM khỏi fallback để kết quả dự phòng không bị tính là model đã trả lời.
def describe(run, output):
    verify_run(run)
    protocol = json.loads((run / "protocol.json").read_text())
    if not protocol["liveLlm"]:
        raise ValueError("Live report needs a live run")
    telemetry = json.loads((run / "llm_telemetry.json").read_text())
    predictions = json.loads((run / "predictions.json").read_text())
    summary = json.loads((run / "metrics.json").read_text())
    status = json.loads((run / "status.json").read_text())
    test_rows = [row for row in telemetry if row["sampleId"] in protocol["splits"][row["protocol"]][row["fold"]]["test"]["sampleIds"]
                 and row["partition"] == "outer_queries"]
    coverage = []
    for name in protocol["config"]["protocols"]:
        for mode in ("current", "retrieved"):
            rows = [row for row in test_rows if row["protocol"] == name and row["mode"] == mode]
            counts = Counter(row["status"] for row in rows)
            calls = {row["requestId"]: row["elapsedMs"] for row in rows if not row["cacheHit"]}
            durations = list(calls.values())
            coverage.append({"protocol": name, "mode": mode, "testCases": len(rows), "statusCounts": dict(counts),
                             "coverage": counts["ok"]/len(rows), "fallbackRate": 1-counts["ok"]/len(rows),
                             "uncachedRequests": len(calls), "cacheHitCases": sum(row["cacheHit"] for row in rows),
                             "requestP50Ms": float(np.percentile(durations, 50)) if durations else None,
                             "requestP95Ms": float(np.percentile(durations, 95)) if durations else None})
    differences = []
    for name in protocol["config"]["protocols"]:
        raw = [row for row in predictions if row["protocol"] == name and row["variant"] == "raw_rank"]
        baseline = {row["sampleId"]: row for row in raw if row["method"] == "catboost"}
        for method in sorted({row["method"] for row in raw}):
            rows = [row for row in raw if row["method"] == method]
            gained = [row for row in rows if row["label"] and row["top10"] and not baseline[row["sampleId"]]["top10"]]
            lost = [row for row in rows if row["label"] and not row["top10"] and baseline[row["sampleId"]]["top10"]]
            differences.append({"protocol": name, "method": method, "newFraudAt10": len(gained), "lostFraudAt10": len(lost),
                                "netFraudAt10": len(gained)-len(lost)})
    output.mkdir(parents=True, exist_ok=True)
    result = {"run": str(run), "model": protocol["llmModel"], "coverage": coverage, "top10Changes": differences,
              "accounting": status["llmAccounting"], "runInventorySha256": sha256_file(run / "sha256sums.json"),
              "sourceSha256": sha256_file(Path(__file__)),
              "caveats": ["LLM-only method names include baseline fallback on abstain/error.",
                           "Latency is shared uncached batch request latency, not per-event service end-to-end p95.",
                           "Cost is estimated from provider usage and configured standard prices, not a billing invoice.",
                           "Batched queries see other query features but no query labels; prompts request independent decisions.",
                           "Routing is counterfactual; full signals were obtained and paid for."]}
    write_json(output / "live_diagnostics.json", result)
    lines = ["# Live Gemini benchmark", "", f"Run: `{run.name}`; model: `{protocol['llmModel']}`.", "",
             "LLM method scores include baseline fallback when the model abstains or fails.", "",
             "| Protocol | Method | AP | Recall@10% | TP / reviews |", "|---|---|---:|---:|---:|"]
    for row in summary:
        if row["variant"] == "raw_rank":
            lines.append(f"| {row['protocol']} | {row['method']} | {row['meanAP']:.4f} | {row['meanRecallAt10']:.2%} | "
                         f"{row['totalTPAt10']} / {row['totalReviewsAt10']} |")
    lines += ["", "| Protocol | Context | Coverage | Status counts | Uncached request p95 (ms) |",
              "|---|---|---:|---|---:|"]
    for row in coverage:
        lines.append(f"| {row['protocol']} | {row['mode']} | {row['coverage']:.2%} | {row['statusCounts']} | {row['requestP95Ms']} |")
    lines += ["", "## Accounting", "", "```json", json.dumps(status["llmAccounting"], indent=2), "```", "",
              "## Limitations", "", *["- "+caveat for caveat in result["caveats"]]]
    (output / "live_report.md").write_text("\n".join(lines)+"\n", encoding="utf-8")
    write_json(output / "live_report_sha256sums.json", {path.name: sha256_file(path) for path in output.iterdir()
                                                      if path.is_file() and path.name in {"live_report.md", "live_diagnostics.json"}})
    return result


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("run", type=Path)
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    print(json.dumps(describe(args.run, args.output)))


if __name__ == "__main__":
    main()
