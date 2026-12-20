"""Đối chiếu dữ liệu Times, loại bản ghi trùng và chia mẫu theo nhóm sự kiện."""

import csv
import hashlib
import json
from itertools import permutations
from dataclasses import dataclass
from pathlib import Path
from typing import Any

import numpy as np
from sklearn.model_selection import StratifiedGroupKFold, StratifiedKFold, train_test_split

from .dataset import TrainingSample, load_snapshot, sha256_file
from .import_digital_advertising import _timestamp, build_samples


@dataclass(frozen=True)
class Fold:
    number: int
    fitting: np.ndarray
    calibration: np.ndarray
    threshold: np.ndarray
    test: np.ndarray
    inner: tuple[tuple[np.ndarray, np.ndarray], ...]

#Kiểm tra tính toàn vẹn của file dữ liệu bằng SHA-256.
#Loại bỏ những bản ghi trùng nhau. 
#Xác định các bản ghi thuộc cùng một nhóm sự kiện.
def audited_samples(source: Path, snapshot: Path) -> tuple[list[TrainingSample], dict[str, Any]]:
    samples, manifest = build_samples(source)
    saved_manifest = json.loads(snapshot.with_suffix(".manifest.json").read_text(encoding="utf-8"))
    if sha256_file(source) != saved_manifest["sourceSha256"] or sha256_file(snapshot) != saved_manifest["snapshotSha256"]:
        raise ValueError("Source/snapshot checksum differs from the historical manifest")
    saved = load_snapshot(snapshot)
    if samples != saved:
        raise ValueError("Source adapter no longer reproduces the historical snapshot")
    valid = {sample.sample_id: sample for sample in samples}
    retained: dict[str, TrainingSample] = {}
    source_groups: dict[str, str] = {}
    duplicates = 0
    with source.open(encoding="utf-8-sig", newline="") as handle:
        for row_number, row in enumerate(csv.DictReader(handle), start=1):
            impression = row["imprid_cr"].strip()
            row_id = "times-ad-" + hashlib.sha256(f"{impression}|{row_number}".encode()).hexdigest()[:24]
            sample = valid.get(row_id)
            if sample is None:
                continue
            # Các biến thể chung lượt hiển thị và thời điểm sẽ ở cùng một tập.
            event_key = impression + "|" + _timestamp(row["conversiontime_cr"]).isoformat()
            # So dữ liệu nguồn để loại dòng trùng. Nhãn được kiểm tra riêng.
            identity = {key: str(value).strip() for key, value in row.items() if key != "conversion_fraud"}
            identity["conversiontime_cr"] = sample.event_time.isoformat()
            fingerprint = hashlib.sha256(json.dumps(identity, sort_keys=True).encode()).hexdigest()
            previous = retained.get(fingerprint)
            if previous is not None:
                if previous.label != sample.label or previous.features != sample.features:
                    raise ValueError("Conflicting labels/features for one identical source record")
                duplicates += 1
                continue
            # Mã định danh thay thế của sự kiện ổn định và độc lập với thứ tự dòng nguồn.
            stable_id = "times-event-" + fingerprint[:24]
            retained[fingerprint] = TrainingSample(stable_id, sample.event_time, sample.label, sample.features)
            source_groups[stable_id] = hashlib.sha256(event_key.encode()).hexdigest()[:24]
    result = sorted(retained.values(), key=lambda item: item.sample_id)
    groups = np.array([str(sample.features["channel"]) for sample in result])
    return result, {
        **manifest, "historicalSnapshotSha256": saved_manifest["snapshotSha256"],
        "sourceIdentity": "deduplicate canonical source records excluding label; group impression/time variants together",
        "sourceGroups": source_groups,
        "duplicateEventsRemoved": duplicates, "evaluationRows": len(result),
        "evaluationPositiveCount": sum(sample.label for sample in result),
        "varyingSnapshotFeatures": sorted(key for key in result[0].features
                                          if len({sample.features[key] for sample in result}) > 1),
        "siteCount": len(set(groups)),
        "fraudSiteCount": len({group for group, sample in zip(groups, result, strict=True) if sample.label}),
        "evaluationSplit": "nested stratified record CV and separate site-disjoint CV; not temporal",
    }


def _both(labels: np.ndarray, indices: np.ndarray) -> bool:
    return len(indices) > 0 and len(np.unique(labels[indices])) == 2


def _inner(labels: np.ndarray, groups: np.ndarray, fitting: np.ndarray, maximum: int, seed: int, grouped: bool,
           shuffle_groups: bool = True):
    y = labels[fitting]
    for count in range(maximum, 1, -1):
        if min(np.bincount(y, minlength=2)) < count:
            continue
        for attempt in range(32 if grouped and shuffle_groups else 1):
            splitter = (StratifiedGroupKFold(count, shuffle=shuffle_groups,
                                           random_state=seed + attempt if shuffle_groups else None) if grouped
                        else StratifiedKFold(count, shuffle=True, random_state=seed))
            splits = tuple(splitter.split(np.zeros(len(y)), y, groups[fitting] if grouped else None))
            if all(_both(y, left) and _both(y, right) for left, right in splits):
                return splits
    raise ValueError("Insufficient classes/groups for inner CV")

# Chia tập training thành ba phần: fitting, calibration và threshold. Nếu grouped=True, các nhóm sự kiện không được trùng nhau giữa các phần.
def _partitions(labels: np.ndarray, groups: np.ndarray, training: np.ndarray, seed: int, grouped: bool,
                fitting_fraction: float, calibration_fraction: float, threshold_fraction: float,
                shuffle_groups: bool = True, minimum_positives: int = 1, minimum_negatives: int = 1):
    if not grouped:
        fitting, reserved = train_test_split(training, train_size=fitting_fraction, stratify=labels[training], random_state=seed)
        calibration, threshold = train_test_split(
            reserved, train_size=calibration_fraction / (calibration_fraction + threshold_fraction),
            stratify=labels[reserved], random_state=seed + 1,
        )
        return tuple(np.sort(part) for part in (fitting, calibration, threshold))
    # Cố định phương án dự phòng theo tính khả thi với 5, 4 rồi 3 phần chia theo nhóm. Ghi lại các tỷ lệ thực tế.
    for count in (5, 4, 3):
        if len(set(groups[training])) < count:
            continue
        for attempt in range(32 if shuffle_groups else 1):
            splitter = StratifiedGroupKFold(count, shuffle=shuffle_groups,
                                           random_state=seed + attempt if shuffle_groups else None)
            parts = [training[test] for _, test in splitter.split(training, labels[training], groups[training])]
            pairs = list(permutations(range(count), 2))
            if not shuffle_groups:
                pairs.sort(key=lambda pair: abs(len(parts[pair[0]]) / len(training) - calibration_fraction)
                           + abs(len(parts[pair[1]]) / len(training) - threshold_fraction))
            for left, right in pairs:
                # Giữ hai nhóm cho hiệu chỉnh và chọn ngưỡng, ghép phần còn lại để huấn luyện.
                calibration, threshold = parts[left], parts[right]
                fitting = np.concatenate([part for index, part in enumerate(parts) if index not in (left, right)])
                if all(int(labels[part].sum()) >= minimum_positives
                       and int((labels[part] == 0).sum()) >= minimum_negatives for part in (fitting, calibration, threshold)):
                    try:
                        _inner(labels, groups, fitting, 3, seed + 2, True, shuffle_groups)
                    except ValueError:
                        continue
                    return tuple(np.sort(part) for part in (fitting, calibration, threshold))
    raise ValueError("Cannot create class-complete, site-disjoint fitting/calibration/threshold partitions")


# Kiểm phân vùng để các mẫu phục vụ chọn model không xuất hiện trong tập đánh giá độc lập.
def validate_fold(fold: Fold, labels: np.ndarray, groups: np.ndarray, grouped: bool) -> None:
    parts = (fold.fitting, fold.calibration, fold.threshold, fold.test)
    if any(not _both(labels, part) for part in parts):
        raise ValueError("Every partition must contain both labels")
    for left in range(4):
        for right in range(left + 1, 4):
            if set(parts[left]) & set(parts[right]):
                raise ValueError("Sample leakage across partitions")
            if grouped and set(groups[parts[left]]) & set(groups[parts[right]]):
                raise ValueError("Site leakage across partitions")
    for train, validation in fold.inner:
        if set(train) & set(validation) or set(train) | set(validation) != set(range(len(fold.fitting))):
            raise ValueError("Inner folds must partition fitting data only")
        if not _both(labels[fold.fitting], train) or not _both(labels[fold.fitting], validation):
            raise ValueError("Inner partitions require both labels")
        if grouped and set(groups[fold.fitting[train]]) & set(groups[fold.fitting[validation]]):
            raise ValueError("Site leakage across inner folds")

# Chia thành 2 cách đánh giá: 1. đánh giá theo nhóm sự kiện (unseen_site) và 2. đánh giá theo bản ghi (record).
def evaluation_groups(samples: list[TrainingSample], source_groups: dict[str, str] | None, protocol: str) -> np.ndarray:
    event_groups = np.array([(source_groups or {}).get(sample.sample_id, sample.sample_id) for sample in samples])
    sites = np.array([str(sample.features["channel"]) for sample in samples])
    if protocol == "unseen_site":
        # Gộp các trang web cùng dùng một lượt hiển thị nguồn để mỗi trang web và mỗi sự kiện chỉ thuộc một phần chia.
        parent = {site: site for site in sites}
        def root(site):
            while parent[site] != site:
                site = parent[site]
            return site
        seen_events = {}
        for event, site in zip(event_groups, sites, strict=True):
            if event in seen_events:
                parent[root(site)] = root(seen_events[event])
            seen_events[event] = site
        return np.array([root(site) for site in sites])
    return event_groups

# Chia dữ liệu thành các fold để đánh giá chéo nested stratified theo nhóm sự kiện. Mỗi fold có ba phần: fitting, calibration và threshold, cùng với tập test độc lập.
def make_folds(samples: list[TrainingSample], config: dict[str, Any], protocol: str,
               source_groups: dict[str, str] | None = None) -> list[Fold]:
    if protocol not in {"record", "unseen_site"}:
        raise ValueError("Unknown evaluation protocol")
    grouped = protocol == "unseen_site"
    labels = np.array([sample.label for sample in samples])
    groups = evaluation_groups(samples, source_groups, protocol)
    if len({sample.sample_id for sample in samples}) != len(samples):
        raise ValueError("Duplicate sample IDs")
    fractions = [float(config[name]) for name in ("fitting_fraction", "calibration_fraction", "threshold_fraction")]
    if not np.isclose(sum(fractions), 1) or min(fractions) <= 0:
        raise ValueError("Partition fractions must be positive and sum to one")
    counts = range(int(config["outer_folds"]), 1, -1) if grouped else [int(config["outer_folds"])]
    failures = []
    for count in counts:
        try:
            if grouped and len(set(groups)) < count:
                raise ValueError("Too few sites")
            # Phân nhóm tham lam không xáo trộn giúp cân bằng các nhóm trang web lớn hơn rõ rệt trên sklearn 1.6.
            splitter = StratifiedGroupKFold(count, shuffle=not grouped,
                                           random_state=config["seed"] if not grouped else None)
            folds = []
            for number, (training, test) in enumerate(splitter.split(np.zeros(len(samples)), labels, groups)):
                seed = config["seed"] + 100 * (number + 1)
                minimum = int(config.get("minimum_partition_positives", 1))
                negatives = int(config.get("minimum_partition_negatives", 1))
                if (len(test) < int(config.get("minimum_test_samples", 1))
                        or int(labels[test].sum()) < minimum or int((labels[test] == 0).sum()) < negatives):
                    raise ValueError("Outer test partition does not meet minimum sample/class support")
                # Chia phần huấn luyện của lượt này thành ba tập. Tập test đã được giữ riêng.
                fitting, calibration, threshold = _partitions(
                    labels, groups, training, seed, True, *fractions,
                    shuffle_groups=not grouped, minimum_positives=minimum, minimum_negatives=negatives,
                )
                # Chia nhỏ tập fitting để chọn tham số mà vẫn giữ các nhóm sự kiện nguyên vẹn.
                inner = _inner(labels, groups, fitting, config["inner_folds"], seed + 2, True, not grouped)
                fold = Fold(number, fitting, calibration, threshold, np.sort(test), inner)
                validate_fold(fold, labels, groups, True)
                folds.append(fold)
            if sorted(index for fold in folds for index in fold.test) != list(range(len(samples))):
                raise ValueError("Outer test folds do not cover each sample exactly once")
            return folds
        except ValueError as error:
            failures.append(f"{count} folds: {error}")
    raise ValueError("; ".join(failures))


def fold_manifest(folds: list[Fold], samples: list[TrainingSample]) -> list[dict[str, Any]]:
    result = []
    for fold in folds:
        entry: dict[str, Any] = {"fold": fold.number, "innerFoldCount": len(fold.inner)}
        for name in ("fitting", "calibration", "threshold", "test"):
            indices = getattr(fold, name)
            entry[name] = {
                "sampleIds": [samples[index].sample_id for index in indices],
                "sampleCount": len(indices), "positiveCount": sum(samples[index].label for index in indices),
                "sites": sorted({str(samples[index].features["channel"]) for index in indices}),
            }
        entry["inner"] = [{
            "trainIds": [samples[fold.fitting[index]].sample_id for index in train],
            "validationIds": [samples[fold.fitting[index]].sample_id for index in validation],
        } for train, validation in fold.inner]
        result.append(entry)
    return result
