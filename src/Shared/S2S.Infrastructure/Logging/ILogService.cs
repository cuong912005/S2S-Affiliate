namespace S2S.Infrastructure.Logging;

/// <summary>Ghi nhật ký ứng dụng có cấu trúc qua luồng xử lý NLog đã cấu hình.</summary>
// Thuộc tính log giữ dạng cấu trúc để truy vấn theo đối tượng và correlation trong hệ giám sát.
public interface ILogService
{
    void Debug(string loggerName, string message, IReadOnlyDictionary<string, object?>? properties = null);

    void Information(string loggerName, string message, IReadOnlyDictionary<string, object?>? properties = null);

    void Error(string loggerName, Exception? exception, string message, IReadOnlyDictionary<string, object?>? properties = null);
}
