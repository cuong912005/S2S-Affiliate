import argparse
import json
import os
from pathlib import Path

from minio import Minio


# Đưa hash artifact vào object key để các phiên bản model không dùng chung một vị trí dễ bị ghi đè.
def main() -> None:
    parser = argparse.ArgumentParser(description="Publish a verified fraud artifact to immutable object storage")
    parser.add_argument("--run-id", required=True)
    parser.add_argument("--runs-root", type=Path, default=Path("artifacts/fraud-training/runs"))
    parser.add_argument("--endpoint", default=os.getenv("MINIO_ENDPOINT", "localhost:9000"))
    parser.add_argument("--bucket", default=os.getenv("FRAUD_MODEL_BUCKET", "fraud-models"))
    args = parser.parse_args()

    run_dir = args.runs_root / args.run_id
    registration_path = run_dir / "registration.json"
    registration = json.loads(registration_path.read_text(encoding="utf-8"))
    client = Minio(
        args.endpoint,
        access_key=os.environ["MINIO_ACCESS_KEY"],
        secret_key=os.environ["MINIO_SECRET_KEY"],
        secure=os.getenv("MINIO_SECURE", "false").lower() in {"1", "true", "yes"},
    )
    if not client.bucket_exists(args.bucket):
        client.make_bucket(args.bucket)
    object_name = f"models/{registration['name']}/{registration['version']}/{registration['artifactSha256']}/model.skops"
    client.fput_object(
        args.bucket,
        object_name,
        str(run_dir / "model.skops"),
        content_type="application/octet-stream",
        metadata={"sha256": registration["artifactSha256"], "feature-schema": registration["featureSchemaVersion"]},
    )
    registration["artifactUri"] = f"s3://{args.bucket}/{object_name}"
    registration_path.write_text(json.dumps(registration, indent=2, sort_keys=True) + "\n", encoding="utf-8")
    print(registration["artifactUri"])


if __name__ == "__main__":
    main()
