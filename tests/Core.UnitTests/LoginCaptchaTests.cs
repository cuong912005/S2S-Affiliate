using System.Security.Cryptography;
using System.Text;
using S2S.Infrastructure.Authentication;
using S2S.SharedKernel.Exceptions;
using StackExchange.Redis;

namespace Core.UnitTests;

public sealed class LoginCaptchaTests
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class CapturingStore(ILoginCaptchaStore inner) : ILoginCaptchaStore
    {
        public string? Id;
        public LoginCaptchaChallenge? Challenge;
        public Task SaveAsync(string id, LoginCaptchaChallenge challenge, CancellationToken cancellationToken)
        {
            Id = id; Challenge = challenge;
            return inner.SaveAsync(id, challenge, cancellationToken);
        }
        public Task<LoginCaptchaChallenge?> TakeAsync(string id, CancellationToken cancellationToken) => inner.TakeAsync(id, cancellationToken);
    }

    private static async Task<(LoginCaptchaService Service, Clock Clock)> FixtureAsync(string id, string answer)
    {
        var clock = new Clock();
        var store = new MemoryLoginCaptchaStore(clock);
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(id + ":" + answer)));
        await store.SaveAsync(id, new LoginCaptchaChallenge(hash, clock.Now.Add(LoginCaptchaService.Lifetime)), default);
        return (new LoginCaptchaService(store, clock), clock);
    }

    [Fact]
    public async Task IssuesRandomIdsAndRasterImagesWithOnlyHashesInStorage()
    {
        var clock = new Clock();
        var store = new CapturingStore(new MemoryLoginCaptchaStore(clock));
        var service = new LoginCaptchaService(store, clock);
        var first = await service.IssueAsync();
        Assert.Equal(clock.Now.AddMinutes(2), first.ExpiresAt);
        Assert.Equal(first.CaptchaId, store.Id);
        Assert.Matches("^[0-9a-f]{32}$", first.CaptchaId);
        Assert.Matches("^[0-9A-F]{64}$", store.Challenge!.AnswerHash);
        Assert.StartsWith("data:image/png;base64,", first.ImageDataUrl);
        var png = Convert.FromBase64String(first.ImageDataUrl.Split(',')[1]);
        Assert.Equal(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, png[..8]);
        Assert.Equal(224, System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16)));
        Assert.Equal(72, System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20)));
        var second = await service.IssueAsync();
        Assert.NotEqual(first.CaptchaId, second.CaptchaId);
        Assert.NotEqual(first.ImageDataUrl, second.ImageDataUrl);
    }

    [Fact]
    public async Task AcceptsCaseInsensitiveAnswerOnlyOnce()
    {
        var id = new string('a', 32);
        var (service, _) = await FixtureAsync(id, "AB2C3D");
        await service.ValidateAsync(id, " ab2c3d ");
        var error = await Assert.ThrowsAsync<DomainException>(() => service.ValidateAsync(id, "AB2C3D"));
        Assert.Equal("captcha_invalid", error.Code);
    }

    [Theory]
    [InlineData("ZZZZZZ")]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("AB2C3D<script>")]
    public async Task IncorrectOrMissingAnswerConsumesChallenge(string? answer)
    {
        var id = new string('b', 32);
        var (service, _) = await FixtureAsync(id, "AB2C3D");
        Assert.Equal("captcha_invalid", (await Assert.ThrowsAsync<DomainException>(() => service.ValidateAsync(id, answer))).Code);
        await Assert.ThrowsAsync<DomainException>(() => service.ValidateAsync(id, "AB2C3D"));
    }

    [Fact]
    public async Task RejectsExpiredChallengeAtExpiryBoundary()
    {
        var id = new string('c', 32);
        var (service, clock) = await FixtureAsync(id, "AB2C3D");
        clock.Now = clock.Now.AddMinutes(2);
        Assert.Equal("captcha_invalid", (await Assert.ThrowsAsync<DomainException>(() => service.ValidateAsync(id, "AB2C3D"))).Code);
    }

    [Theory]
    [InlineData(null, "captcha_required")]
    [InlineData("", "captcha_required")]
    [InlineData("not-a-challenge", "captcha_invalid")]
    [InlineData("ffffffffffffffffffffffffffffffff", "captcha_invalid")]
    public async Task RejectsMissingMalformedOrUnknownId(string? id, string code)
    {
        var clock = new Clock();
        var service = new LoginCaptchaService(new MemoryLoginCaptchaStore(clock), clock);
        Assert.Equal(code, (await Assert.ThrowsAsync<DomainException>(() => service.ValidateAsync(id, "AB2C3D"))).Code);
    }

    [Fact]
    public async Task ConcurrentSubmissionsAllowExactlyOneAttempt()
    {
        var id = new string('d', 32);
        var (service, _) = await FixtureAsync(id, "AB2C3D");
        var attempts = Enumerable.Range(0, 20).Select(_ => Task.Run(async () =>
        {
            try { await service.ValidateAsync(id, "AB2C3D"); return true; }
            catch (DomainException) { return false; }
        }));
        Assert.Single((await Task.WhenAll(attempts)).Where(success => success));
    }

    private sealed class UnavailableStore : ILoginCaptchaStore
    {
        public Task SaveAsync(string id, LoginCaptchaChallenge challenge, CancellationToken cancellationToken) => throw new RedisConnectionException(ConnectionFailureType.UnableToConnect, "Fixture outage");
        public Task<LoginCaptchaChallenge?> TakeAsync(string id, CancellationToken cancellationToken) => throw new RedisConnectionException(ConnectionFailureType.UnableToConnect, "Fixture outage");
    }

    [Fact]
    public async Task StorageOutageFailsClosedForBothIssuingAndValidating()
    {
        var service = new LoginCaptchaService(new UnavailableStore(), TimeProvider.System);
        Assert.Equal("captcha_unavailable", (await Assert.ThrowsAsync<DomainException>(() => service.IssueAsync())).Code);
        var error = await Assert.ThrowsAsync<DomainException>(() => service.ValidateAsync(new string('a', 32), "AB2C3D"));
        Assert.Equal("captcha_unavailable", error.Code);
        Assert.Equal(503, error.StatusCode);
    }
}
