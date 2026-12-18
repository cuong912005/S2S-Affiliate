using System.Data;
using S2S.Contracts.Events;
using S2S.Infrastructure.Database;

namespace S2S.Core.DataAccess.Repositories.Reporting;

public sealed class ConversionReportProjectionRepository(IDbExecutor dbExecutor) : IConversionReportProjectionRepository
{
    // Chống lặp bằng event ID trong DB để khởi động lại consumer không cộng báo cáo lần nữa.
    public async Task<bool> TryBeginEventAsync(
        ConversionChangedEvent message,
        IDbTransaction transaction,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            insert into processed_integration_events(event_id, event_type, occurred_at, processed_at)
            values (@eventId, @eventType, @occurredAt, @processedAt)
            on conflict (event_id) do nothing
            """;

        var affectedRows = await dbExecutor.ExecuteCommandAsync(
            sql,
            new
            {
                message.EventId,
                message.EventType,
                message.OccurredAt,
                ProcessedAt = DateTime.UtcNow
            },
            transaction,
            cancellationToken);

        return affectedRows == 1;
    }

    // Chỉ cập nhật báo cáo từ sự kiện có thời điểm bằng hoặc sau bản ghi hiện tại.
    public Task UpsertAsync(
        ConversionChangedEvent message,
        IDbTransaction transaction,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            insert into report_conversion_facts
            (
                conversion_id, campaign_id, publisher_id, order_id, order_amount,
                commission_amount, refunded_amount, currency, conversion_status,
                last_change_type, last_change_reason, last_event_id, last_event_at, updated_at
            )
            values
            (
                @conversionId, @campaignId, @publisherId, @orderId, @orderAmount,
                @commissionAmount, @refundedAmount, @currency, @status,
                @changeType, @reason, @eventId, @occurredAt, @updatedAt
            )
            on conflict (conversion_id) do update
            set campaign_id = excluded.campaign_id,
                publisher_id = excluded.publisher_id,
                order_id = excluded.order_id,
                order_amount = excluded.order_amount,
                commission_amount = excluded.commission_amount,
                refunded_amount = excluded.refunded_amount,
                currency = excluded.currency,
                conversion_status = excluded.conversion_status,
                last_change_type = excluded.last_change_type,
                last_change_reason = excluded.last_change_reason,
                last_event_id = excluded.last_event_id,
                last_event_at = excluded.last_event_at,
                updated_at = excluded.updated_at
            where report_conversion_facts.last_event_at <= excluded.last_event_at
            """;

        return dbExecutor.ExecuteCommandAsync(
            sql,
            new
            {
                message.ConversionId,
                message.CampaignId,
                message.PublisherId,
                message.OrderId,
                message.OrderAmount,
                message.CommissionAmount,
                message.RefundedAmount,
                message.Currency,
                message.Status,
                message.ChangeType,
                message.Reason,
                message.EventId,
                message.OccurredAt,
                UpdatedAt = DateTime.UtcNow
            },
            transaction,
            cancellationToken);
    }
}
