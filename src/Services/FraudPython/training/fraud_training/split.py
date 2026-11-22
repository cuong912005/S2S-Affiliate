from dataclasses import dataclass

from .dataset import TrainingSample


@dataclass(frozen=True)
class TemporalSplits:
    train: list[TrainingSample]
    validation: list[TrainingSample]
    calibration: list[TrainingSample]
    threshold: list[TrainingSample]
    test: list[TrainingSample]


# Giữ năm phần theo thứ tự thời gian để fit, calibration, chọn ngưỡng và test dùng dữ liệu tách biệt.
def temporal_split(samples: list[TrainingSample]) -> TemporalSplits:
    if len(samples) < 100:
        raise ValueError("At least 100 samples are required for the five-way temporal split")
    count = len(samples)
    boundaries = [int(count * ratio) for ratio in (0.55, 0.70, 0.80, 0.85)]
    parts = [samples[:boundaries[0]], samples[boundaries[0]:boundaries[1]], samples[boundaries[1]:boundaries[2]], samples[boundaries[2]:boundaries[3]], samples[boundaries[3]:]]
    for name, part in zip(("train", "validation", "calibration", "threshold", "test"), parts, strict=True):
        if len({item.label for item in part}) != 2:
            raise ValueError(f"Temporal {name} split does not contain both classes")
    ids = [{item.sample_id for item in part} for part in parts]
    if any(ids[left].intersection(ids[right]) for left in range(5) for right in range(left + 1, 5)):
        raise ValueError("Temporal splits overlap")
    return TemporalSplits(*parts)
