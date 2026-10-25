import csv
import sys
from pathlib import Path


ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "src/Services/FraudPython/shared"))
sys.path.insert(0, str(ROOT / "src/Services/FraudPython/training"))

from fraud_shared.ml.feature_schema import FEATURE_NAMES
from fraud_training.import_digital_advertising import build_samples


def test_digital_advertising_adapter_builds_schema_and_records_caveats(tmp_path: Path) -> None:
    source = tmp_path / "train.csv"
    fields = [
        "imprid_cr",
        "conversiontime_cr",
        "conversionDurationInMillis_cr",
        "siteId_cr",
        "browserId_cr",
        "ip_cr",
        "conversion_fraud",
    ]
    with source.open("w", encoding="utf-8", newline="") as handle:
        writer = csv.DictWriter(handle, fieldnames=fields)
        writer.writeheader()
        for index in range(100):
            writer.writerow(
                {
                    "imprid_cr": f"impression-{index}",
                    "conversiontime_cr": "1.62E+12",
                    "conversionDurationInMillis_cr": "2500" if index else "",
                    "siteId_cr": "42",
                    "browserId_cr": "7",
                    "ip_cr": "XXX.XXX.XXX.XXX" if index else "",
                    "conversion_fraud": "TRUE" if index % 5 == 0 else "FALSE",
                }
            )

    samples, manifest = build_samples(source)

    assert len(samples) == 100
    assert set(samples[0].features) == set(FEATURE_NAMES)
    assert sum(sample.label for sample in samples) == 20
    assert {sample.features["order_amount_log"] for sample in samples} == {0.0}
    assert {sample.features["currency"] for sample in samples} == {"Unknown"}
    assert manifest["pointInTimeCorrect"] is False
    assert manifest["distinctEventTimeCount"] == 1
    assert manifest["proxyFeatures"] == {"channel": "siteId_cr", "browser_family": "browserId_cr"}
