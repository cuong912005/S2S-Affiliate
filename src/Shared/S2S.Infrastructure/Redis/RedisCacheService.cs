using System.Text.Json;
using StackExchange.Redis;

namespace S2S.Infrastructure.Redis;

public sealed class RedisCacheService(IConnectionMultiplexer connectionMultiplexer) : IRedisCacheService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    // Cache miss trả về mặc định để nghiệp vụ có thể đọc nguồn dữ liệu chính.
    public async Task<T?> GetAsync<T>(string key, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var database = connectionMultiplexer.GetDatabase();
        var value = await database.StringGetAsync(key);

        if (value.IsNullOrEmpty)
        {
            return default;
        }

        return JsonSerializer.Deserialize<T>(value.ToString(), JsonOptions);
    }

    public async Task SetAsync<T>(string key, T value, TimeSpan? expiry = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var database = connectionMultiplexer.GetDatabase();
        var payload = JsonSerializer.Serialize(value, JsonOptions);
        await database.StringSetAsync(key, payload);

        if (expiry.HasValue)
        {
            await database.KeyExpireAsync(key, expiry.Value);
        }
    }

    public async Task<bool> ExistsAsync(string key, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var database = connectionMultiplexer.GetDatabase();
        return await database.KeyExistsAsync(key);
    }

    public async Task RemoveAsync(string key, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var database = connectionMultiplexer.GetDatabase();
        await database.KeyDeleteAsync(key);
    }
}
