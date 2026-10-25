"""Inspect AWS access, Free Tier and regional EC2 state without changing AWS resources.

Use AWS CLI's existing login profile. Never persist credentials, account IDs, ARNs,
resource IDs, public IPs or raw AWS error messages in the report.
"""
import argparse
from concurrent.futures import ThreadPoolExecutor
from datetime import datetime, timezone
import json
import os
from pathlib import Path
import re
import shutil
import subprocess


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--profile", default="s2s-free")
    parser.add_argument("--region")
    parser.add_argument("--output", type=Path, default=Path("artifacts/aws-readiness/current.json"))
    args = parser.parse_args()
    candidate = Path(os.environ.get("LOCALAPPDATA", "")) / "Programs/Amazon/AWSCLIV2/aws.exe"
    executable = str(candidate) if candidate.is_file() else shutil.which("aws")
    if not executable:
        raise SystemExit("AWS CLI is not installed or visible in this shell.")

    def call(service, operation, *extra, region="us-east-1"):
        command = [executable, service, operation, "--profile", args.profile,
                   "--region", region, "--output", "json", "--no-cli-pager",
                   "--cli-connect-timeout", "10", "--cli-read-timeout", "20", *extra]
        try:
            result = subprocess.run(command, capture_output=True, text=True, timeout=45)
        except subprocess.TimeoutExpired:
            return {"ok": False, "error": "ClientTimeout"}
        if result.returncode:
            match = re.search(r"An error occurred \(([^)]+)\)", result.stderr)
            return {"ok": False, "error": match.group(1) if match else "CliConfigurationOrNetworkError"}
        try:
            return {"ok": True, "data": json.loads(result.stdout)}
        except json.JSONDecodeError:
            return {"ok": False, "error": "InvalidCliJson"}

    configured = subprocess.run([executable, "configure", "get", "region", "--profile", args.profile],
                                capture_output=True, text=True, timeout=15)
    region = args.region or configured.stdout.strip() or "ap-southeast-1"
    if not re.fullmatch(r"[a-z]{2}(?:-[a-z]+)+-\d+", region):
        raise SystemExit("Invalid configured AWS region; no API requests were made.")
    report = {"time": datetime.now(timezone.utc).isoformat(), "profile": args.profile,
              "region": region, "readOnly": True, "regionalInventoryOnly": True}
    identity = call("sts", "get-caller-identity")
    if identity["ok"]:
        arn = identity["data"].get("Arn", "")
        principal = "root" if arn.endswith(":root") else (
            "assumed-role" if ":assumed-role/" in arn else "iam-user-or-federated")
        report["authentication"] = {"ok": True, "principalType": principal}
    else:
        report["authentication"] = identity

    if identity["ok"]:
        probes = {
            "accountInformation": ("account", "get-account-information", "--query",
                                   "{createdAt:AccountCreatedDate,state:AccountState}"),
            "freeTierPlan": ("freetier", "get-account-plan-state", "--query",
                             "{plan:accountPlanType,status:accountPlanStatus,credits:accountPlanRemainingCredits,expiresAt:accountPlanExpirationDate}"),
            "freeTierUsage": ("freetier", "get-free-tier-usage", "--query",
                              "freeTierUsages[].{service:service,region:region,actual:actualUsageAmount,forecast:forecastedUsageAmount,limit:limit,unit:unit}"),
            "instances": ("ec2", "describe-instances", "--query",
                          "Reservations[].Instances[].{state:State.Name,type:InstanceType}"),
            "volumes": ("ec2", "describe-volumes", "--query",
                        "Volumes[].{state:State,type:VolumeType,sizeGiB:Size}"),
            "publicAddresses": ("ec2", "describe-addresses", "--query",
                                "Addresses[].{associated:AssociationId!=`null`}"),
            "natGateways": ("ec2", "describe-nat-gateways", "--query",
                            "NatGateways[].{state:State}"),
            "eligibleInstances": ("ec2", "describe-instance-types", "--filters",
                                  "Name=free-tier-eligible,Values=true", "--query",
                                  "InstanceTypes[].{type:InstanceType,vcpus:VCpuInfo.DefaultVCpus,memoryMiB:MemoryInfo.SizeInMiB,architectures:ProcessorInfo.SupportedArchitectures}"),
        }

        def probe(item):
            name, command = item
            target_region = region if name in {
                "instances", "volumes", "publicAddresses", "natGateways", "eligibleInstances"
            } else "us-east-1"
            return name, call(*command, region=target_region)

        with ThreadPoolExecutor(max_workers=4) as executor:
            for name, result in executor.map(probe, probes.items()):
                report[name] = result

        summary = {}
        for name in ("instances", "volumes", "publicAddresses", "natGateways"):
            result = report[name]
            if result["ok"]:
                summary[name] = len(result["data"])
        if report["instances"]["ok"]:
            summary["nonTerminatedInstances"] = sum(
                item["state"] != "terminated" for item in report["instances"]["data"])
        if report["volumes"]["ok"]:
            summary["totalVolumeGiB"] = sum(item["sizeGiB"] for item in report["volumes"]["data"])
        if report["freeTierUsage"]["ok"]:
            summary["freeTierUsageRecords"] = len(report["freeTierUsage"]["data"] or [])
        if report["eligibleInstances"]["ok"]:
            report["eligibleInstances"]["data"].sort(key=lambda item: item["type"])
        report["summary"] = summary

    args.output.parent.mkdir(parents=True, exist_ok=True)
    args.output.write_text(json.dumps(report, indent=2), encoding="utf-8")
    print(json.dumps(report, indent=2))
    return 0 if report["authentication"]["ok"] else 1


if __name__ == "__main__":
    raise SystemExit(main())
