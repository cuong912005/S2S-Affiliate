from pathlib import Path

from evaluate_fraud_dataset import calculate_metrics, evaluate_dataset


DATASET = Path(__file__).with_name("data") / "fraud_transactions.csv"


def test_metric_calculation_handles_expected_confusion_matrix() -> None:
    metrics = calculate_metrics(tp=35, fp=5, tn=45, fn=15)

    assert metrics["precision"] == 0.875
    assert metrics["recall"] == 0.7
    assert metrics["f1"] == 0.7777777777777777
    assert metrics["accuracy"] == 0.8


def test_default_fraud_dataset_is_stable_and_evaluates_real_service() -> None:
    report = evaluate_dataset(DATASET)

    assert report["sampleCount"] == 100
    assert report["classDistribution"] == {"normal": 50, "fraud": 50}
    assert report["confusionMatrix"] == {"TP": 35, "FP": 5, "TN": 45, "FN": 15}
    assert report["metrics"] == {
        "precision": 0.875,
        "recall": 0.7,
        "f1": 0.7778,
        "accuracy": 0.8,
    }
