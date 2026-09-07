namespace S2S.Infrastructure.Logging;

/// <summary>Writes structured application logs through the configured NLog pipeline.</summary>
public interface ILogService
{
    void Debug(string loggerName, string message, IReadOnlyDictionary<string, object?>? properties = null);

    void Information(string loggerName, string message, IReadOnlyDictionary<string, object?>? properties = null);

    void Error(string loggerName, Exception? exception, string message, IReadOnlyDictionary<string, object?>? properties = null);
}
