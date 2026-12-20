using S2S.Contracts.Events;
using S2S.Core.DataAccess.Repositories.Reporting;
using S2S.Infrastructure.Database;
using S2S.Infrastructure.Kafka;

namespace Core.Report.Worker;

public sealed class ConversionChangedReportHandler(
    IConversionReportProjectionRepository repository,
    IUnitOfWorkFactory unitOfWorkFactory,
    ILogger<ConversionChangedReportHandler> logger) : IEventHandler<ConversionChangedEvent>
{
    // Projection và dấu event đã xử lý dùng cùng giao dịch để Kafka gửi lại không làm lệch báo cáo.
    public async Task HandleAsync(
        ConversionChangedEvent message,
        MessageContext context,
        CancellationToken cancellationToken = default)
    {
        await using var unitOfWork = await unitOfWorkFactory.BeginAsync(cancellationToken: cancellationToken);
        try
        {
            if (!await repository.TryBeginEventAsync(message, unitOfWork.Transaction, cancellationToken))
            {
                await unitOfWork.CommitAsync(cancellationToken);
                logger.LogDebug("Skipping duplicate conversion event {EventId}.", message.EventId);
                return;
            }

            await repository.EnqueueAsync(message, unitOfWork.Transaction, cancellationToken);
            await unitOfWork.CommitAsync(cancellationToken);
            logger.LogInformation(
                "Queued conversion {ConversionId} for report projection from {Topic} event {EventId}.",
                message.ConversionId,
                context.Topic,
                message.EventId);
        }
        catch
        {
            await unitOfWork.RollbackAsync(cancellationToken);
            throw;
        }
    }
}
