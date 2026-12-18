"""Mô hình và cách chuẩn bị đặc trưng theo từng lượt chia của thực nghiệm Times."""

from typing import Any

import numpy as np
import pandas as pd
from sklearn.dummy import DummyClassifier
from sklearn.ensemble import HistGradientBoostingClassifier
from sklearn.feature_extraction import DictVectorizer
from sklearn.linear_model import LogisticRegression
from sklearn.metrics import average_precision_score
from sklearn.pipeline import Pipeline
from sklearn.preprocessing import OrdinalEncoder, StandardScaler
from fraud_shared.ml.feature_schema import FEATURE_NAMES

from .dataset import TrainingSample


# Bộ engineered giữ ba cột full và thêm hai cột từ thời lượng.
FEATURE_SETS = {
    "duration": ("duration",),
    "duration_browser": ("duration", "browser"),
    "duration_site": ("duration", "site"),
    "full": ("duration", "browser", "site"),
    "engineered": ("duration", "duration_log", "duration_missing", "browser", "site"),
    "runtime_schema": FEATURE_NAMES,
}


def features(samples: list[TrainingSample], feature_set: str) -> list[dict[str, float | str]]:
    if feature_set not in FEATURE_SETS:
        raise ValueError("Unknown feature set")
    if feature_set == "runtime_schema":
        if any(set(sample.features) != set(FEATURE_NAMES) for sample in samples):
            raise ValueError("Runtime-schema baseline needs the complete serving schema")
        return [dict(sample.features) for sample in samples]
    result = []
    for sample in samples:
        # Thời lượng tính bằng giây. Giá trị âm đánh dấu trường hợp thiếu.
        duration = float(sample.features.get("click_to_conversion_seconds", -1))
        if not np.isfinite(duration):
            raise ValueError("Duration must be finite")
        # Log thu hẹp chênh lệch thời lượng lớn. Cờ thiếu giúp phân biệt với 0 giây.
        values = {
            "duration": duration, "duration_log": float(np.log1p(max(0, duration))),
            "duration_missing": float(duration < 0), "browser": str(sample.features.get("browser_family", "Unknown")),
            "site": str(sample.features.get("channel", "Unknown")),
        }
        # Xuất đúng các cột đã chọn cho lần chạy này.
        result.append({name: values[name] for name in FEATURE_SETS[feature_set]})
    return result


class DurationRule:
    """One duration threshold, direction/cut fitted on training labels only."""

    def fit(self, values: list[dict], labels: np.ndarray):
        durations = np.array([row["duration"] for row in values])
        candidates = np.unique(np.quantile(durations, np.linspace(0, 1, 129)))
        best = (-1.0, 0, 0.0)
        for direction in (-1, 1):
            for cut in candidates:
                probability = (durations <= cut if direction == -1 else durations >= cut).astype(float)
                score = float(average_precision_score(labels, probability))
                if score > best[0]:
                    best = (score, direction, float(cut))
        self.direction_, self.cut_ = best[1:]
        return self

    def predict_proba(self, values: list[dict]) -> np.ndarray:
        durations = np.array([row["duration"] for row in values])
        probability = (durations <= self.cut_ if self.direction_ == -1 else durations >= self.cut_).astype(float)
        return np.column_stack((1 - probability, probability))


class Estimator:
    def __init__(self, name: str, parameters: dict[str, Any], seed: int, feature_set: str):
        self.name, self.parameters, self.seed, self.feature_set = name, parameters, seed, feature_set
        self.columns = list(FEATURE_SETS[feature_set])
        self.categories = [name for name in self.columns if name in {"browser", "site"}]
        self.encoder = None
        if name == "catboost":
            from catboost import CatBoostClassifier
            self.model = CatBoostClassifier(
                **parameters, random_seed=seed, auto_class_weights="Balanced", verbose=False,
                thread_count=1, allow_writing_files=False,
            )
        elif name == "tabpfn":
            import torch
            from tabpfn import TabPFNClassifier
            torch.set_num_threads(1)
            self.model = TabPFNClassifier(
                **parameters, random_state=seed,
                categorical_features_indices=[self.columns.index(name) for name in self.categories],
            )
        elif name == "duration_rule":
            self.model = DurationRule()
        else:
            classifier = {
                "dummy": lambda: DummyClassifier(strategy="prior", random_state=seed),
                "logistic": lambda: LogisticRegression(**parameters, class_weight="balanced", max_iter=2000, random_state=seed),
                "hgb": lambda: HistGradientBoostingClassifier(**parameters, class_weight="balanced", early_stopping=False, random_state=seed),
            }[name]()
            steps = [("vectorizer", DictVectorizer(sparse=False))]
            if name == "logistic":
                steps.append(("scaler", StandardScaler()))
            self.model = Pipeline([*steps, ("classifier", classifier)])

    def _input(self, values: list[dict], fit: bool = False):
        if self.name not in {"catboost", "tabpfn"}:
            return values
        frame = pd.DataFrame(values, columns=self.columns)
        if self.name == "catboost":
            return frame
        matrix = frame.to_numpy(dtype=object)
        positions = [self.columns.index(name) for name in self.categories]
        if positions:
            if fit:
                # TabPFN học mã trình duyệt và trang từ tập huấn luyện. Nhóm mới nhận mã -1.
                self.encoder = OrdinalEncoder(handle_unknown="use_encoded_value", unknown_value=-1)
                matrix[:, positions] = self.encoder.fit_transform(frame[self.categories])
            else:
                matrix[:, positions] = self.encoder.transform(frame[self.categories])
        return matrix.astype(float)

    def fit(self, values: list[dict], labels: np.ndarray):
        transformed = self._input(values, fit=True)
        if self.name == "catboost":
            # CatBoost nhận trình duyệt và mã trang dưới dạng biến phân loại.
            self.model.fit(transformed, labels, cat_features=self.categories)
        else:
            self.model.fit(transformed, labels)
        return self

    def probability(self, values: list[dict]) -> np.ndarray:
        # Cột 1 là xác suất thuộc lớp gian lận.
        probability = np.asarray(self.model.predict_proba(self._input(values))[:, 1], dtype=float)
        if probability.shape != (len(values),) or not np.isfinite(probability).all() or np.any((probability < 0) | (probability > 1)):
            raise ValueError("Invalid model probabilities")
        return probability


class SigmoidCalibrator:
    """Học hàm sigmoid trên điểm dự đoán từ tập hiệu chỉnh."""

    @staticmethod
    def _logits(probability: np.ndarray) -> np.ndarray:
        clipped = np.clip(probability, 1e-6, 1 - 1e-6)
        return np.log(clipped / (1 - clipped)).reshape(-1, 1)

    def fit(self, probability: np.ndarray, labels: np.ndarray):
        if len(np.unique(labels)) != 2:
            raise ValueError("Calibration requires both classes")
        self.model = LogisticRegression(C=1e6, max_iter=2000).fit(self._logits(probability), labels)
        return self

    def probability(self, probability: np.ndarray) -> np.ndarray:
        return self.model.predict_proba(self._logits(probability))[:, 1]


# Chọn tham số trên phần phát triển của fold để nhãn test không tác động quá trình chọn model.
def tune(name: str, values: list[dict], labels: np.ndarray, splits: tuple, config: dict,
         seed: int, feature_set: str) -> tuple[dict, list[dict]]:
    candidates = config.get(f"{name}_candidates", [config.get("tabpfn_parameters", {}) if name == "tabpfn" else {}])
    reports = []
    # Mô hình TabPFN được huấn luyện trước và cố định, không dò lưới tham số theo từng bộ dữ liệu.
    if name in {"tabpfn", "dummy", "duration_rule"}:
        return candidates[0], reports
    for parameters in candidates:
        scores = []
        for inner_fold, (train, validation) in enumerate(splits):
            estimator = Estimator(name, parameters, seed + inner_fold, feature_set)
            estimator.fit([values[index] for index in train], labels[train])
            probability = estimator.probability([values[index] for index in validation])
            scores.append(float(average_precision_score(labels[validation], probability)))
        reports.append({"parameters": parameters, "innerAveragePrecision": scores, "meanAP": float(np.mean(scores))})
    # Chọn tham số có AP trung bình cao nhất trên các lượt chia bên trong fitting.
    best = max(range(len(reports)), key=lambda index: reports[index]["meanAP"])
    return candidates[best], reports
