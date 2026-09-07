namespace S2S.Infrastructure.Logging;

public interface IQueueLogger
{
    void Log(QueueMonitorLog entry);
}
