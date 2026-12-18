using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using S2S.Contracts.Events;
using S2S.Core.Business.Conversions;
using S2S.Core.DataAccess.Repositories.Conversions;
using S2S.Core.DataAccess.Repositories.Messaging;
using S2S.Core.Model.Messaging;
using S2S.Infrastructure.Database;
using S2S.Infrastructure.Kafka;
using S2S.SharedKernel.Authorization;
using S2S.SharedKernel.Enums;
using S2S.SharedKernel.Exceptions;

namespace S2S.Core.Business.Disputes;

public sealed class FraudReviewCommandHandler(IDbExecutor db,IUnitOfWorkFactory units,IConversionRepository conversions,
    IConversionMutationExecutor executor,IOutboxMessageRepository outbox) : IEventHandler<FraudReviewResolvedV1>
{
    private static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web);
    public async Task HandleAsync(FraudReviewResolvedV1 message,MessageContext context,CancellationToken ct=default)
    {
        await ApplyAsync(message,ct);
    }
    // Kiểm tra lại quyền và chống lặp trước khi áp dụng quyết định Fraud vào Core.
    public async Task<string> ApplyAsync(FraudReviewResolvedV1 message,CancellationToken ct)
    {
        var hash=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(message,Json))));
        await using var u=await units.BeginAsync(cancellationToken:ct); var tx=u.Transaction;
        await db.ExecuteCommandAsync("select pg_advisory_xact_lock(hashtextextended(@key,0))",new { key=$"fraud-review-command:{message.CommandId}" },tx,ct);
        var prior=await db.QuerySingleAsync<Inbox>("select request_hash,application_status from fraud_review_command_inbox where command_id=@id",new { id=message.CommandId },tx,ct);
        if(prior is not null)
        {
            if(prior.RequestHash!=hash) throw DomainException.Conflict("fraud_command_conflict","Command identity payload changed.");
            return prior.ApplicationStatus;
        }
        var status="Rejected"; var code="invalid_command";
        if(message.SchemaVersion==1 && message.CommandId!=Guid.Empty && message.EventId==message.CommandId && message.ReviewId!=Guid.Empty && message.ObjectId!=Guid.Empty)
        {
            // Tra cứu lại quyền của tác nhân từ Core. Nội dung Kafka không phải nguồn tin cậy
            // cho danh sách vai trò hoặc quyền. ACL của broker giới hạn bên được phép gửi tin.
            var admin=await db.QuerySingleAsync<bool>("select exists(select 1 from users where id=@id and role=1 and status=1 and not is_deleted)",new { id=message.ActorId },tx,ct);
            if(!admin) code="actor_no_longer_authorized";
            else if(message.ObjectType!="Conversion" || message.Action=="RecordOnly") { status="ManualAction";code="manual_action_required"; }
            else if(message.Action=="Reopen" && message.Resolution=="Valid")
            {
                var conversion=(await conversions.GetForUpdateAsync([message.ObjectId],tx,ct)).SingleOrDefault();
                if(conversion is null) code="conversion_not_found";
                else if(conversion.Status==ConversionStatus.Paid || await conversions.IsInvoicedAsync(conversion.Id,tx,ct)) { status="ManualAction";code="conversion_invoiced_or_paid"; }
                else
                {
                    await db.ExecuteCommandAsync("savepoint fraud_apply",transaction:tx,cancellationToken:ct);
                    try
                    {
                        var actor=new ConversionMutationActor(message.ActorId,"Admin",RolePermissionMap.ForRole(SystemRole.Admin).ToHashSet(),message.CorrelationId??message.CommandId.ToString());
                        await executor.ExecuteAsync(new(conversion.Id,ConversionMutationAction.Reopen,message.ExpectedConversionVersion!,"Fraud review valid",DecisionId:message.CommandId),actor,tx,ct);
                        await db.ExecuteCommandAsync("insert into conversion_decision_applications(decision_id,conversion_id,source) values(@id,@conversionId,'FraudReview')",new { id=message.CommandId,conversionId=conversion.Id },tx,ct);
                        status="Applied";code="conversion_reopened";
                    }
                    catch(DomainException e)
                    {
                        await db.ExecuteCommandAsync("rollback to savepoint fraud_apply",transaction:tx,cancellationToken:ct);
                        status=e.StatusCode==409?"Conflict":"Rejected";code=e.Code;
                    }
                }
            }
        }
        await db.ExecuteCommandAsync("insert into fraud_review_command_inbox(command_id,review_id,request_hash,application_status,result_code) values(@commandId,@reviewId,@hash,@status,@code)",new { message.CommandId,message.ReviewId,hash,status,code },tx,ct);
        // Lưu phản hồi cho Fraud cùng giao dịch với kết quả xử lý lệnh trong Core.
        var now=DateTime.UtcNow; var ack=new FraudReviewAppliedV1(Guid.NewGuid(),message.CommandId,message.ReviewId,message.ObjectId,status,code,now,message.CorrelationId);
        await outbox.AddAsync(new OutboxMessageEntity { Id=ack.EventId,Topic="fraud.review.applied.v1",MessageKey=message.CommandId.ToString(),PayloadJson=JsonSerializer.Serialize(ack,Json),OccurredAt=now,CreatedAt=now,CreatedBy=message.ActorId },tx,ct);
        await u.CommitAsync(ct);return status;
    }
    private sealed class Inbox { public string RequestHash {get;set;}=""; public string ApplicationStatus {get;set;}=""; }
}
