using StackExchange.Redis;

namespace S2S.Infrastructure.Authentication;

public sealed record LoginCaptchaChallenge(string AnswerHash, DateTimeOffset ExpiresAt);

public interface ILoginCaptchaStore
{
    Task SaveAsync(string id, LoginCaptchaChallenge challenge, CancellationToken cancellationToken);
    Task<LoginCaptchaChallenge?> TakeAsync(string id, CancellationToken cancellationToken);
}

// GETDEL lấy và xóa thử thách nguyên tử giữa mọi bản sao API, kể cả khi đáp án sai.
public sealed class RedisLoginCaptchaStore(IConnectionMultiplexer redis) : ILoginCaptchaStore
{
    private const string Prefix = "auth:login-captcha:";

    // Lưu thử thách CAPTCHA có hạn dùng trong Redis.
    public async Task SaveAsync(string id, LoginCaptchaChallenge challenge, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await redis.GetDatabase().StringSetAsync(Prefix + id,
            System.Text.Json.JsonSerializer.Serialize(challenge), LoginCaptchaService.Lifetime);
    }

    // Đọc và xóa thử thách CAPTCHA trong một thao tác Redis.
    public async Task<LoginCaptchaChallenge?> TakeAsync(string id, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var value = await redis.GetDatabase().StringGetDeleteAsync(Prefix + id);
        return value.IsNullOrEmpty ? null : System.Text.Json.JsonSerializer.Deserialize<LoginCaptchaChallenge>(value.ToString());
    }
}

// Bộ nhớ một tiến trình có giới hạn chỉ dùng cho lần chạy cục bộ không có Redis. Sự cố Redis không kích hoạt cơ chế này.
public sealed class MemoryLoginCaptchaStore(TimeProvider clock) : ILoginCaptchaStore
{
    private const int Capacity = 10_000;
    private readonly Dictionary<string, LoginCaptchaChallenge> _challenges = new();
    private readonly object _gate = new();

    // Lưu thử thách CAPTCHA vào bộ nhớ của tiến trình.
    public Task SaveAsync(string id, LoginCaptchaChallenge challenge, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            foreach (var key in _challenges.Where(x => x.Value.ExpiresAt <= clock.GetUtcNow()).Select(x => x.Key).ToArray())
            {
                _challenges.Remove(key);
            }
            if (_challenges.Count >= Capacity)
            {
                throw new S2S.SharedKernel.Exceptions.DomainException("captcha_unavailable", "Không thể cấp mã xác nhận. Vui lòng thử lại sau.", 503);
            }
            _challenges[id] = challenge;
        }
        return Task.CompletedTask;
    }

    // Lấy thử thách CAPTCHA khỏi bộ nhớ để dùng một lần.
    public Task<LoginCaptchaChallenge?> TakeAsync(string id, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            return Task.FromResult(_challenges.Remove(id, out var challenge) ? challenge : null);
        }
    }
}
