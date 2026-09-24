import csv
from datetime import datetime

from evaluate_fraud_ecommerce import CleanRow, evaluate, load_and_clean, select_temporal_test


FIELDNAMES = [
    "user_id",
    "signup_time",
    "purchase_time",
    "purchase_value",
    "device_id",
    "source",
    "browser",
    "sex",
    "age",
    "ip_address",
    "class",
]


def test_cleaner_drops_invalid_rows_and_duplicate_users_then_splits_by_time(tmp_path) -> None:
    dataset = tmp_path / "Fraud_Data.csv"
    rows = [
        ["u2", "2015-01-01 00:00:00", "2015-03-01 00:00:00", "20", "d2", "Ads", "Chrome", "M", "30", "3232235777", "1"],
        ["u1", "2015-01-01 00:00:00", "2015-01-02 00:00:00", "10", "d1", "SEO", "Firefox", "F", "25", "3232235778", "0"],
        ["u1", "2015-01-01 00:00:00", "2015-02-01 00:00:00", "30", "d1", "SEO", "Firefox", "F", "25", "3232235778", "0"],
        ["u3", "2015-01-01 00:00:00", "2015-04-01 00:00:00", "-1", "d3", "Direct", "Safari", "F", "40", "3232235779", "0"],
    ]
    with dataset.open("w", encoding="utf-8", newline="") as handle:
        writer = csv.writer(handle)
        writer.writerow(FIELDNAMES)
        writer.writerows(rows)

    cleaned, stats = load_and_clean(dataset)
    test_rows, split_index = select_temporal_test(cleaned, 0.5)

    assert stats == {
        "inputRows": 4,
        "droppedInvalidRows": 1,
        "removedDuplicateRows": 1,
        "validRows": 2,
    }
    assert [row.sample_id for row in cleaned] == ["fraudecom-u1", "fraudecom-u2"]
    assert split_index == 1
    assert [row.sample_id for row in test_rows] == ["fraudecom-u2"]


def test_external_evaluator_uses_the_real_service_decision() -> None:
    rows = [
        CleanRow("normal", datetime(2015, 1, 1), "192.0.2.1", "Chrome", 30, 0, "Ads", "Chrome", "d1", 3600),
        CleanRow("fraud", datetime(2015, 1, 2), "192.0.2.2", "Firefox", 130, 1, "SEO", "Firefox", "d2", 60),
    ]

    report = evaluate(rows, amount_scale=25_000)

    assert report["confusionMatrix"] == {"TP": 1, "FP": 0, "TN": 1, "FN": 0}
    assert report["metrics"]["precision"] == 1
    assert report["metrics"]["recall"] == 1
    assert report["metrics"]["f1"] == 1
