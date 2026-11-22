"""Kafka transport settings shared by every runtime producer and consumer."""
import os


# Producer và consumer phải dùng cùng cấu hình bảo mật để các đường retry không lệch kết nối chính.
def common_kafka_config(bootstrap_servers: str | None = None) -> dict[str, str]:
    protocol = os.getenv("KAFKA_SECURITY_PROTOCOL", "PLAINTEXT").upper()
    if protocol not in {"PLAINTEXT", "SSL", "SASL_SSL", "SASL_PLAINTEXT"}:
        raise ValueError("Invalid KAFKA_SECURITY_PROTOCOL")
    config = {
        "bootstrap.servers": bootstrap_servers or os.environ["KAFKA_BOOTSTRAP_SERVERS"],
        "security.protocol": protocol,
    }
    if protocol.startswith("SASL_"):
        for setting, variable in (
            ("sasl.mechanism", "KAFKA_SASL_MECHANISM"),
            ("sasl.username", "KAFKA_SASL_USERNAME"),
            ("sasl.password", "KAFKA_SASL_PASSWORD"),
        ):
            value = os.getenv(variable, "SCRAM-SHA-512" if setting == "sasl.mechanism" else "")
            if not value.strip():
                raise ValueError(f"Missing {variable}")
            config[setting] = value
    if os.getenv("KAFKA_SSL_CA_LOCATION"):
        config["ssl.ca.location"] = os.environ["KAFKA_SSL_CA_LOCATION"]
    return config
