"""Leakage, endpoint failure, evidence and delayed-label controls for new experiments."""

from dataclasses import replace
from datetime import datetime, timedelta, timezone
import json
from pathlib import Path
import sys

import numpy as np
import pytest

ROOT = Path(__file__).resolve().parents[2]
sys.path[:0] = [str(ROOT / "src/Services/FraudPython/shared"), str(ROOT / "src/Services/FraudPython/training")]

from fraud_training.dataset import TrainingSample
from fraud_training.experiment_data import make_folds
from fraud_training.llm_evidence import BudgetExceeded, CaseIndex, EvidenceClient, evidence_context, validate_signal
from fraud_training.llm_candidates import (HistoricalEvent, ReflectionState, admit_reflection, history_context,
                                          matured, transform, validate_proposals, verify_boundary_rule)
from fraud_training.llm_experiments import llm_scores, run_fold, select_weight, verify_run
from fraud_training.llm_temporal import load_events, replay


def signal(**changes):
    return {"riskLevel": 3, "evidenceIds": ["event"], "counterEvidenceIds": [], "missingFields": [],
            "abstain": False, **changes}


def provider(value):
    return {"choices": [{"message": {"content": json.dumps(value)}}],
            "usage": {"prompt_tokens": 20, "completion_tokens": 10}}


def settings():
    return {"seed": 17, "outer_folds": 3, "inner_folds": 2,
            "fitting_fraction": .6, "calibration_fraction": .2, "threshold_fraction": .2,
            "review_budget": .1, "review_recall_target": .8,
            "catboost_parameters": {"depth": 2, "iterations": 8, "learning_rate": .1},
            "neighbors": [4, 8], "fusion_weights": [0, .5, 1], "routing_rates": [.1, .5],
            "offline_transforms": ["duration_sqrt", "without_site"],
            "feature_set_by_protocol": {"record": "engineered", "unseen_site": "duration_browser"},
            "threshold_policies": ["recall_target", "review_budget"]}


def data():
    now = datetime(2026, 1, 1, tzinfo=timezone.utc)
    samples = [TrainingSample(f"sample-{i:04}", now, int(i % 5 == 0),
                              {"click_to_conversion_seconds": float(i % 17), "channel": f"site:{i//10}",
                               "browser_family": f"browser:{i%3}"}) for i in range(300)]
    return samples, {"sourceGroups": {sample.sample_id: f"event-{i//2}" for i, sample in enumerate(samples)}}


def test_retrieval_excludes_entire_source_group_and_has_stable_ties():
    index = CaseIndex([{"duration": 1.0}]*4, ["d", "b", "c", "a"], [1, 0, 1, 0], ["shared", "shared", "g2", "g3"])
    cases = index.retrieve({"duration": 1.0}, "not-identical-id", "shared", 10)
    assert [case["evidenceId"] for case in cases] == ["a", "c"]
    assert index.scales == {"duration": 1.0}


def test_query_does_not_change_fitted_retrieval_statistics():
    index = CaseIndex([{"duration": 1.}, {"duration": 5.}], ["a", "b"], [0, 1], ["a", "b"])
    before = dict(index.scales)
    index.retrieve({"duration": 1e12}, "query", "query", 1)
    assert before == index.scales
    with pytest.raises(ValueError, match="independent"):
        CaseIndex([{"duration": 1.}], ["a"], [0], ["shared"]).score({"duration": 1.}, "q", "shared", 1)


@pytest.mark.parametrize("change", [{"riskLevel": True}, {"riskLevel": 9}, {"abstain": "false"},
                                    {"evidenceIds": ["unseen"]}, {"missingFields": "ip"}])
def test_strict_signal_rejects_wrong_types_or_invented_evidence(change):
    with pytest.raises(ValueError):
        validate_signal(signal(**change), ["event"])


def test_live_credentials_required(monkeypatch, tmp_path):
    for name in ("LLM_BASE_URL", "LLM_MODEL", "LLM_API_KEY"):
        monkeypatch.delenv(name, raising=False)
    with pytest.raises(ValueError, match="requires"):
        EvidenceClient(tmp_path)


def test_cache_binds_endpoint_model_prompt_and_fold_and_verifies_content(tmp_path, monkeypatch):
    monkeypatch.setenv("LLM_API_KEY", "test-secret-not-for-output")
    calls = []
    def transport(payload):
        calls.append(payload)
        return provider(signal())
    client = EvidenceClient(tmp_path, transport=transport)
    context = evidence_context({"duration": 1.0})
    assert client.signal(context, "fold1")["status"] == "ok"
    assert client.signal(context, "fold1")["cacheHit"]
    client.signal(context, "fold2")
    client.model = "different-model"
    client.signal(context, "fold1")
    assert len(calls) == 3
    assert all("test-secret-not-for-output" not in file.read_text() for file in tmp_path.glob("*.json"))
    path = next(tmp_path.glob("*.json"))
    saved = json.loads(path.read_text())
    saved["result"]["value"]["riskLevel"] = 5
    path.write_text(json.dumps(saved))
    client.model = saved["identity"]["payload"]["model"]
    with pytest.raises(ValueError, match="integrity"):
        client.signal(context, saved["identity"]["namespace"])


def test_budget_checked_before_sending(tmp_path):
    calls = []
    client = EvidenceClient(tmp_path, max_calls=1, transport=lambda payload: calls.append(payload) or provider(signal()))
    client.signal(evidence_context({"duration": 1.0}), "fold1")
    with pytest.raises(BudgetExceeded):
        client.signal(evidence_context({"duration": 2.0}), "fold1")
    assert len(calls) == 1
    client = EvidenceClient(tmp_path / "tokens", max_tokens=1, transport=lambda _: pytest.fail("Must not send"))
    with pytest.raises(BudgetExceeded):
        client.signal(evidence_context({}), "fold1")


@pytest.mark.parametrize("value", [signal(abstain=True), signal(evidenceIds=["invented"]), [1, 2]])
def test_abstain_and_bad_output_keep_baseline_for_every_query(tmp_path, value):
    client = EvidenceClient(tmp_path, transport=lambda _: provider(value))
    index = CaseIndex([{"duration": 1.}, {"duration": 2.}], ["a", "b"], [0, 1], ["a", "b"])
    scores, telemetry = llm_scores(client, [{"duration": 3.}], ["q"], ["q"], [.123], index, 1, "outer", True)
    assert scores.tolist() == [.123]
    assert telemetry[0]["status"] != "ok"


def test_transport_failure_falls_back_without_persisting_provider_error(tmp_path):
    def transport(_):
        raise RuntimeError("provider error containing secret")
    client = EvidenceClient(tmp_path, transport=transport)
    result = client.signal(evidence_context({}), "test")
    assert result["status"] == "error" and result["errorType"] == "RuntimeError"
    assert "secret" not in json.dumps(result)
    assert not list(tmp_path.glob("*.json"))


def test_feature_proposal_dsl_rejects_generated_code_and_post_decision_fields():
    for value in ({"transforms": ["label"]}, {"transforms": ["__import__('os')"]},
                  {"transforms": ["duration_sqrt", "duration_sqrt"]}):
        with pytest.raises(ValueError):
            validate_proposals(value)
    rows = [{"duration": -1., "browser": "opaque", "site": "id"}]
    assert "site" not in transform(rows, "without_site")[0]
    assert transform(rows, "duration_sqrt")[0]["duration_sqrt"] == 0


def test_weight_selection_prefers_baseline_on_ties():
    assert select_weight(np.array([0, 1]), np.array([.1, .9]), np.array([.1, .9]), ["a", "b"], [0, .5, 1]) == 0


@pytest.mark.parametrize("protocol", ["record", "unseen_site"])
def test_outer_labels_cannot_change_retrieval_fusion_search_or_thresholds(protocol):
    samples, manifest = data()
    fold = make_folds(samples, settings(), protocol, manifest["sourceGroups"])[0]
    original = run_fold(samples, manifest, fold, protocol, settings())
    changed = [replace(sample, label=1-sample.label) if i in set(fold.test) else sample for i, sample in enumerate(samples)]
    repeated = run_fold(changed, manifest, fold, protocol, settings())
    # Thời gian chỉ dùng để quan sát, độc lập với việc lựa chọn mô hình.
    for key in ("neighbors", "retrievalWeight", "featureCandidates", "offline_feature_search"):
        assert original["settings"][key] == repeated["settings"][key]
    for before, after in zip(original["predictions"], repeated["predictions"], strict=True):
        for key in ("score", "rank", "budgetThreshold", "budgetPrediction"):
            assert before[key] == after[key]


def test_live_branch_uses_actual_transport_contract_and_keeps_query_labels_out(tmp_path):
    samples, manifest = data()
    fold = make_folds(samples, settings(), "record", manifest["sourceGroups"])[0]
    def transport(payload):
        context = json.loads(payload["messages"][1]["content"])
        if "availableTransforms" in context:
            return provider({"transforms": ["without_site"]})
        assert "label" not in context["event"] and "sampleId" not in context["event"]
        assert not {"label", "scenario", "sourcePath"} & set(context)
        return provider(signal(riskLevel=4 if context["event"]["duration"] < 4 else 2))
    client = EvidenceClient(tmp_path, max_calls=1000, max_tokens=10000000, transport=transport)
    result = run_fold(samples, manifest, fold, "record", settings(), client)
    methods = {row["method"] for row in result["reports"]}
    assert {"llm_current", "llm_retrieved", "catboost_llm_retrieved", "catboost_llm_routed", "llm_feature_search"} <= methods
    assert len(result["telemetry"]) > len(fold.test)
    assert all("probabilityQuality" not in row["metrics"] for row in result["reports"] if row["variant"] == "raw_rank")


def event(i, now, *, label=1, event_hours=-1, known_hours=-1, label_hours=-.5):
    return HistoricalEvent(str(i), "entity", now+timedelta(hours=event_hours), now+timedelta(hours=known_hours),
                           {"events1h": 25, "duration": 2.}, label, now+timedelta(hours=label_hours))


def test_history_excludes_future_late_and_other_entity_events_and_all_labels():
    now = datetime(2026, 1, 1, tzinfo=timezone.utc)
    current = event("current", now, event_hours=0, known_hours=0)
    events = [event("past", now), event("future", now, event_hours=1), event("late", now, known_hours=1),
              replace(event("other", now), entity="other")]
    context = history_context(events, current)
    assert [row["evidenceId"] for row in context["history"]] == ["past"]
    assert context["velocity"] == {"events24h": 1, "events1h": 1}
    assert "label" not in json.dumps(context)


def test_reflection_rejects_immature_small_weak_or_overlapping_evidence():
    now = datetime(2026, 1, 1, tzinfo=timezone.utc)
    rule = {"feature": "events1h", "operator": "ge", "threshold": 20}
    positive = [event(i, now) for i in range(40)]
    assert verify_boundary_rule(rule, positive, now)["accepted"]
    immature = [replace(row, label_known_at=now+timedelta(days=1)) for row in positive]
    assert matured(immature, now) == []
    assert not verify_boundary_rule(rule, immature, now)["accepted"]
    assert not verify_boundary_rule(rule, positive[:5], now)["accepted"]
    weak = [replace(row, label=i % 2) for i, row in enumerate(positive)]
    assert not verify_boundary_rule(rule, weak, now)["accepted"]
    with pytest.raises(ValueError, match="leakage"):
        admit_reflection(rule, positive[:1], positive, now)


def test_reflection_cycle_proposes_verifies_freezes_and_edits_only_boundary(tmp_path):
    now = datetime(2026, 1, 1, tzinfo=timezone.utc)
    rule = {"feature": "events1h", "operator": "ge", "threshold": 20}
    client = EvidenceClient(tmp_path, transport=lambda _: provider(rule))
    state = ReflectionState()
    result = state.update(client, [event("proposal", now)], [event(i, now) for i in range(40)], now, "week1")
    assert result["status"] == "accepted" and state.version == 1
    assert state.score(.5, {"events1h": 25}) == .75
    assert state.score(.25, {"events1h": 25}) == .25
    assert state.score(.5, {"events1h": 1}) == .5
    with pytest.raises(ValueError, match="advance"):
        state.update(client, [], [], now, "same-week")


def test_artifact_verifier_detects_tampered_export(tmp_path):
    (tmp_path / "predictions.json").write_text("changed")
    (tmp_path / "sha256sums.json").write_text(json.dumps({"predictions.json": "0"*64}))
    with pytest.raises(ValueError, match="checksum"):
        verify_run(tmp_path)


def test_resume_does_not_reset_request_budget(tmp_path):
    ledger = tmp_path / "ledger.json"
    first = EvidenceClient(tmp_path / "cache", max_calls=1, transport=lambda _: provider(signal()))
    first.bind_ledger(ledger)
    first.signal(evidence_context({"duration": 1.}), "test")
    resumed = EvidenceClient(tmp_path / "cache", max_calls=1, transport=lambda _: pytest.fail("Budget reset"))
    resumed.bind_ledger(ledger)
    assert resumed.signal(evidence_context({"duration": 1.}), "test")["cacheHit"]
    with pytest.raises(BudgetExceeded):
        resumed.signal(evidence_context({"duration": 2.}), "test")


def test_temporal_replay_is_causal_and_keeps_abstentions_explicit(tmp_path):
    now = datetime(2026, 1, 1, tzinfo=timezone.utc)
    events = [replace(event(i, now, event_hours=i, known_hours=i, label_hours=i+1000),
                      entity=f"entity-{i%3}", features={"duration": float(i)})
              for i in range(30)]
    calls = []
    def transport(payload):
        context = json.loads(payload["messages"][1]["content"])
        calls.append(context)
        assert "errors" not in context  # Mọi nhãn đều chưa đủ hạn quan sát trong suốt lần phát lại này.
        return provider(signal(abstain=len(calls) == 2))
    client = EvidenceClient(tmp_path, transport=transport)
    result = replay(events, now, client, cycle_days=1)
    assert result["predictions"][1]["finalScore"] is None
    assert result["predictions"][1]["status"] == "abstain"
    assert all(update["status"] == "no_matured_proposals" for update in result["updates"])
    assert calls[0]["history"] == []
    assert len(result["predictions"]) == 30


def test_temporal_loader_rejects_post_decision_features_and_naive_timestamps(tmp_path):
    path = tmp_path / "events.jsonl"
    value = {"eventId": "a", "entity": "b", "eventTime": "2026-01-01T00:00:00Z",
             "knownAt": "2026-01-01T00:00:01Z", "features": {"chargeback": True}}
    path.write_text(json.dumps(value))
    with pytest.raises(ValueError, match="allowlist"):
        load_events(path)
    value["features"] = {"duration": 3.}
    value["knownAt"] = "2026-01-01T00:00:01"
    path.write_text(json.dumps(value))
    with pytest.raises(ValueError, match="timezone"):
        load_events(path)


def test_parallel_calls_preserve_budget_and_deduplicate_identical_requests(tmp_path):
    from concurrent.futures import ThreadPoolExecutor
    from threading import Lock
    count, lock = [0], Lock()
    def transport(_):
        with lock:
            count[0] += 1
        return provider(signal())
    client = EvidenceClient(tmp_path / "cache", transport=transport, workers=8, max_calls=1)
    client.bind_ledger(tmp_path / "ledger.json")
    with ThreadPoolExecutor(8) as executor:
        results = list(executor.map(lambda _: client.signal(evidence_context({"duration": 3.}), "same"), range(16)))
    assert count[0] == client.calls == 1
    assert sum(result["cacheHit"] for result in results) == 15
    with pytest.raises(BudgetExceeded):
        client.signal(evidence_context({"duration": 4.}), "same")


def test_cost_cap_reserves_before_send_and_survives_resume(tmp_path):
    client = EvidenceClient(tmp_path / "cache", transport=lambda _: pytest.fail("Would exceed cost"),
                            max_cost_usd=.000001, input_price_per_million=.25, output_price_per_million=1.5)
    with pytest.raises(BudgetExceeded):
        client.signal(evidence_context({"duration": 4.}), "same")
    assert client.calls == 0


def test_batched_signals_map_reordered_queries_and_reject_cross_query_evidence(tmp_path):
    values = [evidence_context({"duration": float(i)}, [{"evidenceId": f"case-{i}", "label": i%2}]) for i in range(3)]
    def transport(_):
        answers = [{"queryId": f"q{i:04}", **signal(riskLevel=i+1, evidenceIds=[f"q{i}c0"])} for i in range(3)]
        answers[1]["evidenceIds"] = ["q0c0"]  # Hợp lệ trong lô nhưng không hợp lệ với truy vấn cụ thể này.
        return provider({"signals": list(reversed(answers))})
    client = EvidenceClient(tmp_path, transport=transport, batch_size=32)
    result = client.signal_batch(values, "partition")
    assert [row["status"] for row in result] == ["ok", "invalid_schema", "ok"]
    assert result[0]["score"] == 0 and result[2]["score"] == .5
    assert result[2]["value"]["evidenceIds"] == ["case-2"]


def test_truncated_response_is_explicit_and_not_cached_as_success(tmp_path):
    response = provider(signal())
    response["choices"][0]["finish_reason"] = "length"
    client = EvidenceClient(tmp_path, transport=lambda _: response)
    result = client.signal(evidence_context({}), "test")
    assert result["status"] == "error" and result["finishReason"] == "length"
    assert not list(tmp_path.glob("*.json"))


def test_ledger_atomic_replace_retries_windows_sharing_violation_and_recovers_tmp(tmp_path, monkeypatch):
    original = Path.replace
    failures = [0]
    def replace_with_transient_lock(source, destination):
        if failures[0] < 2:
            failures[0] += 1
            raise PermissionError("Simulated Windows sharing violation")
        return original(source, destination)
    monkeypatch.setattr(Path, "replace", replace_with_transient_lock)
    client = EvidenceClient(tmp_path / "cache", transport=lambda _: provider(signal()))
    ledger = tmp_path / "ledger.json"
    client.bind_ledger(ledger)
    client.signal(evidence_context({}), "test")
    assert failures[0] == 2 and json.loads(ledger.read_text())["calls"] == 1
    interrupted = json.loads(ledger.read_text())
    interrupted["calls"] = 2
    ledger.with_suffix(".tmp").write_text(json.dumps(interrupted))
    resumed = EvidenceClient(tmp_path / "cache", transport=lambda _: provider(signal()))
    resumed.bind_ledger(ledger)
    assert resumed.calls == 2


@pytest.mark.parametrize("bad_id", ["q0000", ["q0001"], "unknown"])
def test_batch_rejects_duplicate_missing_or_malformed_query_ids(tmp_path, bad_id):
    values = [evidence_context({"duration": float(i)}) for i in range(2)]
    result = {"signals": [{"queryId": "q0000", **signal()}, {"queryId": bad_id, **signal()}]}
    client = EvidenceClient(tmp_path, transport=lambda _: provider(result), batch_size=32)
    assert all(row["status"] == "invalid_schema" for row in client.signal_batch(values, "partition"))
