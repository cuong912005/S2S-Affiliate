"""Bound S2S log indices by age (7 days) and aggregate primary storage (4 GiB)."""
import base64
import json
import os
import time
import urllib.parse
import urllib.request

BUDGET = 4 * 1024**3
AGE_MS = 7 * 86400 * 1000


def select_deletions(indices, now_ms):
    ordered = sorted(indices, key=lambda row: int(row["creation.date"]))
    total = sum(int(row.get("pri.store.size") or 0) for row in ordered)
    selected = []
    for row in ordered:
        # Luôn giữ chỉ mục đang ghi của ngày hiện tại, kể cả khi riêng nó đã vượt giới hạn dung lượng.
        if row["index"] == "s2s-logs-" + time.strftime("%Y.%m.%d", time.gmtime(now_ms / 1000)):
            continue
        size = int(row.get("pri.store.size") or 0)
        if now_ms - int(row["creation.date"]) >= AGE_MS or total > BUDGET:
            selected.append(row["index"])
            total -= size
    return selected, total


def main():
    auth = base64.b64encode(("s2s_retention:" + os.environ["RETENTION_PASSWORD"]).encode()).decode()

    def request(path, method="GET"):
        req = urllib.request.Request("http://elasticsearch:9200" + path, method=method,
                                     headers={"Authorization": "Basic " + auth})
        with urllib.request.urlopen(req, timeout=20) as response:
            return json.load(response)

    rows = request("/_cat/indices/s2s-logs-*?format=json&bytes=b&h=index,creation.date,pri.store.size")
    selected, remaining = select_deletions(rows, int(time.time() * 1000))
    for name in selected:
        if not name.startswith("s2s-logs-"):
            raise RuntimeError("Unexpected index outside retention scope")
        request("/" + urllib.parse.quote(name, safe=""), "DELETE")
    print(json.dumps({"deleted_indices": selected, "remaining_primary_bytes": remaining,
                      "budget_bytes": BUDGET, "active_index_over_budget": remaining > BUDGET}))


if __name__ == "__main__":
    main()
