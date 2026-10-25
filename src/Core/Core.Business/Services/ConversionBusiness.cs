using System.Data;
using System.Text.Json;
using S2S.Contracts.Conversions;
using S2S.Contracts.Events;
using S2S.Contracts.Notifications;
using S2S.Core.Business.Contexts;
using S2S.Core.Business.Concurrency;
using S2S.Core.Business.Interfaces;
using S2S.Core.DataAccess.Repositories.Audit;
using S2S.Core.DataAccess.Repositories.Campaigns;
using S2S.Core.DataAccess.Repositories.Conversions;
using S2S.Core.DataAccess.Repositories.Messaging;
using S2S.Core.Model.Audit;
using S2S.Core.Model.Conversions;
using S2S.Core.Model.Messaging;
using S2S.Infrastructure.Database;
using S2S.SharedKernel.Enums;
using S2S.SharedKernel.Events;
using S2S.SharedKernel.Exceptions;
using S2S.SharedKernel.Filtering;
using S2S.SharedKernel.Results;

namespace S2S.Core.Business.Services;

public sealed class ConversionBusiness(
    IConversionRepository conversionRepository,
    IConversionItemRepository conversionItemRepository,
    ICampaignRepository campaignRepository,
    IAuditLogRepository auditLogRepository,
    IOutboxMessageRepository outboxMessageRepository,
    IUnitOfWorkFactory unitOfWorkFactory,
    IUserContext userContext) : IConversionBusiness
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<ConversionView?> GetAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var conversion = await conversionRepository.GetByIdAsync(id, cancellationToken);
        if (conversion is not null)
        {
            await EnsureCanAccessAsync(conversion, cancellationToken);
        }

        if (conversion is null)
        {
            return null;
        }

        var items = await conversionItemRepository.GetByConversionIdsAsync([conversion.Id], cancellationToken);
        return ToView(conversion, items);
    }

    public async Task<PagedResult<ConversionView>> GetPagedAsync(QueryFilter filter, CancellationToken cancellationToken = default)
    {
        var result = await conversionRepository.GetPagedAsync(await ScopeFilterAsync(filter, cancellationToken), cancellationToken);
        var items = await conversionItemRepository.GetByConversionIdsAsync(result.Items.Select(item => item.Id).ToArray(), cancellationToken);
        var itemsByConversion = items.ToLookup(item => item.ConversionId);
        return new PagedResult<ConversionView>(
            result.Items.Select(item => ToView(item, itemsByConversion[item.Id])).ToArray(),
            result.PageIndex,
            result.PageSize,
            result.TotalItems);
    }

    public Task ApproveAsync(Guid id, ApproveConversionRequest request, CancellationToken cancellationToken = default) =>
        MutateAsync(id, KafkaTopics.ConversionApproved, AuditActions.Approve, request.Note, request.RowVersion, conversion =>
        {
            conversion.TransitionTo(ConversionStatus.Approved);
            conversion.ApprovalNote = request.Note;
            conversion.RejectionReason = null;
        }, cancellationToken);

    public Task RejectAsync(Guid id, RejectConversionRequest request, CancellationToken cancellationToken = default)
    {
        EnsureReason(request.Reason, "reject_reason_required", "Ly do tu choi khong duoc de trong.");
        return MutateAsync(id, KafkaTopics.ConversionRejected, AuditActions.Reject, request.Reason, request.RowVersion, conversion =>
        {
            conversion.TransitionTo(ConversionStatus.Rejected);
            conversion.RejectionReason = request.Reason.Trim();
        }, cancellationToken);
    }

    public Task MarkFraudAsync(Guid id, MarkFraudConversionRequest request, CancellationToken cancellationToken = default)
    {
        EnsureReason(request.Reason, "fraud_reason_required", "Ly do danh dau gian lan khong duoc de trong.");
        return MutateAsync(id, KafkaTopics.ConversionFraud, AuditActions.MarkFraud, request.Reason, request.RowVersion, conversion =>
        {
            conversion.TransitionTo(ConversionStatus.Fraud);
            conversion.RejectionReason = request.Reason.Trim();
        }, cancellationToken);
    }

    public Task CancelAsync(Guid id, CancelConversionRequest request, CancellationToken cancellationToken = default)
    {
        EnsureReason(request.Reason, "cancel_reason_required", "Ly do huy khong duoc de trong.");
        return MutateAsync(id, KafkaTopics.ConversionCancelled, AuditActions.Cancel, request.Reason, request.RowVersion, conversion =>
        {
            conversion.TransitionTo(ConversionStatus.Cancelled);
            conversion.CommissionAmount = 0;
        }, cancellationToken);
    }

    public Task RefundAsync(Guid id, RefundConversionRequest request, CancellationToken cancellationToken = default)
    {
        EnsureReason(request.Reason, "refund_reason_required", "Ly do hoan tien khong duoc de trong.");
        return MutateAsync(id, KafkaTopics.ConversionRefunded, AuditActions.Refund, request.Reason, request.RowVersion, conversion =>
            conversion.Refund(request.RefundAmount), cancellationToken);
    }

    public Task AdjustRevenueAsync(Guid id, AdjustConversionAmountRequest request, CancellationToken cancellationToken = default)
    {
        EnsureReason(request.Reason, "adjust_reason_required", "Ly do dieu chinh khong duoc de trong.");
        return MutateAsync(id, KafkaTopics.ConversionAdjusted, AuditActions.AdjustRevenue, request.Reason, request.RowVersion, conversion =>
            conversion.AdjustRevenue(request.Amount), cancellationToken);
    }

    public Task AdjustSaleAmountAsync(Guid id, AdjustConversionAmountRequest request, CancellationToken cancellationToken = default)
    {
        EnsureReason(request.Reason, "adjust_reason_required", "Ly do dieu chinh khong duoc de trong.");
        return MutateAsync(id, KafkaTopics.ConversionAdjusted, AuditActions.AdjustSaleAmount, request.Reason, request.RowVersion, conversion =>
            conversion.AdjustSaleAmount(request.Amount), cancellationToken);
    }

    public async Task BulkApproveAsync(BulkApproveConversionsRequest request, CancellationToken cancellationToken = default)
    {
        if (request.ConversionIds.Count == 0)
        {
            throw new DomainException("conversion_ids_required", "Danh sach conversion khong duoc de trong.");
        }

        await using var unitOfWork = await unitOfWorkFactory.BeginAsync(cancellationToken: cancellationToken);
        var conversions = await conversionRepository.GetForUpdateAsync(request.ConversionIds, unitOfWork.Transaction, cancellationToken);
        await EnsureCanAccessAsync(conversions, cancellationToken);
        if (request.ConversionIds.Except(conversions.Select(item => item.Id)).Any())
        {
            throw new DomainException("conversion_not_found", "Co conversion khong ton tai.");
        }

        foreach (var conversion in conversions)
        {
            await EnsureNotInvoicedAsync(conversion.Id, unitOfWork.Transaction, cancellationToken);
            string? expectedVersion = null;
            request.RowVersions?.TryGetValue(conversion.Id, out expectedVersion);
            ConcurrencyGuard.EnsureCurrent(conversion, expectedVersion);
        }

        try
        {
            foreach (var conversion in conversions)
            {
                var before = Snapshot(conversion);
                conversion.TransitionTo(ConversionStatus.Approved);
                conversion.ApprovalNote = request.Note;
                conversion.RejectionReason = null;
                ApplyReviewMetadata(conversion, request.Note);
                await conversionRepository.UpdateAsync(conversion, unitOfWork.Transaction, cancellationToken);
                await WriteAuditAsync(AuditActions.Approve, conversion.Id, before.View, ToView(conversion), unitOfWork.Transaction, cancellationToken);
                await QueueEventAsync(KafkaTopics.ConversionApproved, AuditActions.Approve, request.Note, before, conversion, unitOfWork.Transaction, cancellationToken);
            }

            await unitOfWork.CommitAsync(cancellationToken);
        }
        catch
        {
            await unitOfWork.RollbackAsync(cancellationToken);
            throw;
        }
    }

    private async Task MutateAsync(
        Guid id,
        string topic,
        string action,
        string? reason,
        string? rowVersion,
        Action<ConversionEntity> mutate,
        CancellationToken cancellationToken)
    {
        await using var unitOfWork = await unitOfWorkFactory.BeginAsync(cancellationToken: cancellationToken);
        var conversion = (await conversionRepository.GetForUpdateAsync([id], unitOfWork.Transaction, cancellationToken)).SingleOrDefault()
            ?? throw new DomainException("conversion_not_found", "Khong tim thay conversion.");
        await EnsureCanAccessAsync(conversion, cancellationToken);
        await EnsureNotInvoicedAsync(id, unitOfWork.Transaction, cancellationToken);
        ConcurrencyGuard.EnsureCurrent(conversion, rowVersion);
        var before = Snapshot(conversion);

        mutate(conversion);
        ApplyReviewMetadata(conversion, reason);

        try
        {
            await conversionRepository.UpdateAsync(conversion, unitOfWork.Transaction, cancellationToken);
            await WriteAuditAsync(action, id, before.View, ToView(conversion), unitOfWork.Transaction, cancellationToken);
            await QueueEventAsync(topic, action, reason, before, conversion, unitOfWork.Transaction, cancellationToken);
            await unitOfWork.CommitAsync(cancellationToken);
        }
        catch
        {
            await unitOfWork.RollbackAsync(cancellationToken);
            throw;
        }
    }

    private async Task EnsureNotInvoicedAsync(Guid id, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        if (await conversionRepository.IsInvoicedAsync(id, transaction, cancellationToken))
            throw DomainException.Conflict("conversion_invoiced", "Don hang da nam trong hoa don. Hay huy hoa don truoc khi dieu chinh.");
    }

    private void ApplyReviewMetadata(ConversionEntity conversion, string? reason)
    {
        conversion.LastChangeReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        conversion.ReviewedBy = userContext.UserId;
        conversion.ReviewedAt = DateTime.UtcNow;
        conversion.UpdatedBy = userContext.UserId;
    }

    private async Task QueueEventAsync(
        string topic,
        string changeType,
        string? reason,
        ConversionSnapshot before,
        ConversionEntity conversion,
        IDbTransaction transaction,
        CancellationToken cancellationToken)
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
            userContext.UserId,
            changedAt)
        {
            CorrelationId = string.IsNullOrWhiteSpace(userContext.CorrelationId)
                ? Guid.NewGuid().ToString("N")
                : userContext.CorrelationId
        };

        var outboxMessage = new OutboxMessageEntity
        {
            Id = integrationEvent.EventId,
            Topic = topic,
            MessageKey = conversion.Id.ToString(),
            PayloadJson = JsonSerializer.Serialize(integrationEvent, JsonOptions),
            OccurredAt = integrationEvent.OccurredAt,
            CreatedAt = integrationEvent.OccurredAt,
            CreatedBy = userContext.UserId
        };

        await outboxMessageRepository.AddAsync(outboxMessage, transaction, cancellationToken);

        var campaign = await campaignRepository.GetByIdAsync(conversion.CampaignId, cancellationToken);
        var recipients = new[] { conversion.PublisherId, campaign?.AdvertiserId }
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
            CreatedBy = userContext.UserId
        }, transaction, cancellationToken);
    }

    private Task WriteAuditAsync(
        string action,
        Guid conversionId,
        object? before,
        object? after,
        IDbTransaction transaction,
        CancellationToken cancellationToken)
    {
        var audit = new AuditLogEntity
        {
            Id = Guid.NewGuid(),
            ActorId = userContext.UserId,
            ActorRole = userContext.Role,
            Action = action,
            ObjectType = nameof(ConversionEntity),
            ObjectId = conversionId.ToString(),
            BeforeJson = before is null ? null : JsonSerializer.Serialize(before, JsonOptions),
            AfterJson = after is null ? null : JsonSerializer.Serialize(after, JsonOptions),
            IpAddress = userContext.IpAddress,
            UserAgent = userContext.UserAgent,
            CorrelationId = userContext.CorrelationId,
            CreatedAt = DateTime.UtcNow,
            CreatedBy = userContext.UserId
        };

        return auditLogRepository.InsertAsync(audit, transaction, cancellationToken);
    }

    private async Task<QueryFilter> ScopeFilterAsync(QueryFilter filter, CancellationToken cancellationToken)
    {
        if (IsAdmin())
        {
            return filter;
        }

        var campaigns = await campaignRepository.GetByAdvertiserAsync(RequireUserId(), cancellationToken);
        var campaignIds = campaigns.Select(item => item.Id).ToArray();
        if (campaignIds.Length == 0)
        {
            campaignIds = [Guid.Empty];
        }

        return filter with
        {
            Conditions = filter.Conditions.Concat([
                new FilterCondition(nameof(ConversionEntity.CampaignId), FilterOperator.In, campaignIds)
            ]).ToArray()
        };
    }

    private async Task EnsureCanAccessAsync(ConversionEntity conversion, CancellationToken cancellationToken)
    {
        if (IsAdmin())
        {
            return;
        }

        var campaign = await campaignRepository.GetByIdAsync(conversion.CampaignId, cancellationToken);
        if (campaign is null || campaign.AdvertiserId != RequireUserId())
        {
            throw DomainException.NotFound("conversion_not_found", "Khong tim thay conversion.");
        }
    }

    private async Task EnsureCanAccessAsync(IReadOnlyList<ConversionEntity> conversions, CancellationToken cancellationToken)
    {
        if (IsAdmin())
        {
            return;
        }

        var campaigns = await campaignRepository.GetByAdvertiserAsync(RequireUserId(), cancellationToken);
        var campaignIds = campaigns.Select(item => item.Id).ToHashSet();
        if (conversions.Any(item => !campaignIds.Contains(item.CampaignId)))
        {
            throw DomainException.NotFound("conversion_not_found", "Co conversion khong ton tai.");
        }
    }

    private static void EnsureReason(string reason, string code, string message)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new DomainException(code, message);
        }
    }

    private bool IsAdmin() => Enum.TryParse<SystemRole>(userContext.Role, true, out var role) && role == SystemRole.Admin;
    private Guid RequireUserId() => userContext.UserId ?? throw new DomainException("unauthorized", "Nguoi dung chua dang nhap.");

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
