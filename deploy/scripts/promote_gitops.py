"""Copy the tested chart and promote one immutable release into the GitOps checkout."""
import argparse
from pathlib import Path
import re
import shutil

import yaml


def promote(source: Path, destination: Path, tag: str, registry: str, replicas: dict[str, int] | None = None) -> None:
    if not re.fullmatch(r"[a-f0-9]{40}", tag):
        raise ValueError("Release tag must be a full application commit SHA")
    source, destination = source.resolve(), destination.resolve()
    if source == destination:
        raise ValueError("The application and GitOps checkouts must be separate")
    chart_relative = Path("deploy/helm/s2s-affiliate")
    source_chart = source / chart_relative
    target_chart = destination / chart_relative
    # Copy exact release templates, removing templates removed from the application.
    target_templates = target_chart / "templates"
    if target_templates.exists():
        if not target_templates.resolve().is_relative_to(destination):
            raise ValueError("GitOps templates resolve outside the target checkout")
        shutil.rmtree(target_templates)
    shutil.copytree(source_chart, target_chart, dirs_exist_ok=True)
    local_values = destination / "deploy/staging/values-local.yaml"
    local_values.parent.mkdir(parents=True, exist_ok=True)
    shutil.copy2(source / "deploy/staging/values-local.yaml", local_values)
    defaults = yaml.safe_load((source_chart / "values.yaml").read_text(encoding="utf-8"))
    if replicas and any(name not in defaults["workloads"] or not isinstance(count,int) or count < 1 or count > 10 for name,count in replicas.items()):
        raise ValueError("Replica overrides must name existing workloads and use 1..10 replicas")
    release = {
        "imageRegistry": registry.rstrip("/"),
        "imagePullSecrets": [{"name": "s2s-ghcr"}],
        "imageTag": tag,
        "imageTags": {name: tag for name in defaults["imageTags"]},
        "migration": {"imageTag": tag},
    }
    if replicas:
        release["workloads"] = {name: {"replicas": count} for name,count in replicas.items()}
    (target_chart / "values-gitops.yaml").write_text(
        "# Written by CI after all tests and image publishes succeed.\n"
        + yaml.safe_dump(release, sort_keys=False), encoding="utf-8")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--source", type=Path, default=Path("."))
    parser.add_argument("--destination", type=Path, required=True)
    parser.add_argument("--tag", required=True)
    parser.add_argument("--registry", required=True)
    parser.add_argument("--replicas", action="append", default=[], metavar="WORKLOAD=COUNT")
    options = parser.parse_args()
    replicas = dict((name, int(count)) for name,count in (value.split("=",1) for value in options.replicas))
    promote(options.source, options.destination, options.tag, options.registry, replicas=replicas)
    print("GitOps chart and all application/migration image tags promoted:", options.tag)
