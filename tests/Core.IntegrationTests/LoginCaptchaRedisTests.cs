using System.Security.Cryptography;
using System.Text;
using S2S.Infrastructure.Authentication;
using S2S.SharedKernel.Exceptions;
using StackExchange.Redis;

namespace Core.IntegrationTests;

[Trait("Category", "Integration")]
public sealed class LoginCaptchaRedisTests
{
    [Fact]
    public async Task CaptchaIsSharedBetweenReplicasAndConsumedAtomically()
    {
        var connection = Environment.GetEnvironmentVariable("INTEGRATION_REDIS") ?? "localhost:56379";
        using var firstRedis = await ConnectionMultiplexer.ConnectAsync(connection);
        using var secondRedis = await ConnectionMultiplexer.ConnectAsync(connection);
        var firstStore = new RedisLoginCaptchaStore(firstRedis);
        var id = Guid.NewGuid().ToString("N");
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(id + ":AB2C3D")));
        await firstStore.SaveAsync(id, new LoginCaptchaChallenge(hash, DateTimeOffset.UtcNow.AddMinutes(2)), default);
        var ttl = await firstRedis.GetDatabase().KeyTimeToLiveAsync("auth:login-captcha:" + id);
        Assert.True(ttl > TimeSpan.Zero && ttl <= LoginCaptchaService.Lifetime);

        var replicas = new[] { new LoginCaptchaService(firstStore, TimeProvider.System),
            new LoginCaptchaService(new RedisLoginCaptchaStore(secondRedis), TimeProvider.System) };
        var attempts = Enumerable.Range(0, 16).Select(async index =>
        {
            try { await replicas[index % 2].ValidateAsync(id, "AB2C3D"); return true; }
            catch (DomainException) { return false; }
        });
        Assert.Single((await Task.WhenAll(attempts)).Where(success => success));
        Assert.False(await firstRedis.GetDatabase().KeyExistsAsync("auth:login-captcha:" + id));
    }
}
