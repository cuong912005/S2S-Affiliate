namespace S2S.Core.Business.Tracking;

// Chụp dấu vết request cho phân tích gian lận và nối log xuyên các dịch vụ.
public sealed record ClickRequestContext(
    string? IpAddress,
    string? UserAgent,
    string? Referrer,
    string CorrelationId);
