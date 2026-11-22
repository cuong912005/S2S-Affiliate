"""Small dependency-free-of-Locust load probe for the fraud API.

Usage: python tests/fraud_python/load_fraud_service.py --requests 1000 --concurrency 25
"""

import argparse
import os
import asyncio
import statistics
from time import perf_counter
from uuid import uuid4

import httpx


async def run(base_url: str, total: int, concurrency: int) -> None:
    token = os.getenv("FRAUD_BEARER_TOKEN")
    if not token:
        raise SystemExit("Set FRAUD_BEARER_TOKEN before running the authenticated load probe")
    semaphore = asyncio.Semaphore(concurrency)
    latencies: list[float] = []
    failures: list[str] = []

    async with httpx.AsyncClient(base_url=base_url, timeout=10, headers={"Authorization": "Bearer " + token}) as client:
        async def send(index: int) -> None:
            payload = {
                "objectType": "Conversion", "objectId": str(uuid4()), "orderAmount": 100_000 + index,
                "occurredAt": "2026-09-24T00:00:00Z", "metadata": {"source": "load-test"},
            }
            async with semaphore:
                started = perf_counter()
                try:
                    response = await client.post("/api/v1/fraud/evaluate", json=payload)
                    response.raise_for_status()
                except Exception as error:
                    failures.append(type(error).__name__)
                finally:
                    latencies.append((perf_counter() - started) * 1000)

        await asyncio.gather(*(send(index) for index in range(total)))

    ordered = sorted(latencies)
    percentile = lambda value: ordered[min(len(ordered) - 1, int(len(ordered) * value))]
    print({"requests": total, "failures": len(failures), "medianMs": statistics.median(ordered), "p95Ms": percentile(0.95), "p99Ms": percentile(0.99)})
    if failures:
        raise SystemExit(1)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--base-url", default="http://localhost:8088")
    parser.add_argument("--requests", type=int, default=1000)
    parser.add_argument("--concurrency", type=int, default=25)
    args = parser.parse_args()
    asyncio.run(run(args.base_url, args.requests, args.concurrency))
