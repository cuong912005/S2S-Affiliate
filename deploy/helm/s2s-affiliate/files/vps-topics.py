"""Initialize the Kafka contract while preserving existing topics."""
import json
import os
from confluent_kafka.admin import AdminClient, NewTopic
from confluent_kafka import KafkaError, KafkaException
from fraud_shared.kafka_config import common_kafka_config

topics = json.loads(os.environ["RELEASE_TOPICS"])
client = AdminClient(common_kafka_config())
futures = client.create_topics(
    [NewTopic(name, num_partitions=1, replication_factor=1) for name in topics],
    operation_timeout=20, request_timeout=30)
for name, future in futures.items():
    try:
        future.result()
    except KafkaException as error:
        if error.args[0].code() != KafkaError.TOPIC_ALREADY_EXISTS:
            print(json.dumps({"topic": name, "kafka_error_code": error.args[0].code(), "kafka_error_name": error.args[0].name()}))
            raise RuntimeError("Kafka topic initialization failed") from None
print(json.dumps({"topic_contract_ready": True, "topic_count": len(topics)}))
