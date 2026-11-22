"""Synthetic probe: Core outbox -> Debezium -> Kafka -> Fraud -> stored result."""
from datetime import datetime, timezone
import json
import select
import subprocess
import time
from uuid import uuid4

object_id = str(uuid4())
event_id = str(uuid4())
consumer_code = '''
import json,time
from uuid import uuid4
from confluent_kafka import Consumer,TopicPartition
from fraud_shared.kafka_config import common_kafka_config
c=Consumer({**common_kafka_config(),"group.id":"vps-probe-"+str(uuid4()),"enable.auto.commit":False,"auto.offset.reset":"latest"})
topic="fraud.evaluated"
deadline=time.monotonic()+25
while True:
    metadata=c.list_topics(topic,timeout=5).topics[topic]
    if not metadata.error and metadata.partitions: break
    if time.monotonic()>deadline: raise RuntimeError("Output topic unavailable")
    time.sleep(1)
parts=[]
for pid in sorted(metadata.partitions):
    p=TopicPartition(topic,pid)
    _,end=c.get_watermark_offsets(p,timeout=20)
    parts.append(TopicPartition(topic,pid,end))
c.assign(parts)
print(json.dumps({"consumerReady":True}),flush=True)
deadline=time.monotonic()+90
try:
    while time.monotonic()<deadline:
        m=c.poll(1)
        if m is None or m.error(): continue
        result=json.loads(m.value())
        if result.get("objectId")==OBJECT_ID:
            print(json.dumps({"received":True,"scoringMode":result.get("scoringMode"),"modelVersion":result.get("modelVersion")}),flush=True)
            break
    else: raise RuntimeError("Correlated result timed out")
finally: c.close()
'''.replace("OBJECT_ID", repr(object_id))
consumer = subprocess.Popen(["k3s", "kubectl", "-n", "s2s-vps", "exec", "-i", "deployment/fraud-worker", "--", "python", "-"],
                            stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True)
try:
    consumer.stdin.write(consumer_code)
    consumer.stdin.close()
    if not select.select([consumer.stdout], [], [], 35)[0]:
        raise RuntimeError("Probe consumer startup timed out")
    line = consumer.stdout.readline()
    if not line:
        from pathlib import Path
        error = consumer.stderr.read(12000)
        state = json.loads(Path('/opt/s2s/private/data-bootstrap.json').read_text())
        for value in state.values(): error = error.replace(value, '[redacted]')
        print(json.dumps({'probe_consumer_startup_error': error[-1600:]}))
        raise RuntimeError('Probe consumer exited before readiness')
    ready = json.loads(line)
    if not ready.get("consumerReady"):
        raise RuntimeError("Probe consumer is not ready")
    now = datetime.now(timezone.utc).isoformat()
    event = {"eventId": event_id, "eventType": "ConversionCreated", "occurredAt": now, "conversionId": object_id,
             "campaignId": str(uuid4()), "orderId": "vps-smoke-" + object_id, "orderAmount": 100000,
             "commissionAmount": 1000, "convertedAt": now, "currency": "VND"}
    payload = json.dumps(event).replace("'", "''")
    statement = (f"insert into outbox_messages(id,topic,message_key,payload_json,occurred_at,created_at,row_version) "
                 f"values('{event_id}','conversion.created','{object_id}','{payload}',now(),now(),decode('0000000000000001','hex'));")
    result = subprocess.run(["k3s", "kubectl", "-n", "s2s-vps", "exec", "-i", "deployment/postgres", "--",
                             "psql", "-U", "core_runtime", "-d", "s2s_core", "-v", "ON_ERROR_STOP=1", "-At"],
                            input=statement, capture_output=True, text=True, timeout=30)
    if result.returncode:
        raise RuntimeError("Core outbox write failed")
    if not select.select([consumer.stdout], [], [], 100)[0]:
        raise RuntimeError("CDC probe timed out")
    received = json.loads(consumer.stdout.readline())
    consumer.wait(timeout=20)
    if consumer.returncode or not received.get("received"):
        raise RuntimeError("Worker output was not received")
    result = subprocess.run(["k3s", "kubectl", "-n", "s2s-vps", "exec", "deployment/postgres", "--", "psql",
                             "-U", "postgres", "-d", "s2s_fraud", "-Atc",
                             f"select count(*) from fraud_results where object_id='{object_id}'"],
                            capture_output=True, text=True, timeout=30)
    stored = result.returncode == 0 and result.stdout.strip() == "1"
    if not stored:
        raise RuntimeError("Worker result is not persisted")
    print(json.dumps({"coreOutboxToCdcToKafkaToFraud": True, "resultPersisted": stored,
                      "syntheticObjectId": object_id, **received}))
finally:
    if consumer.poll() is None:
        consumer.terminate()
