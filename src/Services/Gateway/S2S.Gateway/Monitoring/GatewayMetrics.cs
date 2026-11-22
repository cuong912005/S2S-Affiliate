using System.Collections.Concurrent;
using System.Globalization;
using System.Text;

namespace S2S.Gateway.Monitoring;

public sealed class GatewayMetrics
{
    private long _requests;
    private long _failedRequests;
    private long _throttledRequests;
    private long _retries;
    private long _openCircuitRejections;
    private long _durationMilliseconds;
    private long _maxDurationMilliseconds;
    private readonly ConcurrentDictionary<int, long> _statusCodes = new();

    // Dùng cập nhật nguyên tử vì nhiều request cùng ghi số liệu trong một gateway.
    public void RecordRequest(int statusCode, long durationMilliseconds)
    {
        Interlocked.Increment(ref _requests);
        Interlocked.Add(ref _durationMilliseconds, durationMilliseconds);
        _statusCodes.AddOrUpdate(statusCode, 1, (_, count) => count + 1);
        if (statusCode >= 500)
        {
            Interlocked.Increment(ref _failedRequests);
        }

        while (true)
        {
            var previous = Interlocked.Read(ref _maxDurationMilliseconds);
            if (durationMilliseconds <= previous || Interlocked.CompareExchange(ref _maxDurationMilliseconds, durationMilliseconds, previous) == previous)
            {
                return;
            }
        }
    }

    public void RecordThrottle() => Interlocked.Increment(ref _throttledRequests);

    public void RecordRetry() => Interlocked.Increment(ref _retries);

    public void RecordCircuitRejection() => Interlocked.Increment(ref _openCircuitRejections);

    public string ToPrometheus()
    {
        var requestCount = Interlocked.Read(ref _requests);
        var duration = Interlocked.Read(ref _durationMilliseconds);
        var builder = new StringBuilder();
        builder.AppendLine("# HELP s2s_gateway_requests_total Total requests handled by gateway.");
        builder.AppendLine("# TYPE s2s_gateway_requests_total counter");
        builder.AppendLine($"s2s_gateway_requests_total {requestCount.ToString(CultureInfo.InvariantCulture)}");
        builder.AppendLine("# HELP s2s_gateway_request_duration_milliseconds_total Aggregate gateway request duration.");
        builder.AppendLine("# TYPE s2s_gateway_request_duration_milliseconds_total counter");
        builder.AppendLine($"s2s_gateway_request_duration_milliseconds_total {duration.ToString(CultureInfo.InvariantCulture)}");
        builder.AppendLine($"s2s_gateway_request_duration_milliseconds_max {Interlocked.Read(ref _maxDurationMilliseconds).ToString(CultureInfo.InvariantCulture)}");
        builder.AppendLine($"s2s_gateway_failed_requests_total {Interlocked.Read(ref _failedRequests).ToString(CultureInfo.InvariantCulture)}");
        builder.AppendLine($"s2s_gateway_throttled_requests_total {Interlocked.Read(ref _throttledRequests).ToString(CultureInfo.InvariantCulture)}");
        builder.AppendLine($"s2s_gateway_retries_total {Interlocked.Read(ref _retries).ToString(CultureInfo.InvariantCulture)}");
        builder.AppendLine($"s2s_gateway_circuit_open_rejections_total {Interlocked.Read(ref _openCircuitRejections).ToString(CultureInfo.InvariantCulture)}");

        foreach (var statusCode in _statusCodes.OrderBy(item => item.Key))
        {
            builder.AppendLine($"s2s_gateway_response_status_total{{status_code=\"{statusCode.Key}\"}} {statusCode.Value}");
        }

        return builder.ToString();
    }
}
