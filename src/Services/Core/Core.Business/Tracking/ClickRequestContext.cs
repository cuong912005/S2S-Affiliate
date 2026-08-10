namespace S2S.Core.Business.Tracking;

public sealed record ClickRequestContext(
    string? IpAddress,
    string? UserAgent,
    string? Referrer,
    string CorrelationId);
