namespace S2S.Contracts.Common;

public sealed record ApiResponse<T>(
    bool Success,
    T? Data,
    string? ErrorCode = null,
    string? Message = null)
{
    public static ApiResponse<T> Ok(T data, string? message = null) => new(true, data, null, message);
    public static ApiResponse<T> Fail(string errorCode, string message) => new(false, default, errorCode, message);
}

public sealed record IdResponse<TKey>(TKey Id);
