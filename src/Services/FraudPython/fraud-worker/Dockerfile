FROM python:3.12-slim

WORKDIR /app

COPY src/Services/FraudPython/shared /shared
COPY src/Services/FraudPython/fraud-worker/requirements.txt /app/requirements.txt
RUN pip install --no-cache-dir -r /app/requirements.txt

COPY src/Services/FraudPython/fraud-worker/app /app/app

CMD ["python", "-m", "app.main"]
