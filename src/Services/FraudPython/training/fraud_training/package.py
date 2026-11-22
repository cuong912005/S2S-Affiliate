import argparse
import json
from pathlib import Path

from .dataset import sha256_file


# Đối chiếu toàn bộ checksum trước khi coi thư mục run là gói model có thể sử dụng.
def main() -> None:
    parser = argparse.ArgumentParser(description="Verify a packaged fraud model and all checksums")
    parser.add_argument("--run-id", required=True)
    parser.add_argument("--runs-root", type=Path, default=Path("artifacts/fraud-training/runs"))
    args = parser.parse_args()
    run_dir = args.runs_root / args.run_id
    checksums = json.loads((run_dir / "sha256sums.json").read_text(encoding="utf-8"))
    failures = [name for name, expected in checksums.items() if sha256_file(run_dir / name) != expected]
    if failures:
        raise ValueError(f"Artifact checksum verification failed: {failures}")
    print(f"Verified {len(checksums)} artifacts in {run_dir}")


if __name__ == "__main__":
    main()
