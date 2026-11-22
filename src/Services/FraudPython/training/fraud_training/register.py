import argparse
import json
from pathlib import Path

import httpx


# Chỉ đăng ký Candidate để tải artifact lên không đồng nghĩa tự động kích hoạt model phục vụ thật.
def main() -> None:
    parser = argparse.ArgumentParser(description="Register a packaged fraud model as Candidate")
    parser.add_argument("--run-id", required=True)
    parser.add_argument("--runs-root", type=Path, default=Path("artifacts/fraud-training/runs"))
    parser.add_argument("--api-url", default="http://localhost:8088")
    parser.add_argument("--status", default="Candidate", choices=["Candidate"])
    args = parser.parse_args()
    payload = json.loads((args.runs_root / args.run_id / "registration.json").read_text(encoding="utf-8"))
    response = httpx.post(f"{args.api_url.rstrip('/')}/api/v1/fraud/models", json=payload, timeout=30)
    response.raise_for_status()
    print(json.dumps(response.json(), indent=2))


if __name__ == "__main__":
    main()
