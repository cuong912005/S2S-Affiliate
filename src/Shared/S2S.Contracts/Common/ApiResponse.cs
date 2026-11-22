namespace S2S.Contracts.Common;

public sealed record ApiResponse<T>(
    bool Success,
    T? Data,
    string? ErrorCode = null,
    string? Message = null,
    string? CorrelationId = null)
{
    public static ApiResponse<T> Ok(T data, string? message = null) => new(true, data, null, message);
    // Giữ mã lỗi và correlation riêng để client vừa xử lý tự động vừa tra cứu lần lỗi trong log.
    public static ApiResponse<T> Fail(string errorCode, string message, string? correlationId = null) => new(false, default, errorCode, message, correlationId);
}

public sealed record IdResponse<TKey>(TKey Id);
