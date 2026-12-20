using S2S.Infrastructure.Database;

namespace Core.Report.Worker;

public sealed class ReportProjectionWorker(
    IServiceScopeFactory scopeFactory,
    ILogger<ReportProjectionWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<IDbExecutor>();
                var processed = await db.QuerySingleAsync<int>("select process_report_orders(50)",
                    cancellationToken: stoppingToken);
                if (processed == 50)
                    continue;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception error)
            {
                logger.LogError(error, "Report projection batch failed; pending work will be retried.");
            }
            await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
        }
    }
}
