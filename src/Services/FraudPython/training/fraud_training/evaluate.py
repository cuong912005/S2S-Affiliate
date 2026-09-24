import argparse
import json
from pathlib import Path


def main() -> None:
    parser = argparse.ArgumentParser(description="Print and validate a locked-test fraud training report")
    parser.add_argument("--run-id", required=True)
    parser.add_argument("--runs-root", type=Path, default=Path("artifacts/fraud-training/runs"))
    parser.add_argument("--locked-test", action="store_true")
    args = parser.parse_args()
    metrics = json.loads((args.runs_root / args.run_id / "metrics.json").read_text(encoding="utf-8"))
    report = metrics["lockedTest"] if args.locked_test else metrics
    print(json.dumps(report, indent=2, sort_keys=True))


if __name__ == "__main__":
    main()
