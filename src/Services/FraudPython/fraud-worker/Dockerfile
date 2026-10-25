FROM python:3.12-slim

WORKDIR /app
ENV PYTHONDONTWRITEBYTECODE=1 PYTHONUNBUFFERED=1

COPY src/Services/FraudPython/shared /shared
COPY src/Services/FraudPython/fraud-worker/requirements.txt /app/requirements.txt
RUN pip install --no-cache-dir -r /app/requirements.txt

COPY src/Services/FraudPython/fraud-worker/app /app/app

USER 10001:10001
CMD ["python", "-m", "app.main"]
