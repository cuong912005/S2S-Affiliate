using S2S.Core.DataAccess.Repositories.Messaging;
using S2S.Core.DataAccess.Repositories.Reconciliations;
using S2S.Core.DataAccess.Repositories.Reporting;
using S2S.Infrastructure.Database;
using S2S.Core.Business.Reconciliations;
using S2S.SharedKernel.Enums;

namespace Core.Reconciliation.Worker;

public sealed class ReconciliationLeaseWorker(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    ReconciliationMetrics metrics,
    ILogger<ReconciliationLeaseWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        while (await timer.WaitForNextTickAsync(stoppingToken))
            await RecoverStuckJobsAsync(stoppingToken);
    }

    // Heartbeat quá hạn được đánh dấu lỗi để người dùng có thể retry thay vì chờ vô thời hạn.
    private async Task RecoverStuckJobsAsync(CancellationToken cancellationToken)
    {
        var timeoutMinutes = Math.Max(5, configuration.GetValue("Reconciliation:LeaseTimeoutMinutes", 30));
        await using var scope = scopeFactory.CreateAsyncScope();
        var repository = scope.ServiceProvider.GetRequiredService<IReconciliationRepository>();
        var tasks = scope.ServiceProvider.GetRequiredService<IAsyncTaskRepository>();
        var outbox = scope.ServiceProvider.GetRequiredService<IOutboxMessageRepository>();
        var factory = scope.ServiceProvider.GetRequiredService<IUnitOfWorkFactory>();
        var stuck = await repository.GetStuckAsync(DateTime.UtcNow.AddMinutes(-timeoutMinutes), 100, cancellationToken);
        foreach (var job in stuck)
        {
            var entity = await repository.GetByIdAsync(job.ReconciliationId, cancellationToken);
            var code = entity?.Stage is ReconciliationStage.ExportQueued or ReconciliationStage.Exporting ? "export_failed" : "lease_timeout";
            await ReconciliationJobEvents.MarkFailedAsync(repository, tasks, outbox, factory, job.ReconciliationId, job.TaskId,
                code, "Tac vu doi soat da dung cap nhat va can duoc retry.", cancellationToken);
            metrics.RecordLeaseTimeout();
            logger.LogWarning("Recovered stuck reconciliation {ReconciliationId}, task {TaskId}.", job.ReconciliationId, job.TaskId);
        }
    }
}
