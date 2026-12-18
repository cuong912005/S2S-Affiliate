"""Đổi sự kiện từ Core thành yêu cầu đánh giá.

Bản tin chuyển đổi v2 mang sẵn thông tin lượt nhấp, kể cả khi hai bản tin
nằm ở các phân vùng Kafka khác nhau.
"""
from typing import Any

from .models import ClickReceivedEvent, ConversionCreatedEvent, FraudEvaluationRequest


# Ưu tiên ngữ cảnh click được chụp trong event để conversion không phụ thuộc thứ tự giao giữa các partition.
def evaluation_request(topic: str, payload: dict[str, Any]) -> FraudEvaluationRequest:
    raw_metadata = payload.get("metadata")
    metadata = {str(k): str(v) for k, v in raw_metadata.items() if v is not None} if isinstance(raw_metadata, dict) else {}
    # Kiểm tra payload theo hợp đồng của topic. Click lấy thời điểm từ clicked_at.
    if topic == "click.received":
        event = ClickReceivedEvent.model_validate(payload)
        for key, value in (("source", event.source), ("subId", event.sub_id)):
            if value is not None:
                metadata[key] = value
        return FraudEvaluationRequest(objectType="Click", objectId=event.click_id,
            campaignId=event.campaign_id, publisherId=event.publisher_id,
            ipAddress=event.ip_address, userAgent=event.user_agent,
            occurredAt=event.clicked_at, metadata=metadata)
    event = ConversionCreatedEvent.model_validate(payload)
    metadata["orderId"] = event.order_id
    if event.click_id:
        metadata["clickId"] = str(event.click_id)
    for key, value in (("currency", event.currency), ("source", event.source), ("subId", event.sub_id),
                       ("deviceId", payload.get("deviceId")),
                       ("clickTimestamp", event.clicked_at.isoformat() if event.clicked_at else payload.get("clickTimestamp")),
                       ("signatureValid", str(event.signature_valid).lower() if event.signature_valid is not None else None)):
        if value is not None:
            metadata[key] = str(value)
    # Conversion lấy thời điểm từ converted_at. Phiên bản ngữ cảnh cho biết có thể tra click cũ hay không.
    metadata["contextVersion"] = "2" if event.schema_version >= 2 else "1"
    return FraudEvaluationRequest(objectType="Conversion", objectId=event.conversion_id,
        campaignId=event.campaign_id, publisherId=event.publisher_id,
        ipAddress=event.ip_address, userAgent=event.user_agent, orderAmount=event.order_amount,
        occurredAt=event.converted_at, metadata=metadata)
