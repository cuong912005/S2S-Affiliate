"""Replay real entity histories and outcome-supervised reflection, never random Times timestamps."""

import argparse
from dataclasses import replace
from datetime import datetime, timedelta
import json
from pathlib import Path

from .llm_candidates import HistoricalEvent, ReflectionState, history_context, matured
from .llm_evidence import EvidenceClient, digest
from .experiments import write_json


def parse_time(value):
    result = datetime.fromisoformat(value.replace("Z", "+00:00"))
    if result.tzinfo is None:
        raise ValueError("Temporal timestamps require timezone")
    return result


# Kiểm thời điểm phát sinh, tiếp nhận và biết nhãn để không dựng lịch sử có thông tin tương lai.
def load_events(path):
    events = []
    for line in path.read_text(encoding="utf-8").splitlines():
        row = json.loads(line)
        event = HistoricalEvent(row["eventId"], row["entity"], parse_time(row["eventTime"]), parse_time(row["knownAt"]),
                                row["features"], row.get("label"),
                                parse_time(row["labelKnownAt"]) if row.get("labelKnownAt") else None)
        if event.known_at < event.event_time or (event.label_known_at and event.label_known_at < event.known_at):
            raise ValueError("Inconsistent event/ingestion/label time")
        if event.label not in {None, 0, 1}:
            raise ValueError("Invalid temporal label")
        if set(event.features) - {"duration", "amount", "browser", "channel"}:
            raise ValueError("Temporal features must use the pre-decision allowlist")
        events.append(event)
    if len({event.event_id for event in events}) != len(events):
        raise ValueError("Duplicate temporal event")
    return sorted(events, key=lambda event: (event.known_at, event.event_time, event.event_id))


# Chỉ phản hồi từ nhãn đã đến hạn trong chu kỳ để mô phỏng đúng lượng thông tin có lúc quyết định.
def replay(events, start, client, *, cycle_days=7, min_support=20, min_precision_lower_bound=.8):
    if cycle_days < 1:
        raise ValueError("Invalid cycle")
    state, rows, updates = ReflectionState(), [], []
    seen, scored, base_scores = [], [], {}
    cycle = None
    for event in events:
        if event.known_at < start:
            seen.append(event)
            continue
        cycle_index = (event.known_at-start).days // cycle_days
        if cycle != cycle_index:
            cutoff = start + timedelta(days=cycle_index*cycle_days)
            ready = matured(scored, cutoff)
            # Tập phát triển và tập kiểm chứng không trùng thực thể. Kiểm chứng chỉ dùng các trường hợp ranh giới ban đầu.
            proposal = [past for past in ready if int(digest(past.entity), 16) % 2 == 0
                        and int(base_scores[past.event_id] >= .75) != past.label]
            verification = [past for past in ready if int(digest(past.entity), 16) % 2 == 1
                            and base_scores[past.event_id] == .5]
            updates.append({"cycle": cycle_index, "cutoff": cutoff.isoformat(),
                            **state.update(client, proposal, verification, cutoff, f"temporal/reflection/{cycle_index}",
                                           min_support=min_support, min_precision_lower_bound=min_precision_lower_bound)})
            cycle = cycle_index
        context = history_context(seen, event)
        result = client.signal(context, f"temporal/decision/{cycle_index}")
        # Lần phát lại nghiên cứu này không dùng bộ phân loại gian lận. Trạng thái không đưa ra quyết định được ghi riêng và không tính là Allow.
        base = result.get("score") if result["status"] == "ok" else None
        snapshot = {**event.features, **context["velocity"]}
        final = state.score(base, snapshot) if base is not None else None
        rows.append({"eventId": event.event_id, "knownAt": event.known_at.isoformat(), "cycle": cycle_index,
                     "knowledgeVersion": state.version, "baseScore": base, "finalScore": final,
                     "status": result["status"], "cacheHit": result["cacheHit"], "elapsedMs": result["elapsedMs"],
                     "label": event.label})
        if base is not None:
            scored.append(replace(event, features=snapshot))
            base_scores[event.event_id] = base
        seen.append(event)
    return {"predictions": rows, "updates": updates, "rules": state.rules,
            "caveat": "Abstentions are uncovered cases, not correct negatives. No production policy is activated."}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--input", type=Path, required=True)
    parser.add_argument("--evaluation-start", required=True)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--max-calls", type=int, default=200)
    parser.add_argument("--max-tokens", type=int, default=500000)
    args = parser.parse_args()
    events = load_events(args.input)
    client = EvidenceClient(args.output / "cache", max_calls=args.max_calls, max_tokens=args.max_tokens)
    client.bind_ledger(args.output / "llm-budget.json")
    identity = {"inputSha256": digest(args.input.read_text()), "start": args.evaluation_start,
                "model": client.model, "endpointHash": digest(client.base_url),
                "sourceHashes": {name: digest(Path(__file__).with_name(name).read_text())
                                 for name in ("llm_temporal.py", "llm_evidence.py", "llm_candidates.py")}}
    if (args.output / "protocol.json").exists() and json.loads((args.output / "protocol.json").read_text()) != identity:
        raise ValueError("Temporal output belongs to another protocol")
    write_json(args.output / "protocol.json", identity)
    write_json(args.output / "status.json", {"status": "running"})
    try:
        result = replay(events, parse_time(args.evaluation_start), client)
    except Exception as error:
        write_json(args.output / "status.json", {"status": "incomplete", "errorType": type(error).__name__})
        raise
    write_json(args.output / "replay.json", result)
    write_json(args.output / "status.json", {"status": "complete", "accounting": client.accounting()})


if __name__ == "__main__":
    main()
