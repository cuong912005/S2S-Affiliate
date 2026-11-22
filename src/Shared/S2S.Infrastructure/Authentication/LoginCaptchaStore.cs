using StackExchange.Redis;

namespace S2S.Infrastructure.Authentication;

public sealed record LoginCaptchaChallenge(string AnswerHash, DateTimeOffset ExpiresAt);

public interface ILoginCaptchaStore
{
    Task SaveAsync(string id, LoginCaptchaChallenge challenge, CancellationToken cancellationToken);
    Task<LoginCaptchaChallenge?> TakeAsync(string id, CancellationToken cancellationToken);
}

// GETDEL consumes even an incorrect attempt atomically across all API replicas.
public sealed class RedisLoginCaptchaStore(IConnectionMultiplexer redis) : ILoginCaptchaStore
{
    private const string Prefix = "auth:login-captcha:";

    public async Task SaveAsync(string id, LoginCaptchaChallenge challenge, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await redis.GetDatabase().StringSetAsync(Prefix + id,
            System.Text.Json.JsonSerializer.Serialize(challenge), LoginCaptchaService.Lifetime);
    }

    public async Task<LoginCaptchaChallenge?> TakeAsync(string id, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var value = await redis.GetDatabase().StringGetDeleteAsync(Prefix + id);
        return value.IsNullOrEmpty ? null : System.Text.Json.JsonSerializer.Deserialize<LoginCaptchaChallenge>(value.ToString());
    }
}

// Bounded single-process storage for local runs without Redis. Never used as an outage fallback.
public sealed class MemoryLoginCaptchaStore(TimeProvider clock) : ILoginCaptchaStore
{
    private const int Capacity = 10_000;
    private readonly Dictionary<string, LoginCaptchaChallenge> _challenges = new();
    private readonly object _gate = new();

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

    public Task<LoginCaptchaChallenge?> TakeAsync(string id, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            return Task.FromResult(_challenges.Remove(id, out var challenge) ? challenge : null);
        }
    }
}
