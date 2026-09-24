import sys
from datetime import datetime, timedelta, timezone
from pathlib import Path
from uuid import uuid4

import pytest

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "src/Services/FraudPython/shared"))
sys.path.insert(0, str(ROOT / "src/Services/FraudPython/training"))

from fraud_shared.ml.decision_policy import DecisionPolicyEngine
from fraud_shared.ml.drift import population_stability_index
from fraud_shared.ml.feature_schema import FEATURE_NAMES, FORBIDDEN_FEATURES, build_model_features
from fraud_shared.ml.model_loader import ModelScore
from fraud_shared.models import FraudDecisionPolicy, FraudEvaluationRequest
from fraud_training.dataset import TrainingSample
from fraud_training.split import temporal_split


def _request() -> FraudEvaluationRequest:
    return FraudEvaluationRequest(
        objectType="Conversion",
        objectId=uuid4(),
        orderAmount=1_500_000,
        occurredAt="2026-09-24T01:30:00Z",
        metadata={"source": "Ads", "currency": "VND", "browser": "Chrome"},
        features={"ip_conversion_count_5m": 4, "signature_valid": True},
    )


def _policy(*, auto_action: bool = False, kill_switch: bool = True) -> FraudDecisionPolicy:
    return FraudDecisionPolicy(
        policyId=uuid4(), version=3, status="Active", reviewThreshold=0.6, blockThreshold=0.9,
        canaryPercentage=100, autoActionEnabled=auto_action, killSwitchEnabled=kill_switch,
        maxAutoActionsPerHour=10 if auto_action else 0, segmentThresholds={},
        createdAt="2026-09-24T00:00:00Z",
    )


class _PolicyProvider:
    def __init__(self, policy: FraudDecisionPolicy) -> None:
        self.policy = policy

    def load_active_policy(self) -> FraudDecisionPolicy:
        return self.policy


def _score(mode: str, probability: float) -> ModelScore:
    return ModelScore(uuid4(), "1.0.0", probability, probability * 100, mode, 2.0, {})


def test_serving_feature_schema_is_fixed_and_excludes_labels() -> None:
    features = build_model_features(_request())

    assert set(features) == set(FEATURE_NAMES)
    assert not set(features).intersection(FORBIDDEN_FEATURES)


def test_shadow_prediction_never_changes_business_decision() -> None:
    decision = DecisionPolicyEngine(_PolicyProvider(_policy())).decide(_request(), False, _score("Shadow", 0.99))

    assert decision.action.value == "Allow"
    assert decision.model_applied is False


def test_kill_switch_suppresses_block_recommendation() -> None:
    engine = DecisionPolicyEngine(_PolicyProvider(_policy(auto_action=False, kill_switch=True)))

    decision = engine.decide(_request(), False, _score("Active", 0.99))

    assert decision.action.value == "Review"
    assert decision.reason_code == "policy:block-suppressed"


def test_guarded_policy_can_emit_block_recommended_without_executing_it() -> None:
    engine = DecisionPolicyEngine(_PolicyProvider(_policy(auto_action=True, kill_switch=False)))

    decision = engine.decide(_request(), False, _score("Active", 0.99))

    assert decision.action.value == "BlockRecommended"


def test_population_stability_index_detects_shift() -> None:
    stable = population_stability_index([0.5, 0.5], [0.1, 0.2, 0.6, 0.8], [0.0, 0.5, 1.0])
    shifted = population_stability_index([0.5, 0.5], [0.1, 0.2, 0.3, 0.4], [0.0, 0.5, 1.0])

    assert stable == pytest.approx(0.0)
    assert shifted > 0.25


def test_temporal_split_has_no_overlap_and_preserves_order() -> None:
    start = datetime(2026, 1, 1, tzinfo=timezone.utc)
    samples = [TrainingSample(str(index), start + timedelta(minutes=index), index % 2, {"x": float(index)}) for index in range(200)]

    splits = temporal_split(samples)
    partitions = [splits.train, splits.validation, splits.calibration, splits.threshold, splits.test]

    assert sum(map(len, partitions)) == len(samples)
    assert all(left[-1].event_time < right[0].event_time for left, right in zip(partitions, partitions[1:]))
    assert len({item.sample_id for part in partitions for item in part}) == len(samples)
