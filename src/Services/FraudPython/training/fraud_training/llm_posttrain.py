"""Real LoRA SFT and clipped group-relative policy optimization of a small LLM.

The policy generates one constrained label token, not a reasoning trace. On a
one-token sequence GSPO's sequence ratio is the ordinary action probability
ratio. This is a minimal two-action adaptation, not full paper reproduction.
"""
import argparse
import gc
import json
from pathlib import Path
from time import perf_counter

import numpy as np
import yaml

from .experiment_data import audited_samples, make_folds
from .experiment_models import features
from .experiments import write_json
from .llm_research import freeze_protocol, save_fold, summarize


def serialize_row(row):
    # Lời nhắc không chứa ID sự kiện, nhãn, thời gian, đường dẫn nguồn hay kịch bản.
    fields = ', '.join(f'{key}={value:.5g}' if isinstance(value, (float, int)) else f'{key}={value}'
                       for key, value in sorted(row.items()))
    return 'Classify advertising conversion fraud. 0=legitimate, 1=fraud. '+fields+'\nLabel:'


# Chuẩn hóa phần thưởng trong nhóm để cập nhật chính sách dựa trên khác biệt tương đối giữa các lựa chọn.
def group_advantages(rewards):
    import torch
    return (rewards-rewards.mean(dim=-1, keepdim=True))/(rewards.std(dim=-1, keepdim=True, unbiased=False)+1e-6)


def clipped_policy_loss(log_probs, old_log_probs, actions, advantages, reference, clip=.2, beta=.02):
    import torch
    current = log_probs.gather(1, actions)
    old = old_log_probs.gather(1, actions)
    ratio = (current-old).exp()
    policy = -torch.minimum(ratio*advantages, ratio.clamp(1-clip, 1+clip)*advantages).mean()
    # Tính độ phân kỳ KL chính xác cho toàn bộ phân phối có ràng buộc của hai hành động.
    kl = (log_probs.exp()*(log_probs-reference)).sum(dim=-1).mean()
    return policy+beta*kl, kl


class LocalPolicy:
    def __init__(self, model_name, seed):
        import torch
        from transformers import AutoModelForCausalLM, AutoTokenizer
        from peft import LoraConfig, get_peft_model
        torch.manual_seed(seed)
        torch.set_num_threads(2)
        self.torch = torch
        self.device = 'cuda' if torch.cuda.is_available() else 'cpu'
        self.tokenizer = AutoTokenizer.from_pretrained(model_name)
        self.tokenizer.padding_side = 'left'
        self.tokenizer.pad_token = self.tokenizer.eos_token
        model = AutoModelForCausalLM.from_pretrained(model_name,
            torch_dtype=torch.float16 if self.device == 'cuda' else torch.float32,
            attn_implementation='sdpa').to(self.device)
        model.config.use_cache = False
        model.gradient_checkpointing_enable(gradient_checkpointing_kwargs={'use_reentrant': False})
        self.model = get_peft_model(model, LoraConfig(r=8, lora_alpha=16, lora_dropout=0,
                                                    target_modules=['q_proj', 'v_proj'], task_type='CAUSAL_LM'))
        self.action_ids = [self.tokenizer.encode(str(i), add_special_tokens=False) for i in (0, 1)]
        if any(len(ids) != 1 for ids in self.action_ids):
            raise ValueError('Constrained labels must each occupy one token')
        self.action_ids = [ids[0] for ids in self.action_ids]
        self.trainable = [param for param in self.model.parameters() if param.requires_grad]

    def log_probs(self, rows):
        tokens = self.tokenizer([serialize_row(row) for row in rows], padding=True, truncation=False,
                                return_tensors='pt').to(self.device)
        if tokens['input_ids'].shape[1] > 192:
            raise ValueError('Prompt exceeds declared context budget')
        # Tránh chiếu tổ hợp lô và chuỗi lên toàn bộ bộ từ vựng 150.000 mục để giảm bộ nhớ.
        hidden = self.model.base_model.model.model(**tokens, use_cache=False).last_hidden_state[:, -1, :]
        weights = self.model.get_output_embeddings().weight[self.action_ids]
        logits = hidden @ weights.T
        return self.torch.log_softmax(logits.float(), dim=-1)

    def scores(self, rows, batch_size=4):
        self.model.eval()
        result = []
        with self.torch.no_grad():
            for start in range(0, len(rows), batch_size):
                result.extend(self.log_probs(rows[start:start+batch_size])[:, 1].exp().cpu().tolist())
        return np.array(result)

    def train(self, rows, labels, config, seed, output):
        torch = self.torch
        rng = np.random.default_rng(seed)
        # Giới hạn có tính xác định và độc lập với nhãn của các tập hiệu chỉnh, chọn ngưỡng và kiểm thử.
        cap = min(config['local_train_cap'], len(rows))
        positive, negative = np.flatnonzero(labels == 1), np.flatnonzero(labels == 0)
        n_pos = min(len(positive), max(1, cap//2))
        chosen = np.r_[rng.choice(positive, n_pos, replace=False),
                       rng.choice(negative, min(len(negative), cap-n_pos), replace=False)]
        train_rows, train_labels = [rows[i] for i in chosen], np.asarray(labels)[chosen]
        batch_size = config['local_batch_size']
        optimizer = torch.optim.AdamW(self.trainable, lr=config['learning_rate'])
        history = []
        self.model.train()
        for step in range(config['sft_steps']):
            indices = rng.choice(len(train_rows), batch_size, replace=False)
            logp = self.log_probs([train_rows[i] for i in indices])
            target = torch.tensor(train_labels[indices], device=self.device)
            loss = torch.nn.functional.nll_loss(logp, target)
            optimizer.zero_grad(); loss.backward()
            torch.nn.utils.clip_grad_norm_(self.trainable, 1.0); optimizer.step()
            history.append({'stage': 'sft', 'step': step, 'loss': float(loss.detach())})
            if (step+1) % 16 == 0:
                print(f'SFT step={step+1} loss={float(loss.detach()):.4f}', flush=True)
        self.model.save_pretrained(output / 'sft-adapter')
        sft_state = {key: value.detach().cpu().clone() for key, value in self.model.named_parameters() if value.requires_grad}
        self.model.eval()
        with torch.no_grad():
            reference = torch.cat([self.log_probs(train_rows[i:i+batch_size]).detach().cpu()
                                   for i in range(0, len(train_rows), batch_size)])
        optimizer = torch.optim.AdamW(self.trainable, lr=config['learning_rate']/2)
        nonzero_groups = 0
        self.model.train()
        for step in range(config['rl_steps']):
            indices = rng.choice(len(train_rows), batch_size, replace=False)
            batch = [train_rows[i] for i in indices]
            self.model.eval()
            with torch.no_grad():
                # Thêm một thành phần phân phối đều nhỏ và dùng tham số nhiệt độ để duy trì khám phá
                # sau SFT. Tỷ số trong hàm mất mát dùng cùng chính sách hành vi.
                raw_old = self.log_probs(batch).detach()
                old = ((1-config['rl_exploration'])*torch.softmax(raw_old/config['rl_temperature'], dim=-1)
                       + config['rl_exploration']/2).log()
                actions = torch.multinomial(old.exp(), config['group_size'], replacement=True)
                targets = torch.tensor(train_labels[indices], device=self.device)[:, None]
                rewards = (actions == targets).float()*2-1
                advantages = group_advantages(rewards)
                nonzero_groups += int((advantages.abs().sum(dim=-1) > 0).sum())
            self.model.train()
            raw_new = self.log_probs(batch)
            new = ((1-config['rl_exploration'])*torch.softmax(raw_new/config['rl_temperature'], dim=-1)
                   + config['rl_exploration']/2).log()
            ref = ((1-config['rl_exploration'])*torch.softmax(
                reference[indices].to(self.device)/config['rl_temperature'], dim=-1)
                + config['rl_exploration']/2).log()
            loss, kl = clipped_policy_loss(new, old, actions, advantages, ref,
                                           config['rl_clip'], config['rl_kl'])
            optimizer.zero_grad(); loss.backward()
            torch.nn.utils.clip_grad_norm_(self.trainable, 1.0); optimizer.step()
            history.append({'stage': 'rl', 'step': step, 'loss': float(loss.detach()),
                            'kl': float(kl.detach()), 'meanReward': float(rewards.mean()),
                            'nonzeroAdvantageGroupsCumulative': nonzero_groups})
            if (step+1) % 16 == 0:
                print(f'RL step={step+1} activeGroups={nonzero_groups}', flush=True)
        if not nonzero_groups:
            raise RuntimeError('RL produced no usable reward advantages')
        if not any(not torch.equal(param.detach().cpu(), sft_state[key])
                   for key, param in self.model.named_parameters() if param.requires_grad):
            raise RuntimeError('RL did not update adapter weights')
        self.model.save_pretrained(output / 'rl-adapter')
        return history, sft_state, {'device': self.device, 'trainRows': len(chosen),
            'trainableParameters': sum(p.numel() for p in self.trainable),
            'nonzeroAdvantageGroups': nonzero_groups,
            'modelCommit': getattr(self.model.config, '_commit_hash', None)}


# Dùng phân vùng đã chốt cho SFT và RL để quá trình thích nghi không nhìn thấy nhãn test.
def run(config):
    import torch
    samples, manifest = audited_samples(Path(config['source_path']), Path(config['snapshot_path']))
    folds = {p: make_folds(samples, config, p, manifest['sourceGroups']) for p in config['protocols']}
    output = Path(config['output']) / 'posttrain'
    freeze_protocol(output, config, samples, manifest, folds, 'posttrain')
    labels = np.array([sample.label for sample in samples])
    write_json(output / 'status.json', {'status': 'running'})
    try:
        for protocol, protocol_folds in folds.items():
            values = features(samples, config['feature_set_by_protocol'][protocol])
            for fold in protocol_folds:
                if (output / f'{protocol}-{fold.number}.json').exists():
                    continue
                started = perf_counter()
                seed = config['seed']+100*(fold.number+1)
                policy = LocalPolicy(config['local_model'], seed)
                checkpoint = output / f'{protocol}-{fold.number}-adapters'
                checkpoint.mkdir(exist_ok=True)
                indices = np.r_[fold.threshold, fold.test]
                query = [values[i] for i in indices]
                # Cả ba biến thể dùng đúng cùng phiên bản mô hình, lời nhắc và mẫu kiểm thử.
                base = policy.scores(query)
                history, sft_state, telemetry = policy.train([values[i] for i in fold.fitting],
                    labels[fold.fitting], config, seed, checkpoint)
                rl = policy.scores(query)
                with torch.no_grad():
                    for key, param in policy.model.named_parameters():
                        if param.requires_grad:
                            param.copy_(sft_state[key].to(param.device))
                sft = policy.scores(query)
                n = len(fold.threshold)
                scores = {'local_llm_base_f1': base, 'local_llm_sft_f1': sft, 'local_llm_sft_rl_f1': rl}
                save_fold(output, protocol, fold.number, labels[fold.test], [samples[i].sample_id for i in fold.test],
                    {key: val[n:] for key, val in scores.items()}, labels[fold.threshold],
                    {key: val[:n] for key, val in scores.items()},
                    {'training': history, 'telemetry': telemetry, 'elapsedSeconds': perf_counter()-started})
                del policy; gc.collect()
                if torch.cuda.is_available():
                    torch.cuda.empty_cache()
                print(f'Completed posttrain {protocol} fold={fold.number}', flush=True)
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
