"""Offline case retrieval, hybrid LLM scoring and verified feature-search benchmark."""

import argparse
import csv
import importlib.metadata
import json
import math
import platform
from concurrent.futures import ThreadPoolExecutor
from collections import deque
from pathlib import Path
from time import perf_counter

import numpy as np
import yaml
from catboost import CatBoostClassifier
from sklearn.metrics import average_precision_score
from threadpoolctl import threadpool_limits

from .dataset import sha256_file
from .experiment_data import audited_samples, evaluation_groups, fold_manifest, make_folds
from .experiment_models import SigmoidCalibrator, features
from .experiments import evaluate, select_threshold, write_csv, write_json
from .llm_candidates import TRANSFORMS, transform, validate_proposals
from .llm_evidence import BudgetExceeded, ProviderUnavailable, CaseIndex, EvidenceClient, digest, evidence_context


def predict(train, labels, queries, config, seed):
    columns = sorted(train[0])
    categories = [key for key in columns if isinstance(train[0][key], str)]
    model = CatBoostClassifier(**config["catboost_parameters"], random_seed=seed, thread_count=1,
                              auto_class_weights="Balanced", verbose=False, allow_writing_files=False)
    model.fit([[row[key] for key in columns] for row in train], labels,
              cat_features=[columns.index(key) for key in categories])
    started = perf_counter()
    probability = model.predict_proba([[row[key] for key in columns] for row in queries])[:, 1]
    elapsed_ms = (perf_counter() - started) * 1000
    return probability, elapsed_ms


def rank_key(labels, scores, ids):
    order = sorted(range(len(ids)), key=lambda i: (-float(scores[i]), ids[i]))
    k = math.ceil(0.1 * len(ids))
    return (float(np.sum(labels[order[:k]]) / np.sum(labels)), float(average_precision_score(labels, scores)))


def select_weight(labels, baseline, signal, ids, weights):
    # Khi kết quả bằng nhau, ưu tiên phương án ít phụ thuộc hơn vào tín hiệu đang thử nghiệm.
    return max(weights, key=lambda weight: (*rank_key(labels, (1-weight)*baseline + weight*signal, ids), -weight))


def retrieval_scores(index, rows, ids, groups, k):
    started = perf_counter()
    scores = np.array([index.score(row, sample_id, group, k)
                       for row, sample_id, group in zip(rows, ids, groups, strict=True)])
    return scores, (perf_counter() - started) * 1000


def llm_scores(client, rows, ids, groups, baseline, index, k, namespace, retrieval):
    if not retrieval and client.shared_current_cache:
        # Lời nhắc không chứa trạng thái của mô hình đã huấn luyện hay hệ truy xuất, nên có thể dùng lại kết quả cho sự kiện giống hệt nhau.
        namespace = "current-only/" + digest(sorted(rows[0]))
    def finish(item, signal):
        row, sample_id, group, fallback = item
        if signal.get("httpStatus") in {401, 403, 429}:
            raise ProviderUnavailable("Provider rejected authentication/quota; do not report fallback-only success")
        if signal.get("finishReason") == "length":
            raise ProviderUnavailable("Truncated provider output; fix generation capacity before scoring")
        score = signal["score"] if signal["status"] == "ok" else float(fallback)
        event = {"sampleId": sample_id, "status": signal["status"], "cacheHit": signal["cacheHit"],
                          "requestId": signal.get("requestId"),
                          "errorType": signal.get("errorType"), "finishReason": signal.get("finishReason"),
                          "elapsedMs": signal["elapsedMs"], "inputTokens": signal.get("inputTokens"),
                          "outputTokens": signal.get("outputTokens"),
                          "evidenceIds": signal["value"].get("evidenceIds", [])
                          if isinstance(signal.get("value"), dict) else []}
        return score, event
    def score_batch(batch):
        contexts = [evidence_context(row, index.retrieve(row, sample_id, group, k) if retrieval else [])
                    for row, sample_id, group, _ in batch]
        signals = client.signal_batch(contexts, namespace) if client.batch_size > 1 else [client.signal(contexts[0], namespace)]
        return [finish(item, signal) for item, signal in zip(batch, signals, strict=True)]
    items = list(zip(rows, ids, groups, baseline, strict=True))
    batches = [items[i:i+client.batch_size] for i in range(0, len(items), client.batch_size)]
    scored = []
    if client.workers > 1:
        with ThreadPoolExecutor(max_workers=client.workers) as executor:
            waiting = deque(executor.submit(score_batch, batch) for batch in batches[:client.workers])
            remaining = iter(batches[client.workers:])
            while waiting:
                scored.extend(waiting.popleft().result())
                next_item = next(remaining, None)
                if next_item is not None:
                    waiting.append(executor.submit(score_batch, next_item))
                if len(scored) % 128 == 0:
                    print(f"LLM queries={len(scored)}/{len(items)} calls={client.calls} cacheHits={client.cache_hits}", flush=True)
    else:
        for batch in batches:
            scored.extend(score_batch(batch))
    return np.array([score for score, _ in scored]), [event for _, event in scored]


# Tín hiệu LLM và trọng số kết hợp được chọn trong fold để tập test chỉ dùng cho đánh giá cuối.
def run_fold(samples, manifest, fold, protocol, config, client=None):
    seed = config["seed"] + 100 * (fold.number + 1)
    feature_set = config["feature_set_by_protocol"][protocol]
    all_values = features(samples, feature_set)
    groups = evaluation_groups(samples, manifest["sourceGroups"], protocol)
    ids = np.array([sample.sample_id for sample in samples])
    labels = np.array([sample.label for sample in samples])
    values = [all_values[i] for i in fold.fitting]
    y, fitting_ids, fitting_groups = labels[fold.fitting], ids[fold.fitting], groups[fold.fitting]
    query_indices = np.concatenate([fold.calibration, fold.threshold, fold.test])
    queries = [all_values[i] for i in query_indices]
    query_ids, query_groups = ids[query_indices], groups[query_indices]
    n_cal, n_threshold = len(fold.calibration), len(fold.threshold)
    score_parts = (slice(0, n_cal), slice(n_cal, n_cal+n_threshold), slice(n_cal+n_threshold, None))
    ks = config["neighbors"]
    oof_base = np.full(len(values), np.nan)
    oof_neighbors = {k: np.full(len(values), np.nan) for k in ks}
    oof_llm = {mode: np.full(len(values), np.nan) for mode in ("current", "retrieved")}
    inner_states = []
    telemetry = []
    for inner_number, (train, validation) in enumerate(fold.inner):
        train_values, validation_values = [values[i] for i in train], [values[i] for i in validation]
        base, _ = predict(train_values, y[train], validation_values, config, seed+inner_number)
        oof_base[validation] = base
        index = CaseIndex(train_values, fitting_ids[train], y[train], fitting_groups[train])
        for k in ks:
            oof_neighbors[k][validation], _ = retrieval_scores(
                index, validation_values, fitting_ids[validation], fitting_groups[validation], k)
        inner_states.append((train, validation, index))
    if not np.isfinite(oof_base).all():
        raise ValueError("Incomplete fitting cross-fit coverage")
    k = max(ks, key=lambda k: (*rank_key(y, oof_neighbors[k], fitting_ids), -k))
    weight = select_weight(y, oof_base, oof_neighbors[k], fitting_ids, config["fusion_weights"])
    base, base_ms = predict(values, y, queries, config, seed)
    index = CaseIndex(values, fitting_ids, y, fitting_groups)
    neighbors, retrieval_ms = retrieval_scores(index, queries, query_ids, query_groups, k)
    methods = {"catboost": base, "retrieval": neighbors, "catboost_retrieval": (1-weight)*base + weight*neighbors}
    settings = {"featureSet": feature_set, "neighbors": k, "retrievalWeight": weight,
                "catboostQueryBatchMs": base_ms, "retrievalQueryBatchMs": retrieval_ms,
                "innerRetrievalAP": {str(key): float(average_precision_score(y, score))
                                     for key, score in oof_neighbors.items()}}

    # Phương án đối chứng ngoại tuyến dùng không gian tìm kiếm giới hạn đã khai báo trước và được báo cáo riêng với kết quả do LLM sinh.
    proposals = list(config["offline_transforms"])
    llm_proposals = []
    if client:
        context = {"availableTransforms": sorted(TRANSFORMS), "featureSet": feature_set,
                   "fittingRows": len(y), "fittingPositiveCount": int(sum(y)),
                   "crossFitAP": float(average_precision_score(y, oof_base)),
                   "features": sorted(values[0])}
        proposed = client.complete("Select useful fraud features from the allowlisted transforms. "
                                   "Return only JSON {\"transforms\": [names]}. Do not generate code.",
                                   context, f"{protocol}/{fold.number}/proposal", max_output=128)
        if proposed["status"] == "ok":
            try:
                llm_proposals = validate_proposals(proposed["value"])
            except ValueError:
                settings["proposalStatus"] = "invalid_schema"
        settings.setdefault("proposalStatus", proposed["status"])
        if not llm_proposals:
            methods["llm_feature_search"] = base
            settings["llm_feature_search"] = {"selectedTransform": None, "fallback": "invalid_or_failed_proposal"}
    candidate_results, candidate_queries = {}, {}
    for name in sorted(set(proposals + llm_proposals)):
        if name not in TRANSFORMS:
            raise ValueError("Unknown configured transform")
        candidate_oof = np.full(len(y), np.nan)
        transformed = transform(values, name)
        for inner_number, (train, validation) in enumerate(fold.inner):
            candidate_oof[validation], _ = predict([transformed[i] for i in train], y[train],
                                                   [transformed[i] for i in validation], config, seed+inner_number)
        candidate_results[name] = {"averagePrecision": float(average_precision_score(y, candidate_oof)),
                                  "rankKey": rank_key(y, candidate_oof, fitting_ids)}
        candidate_queries[name] = transformed

    for method_name, candidates in (("offline_feature_search", proposals), ("llm_feature_search", llm_proposals)):
        if not candidates:
            continue
        # Đưa đường cơ sở nguyên gốc vào so sánh để có thể giữ lại khi ứng viên cho kết quả kém hơn.
        options = [None, *candidates]
        selected = max(options, key=lambda name: rank_key(y, oof_base, fitting_ids) if name is None
                       else candidate_results[name]["rankKey"])
        settings[method_name] = {"selectedTransform": selected, "candidates": candidates,
                                 "selection": "fitting cross-fit recall@10%, then AP; ties baseline first"}
        methods[method_name] = base if selected is None else predict(
            candidate_queries[selected], y, transform(queries, selected), config, seed)[0]
    settings["featureCandidates"] = candidate_results

    if client:
        for inner_number, (train, validation, inner_index) in enumerate(inner_states):
            for mode in oof_llm:
                scores, events = llm_scores(client, [values[i] for i in validation], fitting_ids[validation],
                                           fitting_groups[validation], oof_base[validation], inner_index, k,
                                           f"{protocol}/{fold.number}/inner{inner_number}/{mode}", mode == "retrieved")
                oof_llm[mode][validation] = scores
                telemetry.extend({**event, "partition": "fitting_oof", "mode": mode} for event in events)
        full_llm = {}
        for mode in oof_llm:
            blocks, events = [], []
            # Tách riêng các lô hiệu chỉnh, chọn ngưỡng và kiểm thử. Ngay cả đặc trưng truy vấn cũng chỉ dùng dữ liệu cùng tập.
            for partition_name, part in zip(("calibration", "threshold", "test"), score_parts, strict=True):
                block, block_events = llm_scores(client, queries[part], query_ids[part], query_groups[part], base[part], index, k,
                                                f"{protocol}/{fold.number}/{partition_name}/{mode}", mode == "retrieved")
                blocks.append(block)
                events.extend({**event, "queryPartition": partition_name} for event in block_events)
            scores = np.concatenate(blocks)
            full_llm[mode] = scores
            methods["llm_"+mode] = scores
            telemetry.extend({**event, "partition": "outer_queries", "mode": mode} for event in events)
            llm_weight = select_weight(y, oof_base, oof_llm[mode], fitting_ids, config["fusion_weights"])
            methods["catboost_llm_"+mode] = (1-llm_weight)*base + llm_weight*scores
            settings[mode+"LlmWeight"] = llm_weight
        # Chỉ dùng dự đoán ngoài phần chia (OOF) của tập huấn luyện để chọn ngưỡng định tuyến và cách kết hợp điểm.
        routing_results = []
        for rate in config["routing_rates"]:
            boundary = float(np.quantile(abs(oof_base - 0.5), rate))
            routed = abs(oof_base-0.5) <= boundary
            signal = np.where(routed, oof_llm["retrieved"], oof_base)
            routed_weight = select_weight(y, oof_base, signal, fitting_ids, config["fusion_weights"])
            routing_results.append((rank_key(y, (1-routed_weight)*oof_base+routed_weight*signal, fitting_ids),
                                    -rate, boundary, routed_weight))
        _, negative_rate, boundary, routed_weight = max(routing_results)
        route = abs(base-0.5) <= boundary
        methods["catboost_llm_routed"] = (1-routed_weight)*base + routed_weight*np.where(route, full_llm["retrieved"], base)
        settings["routing"] = {"targetRate": -negative_rate, "boundary": boundary, "weight": routed_weight,
                               "testRoutedCount": int(sum(route[score_parts[2]])),
                               "costCaveat": "Counterfactual routing: full signals were collected; no measured API savings."}
    else:
        settings["llmStatus"] = "not_run_missing_or_disabled_endpoint; no synthetic LLM scores"

    reports, predictions = [], []
    test_samples = [samples[i] for i in fold.test]
    for name, scores in methods.items():
        if not np.isfinite(scores).all():
            raise ValueError("Nonfinite method score")
        cal, threshold_raw, test_raw = (scores[part] for part in score_parts)
        calibrator = SigmoidCalibrator().fit(cal, labels[fold.calibration])
        variants = {"raw_rank": (threshold_raw, test_raw),
                    "sigmoid": (calibrator.probability(threshold_raw), calibrator.probability(test_raw))}
        for variant, (threshold_score, test_score) in variants.items():
            thresholds = {policy: select_threshold(labels[fold.threshold], threshold_score, policy, config)
                          for policy in config["threshold_policies"]}
            metrics = evaluate(test_samples, test_score, thresholds)
            if variant == "raw_rank":
                # Điểm thứ bậc, điểm làm trơn và điểm kết hợp đều chưa được hiệu chỉnh thành xác suất.
                metrics.pop("probabilityQuality")
            reports.append({"protocol": protocol, "fold": fold.number, "method": name, "variant": variant,
                            "metrics": metrics, "sigmoidSlope": float(calibrator.model.coef_[0, 0])})
            order = sorted(range(len(test_score)), key=lambda i: (-float(test_score[i]), test_samples[i].sample_id))
            ranks = {index: rank+1 for rank, index in enumerate(order)}
            for i, sample in enumerate(test_samples):
                predictions.append({"protocol": protocol, "fold": fold.number, "method": name, "variant": variant,
                                    "sampleId": sample.sample_id, "label": sample.label, "score": float(test_score[i]),
                                    "rank": ranks[i], "top10": int(ranks[i] <= math.ceil(.1*len(test_score))),
                                    "budgetThreshold": thresholds["review_budget"],
                                    "budgetPrediction": int(test_score[i] >= thresholds["review_budget"])})
    return {"settings": settings, "reports": reports, "predictions": predictions, "telemetry": telemetry}


def summary(reports, predictions):
    rows = []
    keys = sorted({(row["protocol"], row["method"], row["variant"]) for row in reports})
    for protocol, method, variant in keys:
        selected = [row for row in reports if (row["protocol"], row["method"], row["variant"]) == (protocol, method, variant)]
        metrics = [row["metrics"] for row in selected]
        predicted = [row for row in predictions if (row["protocol"], row["method"], row["variant"]) == (protocol, method, variant)]
        row = {"protocol": protocol, "method": method, "variant": variant, "folds": len(selected),
               "meanAP": float(np.mean([metric["averagePrecision"] for metric in metrics])),
               "meanRecallAt10": float(np.mean([next(b for b in metric["reviewBudgets"] if b["budgetFraction"] == .1)["recall"] for metric in metrics])),
               "totalTPAt10": sum(p["top10"]*p["label"] for p in predicted),
               "totalReviewsAt10": sum(p["top10"] for p in predicted),
               "meanBrier": float(np.mean([metric["probabilityQuality"]["brierScore"] for metric in metrics])) if variant == "sigmoid" else None}
        rows.append(row)
    return rows


def verify_run(output):
    inventory = json.loads((output / "sha256sums.json").read_text())
    for relative, checksum in inventory.items():
        path = (output / relative).resolve()
        if not path.is_relative_to(output.resolve()) or sha256_file(path) != checksum:
            raise ValueError("Artifact checksum mismatch: " + relative)
    protocol = json.loads((output / "protocol.json").read_text())
    for name, checksum in protocol["sourceHashes"].items():
        if sha256_file(output / "source" / name) != checksum:
            raise ValueError("Archived source differs from frozen protocol")
    for name, version in protocol["versions"].items():
        if importlib.metadata.version(name) != version:
            raise ValueError("Verification environment differs: " + name)
    predictions = json.loads((output / "predictions.json").read_text())
    reports = json.loads((output / "fold_metrics.json").read_text())
    expected = set(protocol["sampleIds"])
    manifest = json.loads((output / "dataset_manifest.json").read_text())
    for setting in protocol["config"]["protocols"]:
        for fold in protocol["splits"][setting]:
            parts = [fold[name] for name in ("fitting", "calibration", "threshold", "test")]
            for i, left in enumerate(parts):
                for right in parts[i+1:]:
                    if set(left["sampleIds"]) & set(right["sampleIds"]):
                        raise ValueError("Partition sample leakage")
                    if {manifest["sourceGroups"][key] for key in left["sampleIds"]} & {
                            manifest["sourceGroups"][key] for key in right["sampleIds"]}:
                        raise ValueError("Partition source leakage")
                    if setting == "unseen_site" and set(left["sites"]) & set(right["sites"]):
                        raise ValueError("Partition site leakage")
        method_keys = {(row["method"], row["variant"]) for row in predictions if row["protocol"] == setting}
        expected_methods = {"catboost", "retrieval", "catboost_retrieval", "offline_feature_search"}
        if protocol["liveLlm"]:
            expected_methods |= {"llm_current", "llm_retrieved", "catboost_llm_current", "catboost_llm_retrieved",
                                 "catboost_llm_routed", "llm_feature_search"}
        if method_keys != {(name, variant) for name in expected_methods for variant in ("raw_rank", "sigmoid")}:
            raise ValueError("Missing planned method predictions")
        for method, variant in method_keys:
            rows = [row for row in predictions if (row["protocol"], row["method"], row["variant"]) == (setting, method, variant)]
            if len(rows) != len(expected) or {row["sampleId"] for row in rows} != expected:
                raise ValueError("Incomplete OOF coverage")
            for row in rows:
                fold = protocol["splits"][setting][row["fold"]]
                if row["sampleId"] not in fold["test"]["sampleIds"]:
                    raise ValueError("Prediction is not in its outer test")
                if row["label"] != protocol["labels"][row["sampleId"]]:
                    raise ValueError("Label mismatch")
                if row["budgetPrediction"] != int(row["score"] >= row["budgetThreshold"]):
                    raise ValueError("Threshold mismatch")
    for report in reports:
        rows = [row for row in predictions if all(row[key] == report[key] for key in ("protocol", "fold", "method", "variant"))]
        if not rows or not math.isclose(average_precision_score([r["label"] for r in rows], [r["score"] for r in rows]), report["metrics"]["averagePrecision"]):
            raise ValueError("AP export mismatch")
        order = sorted(rows, key=lambda r: (-r["score"], r["sampleId"]))
        for rank, row in enumerate(order, 1):
            if row["rank"] != rank or row["top10"] != int(rank <= math.ceil(.1*len(rows))):
                raise ValueError("Ranking mismatch")
    actual = summary(reports, predictions)
    if actual != json.loads((output / "metrics.json").read_text()):
        raise ValueError("Summary mismatch")
    write_json(output / "validation.json", {"passed": True, "predictions": len(predictions),
                                           "methods": len(actual), "checkedArtifacts": len(inventory)})
    return {"passed": True, "predictions": len(predictions), "variants": len(actual)}


# Đóng băng nguồn và phân vùng trước khi chạy để các kết quả so sánh dùng cùng giao thức.
def run(config_path, live=False, plan_only=False):
    config = yaml.safe_load(config_path.read_text())
    samples, manifest = audited_samples(Path(config["source_path"]), Path(config["snapshot_path"]))
    splits = {name: make_folds(samples, config, name, manifest["sourceGroups"]) for name in config["protocols"]}
    source_names = ["llm_experiments.py", "llm_evidence.py", "llm_candidates.py", "llm_temporal.py", "experiments.py", "experiment_data.py",
                    "experiment_models.py", "dataset.py", "business_report.py", "import_digital_advertising.py"]
    versions = {name: importlib.metadata.version(name) for name in ("numpy", "scikit-learn", "catboost", "pandas", "pyyaml")}
    protocol = {"config": config, "liveLlm": live, "python": platform.python_version(), "versions": versions,
                "sourceHashes": {name: sha256_file(Path(__file__).with_name(name)) for name in source_names},
                "sourceSha256": sha256_file(Path(config["source_path"])),
                "snapshotSha256": sha256_file(Path(config["snapshot_path"])),
                "sampleIds": [sample.sample_id for sample in samples],
                "labels": {sample.sample_id: sample.label for sample in samples},
                "splits": {name: fold_manifest(folds, samples) for name, folds in splits.items()}}
    # Xác thực thông tin truy cập dịch vụ trước khi tạo lần chạy. Khóa không xuất hiện trong giao thức hay tệp kết quả.
    client = EvidenceClient(Path(config["cache_root"]), **config["llm_budget"]) if live and not plan_only else None
    if client:
        protocol["llmModel"] = client.model
        protocol["llmEndpointHash"] = digest(client.base_url)
    output = Path(config["output_root"]) / (config["protocol_version"] + "-" + digest(protocol)[:12])
    output.mkdir(parents=True, exist_ok=True)
    if client:
        if not (output / "llm-budget.json").exists():
            for parent_path in config.get("budget_inherit_ledgers", []):
                parent = Path(parent_path)
                candidates = [json.loads(path.read_text()) for path in (parent, parent.with_suffix(".tmp")) if path.exists()]
                saved = max(candidates, key=lambda item: (item["calls"], item["reservedTokenUpperBound"], item.get("chargeUpperBoundUsd", 0)))
                client.calls += saved["calls"]
                client.reserved_tokens += saved["reservedTokenUpperBound"]
                client.input_tokens += saved["inputTokensReported"]
                client.output_tokens += saved["outputTokensReported"]
                client.cost_upper_bound += saved.get("chargeUpperBoundUsd", 0.0)
        client.bind_ledger(output / "llm-budget.json")
        client._save_ledger()
    write_json(output / "protocol.json", protocol)
    write_json(output / "dataset_manifest.json", manifest)
    source_dir = output / "source"
    source_dir.mkdir(exist_ok=True)
    for name in source_names:
        (source_dir / name).write_bytes(Path(__file__).with_name(name).read_bytes())
    (output / "config.yaml").write_bytes(config_path.read_bytes())
    calls_upper_bound = sum(2 * (len(fold.fitting)+len(fold.calibration)+len(fold.threshold)+len(fold.test)) + 1
                            for folds in splits.values() for fold in folds)
    print(json.dumps({"runDir": str(output), "rows": len(samples), "live": live,
                      "uncachedLiveCallsUpperBound": calls_upper_bound,
                      "configuredCallCap": config["llm_budget"]["max_calls"]}), flush=True)
    if plan_only:
        write_json(output / "status.json", {"status": "planned", "liveLlm": live})
        return output
    if (output / "validation.json").exists():
        verify_run(output)
        print("Existing complete run verified; no repeated scoring", flush=True)
        return output
    write_json(output / "status.json", {"status": "running", "liveLlm": live})
    reports, predictions, telemetry, settings = [], [], [], []
    try:
        with threadpool_limits(limits=1):
            for name, folds in splits.items():
                for fold in folds:
                    print(f"RUN {name} fold={fold.number}", flush=True)
                    checkpoint = output / f"{name}-{fold.number}.json"
                    checksum = checkpoint.with_suffix(".sha256")
                    if checkpoint.exists() and checksum.exists() and checksum.read_text().strip() == sha256_file(checkpoint):
                        result = json.loads(checkpoint.read_text())
                    else:
                        started = perf_counter()
                        result = run_fold(samples, manifest, fold, name, config, client)
                        result["settings"]["foldWallSeconds"] = perf_counter()-started
                        write_json(checkpoint, result)
                        checksum.write_text(sha256_file(checkpoint)+"\n")
                    reports.extend(result["reports"])
                    predictions.extend(result["predictions"])
                    telemetry.extend({"protocol": name, "fold": fold.number, **row} for row in result["telemetry"])
                    settings.append({"protocol": name, "fold": fold.number, **result["settings"]})
    except Exception as error:
        write_json(output / "status.json", {"status": "incomplete", "errorType": type(error).__name__,
                                            "completedFolds": len(settings), "llmAccounting": client.accounting() if client else None})
        raise
    rows = summary(reports, predictions)
    for filename, value in (("fold_metrics.json", reports), ("predictions.json", predictions), ("metrics.json", rows),
                            ("settings.json", settings), ("llm_telemetry.json", telemetry)):
        write_json(output / filename, value)
    write_csv(output / "summary.csv", rows)
    write_csv(output / "predictions.csv", predictions)
    write_json(output / "status.json", {"status": "complete", "liveLlm": live,
                                        "llmAccounting": client.accounting() if client else None,
                                        "skipped": [] if live else ["live_llm_scoring", "llm_feature_proposals"],
                                        "temporalStatus": "primitives_tested_only; Times_has_no_valid_history"})
    lines = ["# Case retrieval / LLM experiment", "", "Offline Times benchmark; not temporal or production validation.", "",
             f"Live LLM: {live}. Fixed CatBoost parameters; do not compare as a paired improvement over tuned historical runs.", "",
             "| Protocol | Method | Variant | AP | Recall@10% | TP / reviews |", "|---|---|---|---:|---:|---:|"]
    for row in rows:
        lines.append(f"| {row['protocol']} | {row['method']} | {row['variant']} | {row['meanAP']:.4f} | "
                     f"{row['meanRecallAt10']:.4f} | {row['totalTPAt10']} / {row['totalReviewsAt10']} |")
    (output / "report.md").write_text("\n".join(lines)+"\n", encoding="utf-8")
    inventory = {str(path.relative_to(output)).replace("\\", "/"): sha256_file(path)
                 for path in output.rglob("*") if path.is_file() and path.name not in {"sha256sums.json", "validation.json"}}
    write_json(output / "sha256sums.json", inventory)
    print(json.dumps(verify_run(output)), flush=True)
    return output


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--config", type=Path, default=Path("src/Services/FraudPython/training/configs/experiments_llm_times_v1.yaml"))
    parser.add_argument("--live", action="store_true", help="Call the configured endpoint; no mock scores")
    parser.add_argument("--plan-only", action="store_true")
    parser.add_argument("--verify", type=Path)
    args = parser.parse_args()
    if args.verify:
        print(json.dumps(verify_run(args.verify)))
    else:
        run(args.config, args.live, args.plan_only)


if __name__ == "__main__":
    main()
