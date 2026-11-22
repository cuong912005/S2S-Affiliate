from __future__ import annotations

import math
from collections.abc import Sequence


# Chặn xác suất bằng epsilon để nhóm không có mẫu không gây log hoặc phép chia vô hạn.
def population_stability_index(
    expected_proportions: Sequence[float],
    actual_values: Sequence[float],
    bins: Sequence[float],
    epsilon: float = 1e-6,
) -> float:
    """Calculate PSI against an immutable training-time probability histogram."""
    if len(bins) != len(expected_proportions) + 1:
        raise ValueError("bins must have exactly one more item than expected_proportions")
    if not actual_values:
        raise ValueError("actual_values must not be empty")
    counts = [0] * len(expected_proportions)
    for raw in actual_values:
        value = float(raw)
        if not math.isfinite(value):
            raise ValueError("actual_values must be finite")
        index = len(counts) - 1
        for candidate in range(len(counts)):
            if bins[candidate] <= value < bins[candidate + 1]:
                index = candidate
                break
        counts[index] += 1
    total = float(len(actual_values))
    psi = 0.0
    for expected, count in zip(expected_proportions, counts, strict=True):
        expected_safe = max(float(expected), epsilon)
        actual_safe = max(count / total, epsilon)
        psi += (actual_safe - expected_safe) * math.log(actual_safe / expected_safe)
    return float(psi)
