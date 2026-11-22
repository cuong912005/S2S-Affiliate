using S2S.Core.DataAccess.Repositories.Reconciliations;
using S2S.Infrastructure.ObjectStorage;

namespace Core.Reconciliation.Worker;

public sealed class ReconciliationRetentionWorker(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    ILogger<ReconciliationRetentionWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var retentionDays = Math.Max(0, configuration.GetValue("Reconciliation:RetentionDays", 90));
        if (retentionDays == 0)
        {
            logger.LogInformation("Reconciliation artifact cleanup is disabled.");
            return;
        }

        await RunCleanupAsync(retentionDays, stoppingToken);
        using var timer = new PeriodicTimer(TimeSpan.FromHours(24));
        while (await timer.WaitForNextTickAsync(stoppingToken))
            await RunCleanupAsync(retentionDays, stoppingToken);
    }

    // Dọn artifact hết hạn và xóa khóa tham chiếu để phiên cũ không tiếp tục trỏ tới tệp đã bị xóa.
    private async Task RunCleanupAsync(int retentionDays, CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var repository = scope.ServiceProvider.GetRequiredService<IReconciliationRepository>();
                var storage = scope.ServiceProvider.GetRequiredService<IObjectStorage>();
                var artifacts = await repository.GetExpiredArtifactsAsync(DateTime.UtcNow.AddDays(-retentionDays), 200, cancellationToken);
                if (artifacts.Count == 0) break;
                foreach (var artifact in artifacts)
                {
                    if (!string.IsNullOrWhiteSpace(artifact.InputObjectKey)) await storage.DeleteAsync(artifact.InputObjectKey, cancellationToken);
                    if (!string.IsNullOrWhiteSpace(artifact.ResultObjectKey))
                        foreach (var format in new[] { "csv", "xlsx", "pdf" })
                            await storage.DeleteAsync(Path.ChangeExtension(artifact.ResultObjectKey, format), cancellationToken);
                    await repository.ClearArtifactKeysAsync(artifact.ReconciliationId, cancellationToken: cancellationToken);
                }
                logger.LogInformation("Removed artifacts for {Count} expired reconciliation sessions.", artifacts.Count);
                if (artifacts.Count < 200) break;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        catch (Exception ex)
        {
            logger.LogError(ex, "Reconciliation artifact cleanup failed; it will be retried on the next schedule.");
        }
    }
}
