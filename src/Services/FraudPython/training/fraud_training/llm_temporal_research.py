"""Chronological e-commerce replay with explicitly assumed ingestion/label delay.

Uses real purchase times; device histories contain strictly earlier purchases.
LLM reflects offline over matured errors, not on every request. This scalable
hybrid differs from SR-Fraud's LLM request-time decision agent.
"""
import argparse
from collections import defaultdict, deque
import csv
from datetime import datetime, timedelta, timezone
import hashlib
import json
from pathlib import Path

import numpy as np
import yaml

from .dataset import sha256_file
from .experiments import decision_metrics, write_json
from .llm_evidence import EvidenceClient, digest
from .llm_experiments import predict
from .llm_research import (escalated, f1_threshold, reflection_search, rule_control)


def commerce_events(path, delay_days):
    if delay_days < 1:
        raise ValueError('Label delay must be positive')
    records = []
    with path.open(encoding='utf-8-sig', newline='') as handle:
        for row in csv.DictReader(handle):
            purchase = datetime.fromisoformat(row['purchase_time']).replace(tzinfo=timezone.utc)
            signup = datetime.fromisoformat(row['signup_time']).replace(tzinfo=timezone.utc)
            records.append({'id': hashlib.sha256(row['user_id'].encode()).hexdigest()[:24],
                'entity': hashlib.sha256(row['device_id'].encode()).hexdigest()[:24],
                'time': purchase, 'labelKnownAt': purchase+timedelta(days=delay_days), 'label': int(row['class']),
                'features': {'duration': (purchase-signup).total_seconds(), 'amount': float(row['purchase_value']),
                             'browser': row['browser'], 'channel': row['source'], 'age': float(row['age'])}})
    records.sort(key=lambda row: (row['time'], row['id']))
    histories = defaultdict(deque)
    for event in records:
        history = histories[event['entity']]
        while history and history[0] < event['time']-timedelta(hours=24):
            history.popleft()
        # Dùng bất đẳng thức nghiêm ngặt để các giao dịch đồng thời không bị tính vào lịch sử đã biết.
        earlier = [time for time in history if time < event['time']]
        event['features'].update(events24h=len(earlier), events1h=sum(
            time >= event['time']-timedelta(hours=1) for time in earlier))
        history.append(event['time'])
    if len({row['id'] for row in records}) != len(records):
        raise ValueError('Duplicate commerce transaction')
    return records


# Tách cửa sổ theo thời gian và độ trễ nhãn để train và phản hồi không nhìn trước kết quả tương lai.
def temporal_masks(events, start):
    train_end = datetime(2015, 4, 1, tzinfo=timezone.utc)
    development_end = datetime(2015, 5, 1, tzinfo=timezone.utc)
    train = [i for i, e in enumerate(events) if e['time'] < train_end and e['labelKnownAt'] <= train_end]
    development = [i for i, e in enumerate(events) if train_end <= e['time'] < development_end
                   and e['labelKnownAt'] <= development_end]
    threshold = [i for i, e in enumerate(events) if development_end <= e['time'] < start and e['labelKnownAt'] <= start]
    test = [i for i, e in enumerate(events) if e['time'] >= start]
    if min(map(len, (train, development, threshold, test))) == 0:
        raise ValueError('Insufficient temporal partitions')
    return train, development, threshold, test


def run(config, client):
    output = Path(config['output']) / 'temporal'
    output.mkdir(parents=True, exist_ok=True)
    source = Path(config['temporal_source'])
    events = commerce_events(source, config['label_delay_days'])
    start = datetime.fromisoformat(config['temporal_start'])
    train, development, threshold, test = temporal_masks(events, start)
    identity = {'sourceSha256': sha256_file(source), 'config': config,
        'sourceHashes': {name: sha256_file(Path(__file__).with_name(name)) for name in
                         ['llm_temporal_research.py', 'llm_research.py', 'llm_evidence.py']},
        'assumptions': ['naive source timestamps interpreted as UTC', 'ingestion occurs at purchase time',
                        f'all labels mature after {config["label_delay_days"]} days; not observed adjudication times'],
        'partitions': {key: [events[i]['id'] for i in indices] for key, indices in
                       [('train', train), ('development', development), ('threshold', threshold), ('test', test)]}}
    path = output / 'protocol.json'
    if path.exists() and json.loads(path.read_text()) != identity:
        raise ValueError('Temporal protocol changed: use new output')
    write_json(path, identity)
    write_json(output / 'status.json', {'status': 'running'})
    rows, labels = [e['features'] for e in events], np.array([e['label'] for e in events])
    seed = config['seed']
    query_indices = threshold+test
    static = predict([rows[i] for i in train], labels[train], [rows[i] for i in query_indices], config, seed)[0]
    n = len(threshold)
    boundary = f1_threshold(labels[threshold], static[:n])
    scores = {'static_catboost': static[n:].copy(), 'periodic_catboost': static[n:].copy(),
              'llm_reflection': static[n:].copy(), 'non_llm_rules': static[n:].copy()}
    test_positions = {index: pos for pos, index in enumerate(test)}
    rules, control_rules, updates = [], [], []
    # Cố định dự đoán đường cơ sở cho tập phát triển trước mọi lần rà soát lỗi và chỉ cung cấp khi dữ liệu đã đủ hạn quan sát.
    dev_scores = predict([rows[i] for i in train], labels[train], [rows[i] for i in development], config, seed)[0]
    known_scores = {i: float(score) for i, score in zip(development, dev_scores, strict=True)}
    known_scores.update({i: float(score) for i, score in zip(test, static[n:], strict=True)})
    months = sorted({events[i]['time'].strftime('%Y-%m') for i in test})
    try:
        for month in months:
            cutoff = datetime.fromisoformat(month+'-01T00:00:00+00:00')
            current = [i for i in test if events[i]['time'].strftime('%Y-%m') == month]
            positions = [test_positions[i] for i in current]
            cutoff_key = output / f'cycle-{month}.json'
            if cutoff_key.exists():
                saved = json.loads(cutoff_key.read_text())
                rules, control_rules = saved['rules'], saved['controlRules']
                for method, values in saved['scores'].items():
                    scores[method][positions] = values
                updates.append(saved['update'])
                continue
            # Chỉ dùng nhãn quá khứ đã đủ hạn quan sát. Tập thiết bị dùng để đề xuất và kiểm chứng không trùng nhau.
            eligible = [i for i in development+test if i in known_scores
                        and events[i]['time'] < cutoff and events[i]['labelKnownAt'] <= cutoff]
            proposal = [i for i in eligible if int(events[i]['entity'], 16) % 2 == 0]
            verify = [i for i in eligible if int(events[i]['entity'], 16) % 2 == 1]
            assert not ({events[i]['entity'] for i in proposal} & {events[i]['entity'] for i in verify})
            assert all(events[i]['labelKnownAt'] <= cutoff for i in proposal+verify)
            if min(len(proposal), len(verify)) > 20 and len(set(labels[proposal])) == 2 and len(set(labels[verify])) == 2:
                # Chỉ rà soát 60 ngày gần nhất và lấy mẫu theo cách xác định, độc lập với nhãn.
                proposal = [i for i in proposal if events[i]['time'] >= cutoff-timedelta(days=60)]
                verify = [i for i in verify if events[i]['time'] >= cutoff-timedelta(days=60)]
                new_rules, trace = reflection_search([rows[i] for i in proposal], labels[proposal],
                    np.array([known_scores[i] for i in proposal]), [rows[i] for i in verify], labels[verify],
                    np.array([known_scores[i] for i in verify]), client, 'commerce/'+month, rounds=2)
                new_control, control_trace = rule_control([rows[i] for i in proposal], labels[proposal],
                    np.array([known_scores[i] for i in proposal]), [rows[i] for i in verify], labels[verify],
                    np.array([known_scores[i] for i in verify]), rounds=2)
                rules, control_rules = new_rules, new_control
            else:
                trace, control_trace = [], []
            query = [rows[i] for i in current]
            # Giữ ngưỡng đạt F1 tốt nhất của tháng 5 cho mọi chính sách theo thời gian.
            scores['llm_reflection'][positions] = escalated(static[n:][positions], query, rules)
            scores['non_llm_rules'][positions] = escalated(static[n:][positions], query, control_rules)
            matured_train = [i for i, event in enumerate(events) if event['time'] < cutoff and event['labelKnownAt'] <= cutoff]
            scores['periodic_catboost'][positions] = predict([rows[i] for i in matured_train], labels[matured_train],
                                                             query, config, seed)[0]
            update = {'month': month, 'cutoff': cutoff.isoformat(), 'proposalRows': len(proposal),
                'verificationRows': len(verify), 'rules': rules, 'reflection': trace,
                'controlRules': control_rules, 'controlTrace': control_trace,
                'periodicTrainingRows': len(matured_train)}
            updates.append(update)
            write_json(cutoff_key, {'rules': rules, 'controlRules': control_rules, 'update': update,
                                    'scores': {key: val[positions].tolist() for key, val in scores.items()}})
            print(f'Completed temporal {month} testRows={len(current)} admittedRules={len(rules)}', flush=True)
        summary = [{'method': method, 'threshold': boundary,
                    **decision_metrics(labels[test], probability >= boundary)} for method, probability in scores.items()]
        write_json(output / 'results.json', {'summary': summary, 'updates': updates,
            'testSamples': len(test), 'testPositives': int(labels[test].sum()), 'assumptions': identity['assumptions']})
        with (output / 'predictions.csv').open('w', newline='') as handle:
            writer = csv.writer(handle); writer.writerow(['sampleId', 'label', *scores])
            for position, index in enumerate(test):
                writer.writerow([events[index]['id'], int(labels[index]), *[float(v[position]) for v in scores.values()]])
        write_json(output / 'status.json', {'status': 'complete', 'accounting': client.accounting()})
    except Exception as error:
        write_json(output / 'status.json', {'status': 'incomplete', 'errorType': type(error).__name__,
                                            'accounting': client.accounting()})
        raise


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--config', type=Path, required=True)
    args = parser.parse_args()
    config = yaml.safe_load(args.config.read_text())
    output = Path(config['output']) / 'temporal'
    output.mkdir(parents=True, exist_ok=True)
    client = EvidenceClient(output / 'cache', max_calls=20, max_tokens=5000000, timeout=60,
        input_price_per_million=.25, output_price_per_million=1.5, max_cost_usd=.35,
        minimum_request_interval_seconds=4.1)
    client.bind_ledger(output / 'budget.json')
    run(config, client)


if __name__ == '__main__':
    main()
