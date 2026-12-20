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

    // Event delivery invalidates the read model. The worker projects the latest committed order and lines.
    public Task EnqueueAsync(
        ConversionChangedEvent message,
        IDbTransaction transaction,
        CancellationToken cancellationToken = default)
    {
        return dbExecutor.ExecuteCommandAsync(
            "select enqueue_report_order(@conversionId)",
            new { message.ConversionId }, transaction, cancellationToken);
    }
}
