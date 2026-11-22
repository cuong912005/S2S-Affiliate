"""Verify complete matched folds, export F1 comparisons and paired uncertainty."""
import argparse
import csv
import json
from pathlib import Path
import shutil

import numpy as np
import yaml

from .dataset import sha256_file
from .experiment_data import audited_samples, evaluation_groups
from .experiments import decision_metrics, write_json


def f1_for_rows(rows, indices):
    label = np.array([rows[i]['label'] for i in indices])
    pred = np.array([rows[i]['prediction'] for i in indices])
    tp = int(((label == 1) & (pred == 1)).sum())
    fp = int(((label == 0) & (pred == 1)).sum())
    fn = int(((label == 1) & (pred == 0)).sum())
    return 2*tp/(2*tp+fp+fn) if 2*tp+fp+fn else 0.


# Chỉ so các fold khớp mẫu và nhãn để chênh lệch F1 không đến từ khác biệt tập đánh giá.
def run(config, bootstrap=2000):
    root = Path(config['output'])
    destination = root/'report'; destination.mkdir(exist_ok=True)
    samples, manifest = audited_samples(Path(config['source_path']), Path(config['snapshot_path']))
    expected = {sample.sample_id: sample.label for sample in samples}
    grouped, file_hashes, status = {}, {}, {}
    for family in ['agents', 'posttrain', 'domainposttrain', 'cached']:
        folder = root/family
        if not (folder/'status.json').exists():
            status[family] = 'missing'; continue
        status[family] = json.loads((folder/'status.json').read_text())['status']
        protocol = json.loads((folder/'protocol.json').read_text())
        if protocol['sourceSha256'] != sha256_file(Path(config['source_path'])):
            raise ValueError('Changed dataset')
        for name, checksum in protocol['sourceHashes'].items():
            source = Path(__file__).with_name(name)
            archive = folder/'source'/name
            if not archive.exists():
                archive.parent.mkdir(exist_ok=True)
                if sha256_file(source) != checksum:
                    raise ValueError('Frozen source no longer matches')
                shutil.copy2(source, archive)
            if sha256_file(archive) != checksum:
                raise ValueError('Frozen source archive corrupted')
        if family == 'domainposttrain':
            source = Path(__file__).with_name('llm_domainposttrain.py')
            if sha256_file(source) != protocol['config']['domainSourceSha256']:
                raise ValueError('Domain module changed')
            shutil.copy2(source, folder/'source'/source.name)
        if family == 'cached':
            source = Path(__file__).with_name('llm_cached_f1.py')
            if sha256_file(source) != protocol['config']['cachedOnlyModuleSha256']:
                raise ValueError('Cached module changed')
            shutil.copy2(source, folder/'source'/source.name)
        for split in config['protocols']:
            for fold in protocol['splits'].get(split, []):
                path = folder/f"{split}-{fold['fold']}.json"
                if not path.exists():
                    continue
                if sha256_file(path) != path.with_suffix('.sha256').read_text().strip():
                    raise ValueError('Checkpoint checksum mismatch')
                file_hashes[str(path.relative_to(root))] = sha256_file(path)
                data = json.loads(path.read_text())
                for report in data['reports']:
                    rows = [r for r in data['predictions'] if r['method'] == report['method']]
                    ids = [r['sampleId'] for r in rows]
                    if len(ids) != len(set(ids)) or set(ids) != set(fold['test']['sampleIds']):
                        raise ValueError('Unexpected fold coverage')
                    if any(expected[row['sampleId']] != row['label'] or
                           row['prediction'] != int(row['score'] >= report['threshold']) for row in rows):
                        raise ValueError('Labels or locked threshold predictions differ')
                    recomputed = decision_metrics(np.array([r['label'] for r in rows]),
                                                   np.array([r['prediction'] for r in rows]))
                    if recomputed['confusionMatrix'] != report['confusionMatrix']:
                        raise ValueError('Report differs from saved predictions')
                    grouped.setdefault((split, report['method']), {'rows': [], 'folds': []})['rows'].extend(rows)
                    grouped[(split, report['method'])]['folds'].append(report)
    summaries, complete = [], {}
    for (split, method), group in sorted(grouped.items()):
        rows = sorted(group['rows'], key=lambda r: r['sampleId'])
        ids = [r['sampleId'] for r in rows]
        scope_complete = len(ids) == len(expected) and len(set(ids)) == len(expected) and set(ids) == set(expected)
        metrics = decision_metrics(np.array([r['label'] for r in rows]), np.array([r['prediction'] for r in rows]))
        summaries.append({'protocol': split, 'method': method, 'scopeComplete': scope_complete,
            'samples': len(rows), 'folds': len(group['folds']), 'pooledF1': metrics['f1'],
            'precision': metrics['precision'], 'recall': metrics['recall'],
            'meanFoldF1': float(np.mean([r['f1'] for r in group['folds']])),
            **metrics['confusionMatrix']})
        if scope_complete:
            complete[(split, method)] = rows
    write_json(destination/'summary.json', summaries)
    if summaries:
        with (destination/'summary.csv').open('w', newline='') as handle:
            writer = csv.DictWriter(handle, fieldnames=list(summaries[0])); writer.writeheader(); writer.writerows(summaries)
    intervals = []
    for split in config['protocols']:
        baseline = complete.get((split, 'catboost_f1'))
        if baseline is None:
            continue
        groups = {}
        sample_groups = dict(zip([s.sample_id for s in samples],
                                 evaluation_groups(samples, manifest['sourceGroups'], split), strict=True))
        for i, row in enumerate(baseline):
            group = sample_groups[row['sampleId']]
            groups.setdefault(group, []).append(i)
        blocks = list(groups.values())
        rng = np.random.default_rng(config['seed'])
        draws = [np.concatenate([blocks[j] for j in rng.integers(len(blocks), size=len(blocks))])
                 for _ in range(bootstrap)]
        baseline_bootstrap = np.array([f1_for_rows(baseline, draw) for draw in draws])
        for (protocol, method), rows in complete.items():
            if protocol != split or method == 'catboost_f1':
                continue
            if [r['sampleId'] for r in rows] != [r['sampleId'] for r in baseline]:
                raise ValueError('Paired comparison coverage differs')
            delta = np.array([f1_for_rows(rows, draw) for draw in draws])-baseline_bootstrap
            intervals.append({'protocol': split, 'method': method,
                'pooledF1Delta': f1_for_rows(rows, range(len(rows)))-f1_for_rows(baseline, range(len(rows))),
                'conditionalPaired95Interval': np.quantile(delta, [.025, .975]).tolist(),
                'bootstrapDraws': bootstrap, 'resamplingUnit': 'source event group' if split == 'record' else 'unioned site group',
                'caveat': 'Conditional on fitted models, one seed, frozen thresholds; not retraining or selection adjusted.'})
    write_json(destination/'paired_f1.json', intervals)
    temporal_validation = verify_temporal(root, config)
    status['temporal'] = temporal_validation['status']
    write_json(destination/'validation.json', {'familyStatuses': status,
        'allFamiliesComplete': all(v == 'complete' for v in status.values()),
        'verifiedCheckpointCount': len(file_hashes), 'checkpointSha256': file_hashes,
        'methodsComplete': sum(r['scopeComplete'] for r in summaries),
        'verifiedPredictions': sum(r['samples'] for r in summaries),
        'temporalValidation': temporal_validation})
    if summaries:
        plot(destination, summaries)
    print(json.dumps({'statuses': status, 'verifiedCheckpoints': len(file_hashes),
                      'completeMethodProtocols': sum(r['scopeComplete'] for r in summaries)}))
    return summaries


def verify_temporal(root, config):
    from .llm_temporal_research import commerce_events, temporal_masks
    from datetime import datetime
    folder = root/'temporal'
    if not (folder/'status.json').exists():
        return {'status': 'missing'}
    state = json.loads((folder/'status.json').read_text())['status']
    if state != 'complete':
        return {'status': state}
    protocol = json.loads((folder/'protocol.json').read_text())
    if sha256_file(Path(config['temporal_source'])) != protocol['sourceSha256']:
        raise ValueError('Temporal source changed')
    for name, checksum in protocol['sourceHashes'].items():
        source = Path(__file__).with_name(name)
        if sha256_file(source) != checksum:
            raise ValueError('Temporal source code changed')
        (folder/'source').mkdir(exist_ok=True)
        shutil.copy2(source, folder/'source'/name)
    events = commerce_events(Path(config['temporal_source']), config['label_delay_days'])
    _, _, _, test = temporal_masks(events, datetime.fromisoformat(config['temporal_start']))
    expected = {events[i]['id']: events[i]['label'] for i in test}
    with (folder/'predictions.csv').open(newline='') as handle:
        rows = list(csv.DictReader(handle))
    if len(rows) != len(expected) or {r['sampleId']: int(r['label']) for r in rows} != expected:
        raise ValueError('Temporal label or coverage mismatch')
    result = json.loads((folder/'results.json').read_text())
    labels = np.array([int(r['label']) for r in rows])
    summary = []
    for report in result['summary']:
        predicted = np.array([float(r[report['method']]) >= report['threshold'] for r in rows])
        metrics = decision_metrics(labels, predicted)
        if metrics['confusionMatrix'] != report['confusionMatrix']:
            raise ValueError('Temporal saved metrics differ from predictions')
        summary.append({'method': report['method'], **metrics})
    summary += [{'method': 'always_fraud_control', **decision_metrics(labels, np.ones(len(rows), dtype=int))},
                {'method': 'always_legitimate_control', **decision_metrics(labels, np.zeros(len(rows), dtype=int))}]
    output = {'status': 'complete', 'verifiedSamples': len(rows), 'summary': summary,
        'assumptions': protocol['assumptions'], 'predictionsSha256': sha256_file(folder/'predictions.csv'),
        'ruleAdmissions': sum(len(update['rules']) for update in result['updates'])}
    write_json(root/'report/temporal_verified.json', output)
    return {k: output[k] for k in ('status', 'verifiedSamples', 'predictionsSha256', 'ruleAdmissions')}


def plot(destination, summaries):
    import matplotlib
    matplotlib.use('Agg')
    import matplotlib.pyplot as plt
    fig, axes = plt.subplots(1, 2, figsize=(15, 6))
    for ax, split in zip(axes, ['record', 'unseen_site']):
        rows = sorted([r for r in summaries if r['protocol'] == split and r['scopeComplete']],
                      key=lambda r: r['pooledF1'])
        ax.barh([r['method'] for r in rows], [r['pooledF1'] for r in rows])
        ax.set_xlim(0, 1); ax.set_xlabel('Fraud-class F1 (pooled OOF)'); ax.set_title(split)
        for i, row in enumerate(rows):
            ax.text(row['pooledF1']+.01, i, f"{row['pooledF1']:.3f}", va='center')
    fig.suptitle('F1 threshold selected outside test; complete method/protocol scopes only')
    fig.tight_layout()
    fig.savefig(destination/'f1.png', dpi=150); fig.savefig(destination/'f1.svg'); plt.close(fig)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--config', type=Path, required=True)
    parser.add_argument('--bootstrap', type=int, default=2000)
    args = parser.parse_args()
    run(yaml.safe_load(args.config.read_text()), args.bootstrap)


if __name__ == '__main__':
    main()
