"""Lưu kết luận kiểm duyệt riêng với nhãn huấn luyện và kết quả áp dụng ở Core."""
import hashlib
import json
from datetime import datetime, timezone
from uuid import UUID, uuid4


class ReviewBridgeMixin:
    # Lưu quyết định và lệnh gửi Core cùng giao dịch để không mất yêu cầu áp dụng khi tiến trình dừng.
    def resolve_review(self, review_id, request, actor_id):
        from .repository import RepositoryConflictError, RepositoryNotFoundError
        body = request.model_dump(by_alias=True, mode="json")
        body["reviewId"] = str(review_id)
        # Mã băm nhận ra nội dung đã đổi khi người dùng gửi lại cùng khóa chống lặp.
        fingerprint = hashlib.sha256(json.dumps(body, sort_keys=True, separators=(",", ":")).encode()).hexdigest()
        now = datetime.now(timezone.utc)
        with self._connect() as connection, connection.cursor() as cursor:
            # Xử lý lần lượt các yêu cầu có cùng người dùng và khóa chống lặp.
            cursor.execute("select pg_advisory_xact_lock(hashtextextended(%s,0))", (f"fraud-review:{actor_id}:{request.idempotency_key}",))
            cursor.execute("select request_hash,payload_json,application_status,result_code,delivery_status from fraud_review_commands where actor_id=%s and idempotency_key=%s", (actor_id, request.idempotency_key))
            previous = cursor.fetchone()
            if previous:
                if previous[0] != fingerprint:
                    raise RepositoryConflictError("Idempotency key was used for a different decision")
                return _command_view(previous[1], previous[2], previous[3], previous[4])
            cursor.execute("select object_id,object_type,status,updated_at,created_at from fraud_review_cases where id=%s for update", (review_id,))
            case = cursor.fetchone()
            if not case:
                raise RepositoryNotFoundError("Fraud review case was not found")
            if case[2] == "Resolved":
                raise RepositoryConflictError("Review is already resolved")
            # Kiểm tra người dùng đang kết luận dựa trên đúng phiên bản hồ sơ đã mở.
            if request.expected_updated_at != (case[3] or case[4]):
                raise RepositoryConflictError("Review changed; reload before deciding")
            if request.action == "Reopen" and (request.resolution != "Valid" or case[1] != "Conversion" or not request.expected_conversion_version):
                raise RepositoryConflictError("Reopen requires a valid conversion decision and expected version")
            command_id = uuid4()
            payload = {"eventId": str(command_id), "commandId": str(command_id), "reviewId": str(review_id),
                       "objectId": str(case[0]), "objectType": case[1], "actorId": str(actor_id),
                       "resolution": request.resolution, "action": request.action,
                       "expectedConversionVersion": request.expected_conversion_version,
                       "occurredAt": now.isoformat(), "correlationId": str(command_id), "schemaVersion": 1}
            cursor.execute("update fraud_review_cases set status='Resolved',resolution=%s,note=%s,updated_at=%s,resolved_at=%s where id=%s", (request.resolution, request.note, now, now, review_id))
            cursor.execute("insert into fraud_review_commands(command_id,review_id,actor_id,idempotency_key,request_hash,payload_json) values(%s,%s,%s,%s,%s,%s::jsonb)", (command_id,review_id,actor_id,request.idempotency_key,fingerprint,json.dumps(payload)))
            # Endpoint này không ghi vào fraud_labels. Nhãn huấn luyện
            # tiếp tục do chuyên viên phân tích xác định theo quy trình hiện hành, độc lập với các lệnh thanh toán.
            self._audit(cursor,"review.resolved","FraudReview",review_id,actor_id,None,{"commandId":str(command_id),"resolution":request.resolution,"applicationStatus":"Pending"},None)
            # Hồ sơ đã Resolved. Lệnh áp dụng vào chuyển đổi còn chờ phản hồi của Core.
            return _command_view(payload,"Pending",None,"Pending")

    # Đọc trạng thái áp dụng mới nhất của quyết định kiểm duyệt.
    def review_application(self, review_id):
        with self._connect() as connection, connection.cursor() as cursor:
            cursor.execute("select payload_json,application_status,result_code,delivery_status from fraud_review_commands where review_id=%s", (review_id,))
            row=cursor.fetchone()
            return _command_view(*row) if row else None

    def claim_review_commands(self, limit=20):
        with self._connect() as connection, connection.cursor() as cursor:
            cursor.execute("""with claim as (
                select command_id from fraud_review_commands where application_status='Pending' and next_attempt_at<=now()
                  and (lease_until is null or lease_until<now()) order by created_at limit %s for update skip locked)
                update fraud_review_commands c set lease_until=now()+interval '30 seconds',attempts=c.attempts+1
                from claim where c.command_id=claim.command_id returning c.command_id,c.payload_json""",(max(1,min(limit,100)),))
            return [{"commandId":str(row[0]),"payload":row[1]} for row in cursor.fetchall()]

    def mark_review_dispatched(self, command_id, success):
        with self._connect() as connection, connection.cursor() as cursor:
            cursor.execute("""update fraud_review_commands set delivery_status=%s,lease_until=null,
                next_attempt_at=now()+interval '30 seconds',published_at=case when %s then now() else published_at end
                where command_id=%s and application_status='Pending'""",("Published" if success else "Retrying",success,UUID(str(command_id))))

    # Đối chiếu đối tượng và kết quả cũ để ack phát lại không thay kết luận đã được Core xác nhận.
    def apply_review_ack(self, payload):
        from .repository import RepositoryConflictError
        if payload.get("schemaVersion") != 1 or payload.get("applicationStatus") not in {"Applied","Conflict","ManualAction","Rejected"}:
            raise ValueError("Invalid review acknowledgement")
        command_id=UUID(str(payload["commandId"]))
        with self._connect() as connection, connection.cursor() as cursor:
            cursor.execute("select review_id,payload_json,application_status,result_code from fraud_review_commands where command_id=%s for update",(command_id,))
            row=cursor.fetchone()
            if not row:
                return False
            if str(row[0])!=str(payload["reviewId"]) or str(row[1]["objectId"])!=str(payload["objectId"]):
                raise RepositoryConflictError("Acknowledgement target mismatch")
            if row[2]!="Pending":
                if row[2]!=payload["applicationStatus"] or row[3]!=payload.get("resultCode"):
                    raise RepositoryConflictError("Acknowledgement changed after completion")
                return False
            code=payload.get("resultCode")
            if not isinstance(code,str) or not code or len(code)>100:
                raise ValueError("Invalid acknowledgement code")
            cursor.execute("update fraud_review_commands set application_status=%s,result_code=%s,delivery_status='Acknowledged',lease_until=null,applied_at=now() where command_id=%s",(payload["applicationStatus"],code,command_id))
            return True


def _command_view(payload, status, code, delivery):
    return {"commandId":str(payload["commandId"]),"reviewId":str(payload["reviewId"]),"objectId":str(payload["objectId"]),
            "resolution":payload["resolution"],"action":payload["action"],"applicationStatus":status,
            "resultCode":code,"deliveryStatus":delivery}


def dispatch_review_commands(repository, producer, publish):
    """Chờ Kafka xác nhận trước khi đánh dấu đã gửi. Có thể phát lại cùng một lệnh."""
    count=0
    for command in repository.claim_review_commands():
        try:
            publish(producer,"fraud.review.resolved.v1",str(command["payload"]["objectId"]),json.dumps(command["payload"],separators=(",",":")))
            repository.mark_review_dispatched(command["commandId"],True)
            count+=1
        except Exception:
            repository.mark_review_dispatched(command["commandId"],False)
            raise
    return count
