FROM python:3.12-slim

WORKDIR /workspace

COPY src/Services/FraudPython/shared /shared
COPY src/Services/FraudPython/training /training
RUN pip install --no-cache-dir /shared /training

ENTRYPOINT ["python", "-m", "fraud_training.train"]
CMD ["--config", "src/Services/FraudPython/training/configs/conversion_hgb_v1.yaml"]
