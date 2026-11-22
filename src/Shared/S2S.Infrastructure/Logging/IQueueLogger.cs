namespace S2S.Infrastructure.Logging;

// Tách log hàng đợi để các worker gửi cùng tập trường đo thời gian và kết quả xử lý.
public interface IQueueLogger
{
    void Log(QueueMonitorLog entry);
}
