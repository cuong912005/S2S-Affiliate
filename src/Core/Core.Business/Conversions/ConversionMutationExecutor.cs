using System.Data;
using System.Text.Json;
using S2S.Contracts.Conversions;
using S2S.Contracts.Events;
using S2S.Contracts.Notifications;
using S2S.Core.Business.Concurrency;
using S2S.Core.DataAccess.Repositories.Audit;
using S2S.Core.DataAccess.Repositories.Conversions;
using S2S.Core.DataAccess.Repositories.Messaging;
using S2S.Core.Model.Audit;
using S2S.Core.Model.Conversions;
using S2S.Core.Model.Messaging;
using S2S.Infrastructure.Database;
using S2S.SharedKernel.Authorization;
using S2S.SharedKernel.Enums;
using S2S.SharedKernel.Events;
using S2S.SharedKernel.Exceptions;

namespace S2S.Core.Business.Conversions;

public sealed class ConversionMutationExecutor(
    IConversionRepository conversionRepository,
    IAuditLogRepository auditLogRepository,
    IOutboxMessageRepository outboxMessageRepository,
    IDbExecutor db) : IConversionMutationExecutor
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    // Kiểm tra quyền, khóa đơn và ghi nhật ký cùng sự kiện trong giao dịch của bên gọi.
    public async Task<ConversionEntity> ExecuteAsync(ConversionMutationCommand command, ConversionMutationActor actor,
        IDbTransaction transaction, CancellationToken cancellationToken = default)
    {
        var permission = command.Action switch
        {
            ConversionMutationAction.Approve => Permissions.Conversions.Approve,
            ConversionMutationAction.Reject => Permissions.Conversions.Reject,
            ConversionMutationAction.MarkFraud => Permissions.Conversions.MarkFraud,
            ConversionMutationAction.Cancel => Permissions.Conversions.Cancel,
            ConversionMutationAction.Refund => Permissions.Conversions.Refund,
            ConversionMutationAction.AdjustRevenue or ConversionMutationAction.AdjustSaleAmount => Permissions.Conversions.Adjust,
            ConversionMutationAction.Reopen => "conversions.reopen",
            _ => throw new DomainException("invalid_conversion_action", "Thao tac khong hop le.")
        };
        if (actor.UserId == Guid.Empty || (actor.Role != nameof(SystemRole.Admin) && actor.Role != nameof(SystemRole.Advertiser))
            || !actor.Permissions.Contains(permission))
            throw new DomainException("forbidden", "Khong co quyen thay doi conversion.", 403);
        if (command.Reason?.Length > 500)
            throw new DomainException("reason_too_long", "Ly do khong duoc qua 500 ky tu.");
        if (command.Action != ConversionMutationAction.Approve && string.IsNullOrWhiteSpace(command.Reason))
            throw new DomainException(command.Action switch
            {
                ConversionMutationAction.Reject => "reject_reason_required",
                ConversionMutationAction.MarkFraud => "fraud_reason_required",
                ConversionMutationAction.Cancel => "cancel_reason_required",
                ConversionMutationAction.Refund => "refund_reason_required",
                _ => "adjust_reason_required"
            }, "Ly do khong duoc de trong.");
        var conversion = (await conversionRepository.GetForUpdateAsync([command.ConversionId], transaction, cancellationToken)).SingleOrDefault()
            ?? throw DomainException.NotFound("conversion_not_found", "Khong tim thay conversion.");
        var advertiserId = await db.QuerySingleAsync<Guid?>("select advertiser_id from campaigns where id=@id and not is_deleted",
            new { id = conversion.CampaignId }, transaction, cancellationToken);
        if (advertiserId is null || (actor.Role == nameof(SystemRole.Advertiser) && advertiserId != actor.UserId))
            throw DomainException.NotFound("conversion_not_found", "Khong tim thay conversion.");
        if (await conversionRepository.IsInvoicedAsync(conversion.Id, transaction, cancellationToken))
            throw DomainException.Conflict("conversion_invoiced", "Don hang da nam trong hoa don. Hay huy hoa don truoc khi dieu chinh.");
        ConcurrencyGuard.EnsureCurrent(conversion, command.ExpectedRowVersion);
        var before = Snapshot(conversion);
        var (topic, action) = Apply(command, conversion);
        conversion.LastChangeReason = string.IsNullOrWhiteSpace(command.Reason) ? null : command.Reason.Trim();
        conversion.ReviewedBy = actor.UserId;
        conversion.ReviewedAt = DateTime.UtcNow;
        conversion.UpdatedBy = actor.UserId;
        await conversionRepository.UpdateAsync(conversion, transaction, cancellationToken);
        await WriteAuditAsync(action, conversion.Id, before.View, ToView(conversion), transaction, cancellationToken, actor);
        await QueueEventAsync(topic, action, command.Reason, before, conversion, transaction, cancellationToken, actor);
        return conversion;
    }

    // Mỗi quyết định phải đi qua quy tắc trạng thái trước khi chọn sự kiện và hành động audit.
    private static (string Topic, string Action) Apply(ConversionMutationCommand command, ConversionEntity conversion)
    {
        switch (command.Action)
        {
            case ConversionMutationAction.Approve:
                conversion.TransitionTo(ConversionStatus.Approved);
                conversion.ApprovalNote = command.Reason;
                conversion.RejectionReason = null;
                return (KafkaTopics.ConversionApproved, AuditActions.Approve);
            case ConversionMutationAction.Reject:
                conversion.TransitionTo(ConversionStatus.Rejected);
                conversion.RejectionReason = command.Reason!.Trim();
                return (KafkaTopics.ConversionRejected, AuditActions.Reject);
            case ConversionMutationAction.MarkFraud:
                conversion.TransitionTo(ConversionStatus.Fraud);
                conversion.RejectionReason = command.Reason!.Trim();
                return (KafkaTopics.ConversionFraud, AuditActions.MarkFraud);
            case ConversionMutationAction.Cancel:
                conversion.TransitionTo(ConversionStatus.Cancelled);
                conversion.CommissionAmount = 0;
                return (KafkaTopics.ConversionCancelled, AuditActions.Cancel);
            case ConversionMutationAction.Refund:
                conversion.Refund(command.Amount ?? throw new DomainException("amount_required", "Can nhap so tien."));
                return (KafkaTopics.ConversionRefunded, AuditActions.Refund);
            case ConversionMutationAction.AdjustRevenue:
                conversion.AdjustRevenue(command.Amount ?? throw new DomainException("amount_required", "Can nhap so tien."));
                return (KafkaTopics.ConversionAdjusted, AuditActions.AdjustRevenue);
            case ConversionMutationAction.AdjustSaleAmount:
                conversion.AdjustSaleAmount(command.Amount ?? throw new DomainException("amount_required", "Can nhap so tien."));
                return (KafkaTopics.ConversionAdjusted, AuditActions.AdjustSaleAmount);
            case ConversionMutationAction.Reopen:
                if (command.DecisionId is null || command.DecisionId == Guid.Empty)
                    throw new DomainException("decision_required", "Phuc hoi can quyet dinh hop le.");
                conversion.Reopen();
                return ("conversion.reopened", "reopen");
            default: throw new DomainException("invalid_conversion_action", "Thao tac khong hop le.");
        }
    }

    // Ghi sự kiện và thông báo vào outbox để chỉ phát khi thay đổi đơn được commit.
    private async Task QueueEventAsync(
        string topic,
        string changeType,
        string? reason,
        ConversionSnapshot before,
        ConversionEntity conversion,
        IDbTransaction transaction,
        CancellationToken cancellationToken,
        ConversionMutationActor actor)
    {
        var changedAt = conversion.ReviewedAt ?? DateTime.UtcNow;
        var integrationEvent = new ConversionChangedEvent(
            conversion.Id,
            conversion.CampaignId,
            conversion.PublisherId,
            conversion.OrderId,
            changeType,
            before.Status,
            conversion.Status,
            before.OrderAmount,
            conversion.OrderAmount,
            before.CommissionAmount,
            conversion.CommissionAmount,
            conversion.RefundedAmount,
            conversion.Currency,
            string.IsNullOrWhiteSpace(reason) ? null : reason.Trim(),
            actor.UserId,
            changedAt)
        {
            CorrelationId = string.IsNullOrWhiteSpace(actor.CorrelationId)
                ? Guid.NewGuid().ToString("N")
                : actor.CorrelationId
        };

        var outboxMessage = new OutboxMessageEntity
        {
            Id = integrationEvent.EventId,
            Topic = topic,
            MessageKey = conversion.Id.ToString(),
            PayloadJson = JsonSerializer.Serialize(integrationEvent, JsonOptions),
            OccurredAt = integrationEvent.OccurredAt,
            CreatedAt = integrationEvent.OccurredAt,
            CreatedBy = actor.UserId
        };

        await outboxMessageRepository.AddAsync(outboxMessage, transaction, cancellationToken);

        var advertiserId = await db.QuerySingleAsync<Guid?>("select advertiser_id from campaigns where id=@id and not is_deleted", new { id = conversion.CampaignId }, transaction, cancellationToken);
        var recipients = new[] { conversion.PublisherId, advertiserId }
            .Where(id => id.HasValue && id.Value != Guid.Empty)
            .Select(id => id!.Value)
            .Distinct()
            .ToArray();
        if (recipients.Length == 0)
        {
            return;
        }

        var notificationEvent = new NotificationRequestedV1(
            Guid.NewGuid(),
            $"conversion:{conversion.Id:D}:{changeType}:{integrationEvent.EventId:D}",
            $"conversion.{changeType}",
            "conversion",
            changeType is AuditActions.MarkFraud ? "critical"
                : changeType is AuditActions.Reject or AuditActions.Refund or AuditActions.Cancel ? "warning"
                : "info",
            recipients,
            "conversion.changed",
            new Dictionary<string, string?>
            {
                ["conversionId"] = conversion.Id.ToString("D"),
                ["campaignId"] = conversion.CampaignId.ToString("D"),
                ["orderId"] = conversion.OrderId,
                ["orderAmount"] = conversion.OrderAmount.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["status"] = conversion.Status.ToString()
            },
            "/conversions",
            "conversion",
            conversion.Id,
            changedAt,
            integrationEvent.CorrelationId);
        await outboxMessageRepository.AddAsync(new OutboxMessageEntity
        {
            Id = notificationEvent.EventId,
            Topic = KafkaTopics.NotificationRequested,
            MessageKey = conversion.Id.ToString(),
            PayloadJson = JsonSerializer.Serialize(notificationEvent, JsonOptions),
            OccurredAt = notificationEvent.OccurredAt,
            CreatedAt = notificationEvent.OccurredAt,
            CreatedBy = actor.UserId
        }, transaction, cancellationToken);
    }

    private Task WriteAuditAsync(
        string action,
        Guid conversionId,
        object? before,
        object? after,
        IDbTransaction transaction,
        CancellationToken cancellationToken,
        ConversionMutationActor actor)
    {
        var audit = new AuditLogEntity
        {
            Id = Guid.NewGuid(),
            ActorId = actor.UserId,
            ActorRole = actor.Role,
            Action = action,
            ObjectType = nameof(ConversionEntity),
            ObjectId = conversionId.ToString(),
            BeforeJson = before is null ? null : JsonSerializer.Serialize(before, JsonOptions),
            AfterJson = after is null ? null : JsonSerializer.Serialize(after, JsonOptions),
            IpAddress = actor.IpAddress,
            UserAgent = actor.UserAgent,
            CorrelationId = actor.CorrelationId,
            CreatedAt = DateTime.UtcNow,
            CreatedBy = actor.UserId
        };

        return auditLogRepository.InsertAsync(audit, transaction, cancellationToken);
    }

    private static ConversionSnapshot Snapshot(ConversionEntity entity) =>
        new(entity.Status, entity.OrderAmount, entity.CommissionAmount, ToView(entity));

    private static ConversionView ToView(ConversionEntity entity, IEnumerable<ConversionItemEntity>? items = null) =>
        new(
            entity.Id,
            entity.ClickId,
            entity.CampaignId,
            entity.PublisherId,
            entity.ConversionTypeId,
            entity.ProductId,
            entity.OrderId,
            entity.ProductSku,
            entity.ProductName,
            entity.Quantity,
            entity.UnitPrice,
            entity.OrderAmount,
            entity.Currency,
            entity.CommissionAmount,
            entity.RefundedAmount,
            entity.FraudScore,
            entity.Status,
            entity.ConvertedAt,
            entity.MetadataJson,
            entity.ApprovalNote,
            entity.RejectionReason,
            entity.ReviewedBy,
            entity.ReviewedAt,
            entity.LastChangeReason,
            items?.Select(ToItemView).ToArray()) { RowVersion = ConcurrencyGuard.Encode(entity.RowVersion) };

    private static ConversionItemView ToItemView(ConversionItemEntity item) => new(
        item.Id,
        item.ProductId,
        item.Sku,
        item.ProductName,
        item.Category,
        item.Quantity,
        item.UnitPrice,
        item.DiscountAmount,
        item.LineAmount,
        item.Currency);

    private sealed record ConversionSnapshot(
        ConversionStatus Status,
        decimal OrderAmount,
        decimal CommissionAmount,
        ConversionView View);
}
