from pathlib import Path
import runpy

import pytest
import yaml

ROOT = Path(__file__).resolve().parents[2]
promote = runpy.run_path(str(ROOT / "deploy/scripts/promote_gitops.py"))["promote"]


def test_promotion_copies_release_chart_and_pins_every_image(tmp_path):
    destination = tmp_path / "gitops"
    templates = destination / "deploy/helm/s2s-affiliate/templates"
    templates.mkdir(parents=True)
    (templates / "removed.yaml").write_text("old template")
    unrelated = destination / "operator-notes.txt"
    unrelated.write_text("keep")
    tag = "a" * 40
    promote(ROOT, destination, tag, "ghcr.io/test-owner")
    release = yaml.safe_load((templates.parent / "values-gitops.yaml").read_text())
    defaults = yaml.safe_load((ROOT / "deploy/helm/s2s-affiliate/values.yaml").read_text())
    assert release["imageTags"] == {name: tag for name in defaults["imageTags"]}
    assert release["imageTag"] == release["migration"]["imageTag"] == tag
    assert release["imageRegistry"] == "ghcr.io/test-owner"
    assert release["imagePullSecrets"] == [{"name": "s2s-ghcr"}]
    assert not (templates / "removed.yaml").exists()
    assert (templates / "apps.yaml").read_bytes() == (ROOT / "deploy/helm/s2s-affiliate/templates/apps.yaml").read_bytes()
    assert unrelated.read_text() == "keep"
    assert (destination / "deploy/staging/values-local.yaml").is_file()


@pytest.mark.parametrize("tag", ["latest", "short-sha", "b" * 39])
def test_invalid_release_does_not_modify_gitops_checkout(tmp_path, tag):
    destination = tmp_path / "gitops"
    with pytest.raises(ValueError, match="full application commit SHA"):
        promote(ROOT, destination, tag, "ghcr.io/test-owner")
    assert not destination.exists()


def test_source_checkout_cannot_be_used_as_destination():
    with pytest.raises(ValueError, match="separate"):
        promote(ROOT, ROOT, "a" * 40, "ghcr.io/test-owner")


def test_release_pins_two_api_replicas_without_changing_immutable_images(tmp_path):
    destination = tmp_path / "gitops"
    promote(ROOT, destination, "c" * 40, "ghcr.io/test-owner", replicas={"core-dashboard-api": 2, "core-management-api": 2})
    release = yaml.safe_load((destination / "deploy/helm/s2s-affiliate/values-gitops.yaml").read_text())
    assert release["workloads"]["core-dashboard-api"]["replicas"] == 2
    assert release["workloads"]["core-management-api"]["replicas"] == 2
    assert set(release["imageTags"].values()) == {"c" * 40}
