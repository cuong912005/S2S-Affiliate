"""AWS SDK uses Pod Identity/IRSA and refreshes temporary credentials itself."""
import os


def s3_client():
    import boto3

    return boto3.client("s3", region_name=os.getenv("AWS_REGION", "ap-southeast-1"))
