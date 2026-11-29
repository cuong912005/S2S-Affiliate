"""Deletion safeguards for the VPS log retention job."""
import importlib.util
from pathlib import Path
import time

MODULE = Path(__file__).resolve().parents[2] / "deploy/vps/elk/retention.py"
SPEC = importlib.util.spec_from_file_location("elk_retention", MODULE)
retention = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(retention)
NOW = 1795478400000  # 2026-11-24 UTC
DAY = 86400000


def row(days, size):
    created = NOW - days * DAY
    return {"index": "s2s-logs-" + time.strftime("%Y.%m.%d", time.gmtime(created / 1000)),
            "creation.date": str(created), "pri.store.size": str(size)}


def test_expired_indices_are_removed_even_below_storage_budget():
    expired, recent = row(8, 100), row(1, 100)
    names, remaining = retention.select_deletions([recent, expired], NOW)
    assert names == [expired["index"]]
    assert remaining == 100


def test_storage_pressure_removes_oldest_indices_first():
    gib = 1024**3
    oldest, middle, today = row(3, 2 * gib), row(1, 2 * gib), row(0, gib)
    names, remaining = retention.select_deletions([middle, today, oldest], NOW)
    assert names == [oldest["index"]]
    assert remaining == 3 * gib


def test_current_write_index_is_never_deleted_even_when_over_budget():
    today = row(0, retention.BUDGET + 1)
    names, remaining = retention.select_deletions([today], NOW)
    assert names == []
    assert remaining > retention.BUDGET


def test_recent_logs_below_budget_are_preserved():
    assert retention.select_deletions([row(1, 100), row(0, 200)], NOW) == ([], 300)
