using System.Security.Cryptography;
using System.Text;
using S2S.Contracts.Auth;
using S2S.SharedKernel.Exceptions;
using StackExchange.Redis;

namespace S2S.Infrastructure.Authentication;

public interface ILoginCaptchaService
{
    Task<LoginCaptchaResponse> IssueAsync(CancellationToken cancellationToken = default);
    Task ValidateAsync(string? id, string? answer, CancellationToken cancellationToken = default);
}

public sealed class LoginCaptchaService(ILoginCaptchaStore store, TimeProvider clock) : ILoginCaptchaService
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(2);
    private const string Alphabet = "23456789ABCDEFGHJKMNPQRSTUVWXYZ";

    // Tạo CAPTCHA có thời hạn và lưu dữ liệu để xác minh.
    public async Task<LoginCaptchaResponse> IssueAsync(CancellationToken cancellationToken = default)
    {
        var id = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        var answer = RandomNumberGenerator.GetString(Alphabet, 6);
        var expiresAt = clock.GetUtcNow().Add(Lifetime);
        var image = LoginCaptchaImage.Render(answer);
        try
        {
            await store.SaveAsync(id, new LoginCaptchaChallenge(Hash(id, answer), expiresAt), cancellationToken);
        }
        catch (RedisException)
        {
            throw Unavailable();
        }
        return new LoginCaptchaResponse(id, "data:image/png;base64," + Convert.ToBase64String(image), expiresAt);
    }

    // Xác minh CAPTCHA trước khi kiểm tra thông tin đăng nhập. Mỗi thử thách đã gửi chỉ được dùng một lần.
    public async Task ValidateAsync(string? id, string? answer, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            throw new DomainException("captcha_required", "Vui lòng nhập mã xác nhận.", 400);
        }
        if (id.Length != 32 || !id.All(Uri.IsHexDigit))
        {
            throw Invalid();
        }
        id = id.ToLowerInvariant();
        LoginCaptchaChallenge? challenge;
        try
        {
            challenge = await store.TakeAsync(id, cancellationToken);
        }
        catch (RedisException)
        {
            throw Unavailable();
        }

        if (challenge is null || challenge.ExpiresAt <= clock.GetUtcNow() || answer is null || answer.Length > 32)
        {
            throw Invalid();
        }
        var normalized = answer.Trim().ToUpperInvariant();
        if (normalized.Length != 6 || !normalized.All(Alphabet.Contains) ||
            !CryptographicOperations.FixedTimeEquals(Convert.FromHexString(challenge.AnswerHash), Convert.FromHexString(Hash(id, normalized))))
        {
            throw Invalid();
        }
    }

    private static string Hash(string id, string answer) => Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(id + ":" + answer)));
    private static DomainException Invalid() => new("captcha_invalid", "Mã xác nhận không đúng hoặc đã hết hạn. Vui lòng nhập mã mới.", 400);
    private static DomainException Unavailable() => new("captcha_unavailable", "Không thể kiểm tra mã xác nhận. Vui lòng thử lại sau.", 503);
}
