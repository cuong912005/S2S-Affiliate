using System.Data;
using S2S.Contracts.Events;
using S2S.Infrastructure.Database;

namespace S2S.Core.DataAccess.Repositories.Conversions;

public sealed class FraudResultProjectionRepository(IDbExecutor dbExecutor) : IFraudResultProjectionRepository
{
    // Đánh dấu event trong cùng giao dịch projection để Kafka gửi lại không áp kết quả hai lần.
    public async Task<bool> TryBeginEventAsync(
        FraudEvaluatedEvent message,
        IDbTransaction transaction,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            insert into processed_integration_events(event_id, event_type, occurred_at, processed_at)
            values (@eventId, @eventType, @occurredAt, @processedAt)
            on conflict (event_id) do nothing
            """;

        var affected = await dbExecutor.ExecuteCommandAsync(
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

        return affected == 1;
    }

    public Task<int> ProjectAsync(
        FraudEvaluatedEvent message,
        IDbTransaction transaction,
        CancellationToken cancellationToken = default)
    {
        if (!string.Equals(message.ObjectType, "Conversion", StringComparison.OrdinalIgnoreCase))
        {
            return Task.FromResult(0);
        }

        const string sql = """
            update conversions
            set fraud_score = @riskScore,
                fraud_evaluation_id = @evaluationId,
                fraud_evaluated_at = @evaluatedAt,
                updated_at = greatest(coalesce(updated_at, created_at), @evaluatedAt),
                row_version = decode(md5(random()::text || clock_timestamp()::text), 'hex')
            where id = @objectId
              and is_deleted = false
              and (fraud_evaluated_at is null or fraud_evaluated_at <= @evaluatedAt)
            """;

        return dbExecutor.ExecuteCommandAsync(
            sql,
            new
            {
                message.ObjectId,
                message.RiskScore,
                EvaluationId = message.EvaluationId ?? message.EventId,
                EvaluatedAt = message.EvaluatedAt ?? message.OccurredAt
            },
            transaction,
            cancellationToken);
    }
}
