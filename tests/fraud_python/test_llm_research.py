"""F1 protocol, executable DSL, temporal causality, and actual RL objective checks."""
import csv
from datetime import datetime, timedelta, timezone
from pathlib import Path
import sys

import numpy as np
import pytest

ROOT = Path(__file__).resolve().parents[2]
sys.path[:0] = [str(ROOT/'src/Services/FraudPython/shared'), str(ROOT/'src/Services/FraudPython/training')]

from fraud_training.llm_research import (f1_threshold, validate_plan, validate_rule, rule_mask,
    escalated, verify_rule, search_agent, save_fold, summarize)
from fraud_training.llm_posttrain import group_advantages, clipped_policy_loss, serialize_row
from fraud_training.llm_temporal_research import commerce_events, temporal_masks
from fraud_training.llm_cached_f1 import CachedOnlyClient, CacheMiss


def test_f1_threshold_matches_bruteforce_ties_and_rejects_invalid():
    from sklearn.metrics import f1_score
    rng = np.random.default_rng(22)
    for _ in range(20):
        y = np.r_[np.zeros(20), np.ones(5)].astype(int)
        scores = np.round(rng.random(25), 1)
        expected = max(np.unique(scores), key=lambda t: (f1_score(y, scores >= t), t))
        assert f1_threshold(y, scores) == expected
    with pytest.raises(ValueError):
        f1_threshold([0, 1], [0, float('nan')])


@pytest.mark.parametrize('change', [{'depth': True}, {'iterations': 999999}, {'feature': '__import__'}, {'reason': 5}])
def test_plan_schema_disallows_code_and_unbounded_parameters(change):
    plan = {'depth': 4, 'iterations': 200, 'l2_leaf_reg': 10, 'feature': 'identity', 'reason': 'test'}
    with pytest.raises(ValueError):
        validate_plan({**plan, **change})


def test_rules_use_conjunction_and_only_escalate():
    rows = [{'duration': 1., 'browser': 'a'}, {'duration': 10., 'browser': 'a'}, {'duration': 1., 'browser': 'b'}]
    rule = {'conditions': [{'feature': 'duration', 'operator': 'le', 'value': 2},
                           {'feature': 'browser', 'operator': 'eq', 'value': 'a'}], 'reason': 'test'}
    assert rule_mask(rule, rows).tolist() == [True, False, False]
    assert escalated([.1, .99, .5], rows, [rule]).tolist() == [.9, .99, .5]
    with pytest.raises(ValueError):
        validate_rule({'conditions': [{'feature': 'label', 'operator': 'eq', 'value': 1}], 'reason': ''}, rows)
    with pytest.raises(ValueError):
        validate_rule({'conditions': [{'feature': 'duration', 'operator': 'le', 'value': float('inf')}], 'reason': ''}, rows)


def test_verifier_rejects_low_support_or_unhelpful_rule():
    rows = [{'duration': float(i)} for i in range(20)]
    y = np.array([1]*10+[0]*10)
    rule = {'conditions': [{'feature': 'duration', 'operator': 'le', 'value': 2}], 'reason': 'test'}
    assert not verify_rule(rule, rows, y, np.linspace(0, 1, 20), [])['accepted']
    rule['conditions'][0]['value'] = 9
    assert verify_rule(rule, rows, y, np.linspace(0, 1, 20), [])['accepted']
    assert not verify_rule(rule, rows, y, y.astype(float), [])['accepted']


def test_group_rl_advantages_and_loss_improve_correct_action():
    import torch
    torch.manual_seed(2)
    logits = torch.nn.Parameter(torch.zeros(2, 2))
    old = torch.log_softmax(logits.detach(), -1)
    actions = torch.tensor([[0, 1, 0, 1], [0, 1, 0, 1]])
    rewards = torch.tensor([[1., -1, 1, -1], [-1., 1, -1, 1]])
    advantages = group_advantages(rewards)
    assert torch.allclose(advantages.mean(-1), torch.zeros(2))
    assert torch.isfinite(group_advantages(torch.ones(2, 4))).all()
    loss, kl = clipped_policy_loss(torch.log_softmax(logits, -1), old, actions, advantages, old)
    loss.backward()
    assert logits.grad[0, 0] < 0 and logits.grad[1, 1] < 0
    assert kl.item() == 0


def test_temporal_history_excludes_simultaneous_and_future(tmp_path):
    path = tmp_path/'events.csv'
    fields = ['user_id', 'device_id', 'signup_time', 'purchase_time', 'class', 'purchase_value', 'browser', 'source', 'age']
    with path.open('w', newline='') as handle:
        writer = csv.DictWriter(handle, fieldnames=fields); writer.writeheader()
        for i, time in enumerate(['2015-01-01 00:10:00', '2015-01-01 00:10:00', '2015-01-01 00:11:00']):
            writer.writerow(dict(user_id=str(i), device_id='same', signup_time='2015-01-01 00:00:00',
                purchase_time=time, **{'class': i%2}, purchase_value=10, browser='a', source='a', age=20))
    events = commerce_events(path, 7)
    assert [e['features']['events1h'] for e in events] == [0, 0, 2]
    assert all(e['labelKnownAt']-e['time'] == timedelta(days=7) for e in events)
    assert all(e['entity'] != 'same' for e in events)


def test_output_reconstructs_f1_and_selects_threshold_outside_test(tmp_path):
    from types import SimpleNamespace
    save_fold(tmp_path, 'record', 0, np.array([1, 0]), ['a', 'b'], {'x': np.array([.6, .8])},
              np.array([0, 1]), {'x': np.array([.1, .5])}, {})
    result = summarize(tmp_path, {'record': [SimpleNamespace(number=0)]})
    assert result[0]['pooledF1'] == pytest.approx(2/3)
    assert result[0]['fp'] == 1 and result[0]['tp'] == 1
    # Ngưỡng tối ưu trên tập kiểm thử có thể khác, nhưng các quyết định đã lưu dùng ngưỡng 0,5 của tập phát triển.
    assert result[0]['scopeComplete']


def test_serializer_does_not_add_labels_or_ids():
    assert serialize_row({'duration': 2, 'browser': 'b'}) == (
        'Classify advertising conversion fraud. 0=legitimate, 1=fraud. browser=b, duration=2\nLabel:')


def test_cached_replay_refuses_missing_requests_before_network_or_fallback(tmp_path):
    calls = []
    client = CachedOnlyClient(tmp_path, transport=lambda payload: calls.append(payload))
    with pytest.raises(CacheMiss):
        client.complete('system', {'event': {'duration': 1}}, 'missing')
    assert calls == [] and client.calls == 0


def test_temporal_partitions_exclude_unmatured_labels():
    utc = timezone.utc
    start = datetime(2015, 6, 1, tzinfo=utc)
    times = [datetime(2015, 3, 1, tzinfo=utc), datetime(2015, 3, 30, tzinfo=utc),
             datetime(2015, 4, 1, tzinfo=utc), datetime(2015, 4, 30, tzinfo=utc),
             datetime(2015, 5, 1, tzinfo=utc), datetime(2015, 5, 30, tzinfo=utc), start]
    events = [{'time': time, 'labelKnownAt': time+timedelta(days=7)} for time in times]
    train, development, threshold, test = temporal_masks(events, start)
    assert train == [0] and development == [2] and threshold == [4] and test == [6]
