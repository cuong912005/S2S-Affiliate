"""Chạy thực nghiệm ngoại tuyến để so sánh mô hình, đặc trưng và ngưỡng cảnh báo."""

import argparse
import csv
import gc
import hashlib
import importlib.metadata
import json
import math
import os
import platform
import resource
import subprocess
from datetime import datetime, timezone
from pathlib import Path
from time import perf_counter
from typing import Any

import numpy as np
import yaml
from sklearn.metrics import average_precision_score, confusion_matrix, f1_score, precision_score, recall_score, roc_auc_score
from threadpoolctl import threadpool_limits

from .business_report import probability_quality, review_budget_metrics
from .dataset import TrainingSample, sha256_file
from .experiment_data import audited_samples, evaluation_groups, fold_manifest, make_folds
from .experiment_models import FEATURE_SETS, Estimator, SigmoidCalibrator, features, tune


def write_json(path: Path, value: Any) -> None:
    path.write_text(json.dumps(value, indent=2, sort_keys=True, allow_nan=False) + "\n", encoding="utf-8")


def write_csv(path: Path, rows: list[dict], fields: list[str] | None = None) -> None:
    if not rows and not fields:
        return
    with path.open("w", encoding="utf-8", newline="") as handle:
        writer = csv.DictWriter(handle, fieldnames=fields or list(rows[0]))
        writer.writeheader()
        writer.writerows(rows)


# Chọn ngưỡng theo mục tiêu đã khai báo để không tối ưu lại chính sách bằng kết quả test.
def select_threshold(labels: np.ndarray, probability: np.ndarray, policy: str, config: dict) -> float:
    if len(np.unique(labels)) != 2 or not np.isfinite(probability).all():
        raise ValueError("Threshold partition needs valid probabilities and both classes")
    # Giá trị hữu hạn cao hơn điểm tối đa cho phép chọn 0 lượt rà soát khi các điểm bằng nhau làm vượt hạn mức.
    candidates = np.append(np.unique(probability), np.nextafter(float(max(probability)), math.inf))
    best = None
    for threshold in candidates:
        predicted = probability >= threshold
        tp = int(((labels == 1) & predicted).sum())
        count = int(predicted.sum())
        recall = tp / int(labels.sum())
        precision = tp / count if count else 0.0
        if policy == "recall_target":
            if recall < config["review_recall_target"]:
                continue
            rank = (precision, float(threshold))
        elif policy == "review_budget":
            if count > math.floor(config["review_budget"] * len(labels)):
                continue
            rank = (recall, precision, float(threshold))
        else:
            raise ValueError("Unknown threshold policy")
        if best is None or rank > best[0]:
            best = (rank, float(threshold))
    if best is None:
        raise ValueError("No threshold satisfies the declared policy")
    return best[1]


def decision_metrics(labels: np.ndarray, predicted: np.ndarray) -> dict:
    tn, fp, fn, tp = confusion_matrix(labels, predicted, labels=[0, 1]).ravel()
    return {
        "precision": float(precision_score(labels, predicted, zero_division=0)),
        "recall": float(recall_score(labels, predicted, zero_division=0)),
        "f1": float(f1_score(labels, predicted, zero_division=0)),
        "falsePositiveRate": float(fp / (fp + tn)) if fp + tn else 0.0,
        "reviewRate": float(np.mean(predicted)),
        "confusionMatrix": {"tn": int(tn), "fp": int(fp), "fn": int(fn), "tp": int(tp)},
    }


def evaluate(samples: list[TrainingSample], probability: np.ndarray, thresholds: dict) -> dict:
    labels = np.array([sample.label for sample in samples])
    return {
        # AP dùng toàn bộ thứ hạng. P và R theo nhóm đầu được tính trong reviewBudgets.
        "averagePrecision": float(average_precision_score(labels, probability)),
        "rocAuc": float(roc_auc_score(labels, probability)),
        "reviewBudgets": review_budget_metrics(samples, probability),
        "probabilityQuality": probability_quality(samples, probability),
        "thresholdPolicies": {name: {"threshold": threshold, **decision_metrics(labels, probability >= threshold)}
                              for name, threshold in thresholds.items()},
    }


def job_list(config: dict) -> list[tuple[str, str]]:
    jobs = []
    for name in config["models"]:
        # HGB và CatBoost chạy thêm các bộ đặc trưng để đo tác động của từng cách biểu diễn.
        selected = config["feature_sets"] if name in config["ablation_models"] else ["full"]
        if name == "duration_rule":
            selected = ["duration"]
        if name == "hgb" and config.get("runtime_baseline"):
            selected = [*selected, "runtime_schema"]
        jobs.extend((name, feature_set) for feature_set in selected)
    return jobs


def permutation_importance(estimator: Estimator, values: list[dict], labels: np.ndarray, probability: np.ndarray,
                           repeats: int, seed: int) -> list[dict]:
    rng = np.random.default_rng(seed)
    baseline = average_precision_score(labels, probability)
    result = []
    source_groups = {"duration": [key for key in values[0] if key.startswith("duration")],
                     "browser": ["browser"], "site": ["site"]}
    for name, keys in source_groups.items():
        if not all(key in values[0] for key in keys):
            continue
        differences = []
        for _ in range(repeats):
            order = rng.permutation(len(values))
            permuted = [dict(value) for value in values]
            for index, source in enumerate(order):
                for key in keys:
                    permuted[index][key] = values[source][key]
            differences.append(float(baseline - average_precision_score(labels, estimator.probability(permuted))))
        result.append({"feature": name, "meanAPDecrease": float(np.mean(differences)),
                       "stdAPDecrease": float(np.std(differences)), "repeats": repeats})
    return result


# Tách fit, calibration, chọn ngưỡng và test để mỗi bước dùng nhãn ở đúng phân vùng.
def run_job(samples: list[TrainingSample], fold, name: str, feature_set: str, config: dict) -> dict:
    seed = config["seed"] + 100 * (fold.number + 1)
    values = features(samples, feature_set)
    y = np.array([sample.label for sample in samples])
    # Mọi mô hình dùng cùng chỉ số mẫu trong fold để so sánh trên cùng hồ sơ.
    fitting = [values[index] for index in fold.fitting]
    calibration = [values[index] for index in fold.calibration]
    threshold_values = [values[index] for index in fold.threshold]
    test_values = [values[index] for index in fold.test]
    test_samples = [samples[index] for index in fold.test]
    started = perf_counter()
    # Chọn lại tham số cho từng bộ đặc trưng trên các lượt chia nhỏ của fitting.
    parameters, search = tune(name, fitting, y[fold.fitting], fold.inner, config, seed, feature_set)
    tuning_seconds = perf_counter() - started
    started = perf_counter()
    # Dùng tham số đã chọn để huấn luyện trên toàn bộ tập fitting.
    estimator = Estimator(name, parameters, seed, feature_set).fit(fitting, y[fold.fitting])
    fitting_seconds = perf_counter() - started
    threshold_probability = estimator.probability(threshold_values)
    started = perf_counter()
    test_probability = estimator.probability(test_values)
    batch_ms = (perf_counter() - started) * 1000
    # Đo độ trễ từng yêu cầu sau khi khởi động làm nóng, dùng cùng vị trí mẫu kiểm thử cố định cho mọi mô hình.
    estimator.probability(test_values[:1])
    latency = []
    for index in np.linspace(0, len(test_values) - 1, min(config["latency_samples"], len(test_values)), dtype=int):
        started = perf_counter()
        estimator.probability([test_values[index]])
        latency.append((perf_counter() - started) * 1000)
    # Giữ điểm gốc để có thể đối chiếu với điểm đã hiệu chỉnh.
    variants = {"raw": (threshold_probability, test_probability)}
    calibrator = None
    if name in config["calibrated_models"]:
        # Chỉ tập calibration được dùng để học hàm đổi điểm gốc sang xác suất hiệu chỉnh.
        calibrator = SigmoidCalibrator().fit(estimator.probability(calibration), y[fold.calibration])
        variants["sigmoid"] = (calibrator.probability(threshold_probability), calibrator.probability(test_probability))
    report = {
        "fold": fold.number, "model": name, "featureSet": feature_set, "bestParameters": parameters,
        "tuning": search, "tuningSeconds": tuning_seconds, "fittingSeconds": fitting_seconds,
        "testBatchMs": batch_ms, "singlePredictionLatencyMs": latency,
        "sigmoidSlope": float(calibrator.model.coef_[0, 0]) if calibrator else None,
        "variants": {}, "predictions": [], "importance": [],
    }
    for variant, (threshold_p, test_p) in variants.items():
        # Chọn ngưỡng trên tập riêng. Top 10% ở test tính theo thứ hạng điểm.
        thresholds = {policy: select_threshold(y[fold.threshold], threshold_p, policy, config)
                      for policy in config["threshold_policies"]}
        metrics = evaluate(test_samples, test_p, thresholds)
        report["variants"][variant] = metrics
        # Xếp hạng riêng trong lượt test để lưu vị trí và cờ thuộc 10% đầu cho mỗi mẫu.
        order = sorted(range(len(test_p)), key=lambda index: (-test_p[index], test_samples[index].sample_id))
        ranks = {index: rank for rank, index in enumerate(order, start=1)}
        for index, sample in enumerate(test_samples):
            report["predictions"].append({
                "sampleId": sample.sample_id, "fold": fold.number, "model": name, "featureSet": feature_set,
                "variant": variant, "label": sample.label, "probability": float(test_p[index]),
                "rankInFold": ranks[index], "selectedTop10Percent": int(ranks[index] <= math.ceil(0.1 * len(test_p))),
                "recallTargetThreshold": thresholds["recall_target"], "budgetThreshold": thresholds["review_budget"],
                "predictedRecallTarget": int(test_p[index] >= thresholds["recall_target"]),
                "predictedBudgetThreshold": int(test_p[index] >= thresholds["review_budget"]),
                "duration": float(sample.features["click_to_conversion_seconds"]),
                "site": str(sample.features["channel"]), "browser": str(sample.features["browser_family"]),
            })
    if name in {"hgb", "catboost"} and feature_set in {"full", "engineered"}:
        report["importance"] = permutation_importance(
            estimator, test_values, y[fold.test], test_probability, config["permutation_repeats"], seed,
        )
    del estimator
    gc.collect()
    return report


def _bootstrap_draws(samples: list[TrainingSample], source_groups: dict, grouped: bool, repeats: int, seed: int):
    groups: dict[str, list[int]] = {}
    keys = evaluation_groups(samples, source_groups, "unseen_site" if grouped else "record")
    for index, key in enumerate(keys):
        groups.setdefault(key, []).append(index)
    members = list(groups.values())
    rng = np.random.default_rng(seed)
    labels = np.array([sample.label for sample in samples])
    draws = []
    for _ in range(repeats):
        indices = np.concatenate([members[index] for index in rng.integers(0, len(members), len(members))])
        if len(np.unique(labels[indices])) == 2:
            draws.append(indices)
    return draws


def summarize(protocol: str, reports: list[dict], samples: list[TrainingSample], manifest: dict, config: dict) -> list[dict]:
    groups: dict[tuple, list[tuple[dict, str]]] = {}
    for report in reports:
        for variant in report["variants"]:
            # Gom các lượt theo đúng bộ ba mô hình, bộ đặc trưng và loại điểm.
            groups.setdefault((report["model"], report["featureSet"], variant), []).append((report, variant))
    y = np.array([sample.label for sample in samples])
    id_to_index = {sample.sample_id: index for index, sample in enumerate(samples)}
    draws = _bootstrap_draws(samples, manifest["sourceGroups"], protocol == "unseen_site",
                             config["bootstrap_repeats"], config["seed"])
    vectors = {}
    for key, items in groups.items():
        values = np.full(len(samples), np.nan)
        seen = set()
        for report, variant in items:
            for row in report["predictions"]:
                if row["variant"] == variant:
                    index = id_to_index[row["sampleId"]]
                    if index in seen:
                        raise ValueError("Multiple out-of-fold predictions for a sample")
                    seen.add(index)
                    values[index] = row["probability"]
        if np.isfinite(values).all():
            vectors[key] = values
    baseline = vectors.get(("hgb", "runtime_schema", "raw"), vectors.get(("hgb", "full", "raw")))
    baseline_bootstrap = [average_precision_score(y[draw], baseline[draw]) for draw in draws] if baseline is not None else None
    summaries = []
    for (name, feature_set, variant), items in groups.items():
        key = (name, feature_set, variant)
        if key not in vectors:
            continue  # Ghi phương pháp chưa chạy xong vào danh sách lỗi và loại khỏi so sánh kết quả hoàn chỉnh.
        metrics = [report["variants"][variant] for report, _ in items]
        ap = [metric["averagePrecision"] for metric in metrics]
        budgets = [[next(row for row in metric["reviewBudgets"] if row["budgetFraction"] == fraction)
                    for metric in metrics] for fraction in (0.05, 0.10, 0.20)]
        latencies = [value for report, _ in items for value in report["singlePredictionLatencyMs"]]
        boot_ap = np.array([average_precision_score(y[draw], vectors[key][draw]) for draw in draws])
        delta = boot_ap - baseline_bootstrap if baseline_bootstrap is not None else None
        summary = {
            "protocol": protocol, "model": name, "featureSet": feature_set, "variant": variant,
            "foldCount": len(items), "meanAP": float(np.mean(ap)), "stdAP": float(np.std(ap, ddof=1)),
            "pooledOOFAP": float(average_precision_score(y, vectors[key])),
            "pooledAPCI95Low": float(np.percentile(boot_ap, 2.5)), "pooledAPCI95High": float(np.percentile(boot_ap, 97.5)),
            "pairedAPDeltaVsHGBLow": float(np.percentile(delta, 2.5)) if delta is not None else None,
            "pairedAPDeltaVsHGBHigh": float(np.percentile(delta, 97.5)) if delta is not None else None,
            "meanRocAuc": float(np.mean([metric["rocAuc"] for metric in metrics])),
            "meanBrier": float(np.mean([metric["probabilityQuality"]["brierScore"] for metric in metrics])),
            "meanLogLoss": float(np.mean([metric["probabilityQuality"]["logLoss"] for metric in metrics])),
            "singleLatencyP50Ms": float(np.percentile(latencies, 50)), "singleLatencyP95Ms": float(np.percentile(latencies, 95)),
            "meanFittingSeconds": float(np.mean([report["fittingSeconds"] for report, _ in items])),
            "meanTuningSeconds": float(np.mean([report["tuningSeconds"] for report, _ in items])),
            "actualBootstrapDraws": len(draws),
        }
        # Lấy trung bình tỷ lệ của từng lượt với trọng số bằng nhau, rồi cộng số ca tìm thấy.
        for percent, rows in zip((5, 10, 20), budgets, strict=True):
            summary[f"meanPrecisionAt{percent}"] = float(np.mean([row["precision"] for row in rows]))
            summary[f"meanRecallAt{percent}"] = float(np.mean([row["recall"] for row in rows]))
            summary[f"totalTPAt{percent}"] = sum(row["confusionMatrix"]["tp"] for row in rows)
            summary[f"totalReviewsAt{percent}"] = sum(row["k"] for row in rows)
        for policy in config["threshold_policies"]:
            policy_metrics = [metric["thresholdPolicies"][policy] for metric in metrics]
            for field in ("precision", "recall", "f1", "falsePositiveRate", "reviewRate"):
                summary[f"{policy}_{field}"] = float(np.mean([row[field] for row in policy_metrics]))
        summaries.append(summary)
    # Ưu tiên R@10% cao, tiếp đến AP cao và cuối cùng là sai số Brier thấp.
    return sorted(summaries, key=lambda row: (row["meanRecallAt10"], row["meanAP"], -row["meanBrier"]), reverse=True)


def plots(output: Path, summaries: list[dict]) -> None:
    import matplotlib
    matplotlib.use("Agg")
    import matplotlib.pyplot as plt
    for protocol in sorted({row["protocol"] for row in summaries}):
        rows = [row for row in summaries if row["protocol"] == protocol and row["featureSet"] == "full"]
        rows.sort(key=lambda row: row["meanAP"], reverse=True)
        figure, axes = plt.subplots(1, 2, figsize=(14, 6))
        labels = [f"{row['model']} / {row['variant']}" for row in rows]
        axes[0].barh(labels, [row["meanAP"] for row in rows], xerr=[row["stdAP"] for row in rows], color="#2563eb")
        axes[0].invert_yaxis()
        axes[0].set(xlabel="Mean outer-fold AP (error bars: fold SD)", title=f"{protocol}: same source features")
        for row, label in zip(rows, labels, strict=True):
            axes[1].plot([5, 10, 20], [row[f"meanRecallAt{percent}"] for percent in (5, 10, 20)], "o-", label=label)
        axes[1].set(xlabel="Nominal review budget (%)", ylabel="Mean outer-fold recall", ylim=(0, 1))
        axes[1].legend(fontsize=8)
        figure.tight_layout()
        for suffix in ("png", "svg"):
            figure.savefig(output / f"{protocol}_comparison.{suffix}", dpi=180)
        plt.close(figure)
    # Thử loại bỏ đặc trưng trên cả hai bộ phân loại, trước và sau hiệu chỉnh.
    for protocol in sorted({row["protocol"] for row in summaries}):
        figure, axis = plt.subplots(figsize=(9, 5))
        for name in ("hgb", "catboost"):
            for variant in ("raw", "sigmoid"):
                rows = {(row["featureSet"]): row for row in summaries
                        if row["protocol"] == protocol and row["model"] == name and row["variant"] == variant}
                order = [feature_set for feature_set in FEATURE_SETS if feature_set in rows]
                axis.plot(order, [rows[key]["meanAP"] for key in order], "o-", label=f"{name}/{variant}")
        axis.set(ylabel="Mean outer-fold AP", title=f"{protocol}: fixed feature ablation")
        axis.legend()
        figure.tight_layout()
        for suffix in ("png", "svg"):
            figure.savefig(output / f"{protocol}_ablation.{suffix}", dpi=180)
        plt.close(figure)


def markdown_report(summaries: list[dict], manifest: dict, config: dict, failures: list[dict]) -> str:
    lines = ["# Fraud model benchmark", "", f"Dataset sau deduplicate: {manifest['evaluationRows']} mẫu, "
             f"{manifest['evaluationPositiveCount']} fraud, {manifest['siteCount']} site.", "",
             "Đánh giá offline trên Times; timestamp bị làm tròn, không phải temporal backtest. "
             "Các biến thể cùng impression được giữ trong cùng partition.", "",
             "Tiêu chí xếp hạng chốt trước: mean recall@10% review, rồi mean AP, rồi Brier thấp hơn. "
             "Tuning chỉ dùng inner AP trên fitting; sigmoid và threshold có partition riêng.", ""]
    for protocol in config["protocols"]:
        rows = [row for row in summaries if row["protocol"] == protocol]
        if not rows:
            lines += [f"## {protocol}", "", "Chưa có kết quả đầy đủ.", ""]
            continue
        best = rows[0]
        same_features = [row for row in rows if row["featureSet"] == "full" and row["model"] != "dummy"]
        best_model = same_features[0] if same_features else best
        best_ap = max(rows, key=lambda row: row["meanAP"])
        lines += [f"## {protocol}", "",
                  f"Đứng đầu theo tiêu chí review: **{best['model']} / {best['featureSet']} / {best['variant']}**; "
                  f"recall@10%={best['meanRecallAt10']:.2%}, AP={best['meanAP']:.4f}.", "",
                  f"So sánh cùng bộ feature full: **{best_model['model']} / {best_model['variant']}**. "
                  f"AP cao nhất trong toàn bộ biến thể: {best_ap['model']}/{best_ap['featureSet']}/{best_ap['variant']} "
                  f"({best_ap['meanAP']:.4f}).", "",
                  "| Model | Feature | Probability | AP mean ± SD | P@10% | R@10% | Brier | Single p95 ms |",
                  "|---|---|---|---:|---:|---:|---:|---:|"]
        for row in rows:
            lines.append(f"| {row['model']} | {row['featureSet']} | {row['variant']} | "
                         f"{row['meanAP']:.4f} ± {row['stdAP']:.4f} | {row['meanPrecisionAt10']:.2%} | "
                         f"{row['meanRecallAt10']:.2%} | {row['meanBrier']:.4f} | {row['singleLatencyP95Ms']:.2f} |")
        lines += ["", f"![So sánh model]({protocol}_comparison.png)", "",
                  f"![Ablation]({protocol}_ablation.png)", ""]
    lines += ["## Artifact và giới hạn", "",
              "- summary.csv: mean/std theo fold, top-k, calibration, latency và kết quả hai threshold policy.",
              "- predictions.csv: mỗi mẫu có đúng một dự đoán ngoài mẫu cho mỗi protocol/model/feature/variant.",
              "- false_positives.csv / false_negatives.csv: lỗi theo threshold review-budget đã chọn trên partition riêng.",
              "- splits.json: mọi sample ID/site, partition và inner fold; config/environment/code/checksum được lưu.",
              "- pooled AP bootstrap CI và paired delta so với HGB/runtime_schema/raw dùng cùng resampling groups; "
              "chỉ mô tả độ bất định của dự đoán đã fit, không bao quát retraining hoặc chọn winner. "
              "Khi có runtime_schema, paired delta dùng HGB/runtime_schema/raw làm baseline.",
              "- Top-k được tính riêng từng outer fold; score ties phá bằng stable sample ID, không dùng label.",
              "- Ngưỡng review-budget chỉ giữ ngân sách trên threshold partition, không bảo đảm review rate test/runtime.",
              "- Latency là predictor trên CPU đã warm; sigmoid dùng latency predictor chung; "
              "không gồm DB/Redis/Kafka/LLM, và TabPFN inference dùng fitting data làm context.",
              "- Tuning search budget: LR 3 cấu hình, HGB/CatBoost 4, TabPFN 1 cố định; "
              "không coi ngân sách tính toán của các model là bằng nhau.",
              "- Group-fold feasibility: unseen-site dùng greedy group split không shuffle để cân bằng nhóm lớn; "
              "outer 5→4→3→2, partition group 5→4→3, inner 3→2. Tối thiểu 5 fraud/5 normal mỗi partition "
              "và 30 mẫu test; mọi lựa chọn dựa trên nhãn/nhóm trước khi train. "
              "Số mẫu thực tế từng partition nằm trong splits.json.",
              "- Đây là benchmark nội bộ trên dataset đã được xem kết quả; winner chỉ là ứng viên, "
              "chưa chứng minh tốt nhất trên traffic affiliate hoặc dữ liệu độc lập.",
              "- Giữ dataset_scope=poc-external; không đăng ký/activate model từ runner này.", ""]
    if failures:
        lines += ["## Chưa hoàn thành", "", "Có protocol/job thất bại; kết quả chưa bao phủ mọi ứng viên đã chốt.", ""]
        lines += [f"- {row['job']}: {row['errorType']}" for row in failures]
    return "\n".join(lines) + "\n"


# Khóa cấu hình và nguồn theo run để tiếp tục thử nghiệm không trộn kết quả từ hai giao thức.
def run(config_path: Path, plan_only: bool = False, only: str | None = None) -> Path:
    config = yaml.safe_load(config_path.read_text(encoding="utf-8"))
    if config["dataset_scope"] != "poc-external":
        raise ValueError("This runner is an offline external-data experiment only")
    if config["ranking_selection"] != "mean_recall_at_10pct_then_mean_ap_then_brier":
        raise ValueError("Unsupported ranking selection")
    samples, manifest = audited_samples(Path(config["source_path"]), Path(config["snapshot_path"]))
    code_files = [Path(__file__), Path(__file__).with_name("experiment_models.py"),
                  Path(__file__).with_name("experiment_data.py"), Path(__file__).with_name("business_report.py"),
                  Path(__file__).with_name("dataset.py"), Path(__file__).with_name("import_digital_advertising.py")]
    code_hashes = {path.name: sha256_file(path) for path in code_files}
    packages = {package: importlib.metadata.version(package)
                for package in ("numpy", "scipy", "scikit-learn", "pandas", "catboost", "tabpfn", "torch", "matplotlib")}
    frozen = {"config": config, "sourceSha256": manifest["sourceSha256"], "code": code_hashes, "packages": packages}
    run_hash = hashlib.sha256(json.dumps(frozen, sort_keys=True).encode()).hexdigest()[:12]
    output = Path(config["output_root"]) / f"{config['protocol_version']}-{run_hash}"
    output.mkdir(parents=True, exist_ok=True)
    freeze_path = output / "protocol.json"
    if freeze_path.exists() and json.loads(freeze_path.read_text(encoding="utf-8")) != frozen:
        raise ValueError("Immutable run configuration mismatch")
    write_json(freeze_path, frozen)
    write_json(output / "dataset_manifest.json", manifest)
    (output / "requirements.lock").write_text(subprocess.check_output(["python", "-m", "pip", "freeze"], text=True), encoding="utf-8")
    environment = {"python": platform.python_version(), "platform": platform.platform(), "packages": packages,
                   "threads": 1, "device": "cpu", "createdAt": datetime.now(timezone.utc).isoformat()}
    if not (output / "environment.json").exists():
        write_json(output / "environment.json", environment)
    failures, protocols, split_manifests = [], {}, {}
    for protocol in config["protocols"]:
        try:
            protocols[protocol] = make_folds(samples, config, protocol, manifest["sourceGroups"])
            split_manifests[protocol] = fold_manifest(protocols[protocol], samples)
        except ValueError as error:
            failures.append({"job": protocol, "errorType": type(error).__name__, "detail": str(error)})
    write_json(output / "splits.json", split_manifests)
    write_json(output / "jobs.json", [{"protocol": protocol, "fold": fold.number, "model": name, "featureSet": feature_set}
                                     for protocol, folds in protocols.items() for fold in folds for name, feature_set in job_list(config)])
    print(json.dumps({"runDir": str(output), "rows": len(samples), "fraud": manifest["evaluationPositiveCount"],
                      "duplicatesRemoved": manifest["duplicateEventsRemoved"],
                      "folds": {name: len(folds) for name, folds in protocols.items()}, "failures": failures}), flush=True)
    if plan_only:
        return output
    summaries, predictions, fold_metrics, importance = [], [], [], []
    checkpoints = output / "checkpoints"
    checkpoints.mkdir(exist_ok=True)
    for protocol, folds in protocols.items():
        reports = []
        for fold in folds:
            for name, feature_set in job_list(config):
                job = f"{protocol}-{fold.number}-{name}-{feature_set}"
                path = checkpoints / f"{job}.json"
                checksum = path.with_suffix(".sha256")
                if path.exists() and checksum.exists() and sha256_file(path) == checksum.read_text().strip():
                    report = json.loads(path.read_text(encoding="utf-8"))
                elif only and name != only:
                    continue
                else:
                    print(f"RUN {job}", flush=True)
                    try:
                        with threadpool_limits(limits=1):
                            report = run_job(samples, fold, name, feature_set, config)
                        write_json(path, report)
                        checksum.write_text(sha256_file(path) + "\n", encoding="utf-8")
                    except Exception as error:
                        failures.append({"job": job, "errorType": type(error).__name__, "detail": str(error)[:1000]})
                        print(f"FAILED {job}: {type(error).__name__}: {str(error)[:300]}", flush=True)
                        continue
                reports.append(report)
                predictions.extend({"protocol": protocol, **row} for row in report["predictions"])
                for variant, metrics in report["variants"].items():
                    fold_metrics.append({"protocol": protocol, "model": name, "featureSet": feature_set,
                                         "fold": fold.number, "variant": variant, **metrics})
                importance.extend({"protocol": protocol, "fold": fold.number, "model": name,
                                   "featureSet": feature_set, **row} for row in report["importance"])
        summaries.extend(summarize(protocol, reports, samples, manifest, config))
    write_json(output / "metrics.json", {"summaries": summaries, "foldMetrics": fold_metrics, "failures": failures,
                                         "processPeakRssMiB": resource.getrusage(resource.RUSAGE_SELF).ru_maxrss / 1024})
    write_json(output / "failures.json", failures)
    write_csv(output / "summary.csv", summaries)
    write_csv(output / "predictions.csv", predictions)
    write_csv(output / "permutation_importance.csv", importance)
    fields = list(predictions[0]) if predictions else None
    write_csv(output / "false_positives.csv", [row for row in predictions if row["label"] == 0 and row["predictedBudgetThreshold"]], fields)
    write_csv(output / "false_negatives.csv", [row for row in predictions if row["label"] == 1 and not row["predictedBudgetThreshold"]], fields)
    assets = []
    for cache_root in (os.getenv("TABPFN_MODEL_CACHE_DIR"), os.getenv("HF_HOME")):
        if cache_root and Path(cache_root).exists():
            assets.extend({"path": str(path), "sha256": sha256_file(path), "bytes": path.stat().st_size}
                          for path in Path(cache_root).rglob("*.ckpt"))
    write_json(output / "model_assets.json", {"tabpfnVersion": packages["tabpfn"], "checkpoints": assets})
    if summaries:
        plots(output, summaries)
    (output / "report.md").write_text(markdown_report(summaries, manifest, config, failures), encoding="utf-8")
    artifacts = [path for path in output.rglob("*") if path.is_file() and path.name != "sha256sums.json"]
    write_json(output / "sha256sums.json", {path.relative_to(output).as_posix(): sha256_file(path) for path in artifacts})
    print(f"FINISHED {output}; complete variants={len(summaries)}; failures={len(failures)}", flush=True)
    if failures:
        raise RuntimeError("Benchmark has failed jobs; inspect failures.json and resume after fixing the cause")
    return output


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--config", type=Path, required=True)
    parser.add_argument("--plan-only", action="store_true")
    parser.add_argument("--only", choices=["dummy", "duration_rule", "logistic", "hgb", "catboost", "tabpfn"])
    args = parser.parse_args()
    run(args.config, args.plan_only, args.only)


if __name__ == "__main__":
    main()
