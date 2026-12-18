using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using S2S.Contracts.Auth;
using S2S.Core.Business.Interfaces;
using S2S.Core.Management.Api.Authentication;
using S2S.Core.Management.Api.Controllers;
using S2S.Infrastructure.Authentication;
using S2S.Infrastructure.Middleware;
using S2S.SharedKernel.Enums;
using S2S.SharedKernel.Exceptions;

namespace Core.IntegrationTests;

// Kiểm thử trực tiếp middleware và controller HTTP, dùng thông tin xác thực giả lập và không cần cơ sở dữ liệu.
public sealed class LoginProtectionTests : IAsyncLifetime
{
    private WebApplication _app = null!;
    private HttpClient _client = null!;
    private readonly Credentials _credentials = new();
    private readonly MemoryLoginCaptchaStore _store = new(TimeProvider.System);

    public async Task InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddControllers().AddApplicationPart(typeof(AuthController).Assembly);
        builder.Services.AddSingleton<IAuthBusiness>(_credentials);
        builder.Services.AddSingleton<ILoginCaptchaService>(new LoginCaptchaService(_store, TimeProvider.System));
        builder.Services.AddLoginProtection();
        _app = builder.Build();
        _app.UseMiddleware<ExceptionHandlingMiddleware>();
        _app.UseRateLimiter();
        _app.MapControllers();
        await _app.StartAsync();
        _client = new HttpClient { BaseAddress = new Uri(_app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single()) };
    }

    private async Task<string> SeedChallengeAsync()
    {
        var id = Guid.NewGuid().ToString("N");
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(id + ":AB2C3D")));
        await _store.SaveAsync(id, new LoginCaptchaChallenge(hash, DateTimeOffset.UtcNow.AddMinutes(2)), default);
        return id;
    }

    [Fact]
    public async Task AnonymousClientCanFetchCaptchaWithNoStoreAndNoPlaintextAnswer()
    {
        var response = await _client.GetAsync("/api/v1/auth/captcha");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var data = body.RootElement.GetProperty("data");
        Assert.Equal(3, data.EnumerateObject().Count());
        Assert.StartsWith("data:image/png;base64,", data.GetProperty("imageDataUrl").GetString());
        Assert.False(data.TryGetProperty("answer", out _));
        if (Environment.GetEnvironmentVariable("CAPTCHA_PREVIEW_PATH") is { Length: > 0 } previewPath)
        {
            await File.WriteAllBytesAsync(previewPath, Convert.FromBase64String(data.GetProperty("imageDataUrl").GetString()!.Split(',')[1]));
        }
    }

    [Fact]
    public async Task MissingOrWrongCaptchaNeverReachesCredentialVerification()
    {
        var missing = await _client.PostAsJsonAsync("/api/v1/auth/login", new { email = "fixture@example.invalid", password = "fixture" });
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Contains("captcha_required", await missing.Content.ReadAsStringAsync());
        var id = await SeedChallengeAsync();
        var wrong = await _client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest("fixture@example.invalid", "fixture", id, "ZZZZZZ"));
        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
        Assert.Contains("captcha_invalid", await wrong.Content.ReadAsStringAsync());
        Assert.Equal(0, _credentials.Attempts);
    }

    [Fact]
    public async Task ValidCaptchaAllowsLoginButCannotBeReplayed()
    {
        var request = new LoginRequest("fixture@example.invalid", "fixture", await SeedChallengeAsync(), "ab2c3d");
        var first = await _client.PostAsJsonAsync("/api/v1/auth/login", request);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.True(first.Headers.CacheControl?.NoStore);
        var replay = await _client.PostAsJsonAsync("/api/v1/auth/login", request);
        Assert.Equal(HttpStatusCode.BadRequest, replay.StatusCode);
        Assert.Equal(1, _credentials.Attempts);
    }

    [Fact]
    public async Task WrongPasswordAlsoConsumesCaptcha()
    {
        var request = new LoginRequest("fixture@example.invalid", "wrong", await SeedChallengeAsync(), "AB2C3D");
        var first = await _client.PostAsJsonAsync("/api/v1/auth/login", request);
        Assert.Contains("invalid_login", await first.Content.ReadAsStringAsync());
        var replay = await _client.PostAsJsonAsync("/api/v1/auth/login", request with { Password = "fixture" });
        Assert.Contains("captcha_invalid", await replay.Content.ReadAsStringAsync());
        Assert.Equal(1, _credentials.Attempts);
    }

    [Theory]
    [InlineData(false, 10)]
    [InlineData(true, 20)]
    public async Task LimitsLoginAndChallengeEndpointsEvenWithoutGateway(bool challenge, int limit)
    {
        for (var attempt = 0; attempt <= limit; attempt++)
        {
            var response = challenge ? await _client.GetAsync("/api/v1/auth/captcha")
                : await _client.PostAsJsonAsync("/api/v1/auth/login", new { email = "fixture@example.invalid", password = "fixture" });
            if (attempt < limit) Assert.NotEqual(HttpStatusCode.TooManyRequests, response.StatusCode);
            else
            {
                Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
                Assert.NotNull(response.Headers.RetryAfter);
                Assert.Contains("rate_limit_exceeded", await response.Content.ReadAsStringAsync());
            }
        }
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _app.DisposeAsync();
    }

    private sealed class Credentials : IAuthBusiness
    {
        public int Attempts;
        public Task<LoginResponse> LoginAsync(LoginRequest request, CancellationToken cancellationToken = default)
        {
            Attempts++;
            if (request.Password != "fixture") throw new DomainException("invalid_login", "Email hoặc mật khẩu không đúng.");
            return Task.FromResult(new LoginResponse(Guid.NewGuid(), request.Email, SystemRole.Admin, "fixture", "fixture", DateTime.UtcNow.AddMinutes(1)));
        }
        public Task<LoginResponse> LoginExternalAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<LoginResponse> RefreshAsync(RefreshTokenRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task LogoutAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<CurrentUserResponse> GetCurrentUserAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
