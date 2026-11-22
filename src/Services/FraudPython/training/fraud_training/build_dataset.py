import argparse
from pathlib import Path

from .dataset import build_samples, write_snapshot


# Ghi snapshot kèm manifest để các lần huấn luyện có thể kiểm đúng bộ dữ liệu đầu vào.
def main() -> None:
    parser = argparse.ArgumentParser(description="Build an immutable point-in-time fraud training snapshot")
    parser.add_argument("--input", type=Path, required=True)
    parser.add_argument("--output", type=Path, default=Path("artifacts/fraud-training/datasets/conversion-poc-v1.jsonl"))
    parser.add_argument("--as-of", help="Reserved dataset cutoff recorded by the orchestrator")
    parser.add_argument("--object-type", default="Conversion", choices=["Conversion"])
    args = parser.parse_args()
    samples, manifest = build_samples(args.input)
    if args.as_of:
        manifest["asOf"] = args.as_of
    manifest_path = write_snapshot(args.output, samples, manifest)
    print(f"Snapshot rows={len(samples)} path={args.output}")
    print(f"Manifest={manifest_path}")


if __name__ == "__main__":
    main()
