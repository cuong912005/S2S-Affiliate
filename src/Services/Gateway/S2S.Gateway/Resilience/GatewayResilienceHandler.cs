using System.Collections.Concurrent;
using System.Net;
using S2S.Gateway.Monitoring;

namespace S2S.Gateway.Resilience;

public sealed class GatewayResilienceHandler(GatewayMetrics metrics) : DelegatingHandler(new SocketsHttpHandler
{
    // Forward redirects to the browser so tracking and OAuth retain their Location header.
    AllowAutoRedirect = false
})
{
    private const int FailureThreshold = 5;
    private static readonly TimeSpan CircuitBreakDuration = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(150);
    private readonly ConcurrentDictionary<string, CircuitState> _circuits = new(StringComparer.OrdinalIgnoreCase);

    // Chỉ retry phương thức đọc an toàn để gateway không tự lặp thao tác ghi nghiệp vụ.
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var destination = request.RequestUri?.Authority ?? "unknown";
        var circuit = _circuits.GetOrAdd(destination, _ => new CircuitState());
        if (circuit.IsOpen())
        {
            metrics.RecordCircuitRejection();
            throw new HttpRequestException("Gateway circuit is open.", null, HttpStatusCode.ServiceUnavailable);
        }

        var retryable = request.Method is var method && (method == HttpMethod.Get || method == HttpMethod.Head || method == HttpMethod.Options);
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                var response = await base.SendAsync(request, cancellationToken);
                if (!retryable || attempt >= 2 || (int)response.StatusCode < 500)
                {
                    circuit.Record((int)response.StatusCode is >= 200 and < 400);
                    return response;
                }

                response.Dispose();
            }
            catch (HttpRequestException) when (retryable && attempt < 2)
            {
            }
            catch
            {
                circuit.Record(false);
                throw;
            }

            metrics.RecordRetry();
            await Task.Delay(RetryDelay, cancellationToken);
        }
    }

    private sealed class CircuitState
    {
        private int _failures;
        private DateTime _openUntil;

        public bool IsOpen() => _openUntil > DateTime.UtcNow;

        public void Record(bool success)
        {
            if (success)
            {
                _failures = 0;
                _openUntil = DateTime.MinValue;
                return;
            }

            if (Interlocked.Increment(ref _failures) >= FailureThreshold)
            {
                _openUntil = DateTime.UtcNow.Add(CircuitBreakDuration);
                _failures = 0;
            }
        }
    }
}
