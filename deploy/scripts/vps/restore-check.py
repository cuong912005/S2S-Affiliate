"""Restore only database dumps to generated disposable databases, never source DBs."""
import json
from pathlib import Path
import re
import subprocess
import sys
import tarfile
from uuid import uuid4

archive = Path(sys.argv[1]).resolve()
if archive.parent != Path("/opt/s2s/private") or not re.fullmatch(r"restore-[a-f0-9]{12}\.tar\.gz", archive.name):
    raise SystemExit("Refusing an unexpected restore archive path")


def run(*arguments, data=None):
    result = subprocess.run(["k3s", "kubectl", "-n", "s2s-vps", "exec", "-i", "deployment/postgres", "--", *arguments],
                            input=data, capture_output=True, timeout=120)
    if result.returncode:
        raise RuntimeError("Restore command failed; sensitive output suppressed")
    return result.stdout.decode().strip()


created = []
checks = {}
try:
    with tarfile.open(archive, "r:gz") as package:
        for source in ("s2s_core", "s2s_fraud"):
            target = "s2s_restore_probe_" + uuid4().hex[:8] + "_" + source.removeprefix("s2s_")
            if not re.fullmatch(r"s2s_restore_probe_[a-f0-9]{8}_(core|fraud)", target):
                raise RuntimeError("Unsafe restore target")
            dump = package.extractfile("./" + source + ".dump").read()
            run("createdb", "-U", "postgres", target)
            created.append(target)
            run("pg_restore", "-U", "postgres", "--no-owner", "--no-privileges", "-d", target, data=dump)
            query = "select count(*) || ':' || md5(string_agg(version || ':' || checksum, ',' order by version)) from schema.migration_history"
            original = run("psql", "-U", "postgres", "-d", source, "-Atc", query)
            restored = run("psql", "-U", "postgres", "-d", target, "-Atc", query)
            checks[source] = {"history_matches": original == restored, "migration_count": int(restored.split(":", 1)[0])}
            if original != restored:
                raise RuntimeError("Restored migration history differs")
            table = "users" if source == "s2s_core" else "fraud_results"
            checks[source]["restored_probe_rows"] = int(run("psql", "-U", "postgres", "-d", target,
                                                            "-Atc", "select count(*) from " + table))
    print(json.dumps({"database_restore_passed": True, "checks": checks, "source_databases_overwritten": False}))
finally:
    for target in created:
        run("dropdb", "-U", "postgres", "--if-exists", target)
