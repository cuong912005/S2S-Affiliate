using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using S2S.Core.DataAccess.Repositories.Integrations;

namespace S2S.Core.Business.Integrations;

public sealed class IntegrationRetentionService(IServiceScopeFactory scopes, ILogger<IntegrationRetentionService> logger) : BackgroundService
{
    // Mỗi đợt dọn tạo scope mới để không giữ repository suốt vòng đời dịch vụ nền.
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Initial delay lets deployments finish expand migrations before maintenance starts.
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<IIntegrationSandboxRepository>().PurgeExpiredAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception)
            {
                PostbackAttemptWriter.LogFailures.Add(1, new KeyValuePair<string, object?>("environment", "Retention"));
                logger.LogWarning("Integration retention cleanup failed; retry on next hourly run.");
            }
        }
    }
}
