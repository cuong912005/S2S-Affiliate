using S2S.Contracts.Events;
using S2S.Core.DataAccess.Repositories.Conversions;
using S2S.Infrastructure.Database;
using S2S.Infrastructure.Kafka;

namespace Core.Report.Worker;

public sealed class FraudEvaluatedHandler(
    IFraudResultProjectionRepository repository,
    IUnitOfWorkFactory unitOfWorkFactory,
    ILogger<FraudEvaluatedHandler> logger) : IEventHandler<FraudEvaluatedEvent>
{
    // Chỉ áp kết quả Fraud một lần trong giao dịch để phát lại sự kiện không tạo hiệu ứng lặp.
    public async Task HandleAsync(
        FraudEvaluatedEvent message,
        MessageContext context,
        CancellationToken cancellationToken = default)
    {
        await using var unitOfWork = await unitOfWorkFactory.BeginAsync(cancellationToken: cancellationToken);
        try
        {
            if (!await repository.TryBeginEventAsync(message, unitOfWork.Transaction, cancellationToken))
            {
                await unitOfWork.CommitAsync(cancellationToken);
                logger.LogDebug("Skipping duplicate fraud event {EventId}.", message.EventId);
                return;
            }

            var affected = await repository.ProjectAsync(message, unitOfWork.Transaction, cancellationToken);
            await unitOfWork.CommitAsync(cancellationToken);
            logger.LogInformation(
                "Projected fraud evaluation {EvaluationId} for {ObjectType} {ObjectId}; affected {AffectedRows} row(s) from {Topic}.",
                message.EvaluationId ?? message.EventId,
                message.ObjectType,
                message.ObjectId,
                affected,
                context.Topic);
        }
        catch
        {
            await unitOfWork.RollbackAsync(cancellationToken);
            throw;
        }
    }
}
