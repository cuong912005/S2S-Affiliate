using System.Diagnostics.Metrics;
using Microsoft.Extensions.Logging;
using S2S.Contracts.Integrations;
using S2S.Core.Business.Postbacks;
using S2S.Core.DataAccess.Repositories.Integrations;

namespace S2S.Core.Business.Integrations;

// Nhật ký lần gọi phục vụ chẩn đoán tích hợp mà không quyết định kết quả ghi nhận đơn.
public interface IPostbackAttemptWriter
{
    Task WriteAsync(Guid campaignId, string code, bool accepted, string correlationId, string? orderId, long durationMs);
}

public sealed class PostbackAttemptWriter(IIntegrationSandboxRepository repository, ILogger<PostbackAttemptWriter> logger) : IPostbackAttemptWriter
{
    private static readonly Meter Meter = new("S2S.Integrations", "1.0");
    internal static readonly Counter<long> LogFailures = Meter.CreateCounter<long>("postback.attempt_log.failures");

    public async Task WriteAsync(Guid campaignId, string code, bool accepted, string correlationId, string? orderId, long durationMs)
    {
        // A separate connection/transaction is intentional: logs cannot roll back an accepted production postback.
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            await repository.AddAttemptAsync(Create(campaignId, null, code, accepted, correlationId, orderId, durationMs), null, timeout.Token);
        }
        catch (Exception)
        {
            LogFailures.Add(1, new KeyValuePair<string, object?>("environment", "Production"));
            logger.LogWarning("Production postback attempt log unavailable; business result preserved. CampaignId={CampaignId}", campaignId);
        }
    }

    public static PostbackAttemptView Create(Guid campaignId, Guid? sessionId, string code, bool accepted,
        string correlationId, string? orderId, long durationMs) => new(Guid.NewGuid(), campaignId, sessionId,
            sessionId is null ? "Production" : "Sandbox", code.Length <= 100 ? code : "internal_error", accepted,
            SafeCorrelation(correlationId), string.IsNullOrEmpty(orderId) ? null : LegacyPostbackProtocol.HashKey(orderId), Math.Max(0, durationMs), DateTime.UtcNow);

    public static string SafeCorrelation(string value) =>
        value.Length is > 0 and <= 100 && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or ':')
            ? value : LegacyPostbackProtocol.HashKey(value);
}
