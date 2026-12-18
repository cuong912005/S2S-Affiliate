"""Train-only continued language-model pretraining followed by SFT and RL.

Small-data domain-adaptation ablation, not DeepScrub reproduction: no proprietary
risk corpus or expert reasoning annotations are available in this repository.
"""
import argparse
import gc
from pathlib import Path

import numpy as np
import yaml

from .dataset import sha256_file
from .experiment_data import audited_samples, make_folds
from .experiment_models import features
from .experiments import write_json
from .llm_posttrain import LocalPolicy, serialize_row
from .llm_research import freeze_protocol, save_fold, summarize


# Chỉ dùng dữ liệu train khi tiếp tục pretrain để kiến thức miền không rò nhãn hoặc nội dung test.
def domain_adapt(policy, rows, seed, steps=16):
    torch = policy.torch
    rng = np.random.default_rng(seed)
    optimizer = torch.optim.AdamW(policy.trainable, lr=1e-5)
    policy.model.train()
    trace = []
    for step in range(steps):
        row = rows[int(rng.integers(len(rows)))]
        # Văn bản miền dùng trong học không giám sát không chứa nhãn đích hay dữ liệu từ tập khác.
        text = serialize_row(row).split('\nLabel:')[0]
        tokens = policy.tokenizer(text, return_tensors='pt').to(policy.device)
        loss = policy.model(**tokens, labels=tokens['input_ids'], use_cache=False).loss
        optimizer.zero_grad(); loss.backward()
        torch.nn.utils.clip_grad_norm_(policy.trainable, 1.0); optimizer.step()
        trace.append({'stage': 'domain_cpt', 'step': step, 'loss': float(loss.detach())})
    return trace


def run(config):
    import torch
    config = {**config, 'domainSourceSha256': sha256_file(Path(__file__)), 'domain_cpt_steps': 16}
    samples, manifest = audited_samples(Path(config['source_path']), Path(config['snapshot_path']))
    folds = {p: make_folds(samples, config, p, manifest['sourceGroups']) for p in config['protocols']}
    output = Path(config['output']) / 'domainposttrain'
    freeze_protocol(output, config, samples, manifest, folds, 'domainposttrain')
    labels = np.array([s.label for s in samples])
    write_json(output / 'status.json', {'status': 'running'})
    try:
        for protocol, protocol_folds in folds.items():
            values = features(samples, config['feature_set_by_protocol'][protocol])
            for fold in protocol_folds:
                if (output / f'{protocol}-{fold.number}.json').exists():
                    continue
                seed = config['seed']+100*(fold.number+1)
                policy = LocalPolicy(config['local_model'], seed)
                checkpoint = output / f'{protocol}-{fold.number}-adapters'
                checkpoint.mkdir(exist_ok=True)
                train = [values[i] for i in fold.fitting]
                query = [values[i] for i in np.r_[fold.threshold, fold.test]]
                cpt_trace = domain_adapt(policy, train, seed, config['domain_cpt_steps'])
                policy.model.save_pretrained(checkpoint / 'cpt-adapter')
                cpt = policy.scores(query)
                history, sft_state, telemetry = policy.train(train, labels[fold.fitting], config, seed, checkpoint)
                rl = policy.scores(query)
                with torch.no_grad():
                    for key, param in policy.model.named_parameters():
                        if param.requires_grad:
                            param.copy_(sft_state[key].to(param.device))
                sft = policy.scores(query)
                scores = {'local_llm_cpt_f1': cpt, 'local_llm_cpt_sft_f1': sft, 'local_llm_cpt_sft_rl_f1': rl}
                n = len(fold.threshold)
                save_fold(output, protocol, fold.number, labels[fold.test], [samples[i].sample_id for i in fold.test],
                    {k: v[n:] for k, v in scores.items()}, labels[fold.threshold],
                    {k: v[:n] for k, v in scores.items()},
                    {'training': cpt_trace+history, 'telemetry': telemetry})
                del policy; gc.collect()
                if torch.cuda.is_available():
                    torch.cuda.empty_cache()
                print(f'Completed domainposttrain {protocol} fold={fold.number}', flush=True)
                summarize(output, folds)
    except Exception as error:
        summarize(output, folds)
        write_json(output / 'status.json', {'status': 'incomplete', 'errorType': type(error).__name__})
        raise
    write_json(output / 'status.json', {'status': 'complete'})
    return summarize(output, folds)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--config', type=Path, required=True)
    args = parser.parse_args()
    run(yaml.safe_load(args.config.read_text()))


if __name__ == '__main__':
    main()
