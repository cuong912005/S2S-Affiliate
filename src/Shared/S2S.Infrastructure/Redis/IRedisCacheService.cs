namespace S2S.Infrastructure.Redis;

// Hạn cache được caller chọn theo độ nhạy của dữ liệu để tránh dùng một TTL cho mọi nghiệp vụ.
public interface IRedisCacheService
{
    Task<T?> GetAsync<T>(string key, CancellationToken cancellationToken = default);

    Task SetAsync<T>(string key, T value, TimeSpan? expiry = null, CancellationToken cancellationToken = default);

    Task<bool> ExistsAsync(string key, CancellationToken cancellationToken = default);

    Task RemoveAsync(string key, CancellationToken cancellationToken = default);
}
