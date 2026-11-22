"""Re-evaluate historical Gemini signals with validation-selected F1 thresholds.

Strictly cache-only: any missing request aborts rather than becoming a fallback.
Original hyperparameter/blend selection remains recall@10/AP; only the final
threshold objective changes. This makes prior baselines comparable on F1 policy.
"""
import argparse
import json
import os
from pathlib import Path

import yaml

from .dataset import sha256_file
from .experiment_data import audited_samples, make_folds
from .experiments import write_json
from .llm_evidence import EvidenceClient
from .llm_research import f1_threshold, freeze_protocol, summarize
from . import llm_experiments as legacy


class CacheMiss(RuntimeError):
    pass


class CachedOnlyClient(EvidenceClient):
    def _complete_payload(self, payload, identity, path, messages, max_output):
        if not path.exists():
            raise CacheMiss('Historical request absent: refusing API and fallback')
        return super()._complete_payload(payload, identity, path, messages, max_output)


# Chỉ dùng tín hiệu đã cache để so chính sách F1 không bị trộn với lần gọi model mới.
def run(config):
    old_root = Path('artifacts/fraud-training/llm-experiments/times-gemini-batch-v4-a9e98fc68417')
    frozen = json.loads((old_root/'protocol.json').read_text())
    old = frozen['config']
    os.environ['LLM_BASE_URL'] = 'https://generativelanguage.googleapis.com/v1beta/openai'
    os.environ['LLM_MODEL'] = 'gemini-3.1-flash-lite'
    client = CachedOnlyClient(Path(old['cache_root']), transport=lambda _: None,
        max_calls=0, max_tokens=0, batch_size=32, shared_current_cache=True)
    samples, manifest = audited_samples(Path(old['source_path']), Path(old['snapshot_path']))
    folds = {'record': make_folds(samples, old, 'record', manifest['sourceGroups'])}
    output = Path(config['output'])/'cached'
    config = {**config, 'protocols': ['record'], 'cachedOnlyModuleSha256': sha256_file(Path(__file__)),
              'legacyModuleSha256': sha256_file(Path(legacy.__file__)),
              'historicalProtocolSha256': sha256_file(old_root/'protocol.json')}
    freeze_protocol(output, config, samples, manifest, folds, 'cached')
    write_json(output/'status.json', {'status': 'running'})
    original_select = legacy.select_threshold
    legacy.select_threshold = lambda labels, scores, policy, config: f1_threshold(labels, scores)
    try:
        for fold in folds['record']:
            path = output/f'record-{fold.number}.json'
            if path.exists():
                continue
            result = legacy.run_fold(samples, manifest, fold, 'record', old, client)
            reports, predictions = [], []
            for report in result['reports']:
                if report['variant'] != 'raw_rank':
                    continue
                method = report['method']+'_cached_f1'
                metrics = report['metrics']['thresholdPolicies']['review_budget']
                reports.append({'protocol': 'record', 'fold': fold.number, 'method': method,
                                'averagePrecision': report['metrics']['averagePrecision'], **metrics})
                for row in result['predictions']:
                    if row['variant'] == 'raw_rank' and row['method'] == report['method']:
                        predictions.append({'protocol': 'record', 'fold': fold.number, 'method': method,
                            'sampleId': row['sampleId'], 'label': row['label'], 'score': row['score'],
                            'threshold': metrics['threshold'], 'prediction': row['budgetPrediction']})
            write_json(path, {'reports': reports, 'predictions': predictions,
                'settings': {'legacySettings': result['settings'], 'thresholdObjective': 'max_f1', 'cacheOnly': True}})
            path.with_suffix('.sha256').write_text(sha256_file(path)+'\n')
            summarize(output, folds)
            print(f'Completed cached F1 record fold={fold.number}', flush=True)
    except Exception as error:
        summarize(output, folds)
        write_json(output/'status.json', {'status': 'incomplete', 'errorType': type(error).__name__})
        raise
    finally:
        legacy.select_threshold = original_select
    write_json(output/'status.json', {'status': 'complete', 'accounting': client.accounting(),
                                    'scope': 'record only; historical unseen_site cache incomplete'})
    return summarize(output, folds)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--config', type=Path, required=True)
    args = parser.parse_args()
    run(yaml.safe_load(args.config.read_text()))


if __name__ == '__main__':
    main()
