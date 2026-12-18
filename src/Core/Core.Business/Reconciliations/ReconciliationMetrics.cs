using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System.Diagnostics;
using System.Net;
using System.Text;

namespace S2S.Core.Business.Reconciliations;

public sealed class ReconciliationMetrics
{
    private long _readCompleted, _readFailed, _compareCompleted, _compareFailed, _rowsRead, _itemsCompared, _readDurationMs, _compareDurationMs, _leaseTimeouts;
    // Cập nhật nguyên tử vì nhiều job có thể hoàn tất đồng thời trong cùng tiến trình.
    public void RecordRead(bool success, int rows, long durationMs) { if (success) Interlocked.Increment(ref _readCompleted); else Interlocked.Increment(ref _readFailed); Interlocked.Add(ref _rowsRead, rows); Interlocked.Add(ref _readDurationMs, durationMs); }
    public void RecordCompare(bool success, int items, long durationMs) { if (success) Interlocked.Increment(ref _compareCompleted); else Interlocked.Increment(ref _compareFailed); Interlocked.Add(ref _itemsCompared, items); Interlocked.Add(ref _compareDurationMs, durationMs); }
    public void RecordLeaseTimeout() => Interlocked.Increment(ref _leaseTimeouts);
    public string ToPrometheus() =>
        "# TYPE reconciliation_read_jobs_total counter\n" +
        $"reconciliation_read_jobs_total{{status=\"completed\"}} {Interlocked.Read(ref _readCompleted)}\n" +
        $"reconciliation_read_jobs_total{{status=\"failed\"}} {Interlocked.Read(ref _readFailed)}\n" +
        "# TYPE reconciliation_compare_jobs_total counter\n" +
        $"reconciliation_compare_jobs_total{{status=\"completed\"}} {Interlocked.Read(ref _compareCompleted)}\n" +
        $"reconciliation_compare_jobs_total{{status=\"failed\"}} {Interlocked.Read(ref _compareFailed)}\n" +
        $"reconciliation_rows_read_total {Interlocked.Read(ref _rowsRead)}\n" +
        $"reconciliation_items_compared_total {Interlocked.Read(ref _itemsCompared)}\n" +
        $"reconciliation_read_duration_milliseconds_total {Interlocked.Read(ref _readDurationMs)}\n" +
        $"reconciliation_compare_duration_milliseconds_total {Interlocked.Read(ref _compareDurationMs)}\n" +
        $"reconciliation_lease_timeouts_total {Interlocked.Read(ref _leaseTimeouts)}\n";
}

public sealed class ReconciliationMetricsWorker(ReconciliationMetrics metrics, IConfiguration configuration, ILogger<ReconciliationMetricsWorker> logger) : BackgroundService
{
    private readonly HttpListener _listener = new();
    // Phục vụ số liệu giám sát đối soát tại /metrics.
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var prefix = configuration["Metrics:Url"] ?? "http://+:9091/";
        _listener.Prefixes.Add(prefix);
        try { _listener.Start(); }
        catch (Exception ex) { logger.LogWarning(ex, "Cannot start reconciliation metrics endpoint at {Prefix}.", prefix); return; }
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var context = await _listener.GetContextAsync().WaitAsync(stoppingToken);
                if (context.Request.Url?.AbsolutePath != "/metrics") { context.Response.StatusCode = 404; context.Response.Close(); continue; }
                var payload = Encoding.UTF8.GetBytes(metrics.ToPrometheus());
                context.Response.ContentType = "text/plain; version=0.0.4"; context.Response.ContentLength64 = payload.Length;
                await context.Response.OutputStream.WriteAsync(payload, stoppingToken); context.Response.Close();
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogWarning(ex, "Cannot serve reconciliation metrics request."); }
        }
    }
    public override void Dispose() { if (_listener.IsListening) _listener.Stop(); _listener.Close(); base.Dispose(); }
}
